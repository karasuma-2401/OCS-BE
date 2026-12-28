using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OCS.Api.Common;
using OCS.Api.Consts;
using OCS.Api.Context;
using OCS.Api.Entities;
using OCS.Api.Models.Catalogs;

namespace OCS.Api.Services;

public sealed class CatalogService(AppDbContext db)
{
    public async Task<CatalogOptionsDto> OptionsAsync(CancellationToken ct) => new(
        await db.ProductSizes.Where(x => x.IsActive).OrderBy(x => x.Name).Select(x => x.Name).ToListAsync(ct),
        await db.ProductMaterials.Where(x => x.IsActive).OrderBy(x => x.Name).Select(x => x.Name).ToListAsync(ct));

    public Task<Result<List<CatalogItemDto>>> ListAsync(string type, CancellationToken ct) => type switch
    {
        "categories" => ListAsync(db.Categories, x => x.CategoryId, x => x.Id, ct),
        "brands" => ListAsync(db.Brands, x => x.BrandId, x => x.Id, ct),
#pragma warning disable CA1304, CA1311 // EF Core dịch ToLower sang SQL.
        "sizes" => ListAsync(db.ProductSizes, x => x.Size.ToLower(), x => x.Name.ToLowerInvariant(), ct),
        "materials" => ListAsync(db.ProductMaterials, x => (x.Material ?? "").ToLower(), x => x.Name.ToLowerInvariant(), ct),
#pragma warning restore CA1304, CA1311
        _ => Task.FromResult(UnknownType<List<CatalogItemDto>>())
    };

    public Task<Result<CatalogItemDto>> SaveAsync(string type, Guid? id, SaveCatalogItemRequest request, CancellationToken ct) => type switch
    {
        "categories" => SaveAsync(db.Categories, id, request, 100, ct),
        "brands" => SaveAsync(db.Brands, id, request, 200, ct),
        "sizes" => SaveAsync(db.ProductSizes, id, request, 30, ct),
        "materials" => SaveAsync(db.ProductMaterials, id, request, 100, ct),
        _ => Task.FromResult(UnknownType<CatalogItemDto>())
    };

    private async Task<Result<List<CatalogItemDto>>> ListAsync<T, TKey>(DbSet<T> set, Expression<Func<Product, TKey>> productKey,
        Func<T, TKey> itemKey, CancellationToken ct) where T : CatalogEntity where TKey : notnull
    {
        var counts = await db.Products.GroupBy(productKey).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var items = await set.AsNoTracking().OrderBy(x => x.Name).ThenBy(x => x.Id).ToListAsync(ct);
        return Result.Success(items.ConvertAll(x => Map(x, counts.GetValueOrDefault(itemKey(x)))));
    }

    private async Task<Result<CatalogItemDto>> SaveAsync<T>(DbSet<T> set, Guid? id, SaveCatalogItemRequest request, int maxLength,
        CancellationToken ct) where T : CatalogEntity, new()
    {
        var name = string.Join(' ', (request.Name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (name.Length == 0 || name.Length > maxLength)
            return Invalid($"Nhập tên từ 1 đến {maxLength} ký tự.");

#pragma warning disable CA1304, CA1311, CA1862 // EF Core dịch ToLower sang SQL.
        var lowered = name.ToLowerInvariant();
        var duplicate = await set.AsNoTracking().FirstOrDefaultAsync(x => x.Id != id && x.Name.ToLower() == lowered, ct);
#pragma warning restore CA1304, CA1311, CA1862
        if (duplicate is not null) return Exists(duplicate);

        var item = id is null ? new T() : await set.SingleOrDefaultAsync(x => x.Id == id, ct);
        if (item is null)
            return Result.Failure<CatalogItemDto>(ApplicationError.NotFound("CATALOG.NOT_FOUND", "Mục này không còn tồn tại."));

        if (item is Brand brand)
        {
            var tier = brand.Tier;
            if (request.Tier is not null && (!Enum.TryParse(request.Tier, out tier) || !Enum.IsDefined(tier)))
                return Invalid("Hạng thương hiệu không hợp lệ.");
            var rate = request.CommissionRate ?? brand.DefaultCommissionRate;
            if (rate is < 0 or > 100 || decimal.Round(rate, 2) != rate)
                return Invalid("Hoa hồng từ 0 đến 100%, tối đa 2 chữ số thập phân.");
            brand.Tier = tier;
            brand.DefaultCommissionRate = rate;
        }

        item.Name = name;
        item.IsActive = request.IsActive;
        if (id is null) set.Add(item);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Exists(item);
        }
        return Result.Success(Map(item, 0));
    }

    private static CatalogItemDto Map(CatalogEntity item, int productCount) => new(item.Id, item.Name, item.IsActive, productCount,
        (item as Brand)?.Tier.ToString(), (item as Brand)?.DefaultCommissionRate);

    private static Result<CatalogItemDto> Invalid(string message) =>
        Result.Failure<CatalogItemDto>(ApplicationError.Validation("CATALOG.INVALID", message));

    private static Result<CatalogItemDto> Exists(CatalogEntity item) => Result.Failure<CatalogItemDto>(ApplicationError.Conflict(
        "CATALOG.EXISTS", item.IsActive
            ? $"\"{item.Name}\" đã có trong danh mục."
            : $"\"{item.Name}\" đã có nhưng đang ngưng dùng. Bật lại ở trang Quản lý danh mục."));

    private static Result<T> UnknownType<T>() =>
        Result.Failure<T>(ApplicationError.NotFound("CATALOG.UNKNOWN_TYPE", "Không có loại danh mục này."));
}
