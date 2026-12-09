using OCS.Api.Entities;

namespace OCS.Api.Interfaces.Repositories;

public interface INotificationRepository
{
    IAsyncEnumerable<Notification> ListForRecipient(Guid accountId, bool unreadOnly, string? category, int limit);

    Task<int> GetUnreadCountAsync(Guid accountId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Notification>> GetUnreadByRecipientAccountIdAsync(Guid accountId, CancellationToken cancellationToken = default);

    Task<Notification?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    void Add(Notification notification);

    void Update(Notification notification);
}
