using Microsoft.EntityFrameworkCore;
using OCS.Api.Context;
using OCS.Api.Entities;
using OCS.Api.Models.Contracts;
using OCS.Api.Services;
using PdfSharp.Pdf.IO;

namespace OCS.Api.IntegrationTests;

public sealed class ContractDocumentEditorTests
{
    private const string Signature = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";

    private static AppDbContext InMemoryDb() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static ContractNode Text(string text) => new() { Type = "text", Text = text };
    private static ContractNode Field(string key) => new ContractNode { Type = "field" }.With("key", key);
    private static ContractNode Node(string type, params ContractNode[] content) => new() { Type = type, Content = [.. content] };
    private static ContractNode Paragraph(string text) => Node("paragraph", Text(text));

    private static ContractNode FeeClause() => Node("paragraph", Text("Phí rút hàng sớm bằng giá niêm yết nhân với tỷ lệ phí rút sớm "), Field("feeRate"), Text("%."));

    private static ContractNode Document(params ContractNode[] terms) => Node("doc",
        Node("heading", Text("HỢP ĐỒNG SOẠN TAY")).With("level", 1),
        Node("paragraph", Text("Số "), Field("contractNumber"), Text(", ngày "), Field("signDate"), Text(" đến "), Field("endDate")),
        Node("paragraph", Text("Bên gửi: "), Field("customerName"), Text(". Khi hết hạn: "), Field("expiryHandling")),
        new ContractNode { Type = "productTable" },
        Node("termsSection", [FeeClause(), .. terms]),
        new ContractNode { Type = "signatureBlock" });

    private static UpdateContractTemplateRequest Request(ContractNode? content, string name = "Mẫu soạn", Guid version = default) => new()
    {
        Name = name,
        Title = "",
        OrganizationName = "",
        DefaultTerms = "",
        Content = content,
        Version = version
    };

    private static CreateContractRequest Contract(Guid version) => new()
    {
        RequestId = Guid.NewGuid(),
        SignedAt = DateTimeOffset.UtcNow,
        EndsAt = DateTimeOffset.UtcNow.AddDays(30),
        ExpiryHandling = "Return",
        TemplateVersion = version,
        Signature = new ContractImageRequest { ContentType = "image/png", Data = Signature },
        Guest = new ContractGuestRequest { FullName = "Khách", PhoneNumber = "0901234567" }
    };

    private static async Task<ContractField> AddField(AppDbContext db, string key, string label, string value)
    {
        var field = new ContractField { Key = key, Label = label, Value = value };
        db.ContractFields.Add(field);
        await db.SaveChangesAsync();
        return field;
    }

    private static string Values(ContractNode document, string key) =>
        string.Join('|', document.All().Where(node => node.Type == "field" && node.Str("key") == key).Select(node => node.Str("value")));

    [Fact]
    public async Task DocumentIsSavedAndTheOldFormCannotOverwriteIt()
    {
        await using var db = InMemoryDb();
        var service = new ContractTemplateService(db);
        var saved = (await service.CreateAsync(Request(Document(Paragraph("Bên A giữ hàng cẩn thận."))), Guid.NewGuid(), default)).Data!;
        Assert.Equal("HỢP ĐỒNG SOẠN TAY", saved.Title);
        Assert.Contains("Bên A giữ hàng cẩn thận.", ContractContent.TermsText(saved.Content!, _ => null));

        var old = new UpdateContractTemplateRequest { Name = "Cũ", Title = "Cũ", OrganizationName = "Cũ", DefaultTerms = "Cũ", Version = saved.Version };
        Assert.Equal("CONTRACT_TEMPLATE.CHANGED", (await service.UpdateAsync(old, Guid.NewGuid(), default, saved.Id)).Error!.Code);
    }

    [Fact]
    public async Task OldTemplateOpensAsACompleteDocument()
    {
        await using var db = InMemoryDb();
        await AddField(db, "store.name", "Tên cửa hàng", "Cửa hàng A");
        db.ContractTemplates.Add(new ContractTemplate { Name = "Cũ", Title = "Hợp đồng cũ", OrganizationName = "Cửa hàng A", DefaultTerms = "Điều khoản cũ", IsActive = true });
        await db.SaveChangesAsync();
        var template = await new ContractTemplateService(db).GetAsync(default);
        Assert.Empty(ContractContent.Missing(template.Content!));
        Assert.Equal("HỢP ĐỒNG CŨ", ContractContent.Title(template.Content!));
        Assert.Contains(template.Content!.All(), node => node.Type == "field" && node.Str("key") == "store.name");
        Assert.Contains("Điều khoản cũ", ContractContent.TermsText(template.Content!, _ => null));
    }

    [Fact]
    public async Task NewTemplateStartsWithStoreFieldsWhateverTheirValues()
    {
        await using var db = InMemoryDb();
        await AddField(db, "store.name", "Tên cửa hàng", "Tên đã đổi");
        await AddField(db, "store.address", "Địa chỉ cửa hàng", "");
        var content = (await new ContractTemplateService(db).GetStandardAsync(default)).Content!;
        foreach (var key in new[] { "store.name", "store.address" })
            Assert.Contains(content.All(), node => node.Type == "field" && node.Str("key") == key);
        Assert.Empty(ContractContent.Missing(content));
    }

    [Fact]
    public async Task IncompleteDocumentCanBeKeptAsDraftButNotApplied()
    {
        await using var db = InMemoryDb();
        var service = new ContractTemplateService(db);
        var incomplete = Document() with { Content = [.. Document().Children.Where(node => node.Type != "signatureBlock")] };
        // Mẫu đầu tiên được áp dụng ngay nên phải đủ.
        Assert.Equal("CONTRACT_TEMPLATE.INCOMPLETE", (await service.CreateAsync(Request(incomplete), Guid.NewGuid(), default)).Error!.Code);
        Assert.True((await service.CreateAsync(Request(Document()), Guid.NewGuid(), default)).IsSuccess);
        var draft = (await service.CreateAsync(Request(incomplete, "Nháp"), Guid.NewGuid(), default)).Data!;
        var applied = await service.ApplyAsync(draft.Id, draft.Version, default);
        Assert.Equal("CONTRACT_TEMPLATE.INCOMPLETE", applied.Error!.Code);
        Assert.Contains("phần chữ ký", applied.Error.Message);
    }

    [Fact]
    public void TermsWithoutTheFeeRateFieldAreReportedAsMissing()
    {
        var document = Document() with { Content = [.. Document().Children.Select(node => node.Type == "termsSection" ? Node("termsSection", Paragraph("Phí rút hàng sớm 10%.")) : node)] };
        Assert.Contains(ContractContent.Missing(document), item => item.Contains("phí rút hàng sớm", StringComparison.Ordinal));
    }

    public static TheoryData<string, string> InvalidDocuments => new()
    {
        { "nút lạ", """{"type":"doc","content":[{"type":"iframe"}]}""" },
        { "trường đã xóa", """{"type":"doc","content":[{"type":"paragraph","content":[{"type":"field","attrs":{"key":"custom.khong-co"}}]}]}""" },
        { "hai phần chữ ký", """{"type":"doc","content":[{"type":"signatureBlock"},{"type":"signatureBlock"}]}""" },
        { "bảng sản phẩm trong ô", """{"type":"doc","content":[{"type":"table","content":[{"type":"tableRow","content":[{"type":"tableCell","content":[{"type":"productTable"}]}]}]}]}""" },
        { "ô gộp", """{"type":"doc","content":[{"type":"table","content":[{"type":"tableRow","content":[{"type":"tableCell","attrs":{"colspan":2},"content":[{"type":"paragraph"}]}]}]}]}""" },
        { "dòng lệch cột", """{"type":"doc","content":[{"type":"table","content":[{"type":"tableRow","content":[{"type":"tableCell","content":[{"type":"paragraph"}]}]},{"type":"tableRow","content":[{"type":"tableCell","content":[{"type":"paragraph"}]},{"type":"tableCell","content":[{"type":"paragraph"}]}]}]}]}""" },
        { "cỡ chữ", """{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"a","marks":[{"type":"textStyle","attrs":{"fontSize":"90pt"}}]}]}]}""" }
    };

    [Theory]
    [MemberData(nameof(InvalidDocuments))]
    public void UnsupportedContentIsRejected(string reason, string json) =>
        Assert.True(ContractContent.Validate(ContractContent.Parse(json)!, []) is not null, reason);

    [Fact]
    public async Task StoreFieldsAreManagedAndProtectedWhileInUse()
    {
        await using var db = InMemoryDb();
        var service = new ContractTemplateService(db);
        var field = (await service.SaveFieldAsync(null, new SaveContractFieldRequest("  Người   đại diện ", "Bà A"), Guid.NewGuid(), default)).Data!;
        Assert.Equal("Người đại diện", field.Label);
        Assert.Equal("CONTRACT_FIELD.EXISTS", (await service.SaveFieldAsync(null, new SaveContractFieldRequest("người đại diện", ""), Guid.NewGuid(), default)).Error!.Code);
        Assert.Equal("CONTRACT_FIELD.EXISTS", (await service.SaveFieldAsync(null, new SaveContractFieldRequest("Số hợp đồng", ""), Guid.NewGuid(), default)).Error!.Code);
        Assert.Equal("CONTRACT_FIELD.INVALID", (await service.SaveFieldAsync(null, new SaveContractFieldRequest("[A]", ""), Guid.NewGuid(), default)).Error!.Code);

        Assert.True((await service.CreateAsync(Request(Document(Node("paragraph", Field(field.Key)))), Guid.NewGuid(), default)).IsSuccess);
        Assert.Equal("CONTRACT_FIELD.IN_USE", (await service.DeleteFieldAsync(field.Id!.Value, default)).Error!.Code);

        var updated = (await service.SaveFieldAsync(field.Id, new SaveContractFieldRequest("Người đại diện", "Ông B", field.Version!.Value), Guid.NewGuid(), default)).Data!;
        Assert.Equal("CONTRACT_FIELD.CHANGED", (await service.SaveFieldAsync(field.Id, new SaveContractFieldRequest("Người đại diện", "Cũ", field.Version!.Value), Guid.NewGuid(), default)).Error!.Code);
        Assert.Equal("Ông B", (await service.ListFieldsAsync(default)).Single(item => item.Id == updated.Id).Value);

        var unused = (await service.SaveFieldAsync(null, new SaveContractFieldRequest("Không dùng", ""), Guid.NewGuid(), default)).Data!;
        Assert.True((await service.DeleteFieldAsync(unused.Id!.Value, default)).IsSuccess);
    }

    [Fact]
    public async Task SampleValuesAreSharedAndOnlyForAutomaticFields()
    {
        await using var db = InMemoryDb();
        var service = new ContractTemplateService(db);
        var fields = await service.ListFieldsAsync(default);
        Assert.Equal("Nguyễn Văn Mẫu", fields.Single(field => field.Key == "customerName").Sample);
        Assert.Null(fields.Single(field => field.Key == "endDate").Sample);

        var saved = await service.SaveSampleValuesAsync(new(new Dictionary<string, string?> { ["customerName"] = " Lê  Văn Khách ", ["note"] = null }), default);
        Assert.Equal("Lê Văn Khách", saved.Data!.Single(field => field.Key == "customerName").Sample);
        Assert.Equal("", (await service.ListFieldsAsync(default)).Single(field => field.Key == "note").Sample);
        foreach (var key in new[] { "endDate", "store.name", "la" })
            Assert.Equal("CONTRACT_FIELD.INVALID", (await service.SaveSampleValuesAsync(new(new Dictionary<string, string?> { [key] = "x" }), default)).Error!.Code);
        Assert.True((await service.PreviewAsync(Request(Document()), default)).IsSuccess);
    }

    [Fact]
    public async Task ContractKeepsStoreInformationAndCustomersMustReviewChanges()
    {
        await using var db = InMemoryDb();
        var service = new ContractTemplateService(db);
        var employee = new EmployeeProfile { Id = Guid.NewGuid() };
        db.EmployeeProfiles.Add(employee);
        var store = await AddField(db, "store.name", "Tên cửa hàng", "Cửa hàng A");
        Assert.True((await service.CreateAsync(Request(Document(Node("paragraph", Text("Đại diện "), Field("store.name")))), Guid.NewGuid(), default)).IsSuccess);

        var shown = await service.GetForSigningAsync(default);
        Assert.Equal("Cửa hàng A", Values(shown.Content!, "store.name"));
        var contracts = new ContractService(db);
        Assert.True((await contracts.CreateAsync(Contract(shown.Version), employee.Id, default)).IsSuccess);

        store.Value = "Cửa hàng B";
        await db.SaveChangesAsync();
        // Thông tin cửa hàng đổi sau khi khách xem thì phải xem lại.
        Assert.Equal("CONTRACT_TEMPLATE.CHANGED", (await contracts.CreateAsync(Contract(shown.Version), employee.Id, default)).Error!.Code);
        var next = await service.GetForSigningAsync(default);
        Assert.NotEqual(shown.Version, next.Version);
        Assert.True((await contracts.CreateAsync(Contract(next.Version), employee.Id, default)).IsSuccess);

        var kept = (await db.ConsignmentContracts.ToListAsync()).Select(contract => Values(ContractContent.Parse(contract.TemplateContentSnapshot)!, "store.name"));
        Assert.Equal(["Cửa hàng A", "Cửa hàng B"], kept.Order(StringComparer.Ordinal));
        var terms = (await db.ConsignmentContracts.ToListAsync()).Single(contract => contract.TermsSnapshot!.Contains("Cửa hàng A", StringComparison.Ordinal)).TermsSnapshot!;
        Assert.Contains("tỷ lệ phí rút sớm 10%", terms);
    }

    [Fact]
    public async Task EmployeeSignatureIsKeptAndOldContractsLeaveItBlank()
    {
        await using var db = InMemoryDb();
        var account = new Account { Id = Guid.NewGuid(), FullName = "Nhân viên A" };
        var employee = new EmployeeProfile { Id = account.Id, Account = account };
        db.EmployeeProfiles.Add(employee);
        await db.SaveChangesAsync();
        var version = (await new ContractTemplateService(db).CreateAsync(Request(Document()), Guid.NewGuid(), default)).Data!.Version;
        var contracts = new ContractService(db);
        // Khác ảnh chữ ký của khách, vì PDFsharp gộp hai ảnh giống hệt nhau.
        const string EmployeeSignature = "iVBORw0KGgoAAAANSUhEUgAAAAIAAAABCAIAAAB7QOjdAAAAD0lEQVR4nGMQ0VggorEAAATzAbmc4Y16AAAAAElFTkSuQmCC";
        var image = new ContractImageRequest { ContentType = "image/png", Data = EmployeeSignature };

        var signed = (await contracts.CreateAsync(Contract(version) with { EmployeeSignature = image }, employee.Id, default)).Data!;
        Assert.Equal($"data:image/png;base64,{EmployeeSignature}", (await contracts.GetDetailAsync(signed.Id, default)).Data!.EmployeeSignatureDataUrl);
        Assert.Equal(2, Images(await contracts.GetPdfAsync(signed.Id, default)));

        var old = (await contracts.CreateAsync(Contract(version), employee.Id, default)).Data!;
        Assert.Null((await contracts.GetDetailAsync(old.Id, default)).Data!.EmployeeSignatureDataUrl);
        Assert.Equal(1, Images(await contracts.GetPdfAsync(old.Id, default)));

        foreach (var invalid in new[] { image with { Data = "khong-phai-anh" }, image with { ContentType = "image/gif" }, image with { Data = "" } })
            Assert.Equal("CONTRACT.INVALID_SIGNATURE", (await contracts.CreateAsync(Contract(version) with { EmployeeSignature = invalid }, employee.Id, default)).Error!.Code);
    }

    /// <summary>Số lần vẽ ảnh trong tệp PDF.</summary>
    private static int Images(byte[]? pdf)
    {
        using var document = PdfReader.Open(new MemoryStream(pdf!), PdfDocumentOpenMode.Import);
        return document.Pages.Cast<PdfSharp.Pdf.PdfPage>().Sum(page => page.Resources.Elements.GetDictionary("/XObject")?.Elements.Count ?? 0);
    }

    [Fact]
    public void ProductCodeIsNeverPrintedBecauseItIsAssignedAfterSigning()
    {
        // Mẫu lưu trước đây có thể đã chọn cột mã hàng.
        var table = new ContractNode { Type = "productTable" }.With("columns", new[] { "name", "barcode", "price" });
        Assert.Equal(["name", "price"], ContractContent.ColumnsOf(table));
    }

    [Fact]
    public void TermsKeepVietnameseTextAndEscapeMarkup()
    {
        var terms = ContractContent.TermsText(Document(Paragraph("Bên A & Bên B thỏa thuận <b>riêng</b>.")), _ => null);
        Assert.Contains("<p>Bên A &amp; Bên B thỏa thuận &lt;b&gt;riêng&lt;/b&gt;.</p>", terms);
        Assert.Contains("Bên A & Bên B thỏa thuận <b>riêng</b>.", ContractRichTextTerms.ToPlainText(terms));
    }

    [Fact]
    public async Task ListsTablesAndPageBreaksRenderAcrossPages()
    {
        await using var db = InMemoryDb();
        var service = new ContractTemplateService(db);
        ContractNode Cell(string text, bool header = false) => Node(header ? "tableHeader" : "tableCell", Paragraph(text));
        var item = "Bên A bảo quản hàng hóa đúng cách và thông báo cho Bên B khi hàng được bán hoặc hư hỏng. ";
        var rows = Enumerable.Range(1, 60).Select(index => Node("tableRow", Cell($"Dòng {index}"), Cell(item)));
        async Task<int> Pages(params ContractNode[] terms)
        {
            var preview = await service.PreviewAsync(Request(Document(terms)), default);
            Assert.True(preview.IsSuccess, preview.Error?.Message);
            using var pdf = PdfReader.Open(new MemoryStream(preview.Data!), PdfDocumentOpenMode.Import);
            return pdf.PageCount;
        }
        Assert.Equal(1, await Pages());
        Assert.Equal(2, await Pages(new ContractNode { Type = "pageBreak" }, Paragraph("Trang mới")));
        Assert.True(await Pages(Node("orderedList", [.. Enumerable.Range(1, 40).Select(_ => Node("listItem", Paragraph(item + item), Node("bulletList", Node("listItem", Paragraph("Mục con")))))])) >= 3);
        Assert.True(await Pages(Node("table", [Node("tableRow", Cell("Mức", true), Cell("Mô tả", true)), .. rows])) >= 3);
        // Một đoạn dài hơn cả trang vẫn vẽ được.
        Assert.True(await Pages(Paragraph(string.Concat(Enumerable.Repeat(item, 90))), Node("heading", Text("Đề mục cuối")).With("level", 2)) >= 3);
    }
}
