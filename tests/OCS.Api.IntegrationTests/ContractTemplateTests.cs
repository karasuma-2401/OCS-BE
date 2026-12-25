using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Security.Claims;
using OCS.Api.Consts;
using OCS.Api.Context;
using OCS.Api.Controllers;
using OCS.Api.Entities;
using OCS.Api.Models.Contracts;
using OCS.Api.Services;
using PdfSharp.Pdf.IO;

namespace OCS.Api.IntegrationTests;

public sealed class ContractTemplateTests
{
    [Fact]
    public async Task WebTemplateFieldsAreSavedAndRenderedConsistently()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new AppDbContext(options);
        var service = new ContractTemplateService(db);
        var request = new UpdateContractTemplateRequest
        {
            Title = "HỢP ĐỒNG DỊCH VỤ KÝ GỬI THỜI TRANG",
            OrganizationName = "CỬA HÀNG OLD CLOTHES STORE (OCS)",
            HeaderText = "Đầu trang web",
            FooterText = "Chân trang web",
            DefaultTerms = "Điều khoản mặc định web",
            DefaultTermDays = 45,
            DefaultExpiryHandling = "Donate"
        };
        var preview = service.Preview(request);
        Assert.True(preview.IsSuccess);
        var saved = await service.UpdateAsync(request, Guid.NewGuid(), default);
        Assert.True(saved.IsSuccess);
        var fetched = await service.GetAsync(default);
        Assert.Equal("HỢP ĐỒNG DỊCH VỤ KÝ GỬI THỜI TRANG", fetched.Title);
        Assert.Equal("CỬA HÀNG OLD CLOTHES STORE (OCS)", fetched.OrganizationName);
        Assert.Equal(45, fetched.DefaultTermDays);
        Assert.Equal("Donate", fetched.DefaultExpiryHandling);
        Assert.Equal("Điều khoản mặc định web", fetched.DefaultTerms);
    }

    [Fact]
    public void ContractListIsRestrictedToManagersAndAdmins()
    {
        var authorization = typeof(ContractManagementController).GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().Single();
        Assert.Equal("Admin,Manager", authorization.Roles);
    }
    [Fact]
    public async Task TemplateCanBePreviewedAndSavedWithConcurrencyProtection()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new AppDbContext(options);
        var service = new ContractTemplateService(db);
        var initial = await service.GetAsync(default);
        Assert.Equal(Guid.Empty, initial.Version);
        var request = new UpdateContractTemplateRequest { Title = "Hợp đồng mẫu", OrganizationName = "Cửa hàng", HeaderText = "Đầu trang", FooterText = "Cuối trang", DefaultTerms = "Điều khoản ví dụ", Version = initial.Version };
        var preview = service.Preview(request);
        Assert.True(preview.IsSuccess);
        Assert.StartsWith("%PDF-", System.Text.Encoding.ASCII.GetString(preview.Data!, 0, 5));
        Assert.Empty(db.ContractTemplates);
        var saved = await service.UpdateAsync(request, Guid.NewGuid(), default);
        Assert.True(saved.IsSuccess);
        Assert.NotEqual(Guid.Empty, saved.Data!.Version);
        Assert.Equal("Điều khoản ví dụ", saved.Data.DefaultTerms);
        var stale = await service.UpdateAsync(request with { Title = "Ghi đè" }, Guid.NewGuid(), default);
        Assert.Equal("CONTRACT_TEMPLATE.CHANGED", stale.Error!.Code);
        Assert.Equal("Hợp đồng mẫu", (await service.GetAsync(default)).Title);
    }

    [Fact]
    public async Task NewContractsUseWebTemplateAndExistingSnapshotsStayUnchanged()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new AppDbContext(options);
        var employee = new EmployeeProfile { Id = Guid.NewGuid() };
        db.EmployeeProfiles.Add(employee);
        await db.SaveChangesAsync();
        var firstVersion = Guid.NewGuid();
        var template = new ContractTemplate { Id = 1, Title = "Mẫu đầu", DefaultTerms = "Điều khoản đầu", Version = firstVersion };
        db.ContractTemplates.Add(template);
        await db.SaveChangesAsync();
        var now = DateTimeOffset.UtcNow;
        var contractRequest = new CreateContractRequest
        {
            RequestId = Guid.NewGuid(),
            SignedAt = now,
            EndsAt = now.AddDays(30),
            ExpiryHandling = "Return",
            TemplateVersion = firstVersion,
            Signature = new ContractImageRequest { ContentType = "image/png", Data = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=" },
            Guest = new ContractGuestRequest { FullName = "Khách", PhoneNumber = "0901234567" }
        };
        var contracts = new ContractService(db);
        Assert.True((await contracts.CreateAsync(contractRequest, employee.Id, default)).IsSuccess);
        var document = await db.ContractDocuments.SingleAsync();
        var oldSnapshot = document.Content.ToArray();
        const string withdrawalFeeTerms = "Phí rút hàng sớm của mỗi sản phẩm bằng giá niêm yết nhân với tỷ lệ phí rút sớm 10% trên hợp đồng; làm tròn đến 2 chữ số thập phân.";
        var oldTerms = $"Điều khoản đầu\n{withdrawalFeeTerms}";
        Assert.Equal(oldTerms, document.Terms);
        Assert.Equal(oldTerms, (await db.ConsignmentContracts.SingleAsync()).TermsSnapshot);
        Assert.Equal(firstVersion.ToString("N"), document.TemplateVersion);
        template.Version = Guid.NewGuid();
        template.Title = "Mẫu mới";
        template.DefaultTerms = "Điều khoản mới";
        await db.SaveChangesAsync();
        Assert.Equal(oldSnapshot, (await db.ContractDocuments.SingleAsync()).Content);
        var stale = await contracts.PreviewWebAsync(contractRequest with { RequestId = Guid.NewGuid() }, employee.Id, default);
        Assert.Equal("CONTRACT_TEMPLATE.CHANGED", stale.Error!.Code);
        var next = await contracts.CreateAsync(contractRequest with { RequestId = Guid.NewGuid(), TemplateVersion = template.Version }, employee.Id, default);
        Assert.True(next.IsSuccess);
        var newTerms = $"Điều khoản mới\n{withdrawalFeeTerms}";
        Assert.Contains(await db.ContractDocuments.ToListAsync(), d => d.TemplateVersion == template.Version.ToString("N") && d.Terms == newTerms);
        Assert.Contains(await db.ConsignmentContracts.ToListAsync(), c => c.TermsSnapshot == newTerms);
        var unchanged = await db.ContractDocuments.AsNoTracking().SingleAsync(d => d.ContractId == document.ContractId);
        Assert.Equal(oldSnapshot, unchanged.Content);
        Assert.Equal(oldTerms, unchanged.Terms);
        Assert.Contains(await db.ConsignmentContracts.AsNoTracking().ToListAsync(), c => c.TermsSnapshot == oldTerms);
    }

    private static AppDbContext InMemoryDb() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static UpdateContractTemplateRequest TemplateRequest(string name, ContractLayout? layout = null) => new()
    {
        Name = name,
        Title = "HỢP ĐỒNG " + name,
        OrganizationName = "Cửa hàng",
        DefaultTerms = "Điều khoản " + name,
        Layout = layout
    };

    [Fact]
    public async Task SavedTemplatesAreKeptAndOnlyOneIsApplied()
    {
        await using var db = InMemoryDb();
        var service = new ContractTemplateService(db);
        var standard = Assert.Single(await service.ListAsync(default));
        Assert.True(standard.IsActive);
        Assert.Equal(0, standard.Id);

        var first = (await service.UpdateAsync(TemplateRequest("Mẫu cũ"), Guid.NewGuid(), default, 0)).Data!;
        Assert.True(first.IsActive);
        var second = (await service.CreateAsync(TemplateRequest("Mẫu Tết", new ContractLayout { FontSize = 14 }), Guid.NewGuid(), default)).Data!;
        Assert.False(second.IsActive);
        Assert.Equal(first.Id, (await service.GetAsync(default)).Id);

        Assert.Equal("CONTRACT_TEMPLATE.CHANGED", (await service.ApplyAsync(second.Id, Guid.NewGuid(), default)).Error!.Code);
        Assert.True((await service.ApplyAsync(second.Id, second.Version, default)).IsSuccess);
        Assert.Equal("Mẫu Tết", (await service.GetAsync(default)).Name);
        Assert.Equal(14, (await service.GetAsync(default)).Layout!.FontSize);
        Assert.Single(await service.ListAsync(default), x => x.IsActive);

        Assert.Equal("CONTRACT_TEMPLATE.IN_USE", (await service.DeleteAsync(second.Id, default)).Error!.Code);
        Assert.True((await service.DeleteAsync(first.Id, default)).IsSuccess);
        Assert.Equal("Mẫu Tết", Assert.Single(await service.ListAsync(default)).Name);
    }

    [Fact]
    public async Task SavingWithoutLayoutKeepsTheSavedLayoutAndInvalidLayoutIsRejected()
    {
        await using var db = InMemoryDb();
        var service = new ContractTemplateService(db);
        var saved = (await service.CreateAsync(TemplateRequest("Mẫu", new ContractLayout { MarginLeft = 35 }), Guid.NewGuid(), default)).Data!;
        var updated = (await service.UpdateAsync(TemplateRequest("Mẫu") with { Name = null, Version = saved.Version }, Guid.NewGuid(), default)).Data!;
        Assert.Equal(35, updated.Layout!.MarginLeft);
        Assert.Equal("Mẫu", updated.Name);
        foreach (var layout in new[] { new ContractLayout { FontSize = 40 }, new ContractLayout { MarginLeft = 90 }, new ContractLayout { FontFamily = "Comic Sans" }, new ContractLayout { NationalHeader = "bottom" } })
            Assert.Equal("CONTRACT_TEMPLATE.INVALID", (await service.CreateAsync(TemplateRequest("Sai", layout), Guid.NewGuid(), default)).Error!.Code);
    }

    [Fact]
    public async Task TermsThatWouldBreakNewContractsAreRejectedWhenSaving()
    {
        await using var db = InMemoryDb();
        var service = new ContractTemplateService(db);
        foreach (var terms in new[] { "Bên B chịu phí rút hàng sớm 10%.", "Bên B chịu phí rút hàng sớm." })
        {
            var result = await service.CreateAsync(TemplateRequest("Sai") with { DefaultTerms = ContractRichTextTerms.Prefix + $"<p>{terms}</p>" }, Guid.NewGuid(), default);
            Assert.Equal("CONTRACT_TEMPLATE.INVALID", result.Error!.Code);
            Assert.Contains(ContractTermsFormatter.FeeRateToken, result.Error.Message);
        }
        var valid = $"<p>Phí rút sớm {ContractTermsFormatter.FeeRateToken}% giá niêm yết.</p>";
        Assert.True((await service.CreateAsync(TemplateRequest("Đúng") with { DefaultTerms = ContractRichTextTerms.Prefix + valid }, Guid.NewGuid(), default)).IsSuccess);
    }

    [Fact]
    public async Task ExistingContractKeepsItsTemplateAfterAnotherOneIsApplied()
    {
        await using var db = InMemoryDb();
        var service = new ContractTemplateService(db);
        var first = (await service.CreateAsync(TemplateRequest("A", new ContractLayout { FontSize = 14 }), Guid.NewGuid(), default)).Data!;
        var employee = new EmployeeProfile { Id = Guid.NewGuid() };
        db.EmployeeProfiles.Add(employee);
        await db.SaveChangesAsync();
        var now = DateTimeOffset.UtcNow;
        var created = await new ContractService(db).CreateAsync(new CreateContractRequest
        {
            RequestId = Guid.NewGuid(),
            SignedAt = now,
            EndsAt = now.AddDays(30),
            ExpiryHandling = "Return",
            TemplateVersion = first.Version,
            Signature = new ContractImageRequest { ContentType = "image/png", Data = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=" },
            Guest = new ContractGuestRequest { FullName = "Khách", PhoneNumber = "0901234567" }
        }, employee.Id, default);
        Assert.True(created.IsSuccess);

        var second = (await service.CreateAsync(TemplateRequest("B", new ContractLayout { FontSize = 12 }), Guid.NewGuid(), default)).Data!;
        Assert.True((await service.ApplyAsync(second.Id, second.Version, default)).IsSuccess);

        var contract = await db.ConsignmentContracts.SingleAsync();
        var kept = ContractTemplateLibrary.FromContract(contract, await db.ContractDocuments.SingleAsync());
        Assert.Equal("HỢP ĐỒNG A", kept.Title);
        Assert.StartsWith("Điều khoản A", kept.DefaultTerms);
        Assert.Equal(14, ContractTemplateLibrary.Layout(kept).FontSize);
    }

    [Fact]
    public void StandardTermsStateTheWithdrawalFeeOnce()
    {
        var terms = ContractTermsFormatter.BuildEffectiveTerms(ContractTemplateLibrary.Standard().DefaultTerms, 12.5m, false);
        Assert.True(terms.IsSuccess);
        Assert.Contains("phí rút sớm 12.5% trên hợp đồng", terms.Data);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(terms.Data!, "Phí rút hàng sớm của mỗi sản phẩm"));
        Assert.DoesNotContain(ContractTermsFormatter.FeeRateToken, terms.Data);
    }

    [Theory]
    [InlineData("right", "header", "header", "beforeTerms", "storeFirst", "Times New Roman")]
    [InlineData("center", "title", "signature", "afterTerms", "customerFirst", "Arial")]
    public void EveryLayoutPositionRendersOnA4(string national, string number, string date, string products, string signature, string font)
    {
        var layout = new ContractLayout { NationalHeader = national, NumberPosition = number, DatePosition = date, ProductsPosition = products, SignatureOrder = signature, FontFamily = font, TextAlign = "left" };
        var preview = new ContractTemplateService(null!).Preview(TemplateRequest("Mẫu", layout));
        Assert.True(preview.IsSuccess);
        using var document = PdfReader.Open(new MemoryStream(preview.Data!), PdfDocumentOpenMode.Import);
        Assert.Equal(595, document.Pages[0].Width.Point, 0);
        Assert.Equal(842, document.Pages[0].Height.Point, 0);
    }

    [PostgresFact]
    public async Task PostgresAllowsOnlyOneAppliedTemplate()
    {
        await using var connection = new Npgsql.NpgsqlConnection(Environment.GetEnvironmentVariable("OCS_TEST_POSTGRES"));
        await connection.OpenAsync();
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection).Options);
        var schema = db.Database.GenerateCreateScript().Replace("CREATE TABLE ", "CREATE TEMP TABLE ", StringComparison.Ordinal);
        await using (var command = new Npgsql.NpgsqlCommand("SET search_path TO pg_temp;\n" + schema, connection)) await command.ExecuteNonQueryAsync();
        var service = new ContractTemplateService(db);
        Assert.Equal(2, (await service.CreateAsync(TemplateRequest("A"), Guid.NewGuid(), default)).Data!.Id);
        var second = (await service.CreateAsync(TemplateRequest("B"), Guid.NewGuid(), default)).Data!;
        Assert.True((await service.ApplyAsync(second.Id, second.Version, default)).IsSuccess);
        Assert.Equal("B", (await db.ContractTemplates.AsNoTracking().SingleAsync(x => x.IsActive)).Name);
        db.ContractTemplates.Add(new ContractTemplate { Name = "C", IsActive = true });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public void ManagementControllerRestrictsAllActionsToAdminOrManager()
    {
        var authorization = typeof(ContractTemplateController).GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().Single();
        Assert.Equal("Admin,Manager", authorization.Roles);
    }

    [Theory]
    [InlineData("Staff", false)]
    [InlineData("Customer", false)]
    [InlineData("Manager", true)]
    [InlineData("Admin", true)]
    public async Task ManagementPolicyAllowsOnlyManagersAndAdmins(string role, bool expected)
    {
        var services = new ServiceCollection().AddLogging().AddAuthorization().BuildServiceProvider();
        var data = typeof(ContractTemplateController).GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<IAuthorizeData>();
        var policy = await AuthorizationPolicy.CombineAsync(services.GetRequiredService<IAuthorizationPolicyProvider>(), data);
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, role)], "test"));
        var result = await services.GetRequiredService<IAuthorizationService>().AuthorizeAsync(user, null, policy!);
        Assert.Equal(expected, result.Succeeded);
        await services.DisposeAsync();
    }
}
