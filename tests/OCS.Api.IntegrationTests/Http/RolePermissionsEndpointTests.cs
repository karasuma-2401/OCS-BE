using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OCS.Api.Context.Interceptors;
using OCS.Api.Authorization;
using OCS.Api.Consts;
using OCS.Api.Context;
using OCS.Api.Entities;
using OCS.Api.Models.Authorization;

namespace OCS.Api.IntegrationTests;

public sealed class RolePermissionsEndpointTests
{
    [PostgresFact]
    public async Task NewRoleGetsExactlyTheCheckedPermissions()
    {
        await using var database = await TestDatabase.CreateAsync();
        var admin = await AddAccountAsync(database, Role.AdminRoleId);
        await using var factory = CreateFactory(database);
        using var adminClient = Client(factory, admin, "Admin");

        using var created = await adminClient.PostAsJsonAsync("/api/roles", new CreateRoleRequest("  Kế toán   kho ", "Đối soát"));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var role = (await created.Content.ReadFromJsonAsync<RolePermissionsDto>())!;
        Assert.Equal(("KeToanKho", "Kế toán kho", "Đối soát", false), (role.Code, role.Name, role.Description, role.IsProtected));
        Assert.Empty(role.PermissionCodes);

        foreach (var name in new[] { "kế toán kho", "KE TOAN KHO", "Admin", "Quản lý" })
            Assert.Equal(HttpStatusCode.Conflict, (await adminClient.PostAsJsonAsync("/api/roles", new CreateRoleRequest(name, null))).StatusCode);
        foreach (var name in new[] { "", "***", new string('a', 101) })
            Assert.Equal(HttpStatusCode.BadRequest, (await adminClient.PostAsJsonAsync("/api/roles", new CreateRoleRequest(name, null))).StatusCode);

        var options = (await adminClient.GetFromJsonAsync<List<RoleOptionDto>>("/api/roles/options"))!;
        Assert.Contains(options, option => option == new RoleOptionDto("KeToanKho", "Kế toán kho"));
        Assert.DoesNotContain(options, option => option.Code == "Customer");

        // Vai trò chưa có quyền thì không mở được gì; tick quyền nào thì mở đúng quyền đó.
        var accountant = await AddAccountAsync(database, role.Id);
        using var accountantClient = Client(factory, accountant, role.Code);
        Assert.Equal(HttpStatusCode.Forbidden, (await accountantClient.GetAsync("/api/system-config")).StatusCode);
        await GrantAsync(adminClient, role.Id, PermissionCatalog.SettingsRead);
        Assert.Equal(HttpStatusCode.OK, (await accountantClient.GetAsync("/api/system-config")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await accountantClient.GetAsync("/api/buyouts/approval-config")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await accountantClient.GetAsync("/api/accounts")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await accountantClient.GetAsync("/api/appointment-slots")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await accountantClient.GetAsync("/api/contracts")).StatusCode);
        await GrantAsync(adminClient, role.Id, PermissionCatalog.ContractsRead);
        Assert.Equal(HttpStatusCode.OK, (await accountantClient.GetAsync("/api/contracts")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await accountantClient.GetAsync($"/api/contracts/{Guid.NewGuid()}/detail")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await accountantClient.PostAsJsonAsync("/api/roles", new CreateRoleRequest("Khác", null))).StatusCode);

        // Mọi vai trò có sẵn cũng nhận được mọi quyền.
        foreach (var builtIn in new[] { Role.AdminRoleId, Role.ManagerRoleId, Role.StaffRoleId, Role.CustomerRoleId })
            await GrantAsync(adminClient, builtIn, [.. PermissionCatalog.KnownCodes]);
    }

    [PostgresFact]
    public async Task OnlyUnusedCustomRolesCanBeDeleted()
    {
        await using var database = await TestDatabase.CreateAsync();
        var admin = await AddAccountAsync(database, Role.AdminRoleId);
        await using var factory = CreateFactory(database);
        using var client = Client(factory, admin, "Admin");
        using var created = await client.PostAsJsonAsync("/api/roles", new CreateRoleRequest("Kế toán", null));
        var role = (await created.Content.ReadFromJsonAsync<RolePermissionsDto>())!;
        await GrantAsync(client, role.Id, PermissionCatalog.ProductsRead);
        var accountant = await AddAccountAsync(database, role.Id);

        var listed = (await client.GetFromJsonAsync<List<RolePermissionsDto>>("/api/roles"))!;
        Assert.Equal((false, 1), listed.Where(item => item.Id == role.Id).Select(item => (item.IsBuiltIn, item.AccountCount)).Single());
        Assert.Equal(4, listed.Count(item => item.IsBuiltIn));
        foreach (var builtIn in listed.Where(item => item.IsBuiltIn))
            Assert.Equal(HttpStatusCode.Conflict, (await client.DeleteAsync($"/api/roles/{builtIn.Id}")).StatusCode);

        // Mô tả sửa được ở mọi vai trò, không đụng tới quyền.
        foreach (var item in listed)
        {
            Assert.Equal(HttpStatusCode.NoContent, (await client.PatchAsJsonAsync($"/api/roles/{item.Id}", new UpdateRoleRequest($"  Mô tả {item.Code} "))).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PatchAsJsonAsync($"/api/roles/{item.Id}", new UpdateRoleRequest(new string('a', 501)))).StatusCode);
        }
        var described = (await client.GetFromJsonAsync<List<RolePermissionsDto>>("/api/roles"))!;
        Assert.All(described, item => Assert.Equal($"Mô tả {item.Code}", item.Description));
        Assert.Equal(listed.Select(item => item.PermissionCodes.Count), described.Select(item => item.PermissionCodes.Count));

        using var inUse = await client.DeleteAsync($"/api/roles/{role.Id}");
        Assert.Equal(HttpStatusCode.Conflict, inUse.StatusCode);
        Assert.Contains("1 tài khoản", (await inUse.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ProblemDetails>())!.Title);

        await using var db = database.Context();
        Assert.True(await db.RolePermissions.AnyAsync(item => item.RoleId == role.Id));
        await db.AccountRoles.Where(item => item.AccountId == accountant).ExecuteDeleteAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/roles/{role.Id}")).StatusCode);
        Assert.False(await db.Roles.AnyAsync(item => item.Id == role.Id));
        Assert.False(await db.RolePermissions.AnyAsync(item => item.RoleId == role.Id));
        Assert.True(await db.AuditLogs.AnyAsync(log => log.Action == "RoleDeleted" && log.ActorAccountId == admin));
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/roles/{role.Id}")).StatusCode);
    }

    [PostgresFact]
    public async Task AdminFollowsItsCheckboxesButKeepsCoreRights()
    {
        await using var database = await TestDatabase.CreateAsync();
        var admin = await AddAccountAsync(database, Role.AdminRoleId);
        await using var factory = CreateFactory(database);
        using var client = Client(factory, admin, "Admin");

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/appointment-slots")).StatusCode);
        await GrantAsync(client, Role.AdminRoleId, [.. PermissionCatalog.RequiredAdminCodes]);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/appointment-slots")).StatusCode);

        using var withoutCore = await client.PutAsJsonAsync($"/api/roles/{Role.AdminRoleId}/permissions", new ReplaceRolePermissionsRequest([]));
        Assert.Equal(HttpStatusCode.BadRequest, withoutCore.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/roles")).StatusCode);
    }

    [PostgresFact]
    public async Task DelegatedPermissionManagerCannotRaiseAnyRoleAboveItself()
    {
        await using var database = await TestDatabase.CreateAsync();
        var admin = await AddAccountAsync(database, Role.AdminRoleId);
        var manager = await AddAccountAsync(database, Role.ManagerRoleId);
        await using var factory = CreateFactory(database);
        using var adminClient = Client(factory, admin, "Admin");
        using var managerClient = Client(factory, manager, "Manager");
        Assert.Equal(HttpStatusCode.Forbidden, (await managerClient.GetAsync("/api/roles")).StatusCode);

        await GrantAsync(adminClient, Role.ManagerRoleId, PermissionCatalog.ManagePermissions, PermissionCatalog.ProductsRead);
        var staff = $"/api/roles/{Role.StaffRoleId}/permissions";
        await GrantAsync(managerClient, Role.StaffRoleId, PermissionCatalog.ProductsRead);
        Assert.Equal(HttpStatusCode.Forbidden, (await managerClient.PutAsJsonAsync(staff,
            new ReplaceRolePermissionsRequest([PermissionCatalog.ProductsRead, PermissionCatalog.AuditLogsRead]))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await managerClient.PutAsJsonAsync($"/api/roles/{Role.ManagerRoleId}/permissions",
            new ReplaceRolePermissionsRequest([PermissionCatalog.ManagePermissions, PermissionCatalog.AccountsRoles]))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await managerClient.PutAsJsonAsync($"/api/roles/{Role.AdminRoleId}/permissions",
            new ReplaceRolePermissionsRequest([.. PermissionCatalog.RequiredAdminCodes]))).StatusCode);
    }

    [PostgresFact]
    public async Task BookingWithoutACustomerProfileIsRejectedCleanly()
    {
        await using var database = await TestDatabase.CreateAsync();
        var admin = await AddAccountAsync(database, Role.AdminRoleId);
        var staff = await AddAccountAsync(database, Role.StaffRoleId);
        var slot = new AppointmentTimeSlot { StartTime = new(9, 0), EndTime = new(10, 0), MaxCustomers = 5, IsActive = true };
        await using (var db = database.Context())
        {
            db.Add(slot);
            await db.SaveChangesAsync();
        }
        await using var factory = CreateFactory(database);
        using var adminClient = Client(factory, admin, "Admin");
        await GrantAsync(adminClient, Role.StaffRoleId, PermissionCatalog.AppointmentsCreate);

        using var client = Client(factory, staff, "Staff");
        using var response = await client.PostAsJsonAsync("/api/appointments", new
        {
            appointmentDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(2)),
            timeSlotId = slot.Id,
            estimatedItemCount = 2
        });
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Conflict && body.Contains("CUSTOMER_PROFILE_REQUIRED", StringComparison.Ordinal), body);
    }

    [PostgresFact]
    public async Task MigrationMovesParameterEditingToManagerAndCanBeReverted()
    {
        await using var database = await TestDatabase.CreateAsync("20261229150000_AddStockCountPermission");
        await using var db = database.Context();
        Task<List<string>> ManagerCodes() => db.RolePermissions.Where(x => x.RoleId == Role.ManagerRoleId)
            .Select(x => x.Permission.Code).ToListAsync();
        var before = await ManagerCodes();
        Assert.Contains("contracts.default-duration.update", before);

        await database.MigrateAsync();
        Assert.Equal(PermissionCatalog.All.Select(x => (PermissionCatalog.IdFor(x.Number), x.Code, x.Name, (string?)x.Description)).Order(),
            (await db.Permissions.AsNoTracking().ToListAsync()).Select(x => (x.Id, x.Code, x.Name, x.Description)).Order());
        Assert.Equal(PermissionCatalog.DefaultsFor("Manager").Order(), (await ManagerCodes()).Order());

        await database.MigrateAsync("20261229150000_AddStockCountPermission");
        Assert.Equal(before.Order(), (await ManagerCodes()).Order());
    }

    private static async Task GrantAsync(HttpClient client, Guid roleId, params string[] codes)
    {
        using var response = await client.PutAsJsonAsync($"/api/roles/{roleId}/permissions", new ReplaceRolePermissionsRequest(codes));
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
    }

    private static async Task<Guid> AddAccountAsync(TestDatabase database, Guid roleId)
    {
        var id = Guid.NewGuid();
        await using var db = database.Context();
        db.Add(new Account
        {
            Id = id,
            FullName = "Nhân viên",
            Username = id.ToString("N")[..20],
            PhoneNumber = id.ToString("N")[..15],
            PasswordHash = "unused",
            AccountType = AccountType.Internal,
            Status = AccountStatus.Active,
            EmailVerifiedAt = DateTimeOffset.UtcNow,
            AccountRoles = [new AccountRole { RoleId = roleId }]
        });
        await db.SaveChangesAsync();
        return id;
    }

    private static HttpClient Client(WebApplicationFactory<Program> factory, Guid accountId, string role)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Add("X-Test-Bypass-Csrf", "true");
        client.DefaultRequestHeaders.Add("X-Test-UserId", accountId.ToString());
        client.DefaultRequestHeaders.Add("X-Test-Role", role);
        return client;
    }

    private static WebApplicationFactory<Program> CreateFactory(TestDatabase database) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureLogging(logging => logging.ClearProviders());
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = "",
                ["Redis:ConnectionString"] = "",
                ["R2:ServiceUrl"] = "",
                ["Jwt:Issuer"] = "test",
                ["Jwt:Audience"] = "test",
                ["Jwt:Key"] = "test-only-key-with-at-least-32-bytes"
            }));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                services.RemoveAll<AppDbContext>();
                services.AddDbContext<AppDbContext>((provider, options) => options.UseNpgsql(database.ConnectionString)
                    .AddInterceptors(provider.GetRequiredService<TimestampSaveChangesInterceptor>(), provider.GetRequiredService<AuditSaveChangesInterceptor>()));
                services.AddAuthentication(options =>
                {
                    options.DefaultAuthenticateScheme = "RoleTest";
                    options.DefaultChallengeScheme = "RoleTest";
                    options.DefaultForbidScheme = "RoleTest";
                }).AddScheme<AuthenticationSchemeOptions, HeaderAuthHandler>("RoleTest", _ => { });
            });
        });

    private sealed class HeaderAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var identity = new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, Request.Headers["X-Test-UserId"]!), new Claim(ClaimTypes.Role, Request.Headers["X-Test-Role"]!)], Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
        }
    }
}
