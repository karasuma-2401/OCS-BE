using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OCS.Api.Consts;
using OCS.Api.Context;
using OCS.Api.Context.Interceptors;
using OCS.Api.Context.Seeds;
using OCS.Api.Entities;
using OCS.Api.Models.Reports;
using OCS.Api.Services;

namespace OCS.Api.IntegrationTests;

public sealed class FullShopSeederTests
{
    private static AppDbContext NewAuditedDb()
    {
        var auditContext = new SystemAuditContext();
        auditContext.Initialize("FullShopSeedV2");
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .AddInterceptors(
                new TimestampSaveChangesInterceptor(),
                new AuditSaveChangesInterceptor(auditContext))
            .Options;
        return new AppDbContext(options);
    }

    private static Dictionary<string, string> TestPasswords() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["admin"] = "Admin#SeedDemo2026!",
        ["manager"] = "Manager#SeedDemo2026!",
        ["staff"] = "Staff#SeedDemo2026!",
        ["customer"] = "Customer#SeedDemo2026!"
    };

    private static Dictionary<int, ProductPhotoSet> TestPhotos() =>
        Enumerable.Range(1, 32).ToDictionary(
            n => n,
            n => new ProductPhotoSet(
                $"/api/storage/products/seed/BC-{n:D4}-{new string('a', 64)}.jpg",
                $"/api/storage/products/seed/BC-{n:D4}-d1-{new string('b', 64)}.jpg",
                $"/api/storage/products/seed/BC-{n:D4}-d2-{new string('c', 64)}.jpg"));

    [Fact]
    public async Task CreateShopPopulatesConsistentFullDemoDataAndSevenDayReports()
    {
        await using var db = NewAuditedDb();
        await db.Database.EnsureCreatedAsync();
        var seeder = new FullShopSeeder(db);
        await seeder.CreateShopAsync(TestPasswords(), TestPhotos(), CancellationToken.None);

        // Admin receives full account management + expiry view permissions
        var adminPermissionCodes = await db.RolePermissions
            .Where(rp => rp.RoleId == OCS.Api.Entities.Role.AdminRoleId)
            .Select(rp => rp.Permission.Code)
            .ToListAsync();
        foreach (var code in new[]
        {
            "accounts.create", "accounts.update", "accounts.status",
            "accounts.history", "accounts.reset-password",
            "expiry.read", "expiry.mark-unclaimed"
        })
        {
            Assert.Contains(code, adminPermissionCodes);
        }

        // Core counts matching docs/sql/full-shop-check.sql
        Assert.Equal(13, await db.Accounts.CountAsync());
        Assert.Equal(4, await db.Accounts.CountAsync(a => a.PasswordHash != null && a.EmailVerifiedAt != null));
        Assert.Equal(6, await db.AppointmentTimeSlots.CountAsync(s => s.IsActive));
        Assert.Equal(14, await db.Appointments.CountAsync());
        Assert.Equal(21, await db.Brands.CountAsync(b => b.IsActive));
        Assert.Equal(9, await db.ConsignmentContracts.CountAsync());
        Assert.Equal(60, await db.Products.CountAsync());
        Assert.Equal(18, await db.Products.CountAsync(p => p.Status == ProductStatus.Sold));
        Assert.Equal(12, await db.BuyoutInspections.CountAsync());
        Assert.Equal(10, await db.Buyouts.CountAsync(b => b.PaidAt != null));
        Assert.Equal(11, await db.SaleInvoices.CountAsync(i => i.PaymentStatus == InvoicePaymentStatus.Paid));
        Assert.Equal(3, await db.ExpiryProcessings.CountAsync());
        Assert.Equal(1, await db.DonationReceipts.CountAsync());
        Assert.Equal(3, await db.IncidentReports.CountAsync());
        Assert.Equal(3, await db.EarlyWithdrawals.CountAsync());
        Assert.Equal(12, await db.Notifications.CountAsync());
        Assert.True(await db.AuditLogs.AnyAsync(a => a.Source == "FullShopSeedV2"));

        // Verify all generated codes follow production source generators exactly
        var allProducts = await db.Products.ToListAsync();
        Assert.Equal(60, allProducts.Select(p => p.Barcode).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(allProducts, p =>
        {
            var expectedPrefix = p.SourceType switch
            {
                ProductSourceType.Consignment => "OCS",
                ProductSourceType.Buyout => "BO",
                ProductSourceType.StoreOwned => "SO",
                _ => throw new InvalidOperationException()
            };
            Assert.Matches($"^{expectedPrefix}-\\d{{6}}-\\d{{4}}$", p.Barcode);
        });
        Assert.All(await db.ConsignmentContracts.ToListAsync(), c => Assert.Matches(@"^HD-\d{8}-\d{3}$", c.ContractNumber));
        Assert.All(await db.Appointments.ToListAsync(), a => Assert.Matches(@"^APT-\d{6}-\d{4}$", a.TrackingNumber ?? ""));
        Assert.All(await db.Buyouts.ToListAsync(), b => Assert.Matches(@"^BO-\d{8}-\d{4}$", b.BuyoutNumber));
        Assert.All(await db.SaleInvoices.ToListAsync(), i => Assert.Matches(@"^INV\d{17}$", i.InvoiceNumber));
        Assert.All(await db.Payouts.ToListAsync(), p => Assert.Matches(@"^PO-\d{14}-[a-f0-9]{10}$", p.PayoutNumber));
        Assert.All(await db.DonationReceipts.ToListAsync(), r => Assert.Matches(@"^QG-[a-f0-9]{32}$", r.ReceiptNumber));

        // Storefront visibility & 3 images per product (1 Cover + 2 Detail)
        var visibleStorefront = await db.Products
            .Include(p => p.Category).Include(p => p.Brand).Include(p => p.Images)
            .Where(p => p.Status == ProductStatus.OnSale && !p.IsReservedForWithdrawal &&
                        p.Category.IsActive && p.Brand.IsActive)
            .ToListAsync();
        Assert.Equal(32, visibleStorefront.Count);
        Assert.All(visibleStorefront, p =>
        {
            Assert.Equal(1, p.Images.Count(i => i.ImageType == ProductImageType.Cover));
            Assert.Equal(2, p.Images.Count(i => i.ImageType == ProductImageType.Detail));
        });
        Assert.Equal(96, await db.ProductImages.Select(i => i.Url).Distinct().CountAsync());

        // Price >= 500k and pants sizes 29..32 filter coverage
        Assert.True(visibleStorefront.Count(p => p.ListedPrice >= 500_000m) >= 4);
        foreach (var size in new[] { "29", "30", "31", "32", "S", "M", "L", "XL", "FreeSize" })
        {
            Assert.Contains(visibleStorefront, p => p.Size == size);
        }

        // Contract document snapshots match ActualItemCount
        var docs = await db.ContractDocuments.Include(d => d.Contract).ThenInclude(c => c.Products).ToListAsync();
        Assert.Equal(9, docs.Count);
        Assert.All(docs, d =>
        {
            using var json = JsonDocument.Parse(d.Content);
            var snapshotCount = json.RootElement.GetProperty("products").GetArrayLength();
            Assert.Equal(d.Contract.ActualItemCount, snapshotCount);
            Assert.Equal(d.Contract.Products.Count, d.Contract.ActualItemCount);
        });

        // Mẫu hợp đồng 10 điều được áp dụng ngay và mọi hợp đồng mẫu dùng nội dung đó
        var template = Assert.Single(await db.ContractTemplates.ToListAsync());
        Assert.True(template.IsActive);
        Assert.Equal("HỢP ĐỒNG KÝ GỬI HÀNG THỜI TRANG", template.Title);
        var content = ContractContent.Parse(template.ContentJson)!;
        // Các trường cửa hàng do migration tạo nên DB trong bộ nhớ không có sẵn.
        var storeFields = new[] { "store.name", "store.address", "store.phone", "store.taxCode", "store.place" }.Select(key => new ContractField { Key = key }).ToList();
        Assert.Null(ContractContent.Validate(content, storeFields));
        Assert.Empty(ContractContent.Missing(content));
        Assert.All(docs, d =>
        {
            Assert.Equal(template.Title, d.Contract.TemplateTitleSnapshot);
            Assert.Contains("tỷ lệ phí rút sớm 10% trên hợp đồng", d.Terms);
            Assert.Contains("ĐIỀU 10. ĐIỀU KHOẢN CHUNG", d.Terms);
        });

        // Accounting & payout totals
        Assert.Equal(4_208_500m, await db.FinancialTransactions.Where(t => t.Type == FinancialTransactionType.Income).SumAsync(t => t.Amount));
        Assert.Equal(2_538_500m, await db.FinancialTransactions.Where(t => t.Type == FinancialTransactionType.Expense).SumAsync(t => t.Amount));
        Assert.Equal(285_000m, await db.Payouts.Where(p => p.Status == PayoutStatus.Pending).SumAsync(p => p.TotalAmount));
        Assert.Equal(427_500m, await db.Payouts.Where(p => p.Status == PayoutStatus.Approved).SumAsync(p => p.TotalAmount));
        Assert.Equal(386_250m, await db.Payouts.Where(p => p.Status == PayoutStatus.Transferred).SumAsync(p => p.TotalAmount));
        Assert.Equal(777_250m, await db.Payouts.Where(p => p.Status == PayoutStatus.Completed).SumAsync(p => p.TotalAmount));

        // 7-day default Reports overview immediately populated
        var reportService = new ReportService(db, TimeProvider.System);
        var overviewResult = await reportService.GetOverviewAsync(new ReportFilterRequest(), CancellationToken.None);
        Assert.True(overviewResult.IsSuccess);
        var overview = overviewResult.Data!;
        Assert.Equal(4_190_000m, overview.PosRevenue);
        Assert.Equal(11, overview.PosInvoiceCount);
        Assert.Equal(287_750m, overview.CompletedCommission);
        Assert.Equal(1_375_000m, overview.BuyoutPurchaseCost);
        Assert.Equal(385_000m, overview.BuyoutResaleProfit);
        Assert.Equal(315_000m, overview.StoreProfit);

        // Customer ngoc@gmail.com sees both Transferred & Completed payouts in /my-payouts
        var settlementService = new SettlementService(db, TimeProvider.System, null!);
        var customerPayouts = await settlementService.CustomerPayoutsAsync(
            Guid.Parse("10000000-0000-0000-0000-000000000004"), CancellationToken.None);
        Assert.True(customerPayouts.IsSuccess);
        Assert.Equal(2, customerPayouts.Data!.Count);
        Assert.Contains(customerPayouts.Data!, p => p.Status == "Transferred" && p.TotalAmount == 386_250m);
        Assert.Contains(customerPayouts.Data!, p => p.Status == "Completed" && p.TotalAmount == 446_250m);

        // Contract 7 (Id 50-07) is ready for live final settlement creation
        var contracts = await settlementService.ContractsAsync(CancellationToken.None);
        Assert.True(contracts.IsSuccess);
        var readyContract = Assert.Single(contracts.Data!, c => c.ContractId == Guid.Parse("50000000-0000-0000-0000-000000000007"));
        Assert.Equal("ReadyFinal", readyContract.EligibilityKind);
        Assert.Equal(435_000m, readyContract.EligiblePayoutAmount);

        // Stock count covers goods of every source still in the shop, and staff can run it
        var stockCount = await new InventoryService(db).StockCountAsync(CancellationToken.None);
        Assert.Equal(38, stockCount.Count);
        Assert.Equal(27, stockCount.Count(x => x.SourceType == "Consignment"));
        Assert.Equal(7, stockCount.Count(x => x.SourceType == "Buyout"));
        Assert.Equal(4, stockCount.Count(x => x.SourceType == "StoreOwned"));
        Assert.Single(stockCount, x => x.Status == "Expired");
        Assert.Equal(2, stockCount.Count(x => x.Status == "IncidentPending"));
        Assert.True(await db.RolePermissions.AnyAsync(x =>
            x.RoleId == OCS.Api.Entities.Role.StaffRoleId && x.Permission.Code == "products.stock-count"));

        // Notifications should reference generated codes, never legacy V2-/LS-/KG-SG-/MD-SG-/CT-SG- prefixes
        var notifications = await db.Notifications.ToListAsync();
        Assert.All(notifications, n =>
            Assert.DoesNotMatch(new Regex(@"\b(V2|LS|KG-SG|MD-SG|CT-SG)-"), n.Content));
    }
}
