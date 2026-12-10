using System.Reflection;
using Amazon.S3;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using OCS.Api.Configuration;
using OCS.Api.Consts;
using OCS.Api.Context;
using OCS.Api.Entities;
using OCS.Api.Models.Pos;
using OCS.Api.Models.Settlements;
using OCS.Api.Services;
using OCS.Api.Storage;

namespace OCS.Api.IntegrationTests;

public sealed class ConsignmentEdgeCasePostgresTests
{
    [PostgresFact]
    public async Task ConcurrentCreationReservesSaleProceedsOnlyOnce()
    {
        await using var database = await TestDatabase.CreateAsync();
        var data = await SeedAsync(database);
        var gate = new SaveGate(2);
        await using var first = Context(database, gate);
        await using var second = Context(database, gate);
        var results = await Task.WhenAll(
            Service(first).CreatePayoutAsync(data.ContractId, data.StaffId, new(0, null), default),
            Service(second).CreatePayoutAsync(data.ContractId, data.StaffId, new(0, null), default));
        Assert.Single(results, x => x.IsSuccess);
        Assert.Single(results, x => x.Error?.Type == OCS.Api.Common.ErrorType.Conflict);
        await using var verify = database.Context();
        Assert.Single(await verify.Payouts.ToListAsync());
        Assert.Equal(800000m, await verify.PayoutDetails.SumAsync(x => x.Amount));
    }

    [PostgresFact]
    public async Task ConcurrentTransfersForOnePayoutRecordOneExpenseAndNotification()
    {
        await using var database = await TestDatabase.CreateAsync();
        var data = await SeedAsync(database, PayoutStatus.Approved);
        var gate = new SaveGate(2);
        await using var first = Context(database, gate);
        await using var second = Context(database, gate);
        var results = await Task.WhenAll(
            Service(first).RecordTransferAsync(data.PayoutId!.Value, data.StaffId, Proof("one"), default),
            Service(second).RecordTransferAsync(data.PayoutId.Value, data.StaffId, Proof("two"), default));
        Assert.Single(results, x => x.IsSuccess);
        Assert.Single(results, x => x.Error?.Type == OCS.Api.Common.ErrorType.Conflict);
        await using var verify = database.Context();
        Assert.Equal(PayoutStatus.Transferred, (await verify.Payouts.SingleAsync()).Status);
        Assert.Single(await verify.FinancialTransactions.ToListAsync());
        Assert.Single(await verify.Notifications.ToListAsync());
        Assert.Equal(800000m, await verify.FinancialTransactions.SumAsync(x => x.Amount));
    }

    [PostgresFact]
    public async Task ConcurrentTransfersCannotReuseOneProofAcrossPayouts()
    {
        await using var database = await TestDatabase.CreateAsync();
        var firstData = await SeedAsync(database, PayoutStatus.Approved);
        var secondData = await SeedAsync(database, PayoutStatus.Approved);
        var gate = new SaveGate(2);
        await using var first = Context(database, gate);
        await using var second = Context(database, gate);
        var results = await Task.WhenAll(
            Service(first).RecordTransferAsync(firstData.PayoutId!.Value, firstData.StaffId, Proof("shared"), default),
            Service(second).RecordTransferAsync(secondData.PayoutId!.Value, secondData.StaffId, Proof("shared"), default));
        Assert.Single(results, x => x.IsSuccess);
        Assert.Single(results, x => x.Error?.Type == OCS.Api.Common.ErrorType.Conflict);
        await using var verify = database.Context();
        Assert.Equal(1, await verify.Payouts.CountAsync(x => x.Status == PayoutStatus.Transferred));
        Assert.Equal(1, await verify.Payouts.CountAsync(x => x.Status == PayoutStatus.Approved));
        Assert.Single(await verify.FinancialTransactions.ToListAsync());
    }

    [PostgresFact]
    public async Task DisputeCommittedDuringCustomerConfirmationCannotLeaveCompletedPayoutWithOpenDispute()
    {
        await using var database = await TestDatabase.CreateAsync();
        var data = await SeedAsync(database, PayoutStatus.Transferred);
        var gate = new SaveGate(1, manualRelease: true);
        await using var first = Context(database, gate);
        await using var second = database.Context();
        var confirmation = Service(first).ConfirmReceivedAsync(data.PayoutId!.Value, data.CustomerId, default);
        await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(60));
        try
        {
            Assert.True((await Service(second).SubmitDisputeAsync(data.PayoutId.Value, data.CustomerId, new("Chưa nhận tiền"), default)).IsSuccess);
        }
        finally { gate.Release(); }
        var result = await confirmation;
        Assert.False(result.IsSuccess);
        await using var verify = database.Context();
        var payout = await verify.Payouts.SingleAsync();
        Assert.Equal(PayoutStatus.Transferred, payout.Status);
        Assert.Equal(PayoutDisputeStatus.Open, payout.DisputeStatus);
        Assert.Null(payout.CustomerConfirmedAt);
        Assert.DoesNotContain(await verify.AuditLogs.ToListAsync(), x => x.Action == "ConfirmReceived");
    }

    [PostgresFact]
    public async Task DisputeCommittedDuringAutoConfirmationKeepsPayoutAndContractOpen()
    {
        await using var database = await TestDatabase.CreateAsync();
        var data = await SeedAsync(database, PayoutStatus.Transferred);
        var gate = new SaveGate(1, manualRelease: true);
        await using var first = Context(database, gate);
        await using var second = database.Context();
        var completion = Service(first).CompleteExpiredAsync(default);
        await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(60));
        try
        {
            Assert.True((await Service(second).SubmitDisputeAsync(data.PayoutId!.Value, data.CustomerId, new("Chưa nhận tiền"), default)).IsSuccess);
        }
        finally { gate.Release(); }
        Assert.Equal(0, await completion);
        await using var verify = database.Context();
        Assert.Equal(PayoutStatus.Transferred, (await verify.Payouts.SingleAsync()).Status);
        Assert.Equal(ConsignmentContractStatus.Active, (await verify.ConsignmentContracts.SingleAsync()).Status);
    }

    [PostgresFact]
    public async Task ConcurrentCustomerConfirmationsDoNotThrowOrDuplicateAudit()
    {
        await using var database = await TestDatabase.CreateAsync();
        var data = await SeedAsync(database, PayoutStatus.Transferred);
        var gate = new SaveGate(2);
        await using var first = Context(database, gate);
        await using var second = Context(database, gate);
        var results = await Task.WhenAll(
            Service(first).ConfirmReceivedAsync(data.PayoutId!.Value, data.CustomerId, default),
            Service(second).ConfirmReceivedAsync(data.PayoutId.Value, data.CustomerId, default));
        Assert.Single(results, x => x.IsSuccess);
        Assert.Single(results, x => x.Error?.Type == OCS.Api.Common.ErrorType.Conflict);
        await using var verify = database.Context();
        Assert.Equal(PayoutStatus.Completed, (await verify.Payouts.SingleAsync()).Status);
        Assert.Equal(1, await verify.AuditLogs.CountAsync(x => x.Action == "ConfirmReceived"));
        Assert.True((await Service(verify).ConfirmReceivedAsync(data.PayoutId.Value, data.CustomerId, default)).IsSuccess);
        Assert.Equal(1, await verify.AuditLogs.CountAsync(x => x.Action == "ConfirmReceived"));
    }

    [PostgresFact]
    public async Task ProofUrlAliasesCannotReuseTheSameStorageObjectForAnotherPayout()
    {
        await using var database = await TestDatabase.CreateAsync();
        foreach (var useEscaping in new[] { false, true })
        {
            var first = await SeedAsync(database, PayoutStatus.Approved);
            var second = await SeedAsync(database, PayoutStatus.Approved);
            await using var db = database.Context();
            var name = Guid.NewGuid().ToString("N");
            var proof = $"/api/storage/inspections/{name}.jpg";
            var alias = useEscaping ? $"/api/storage/inspections/{name}%2Ejpg" : $"/api/Storage/inspections/{name}.jpg";
            Assert.True((await Service(db).RecordTransferAsync(first.PayoutId!.Value, first.StaffId, new(proof, "QA-FIRST"), default)).IsSuccess);
            db.ChangeTracker.Clear();
            var result = await Service(db).RecordTransferAsync(second.PayoutId!.Value, second.StaffId, new(alias, "QA-SECOND"), default);
            Assert.False(result.IsSuccess);
            Assert.Equal(OCS.Api.Common.ErrorType.Conflict, result.Error!.Type);
            db.ChangeTracker.Clear();
            Assert.Equal(PayoutStatus.Approved, (await db.Payouts.SingleAsync(x => x.Id == second.PayoutId)).Status);
            Assert.False(await db.FinancialTransactions.AnyAsync(x => x.PayoutId == second.PayoutId));
            // Existing rows written before canonicalization must reserve the same object as well.
            var legacy = await db.Payouts.SingleAsync(x => x.Id == first.PayoutId);
            legacy.ProofUrl = alias;
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            var canonicalRetry = await Service(db).RecordTransferAsync(second.PayoutId.Value, second.StaffId, new(proof, "QA-SECOND"), default);
            Assert.False(canonicalRetry.IsSuccess);
            Assert.Equal(OCS.Api.Common.ErrorType.Conflict, canonicalRetry.Error!.Type);
        }
    }

    [PostgresFact]
    public async Task OverlongConfirmationNoteDoesNotChangePayoutOrDispute()
    {
        await using var database = await TestDatabase.CreateAsync();
        var data = await SeedAsync(database, PayoutStatus.Transferred);
        await using var db = database.Context();
        var payout = await db.Payouts.SingleAsync();
        payout.DisputeStatus = PayoutDisputeStatus.Open;
        payout.DisputeReason = "Chưa nhận được tiền";
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var result = await Service(db).ConfirmReceivedAsync(data.PayoutId!.Value, data.CustomerId,
            new CustomerPayoutConfirmation(new string('x', 1001)), default);
        Assert.False(result.IsSuccess);
        Assert.Equal(OCS.Api.Common.ErrorType.Validation, result.Error!.Type);
        db.ChangeTracker.Clear();
        payout = await db.Payouts.SingleAsync();
        Assert.Equal(PayoutStatus.Transferred, payout.Status);
        Assert.Equal(PayoutDisputeStatus.Open, payout.DisputeStatus);
        Assert.Null(payout.CustomerConfirmedAt);
        Assert.True((await Service(db).ConfirmReceivedAsync(data.PayoutId.Value, data.CustomerId,
            new CustomerPayoutConfirmation(new string('x', 1000)), default)).IsSuccess);
        Assert.Equal(PayoutDisputeStatus.Resolved, (await db.Payouts.SingleAsync()).DisputeStatus);
    }

    [PostgresFact]
    public async Task ConcurrentCashCheckoutsSellProductAndRecordIncomeOnlyOnce()
    {
        await using var database = await TestDatabase.CreateAsync();
        var data = await SeedAsync(database, sold: false);
        var gate = new SaveGate(2);
        await using var first = Context(database, gate);
        await using var second = Context(database, gate);
        var request = new PosCashPaymentRequest([data.ProductId], 1000000m);
        var results = await Task.WhenAll(new PosService(first).CheckoutCashAsync(data.StaffId, request),
            new PosService(second).CheckoutCashAsync(data.StaffId, request));
        Assert.Single(results, x => x.IsSuccess);
        Assert.Single(results, x => !x.IsSuccess);
        await using var verify = database.Context();
        Assert.Equal(ProductStatus.Sold, (await verify.Products.SingleAsync()).Status);
        Assert.Single(await verify.SaleInvoices.ToListAsync());
        Assert.Single(await verify.FinancialTransactions.ToListAsync());
        Assert.Equal(1000000m, await verify.FinancialTransactions.SumAsync(x => x.Amount));
    }

    private static RecordPayoutTransferRequest Proof(string name) => new($"/api/storage/inspections/{name}.jpg", "QA-SIMULATED-" + name);

    [PostgresFact]
    public async Task ConcurrentVietQrWebhooksReconcileOnlyOnceAndRetryIsIdempotent()
    {
        await using var database = await TestDatabase.CreateAsync();
        var data = await SeedAsync(database, sold: false);
        var paymentId = await SeedQrAsync(database, data);
        var gate = new SaveGate(2);
        await using var first = Context(database, gate);
        await using var second = Context(database, gate);
        var payload = new VietQrWebhookPayloadDto(Code: "OCS261210ABC234", TransferType: "in", TransferAmount: 1000000m, ReferenceCode: "QA-BANK-001");
        var results = await Task.WhenAll(QrService(first).ProcessWebhookAsync(payload), QrService(second).ProcessWebhookAsync(payload));
        Assert.Single(results, x => x.IsSuccess);
        Assert.Single(results, x => x.Error?.Type == OCS.Api.Common.ErrorType.Conflict);
        await using var verify = database.Context();
        var retry = await QrService(verify).ProcessWebhookAsync(payload);
        Assert.True(retry.IsSuccess);
        Assert.True(retry.Data!.AlreadyPaid);
        Assert.Equal(FinancialTransactionStatus.Success, (await verify.FinancialTransactions.SingleAsync(x => x.Id == paymentId)).Status);
        Assert.Single(await verify.ProductStatusHistories.ToListAsync());
        Assert.Equal(InvoicePaymentStatus.Paid, (await verify.SaleInvoices.SingleAsync()).PaymentStatus);
        Assert.Equal(1000000m, await verify.FinancialTransactions.SumAsync(x => x.Amount));
    }

    [PostgresFact]
    public async Task RegeneratingQrCannotOverwritePaymentCommittedByWebhook()
    {
        await using var database = await TestDatabase.CreateAsync();
        var data = await SeedAsync(database, sold: false);
        await SeedQrAsync(database, data);
        var gate = new SaveGate(1, manualRelease: true);
        await using var first = Context(database, gate);
        await using var second = database.Context();
        var invoiceId = await second.SaleInvoices.Select(x => x.Id).SingleAsync();
        var regeneration = QrService(first).InitiateAsync(data.StaffId, new(invoiceId, ForceNew: true));
        await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(60));
        try
        {
            Assert.True((await QrService(second).ProcessWebhookAsync(new(Code: "OCS261210ABC234", TransferType: "in", TransferAmount: 1000000m))).IsSuccess);
        }
        finally { gate.Release(); }
        var result = await regeneration;
        Assert.False(result.IsSuccess);
        Assert.Equal(OCS.Api.Common.ErrorType.Conflict, result.Error!.Type);
        await using var verify = database.Context();
        Assert.Equal(FinancialTransactionStatus.Success, (await verify.FinancialTransactions.SingleAsync()).Status);
        Assert.Equal(InvoicePaymentStatus.Paid, (await verify.SaleInvoices.SingleAsync()).PaymentStatus);
    }

    [PostgresFact]
    public async Task ConcurrentQrCreationLeavesOnlyOnePendingPayment()
    {
        await using var database = await TestDatabase.CreateAsync();
        var data = await SeedAsync(database, sold: false);
        await SeedQrAsync(database, data);
        await using (var setup = database.Context())
        {
            setup.FinancialTransactions.RemoveRange(await setup.FinancialTransactions.ToListAsync());
            await setup.SaveChangesAsync();
        }
        var gate = new SaveGate(2);
        await using var first = Context(database, gate);
        await using var second = Context(database, gate);
        var invoiceId = await second.SaleInvoices.Select(x => x.Id).SingleAsync();
        var results = await Task.WhenAll(QrService(first).InitiateAsync(data.StaffId, new(invoiceId)),
            QrService(second).InitiateAsync(data.StaffId, new(invoiceId)));
        Assert.Single(results, x => x.IsSuccess);
        Assert.Single(results, x => x.Error?.Type == OCS.Api.Common.ErrorType.Conflict);
        await using var verify = database.Context();
        Assert.Equal(FinancialTransactionStatus.Pending, (await verify.FinancialTransactions.SingleAsync()).Status);
        Assert.Equal(InvoicePaymentStatus.Unpaid, (await verify.SaleInvoices.SingleAsync()).PaymentStatus);
    }

    [PostgresFact]
    public async Task QrExpirationCannotOverwritePaymentCommittedByWebhook()
    {
        await using var database = await TestDatabase.CreateAsync();
        var data = await SeedAsync(database, sold: false);
        var paymentId = await SeedQrAsync(database, data, expired: true);
        var gate = new SaveGate(1, manualRelease: true);
        await using var first = Context(database, gate);
        await using var second = database.Context();
        var expiration = QrService(first).GetStatusAsync(paymentId);
        await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(60));
        try
        {
            Assert.True((await QrService(second).ProcessWebhookAsync(new(Code: "OCS261210ABC234", TransferType: "in", TransferAmount: 1000000m))).IsSuccess);
        }
        finally { gate.Release(); }
        var result = await expiration;
        Assert.False(result.IsSuccess);
        Assert.Equal(OCS.Api.Common.ErrorType.Conflict, result.Error!.Type);
        await using var verify = database.Context();
        Assert.Equal(FinancialTransactionStatus.Success, (await verify.FinancialTransactions.SingleAsync()).Status);
        Assert.Equal(InvoicePaymentStatus.Paid, (await verify.SaleInvoices.SingleAsync()).PaymentStatus);
        Assert.Equal(ProductStatus.Sold, (await verify.Products.SingleAsync()).Status);
    }

    private static async Task<Guid> SeedQrAsync(TestDatabase database, Scenario data, bool expired = false)
    {
        await using var db = database.Context();
        var invoice = new SaleInvoice
        {
            InvoiceNumber = "QR-" + Guid.NewGuid().ToString("N"),
            SoldByEmployeeId = data.StaffId,
            TotalAmount = 1000000m,
            PaymentStatus = InvoicePaymentStatus.Unpaid,
            Lines = [new SaleInvoiceLine { ProductId = data.ProductId, SalePrice = 1000000m }]
        };
        var payment = new FinancialTransaction
        {
            SaleInvoice = invoice,
            PerformedByEmployeeId = data.StaffId,
            PaymentMethod = PaymentMethod.VietQr,
            Status = FinancialTransactionStatus.Pending,
            Type = FinancialTransactionType.Income,
            Amount = 1000000m,
            PaymentReference = "OCS261210ABC234",
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(expired ? -1 : 10)
        };
        db.FinancialTransactions.Add(payment);
        await db.SaveChangesAsync();
        return payment.Id;
    }

    private static VietQrPaymentService QrService(AppDbContext db)
    {
        var options = Options.Create(new VietQrOptions { BankCode = "MB", AccountNumber = "123456789", AccountHolderName = "QA STORE", ReferencePrefix = "OCS" });
        return new(db, new VietQrQuickLinkAdapter(options), options, TimeProvider.System, new TestEnvironment());
    }

    private sealed class TestEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Testing";
        public string ApplicationName { get; set; } = "OCS.Api.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static AppDbContext Context(TestDatabase database, SaveGate gate) => new(
        new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(database.ConnectionString).AddInterceptors(gate).Options);

    private static SettlementService Service(AppDbContext db)
    {
        var s3 = DispatchProxy.Create<IAmazonS3, SettlementWorkflowTests.FakeS3Proxy>();
        var services = new ServiceCollection().AddSingleton(s3).BuildServiceProvider();
        return new(db, TimeProvider.System, new PrivateProductImageStore(services, Options.Create(new R2Options { BucketName = "test-bucket" })));
    }

    private sealed record Scenario(Guid ContractId, Guid CustomerId, Guid StaffId, Guid ProductId, Guid? PayoutId);

    private static async Task<Scenario> SeedAsync(TestDatabase database, PayoutStatus? payoutStatus = null, bool sold = true)
    {
        await using var db = database.Context();
        var suffix = Guid.NewGuid().ToString("N");
        var customer = new Account { FullName = "QA Customer", PhoneNumber = "c" + suffix[..14], AccountType = AccountType.Customer, Status = AccountStatus.Active };
        var staff = new Account { FullName = "QA Staff", PhoneNumber = "s" + suffix[..14], Username = "qa_" + suffix, PasswordHash = "test-only", AccountType = AccountType.Internal, Status = AccountStatus.Active };
        var brand = new Brand { Name = "Brand-" + suffix, DefaultCommissionRate = 20m };
        var category = new Category { Name = "Category-" + suffix };
        var now = DateTimeOffset.UtcNow;
        var contract = new ConsignmentContract
        {
            ContractNumber = "KG-" + suffix,
            CustomerId = customer.Id,
            CreatedByEmployeeId = staff.Id,
            SignedAt = now.AddDays(-10),
            EndsAt = now.AddDays(20),
            Status = ConsignmentContractStatus.Active,
            BankCodeSnapshot = "VCB",
            BankAccountNumberSnapshot = "123456789",
            BankAccountHolderSnapshot = "QA CUSTOMER"
        };
        var product = new Product { Name = "Coat", Barcode = "BC-" + suffix, Size = "M", Brand = brand, Category = category };
        product.AssignConsignmentTerms(contract.Id, 1000000m, brand);
        product.OfferForSale();
        if (sold) product.MarkSold();
        db.AddRange(new CustomerProfile { Id = customer.Id, Account = customer }, new EmployeeProfile { Id = staff.Id, Account = staff }, contract, product);
        if (sold)
            db.SaleInvoices.Add(new SaleInvoice
            {
                InvoiceNumber = "INV-" + suffix,
                SoldByEmployeeId = staff.Id,
                TotalAmount = 1000000m,
                PaymentStatus = InvoicePaymentStatus.Paid,
                Lines = [new SaleInvoiceLine { ProductId = product.Id, SalePrice = 1000000m }]
            });
        Payout? payout = null;
        if (payoutStatus is not null)
        {
            payout = new Payout
            {
                PayoutNumber = "PO-" + suffix,
                ConsignmentContractId = contract.Id,
                CreatedByEmployeeId = staff.Id,
                ApprovedByEmployeeId = staff.Id,
                Status = payoutStatus.Value,
                TotalAmount = 800000m,
                BankCode = "VCB",
                BankAccountNumber = "123456789",
                BankAccountHolder = "QA CUSTOMER",
                TransferredAt = payoutStatus == PayoutStatus.Transferred ? now.AddDays(-3) : null,
                AutoConfirmAt = payoutStatus == PayoutStatus.Transferred ? now.AddMinutes(-1) : null
            };
            db.Payouts.Add(payout);
        }
        await db.SaveChangesAsync();
        return new(contract.Id, customer.Id, staff.Id, product.Id, payout?.Id);
    }

    // Pause before either context saves, so each request has already read the same original state.
    private sealed class SaveGate(int participants, bool manualRelease = false) : SaveChangesInterceptor
    {
        private int arrivals;
        private readonly TaskCompletionSource released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void Release() => released.TrySetResult();

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref arrivals) == participants)
            {
                Entered.TrySetResult();
                if (!manualRelease) Release();
            }
            await released.Task.WaitAsync(TimeSpan.FromSeconds(60), cancellationToken);
            return result;
        }
    }
}
