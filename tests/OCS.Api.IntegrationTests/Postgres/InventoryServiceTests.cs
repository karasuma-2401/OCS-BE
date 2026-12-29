using Microsoft.EntityFrameworkCore;
using OCS.Api.Consts;
using OCS.Api.Context;
using OCS.Api.Entities;
using OCS.Api.Models.Products;
using OCS.Api.Services;
using Npgsql;
using Microsoft.AspNetCore.Authorization;
using OCS.Api.Authorization;
using OCS.Api.Controllers;

namespace OCS.Api.IntegrationTests;

public sealed class InventoryServiceTests
{
    [Theory]
    [InlineData(nameof(InventoryController.Intake), PermissionCatalog.StoreInventory)]
    [InlineData(nameof(InventoryController.StoreOptions), PermissionCatalog.StoreInventory)]
    [InlineData(nameof(InventoryController.StockCount), PermissionCatalog.StockCount)]
    [InlineData(nameof(InventoryController.AdjustStore), PermissionCatalog.StoreInventory)]
    [InlineData(nameof(InventoryController.List), PermissionCatalog.ProductsRead)]
    [InlineData(nameof(InventoryController.Summary), PermissionCatalog.ProductsRead)]
    [InlineData(nameof(InventoryController.Detail), PermissionCatalog.ProductsRead)]
    [InlineData(nameof(InventoryController.Review), PermissionCatalog.ProductsApprove)]
    [InlineData(nameof(InventoryController.Resubmit), PermissionCatalog.ProductsCreate)]
    [InlineData(nameof(InventoryController.Offer), PermissionCatalog.ProductsOffer)]
    [InlineData(nameof(InventoryController.BulkOffer), PermissionCatalog.ProductsOffer)]
    [InlineData(nameof(InventoryController.ChangeLocation), PermissionCatalog.ProductsLocation)]
    [InlineData(nameof(InventoryController.BulkChangeLocation), PermissionCatalog.ProductsLocation)]
    [InlineData(nameof(InventoryController.CreateLocation), PermissionCatalog.ProductsLocationsManage)]
    [InlineData(nameof(InventoryController.ChangePrice), PermissionCatalog.ProductsPrice)]
    [InlineData(nameof(InventoryController.ChangeDetails), PermissionCatalog.ProductsCreate)]
    [InlineData(nameof(InventoryController.ChangeImages), PermissionCatalog.ProductsCreate)]
    public void InventoryEndpointRequiresItsOwnPermission(string method, string permission)
    {
        var action = typeof(InventoryController).GetMethod(method)!;
        Assert.Contains(action.GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>(),
            attribute => attribute.Policy == permission);
    }

    private static async Task<(AppDbContext Db, Product Product, InventoryService Service)> SetupConsignment()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new AppDbContext(options);
        var brand = new Brand { Name = "Brand", DefaultCommissionRate = 20 };
        var category = new Category { Name = "Áo" };
        var contract = new ConsignmentContract { SignedAt = DateTimeOffset.UtcNow.AddDays(-1), EndsAt = DateTimeOffset.UtcNow.AddDays(30), Status = ConsignmentContractStatus.Active };
        var location = new StorageLocation { Code = "A1", Name = "Kệ A" };
        var product = new Product { Name = "Áo", Barcode = "123", Size = "M", BrandId = brand.Id, CategoryId = category.Id, StorageLocationId = location.Id };
        product.AssignConsignmentTerms(contract.Id, 150000, brand);
        db.AddRange(brand, category, contract, location, product);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        return (db, product, new InventoryService(db));
    }

    [Fact]
    public async Task ConsignmentCanBeOfferedWithoutInventoryApprovalOrManualEvidence()
    {
        var (db, product, service) = await SetupConsignment();
        await using (db)
        {
            var actor = Guid.NewGuid();
            Assert.False((await service.OfferAsync(product.Id, actor, new(Guid.Empty), default)).IsSuccess);
            var offered = await service.OfferAsync(product.Id, actor, new(product.InventoryVersion), default);
            Assert.True(offered.IsSuccess);
            Assert.Equal("OnSale", offered.Data!.Status);
            Assert.NotEqual(product.InventoryVersion, offered.Data.Version);
            Assert.Single(await db.InventoryEvents.ToListAsync(), x => x.Action == "Status" && x.ActorAccountId == actor);
            Assert.Equal(1, await db.ProductStatusHistories.CountAsync());
            var saved = await db.Products.SingleAsync(x => x.Id == product.Id);
            Assert.Equal(ProductApprovalStatus.Pending, saved.ApprovalStatus);
            Assert.Null(saved.AgreementEvidence);
            Assert.Equal(150000, saved.AgreedListedPrice);
            Assert.Throws<InvalidOperationException>(() => saved.ListedPrice = 100000);
            Assert.False((await service.OfferAsync(product.Id, actor, new(offered.Data.Version), default)).IsSuccess);
        }
    }

    [Fact]
    public async Task ActiveProductDetailsCanBeEditedWithVersionAndAuditButSoldProductCannot()
    {
        var (db, product, service) = await SetupConsignment();
        await using (db)
        {
            var actor = Guid.NewGuid();
            var approved = await service.ReviewAsync(product.Id, actor, new(product.InventoryVersion, true, null, 150000, "Hợp đồng 01"), default);
            Assert.True(approved.IsSuccess);
            var offered = await service.OfferAsync(product.Id, actor, new(approved.Data!.Version), default);
            Assert.True(offered.IsSuccess);
            var outdated = await service.ChangeInfoAsync(product.Id, actor, new(approved.Data.Version, "Tên cũ", "M", null, 90), default);
            Assert.False(outdated.IsSuccess);
            var updated = await service.ChangeInfoAsync(product.Id, actor, new(offered.Data!.Version, "Áo mới", "L", "Tình trạng tốt", 90), default);
            Assert.True(updated.IsSuccess);
            Assert.Equal("Áo mới", updated.Data!.Name);
            Assert.Equal("OnSale", updated.Data.Status);
            Assert.Equal(150000, updated.Data.ListedPrice);
            Assert.NotEqual(offered.Data.Version, updated.Data.Version);
            Assert.Contains(await db.InventoryEvents.ToListAsync(), entry => entry.Action == "Details" && entry.ActorAccountId == actor);
            var tracked = await db.Products.SingleAsync(x => x.Id == product.Id);
            tracked.Status = ProductStatus.Sold;
            await db.SaveChangesAsync();
            var denied = await service.ChangeInfoAsync(product.Id, actor, new(updated.Data.Version, "Không được sửa", "L", null, 90), default);
            Assert.False(denied.IsSuccess);
            Assert.Equal("Áo mới", tracked.Name);
        }
    }

    [Theory]
    [InlineData("missing-location")]
    [InlineData("inactive-location")]
    [InlineData("expired-contract")]
    [InlineData("future-contract")]
    [InlineData("inactive-contract")]
    [InlineData("inactive-brand")]
    [InlineData("inactive-category")]
    [InlineData("rejected")]
    [InlineData("sold")]
    [InlineData("stale-version")]
    public async Task IndividualAndBulkOffersPreserveEligibilityChecks(string scenario)
    {
        var (db, product, service) = await SetupConsignment();
        await using (db)
        {
            var saved = await db.Products.Include(x => x.StorageLocation).Include(x => x.ConsignmentContract)
                .Include(x => x.Brand).Include(x => x.Category).SingleAsync();
            switch (scenario)
            {
                case "missing-location": saved.StorageLocationId = null; saved.StorageLocation = null; break;
                case "inactive-location": saved.StorageLocation!.IsActive = false; break;
                case "expired-contract": saved.ConsignmentContract!.EndsAt = DateTimeOffset.UtcNow.AddDays(-1); break;
                case "future-contract": saved.ConsignmentContract!.SignedAt = DateTimeOffset.UtcNow.AddDays(1); break;
                case "inactive-contract": saved.ConsignmentContract!.Status = ConsignmentContractStatus.Cancelled; break;
                case "inactive-brand": saved.Brand.IsActive = false; break;
                case "inactive-category": saved.Category.IsActive = false; break;
                case "rejected": saved.ApprovalStatus = ProductApprovalStatus.Rejected; break;
                case "sold": saved.Status = ProductStatus.Sold; break;
                case "stale-version": saved.InventoryVersion = Guid.NewGuid(); break;
            }
            await db.SaveChangesAsync();
            var actor = Guid.NewGuid();
            Assert.False((await service.OfferAsync(product.Id, actor, new(product.InventoryVersion), default)).IsSuccess);
            var bulk = await service.BulkOfferAsync(actor, new([new(product.Id, product.InventoryVersion)]), default);
            Assert.True(bulk.IsSuccess);
            Assert.Equal(0, bulk.Data!.SucceededCount);
            Assert.Single(bulk.Data.Failures);
            Assert.Empty(db.InventoryEvents);
            Assert.Empty(db.ProductStatusHistories);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BuyoutOfferRequiresValidPurchaseButNoInventoryApproval(bool bulk)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new AppDbContext(options);
        var brand = new Brand { Name = "Brand" };
        var category = new Category { Name = "Áo" };
        var location = new StorageLocation { Code = "B1", Name = "Kệ B" };
        var buyout = new Buyout { Status = BuyoutStatus.Pending };
        var product = new Product { Name = "Áo", Barcode = "BUY-01", Size = "M", BrandId = brand.Id, CategoryId = category.Id, StorageLocationId = location.Id };
        product.AssignBuyoutTerms(buyout.Id, 200000, 100000);
        db.AddRange(brand, category, location, buyout, product);
        await db.SaveChangesAsync();
        var service = new InventoryService(db);
        var actor = Guid.NewGuid();
        async Task<bool> Offer() => bulk
            ? (await service.BulkOfferAsync(actor, new([new(product.Id, product.InventoryVersion)]), default)).Data!.SucceededCount == 1
            : (await service.OfferAsync(product.Id, actor, new(product.InventoryVersion), default)).IsSuccess;
        Assert.False(await Offer());
        buyout.Status = BuyoutStatus.Approved;
        await db.SaveChangesAsync();
        Assert.False(await Offer());
        buyout.IsAutoApproved = true;
        await db.SaveChangesAsync();
        Assert.True(await Offer());
        Assert.Equal(ProductStatus.OnSale, product.Status);
        Assert.Equal(ProductApprovalStatus.Pending, product.ApprovalStatus);
        Assert.Single(db.InventoryEvents);
        Assert.Single(db.ProductStatusHistories);
    }

    [Fact]
    public async Task RejectionIsNotSupportedAndLegacyRejectedProductsCanBeResubmitted()
    {
        var (db, product, service) = await SetupConsignment();
        await using (db)
        {
            var actor = Guid.NewGuid();
            var noReason = await service.ReviewAsync(product.Id, actor, new(product.InventoryVersion, false, null, null, null), default);
            Assert.False(noReason.IsSuccess);
            var rejected = await service.ReviewAsync(product.Id, actor, new(product.InventoryVersion, false, "Cần bổ sung ảnh", null, null), default);
            Assert.False(rejected.IsSuccess);
            Assert.Equal(ProductApprovalStatus.Pending, (await db.Products.SingleAsync()).ApprovalStatus);
            Assert.Empty(db.InventoryEvents);

            var existing = await db.Products.SingleAsync();
            existing.ApprovalStatus = ProductApprovalStatus.Rejected;
            existing.InventoryVersion = Guid.NewGuid();
            await db.SaveChangesAsync();
            var stale = await service.ResubmitAsync(product.Id, actor, new(product.InventoryVersion), default);
            Assert.False(stale.IsSuccess);
            var resubmitted = await service.ResubmitAsync(product.Id, actor, new(existing.InventoryVersion), default);
            Assert.True(resubmitted.IsSuccess);
            Assert.Equal("Pending", resubmitted.Data!.ApprovalStatus);
            Assert.Single(db.InventoryEvents);
        }
    }

    [Fact]
    public async Task BuyoutMustBeApprovedBeforeReviewAndPriceChangesAreAudited()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new AppDbContext(options);
        var brand = new Brand { Name = "Brand" };
        var category = new Category { Name = "Áo" };
        var buyout = new Buyout { Status = BuyoutStatus.Pending };
        var product = new Product { Name = "Áo", Barcode = "B01", Size = "M", BrandId = brand.Id, CategoryId = category.Id };
        product.AssignBuyoutTerms(buyout.Id, 200000, 100000);
        db.AddRange(brand, category, buyout, product);
        await db.SaveChangesAsync();
        var service = new InventoryService(db);
        var actor = Guid.NewGuid();
        Assert.False((await service.ReviewAsync(product.Id, actor, new(product.InventoryVersion, true, null, null, null), default)).IsSuccess);
        buyout.Status = BuyoutStatus.Approved;
        buyout.ApprovedByEmployeeId = Guid.NewGuid();
        await db.SaveChangesAsync();
        var changed = await service.ChangePriceAsync(product.Id, actor, new(product.InventoryVersion, 250000, "Điều chỉnh giá"), default);
        Assert.True(changed.IsSuccess);
        var entry = await db.InventoryEvents.SingleAsync();
        Assert.Equal("200000", entry.PreviousValue);
        Assert.Equal("250000", entry.NewValue);
        Assert.Equal(100000, product.PurchasePrice);
    }

    [PostgresFact]
    public async Task MigrationCreatesPendingDefaultAndInventoryPermissions()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var connection = await database.OpenAsync();
        await using var command = new NpgsqlCommand("""
            SELECT column_default FROM information_schema.columns
            WHERE table_schema = 'public' AND table_name = 'Products' AND column_name = 'ApprovalStatus'
            """, connection);
        Assert.Contains("Pending", (string)(await command.ExecuteScalarAsync())!);
        command.CommandText = """
            SELECT column_default FROM information_schema.columns
            WHERE table_schema = 'public' AND table_name = 'Products' AND column_name = 'InventoryVersion'
            """;
        Assert.Contains("gen_random_uuid", (string)(await command.ExecuteScalarAsync())!);
        command.CommandText = "SELECT count(*) FROM \"Permissions\" WHERE \"Code\" LIKE 'products.%'";
        Assert.True((long)(await command.ExecuteScalarAsync())! >= 7);
        command.CommandText = "SELECT to_regclass('\"InventoryEvents\"') IS NOT NULL";
        Assert.True((bool)(await command.ExecuteScalarAsync())!);
        command.CommandText = """
            SELECT count(*) FROM "RolePermissions"
            WHERE "RoleId" = '20000000-0000-0000-0000-000000000002'
              AND "PermissionId" = '30000000-0000-0000-0000-000000000027'
            """;
        Assert.Equal(1L, (long)(await command.ExecuteScalarAsync())!);
    }

    [PostgresFact]
    public async Task ApprovedBuyoutCanBeOfferedAndConcurrentWritesConflictInPostgres()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Context();
        var customerAccount = new Account { AccountType = AccountType.Customer, FullName = "Customer", PhoneNumber = "0900000001" };
        var employeeAccount = new Account { AccountType = AccountType.Internal, FullName = "Employee", PhoneNumber = "0900000002", Username = "inventory-test" };
        var customer = new CustomerProfile { Id = customerAccount.Id, Account = customerAccount };
        var employee = new EmployeeProfile { Id = employeeAccount.Id, Account = employeeAccount, JobTitle = "Manager", HiredOn = DateOnly.FromDateTime(DateTime.UtcNow) };
        var brand = new Brand { Name = "Inventory test" };
        var category = new Category { Name = "Inventory test" };
        var location = new StorageLocation { Code = "T01", Name = "Test shelf" };
        var buyout = new Buyout
        {
            BuyoutNumber = "TEST-1",
            CustomerId = customer.Id,
            CreatedByEmployeeId = employee.Id,
            ApprovedByEmployeeId = employee.Id,
            Status = BuyoutStatus.Approved,
            TotalPurchasePrice = 100000
        };
        var contract = new ConsignmentContract
        {
            ContractNumber = "TEST-CONTRACT-1",
            CustomerId = customer.Id,
            CreatedByEmployeeId = employee.Id,
            SignedAt = DateTimeOffset.UtcNow.AddDays(-1),
            EndsAt = DateTimeOffset.UtcNow.AddDays(30)
        };
        var product = new Product
        {
            Name = "Test item",
            Barcode = "TEST-BARCODE",
            Size = "M",
            BrandId = brand.Id,
            CategoryId = category.Id,
            StorageLocationId = location.Id
        };
        product.AssignBuyoutTerms(buyout.Id, 200000, 100000);
        var consignment = new Product
        {
            Name = "Consignment",
            Barcode = "TEST-CONSIGNMENT",
            Size = "S",
            BrandId = brand.Id,
            CategoryId = category.Id,
            StorageLocationId = location.Id
        };
        consignment.AssignConsignmentTerms(contract.Id, 300000, brand);
        db.AddRange(customerAccount, employeeAccount, customer, employee, brand, category, location, buyout, contract, product, consignment);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var service = new InventoryService(db);
        var offered = await service.OfferAsync(product.Id, employee.Id, new(product.InventoryVersion), default);
        Assert.True(offered.IsSuccess);
        var detail = await service.DetailAsync(product.Id, default);
        Assert.Equal("OnSale", detail.Data!.Product.Status);
        Assert.Single(detail.Data.History);
        Assert.True((await service.OfferAsync(consignment.Id, employee.Id, new(consignment.InventoryVersion), default)).IsSuccess);

        await using var first = database.Context();
        await using var second = database.Context();
        var firstProduct = await first.Products.SingleAsync(x => x.Id == product.Id);
        var secondProduct = await second.Products.SingleAsync(x => x.Id == product.Id);
        firstProduct.InventoryVersion = Guid.NewGuid();
        secondProduct.InventoryVersion = Guid.NewGuid();
        await first.SaveChangesAsync();
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
    }

    [Fact]
    public async Task SummaryFiltersAndBulkOperationsWorkWithPermissionsAndConcurrency()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new AppDbContext(options);
        var brand = new Brand { Name = "LinenBrand", DefaultCommissionRate = 20 };
        var category = new Category { Name = "Áo" };
        var contract = new ConsignmentContract { SignedAt = DateTimeOffset.UtcNow.AddDays(-1), EndsAt = DateTimeOffset.UtcNow.AddDays(30), Status = ConsignmentContractStatus.Active };
        var buyout = new Buyout { Status = BuyoutStatus.Approved, ApprovedByEmployeeId = Guid.NewGuid() };
        var shelf = new StorageLocation { Code = "K-01", Name = "Kệ 01" };

        var p1 = new Product { Name = "Áo sơ mi", Barcode = "OCS-001", Size = "M", ConditionPercentage = 95, BrandId = brand.Id, CategoryId = category.Id };
        p1.AssignConsignmentTerms(contract.Id, 200000, brand);
        var p2 = new Product { Name = "Chân váy", Barcode = "OCS-002", Size = "S", ConditionPercentage = 80, BrandId = brand.Id, CategoryId = category.Id, ApprovalStatus = ProductApprovalStatus.Approved };
        p2.AssignBuyoutTerms(buyout.Id, 150000, 80000);
        db.AddRange(brand, category, contract, buyout, shelf, p1, p2);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var service = new InventoryService(db);
        var summary = await service.SummaryAsync(default);
        Assert.Equal(2, summary.TotalCount);
        Assert.Equal(1, summary.PendingApprovalCount);
        Assert.Equal(2, summary.ReadyToOfferCount);
        Assert.Equal(2, summary.PendingProcessingCount);
        Assert.Equal(2, summary.UnassignedLocationCount);

        var unassigned = await service.ListAsync(new InventoryQuery(UnassignedLocation: true, SourceType: "Buyout"), default);
        Assert.True(unassigned.IsSuccess);
        Assert.Single(unassigned.Data!.Items);
        Assert.Equal(p2.Id, unassigned.Data.Items[0].Id);

        var actor = Guid.NewGuid();
        var bulkLoc = await service.BulkChangeLocationAsync(actor, new([new(p1.Id, p1.InventoryVersion), new(p2.Id, p2.InventoryVersion)], shelf.Id), default);
        Assert.True(bulkLoc.IsSuccess);
        Assert.Equal(2, bulkLoc.Data!.SucceededCount);
        Assert.Empty(bulkLoc.Data.Failures);

        var locations = await service.LocationsAsync(default);
        Assert.Equal(2, locations.Single(x => x.Id == shelf.Id).ProductCount);

        var refreshed = await service.ListAsync(new InventoryQuery(Sort: "price_asc"), default);
        var items = refreshed.Data!.Items;
        Assert.Equal(p2.Id, items[0].Id);

        var bulkOffer = await service.BulkOfferAsync(actor, new([new(items[0].Id, items[0].Version), new(items[1].Id, items[1].Version)]), default);
        Assert.True(bulkOffer.IsSuccess);
        Assert.Equal(2, bulkOffer.Data!.SucceededCount);
        Assert.Empty(bulkOffer.Data.Failures);
    }

    [Fact]
    public async Task StoreIntakeIsAtomicAndKeepsConsignmentTermsSeparate()
    {
        var (db, existing, service) = await SetupConsignment();
        await using (db)
        {
            Assert.Contains(PermissionCatalog.StoreInventory, PermissionCatalog.DefaultsFor("Admin"));
            Assert.Contains(PermissionCatalog.StoreInventory, PermissionCatalog.DefaultsFor("Manager"));
            Assert.DoesNotContain(PermissionCatalog.StoreInventory, PermissionCatalog.DefaultsFor("Staff"));
            Assert.Contains(PermissionCatalog.StockCount, PermissionCatalog.DefaultsFor("Staff"));
            var actor = Guid.NewGuid();
            var item = new StoreIntakeItem("Áo", "M", existing.BrandId, existing.CategoryId, 95, 0, 120000, 2, null, "Đỏ", "Lụa", null, null);
            var request = new StoreIntakeRequest(Guid.NewGuid(), false, [item]);
            Assert.False((await service.IntakeAsync(actor, request with { Offer = true }, default)).IsSuccess);
            Assert.False((await service.IntakeAsync(actor, request with { Items = [item, item with { PurchasePrice = null }] }, default)).IsSuccess);
            Assert.False((await service.IntakeAsync(actor, request with { Items = [item with { Quantity = 101 }] }, default)).IsSuccess);
            Assert.False((await service.IntakeAsync(actor, request with { Items = [item with { Images = [new() { ContentType = "image/png", Data = "AA==" }] }] }, default)).IsSuccess);
            Assert.Single(await db.Products.ToListAsync());
            Assert.False((await service.AdjustStoreAsync(existing.Id, actor, new(existing.InventoryVersion, "Lost", "test", null), default)).IsSuccess);
            var batch = (await service.IntakeAsync(actor, request, default)).Data!;
            Assert.Equal(2, batch.Select(x => x.Barcode).Distinct().Count());
            Assert.False((await service.IntakeAsync(actor, request, default)).IsSuccess);
            Assert.Empty(await db.FinancialTransactions.ToListAsync());
            var count = await service.StockCountAsync(default);
            Assert.Equal(3, count.Count);
            Assert.Contains(count, x => x.Id == existing.Id && x.SourceType == "Consignment" && x.Status == existing.Status.ToString());
            Assert.Equal(2, count.Count(x => x.SourceType == "StoreOwned"));
            var product = batch[0];
            Assert.False((await service.OfferAsync(product.Id, actor, new(product.Version), default)).IsSuccess);
            Assert.False((await service.AdjustStoreAsync(product.Id, actor, new(product.Version, "Cancel", " ", null), default)).IsSuccess);
            var adjusted = (await service.AdjustStoreAsync(product.Id, actor, new(product.Version, "Cost", "Điều chỉnh", 50000), default)).Data!;
            var hidden = (await service.DetailAsync(product.Id, default)).Data!;
            Assert.Null(hidden.PurchasePrice);
            Assert.DoesNotContain(hidden.History, e => e.Action == "Cost");
            Assert.Equal(50000m, (await service.DetailAsync(product.Id, default, true)).Data!.PurchasePrice);
            Assert.False((await service.AdjustStoreAsync(product.Id, actor, new(product.Version, "Cancel", "Sai", null), default)).IsSuccess);
            Assert.True((await service.AdjustStoreAsync(product.Id, actor, new(adjusted.Version, "Damaged", "Rách", null), default)).IsSuccess);
            Assert.DoesNotContain(await service.StockCountAsync(default), x => x.Id == product.Id);
            foreach (var status in Enum.GetValues<ProductStatus>())
            {
                (await db.Products.SingleAsync(x => x.Id == existing.Id)).Status = status;
                await db.SaveChangesAsync();
                Assert.Equal(status is ProductStatus.PendingProcessing or ProductStatus.OnSale or ProductStatus.Expired or ProductStatus.IncidentPending,
                    (await service.StockCountAsync(default)).Any(x => x.Id == existing.Id));
            }
            var moved = (await service.ChangeLocationAsync(batch[1].Id, actor, new(batch[1].Version, existing.StorageLocationId!.Value), default)).Data!;
            Assert.True((await service.OfferAsync(moved.Id, actor, new(moved.Version), default)).IsSuccess);
        }
    }

    [Fact]
    public async Task StoreCashSaleFlowsToSeparateProfit()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await CheckStoreSale(db);
    }

    [PostgresFact]
    public async Task StoreSaleWorksWithMigratedConstraints()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Context();
        await CheckStoreSale(db);
    }

    private static async Task CheckStoreSale(AppDbContext db)
    {
        var account = new Account { AccountType = AccountType.Internal, FullName = "Employee", PhoneNumber = "0900000002", Username = "store-test" };
        var employee = new EmployeeProfile { Id = account.Id, Account = account, JobTitle = "Manager", HiredOn = DateOnly.FromDateTime(DateTime.UtcNow) };
        var brand = new Brand { Name = "Test" };
        var category = new Category { Name = "Category" };
        var shelf = new StorageLocation { Code = "A1", Name = "Shelf" };
        db.AddRange(account, employee, brand, category, shelf);
        await db.SaveChangesAsync();
        var service = new InventoryService(db);
        var item = new StoreIntakeItem("Áo", "M", brand.Id, category.Id, 90, 50000, 110000, 1, shelf.Id, "Đỏ", "Lụa", null, null);
        var product = Assert.Single((await service.IntakeAsync(account.Id, new(Guid.NewGuid(), true, [item]), default)).Data!);
        Assert.Equal("StoreOwned", product.SourceType);
        Assert.Null(product.SourceReference);
        Assert.Equal("OnSale", product.Status);
        Assert.True((await service.ChangePriceAsync(product.Id, account.Id, new(product.Version, 120000, "Giá mới"), default)).IsSuccess);
        db.ChangeTracker.Clear();
        var pos = new PosService(db);
        Assert.True((await pos.LookupPosProductAsync(product.Barcode)).Data!.CanAddToCart);
        var checkout = await pos.CheckoutCashAsync(account.Id, new([product.Id], 120000));
        Assert.True(checkout.IsSuccess, checkout.Error?.ToString());
        var sold = await db.Products.SingleAsync(x => x.Id == product.Id);
        Assert.Equal(ProductStatus.Sold, sold.Status);
        Assert.Null(sold.AgreedCommissionRate);
        Assert.False((await service.AdjustStoreAsync(product.Id, account.Id, new(sold.InventoryVersion, "Cost", "Sai", 0), default)).IsSuccess);
        Assert.False((await service.AdjustStoreAsync(product.Id, account.Id, new(sold.InventoryVersion, "Lost", "Sai", null), default)).IsSuccess);
        var report = (await new ReportService(db, TimeProvider.System).GetOverviewAsync(new(), default)).Data!;
        Assert.Equal(1, report.StoreSoldCount);
        Assert.Equal(120000, report.PosRevenue);
        Assert.Equal(120000, report.StoreRevenue);
        Assert.Equal(50000, report.StoreCost);
        Assert.Equal(70000, report.StoreProfit);
        Assert.Equal(0, report.BuyoutResaleProfit);
        Assert.Equal(0, report.CompletedCommission);
    }

    [Fact]
    public async Task ProductImagesCanBeAddedReorderedAndRemovedSafely()
    {
        var (db, product, service) = await SetupConsignment();
        await using (db)
        {
            var actor = Guid.NewGuid();
            var incidentImage = new ProductImage
            {
                Id = Guid.NewGuid(),
                ProductId = product.Id,
                Url = "/api/storage/inspections/20261228/incident.jpg",
                ImageType = ProductImageType.Incident,
                SortOrder = 0
            };
            db.ProductImages.Add(incidentImage);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            // Reject external/untrusted URL
            var invalid = await service.ChangeImagesAsync(product.Id, actor,
                new(product.InventoryVersion, [new(null, "https://evil.example/products/a.jpg")]), default);
            Assert.False(invalid.IsSuccess);

            // Add two uploaded images
            var added = await service.ChangeImagesAsync(product.Id, actor,
                new(product.InventoryVersion,
                [
                    new(null, "http://localhost:5204/api/storage/products/20261228/first.jpg"),
                    new(null, "/api/storage/products/20261228/second.png")
                ]), default);
            Assert.True(added.IsSuccess, added.Error?.ToString());
            Assert.Equal("/api/storage/products/20261228/first.jpg", added.Data!.Product.CoverImageUrl);
            Assert.Equal(2, added.Data.Images.Count);
            Assert.Equal("Cover", added.Data.Images[0].ImageType);
            Assert.Equal("Detail", added.Data.Images[1].ImageType);

            // Stale version fails
            var stale = await service.ChangeImagesAsync(product.Id, actor,
                new(product.InventoryVersion, []), default);
            Assert.False(stale.IsSuccess);

            // Promote second image to cover and drop first
            var secondId = added.Data.Images[1].Id;
            var reordered = await service.ChangeImagesAsync(product.Id, actor,
                new(added.Data.Product.Version,
                [
                    new(secondId, null),
                    new(null, "/api/storage/products/20261228/third.webp")
                ]), default);
            Assert.True(reordered.IsSuccess, reordered.Error?.ToString());
            Assert.Equal("/api/storage/products/20261228/second.png", reordered.Data!.Product.CoverImageUrl);
            Assert.Equal(2, reordered.Data.Images.Count);
            Assert.Equal(secondId, reordered.Data.Images[0].Id);
            Assert.Equal("Cover", reordered.Data.Images[0].ImageType);
            Assert.Equal("/api/storage/products/20261228/third.webp", reordered.Data.Images[1].Url);
            Assert.Equal("Detail", reordered.Data.Images[1].ImageType);

            // Incident image is untouched and history event is logged
            Assert.True(await db.ProductImages.AnyAsync(x => x.Id == incidentImage.Id && x.ImageType == ProductImageType.Incident));
            Assert.Contains(await db.InventoryEvents.ToListAsync(), x => x.Action == "Images" && x.ActorAccountId == actor);

            // Sold products cannot change images
            var tracked = await db.Products.SingleAsync(x => x.Id == product.Id);
            tracked.Status = ProductStatus.Sold;
            await db.SaveChangesAsync();
            var soldEdit = await service.ChangeImagesAsync(product.Id, actor,
                new(reordered.Data.Product.Version, []), default);
            Assert.False(soldEdit.IsSuccess);
        }
    }
}
