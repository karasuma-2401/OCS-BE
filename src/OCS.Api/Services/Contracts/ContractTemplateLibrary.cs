using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OCS.Api.Common;
using OCS.Api.Context;
using OCS.Api.Entities;
using OCS.Api.Models.Contracts;

namespace OCS.Api.Services;

/// <summary>Nội dung chuẩn, mẫu đang áp dụng và bản chụp mẫu trong từng hợp đồng.</summary>
public static class ContractTemplateLibrary
{
    private const string StandardTerms = ContractRichTextTerms.Prefix +
        "<p><strong>Điều 1. Trách nhiệm của Bên A</strong></p>" +
        "<p>Bên A cam kết bảo quản sản phẩm ký gửi của Bên B trong điều kiện tốt nhất, phù hợp với tiêu chuẩn bảo quản hàng thời trang.</p>" +
        "<p><strong>Điều 2. Trách nhiệm của Bên B</strong></p>" +
        "<p>Bên B cam kết các sản phẩm ký gửi thuộc quyền sở hữu hợp pháp của mình, có nguồn gốc xuất xứ rõ ràng và tình trạng đúng như mô tả.</p>" +
        "<p><strong>Điều 3. Thanh toán</strong></p>" +
        "<p>Khi sản phẩm được bán thành công, Bên A quyết toán và thanh toán cho Bên B sau khi trừ tỷ lệ hoa hồng dịch vụ đã thỏa thuận trong hợp đồng.</p>" +
        "<p><strong>Điều 4. Hết hạn hợp đồng và rút hàng trước hạn</strong></p>" +
        "<p>1. Khi hết hạn hợp đồng mà sản phẩm chưa bán được, hai bên xử lý theo hình thức đã thỏa thuận trong hợp đồng.</p>" +
        "<p>2. Phí rút hàng sớm của mỗi sản phẩm bằng giá niêm yết nhân với tỷ lệ phí rút sớm " + ContractTermsFormatter.FeeRateToken + "% trên hợp đồng; làm tròn đến 2 chữ số thập phân.</p>" +
        "<p><strong>Điều 5. Giải quyết tranh chấp</strong></p>" +
        "<p>Mọi tranh chấp phát sinh được hai bên ưu tiên giải quyết thông qua thương lượng trên tinh thần hợp tác và tôn trọng lẫn nhau.</p>";

    public static ContractTemplate Standard() => new()
    {
        Name = "Mẫu chuẩn",
        Title = "HỢP ĐỒNG DỊCH VỤ KÝ GỬI THỜI TRANG",
        OrganizationName = "CỬA HÀNG OLD CLOTHES STORE (OCS)",
        HeaderText = "Sau khi thỏa thuận, hai bên thống nhất ký kết hợp đồng dịch vụ ký gửi hàng hóa với các nội dung sau:",
        FooterText = "Hợp đồng này được lập thành 02 bản có giá trị pháp lý như nhau, mỗi bên giữ 01 bản để thực hiện.",
        DefaultTerms = StandardTerms,
        LayoutJson = new ContractLayout().ToJson()
    };

    /// <summary>Mẫu áp dụng cho hợp đồng mới; chưa lưu mẫu nào thì dùng nội dung chuẩn.</summary>
    public static async Task<ContractTemplate> ActiveAsync(AppDbContext db, CancellationToken cancellationToken) =>
        await db.ContractTemplates.AsNoTracking().OrderByDescending(x => x.IsActive).ThenBy(x => x.Id).FirstOrDefaultAsync(cancellationToken) ?? Standard();

    public static async Task<IReadOnlyList<ContractField>> FieldsAsync(AppDbContext db, CancellationToken cancellationToken) =>
        await db.ContractFields.AsNoTracking().OrderBy(x => x.Id).ToListAsync(cancellationToken);

    public static ContractLayout Layout(ContractTemplate template) => ContractLayout.Parse(template.LayoutJson) ?? new ContractLayout();

    /// <summary>Tài liệu của mẫu với thông tin cửa hàng đã điền, để khách xem và ký.</summary>
    public static ContractNode ForSigning(ContractTemplate template, IReadOnlyList<ContractField> fields) =>
        ContractContent.Fill(ContractContent.Of(template, fields), fields.ToDictionary(field => field.Key, field => (string?)field.Value, StringComparer.Ordinal));

    /// <summary>Chụp mẫu vào hợp đồng để sửa hoặc đổi mẫu sau này không ảnh hưởng bản đã ký.</summary>
    public static Result<string> Snapshot(ConsignmentContract contract, ContractTemplate template, IReadOnlyList<ContractField> fields, string? note = null)
    {
        var content = ContractContent.Fill(ForSigning(template, fields), new Dictionary<string, string?> { [ContractFieldCatalog.Note] = note?.Trim() });
        var values = ContractFieldCatalog.Values(contract, contract.EmployeeNameSnapshot, contract.EmployeeTitleSnapshot, contract.EmployeePhoneSnapshot, []);
        var written = template.ContentJson is null ? template.DefaultTerms : ContractContent.TermsText(content, values.GetValueOrDefault);
        var terms = ContractTermsFormatter.BuildEffectiveTerms(written, contract.EarlyWithdrawalFeeRate ?? 0);
        if (!terms.IsSuccess) return terms;
        // Chỉ thay phần điều khoản khi nội dung khác với tài liệu, để giữ nguyên cách trình bày đã soạn.
        if (template.ContentJson is null || terms.Data != written) content = ContractContent.WithTerms(content, terms.Data!);
        contract.TermsSnapshot = terms.Data;
        contract.TemplateContentSnapshot = ContractContent.ToJson(content);
        contract.TemplateTitleSnapshot = template.Title;
        contract.OrganizationNameSnapshot = template.OrganizationName;
        contract.HeaderTextSnapshot = template.HeaderText;
        contract.FooterTextSnapshot = template.FooterText;
        contract.TemplateLayoutSnapshot = Layout(template).ToJson();
        return terms;
    }

    /// <summary>Dựng lại mẫu từ bản chụp trong hợp đồng, không lấy từ mẫu đang áp dụng.</summary>
    public static ContractTemplate FromContract(ConsignmentContract contract, ContractDocument? document)
    {
        ArgumentNullException.ThrowIfNull(contract);
        var saved = ReadDocument(document?.Content);
        var standard = Standard();
        return new ContractTemplate
        {
            Title = First(contract.TemplateTitleSnapshot, saved("title"), standard.Title),
            OrganizationName = First(contract.OrganizationNameSnapshot, saved("organizationName"), standard.OrganizationName),
            HeaderText = First(contract.HeaderTextSnapshot, saved("headerText")),
            FooterText = First(contract.FooterTextSnapshot, saved("footerText")),
            DefaultTerms = First(contract.TermsSnapshot, document?.Terms),
            LayoutJson = contract.TemplateLayoutSnapshot,
            ContentJson = contract.TemplateContentSnapshot
        };
    }

    /// <summary>Tài liệu đã ký của hợp đồng; hợp đồng cũ được dựng lại từ nội dung đã chụp.</summary>
    public static ContractNode Document(ContractTemplate template) =>
        ContractContent.Parse(template.ContentJson) ?? ContractContent.FromLegacy(template, [], template.DefaultTerms);

    private static string First(params string?[] values) => values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? "";

    private static Func<string, string?> ReadDocument(byte[]? content)
    {
        if (content is not { Length: > 0 } || content[0] != (byte)'{') return _ => null;
        try
        {
            var texts = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(content) ?? [];
            var byName = texts.Where(x => x.Value.ValueKind == JsonValueKind.String)
                .GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(x => x.Key, x => x.First().Value.GetString(), StringComparer.OrdinalIgnoreCase);
            return name => byName.GetValueOrDefault(name);
        }
        catch (JsonException) { return _ => null; }
    }
}
