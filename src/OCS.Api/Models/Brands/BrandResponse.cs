namespace OCS.Api.Models.Brands;

public sealed record BrandResponse(
    Guid Id,
    string Name,
    string Tier,
    string DefaultCommissionRate,
    bool IsActive);
