namespace OCS.Api.Models.Catalogs;

/// <summary>Tier và CommissionRate chỉ có ở thương hiệu.</summary>
public sealed record CatalogItemDto(Guid Id, string Name, bool IsActive, int ProductCount,
    string? Tier = null, decimal? CommissionRate = null);

public sealed record SaveCatalogItemRequest(string? Name, bool IsActive = true, string? Tier = null, decimal? CommissionRate = null);

/// <summary>Giá trị đang dùng để gợi ý trong các biểu mẫu nhập sản phẩm.</summary>
public sealed record CatalogOptionsDto(IReadOnlyList<string> Sizes, IReadOnlyList<string> Materials);
