using Microsoft.EntityFrameworkCore;
using Npgsql;
using OCS.Api.Common;
using OCS.Api.Consts;
using OCS.Api.Context;
using OCS.Api.Entities;
using OCS.Api.Models.Buyouts;
using OCS.Api.Models.Consignments;
using OCS.Api.Models.Contracts;
using OCS.Api.Authorization;
using OCS.Api.Interfaces.Services;

namespace OCS.Api.Services;

public sealed partial class BuyoutService(AppDbContext db, TimeProvider clock,
    IFcmService? fcmService = null, ILogger<BuyoutService>? logger = null)
{
    private const decimal MaxMoney = 9999999999999999.99m;

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1304", Justification = "EF Core translates ToLower to database LOWER.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1311", Justification = "EF Core translates ToLower to database LOWER.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1862", Justification = "StringComparison cannot be translated by EF Core PostgreSQL.")]
    public async Task<Result<IReadOnlyList<BuyoutCustomerResponse>>> FindCustomersAsync(Guid actor, string? query, CancellationToken ct)
    {
        if (!await EmployeeActive(actor, ct)) return Fail<IReadOnlyList<BuyoutCustomerResponse>>("BUYOUT.EMPLOYEE_INVALID", "Cần tài khoản nhân viên đang làm việc.");
        var term = query?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(term) || term.Length is < 2 or > 100)
            return Invalid<IReadOnlyList<BuyoutCustomerResponse>>("Nhập từ 2 đến 100 ký tự tên hoặc số điện thoại khách hàng.");
        var customers = await db.CustomerProfiles.AsNoTracking()
            .Where(c => c.Status == CustomerStatus.Active && c.Account.AccountType == AccountType.Customer && (c.Account.Status == AccountStatus.Active || c.Account.Status == AccountStatus.PendingActivation) &&
                (c.Account.FullName.ToLower().Contains(term) || c.Account.PhoneNumber.Contains(term)))
            .OrderBy(c => c.Account.FullName).ThenBy(c => c.Id).Take(20)
            .Select(c => new BuyoutCustomerResponse(c.Id, c.Account.FullName, c.Account.PhoneNumber)).ToListAsync(ct);
        return Result.Success<IReadOnlyList<BuyoutCustomerResponse>>(customers);
    }

    public async Task<Result<ContractCustomerResponse>> CreateCustomerAsync(Guid actor, ReceptionCustomerInfoDto request, CancellationToken ct)
    {
        if (!await EmployeeActive(actor, ct)) return Fail<ContractCustomerResponse>("BUYOUT.EMPLOYEE_INVALID", "Cần tài khoản nhân viên đang làm việc.");
        var name = request.FullName?.Trim() ?? string.Empty;
        var phone = request.PhoneNumber?.Trim() ?? string.Empty;
        if (name.Length is < 1 or > 200 || phone.Length != 10 || phone[0] != '0' || phone.Any(c => c < '0' || c > '9'))
            return Invalid<ContractCustomerResponse>("Vui lòng nhập họ tên và số điện thoại hợp lệ.");
        var email = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim();
        var identity = string.IsNullOrWhiteSpace(request.IdentityNumber) ? null : request.IdentityNumber.Trim();
        var bank = new[] { request.BankCode, request.BankAccountNumber, request.BankAccountHolderName };
        if (bank.Any(x => !string.IsNullOrWhiteSpace(x)) && bank.Any(string.IsNullOrWhiteSpace))
            return Invalid<ContractCustomerResponse>("Vui lòng nhập đầy đủ thông tin tài khoản ngân hàng.");
        var normalizedEmail = EmailIdentity.Normalize(email);
        if (email is not null && normalizedEmail is null) return Invalid<ContractCustomerResponse>("Email không hợp lệ.");
        if (await db.Accounts.AnyAsync(a => (a.AccountType == AccountType.Customer && (a.PhoneNumber == phone || (identity != null && a.IdentityNumber == identity))) || (normalizedEmail != null && a.NormalizedEmail == normalizedEmail), ct))
            return Conflict<ContractCustomerResponse>("Số điện thoại, email hoặc giấy tờ đã được sử dụng. Hãy tra cứu hồ sơ hiện có.");
        var id = Guid.NewGuid();
        var account = new Account { Id = id, AccountType = AccountType.Customer, FullName = name, PhoneNumber = phone, Email = email, IdentityNumber = identity, Status = AccountStatus.Active, CreatedByAccountId = actor };
        var profile = new CustomerProfile { Id = id, Account = account, Status = CustomerStatus.Active, Address = request.Address?.Trim(), BankCode = request.BankCode?.Trim().ToUpperInvariant(), BankAccountNumber = request.BankAccountNumber?.Trim(), BankAccountHolderName = request.BankAccountHolderName?.Trim() };
        db.Accounts.Add(account);
        db.CustomerProfiles.Add(profile);
        db.AccountRoles.Add(new AccountRole { AccountId = id, RoleId = Role.CustomerRoleId });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }) { return Conflict<ContractCustomerResponse>("Thông tin khách đã tồn tại. Hãy tra cứu hồ sơ hiện có."); }
        return Result.Success(new ContractCustomerResponse(id, name, phone, account.Email, account.IdentityNumber, profile.Address, profile.BankCode, profile.BankAccountNumber, profile.BankAccountHolderName, account.Version, profile.Version));
    }

    public async Task<Result<BuyoutInspectionResponse>> InspectAsync(Guid actor, CreateBuyoutInspectionRequest request, CancellationToken ct)
    {
        if (!await EmployeeActive(actor, ct)) return Fail<BuyoutInspectionResponse>("BUYOUT.EMPLOYEE_INVALID", "Cần tài khoản nhân viên đang làm việc.");
        if (!request.Passed || request.CustomerId == Guid.Empty || request.BrandId == Guid.Empty || request.CategoryId == Guid.Empty ||
            string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 200 || string.IsNullOrWhiteSpace(request.Size) || request.Size.Trim().Length > 30 ||
            string.IsNullOrWhiteSpace(request.InspectionNotes) || request.InspectionNotes.Trim().Length > 1000 || request.Description?.Length > 2000 || request.Material?.Length > 100 || request.ConditionPercentage is < 0 or > 100)
            return Invalid<BuyoutInspectionResponse>("Cần kết quả kiểm định đạt và thông tin sản phẩm hợp lệ.");
        var customerName = await db.CustomerProfiles.Where(c => c.Id == request.CustomerId && c.Status == CustomerStatus.Active && (c.Account.Status == AccountStatus.Active || c.Account.Status == AccountStatus.PendingActivation) && c.Account.AccountType == AccountType.Customer).Select(c => c.Account.FullName).SingleOrDefaultAsync(ct);
        if (customerName is null)
            return Invalid<BuyoutInspectionResponse>("Khách hàng không tồn tại hoặc không hoạt động.");
        var brandName = await db.Brands.Where(b => b.Id == request.BrandId && b.IsActive).Select(b => b.Name).SingleOrDefaultAsync(ct);
        var categoryName = await db.Categories.Where(c => c.Id == request.CategoryId && c.IsActive).Select(c => c.Name).SingleOrDefaultAsync(ct);
        if (brandName is null || categoryName is null)
            return Invalid<BuyoutInspectionResponse>("Thương hiệu và danh mục phải đang hoạt động.");
        var i = new BuyoutInspection { CustomerId = request.CustomerId, InspectedByEmployeeId = actor, Name = request.Name.Trim(), Size = request.Size.Trim(), Material = string.IsNullOrWhiteSpace(request.Material) ? null : request.Material.Trim(), Description = request.Description?.Trim(), ConditionPercentage = request.ConditionPercentage, BrandId = request.BrandId, CategoryId = request.CategoryId, InspectionNotes = request.InspectionNotes.Trim(), CreatedAt = clock.GetUtcNow() };
        db.BuyoutInspections.Add(i);
        await db.SaveChangesAsync(ct);
        return Result.Success(new BuyoutInspectionResponse(i.Id, i.CustomerId, i.Name, i.Size, i.Description, i.ConditionPercentage, i.BrandId, i.CategoryId, i.InspectionNotes, i.InspectedByEmployeeId, i.CreatedAt, true, customerName, brandName, categoryName, i.Material));
    }

    public async Task<Result<IReadOnlyList<BuyoutInspectionResponse>>> ListInspectionsAsync(Guid? customerId, CancellationToken ct)
    {
        var query = db.BuyoutInspections.AsNoTracking();
        if (customerId.HasValue) query = query.Where(i => i.CustomerId == customerId.Value);
        var result = await query.OrderByDescending(i => i.CreatedAt).ThenBy(i => i.Id)
            .Select(i => new BuyoutInspectionResponse(i.Id, i.CustomerId, i.Name, i.Size, i.Description, i.ConditionPercentage,
                i.BrandId, i.CategoryId, i.InspectionNotes, i.InspectedByEmployeeId, i.CreatedAt,
                !db.BuyoutProposalItems.Any(p => p.InspectionId == i.Id && p.IsActive), i.Customer.Account.FullName, i.Brand.Name, i.Category.Name, i.Material)).ToListAsync(ct);
        return Result.Success<IReadOnlyList<BuyoutInspectionResponse>>(result);
    }

    public async Task<Result<BuyoutResponse>> CreateAsync(Guid actor, CreateBuyoutRequest request, CancellationToken ct)
    {
        if (!await EmployeeActive(actor, ct)) return Fail<BuyoutResponse>("BUYOUT.EMPLOYEE_INVALID", "Cần tài khoản nhân viên đang làm việc.");
        if (request.InspectionId == Guid.Empty || !Money(request.PurchasePrice) || request.PurchasePrice == 0 || !Money(request.ListedPrice) || request.ListedPrice == 0) return Invalid<BuyoutResponse>("Cần bản kiểm định và giá mua, giá bán hợp lệ.");
        var inspection = await db.BuyoutInspections.Include(i => i.Customer).ThenInclude(c => c.Account).Include(i => i.Brand).Include(i => i.Category).SingleOrDefaultAsync(i => i.Id == request.InspectionId, ct);
        if (inspection is null) return Missing<BuyoutResponse>();
        if (inspection.Customer.Status != CustomerStatus.Active || (inspection.Customer.Account.Status != AccountStatus.Active && inspection.Customer.Account.Status != AccountStatus.PendingActivation) || !inspection.Brand.IsActive || !inspection.Category.IsActive)
            return Invalid<BuyoutResponse>("Khách hàng, thương hiệu và danh mục phải đang hoạt động.");
        if (await db.BuyoutProposalItems.AnyAsync(i => i.InspectionId == inspection.Id && i.IsActive, ct)) return Conflict<BuyoutResponse>("Sản phẩm kiểm định đã có phiếu thu mua đang hoạt động.");
        await using var transaction = await LockApprovalConfigAsync(ct);
        var config = await GetApprovalConfigAsync(ct);
        var autoApproved = config.Enabled && config.Threshold.HasValue && request.PurchasePrice <= config.Threshold.Value && request.ListedPrice >= request.PurchasePrice;
        var buyout = new Buyout { CustomerId = inspection.CustomerId, CreatedByEmployeeId = actor, TotalPurchasePrice = request.PurchasePrice, CreatedAt = clock.GetUtcNow() };
        buyout.IsAutoApproved = autoApproved;
        buyout.Status = autoApproved ? BuyoutStatus.Approved : BuyoutStatus.Pending;
        buyout.ApprovalDecisionReason = !config.Enabled ? "Disabled" : request.ListedPrice < request.PurchasePrice ? "BelowPurchasePrice" : autoApproved ? "WithinThreshold" : "AboveThreshold";
        buyout.AppliedApprovalThreshold = config.Enabled ? config.Threshold : null;
        buyout.ApprovalConfigurationVersion = config.Version;
        buyout.ApprovalDecidedAt = clock.GetUtcNow();
        buyout.BuyoutNumber = await BuyoutNumberGenerator.GenerateAsync(db, buyout.CreatedAt, ct);
        var item = new BuyoutProposalItem { BuyoutId = buyout.Id, InspectionId = inspection.Id, ListedPrice = request.ListedPrice, Buyout = buyout, Inspection = inspection };
        db.BuyoutProposalItems.Add(item);
        if (autoApproved)
            db.AuditLogs.Add(new AuditLog
            {
                ActorType = AuditActorType.System,
                Action = "BuyoutAutoApproved",
                EntityType = nameof(Buyout),
                EntityId = buyout.Id.ToString(),
                Source = "Buyout",
                OccurredAt = buyout.ApprovalDecidedAt!.Value,
                RecordedAt = buyout.ApprovalDecidedAt.Value,
                Changes = System.Text.Json.JsonSerializer.Serialize(new { buyout.ApprovalDecisionReason, buyout.AppliedApprovalThreshold, buyout.ApprovalConfigurationVersion })
            });
        var reviewers = autoApproved ? [] : await db.Accounts.Where(a => a.AccountType == AccountType.Internal && a.Status == AccountStatus.Active &&
            a.EmployeeProfile != null && a.EmployeeProfile.Status == EmployeeStatus.Working &&
            a.AccountRoles.Any(ar => ar.Role.Code == "Admin" || ar.Role.Code == "Manager") &&
            a.AccountRoles.Any(ar => ar.Role.RolePermissions.Any(rp => rp.Permission.Code == PermissionCatalog.ProductsApprove)))
            .Select(a => a.Id).Distinct().ToListAsync(ct);
        var now = clock.GetUtcNow();
        var notifications = new List<Notification>();
        foreach (var reviewer in reviewers)
            notifications.Add(new Notification
            {
                RecipientAccountId = reviewer,
                SenderAccountId = actor,
                Type = NotificationType.System,
                Category = "Buyout",
                Link = "/shop/buyouts",
                Title = "Phiếu mua đứt chờ duyệt",
                Content = $"Phiếu {buyout.BuyoutNumber} đang chờ xét duyệt.",
                SentAt = now,
                CreatedAt = now
            });
        db.Notifications.AddRange(notifications);
        try { await db.SaveChangesAsync(ct); if (transaction is not null) await transaction.CommitAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }) { return Conflict<BuyoutResponse>("Sản phẩm kiểm định đã có phiếu thu mua đang hoạt động."); }
        foreach (var notification in notifications) await DispatchNotificationAsync(notification, ct);
        return Result.Success(Map(buyout, item, null));
    }

    public async Task<Result<BuyoutResponse>> GetAsync(Guid id, CancellationToken ct)
    {
        var item = await Items().SingleOrDefaultAsync(x => x.BuyoutId == id, ct);
        return item is null ? Missing<BuyoutResponse>() : Result.Success(Map(item.Buyout, item, item.Buyout.Products.SingleOrDefault()));
    }

    public async Task<Result<BuyoutReceiptResponse>> GetReceiptAsync(Guid id, CancellationToken ct)
    {
        var item = await Items().AsNoTracking().Include(i => i.Buyout).ThenInclude(b => b.Customer).ThenInclude(c => c.Account)
            .SingleOrDefaultAsync(i => i.BuyoutId == id && i.Buyout.PaidAt != null, ct);
        if (item is null) return Missing<BuyoutReceiptResponse>();
        var transaction = await db.FinancialTransactions.AsNoTracking().Include(t => t.PerformedByEmployee).ThenInclude(e => e.Account)
            .SingleOrDefaultAsync(t => t.BuyoutId == id && t.Type == FinancialTransactionType.Expense && t.Status == FinancialTransactionStatus.Success, ct);
        if (transaction is null) return Missing<BuyoutReceiptResponse>();
        return Result.Success(new BuyoutReceiptResponse(item.BuyoutId, item.Buyout.BuyoutNumber, item.Buyout.CustomerId,
            item.Buyout.Customer.Account.FullName, item.Inspection.Name, item.Inspection.Size, item.Inspection.ConditionPercentage,
            transaction.Amount, item.ListedPrice, transaction.Id, transaction.PaymentMethod.ToString(), transaction.BankTransactionReference,
            transaction.OccurredAt, transaction.PerformedByEmployeeId, transaction.PerformedByEmployee.Account.FullName,
            item.Buyout.Products.SingleOrDefault()?.Barcode));
    }

    public async Task<Result<IReadOnlyList<BuyoutResponse>>> ListAsync(CancellationToken ct)
    {
        var items = await Items().AsNoTracking().OrderByDescending(i => i.Buyout.CreatedAt).ThenBy(i => i.BuyoutId).ToListAsync(ct);
        return Result.Success<IReadOnlyList<BuyoutResponse>>(items.Select(i => Map(i.Buyout, i, i.Buyout.Products.SingleOrDefault())).ToArray());
    }

    public async Task<Result<BuyoutResponse>> ReviewAsync(Guid id, Guid actor, ReviewBuyoutRequest request, CancellationToken ct)
    {
        if (!await EmployeeActive(actor, ct)) return Fail<BuyoutResponse>("BUYOUT.EMPLOYEE_INVALID", "Cần tài khoản nhân viên đang làm việc.");
        var item = await Items().SingleOrDefaultAsync(x => x.BuyoutId == id, ct);
        if (item is null) return Missing<BuyoutResponse>();
        var b = item.Buyout;
        if (request.ExpectedVersion == Guid.Empty || b.Version != request.ExpectedVersion || b.Status != BuyoutStatus.Pending || b.PaidAt is not null)
            return Conflict<BuyoutResponse>("Phiếu đã thay đổi hoặc không còn chờ duyệt.");
        if (!request.Approve && (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length > 1000)) return Invalid<BuyoutResponse>("Cần lý do từ chối, tối đa 1000 ký tự.");
        b.Status = request.Approve ? BuyoutStatus.Approved : BuyoutStatus.Rejected;
        b.ApprovedByEmployeeId = request.Approve ? actor : null;
        b.RejectionReason = request.Approve ? null : request.Reason!.Trim();
        b.Version = Guid.NewGuid();
        if (!request.Approve) item.IsActive = false;
        var now = clock.GetUtcNow();
        var notification = new Notification
        {
            RecipientAccountId = b.CreatedByEmployeeId,
            SenderAccountId = actor,
            Type = NotificationType.System,
            Category = "Buyout",
            Link = "/shop/buyouts",
            Title = request.Approve ? "Phiếu mua đứt đã được duyệt" : "Phiếu mua đứt bị từ chối",
            Content = request.Approve ? $"Phiếu {b.BuyoutNumber} đã được duyệt và có thể ghi nhận chi tiền." : $"Phiếu {b.BuyoutNumber} đã bị từ chối. Xem chi tiết để biết lý do.",
            SentAt = now,
            CreatedAt = now
        };
        db.Notifications.Add(notification);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict<BuyoutResponse>("Phiếu đã thay đổi. Vui lòng tải lại."); }
        await DispatchNotificationAsync(notification, ct);
        return Result.Success(Map(b, item, null));
    }

    private async Task DispatchNotificationAsync(Notification notification, CancellationToken ct)
    {
        if (fcmService is null) return;
        var targetLink = !string.IsNullOrWhiteSpace(notification.Link) ? notification.Link : "/shop/buyouts";
        try
        {
            await fcmService.SendPushToUserAsync(notification.RecipientAccountId, notification.Title, notification.Content,
                new Dictionary<string, string>
                {
                    ["notificationId"] = notification.Id.ToString(),
                    ["type"] = notification.Type.ToString(),
                    ["category"] = notification.Category ?? "Buyout",
                    ["recipientAccountId"] = notification.RecipientAccountId.ToString(),
                    ["link"] = targetLink,
                    ["url"] = targetLink
                }, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger?.LogWarning(ex, "Push dispatch failed for buyout notification {NotificationId}", notification.Id);
        }
    }

    public async Task<Result<BuyoutResponse>> PayAsync(Guid id, Guid actor, PayBuyoutRequest request, CancellationToken ct)
    {
        if (!await EmployeeActive(actor, ct)) return Fail<BuyoutResponse>("BUYOUT.EMPLOYEE_INVALID", "Cần tài khoản nhân viên đang làm việc.");
        var item = await Items().Include(i => i.Inspection).ThenInclude(i => i.Brand).Include(i => i.Inspection).ThenInclude(i => i.Category).SingleOrDefaultAsync(x => x.BuyoutId == id, ct);
        if (item is null) return Missing<BuyoutResponse>();
        var b = item.Buyout;
        if (request.ExpectedVersion == Guid.Empty || b.Version != request.ExpectedVersion || b.Status != BuyoutStatus.Approved || (b.ApprovedByEmployeeId is null && !b.IsAutoApproved) || b.PaidAt is not null || b.Products.Count != 0)
            return Conflict<BuyoutResponse>("Phiếu chưa được duyệt, đã thay đổi hoặc đã chi tiền.");
        if (!request.CustomerAgreed || request.PaymentMethod is not ("Cash" or "BankTransfer") || request.StorageLocationId == Guid.Empty ||
            (request.PaymentMethod == "BankTransfer" && string.IsNullOrWhiteSpace(request.BankTransactionReference)) || request.BankTransactionReference?.Trim().Length > 100)
            return Invalid<BuyoutResponse>("Cần xác nhận khách đồng ý, hình thức chi hợp lệ, vị trí kho hoạt động và mã giao dịch khi chuyển khoản.");
        if (!await db.StorageLocations.AnyAsync(l => l.Id == request.StorageLocationId && l.IsActive, ct) || !item.Inspection.Brand.IsActive || !item.Inspection.Category.IsActive)
            return Invalid<BuyoutResponse>("Vị trí kho, thương hiệu và danh mục phải đang hoạt động.");
        var now = clock.GetUtcNow();
        var product = new Product { Name = item.Inspection.Name, Size = item.Inspection.Size, Material = item.Inspection.Material, Description = item.Inspection.Description, ConditionPercentage = item.Inspection.ConditionPercentage, BrandId = item.Inspection.BrandId, CategoryId = item.Inspection.CategoryId, StorageLocationId = request.StorageLocationId, ApprovalStatus = ProductApprovalStatus.Approved };
        product.AssignBuyoutTerms(b.Id, item.ListedPrice, b.TotalPurchasePrice);
        product.OfferForSale();
        b.PaidAt = now; b.PaidByEmployeeId = actor; b.Version = Guid.NewGuid();
        db.Products.Add(product);
        db.ProductStatusHistories.Add(new ProductStatusHistory { ProductId = product.Id, PreviousStatus = ProductStatus.PendingProcessing, NewStatus = ProductStatus.OnSale, ChangedByAccountId = actor, OccurredAt = now, Reason = "Customer agreed and buyout payment confirmed" });
        db.FinancialTransactions.Add(new FinancialTransaction { BuyoutId = b.Id, CustomerId = b.CustomerId, Type = FinancialTransactionType.Expense, Amount = b.TotalPurchasePrice, PaymentMethod = request.PaymentMethod == "Cash" ? PaymentMethod.Cash : PaymentMethod.BankTransfer, BankTransactionReference = request.BankTransactionReference?.Trim(), Status = FinancialTransactionStatus.Success, OccurredAt = now, PerformedByEmployeeId = actor });
        Notification? paidNotice = null;
        if (b.CustomerId != Guid.Empty)
        {
            paidNotice = NotificationHelper.Create(
                b.CustomerId,
                "Hoàn tất thanh toán thu mua đứt",
                $"Phiếu mua đứt {b.BuyoutNumber} cho sản phẩm {item.Inspection.Name} đã được thanh toán {b.TotalPurchasePrice:N0} đ thành công.",
                "Buyout",
                "/my-consignments",
                now,
                actor);
            db.Notifications.Add(paidNotice);
        }
        for (var attempt = 0; ; attempt++)
        {
            product.Barcode = await ProductBarcodeGenerator.GenerateAsync(db, ProductBarcodeGenerator.BuyoutPrefix, now, ct);
            try
            {
                await db.SaveChangesAsync(ct);
                break;
            }
            catch (DbUpdateConcurrencyException) { return Conflict<BuyoutResponse>("Phiếu đã thay đổi. Vui lòng tải lại."); }
            catch (DbUpdateException ex) when (attempt < 3 && ProductBarcodeGenerator.IsBarcodeUniqueViolation(ex)) { }
        }
        if (paidNotice is not null) await DispatchNotificationAsync(paidNotice, ct);
        return Result.Success(Map(b, item, product));
    }

    private IQueryable<BuyoutProposalItem> Items() => db.BuyoutProposalItems.Include(i => i.Inspection).ThenInclude(i => i.Customer).ThenInclude(c => c.Account)
        .Include(i => i.Inspection).ThenInclude(i => i.Brand).Include(i => i.Inspection).ThenInclude(i => i.Category)
        .Include(i => i.Buyout).ThenInclude(b => b.Products);
    private Task<bool> EmployeeActive(Guid actor, CancellationToken ct) => db.EmployeeProfiles.AnyAsync(e => e.Id == actor && e.Status == EmployeeStatus.Working && e.Account.Status == AccountStatus.Active && e.Account.AccountType == AccountType.Internal, ct);
    private static bool Money(decimal value) => value >= 0 && value <= MaxMoney && decimal.Round(value, 2) == value;
    private static BuyoutResponse Map(Buyout b, BuyoutProposalItem i, Product? p) => new(b.Id, b.BuyoutNumber, b.CustomerId, i.InspectionId, b.CreatedByEmployeeId, b.ApprovedByEmployeeId, b.PaidAt.HasValue ? "Paid" : b.Status.ToString(), b.TotalPurchasePrice, i.ListedPrice, b.Version, b.CreatedAt, b.PaidAt, b.PaidByEmployeeId, b.RejectionReason, p?.Id, p?.Barcode, new BuyoutInspectionSnapshot(i.Inspection.Id, i.Inspection.CustomerId, i.Inspection.Name, i.Inspection.Size, i.Inspection.Description, i.Inspection.ConditionPercentage, i.Inspection.BrandId, i.Inspection.CategoryId, i.Inspection.InspectionNotes, i.Inspection.InspectedByEmployeeId, i.Inspection.CreatedAt, i.Inspection.Brand.Name, i.Inspection.Category.Name, i.Inspection.Material), i.Inspection.Customer.Account.FullName, b.IsAutoApproved, b.ApprovalDecisionReason, b.AppliedApprovalThreshold, b.ApprovalConfigurationVersion, b.ApprovalDecidedAt);
    private static Result<T> Invalid<T>(string message) => Result.Failure<T>(ApplicationError.Validation("BUYOUT.INVALID", message));
    private static Result<T> Conflict<T>(string message) => Result.Failure<T>(ApplicationError.Conflict("BUYOUT.CONFLICT", message));
    private static Result<T> Missing<T>() => Result.Failure<T>(ApplicationError.NotFound("BUYOUT.NOT_FOUND", "Không tìm thấy phiếu thu mua hoặc bản kiểm định."));
    private static Result<T> Fail<T>(string code, string message) => Result.Failure<T>(ApplicationError.Forbidden(code, message));
}

