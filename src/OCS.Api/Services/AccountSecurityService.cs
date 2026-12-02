using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using OCS.Api.Common;
using OCS.Api.Consts;
using OCS.Api.Context;
using OCS.Api.Entities;
using OCS.Api.Interfaces.Repositories;
using OCS.Api.Interfaces.Services;
using OCS.Api.Models.Auth;

namespace OCS.Api.Services;

public sealed class AccountSecurityService(AppDbContext db, IUnitOfWork unitOfWork,
    IPasswordHasher passwordHasher, TimeProvider clock)
{
    public async Task<Result<string>> DeactivateAsync(Guid accountId, AccountDeletionRequest request, CancellationToken ct)
    {
        if (request.Reason == "other" && string.IsNullOrWhiteSpace(request.Feedback))
            return Result.Failure<string>(ApplicationError.Validation("ACCOUNT.REASON_REQUIRED", "Vui lòng bổ sung lý do muốn xóa tài khoản."));
        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct) : null;
        await unitOfWork.AuthRepository.LockAccountAsync(accountId, ct);
        var account = await db.Accounts.SingleOrDefaultAsync(a => a.Id == accountId, ct);
        if (account is null || account.Status != AccountStatus.Active || account.AccountType != AccountType.Customer)
            return Result.Failure<string>(ApplicationError.Forbidden("ACCOUNT.DELETION_FORBIDDEN", "Chức năng này dành cho tài khoản khách hàng đang hoạt động."));
        var now = clock.GetUtcNow();
        if (account.LockoutEndAt > now)
            return Result.Failure<string>(ApplicationError.RateLimited("AUTH.RATE_LIMITED", "Bạn đã nhập sai quá nhiều lần. Vui lòng thử lại sau."));
        if (string.IsNullOrEmpty(account.PasswordHash) || !passwordHasher.VerifyPassword(request.CurrentPassword, account.PasswordHash))
        {
            account.FailedLoginAttempts++;
            if (account.FailedLoginAttempts >= 5) account.LockoutEndAt = now.AddMinutes(15);
            await db.SaveChangesAsync(ct);
            if (transaction is not null) await transaction.CommitAsync(ct);
            return Result.Failure<string>(ApplicationError.Validation("AUTH.PASSWORD_INCORRECT", "Mật khẩu hiện tại không đúng."));
        }
        if (await db.ConsignmentContracts.AnyAsync(c => c.CustomerId == accountId && c.Status == ConsignmentContractStatus.Active, ct)
            || await db.Appointments.AnyAsync(a => a.CustomerId == accountId && (a.Status == AppointmentStatus.Scheduled || a.Status == AppointmentStatus.CheckedIn), ct)
            || await db.Buyouts.AnyAsync(b => b.CustomerId == accountId && b.Status != BuyoutStatus.Rejected && b.PaidAt == null, ct)
            || await db.EarlyWithdrawals.AnyAsync(w => w.CustomerId == accountId && (w.Status == "Pending" || w.Status == "Approved"), ct)
            || await db.Payouts.AnyAsync(p => p.ConsignmentContract.CustomerId == accountId &&
                (p.Status != PayoutStatus.Completed && p.Status != PayoutStatus.Rejected || p.DisputeStatus == PayoutDisputeStatus.Open), ct))
            return Result.Failure<string>(ApplicationError.Conflict("ACCOUNT.UNFINISHED_ACTIVITY", "Bạn còn lịch hẹn, hợp đồng hoặc giao dịch chưa hoàn tất. Vui lòng xử lý xong trước khi xóa tài khoản."));
        account.Status = AccountStatus.Deactivated;
        account.FailedLoginAttempts = 0;
        account.LockoutEndAt = null;
        var customer = await db.CustomerProfiles.SingleOrDefaultAsync(c => c.Id == accountId, ct);
        if (customer is not null) customer.Status = CustomerStatus.Suspended;
        db.FcmDeviceTokens.RemoveRange(await db.FcmDeviceTokens.Where(t => t.AccountId == accountId).ToListAsync(ct));
        foreach (var challenge in await db.OtpChallenges.Where(c => c.AccountId == accountId && c.ConsumedAt == null && c.InvalidatedAt == null).ToListAsync(ct))
            challenge.InvalidatedAt = now;
        await unitOfWork.AuthRepository.RevokeSessionsAsync(accountId, now, ct);
        db.AuditLogs.Add(new AuditLog
        {
            ActorAccountId = accountId,
            ActorType = AuditActorType.User,
            Action = "DeactivateOwnAccount",
            EntityType = "Account",
            EntityId = accountId.ToString(),
            Source = "Profile",
            Changes = JsonSerializer.Serialize(new { reason = request.Reason, feedback = request.Feedback?.Trim(), status = "Deactivated" }),
            OccurredAt = now,
            RecordedAt = now
        });
        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return Result.Success("Tài khoản đã ngừng hoạt động.");
    }

    public async Task<Result<string>> ChangePasswordAsync(Guid accountId, ChangePasswordRequest request, CancellationToken ct)
    {
        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
        await unitOfWork.AuthRepository.LockAccountAsync(accountId, ct);
        var account = await db.Accounts.SingleOrDefaultAsync(a => a.Id == accountId, ct);
        var now = clock.GetUtcNow();
        if (account is null || account.Status != AccountStatus.Active)
            return Result.Failure<string>(ApplicationError.Unauthorized("AUTH.INACTIVE", "Tài khoản không còn hoạt động."));
        if (account.LockoutEndAt > now)
            return Result.Failure<string>(ApplicationError.RateLimited("AUTH.RATE_LIMITED", "Bạn đã nhập sai quá nhiều lần. Vui lòng thử lại sau."));
        if (string.IsNullOrEmpty(account.PasswordHash) || !passwordHasher.VerifyPassword(request.CurrentPassword, account.PasswordHash))
        {
            account.FailedLoginAttempts++;
            if (account.FailedLoginAttempts >= 5) account.LockoutEndAt = now.AddMinutes(15);
            await db.SaveChangesAsync(ct);
            if (transaction is not null) await transaction.CommitAsync(ct);
            return Result.Failure<string>(ApplicationError.Validation("AUTH.PASSWORD_INCORRECT", "Mật khẩu hiện tại không đúng."));
        }
        if (passwordHasher.VerifyPassword(request.NewPassword, account.PasswordHash))
            return Result.Failure<string>(ApplicationError.Validation("AUTH.PASSWORD_UNCHANGED", "Mật khẩu mới phải khác mật khẩu hiện tại."));
        account.PasswordHash = passwordHasher.HashPassword(request.NewPassword);
        account.FailedLoginAttempts = 0;
        account.LockoutEndAt = null;
        foreach (var challenge in await db.OtpChallenges.Where(c => c.AccountId == accountId && c.ConsumedAt == null && c.InvalidatedAt == null).ToListAsync(ct))
            challenge.InvalidatedAt = now;
        await unitOfWork.AuthRepository.RevokeSessionsAsync(accountId, now, ct);
        db.AuditLogs.Add(new AuditLog
        {
            ActorAccountId = accountId,
            ActorType = AuditActorType.User,
            Action = "ChangeOwnPassword",
            EntityType = "Account",
            EntityId = accountId.ToString(),
            Source = "Profile",
            OccurredAt = now,
            RecordedAt = now
        });
        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return Result.Success("Đã đổi mật khẩu. Vui lòng đăng nhập lại.");
    }
}
