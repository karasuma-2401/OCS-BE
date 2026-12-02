using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OCS.Api.Consts;
using OCS.Api.Context;
using OCS.Api.Entities;

namespace OCS.Api.Controllers;

public sealed record UpdateOwnProfileRequest(
    [property: Required, StringLength(150)] string FullName,
    [property: Required, RegularExpression(@"^0[0-9]{9}$")] string PhoneNumber);

[ApiController]
[Authorize]
[Route("api/profile")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ProfileController(AppDbContext db, TimeProvider clock) : ControllerBase
{
    private Guid AccountId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private Guid SessionId => Guid.Parse(User.FindFirstValue("sid")!);

    [HttpPut]
    public async Task<IActionResult> Update(UpdateOwnProfileRequest request, CancellationToken ct)
    {
        var name = request.FullName.Trim();
        if (string.IsNullOrWhiteSpace(name) || name.Length > 150 || !System.Text.RegularExpressions.Regex.IsMatch(request.PhoneNumber, @"^0[0-9]{9}$"))
            return Problem(statusCode: 400, title: "Họ tên hoặc số điện thoại không hợp lệ.");
        var account = await db.Accounts.SingleAsync(a => a.Id == AccountId, ct);
        if (await db.Accounts.AnyAsync(a => a.Id != AccountId && a.AccountType == account.AccountType && a.PhoneNumber == request.PhoneNumber, ct))
            return Problem(statusCode: 409, title: "Số điện thoại đã được sử dụng.");
        account.FullName = name;
        if (account.PhoneNumber != request.PhoneNumber) account.PhoneVerifiedAt = null;
        account.PhoneNumber = request.PhoneNumber;
        account.UpdatedAt = clock.GetUtcNow();
        db.AuditLogs.Add(new AuditLog { ActorAccountId = AccountId, ActorType = AuditActorType.User, Action = "UpdateOwnProfile", EntityType = "Account", EntityId = AccountId.ToString(), Source = "Profile", OccurredAt = clock.GetUtcNow() });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Problem(statusCode: 409, title: "Hồ sơ vừa thay đổi. Vui lòng tải lại."); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { return Problem(statusCode: 409, title: "Số điện thoại đã được sử dụng."); }
        return Ok(new { account.FullName, account.PhoneNumber });
    }

    [HttpGet("sessions")]
    public async Task<IActionResult> Sessions(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var current = SessionId;
        return Ok(await db.AuthSessions.AsNoTracking()
            .Where(s => s.AccountId == AccountId && s.RevokedAt == null && s.ExpiresAt > now)
            .OrderByDescending(s => s.Id == current).ThenByDescending(s => s.CreatedAt)
            .Select(s => new { s.Id, s.CreatedAt, s.ExpiresAt, IsCurrent = s.Id == current }).ToListAsync(ct));
    }

    [HttpDelete("sessions/{id:guid}")]
    public async Task<IActionResult> Revoke(Guid id, CancellationToken ct)
    {
        if (id == SessionId) return Problem(statusCode: 400, title: "Sử dụng chức năng đăng xuất để kết thúc phiên hiện tại.");
        var session = await db.AuthSessions.SingleOrDefaultAsync(s => s.Id == id && s.AccountId == AccountId, ct);
        if (session is null) return NotFound();
        session.RevokedAt = clock.GetUtcNow();
        db.AuditLogs.Add(new AuditLog { ActorAccountId = AccountId, ActorType = AuditActorType.User, Action = "RevokeOwnSession", EntityType = "AuthSession", EntityId = id.ToString(), Source = "Profile", OccurredAt = clock.GetUtcNow() });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Problem(statusCode: 409, title: "Phiên vừa thay đổi. Vui lòng tải lại danh sách."); }
        return NoContent();
    }

    [HttpGet("summary")]
    [Authorize(Roles = "Customer")]
    public async Task<IActionResult> Summary(CancellationToken ct)
    {
        var localNow = clock.GetUtcNow().ToOffset(TimeSpan.FromHours(7));
        var today = DateOnly.FromDateTime(localNow.DateTime);
        var time = TimeOnly.FromDateTime(localNow.DateTime);
        var onSale = await db.Products.CountAsync(p => p.ConsignmentContract != null && p.ConsignmentContract.CustomerId == AccountId && p.Status == ProductStatus.OnSale, ct);
        var upcoming = db.Appointments.Where(a => a.CustomerId == AccountId && a.Status == AppointmentStatus.Scheduled && (a.AppointmentDate > today || (a.AppointmentDate == today && a.TimeSlot.StartTime >= time)));
        var upcomingAppointments = await upcoming.CountAsync(ct);
        var nextAppointment = await upcoming.OrderBy(a => a.AppointmentDate).ThenBy(a => a.TimeSlot.StartTime)
            .Select(a => new { a.AppointmentDate, StartTime = a.TimeSlot.StartTime }).FirstOrDefaultAsync(ct);
        var pendingPayout = await db.Payouts.Where(p => p.ConsignmentContract.CustomerId == AccountId && (p.Status == PayoutStatus.Pending || p.Status == PayoutStatus.Approved))
            .SumAsync(p => (decimal?)p.TotalAmount, ct) ?? 0;
        return Ok(new { onSale, upcomingAppointments, nextAppointment, pendingPayout });
    }
}
