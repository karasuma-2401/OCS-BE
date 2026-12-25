namespace OCS.Api.Entities;

/// <summary>Dữ liệu mẫu của một trường tự động, chỉ dùng khi xem thử mẫu hợp đồng.</summary>
public sealed class ContractSampleValue
{
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
}
