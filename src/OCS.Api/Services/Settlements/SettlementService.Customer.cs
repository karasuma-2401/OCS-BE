using System.Data;
using Microsoft.EntityFrameworkCore;
using OCS.Api.Common;
using OCS.Api.Consts;
using OCS.Api.Entities;
using OCS.Api.Models.Settlements;

namespace OCS.Api.Services;

public sealed partial class SettlementService
{
    public async Task<Result<IReadOnlyList<PayoutDto>>> CustomerPayoutsAsync(Guid customerId, CancellationToken ct)
    {
        await CompleteExpiredAsync(ct);
        var rows = await Payouts().AsNoTracking().Where(x => x.ConsignmentContract.CustomerId == customerId &&
                (x.Status == PayoutStatus.Transferred || x.Status == PayoutStatus.Completed))
            .OrderByDescending(x => x.CreatedAt).ToArrayAsync(ct);
        return Result.Success<IReadOnlyList<PayoutDto>>(rows.Select(Map).ToArray());
    }

    public async Task<Result<PayoutDto>> CustomerPayoutDetailAsync(Guid id, Guid customerId, CancellationToken ct)
    {
        await CompleteExpiredAsync(ct);
        var payout = await Payouts().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id &&
            x.ConsignmentContract.CustomerId == customerId && (x.Status == PayoutStatus.Transferred || x.Status == PayoutStatus.Completed), ct);
        return payout is null ? Missing<PayoutDto>() : Result.Success(Map(payout));
    }

    public Task<Result<PayoutDto>> ConfirmReceivedAsync(Guid id, Guid customerId, CancellationToken ct) =>
        ConfirmReceivedAsync(id, customerId, null, ct);

    public async Task<Result<PayoutDto>> ConfirmReceivedAsync(Guid id, Guid customerId, CustomerPayoutConfirmation? request, CancellationToken ct)
    {
        if (request?.ConfirmationNote?.Trim().Length > 1000)
            return Invalid<PayoutDto>("SETTLEMENT.CONFIRMATION", "Ghi chú xác nhận không được vượt quá 1000 ký tự.");
        // A dispute may be saved without changing Status. Protect the entire read/complete operation.
        await using var tx = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct) : null;
        var payout = await Payouts().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (payout is null) return Missing<PayoutDto>();
        if (payout.ConsignmentContract.CustomerId != customerId)
            return Result.Failure<PayoutDto>(ApplicationError.Forbidden("SETTLEMENT.FORBIDDEN", "Bạn không có quyền thao tác trên lệnh chi này."));
        if (payout.Status is not PayoutStatus.Transferred and not PayoutStatus.Completed)
            return Conflict<PayoutDto>("Chỉ có thể xác nhận lệnh chi đã chuyển khoản.");
        if (payout.Status == PayoutStatus.Completed) return Result.Success(Map(payout));

        var now = clock.GetUtcNow();
        Complete(payout, now, customerConfirmed: true);
        if (payout.DisputeStatus == PayoutDisputeStatus.Open)
        {
            payout.DisputeStatus = PayoutDisputeStatus.Resolved;
            payout.DisputeResolvedAt = now;
            payout.DisputeResolutionNote = string.IsNullOrWhiteSpace(request?.ConfirmationNote)
                ? "Khách hàng đã xác nhận nhận tiền thành công sau khiếu nại."
                : request.ConfirmationNote.Trim();
        }

        db.AuditLogs.Add(new AuditLog
        {
            ActorAccountId = customerId,
            ActorType = AuditActorType.User,
            Action = "ConfirmReceived",
            EntityType = nameof(Payout),
            EntityId = payout.Id.ToString(),
            Reason = request?.ConfirmationNote?.Trim() ?? "Khách hàng xác nhận đã nhận tiền.",
            Source = "SettlementService",
            OccurredAt = now
        });

        await CompleteLinkedIncidentsAndContractsAsync([payout], ct);
        if (!await PersistAsync(tx, ct))
            return Conflict<PayoutDto>("Lệnh chi đã thay đổi. Vui lòng tải lại trước khi xác nhận nhận tiền.");
        return Result.Success(Map(payout));
    }

    public async Task<Result<PayoutDto>> SubmitDisputeAsync(Guid id, Guid customerId, SubmitPayoutDisputeRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length > 1000)
            return Invalid<PayoutDto>("SETTLEMENT.DISPUTE", "Cần nhập nội dung khiếu nại (tối đa 1000 ký tự).");

        var payout = await Payouts().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (payout is null) return Missing<PayoutDto>();
        if (payout.ConsignmentContract.CustomerId != customerId)
            return Result.Failure<PayoutDto>(ApplicationError.Forbidden("SETTLEMENT.FORBIDDEN", "Bạn không có quyền khiếu nại lệnh chi của người khác."));

        if (payout.Status == PayoutStatus.Completed)
            return Conflict<PayoutDto>("Lệnh chi đã hoàn tất quyết toán, không thể khiếu nại.");
        if (payout.Status != PayoutStatus.Transferred)
            return Conflict<PayoutDto>("Chỉ có thể khiếu nại lệnh chi đã chuyển khoản và đang chờ xác nhận.");
        if (payout.DisputeStatus == PayoutDisputeStatus.Open)
            return Conflict<PayoutDto>("Lệnh chi đang có khiếu nại chờ xử lý.");

        var now = clock.GetUtcNow();
        payout.DisputedAt = now;
        payout.DisputeReason = request.Reason.Trim();
        payout.DisputeStatus = PayoutDisputeStatus.Open;
        payout.DisputeResolvedAt = null;
        payout.DisputeResolvedByEmployeeId = null;
        payout.DisputeResolutionNote = null;
        payout.UpdatedAt = now;

        db.AuditLogs.Add(new AuditLog
        {
            ActorAccountId = customerId,
            ActorType = AuditActorType.User,
            Action = "SubmitDispute",
            EntityType = nameof(Payout),
            EntityId = payout.Id.ToString(),
            Reason = payout.DisputeReason,
            Source = "SettlementService",
            OccurredAt = now
        });

        return await SavePayoutAsync(payout, ct);
    }

    public async Task<Result<PayoutDto>> ResolveDisputeAsync(Guid id, Guid actor, ResolvePayoutDisputeRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Resolution) ||
            (!request.Resolution.Equals("Resolved", StringComparison.OrdinalIgnoreCase) &&
             !request.Resolution.Equals("Rejected", StringComparison.OrdinalIgnoreCase)))
            return Invalid<PayoutDto>("SETTLEMENT.DISPUTE_RESOLUTION", "Kết quả xử lý phải là 'Resolved' hoặc 'Rejected'.");

        if (request.Note?.Length > 1000)
            return Invalid<PayoutDto>("SETTLEMENT.DISPUTE_RESOLUTION", "Ghi chú xử lý không được vượt quá 1000 ký tự.");

        var payout = await Payouts().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (payout is null) return Missing<PayoutDto>();
        if (payout.DisputeStatus != PayoutDisputeStatus.Open)
            return Conflict<PayoutDto>("Lệnh chi không có khiếu nại đang mở cần xử lý.");

        var now = clock.GetUtcNow();
        var isResolved = request.Resolution.Equals("Resolved", StringComparison.OrdinalIgnoreCase);
        payout.DisputeStatus = isResolved ? PayoutDisputeStatus.Resolved : PayoutDisputeStatus.Rejected;
        payout.DisputeResolvedAt = now;
        payout.DisputeResolvedByEmployeeId = actor;
        payout.DisputeResolutionNote = request.Note?.Trim() ?? (isResolved ? "Đã giải quyết khiếu nại." : "Từ chối khiếu nại.");
        payout.UpdatedAt = now;

        db.AuditLogs.Add(new AuditLog
        {
            ActorAccountId = actor,
            ActorType = AuditActorType.User,
            Action = isResolved ? "ResolveDispute" : "RejectDispute",
            EntityType = nameof(Payout),
            EntityId = payout.Id.ToString(),
            Reason = payout.DisputeResolutionNote,
            Source = "SettlementService",
            OccurredAt = now
        });

        return await SavePayoutAsync(payout, ct);
    }
}
