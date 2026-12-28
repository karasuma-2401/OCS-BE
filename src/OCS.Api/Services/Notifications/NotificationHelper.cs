using Microsoft.EntityFrameworkCore;
using OCS.Api.Consts;
using OCS.Api.Context;
using OCS.Api.Entities;
using OCS.Api.Interfaces.Services;

namespace OCS.Api.Services;

internal static class NotificationHelper
{
    public static Notification Create(
        Guid recipientAccountId,
        string title,
        string content,
        string category,
        string? link,
        DateTimeOffset now,
        Guid? senderAccountId = null,
        Guid? id = null)
    {
        return new Notification
        {
            Id = id ?? Guid.NewGuid(),
            RecipientAccountId = recipientAccountId,
            SenderAccountId = senderAccountId is Guid sender && sender != Guid.Empty ? sender : null,
            Type = NotificationType.System,
            Category = category,
            Link = link,
            Title = title,
            Content = content,
            SentAt = now,
            CreatedAt = now,
            IsRead = false
        };
    }

    public static async Task<List<Guid>> GetInternalRecipientsByPermissionAsync(
        AppDbContext db,
        string permissionCode,
        Guid? excludeAccountId = null,
        bool requireManagerOrAdmin = false,
        CancellationToken cancellationToken = default)
    {
        var query = db.Accounts.AsNoTracking()
            .Where(a => a.AccountType == AccountType.Internal
                     && a.Status == AccountStatus.Active
                     && a.EmployeeProfile != null
                     && a.EmployeeProfile.Status == EmployeeStatus.Working
                     && a.AccountRoles.Any(ar =>
                         ar.Role.RolePermissions.Any(rp => rp.Permission.Code == permissionCode)));

        if (requireManagerOrAdmin)
        {
            query = query.Where(a => a.AccountRoles.Any(ar => ar.Role.Code == "Admin" || ar.Role.Code == "Manager"));
        }

        if (excludeAccountId is Guid excluded && excluded != Guid.Empty)
        {
            query = query.Where(a => a.Id != excluded);
        }

        return await query
            .Select(a => a.Id)
            .Distinct()
            .ToListAsync(cancellationToken);
    }

    public static async Task<bool> IsActiveInternalAccountAsync(
        AppDbContext db,
        Guid accountId,
        CancellationToken cancellationToken = default)
    {
        if (accountId == Guid.Empty)
        {
            return false;
        }

        return await db.Accounts.AsNoTracking()
            .AnyAsync(a => a.Id == accountId
                        && a.AccountType == AccountType.Internal
                        && a.Status == AccountStatus.Active, cancellationToken);
    }

    public static async Task DispatchAllAsync(
        INotificationService? notifications,
        IEnumerable<Notification> items,
        CancellationToken cancellationToken = default)
    {
        if (notifications is null)
        {
            return;
        }

        foreach (var item in items)
        {
            await notifications.DispatchSavedAsync(item, cancellationToken: cancellationToken);
        }
    }
}
