using OCS.Api.Consts;

namespace OCS.Api.Entities;

public sealed class Brand : CatalogEntity
{
    public BrandTier Tier { get; set; } = BrandTier.NoBrand;

    /// <summary>0 nghĩa là dùng tỷ lệ hoa hồng theo hạng trong cấu hình hệ thống.</summary>
    public decimal DefaultCommissionRate { get; set; }
}
