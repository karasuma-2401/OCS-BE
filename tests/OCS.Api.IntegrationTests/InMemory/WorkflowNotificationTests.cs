using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OCS.Api.Authorization;
using OCS.Api.Common;
using OCS.Api.Configuration;
using OCS.Api.Consts;
using OCS.Api.Context;
using OCS.Api.Context.Interceptors;
using OCS.Api.Entities;
using OCS.Api.Interfaces.Services;
using OCS.Api.Models.Appointments;
using OCS.Api.Models.Buyouts;
using OCS.Api.Models.Contracts;
using OCS.Api.Models.Incidents;
using OCS.Api.Models.Notifications;
using OCS.Api.Models.Pos;
using OCS.Api.Models.Products;
using OCS.Api.Models.Settlements;
using OCS.Api.Repositories;
using OCS.Api.Services;

namespace OCS.Api.IntegrationTests;

public sealed class WorkflowNotificationTests
{
    private static readonly byte[] ValidPngBytes = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
    private static readonly string ValidPngBase64 = Convert.ToBase64String(ValidPngBytes);

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class RecordingNotificationService : INotificationService
    {
        public List<Notification> Dispatched { get; } = [];

        public Task<Result<NotificationDto>> CreateAsync(CreateNotificationDto dto, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<FcmDispatchResult?> DispatchSavedAsync(
            Notification notification,
            IReadOnlyDictionary<string, string>? extraData = null,
            CancellationToken cancellationToken = default)
        {
            Dispatched.Add(notification);
            return Task.FromResult<FcmDispatchResult?>(new FcmDispatchResult(1, 1, 0, true));
        }

        public Task<IReadOnlyList<NotificationDto>> GetForUserAsync(Guid accountId, int limit = 50, bool unreadOnly = false, string? category = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<NotificationDto>>([]);

        public Task<int> GetUnreadCountAsync(Guid accountId, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task<Result<bool>> MarkAsReadAsync(Guid notificationId, Guid accountId, CancellationToken cancellationToken = default) => Task.FromResult(Result.Success(true));
        public Task<Result<bool>> MarkAllAsReadAsync(Guid accountId, CancellationToken cancellationToken = default) => Task.FromResult(Result.Success(true));
    }

    private sealed class RecordingFcmService : IFcmService
    {
        public bool IsConfigured => true;
        public List<(Guid Recipient, string Title, IReadOnlyDictionary<string, string>? Data)> Sent { get; } = [];
        public Task RegisterTokenAsync(Guid accountId, string token, string deviceType = "Web", CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task UnregisterTokenAsync(Guid accountId, string token, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<IReadOnlyList<FcmTokenRecord>> GetTokensForAccountAsync(Guid accountId, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<FcmTokenRecord>>([]);
        public Task<FcmDispatchResult> SendPushToUserAsync(Guid recipientAccountId, string title, string body, IReadOnlyDictionary<string, string>? data = null, CancellationToken cancellationToken = default)
        {
            Sent.Add((recipientAccountId, title, data));
            return Task.FromResult(new FcmDispatchResult(1, 1, 0, true));
        }
    }

    private sealed record SeededActors(
        Guid StaffId,
        Guid ManagerId,
        Guid CustomerId,
        Guid BrandId,
        Guid CategoryId,
        Guid LocationId);

    private static AppDbContext NewDb() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static async Task<SeededActors> SeedActorsAsync(AppDbContext db)
    {
        var staffRole = new Role { Id = Role.StaffRoleId, Code = "Staff", Name = "Staff" };
        var managerRole = new Role { Id = Role.ManagerRoleId, Code = "Manager", Name = "Manager" };
        var customerRole = new Role { Id = Role.CustomerRoleId, Code = "Customer", Name = "Customer" };

        var permissions = new[]
        {
            PermissionCatalog.WithdrawalApprove,
            PermissionCatalog.WithdrawalHandover,
            PermissionCatalog.IncidentsReview,
            PermissionCatalog.ExpiryRead,
            PermissionCatalog.ProductsApprove,
            PermissionCatalog.SettlementsManage,
        }.Select(code => new Permission { Code = code, Name = code }).ToArray();

        var staffAccount = new Account { AccountType = AccountType.Internal, Status = AccountStatus.Active, Username = "staff_" + Guid.NewGuid().ToString("N")[..8], FullName = "Nhân viên A", PhoneNumber = "0901111111" };
        var managerAccount = new Account { AccountType = AccountType.Internal, Status = AccountStatus.Active, Username = "mgr_" + Guid.NewGuid().ToString("N")[..8], FullName = "Quản lý B", PhoneNumber = "0902222222" };
        var customerAccount = new Account { AccountType = AccountType.Customer, Status = AccountStatus.Active, Username = "cus_" + Guid.NewGuid().ToString("N")[..8], FullName = "Khách hàng C", PhoneNumber = "0903333333" };

        db.AddRange(staffRole, managerRole, customerRole);
        db.AddRange(permissions);
        db.AddRange(
            new EmployeeProfile { Id = staffAccount.Id, Account = staffAccount, Status = EmployeeStatus.Working },
            new EmployeeProfile { Id = managerAccount.Id, Account = managerAccount, Status = EmployeeStatus.Working },
            new CustomerProfile { Id = customerAccount.Id, Account = customerAccount, Status = CustomerStatus.Active, BankCode = "VCB", BankAccountNumber = "123456789", BankAccountHolderName = "KHACH HANG C" },
            new AccountRole { AccountId = staffAccount.Id, Role = staffRole },
            new AccountRole { AccountId = managerAccount.Id, Role = managerRole },
            new AccountRole { AccountId = customerAccount.Id, Role = customerRole });

        foreach (var perm in permissions)
        {
            db.RolePermissions.Add(new RolePermission { Role = managerRole, Permission = perm });
            if (perm.Code is PermissionCatalog.WithdrawalApprove or PermissionCatalog.WithdrawalHandover or PermissionCatalog.ExpiryRead)
            {
                db.RolePermissions.Add(new RolePermission { Role = staffRole, Permission = perm });
            }
        }

        var brand = new Brand { Name = "Zara", DefaultCommissionRate = 20m, IsActive = true };
        var category = new Category { Name = "Áo khoác", IsActive = true };
        var location = new StorageLocation { Code = "A1", Name = "Kệ A1", IsActive = true };
        db.AddRange(brand, category, location);
        await db.SaveChangesAsync();

        return new SeededActors(staffAccount.Id, managerAccount.Id, customerAccount.Id, brand.Id, category.Id, location.Id);
    }

    [Fact]
    public async Task ContractInventoryAndPosCashSendNotificationsToCustomer()
    {
        await using var db = NewDb();
        var actors = await SeedActorsAsync(db);
        var dispatcher = new RecordingNotificationService();
        var now = DateTimeOffset.UtcNow;

        var contractService = new ContractService(db, dispatcher);
        var createContract = await contractService.CreateAsync(new CreateContractRequest
        {
            CustomerId = actors.CustomerId,
            RequestId = Guid.NewGuid(),
            SignedAt = now,
            EndsAt = now.AddDays(60),
            ExpiryHandling = "Return",
            Signature = new ContractImageRequest { ContentType = "image/png", Data = ValidPngBase64 },
            Products =
            [
                new ContractProductRequest
                {
                    Name = "Áo khoác dạ",
                    Size = "M",
                    ConditionPercentage = 95,
                    ListedPrice = 1_000_000m,
                    AgreedCommissionRate = 20m,
                    BrandId = actors.BrandId,
                    CategoryId = actors.CategoryId,
                    StorageLocationId = actors.LocationId,
                    Images = []
                }
            ]
        }, actors.StaffId, default);
        Assert.True(createContract.IsSuccess, createContract.Error?.Message);

        var contractNotice = Assert.Single(db.Notifications);
        Assert.Equal(actors.CustomerId, contractNotice.RecipientAccountId);
        Assert.Equal("Consignment", contractNotice.Category);
        Assert.Equal("/my-consignments", contractNotice.Link);
        Assert.Contains(createContract.Data!.ContractNumber, contractNotice.Content);

        var product = await db.Products.SingleAsync();
        var inventoryService = new InventoryService(db, notifications: dispatcher);
        var review = await inventoryService.ReviewAsync(product.Id, actors.ManagerId,
            new InventoryReviewRequest(product.InventoryVersion, true, null, 1_000_000m, "Khớp hợp đồng"), default);
        Assert.True(review.IsSuccess, review.Error?.Message);
        Assert.Contains(db.Notifications, n => n.RecipientAccountId == actors.CustomerId && n.Title.Contains("được duyệt"));

        var offer = await inventoryService.OfferAsync(product.Id, actors.StaffId,
            new InventoryVersionRequest(review.Data!.Version), default);
        Assert.True(offer.IsSuccess, offer.Error?.Message);
        Assert.Contains(db.Notifications, n => n.RecipientAccountId == actors.CustomerId && n.Title.Contains("lên kệ bán"));

        var posService = new PosService(db, dispatcher);
        var sale = await posService.CheckoutCashAsync(actors.StaffId,
            new PosCashPaymentRequest([product.Id], 1_000_000m), default);
        Assert.True(sale.IsSuccess, sale.Error?.Message);
        Assert.Contains(db.Notifications, n => n.RecipientAccountId == actors.CustomerId && n.Title.Contains("đã được bán"));
        Assert.Equal(4, dispatcher.Dispatched.Count);
    }

    [Fact]
    public async Task EarlyWithdrawalLifecycleNotifiesStaffAndCustomer()
    {
        await using var db = NewDb();
        var actors = await SeedActorsAsync(db);
        var now = DateTimeOffset.UtcNow;
        var dispatcher = new RecordingNotificationService();

        var brand = await db.Brands.SingleAsync(x => x.Id == actors.BrandId);
        var contract = new ConsignmentContract
        {
            ContractNumber = "HD-EW-01",
            CustomerId = actors.CustomerId,
            CreatedByEmployeeId = actors.StaffId,
            SignedAt = now.AddDays(-5),
            EndsAt = now.AddDays(55),
            EarlyWithdrawalFeeRate = 10m,
            Status = ConsignmentContractStatus.Active
        };
        var product = new Product { Name = "Túi da", Barcode = "OCS-EW-01", Size = "Free", BrandId = actors.BrandId, CategoryId = actors.CategoryId, StorageLocationId = actors.LocationId };
        product.AssignConsignmentTerms(contract.Id, 500_000m, brand, 20m);
        product.OfferForSale();
        db.AddRange(contract, product);
        await db.SaveChangesAsync();

        var service = new EarlyWithdrawalService(db, new FixedClock(now), dispatcher);
        var created = await service.CreateAsync(actors.CustomerId, new CreateEarlyWithdrawalRequest([product.Id], "Cần dùng gấp"), default);
        Assert.True(created.IsSuccess, created.Error?.Message);
        Assert.Contains(db.Notifications, n => n.RecipientAccountId == actors.CustomerId && n.Link == "/my-withdrawals");
        Assert.Contains(db.Notifications, n => n.RecipientAccountId == actors.StaffId && n.Link == "/shop/withdrawals");
        Assert.Contains(db.Notifications, n => n.RecipientAccountId == actors.ManagerId && n.Link == "/shop/withdrawals");

        var approved = await service.ApproveAsync(created.Data!.Id, actors.StaffId, default);
        Assert.True(approved.IsSuccess, approved.Error?.Message);
        Assert.Contains(db.Notifications, n => n.RecipientAccountId == actors.CustomerId && n.Title.Contains("được duyệt"));

        var paid = await service.PayAsync(created.Data.Id, actors.StaffId, new WithdrawalPaymentRequest(50_000m, "Cash", null), default);
        Assert.True(paid.IsSuccess, paid.Error?.Message);
        Assert.Contains(db.Notifications, n => n.RecipientAccountId == actors.CustomerId && n.Category == "Payment" && n.Link == "/my-withdrawals");

        var handover = await service.HandoverAsync(created.Data.Id, actors.StaffId, new WithdrawalHandoverRequest("Đã bàn giao tại quầy"), default);
        Assert.True(handover.IsSuccess, handover.Error?.Message);
        Assert.Contains(db.Notifications, n => n.RecipientAccountId == actors.CustomerId && n.Title.Contains("Hoàn tất bàn giao"));
        Assert.Equal(db.Notifications.Count(), dispatcher.Dispatched.Count);
    }

    [Fact]
    public async Task IncidentWorkflowNotifiesReviewersStaffAndCustomer()
    {
        await using var db = NewDb();
        var actors = await SeedActorsAsync(db);
        var now = DateTimeOffset.UtcNow;
        var dispatcher = new RecordingNotificationService();

        var brand = await db.Brands.SingleAsync(x => x.Id == actors.BrandId);
        var contract = new ConsignmentContract
        {
            ContractNumber = "HD-INC-01",
            CustomerId = actors.CustomerId,
            CreatedByEmployeeId = actors.StaffId,
            SignedAt = now.AddDays(-5),
            EndsAt = now.AddDays(55),
            Status = ConsignmentContractStatus.Active
        };
        var product = new Product { Name = "Váy lụa", Barcode = "OCS-INC-01", Size = "S", BrandId = actors.BrandId, CategoryId = actors.CategoryId };
        product.AssignConsignmentTerms(contract.Id, 800_000m, brand, 20m);
        product.RecordVerifiedAgreement(800_000m, "Hợp đồng");
        product.OfferForSale();
        db.AddRange(contract, product);
        await db.SaveChangesAsync();

        var service = new IncidentService(db, new FixedClock(now), dispatcher);
        var created = await service.CreateAsync(actors.StaffId,
            new CreateIncidentRequest(product.Id, IncidentType.Damaged, "Rách tay áo", ["/api/storage/inspections/evidence1.jpg"]), default);
        Assert.True(created.IsSuccess, created.Error?.Message);
        Assert.Contains(db.Notifications, n => n.RecipientAccountId == actors.ManagerId && n.Link == "/shop/incidents");
        Assert.Contains(db.Notifications, n => n.RecipientAccountId == actors.CustomerId && n.Link == "/my-consignments");

        var recheck = await service.RequestRecheckAsync(created.Data!.Id, actors.ManagerId, new RequestIncidentRecheckRequest("Chụp rõ vết rách"), default);
        Assert.True(recheck.IsSuccess, recheck.Error?.Message);
        Assert.Contains(db.Notifications, n => n.RecipientAccountId == actors.StaffId && n.Title.Contains("bổ sung"));

        var resubmitted = await service.ResubmitAsync(created.Data.Id, actors.StaffId,
            new ResubmitIncidentRequest("Đã bổ sung ảnh", ["/api/storage/inspections/evidence2.jpg"]), default);
        Assert.True(resubmitted.IsSuccess, resubmitted.Error?.Message);
        Assert.Contains(db.Notifications, n => n.RecipientAccountId == actors.ManagerId && n.Title.Contains("duyệt lại"));

        var approved = await service.ApproveAsync(created.Data.Id, actors.ManagerId, new ApproveIncidentRequest(800_000m, "Bồi thường 100%"), default);
        Assert.True(approved.IsSuccess, approved.Error?.Message);
        Assert.Contains(db.Notifications, n => n.RecipientAccountId == actors.CustomerId && n.Category == "Payment" && n.Title.Contains("bồi thường"));
        Assert.Contains(db.Notifications, n => n.RecipientAccountId == actors.StaffId && n.Title.Contains("duyệt bồi thường"));
        Assert.Equal(db.Notifications.Count(), dispatcher.Dispatched.Count);
    }

    [Fact]
    public async Task BuyoutExpiryAndSettlementWorkflowsSendCategoryLinkAndPush()
    {
        await using var db = NewDb();
        var actors = await SeedActorsAsync(db);
        var now = DateTimeOffset.UtcNow;
        var dispatcher = new RecordingNotificationService();
        var fcm = new RecordingFcmService();

        // 1. Buyout create -> review -> pay
        var buyoutService = new BuyoutService(db, new FixedClock(now), fcm);
        Assert.True((await buyoutService.UpdateApprovalConfigAsync(actors.ManagerId, new(false, null, null, null), default)).IsSuccess);
        var inspection = await buyoutService.InspectAsync(actors.StaffId,
            new CreateBuyoutInspectionRequest(actors.CustomerId, "Áo blazer", "M", null, 92, actors.BrandId, actors.CategoryId, "Đạt", true), default);
        var proposal = await buyoutService.CreateAsync(actors.StaffId, new CreateBuyoutRequest(inspection.Data!.Id, 300_000m, 600_000m), default);
        Assert.True(proposal.IsSuccess, proposal.Error?.Message);
        Assert.Contains(db.Notifications, n => n.RecipientAccountId == actors.ManagerId && n.Category == "Buyout" && n.Link == "/shop/buyouts");

        var reviewed = await buyoutService.ReviewAsync(proposal.Data!.Id, actors.ManagerId, new ReviewBuyoutRequest(proposal.Data.Version, true, null), default);
        Assert.True(reviewed.IsSuccess, reviewed.Error?.Message);
        Assert.Contains(db.Notifications, n => n.RecipientAccountId == actors.StaffId && n.Category == "Buyout" && n.Link == "/shop/buyouts");

        var paid = await buyoutService.PayAsync(proposal.Data.Id, actors.StaffId,
            new PayBuyoutRequest(reviewed.Data!.Version, actors.LocationId, "Cash", null, true), default);
        Assert.True(paid.IsSuccess, paid.Error?.Message);
        Assert.Contains(db.Notifications, n => n.RecipientAccountId == actors.CustomerId && n.Category == "Buyout" && n.Link == "/my-consignments");
        Assert.Equal(3, fcm.Sent.Count);

        // 2. Expiry expire -> return -> notify staff and customer
        var brand = await db.Brands.SingleAsync(x => x.Id == actors.BrandId);
        var expiredContract = new ConsignmentContract
        {
            ContractNumber = "HD-EXP-01",
            CustomerId = actors.CustomerId,
            CreatedByEmployeeId = actors.StaffId,
            SignedAt = now.AddDays(-65),
            EndsAt = now.AddDays(-1),
            ExpiryHandling = ExpiryHandling.Return,
            Status = ConsignmentContractStatus.Active
        };
        var expiredProduct = new Product { Name = "Khăn lụa", Barcode = "OCS-EXP-01", Size = "Free", BrandId = actors.BrandId, CategoryId = actors.CategoryId };
        expiredProduct.AssignConsignmentTerms(expiredContract.Id, 200_000m, brand, 20m);
        expiredProduct.OfferForSale();
        db.AddRange(expiredContract, expiredProduct);
        await db.SaveChangesAsync();

        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ExpiryProcessing:CollectionDays"] = "7",
            ["ExpiryProcessing:AllowUnclaimedDonation"] = "true"
        }).Build();
        var expiryService = new ExpiryProcessingService(db, new FixedClock(now), config, dispatcher);
        Assert.Equal(1, await expiryService.ExpireAsync(default));
        Assert.Contains(db.Notifications, n => n.RecipientAccountId == actors.CustomerId && n.Category == "Consignment" && n.Link == "/my-consignments" && n.Title.Contains("hết hạn"));
        Assert.Contains(db.Notifications, n => n.RecipientAccountId == actors.StaffId && n.Category == "Consignment" && n.Link == "/shop/expiry");

        var processing = await db.ExpiryProcessings.SingleAsync();
        var returned = await expiryService.ConfirmReturnAsync(processing.Id, actors.StaffId, new ConfirmReturnRequest(["OCS-EXP-01"]), default);
        Assert.True(returned.IsSuccess, returned.Error?.Message);
        Assert.Contains(db.Notifications, n => n.RecipientAccountId == actors.CustomerId && n.Title.Contains("trả hàng"));

        // 3. Settlement create -> approve -> dispute -> resolve -> confirm
        var settlementContract = new ConsignmentContract
        {
            ContractNumber = "HD-SET-01",
            CustomerId = actors.CustomerId,
            CreatedByEmployeeId = actors.StaffId,
            SignedAt = now.AddDays(-65),
            EndsAt = now.AddDays(-1),
            BankCodeSnapshot = "VCB",
            BankAccountNumberSnapshot = "123456789",
            BankAccountHolderSnapshot = "KHACH HANG C",
            Status = ConsignmentContractStatus.Active
        };
        var soldProduct = new Product { Name = "Quần tây", Barcode = "OCS-SET-01", Size = "L", BrandId = actors.BrandId, CategoryId = actors.CategoryId };
        soldProduct.AssignConsignmentTerms(settlementContract.Id, 1_000_000m, brand, 20m);
        soldProduct.OfferForSale();
        soldProduct.MarkSold();
        var saleInvoice = new SaleInvoice
        {
            InvoiceNumber = "INV-SET-01",
            SoldByEmployeeId = actors.StaffId,
            PaymentStatus = InvoicePaymentStatus.Paid,
            TotalAmount = 1_000_000m,
            Lines = [new SaleInvoiceLine { ProductId = soldProduct.Id, SalePrice = 1_000_000m }]
        };
        db.AddRange(settlementContract, soldProduct, saleInvoice);
        await db.SaveChangesAsync();

        var store = new PrivateProductImageStore(new ServiceCollection().BuildServiceProvider(), Options.Create(new R2Options()));
        var settlementService = new SettlementService(db, new FixedClock(now), store, dispatcher);
        var payout = await settlementService.CreatePayoutAsync(settlementContract.Id, actors.StaffId, new CreatePayoutRequest(0m, null), default);
        Assert.True(payout.IsSuccess, payout.Error?.Message);
        Assert.Contains(db.Notifications, n => n.RecipientAccountId == actors.ManagerId && n.Category == "Payment" && n.Title.Contains("chờ duyệt"));

        var approvedPayout = await settlementService.ApproveAsync(payout.Data!.Id, actors.ManagerId, default);
        Assert.True(approvedPayout.IsSuccess, approvedPayout.Error?.Message);
        Assert.Contains(db.Notifications, n => n.RecipientAccountId == actors.StaffId && n.Category == "Payment" && n.Title.Contains("được duyệt"));
        Assert.Contains(db.Notifications, n => n.RecipientAccountId == actors.CustomerId && n.Category == "Payment" && n.Title.Contains("được duyệt"));

        // Mark transferred directly to test customer dispute + resolve + confirm notifications
        var payoutEntity = await db.Payouts.SingleAsync(x => x.Id == payout.Data.Id);
        payoutEntity.Status = PayoutStatus.Transferred;
        payoutEntity.TransferredAt = now;
        await db.SaveChangesAsync();

        var disputed = await settlementService.SubmitDisputeAsync(payoutEntity.Id, actors.CustomerId, new SubmitPayoutDisputeRequest("Chưa thấy tiền vào tài khoản"), default);
        Assert.True(disputed.IsSuccess, disputed.Error?.Message);
        Assert.Contains(db.Notifications, n => n.RecipientAccountId == actors.ManagerId && n.Title.Contains("khiếu nại"));

        var resolved = await settlementService.ResolveDisputeAsync(payoutEntity.Id, actors.ManagerId, new ResolvePayoutDisputeRequest("Resolved", "Đã kiểm tra và đối chiếu thành công"), default);
        Assert.True(resolved.IsSuccess, resolved.Error?.Message);
        Assert.Contains(db.Notifications, n => n.RecipientAccountId == actors.CustomerId && n.Title.Contains("giải quyết"));

        var confirmed = await settlementService.ConfirmReceivedAsync(payoutEntity.Id, actors.CustomerId, default);
        Assert.True(confirmed.IsSuccess, confirmed.Error?.Message);
        Assert.Contains(db.Notifications, n => n.RecipientAccountId == actors.ManagerId && n.Title.Contains("xác nhận nhận tiền"));
    }

    [Fact]
    public async Task SystemHardeningFixesReminderAuditContractCompletionExpiryReopenAndStaffFallback()
    {
        var auditContext = new SystemAuditContext();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .AddInterceptors(new AuditSaveChangesInterceptor(auditContext))
            .Options;

        await using var db = new AppDbContext(options);
        auditContext.Initialize("TestSeed");

        var customer1 = new Account { AccountType = AccountType.Customer, Status = AccountStatus.Active, Username = "c1", FullName = "Khách 1", PhoneNumber = "0901000001" };
        var customer2 = new Account { AccountType = AccountType.Customer, Status = AccountStatus.Active, Username = "c2", FullName = "Khách 2", PhoneNumber = "0901000002" };
        var staff = new Account { AccountType = AccountType.Internal, Status = AccountStatus.Active, Username = "st1", FullName = "NV 1", PhoneNumber = "0901000003" };
        var brand = new Brand { Name = "Uniqlo", DefaultCommissionRate = 15m, IsActive = true };
        var category = new Category { Name = "Áo", IsActive = true };
        var vnNow = VietnamTime.Now().DateTime;
        var slotStart = TimeOnly.FromDateTime(vnNow.AddMinutes(30));
        var slotEnd = slotStart.AddHours(1);
        var slot = new AppointmentTimeSlot { StartTime = slotStart, EndTime = slotEnd, MaxCustomers = 5, IsActive = true };

        db.AddRange(
            new CustomerProfile { Id = customer1.Id, Account = customer1, Status = CustomerStatus.Active },
            new CustomerProfile { Id = customer2.Id, Account = customer2, Status = CustomerStatus.Active },
            brand, category, slot);
        await db.SaveChangesAsync();

        // 1. AppointmentService must NOT notify other customers when no staff accounts exist
        var uow = new UnitOfWork(db, new ProductRepository(db), new AuthRepository(db), new AppointmentRepository(db), new NotificationRepository(db), new CustomerProfileRepository(db));
        var dispatcher = new RecordingNotificationService();
        var aptService = new AppointmentService(uow, dispatcher, db, NullLogger<AppointmentService>.Instance);
        var booked = await aptService.CreateAsync(customer1.Id, new CreateAppointmentRequest
        {
            AppointmentDate = DateOnly.FromDateTime(vnNow.AddDays(1)),
            TimeSlotId = slot.Id,
            EstimatedItemCount = 2
        });
        Assert.True(booked.IsSuccess, booked.Error?.Message);
        Assert.DoesNotContain(db.Notifications, n => n.RecipientAccountId == customer2.Id);
        Assert.Single(db.Notifications, n => n.RecipientAccountId == customer1.Id);

        // 2. AppointmentReminderJob initializes SystemAuditContext cleanly without crashing AuditSaveChangesInterceptor
        if (vnNow.TimeOfDay < TimeSpan.FromHours(21))
        {
            var upcomingApt = new Appointment
            {
                CustomerId = customer1.Id,
                TimeSlotId = slot.Id,
                AppointmentDate = DateOnly.FromDateTime(vnNow),
                EstimatedItemCount = 1,
                TrackingNumber = "APT-REM-01",
                Status = AppointmentStatus.Scheduled
            };
            db.Appointments.Add(upcomingApt);
            await db.SaveChangesAsync();

            var jobAudit = new SystemAuditContext();
            var reminderJob = new AppointmentReminderJob(uow, dispatcher, NullLogger<AppointmentReminderJob>.Instance, jobAudit);
            await reminderJob.ExecuteAsync(default);
            Assert.Equal(nameof(AppointmentReminderJob), jobAudit.Source);
            Assert.NotNull((await db.Appointments.FindAsync(upcomingApt.Id))!.ReminderSentAt);
        }

        // 3. ContractService marks linked CheckedIn appointment as Completed
        db.EmployeeProfiles.Add(new EmployeeProfile { Id = staff.Id, Account = staff, Status = EmployeeStatus.Working });
        var checkedInApt = new Appointment
        {
            CustomerId = customer1.Id,
            TimeSlotId = slot.Id,
            AppointmentDate = DateOnly.FromDateTime(vnNow),
            EstimatedItemCount = 1,
            TrackingNumber = "APT-CON-01",
            Status = AppointmentStatus.CheckedIn
        };
        db.Appointments.Add(checkedInApt);
        await db.SaveChangesAsync();

        var contractService = new ContractService(db, dispatcher);
        var nowUtc = DateTimeOffset.UtcNow;
        var contractRes = await contractService.CreateAsync(new CreateContractRequest
        {
            AppointmentId = checkedInApt.Id,
            SignedAt = nowUtc,
            EndsAt = nowUtc.AddDays(60),
            ExpiryHandling = "Return",
            Signature = new ContractImageRequest { ContentType = "image/png", Data = ValidPngBase64 },
            Products =
            [
                new ContractProductRequest
                {
                    Name = "Áo thun",
                    Size = "M",
                    ConditionPercentage = 95,
                    ListedPrice = 200_000m,
                    AgreedCommissionRate = 15m,
                    BrandId = brand.Id,
                    CategoryId = category.Id,
                    Images = []
                }
            ]
        }, staff.Id, default);
        Assert.True(contractRes.IsSuccess, contractRes.Error?.Message);
        Assert.Equal(AppointmentStatus.Completed, (await db.Appointments.FindAsync(checkedInApt.Id))!.Status);

        // 4. ExpiryProcessingService creates a new Pending record instead of attaching to a Completed one
        var contract = await db.ConsignmentContracts.SingleAsync(c => c.Id == contractRes.Data!.Id);
        contract.EndsAt = nowUtc.AddDays(-1);
        var prod1 = await db.Products.SingleAsync();
        prod1.OfferForSale();
        var prod2 = new Product { Name = "Áo len", Barcode = "OCS-EXP-02", Size = "L", BrandId = brand.Id, CategoryId = category.Id, IsReservedForWithdrawal = true };
        prod2.AssignConsignmentTerms(contract.Id, 300_000m, brand, 15m);
        prod2.OfferForSale();
        db.Products.Add(prod2);
        await db.SaveChangesAsync();

        var expiryService = new ExpiryProcessingService(db, new FixedClock(nowUtc), new ConfigurationBuilder().Build(), dispatcher);
        Assert.Equal(1, await expiryService.ExpireAsync(default));
        var firstCase = await db.ExpiryProcessings.SingleAsync();
        var returned = await expiryService.ConfirmReturnAsync(firstCase.Id, staff.Id, new ConfirmReturnRequest([prod1.Barcode]), default);
        Assert.True(returned.IsSuccess, returned.Error?.Message);
        Assert.Equal(ExpiryProcessingStatus.Completed, (await db.ExpiryProcessings.FindAsync(firstCase.Id))!.Status);

        // Release second product reservation and expire again -> must create a NEW Pending case
        prod2.IsReservedForWithdrawal = false;
        await db.SaveChangesAsync();
        Assert.Equal(1, await expiryService.ExpireAsync(default));
        var allCases = await db.ExpiryProcessings.OrderBy(x => x.CreatedAt).ToListAsync();
        Assert.Equal(2, allCases.Count);
        Assert.Contains(allCases, c => c.Status == ExpiryProcessingStatus.Pending);
    }
}
