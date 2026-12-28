using System.Data;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using OCS.Api.Authorization;
using OCS.Api.Common;
using OCS.Api.Consts;
using OCS.Api.Entities;
using OCS.Api.Models.Settlements;

namespace OCS.Api.Services;

public sealed partial class SettlementService
{
    /// <param name="finalSettlementOnly">
    /// Restricts callers without settlements.manage to finished contracts and leaves the service fee to the manager.
    /// </param>
    public async Task<Result<PayoutDto>> CreatePayoutAsync(Guid contractId, Guid actor, CreatePayoutRequest request, CancellationToken ct,
        bool finalSettlementOnly = false)
    {
        if (request.ServiceFee < 0 || decimal.Round(request.ServiceFee, 2) != request.ServiceFee || request.ServiceFee > 9999999999999999m ||
            request.ServiceFeeDescription?.Length > 1000 ||
            (request.ServiceFee > 0 && string.IsNullOrWhiteSpace(request.ServiceFeeDescription)))
            return Invalid<PayoutDto>("SETTLEMENT.SERVICE_FEE", "Phí dịch vụ phải không âm, tối đa 2 chữ số thập phân; cần mô tả khi thu phí.");
        if (finalSettlementOnly && request.ServiceFee > 0)
            return Result.Failure<PayoutDto>(ApplicationError.Forbidden("SETTLEMENT.SERVICE_FEE_FORBIDDEN",
                "Chỉ quản lý được nhập phí dịch vụ. Hãy lập lệnh chi không kèm phí."));
        await using var tx = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct) : null;
        var contract = await db.ConsignmentContracts
            .Include(x => x.Customer)
            .SingleOrDefaultAsync(x => x.Id == contractId, ct);
        if (contract is null) return Missing<PayoutDto>();
        var (salesLines, compLines, isMidTerm) = await SplitEligibleLinesAsync(contractId, ct);
        if (finalSettlementOnly && isMidTerm)
            return Result.Failure<PayoutDto>(ApplicationError.Forbidden("SETTLEMENT.CONTRACT_NOT_FINISHED",
                "Nhân viên chỉ được lập lệnh chi khi hợp đồng đã hết hạn hoặc toàn bộ sản phẩm đã xử lý."));
        var blockReason = await GetBlockReasonAsync(contractId, ct, compLines.Count > 0);
        if (blockReason is not null) return Conflict<PayoutDto>(blockReason);
        var lines = isMidTerm ? compLines : [.. salesLines, .. compLines];
        if (lines.Count == 0) return Conflict<PayoutDto>("Chưa có khoản tiền đủ điều kiện để quyết toán.");
        if (request.ServiceFee > 0)
            lines.Add(new SettlementLineDto(nameof(PayoutLineType.ServiceFee), request.ServiceFeeDescription!.Trim(), -request.ServiceFee, null, null));
        var total = decimal.Round(lines.Sum(x => x.Amount), 2, MidpointRounding.AwayFromZero);
        if (total <= 0) return Conflict<PayoutDto>("Tổng số tiền chi trả phải lớn hơn 0.");

        var now = clock.GetUtcNow();
        var payout = new Payout
        {
            PayoutNumber = $"PO-{now:yyyyMMddHHmmss}-{Guid.NewGuid():N}"[..28],
            ConsignmentContractId = contractId,
            CreatedByEmployeeId = actor,
            BankCode = FirstNonEmpty(contract.BankCodeSnapshot, contract.Customer?.BankCode),
            BankAccountNumber = FirstNonEmpty(contract.BankAccountNumberSnapshot, contract.Customer?.BankAccountNumber),
            BankAccountHolder = FirstNonEmpty(contract.BankAccountHolderSnapshot, contract.Customer?.BankAccountHolderName),
            TotalAmount = total,
            Status = PayoutStatus.Pending,
            CreatedAt = now,
            Details = lines.Select(line => new PayoutDetail
            {
                Type = Enum.Parse<PayoutLineType>(line.Type),
                Description = line.Description,
                Amount = line.Amount,
                ProductId = line.ProductId,
                IncidentReportId = line.IncidentReportId
            }).ToList()
        };
        db.Payouts.Add(payout);
        var pendingNotices = new List<Notification>();
        var approvers = await NotificationHelper.GetInternalRecipientsByPermissionAsync(
            db, PermissionCatalog.SettlementsManage, excludeAccountId: actor, requireManagerOrAdmin: true, cancellationToken: ct);
        foreach (var approverId in approvers)
        {
            pendingNotices.Add(NotificationHelper.Create(
                approverId,
                "Lệnh quyết toán chờ duyệt",
                $"Lệnh chi {payout.PayoutNumber} ({payout.TotalAmount:N0} đ) của hợp đồng {contract.ContractNumber} đang chờ duyệt.",
                "Payment",
                "/shop/settlement",
                now,
                actor));
        }
        if (pendingNotices.Count > 0) db.Notifications.AddRange(pendingNotices);
        if (!await PersistAsync(tx, ct))
            return Conflict<PayoutDto>("Dữ liệu quyết toán đã thay đổi. Vui lòng tải lại trước khi tạo lệnh chi.");
        if (pendingNotices.Count > 0) await NotificationHelper.DispatchAllAsync(notifications, pendingNotices, ct);
        var result = await PayoutDetailAsync(payout.Id, ct);
        return result;
    }

    public async Task<Result<PayoutDto>> ApproveAsync(Guid id, Guid actor, CancellationToken ct)
    {
        var payout = await Payouts().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (payout is null) return Missing<PayoutDto>();
        if (payout.Status != PayoutStatus.Pending) return Conflict<PayoutDto>("Lệnh chi không còn chờ duyệt.");
        if (string.IsNullOrWhiteSpace(payout.BankCode) || string.IsNullOrWhiteSpace(payout.BankAccountNumber) ||
            string.IsNullOrWhiteSpace(payout.BankAccountHolder))
            return Conflict<PayoutDto>("Cần nhập đủ thông tin tài khoản nhận trước khi duyệt lệnh chi.");
        var approvedAt = clock.GetUtcNow();
        payout.Status = PayoutStatus.Approved;
        payout.ApprovedByEmployeeId = actor;
        payout.ApprovedAt = approvedAt;
        payout.UpdatedAt = approvedAt;
        await MarkLinkedIncidentsCompensatedAsync([payout], approvedAt, ct);
        var pendingNotices = new List<Notification>();
        if (payout.CreatedByEmployeeId is Guid creatorId &&
            creatorId != actor &&
            await NotificationHelper.IsActiveInternalAccountAsync(db, creatorId, ct))
        {
            pendingNotices.Add(NotificationHelper.Create(
                creatorId,
                "Lệnh quyết toán đã được duyệt",
                $"Lệnh chi {payout.PayoutNumber} ({payout.TotalAmount:N0} đ) đã được duyệt và sẵn sàng chuyển khoản giải ngân.",
                "Payment",
                "/shop/settlement",
                approvedAt,
                actor));
        }
        if (payout.ConsignmentContract.CustomerId is Guid customerId && customerId != Guid.Empty)
        {
            pendingNotices.Add(NotificationHelper.Create(
                customerId,
                "Lệnh quyết toán ký gửi đã được duyệt",
                $"Lệnh chi {payout.PayoutNumber} ({payout.TotalAmount:N0} đ) cho hợp đồng {payout.ConsignmentContract.ContractNumber} đã được duyệt và đang chờ cửa hàng chuyển khoản.",
                "Payment",
                "/my-consignments",
                approvedAt,
                actor));
        }
        if (pendingNotices.Count > 0) db.Notifications.AddRange(pendingNotices);
        var saved = await SavePayoutAsync(payout, ct);
        if (saved.IsSuccess && pendingNotices.Count > 0)
            await NotificationHelper.DispatchAllAsync(notifications, pendingNotices, ct);
        return saved;
    }

    public async Task<Result<PayoutDto>> UpdatePaymentAsync(Guid id, Guid actor, UpdatePayoutPaymentRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.BankCode) || request.BankCode.Trim().Length > 50 ||
            string.IsNullOrWhiteSpace(request.BankAccountNumber) || request.BankAccountNumber.Trim().Length > 50 ||
            string.IsNullOrWhiteSpace(request.BankAccountHolder) || request.BankAccountHolder.Trim().Length > 200 ||
            string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length > 1000)
            return Invalid<PayoutDto>("SETTLEMENT.PAYMENT", "Cần đủ thông tin ngân hàng và lý do cập nhật.");
        var payout = await Payouts().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (payout is null) return Missing<PayoutDto>();
        if (payout.Status != PayoutStatus.Pending) return Conflict<PayoutDto>("Thông tin thanh toán đã khóa sau khi duyệt.");
        payout.BankCode = request.BankCode.Trim();
        payout.BankAccountNumber = request.BankAccountNumber.Trim();
        payout.BankAccountHolder = request.BankAccountHolder.Trim();
        payout.UpdatedAt = clock.GetUtcNow();
        db.AuditLogs.Add(new AuditLog
        {
            ActorAccountId = actor,
            ActorType = AuditActorType.User,
            Action = "UpdatePayment",
            EntityType = nameof(Payout),
            EntityId = payout.Id.ToString(),
            Reason = request.Reason.Trim(),
            Source = "SettlementService",
            OccurredAt = payout.UpdatedAt.Value
        });
        return await SavePayoutAsync(payout, ct);
    }

    public async Task<Result<PayoutDto>> UpdateServiceFeeAsync(Guid id, Guid actor, UpdatePayoutServiceFeeRequest request, CancellationToken ct)
    {
        if (request.ServiceFee < 0 || decimal.Round(request.ServiceFee, 2) != request.ServiceFee || request.ServiceFee > 9999999999999999m ||
            request.Description?.Length > 1000 || (request.ServiceFee > 0 && string.IsNullOrWhiteSpace(request.Description)) ||
            string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length > 1000)
            return Invalid<PayoutDto>("SETTLEMENT.SERVICE_FEE", "Phí dịch vụ hoặc lý do cập nhật không hợp lệ.");
        var payout = await Payouts().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (payout is null) return Missing<PayoutDto>();
        if (payout.Status != PayoutStatus.Pending) return Conflict<PayoutDto>("Bảng kê đã khóa sau khi duyệt hoặc từ chối.");
        var net = payout.Details.Where(x => x.Type != PayoutLineType.ServiceFee).Sum(x => x.Amount) - request.ServiceFee;
        if (net <= 0) return Invalid<PayoutDto>("SETTLEMENT.TOTAL", "Số tiền thực trả phải lớn hơn 0.");
        var feeLine = payout.Details.SingleOrDefault(x => x.Type == PayoutLineType.ServiceFee);
        if (request.ServiceFee == 0 && feeLine is not null)
        {
            payout.Details.Remove(feeLine);
            db.PayoutDetails.Remove(feeLine);
        }
        else if (request.ServiceFee > 0 && feeLine is null)
        {
            payout.Details.Add(new PayoutDetail
            {
                PayoutId = payout.Id,
                Type = PayoutLineType.ServiceFee,
                Description = request.Description!.Trim(),
                Amount = -request.ServiceFee
            });
        }
        else if (feeLine is not null)
        {
            feeLine.Description = request.Description!.Trim();
            feeLine.Amount = -request.ServiceFee;
        }
        payout.TotalAmount = net;
        payout.UpdatedAt = clock.GetUtcNow();
        db.AuditLogs.Add(new AuditLog
        {
            ActorAccountId = actor,
            ActorType = AuditActorType.User,
            Action = "UpdateServiceFee",
            EntityType = nameof(Payout),
            EntityId = payout.Id.ToString(),
            Reason = request.Reason.Trim(),
            Source = "SettlementService",
            OccurredAt = payout.UpdatedAt.Value
        });
        return await SavePayoutAsync(payout, ct);
    }

    public async Task<Result<PayoutDto>> RejectAsync(Guid id, Guid actor, RejectPayoutRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length > 1000)
            return Invalid<PayoutDto>("SETTLEMENT.REJECTION", "Cần nhập lý do từ chối, tối đa 1000 ký tự.");
        var payout = await Payouts().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (payout is null) return Missing<PayoutDto>();
        if (payout.Status != PayoutStatus.Pending) return Conflict<PayoutDto>("Chỉ có thể từ chối lệnh chi đang chờ duyệt.");
        var rejectedAt = clock.GetUtcNow();
        payout.Status = PayoutStatus.Rejected;
        payout.RejectedByEmployeeId = actor;
        payout.RejectedAt = rejectedAt;
        payout.RejectionReason = request.Reason.Trim();
        payout.UpdatedAt = rejectedAt;
        foreach (var line in payout.Details) line.IsReleased = true;
        var pendingNotices = new List<Notification>();
        if (payout.CreatedByEmployeeId is Guid creatorId &&
            creatorId != actor &&
            await NotificationHelper.IsActiveInternalAccountAsync(db, creatorId, ct))
        {
            pendingNotices.Add(NotificationHelper.Create(
                creatorId,
                "Lệnh quyết toán bị từ chối",
                $"Lệnh chi {payout.PayoutNumber} của hợp đồng {payout.ConsignmentContract.ContractNumber} đã bị từ chối. Lý do: {payout.RejectionReason}.",
                "Payment",
                "/shop/settlement",
                rejectedAt,
                actor));
        }
        if (pendingNotices.Count > 0) db.Notifications.AddRange(pendingNotices);
        var saved = await SavePayoutAsync(payout, ct);
        if (saved.IsSuccess && pendingNotices.Count > 0)
            await NotificationHelper.DispatchAllAsync(notifications, pendingNotices, ct);
        return saved;
    }

    public async Task<Result<PayoutDto>> RecordTransferAsync(Guid id, Guid actor, RecordPayoutTransferRequest request, CancellationToken ct)
    {
        var proof = NormalizeProof(request.ProofUrl);
        if (proof is null || string.IsNullOrWhiteSpace(request.BankTransactionReference) || request.BankTransactionReference.Trim().Length > 100)
            return Invalid<PayoutDto>("SETTLEMENT.TRANSFER", "Cần ảnh chứng từ hợp lệ và mã giao dịch chuyển khoản.");
        var key = imageStore.GetKey(proof);
        if (key is null || await imageStore.ReadAsync(key, ct) is null)
            return Invalid<PayoutDto>("SETTLEMENT.PROOF", "Ảnh chứng từ không tồn tại trên R2 hoặc không hợp lệ.");
        // Compare storage identity, regardless of URL prefix casing or percent-encoding aliases.
        proof = "/api/storage/" + string.Join('/', key.Split('/').Select(Uri.EscapeDataString));
        await using var tx = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct) : null;
        var payout = await Payouts().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (payout is null) return Missing<PayoutDto>();
        if (payout.Status != PayoutStatus.Approved) return Conflict<PayoutDto>("Chỉ lệnh đã duyệt mới được ghi nhận chuyển khoản.");
        if (string.IsNullOrWhiteSpace(payout.BankCode) || string.IsNullOrWhiteSpace(payout.BankAccountNumber) ||
            string.IsNullOrWhiteSpace(payout.BankAccountHolder))
            return Conflict<PayoutDto>("Lệnh chi thiếu thông tin tài khoản nhận; cần quy trình điều chỉnh trước khi giải ngân.");
        if (await db.Payouts.AnyAsync(x => x.Id != id && x.ProofUrl == proof, ct))
            return Conflict<PayoutDto>("Chứng từ này đã gắn với lệnh chi khác.");
        // Older rows can contain noncanonical prefixes/escaping. Check only these candidates
        // by storage key, without rewriting historical payout or financial records.
#pragma warning disable CA1847 // EF Core translates string.Contains(string) reliably across providers.
        var legacyProofs = await db.Payouts.AsNoTracking()
            .Where(x => x.Id != id && x.ProofUrl != null &&
                (x.ProofUrl.Contains("%") || !x.ProofUrl.StartsWith("/api/storage/inspections/")))
            .Select(x => x.ProofUrl!).ToArrayAsync(ct);
#pragma warning restore CA1847
        if (legacyProofs.Any(existing => imageStore.GetKey(existing) == key))
            return Conflict<PayoutDto>("Chứng từ này đã gắn với lệnh chi khác.");
        var now = clock.GetUtcNow();
        var autoConfirmWindow = await GetAutoConfirmWindowAsync(ct);
        payout.Status = PayoutStatus.Transferred;
        payout.ProofUrl = proof;
        payout.BankTransactionReference = request.BankTransactionReference.Trim();
        payout.TransferredAt = now;
        payout.AutoConfirmAt = now + autoConfirmWindow;
        payout.UpdatedAt = now;
        db.FinancialTransactions.Add(new FinancialTransaction
        {
            CustomerId = payout.ConsignmentContract.CustomerId,
            PayoutId = payout.Id,
            Type = FinancialTransactionType.Expense,
            Amount = payout.TotalAmount,
            PaymentMethod = PaymentMethod.BankTransfer,
            BankTransactionReference = payout.BankTransactionReference,
            BankCode = payout.BankCode,
            BankAccountNumber = payout.BankAccountNumber,
            BankAccountHolderName = payout.BankAccountHolder,
            ProofUrl = proof,
            Status = FinancialTransactionStatus.Success,
            OccurredAt = now,
            PerformedByEmployeeId = actor
        });
        Notification? receiptNotice = null;
        if (payout.ConsignmentContract.CustomerId is Guid customerId)
        {
            receiptNotice = new Notification
            {
                RecipientAccountId = customerId,
                SenderAccountId = actor,
                Type = NotificationType.System,
                Category = "Payment",
                Title = "Cửa hàng đã chuyển khoản quyết toán",
                Content = $"Mở lệnh chi {payout.PayoutNumber} để xem biên lai và xác nhận đã nhận tiền.",
                Link = $"/my-payouts?id={payout.Id}",
                SentAt = now,
                CreatedAt = now
            };
            db.Notifications.Add(receiptNotice);
        }
        if (!await PersistAsync(tx, ct))
            return Conflict<PayoutDto>("Lệnh chi đã thay đổi. Vui lòng tải lại trước khi ghi nhận chuyển khoản.");
        if (receiptNotice is not null && notifications is not null)
            await notifications.DispatchSavedAsync(receiptNotice, cancellationToken: ct);
        return Result.Success(Map(payout));
    }

    public async Task<int> CompleteExpiredAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var fallbackDeadline = now - await GetAutoConfirmWindowAsync(ct);

        await using var tx = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct)
            : null;

        // Contract-level check (matching GetBlockReasonAsync): any open incident on the contract pauses auto-confirm until resolved.
        var payouts = await Payouts()
            .Where(x => x.Status == PayoutStatus.Transferred &&
                (x.DisputeStatus == null || x.DisputeStatus != PayoutDisputeStatus.Open) &&
                ((x.AutoConfirmAt != null && x.AutoConfirmAt <= now) ||
                 (x.AutoConfirmAt == null && x.TransferredAt <= fallbackDeadline)) &&
                !db.IncidentReports.Any(ir =>
                    ir.Product.ConsignmentContractId == x.ConsignmentContractId &&
                    (ir.Status == IncidentStatus.Pending || ir.Status == IncidentStatus.NeedsRecheck)))
            .ToListAsync(ct);

        if (payouts.Count == 0) return 0;

        var pendingNotices = new List<Notification>();
        foreach (var payout in payouts)
        {
            Complete(payout, now, customerConfirmed: false);
            if (payout.ConsignmentContract.CustomerId is Guid customerId && customerId != Guid.Empty)
            {
                pendingNotices.Add(NotificationHelper.Create(
                    customerId,
                    "Lệnh quyết toán đã tự động hoàn tất",
                    $"Lệnh chi {payout.PayoutNumber} ({payout.TotalAmount:N0} đ) đã tự động xác nhận hoàn tất do hết thời hạn phản hồi.",
                    "Payment",
                    "/my-consignments",
                    now));
            }
        }
        if (pendingNotices.Count > 0) db.Notifications.AddRange(pendingNotices);
        await CompleteLinkedIncidentsAndContractsAsync(payouts, ct);

        if (!await PersistAsync(tx, ct)) return 0;
        if (pendingNotices.Count > 0) await NotificationHelper.DispatchAllAsync(notifications, pendingNotices, ct);
        return payouts.Count;
    }

    private async Task<TimeSpan> GetAutoConfirmWindowAsync(CancellationToken ct)
    {
        var raw = await db.SystemParameters.AsNoTracking()
            .Where(x => x.Key == SystemParameterKeys.PayoutAutoConfirmHours)
            .Select(x => x.Value)
            .SingleOrDefaultAsync(ct);

        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var hours)
               && hours is >= SystemParameterKeys.MinAutoConfirmHours and <= SystemParameterKeys.MaxAutoConfirmHours
            ? TimeSpan.FromHours(hours)
            : TimeSpan.FromHours(DefaultAutoConfirmHours);
    }
}
