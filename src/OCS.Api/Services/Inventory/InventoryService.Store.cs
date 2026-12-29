using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OCS.Api.Common;
using OCS.Api.Consts;
using OCS.Api.Entities;
using OCS.Api.Models.Products;

namespace OCS.Api.Services;

public sealed partial class InventoryService
{
    public async Task<object> StoreOptionsAsync(CancellationToken ct) => new
    {
        Brands = await db.Brands.Where(x => x.IsActive).OrderBy(x => x.Name).Select(x => new { x.Id, x.Name }).ToArrayAsync(ct),
        Categories = await db.Categories.Where(x => x.IsActive).OrderBy(x => x.Name).Select(x => new { x.Id, x.Name }).ToArrayAsync(ct)
    };

    /// <summary>
    /// Mọi hàng còn nằm tại cửa hàng, gồm cả hàng hết hạn chưa bàn giao và hàng tạm giữ chờ xác minh sự cố.
    /// </summary>
    public Task<List<StockCountItem>> StockCountAsync(CancellationToken ct) =>
        db.Products.AsNoTracking().Where(x => x.Status == ProductStatus.PendingProcessing || x.Status == ProductStatus.OnSale ||
            x.Status == ProductStatus.Expired || x.Status == ProductStatus.IncidentPending)
            .OrderBy(x => x.StorageLocation!.Code).ThenBy(x => x.Barcode)
            .Select(x => new StockCountItem(x.Id, x.Barcode, x.Name, x.StorageLocation == null ? null : x.StorageLocation.Code,
                x.SourceType.ToString(), x.Status.ToString()))
            .ToListAsync(ct);

    private static bool ValidAmount(decimal? value) =>
        value is >= 0 and <= 9999999999999999.99m && decimal.Round(value.Value, 2) == value;

    public async Task<Result<List<InventoryProductDto>>> IntakeAsync(Guid actor, StoreIntakeRequest request, CancellationToken ct)
    {
        static Result<List<InventoryProductDto>> Fail(string message) =>
            Result.Failure<List<InventoryProductDto>>(ApplicationError.Validation("INVENTORY.INTAKE", message));
        static Result<List<InventoryProductDto>> Duplicate() =>
            Result.Failure<List<InventoryProductDto>>(ApplicationError.Conflict("INVENTORY.DUPLICATE", "Lô này đã nhập. Hãy tải lại kho để kiểm tra."));

        if (request.RequestId == Guid.Empty || request.Items is not { Count: > 0 and <= 100 } ||
            request.Items.Any(x => x is null || x.Quantity is < 1 or > 100) || request.Items.Sum(x => x.Quantity) > 100)
            return Fail("Cần mã yêu cầu và từ 1 đến 100 sản phẩm mỗi lần nhập.");
        if (await db.Products.AnyAsync(x => x.IntakeRequestId == request.RequestId, ct)) return Duplicate();

        var brandIds = request.Items.Select(x => x.BrandId).Distinct().ToArray();
        var categoryIds = request.Items.Select(x => x.CategoryId).Distinct().ToArray();
        var locationIds = request.Items.Select(x => x.LocationId ?? Guid.Empty).Distinct().ToArray();
        var brands = await db.Brands.Where(x => x.IsActive && brandIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var categories = await db.Categories.Where(x => x.IsActive && categoryIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var locations = await db.StorageLocations.Where(x => x.IsActive && locationIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var products = new List<Product>();
        long imageBytes = 0;
        for (var row = 0; row < request.Items.Count; row++)
        {
            var item = request.Items[row];
            var location = locations.GetValueOrDefault(item.LocationId ?? Guid.Empty);
            if (string.IsNullOrWhiteSpace(item.Name) || item.Name.Length > 200 ||
                string.IsNullOrWhiteSpace(item.Size) || item.Size.Length > 30 || item.Color?.Length > 100 ||
                item.Material?.Length > 100 || item.Description?.Length > 2000 || item.ConditionPercentage is null or < 0 or > 100 ||
                !ValidAmount(item.PurchasePrice) || !ValidAmount(item.ListedPrice) || item.ListedPrice <= 0 ||
                !brands.TryGetValue(item.BrandId, out var brand) || !categories.TryGetValue(item.CategoryId, out var category))
                return Fail($"Dòng {row + 1} có thông tin, danh mục, thương hiệu hoặc giá không hợp lệ.");
            if ((request.Offer || item.LocationId.HasValue) && location is null)
                return Fail($"Dòng {row + 1} cần vị trí kho đang hoạt động.");

            if (item.Images?.Count > 5) return Fail("Tối đa 5 ảnh mỗi sản phẩm.");
            var images = new List<(string Type, byte[] Bytes)>();
            foreach (var file in item.Images ?? [])
            {
                if (file?.Data is not { Length: > 0 and <= 2800000 }) return Fail("Ảnh vượt quá 2 MB hoặc trống.");
                byte[] bytes;
                try { bytes = Convert.FromBase64String(file.Data); }
                catch (FormatException) { return Fail("Không đọc được ảnh."); }
                if (bytes.Length > 2 * 1024 * 1024 ||
                    !(file.ContentType == "image/jpeg" && bytes is [255, 216, 255, ..] ||
                      file.ContentType == "image/png" && bytes is [137, 80, 78, 71, 13, 10, 26, 10, ..]))
                    return Fail("Chỉ nhận ảnh JPEG hoặc PNG tối đa 2 MB.");
                imageBytes += bytes.Length * item.Quantity;
                if (imageBytes > 8 * 1024 * 1024) return Fail("Tổng ảnh sau khi nhân số lượng không được vượt quá 8 MB.");
                images.Add((file.ContentType, bytes));
            }

            for (var i = 0; i < item.Quantity; i++)
            {
                var product = new Product
                {
                    IntakeRequestId = products.Count == 0 ? request.RequestId : null,
                    Name = item.Name.Trim(),
                    Size = item.Size.Trim(),
                    Material = item.Material?.Trim(),
                    Color = item.Color?.Trim(),
                    Description = item.Description?.Trim(),
                    ConditionPercentage = item.ConditionPercentage.Value,
                    Brand = brand,
                    BrandId = brand.Id,
                    Category = category,
                    CategoryId = category.Id,
                    StorageLocation = location,
                    StorageLocationId = location?.Id
                };
                product.AssignStoreTerms(item.ListedPrice!.Value, item.PurchasePrice!.Value);
                if (request.Offer) product.OfferForSale();
                foreach (var (type, bytes) in images)
                {
                    var image = new ProductImage
                    {
                        ProductId = product.Id,
                        Content = bytes,
                        ContentType = type,
                        SortOrder = product.Images.Count,
                        ImageType = product.Images.Count == 0 ? ProductImageType.Cover : ProductImageType.Detail
                    };
                    image.Url = $"/api/product-images/{image.Id:D}";
                    product.Images.Add(image);
                }
                product.StatusHistories.Add(new ProductStatusHistory
                {
                    ProductId = product.Id,
                    NewStatus = product.Status,
                    ChangedByAccountId = actor,
                    Reason = "Nhập hàng cửa hàng"
                });
                products.Add(product);
            }
        }
        db.Products.AddRange(products);
        var now = DateTimeOffset.UtcNow;
        for (var attempt = 0; ; attempt++)
        {
            var barcodes = await ProductBarcodeGenerator.GenerateBatchAsync(
                db, ProductBarcodeGenerator.StoreOwnedPrefix, now, products.Count, ct);
            for (var index = 0; index < products.Count; index++)
                products[index].Barcode = barcodes[index];
            try
            {
                await db.SaveChangesAsync(ct);
                break;
            }
            catch (DbUpdateException e) when (e.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "IX_Products_IntakeRequestId" })
            {
                return Duplicate();
            }
            catch (DbUpdateException e) when (attempt < 3 && ProductBarcodeGenerator.IsBarcodeUniqueViolation(e)) { }
        }
        return Result.Success(products.ConvertAll(Map));
    }

    public async Task<Result<InventoryProductDto>> AdjustStoreAsync(Guid id, Guid actor, StoreAdjustmentRequest request, CancellationToken ct)
    {
        var product = await Products().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (product is null) return Missing<InventoryProductDto>();
        if (request.ExpectedVersion == Guid.Empty || product.InventoryVersion != request.ExpectedVersion) return Conflict();
        if (product.SourceType != ProductSourceType.StoreOwned ||
            product.Status is not (ProductStatus.PendingProcessing or ProductStatus.OnSale) ||
            await db.SaleInvoiceLines.AnyAsync(x => x.ProductId == id, ct))
            return Invalid("Chỉ điều chỉnh hàng cửa hàng chưa bán và chưa có trong hóa đơn.");
        var reason = request.Reason?.Trim();
        if (string.IsNullOrWhiteSpace(reason) || reason.Length > 1000) return Invalid("Cần lý do tối đa 1000 ký tự.");
        if (request.Action == "Cost")
        {
            if (!ValidAmount(request.PurchasePrice)) return Invalid("Giá vốn không hợp lệ.");
            var previous = product.PurchasePrice;
            product.ChangeStoreCost(request.PurchasePrice!.Value);
            return await SaveAsync(product, actor, "Cost", previous?.ToString(CultureInfo.InvariantCulture),
                product.PurchasePrice?.ToString(CultureInfo.InvariantCulture), reason, ct);
        }
        var label = request.Action switch
        {
            "Cancel" => "Nhập nhầm",
            "Damaged" => "Hư hỏng",
            "Lost" => "Thất lạc",
            _ => null
        };
        if (label is null || reason.Length + label.Length > 997) return Invalid("Kiểm tra loại điều chỉnh và độ dài lý do.");
        var previousStatus = product.Status;
        product.Status = ProductStatus.Cancelled;
        db.ProductStatusHistories.Add(new ProductStatusHistory
        {
            ProductId = id,
            PreviousStatus = previousStatus,
            NewStatus = product.Status,
            ChangedByAccountId = actor,
            Reason = $"{label} — {reason}"
        });
        return await SaveAsync(product, actor, "Status", previousStatus.ToString(), product.Status.ToString(), reason, ct);
    }
}
