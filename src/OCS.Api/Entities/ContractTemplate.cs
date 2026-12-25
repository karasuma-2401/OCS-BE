namespace OCS.Api.Entities;

/// <summary>Mẫu hợp đồng đã lưu; hợp đồng mới dùng mẫu đang áp dụng.</summary>
public sealed class ContractTemplate
{
    public int Id { get; set; }
    public string Name { get; set; } = "Mẫu hợp đồng ký gửi";
    /// <summary>Chỉ một mẫu được áp dụng tại một thời điểm.</summary>
    public bool IsActive { get; set; }
    public string Title { get; set; } = "HỢP ĐỒNG KÝ GỬI";
    public string OrganizationName { get; set; } = "";
    public string HeaderText { get; set; } = "";
    public string FooterText { get; set; } = "";
    public string DefaultTerms { get; set; } = "";
    /// <summary>Cách trình bày và thông tin Bên A; để trống thì dùng thể thức chuẩn.</summary>
    public string? LayoutJson { get; set; }
    /// <summary>Tài liệu soạn trực tiếp trên trang mẫu; để trống là mẫu cũ, dựng từ các ô nội dung phía trên.</summary>
    public string? ContentJson { get; set; }
    public byte[]? PdfBackground { get; set; }
    public string FieldMappingsJson { get; set; } = "[]";
    public Guid Version { get; set; } = Guid.Empty;
    public Guid? UpdatedBy { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
}
