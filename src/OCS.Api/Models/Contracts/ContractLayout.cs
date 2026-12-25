using System.Text.Json;

namespace OCS.Api.Models.Contracts;

/// <summary>
/// Cách trình bày hợp đồng và thông tin Bên A. Giá trị mặc định theo Phụ lục I Nghị định 30/2020/NĐ-CP:
/// Times New Roman, cỡ 13, lề trên/dưới 20 mm, trái 30 mm, phải 15 mm, Quốc hiệu bên phải, số trang giữa lề trên.
/// </summary>
public sealed record ContractLayout
{
    public string FontFamily { get; init; } = "Times New Roman";
    public double FontSize { get; init; } = 13;
    public double LineSpacing { get; init; } = 1.2;
    public double ParagraphSpacing { get; init; } = 6;
    public double FirstLineIndent { get; init; } = 10;
    public double MarginTop { get; init; } = 20;
    public double MarginBottom { get; init; } = 20;
    public double MarginLeft { get; init; } = 30;
    public double MarginRight { get; init; } = 15;
    public string TextAlign { get; init; } = "justify";
    /// <summary>right: Quốc hiệu bên phải, tên cửa hàng bên trái; center: Quốc hiệu ở giữa.</summary>
    public string NationalHeader { get; init; } = "right";
    /// <summary>header: dưới tên cửa hàng; title: dưới tên hợp đồng.</summary>
    public string NumberPosition { get; init; } = "header";
    /// <summary>header: dưới Quốc hiệu; signature: trên phần chữ ký.</summary>
    public string DatePosition { get; init; } = "header";
    public string ProductsPosition { get; init; } = "beforeTerms";
    public string SignatureOrder { get; init; } = "storeFirst";
    public bool ShowPageNumbers { get; init; } = true;
    public string Place { get; init; } = "TP. Hồ Chí Minh";
    public string LegalBasis { get; init; } = "Căn cứ Bộ luật Dân sự số 91/2015/QH13 ngày 24 tháng 11 năm 2015;\nCăn cứ nhu cầu và sự thỏa thuận tự nguyện của hai bên.";
    public string OrganizationAddress { get; init; } = "123 Đường Thời Trang, Quận 1, TP. Hồ Chí Minh";
    public string OrganizationPhone { get; init; } = "1900 6868";
    public string OrganizationTaxCode { get; init; } = "";

    public static ContractLayout? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<ContractLayout>(json, JsonSerializerOptions.Web); }
        catch (JsonException) { return null; }
    }

    public string ToJson() => JsonSerializer.Serialize(this, JsonSerializerOptions.Web);

    public ContractLayout Trimmed() => this with
    {
        Place = Place.Trim(),
        LegalBasis = LegalBasis.Trim(),
        OrganizationAddress = OrganizationAddress.Trim(),
        OrganizationPhone = OrganizationPhone.Trim(),
        OrganizationTaxCode = OrganizationTaxCode.Trim()
    };

    public string? Validate()
    {
        if (FontFamily is not ("Times New Roman" or "Arial")) return "Phông chữ không được hỗ trợ.";
        if (!InRange(FontSize, 11, 15)) return "Cỡ chữ phải từ 11 đến 15.";
        if (!InRange(LineSpacing, 1, 2)) return "Giãn dòng phải từ 1 đến 2.";
        if (!InRange(ParagraphSpacing, 0, 18)) return "Khoảng cách giữa các đoạn phải từ 0 đến 18 pt.";
        if (!InRange(FirstLineIndent, 0, 20)) return "Thụt đầu dòng phải từ 0 đến 20 mm.";
        if (!InRange(MarginTop, 10, 40) || !InRange(MarginBottom, 10, 40) || !InRange(MarginLeft, 10, 40) || !InRange(MarginRight, 10, 40))
            return "Lề trang phải từ 10 đến 40 mm.";
        if (TextAlign is not ("justify" or "left") || NationalHeader is not ("right" or "center") ||
            NumberPosition is not ("header" or "title") || DatePosition is not ("header" or "signature") ||
            ProductsPosition is not ("beforeTerms" or "afterTerms") || SignatureOrder is not ("storeFirst" or "customerFirst"))
            return "Vị trí các phần của hợp đồng không hợp lệ.";
        if (Place is null || Place.Length > 100 || LegalBasis is null || LegalBasis.Length > 1000 ||
            OrganizationAddress is null || OrganizationAddress.Length > 300 || OrganizationPhone is null || OrganizationPhone.Length > 50 ||
            OrganizationTaxCode is null || OrganizationTaxCode.Length > 20)
            return "Thông tin Bên A, địa danh hoặc căn cứ pháp lý quá dài.";
        return null;
    }

    private static bool InRange(double value, double min, double max) => value >= min && value <= max;
}
