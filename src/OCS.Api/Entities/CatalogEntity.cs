namespace OCS.Api.Entities;

/// <summary>Một mục trong danh mục dùng khi nhập sản phẩm.</summary>
public abstract class CatalogEntity : BaseEntity
{
    public string Name { get; set; } = string.Empty;

    public bool IsActive { get; set; } = true;
}
