namespace OCS.Api.Entities;

/// <summary>Thông tin riêng của cửa hàng để chèn vào mẫu hợp đồng, ví dụ địa chỉ hoặc người đại diện.</summary>
public sealed class ContractField
{
    public int Id { get; set; }
    /// <summary>Mã ghi trong tài liệu; không đổi khi đổi tên trường.</summary>
    public string Key { get; set; } = "";
    public string Label { get; set; } = "";
    public string Value { get; set; } = "";
    public Guid Version { get; set; } = Guid.NewGuid();
    public Guid? UpdatedBy { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
}
