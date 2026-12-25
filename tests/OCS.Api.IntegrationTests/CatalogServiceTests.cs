using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using OCS.Api.Authorization;
using OCS.Api.Common;
using OCS.Api.Consts;
using OCS.Api.Context;
using OCS.Api.Controllers;
using OCS.Api.Entities;
using OCS.Api.Models.Catalogs;
using OCS.Api.Services;

namespace OCS.Api.IntegrationTests;

public sealed class CatalogServiceTests
{
    private static AppDbContext NewDb() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    [Theory]
    [InlineData(nameof(CatalogsController.List))]
    [InlineData(nameof(CatalogsController.Create))]
    [InlineData(nameof(CatalogsController.Update))]
    public void ManagingCatalogsRequiresItsOwnPermission(string method) =>
        Assert.Contains(typeof(CatalogsController).GetMethod(method)!.GetCustomAttributes(typeof(AuthorizeAttribute), true)
            .Cast<AuthorizeAttribute>(), attribute => attribute.Policy == PermissionCatalog.CatalogsManage);

    [Fact]
    public void EveryInternalRoleManagesCatalogsAndCustomersCannot()
    {
        foreach (var role in new[] { "Admin", "Manager", "Staff" })
        {
            Assert.Contains(PermissionCatalog.CatalogsManage, PermissionCatalog.DefaultsFor(role));
            Assert.True(PermissionCatalog.CanAssign(role, PermissionCatalog.CatalogsManage));
        }
        Assert.False(PermissionCatalog.CanAssign("Customer", PermissionCatalog.CatalogsManage));
    }

    [Theory]
    [InlineData("categories")]
    [InlineData("brands")]
    [InlineData("sizes")]
    [InlineData("materials")]
    public async Task CreateTrimsNameAndRejectsCaseInsensitiveDuplicates(string type)
    {
        await using var db = NewDb();
        var service = new CatalogService(db);

        var created = await service.SaveAsync(type, null, new("  Đồ   Da "), default);
        Assert.True(created.IsSuccess);
        Assert.Equal("Đồ Da", created.Data!.Name);

        var duplicate = await service.SaveAsync(type, null, new("đồ da"), default);
        Assert.Equal(ErrorType.Conflict, duplicate.Error!.Type);
        Assert.Single((await service.ListAsync(type, default)).Data!);
    }

    [Fact]
    public async Task QuickAddedBrandFollowsTierCommissionAndRejectsInvalidRates()
    {
        await using var db = NewDb();
        var service = new CatalogService(db);

        var brand = (await service.SaveAsync("brands", null, new("Levi's"), default)).Data!;
        Assert.Equal("NoBrand", brand.Tier);
        Assert.Equal(0m, brand.CommissionRate);

        Assert.False((await service.SaveAsync("brands", brand.Id, new("Levi's", true, "Commercial", 101m), default)).IsSuccess);
        Assert.False((await service.SaveAsync("brands", brand.Id, new("Levi's", true, "9"), default)).IsSuccess);
        var updated = await service.SaveAsync("brands", brand.Id, new("Levi's", true, "Commercial", 12.5m), default);
        Assert.Equal("Commercial", updated.Data!.Tier);
        Assert.Equal(12.5m, updated.Data.CommissionRate);
    }

    [Fact]
    public async Task InactiveItemsLeaveFormOptionsButStillBlockDuplicates()
    {
        await using var db = NewDb();
        var service = new CatalogService(db);
        var size = (await service.SaveAsync("sizes", null, new("XL"), default)).Data!;
        await service.SaveAsync("sizes", null, new("31"), default);

        Assert.True((await service.SaveAsync("sizes", size.Id, new("XL", false), default)).IsSuccess);
        Assert.Equal(["31"], (await service.OptionsAsync(default)).Sizes);
        Assert.Contains("ngưng dùng", (await service.SaveAsync("sizes", null, new("xl"), default)).Error!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ListCountsProductsByIdOrByText()
    {
        await using var db = NewDb();
        var brand = new Brand { Name = "Zara", Tier = BrandTier.Commercial };
        var category = new Category { Name = "Áo" };
        db.AddRange(brand, category, new ProductSize { Name = "M" }, new ProductSize { Name = "S" }, new ProductMaterial { Name = "Cotton" });
        db.AddRange(
            new Product { Name = "A", Barcode = "1", Size = "m", Material = "cotton", BrandId = brand.Id, CategoryId = category.Id },
            new Product { Name = "B", Barcode = "2", Size = "M", BrandId = brand.Id, CategoryId = category.Id });
        await db.SaveChangesAsync();
        var service = new CatalogService(db);

        Assert.Equal(2, (await service.ListAsync("brands", default)).Data!.Single().ProductCount);
        Assert.Equal(2, (await service.ListAsync("categories", default)).Data!.Single().ProductCount);
        Assert.Equal([2, 0], (await service.ListAsync("sizes", default)).Data!.Select(x => x.ProductCount));
        Assert.Equal(1, (await service.ListAsync("materials", default)).Data!.Single().ProductCount);
    }

    [Fact]
    public async Task UnknownTypeAndMissingItemAreNotFound()
    {
        await using var db = NewDb();
        var service = new CatalogService(db);
        Assert.Equal(ErrorType.NotFound, (await service.ListAsync("colors", default)).Error!.Type);
        Assert.Equal(ErrorType.NotFound, (await service.SaveAsync("sizes", Guid.NewGuid(), new("M"), default)).Error!.Type);
        Assert.Equal(ErrorType.Validation, (await service.SaveAsync("sizes", null, new(new string('1', 31)), default)).Error!.Type);
    }
}
