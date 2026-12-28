using Microsoft.EntityFrameworkCore;
using OCS.Api.Context;
using OCS.Api.Entities;
using OCS.Api.Interfaces.Repositories;

namespace OCS.Api.Repositories;

public sealed class NotificationRepository(AppDbContext dbContext) : INotificationRepository
{
    public IAsyncEnumerable<Notification> ListForRecipient(Guid accountId, bool unreadOnly, string? category, int limit)
    {
        IQueryable<Notification> rows = dbContext.Notifications.AsNoTracking()
            .Where(n => n.RecipientAccountId == accountId && (!unreadOnly || !n.IsRead))
            .OrderByDescending(n => n.SentAt)
            .ThenByDescending(n => n.Id);
        if (category is null) return rows.Take(limit).AsAsyncEnumerable();
        // Older rows have no stored category. The service classifies those before taking the page.
        var normalized = category.ToUpperInvariant();
#pragma warning disable CA1304, CA1311, CA1862 // Both EF providers translate ToUpper() to the database UPPER function.
        return rows.Where(n => n.Category == null || n.Category.ToUpper() == normalized).AsAsyncEnumerable();
#pragma warning restore CA1304, CA1311, CA1862
    }

    public Task<int> GetUnreadCountAsync(Guid accountId, CancellationToken cancellationToken = default) =>
        dbContext.Notifications
            .CountAsync(n => n.RecipientAccountId == accountId && !n.IsRead, cancellationToken);

    public async Task<IReadOnlyList<Notification>> GetUnreadByRecipientAccountIdAsync(Guid accountId, CancellationToken cancellationToken = default) =>
        await dbContext.Notifications.Where(n => n.RecipientAccountId == accountId && !n.IsRead)
            .ToListAsync(cancellationToken);

    public Task<Notification?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.Notifications
            .SingleOrDefaultAsync(n => n.Id == id, cancellationToken);

    public void Add(Notification notification)
    {
        ArgumentNullException.ThrowIfNull(notification);
        dbContext.Notifications.Add(notification);
    }

    public void Update(Notification notification)
    {
        ArgumentNullException.ThrowIfNull(notification);
        dbContext.Notifications.Update(notification);
    }
}
