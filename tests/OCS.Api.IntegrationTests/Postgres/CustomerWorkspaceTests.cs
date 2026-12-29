using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OCS.Api.Authorization;
using OCS.Api.Consts;
using OCS.Api.Context;
using OCS.Api.Controllers;
using OCS.Api.Entities;
using OCS.Api.Models.Customers;
using OCS.Api.Services;

namespace OCS.Api.IntegrationTests;

public sealed class CustomerWorkspaceTests
{
    private static AppDbContext Database() => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private static Account Customer(string name, string phone = "0912345678") => new() { FullName = name, PhoneNumber = phone, Email = name + "@example.com", AccountType = AccountType.Customer, Status = AccountStatus.Active };

    [Fact]
    public async Task ExpiryHistoryLinksToProcessingRecordInsteadOfProduct()
    {
        await using var db = Database();
        var customer = Customer("Expiry"); db.Accounts.Add(customer);
        var contract = new ConsignmentContract { CustomerId = customer.Id }; db.ConsignmentContracts.Add(contract);
        var product = new Product { Name = "Expired coat" };
        product.AssignConsignmentTerms(contract.Id, 100, new Brand { Name = "Brand" });
        product.Status = ProductStatus.Expired; db.Products.Add(product);
        var processing = new ExpiryProcessing(); db.ExpiryProcessings.Add(processing);
        db.ExpiryProcessingItems.Add(new ExpiryProcessingItem { Product = product, ProductId = product.Id, ExpiryProcessing = processing, ExpiryProcessingId = processing.Id });
        await db.SaveChangesAsync();
        var result = await new CustomerWorkspaceService(db).HistoryAsync(customer.Id, "expiry", 1, 10, default);
        Assert.Equal(processing.Id, Assert.Single(result!.Items).Id);
    }

    [Fact]
    public async Task ActiveContractQuickFilterOnlyIncludesCustomersWithActiveContracts()
    {
        await using var db = Database();
        var active = Customer("Active"); var completed = Customer("Completed"); var empty = Customer("Empty");
        db.Accounts.AddRange(active, completed, empty);
        db.ConsignmentContracts.AddRange(new ConsignmentContract { CustomerId = active.Id, Status = ConsignmentContractStatus.Active }, new ConsignmentContract { CustomerId = completed.Id, Status = ConsignmentContractStatus.Completed });
        await db.SaveChangesAsync();
        var result = await new CustomerWorkspaceService(db).ListAsync(null, null, 1, 10, default, activeContract: true);
        Assert.Equal(active.Id, Assert.Single(result.Customers.Items).Id);
        Assert.Equal(1, result.Customers.TotalCount); Assert.Equal(1, result.ConsigningCustomers); Assert.Equal(3, result.TotalCustomers);
    }

    [Fact]
    public async Task DirectorySearchAndPaginationExcludeInternalAccounts()
    {
        await using var db = Database();
        db.Accounts.AddRange(Customer("First"), Customer("Second"), new Account { FullName = "Staff", AccountType = AccountType.Internal });
        await db.SaveChangesAsync();
        var service = new CustomerWorkspaceService(db);
        var directory = await service.ListAsync(null, null, 1, 1, default);
        Assert.Equal(2, directory.TotalCustomers); Assert.Equal(2, directory.Customers.TotalCount); Assert.Single(directory.Customers.Items);
        var search = await service.ListAsync("SECOND", AccountStatus.Active, 1, 10, default);
        Assert.Equal("Second", Assert.Single(search.Customers.Items).FullName);
        Assert.Null(await service.OverviewAsync(db.Accounts.Single(a => a.AccountType == AccountType.Internal).Id, default));
    }

    [Fact]
    public async Task OverviewSeparatesMoneyAndDoesNotIncludeOtherCustomersOrUnpaidSales()
    {
        await using var db = Database();
        var own = Customer("Own"); var other = Customer("Other"); db.Accounts.AddRange(own, other);
        var contract = new ConsignmentContract { CustomerId = own.Id };
        var foreign = new ConsignmentContract { CustomerId = other.Id }; db.ConsignmentContracts.AddRange(contract, foreign);
        var brand = new Brand { Name = "Test", DefaultCommissionRate = 20 };
        var product = new Product { Name = "Coat" }; product.AssignConsignmentTerms(contract.Id, 1000, brand); product.Status = ProductStatus.Sold;
        db.Products.Add(product);
        var paidInvoice = new SaleInvoice { PaymentStatus = InvoicePaymentStatus.Paid };
        db.SaleInvoices.Add(paidInvoice); db.SaleInvoiceLines.Add(new SaleInvoiceLine { SaleInvoice = paidInvoice, Product = product, SalePrice = 1000 });
        var unpaid = new Product { Name = "Unpaid" }; unpaid.AssignConsignmentTerms(contract.Id, 9000, brand); db.Products.Add(unpaid);
        var unpaidInvoice = new SaleInvoice { PaymentStatus = InvoicePaymentStatus.Unpaid }; db.SaleInvoices.Add(unpaidInvoice);
        db.SaleInvoiceLines.Add(new SaleInvoiceLine { SaleInvoice = unpaidInvoice, Product = unpaid, SalePrice = 9000 });
        var completed = new Payout { ConsignmentContract = contract, Status = PayoutStatus.Completed, TotalAmount = 800 };
        db.Payouts.AddRange(completed,
            new Payout { ConsignmentContract = contract, Status = PayoutStatus.Transferred, TotalAmount = 100 },
            new Payout { ConsignmentContract = contract, Status = PayoutStatus.Pending, TotalAmount = 50 },
            new Payout { ConsignmentContract = contract, Status = PayoutStatus.Rejected, TotalAmount = 9999 },
            new Payout { ConsignmentContract = foreign, Status = PayoutStatus.Completed, TotalAmount = 9999 });
        db.PayoutDetails.Add(new PayoutDetail { Payout = completed, Type = PayoutLineType.Compensation, Amount = 20 });
        db.Buyouts.AddRange(new Buyout { CustomerId = own.Id, PaidAt = DateTimeOffset.UtcNow, TotalPurchasePrice = 300 }, new Buyout { CustomerId = own.Id, TotalPurchasePrice = 999 });
        await db.SaveChangesAsync();
        var result = (await new CustomerWorkspaceService(db).OverviewAsync(own.Id, default))!;
        Assert.Equal(1000, result.Money.SalesRevenue); Assert.Equal(200, result.Money.Commission);
        Assert.Equal(800, result.Money.CompletedPayout); Assert.Equal(100, result.Money.TransferredPayout); Assert.Equal(50, result.Money.PendingPayout);
        Assert.Equal(300, result.Money.BuyoutPaid); Assert.Equal(20, result.Money.Compensation);
        Assert.Equal(2, result.ProductCount); Assert.Equal(1, result.ContractCount);
    }

    [Theory]
    [InlineData("contracts")]
    [InlineData("products")]
    [InlineData("payouts")]
    [InlineData("buyouts")]
    [InlineData("appointments")]
    [InlineData("withdrawals")]
    [InlineData("incidents")]
    [InlineData("expiry")]
    public void EveryHistoryQueryTranslatesToPostgresWithPaging(string kind)
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql("Host=localhost;Database=translation_only").Options);
        var service = new CustomerWorkspaceService(db);
        var query = (IQueryable<CustomerHistoryRow>)typeof(CustomerWorkspaceService).GetMethod("HistoryRows", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(service, [Guid.NewGuid(), kind])!;
        var sql = query.Skip(10).Take(10).ToQueryString();
        Assert.Contains("LIMIT", sql); Assert.Contains("ORDER BY", sql); Assert.Contains("CustomerId", sql);
    }

    [Fact]
    public async Task HistoryIsScopedAndPagedAndUnknownCustomersReturnNotFound()
    {
        await using var db = Database(); var own = Customer("Own"); var other = Customer("Other"); db.Accounts.AddRange(own, other);
        db.ConsignmentContracts.AddRange(new ConsignmentContract { CustomerId = own.Id, ContractNumber = "OWN-1" }, new ConsignmentContract { CustomerId = own.Id, ContractNumber = "OWN-2" }, new ConsignmentContract { CustomerId = other.Id, ContractNumber = "OTHER" });
        await db.SaveChangesAsync(); var service = new CustomerWorkspaceService(db);
        var page = (await service.HistoryAsync(own.Id, "contracts", 2, 1, default))!;
        Assert.Equal(2, page.TotalCount); Assert.StartsWith("OWN", Assert.Single(page.Items).Reference);
        Assert.Null(await service.HistoryAsync(Guid.NewGuid(), "products", 1, 10, default));
        var controller = new CustomerWorkspaceController(service);
        Assert.IsType<BadRequestResult>(await controller.History(own.Id, "bad", ct: default));
        Assert.IsType<BadRequestResult>(await controller.List(null, null, page: 0));
    }

    [Fact]
    public void WorkspaceRequiresShopAccessAndBothCustomerPermissions()
    {
        var rules = typeof(CustomerWorkspaceController).GetCustomAttributes<AuthorizeAttribute>().ToArray();
        Assert.Contains(rules, r => r.Policy == AuthorizationPolicies.ShopAccess);
        Assert.Contains(rules, r => r.Policy == PermissionCatalog.CustomersRead);
        Assert.Contains(rules, r => r.Policy == PermissionCatalog.ScreenCustomers);
    }
}
