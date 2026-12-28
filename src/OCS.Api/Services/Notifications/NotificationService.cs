using Microsoft.Extensions.Logging;
using OCS.Api.Common;
using OCS.Api.Entities;
using OCS.Api.Interfaces.Repositories;
using OCS.Api.Interfaces.Services;
using OCS.Api.Models.Notifications;

namespace OCS.Api.Services;

public sealed class NotificationService(
    IUnitOfWork unitOfWork,
    IFcmService? fcmService = null,
    ILogger<NotificationService>? logger = null) : INotificationService
{
    public async Task<Result<NotificationDto>> CreateAsync(CreateNotificationDto dto, CancellationToken cancellationToken = default)
    {
        var notification = new Notification
        {
            Id = Guid.NewGuid(),
            RecipientAccountId = dto.RecipientAccountId,
            SenderAccountId = dto.SenderAccountId.HasValue && dto.SenderAccountId.Value != Guid.Empty
                ? dto.SenderAccountId
                : null,
            Title = dto.Title,
            Content = dto.Content,
            Type = dto.Type,
            SentAt = DateTimeOffset.UtcNow,
            IsRead = false,
            CreatedAt = DateTimeOffset.UtcNow
        };

        var (resolvedCategory, resolvedLink) = ResolveCategoryAndLink(notification, dto.Category, dto.Link);
        notification.Category = resolvedCategory;
        notification.Link = resolvedLink;
        unitOfWork.NotificationRepository.Add(notification);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var dtoResult = MapToDto(notification, resolvedCategory, resolvedLink);
        dtoResult.PushResult = await DispatchSavedAsync(notification, dto.ExtraData, cancellationToken);
        return Result.Success(dtoResult);
    }

    public async Task<FcmDispatchResult?> DispatchSavedAsync(Notification notification,
        IReadOnlyDictionary<string, string>? extraData = null, CancellationToken cancellationToken = default)
    {
        FcmDispatchResult? pushResult = null;
        if (fcmService is not null)
        {
            try
            {
                var pushData = new Dictionary<string, string>
                {
                    ["notificationId"] = notification.Id.ToString(),
                    ["type"] = notification.Type.ToString(),
                    ["category"] = notification.Category ?? "System",
                    ["title"] = notification.Title,
                    ["body"] = notification.Content,
                };

                if (notification.Link is { } resolvedLink)
                {
                    pushData["link"] = resolvedLink;
                    pushData["url"] = resolvedLink;
                }

                if (extraData is not null)
                {
                    foreach (var (k, v) in extraData)
                    {
                        if (!string.IsNullOrWhiteSpace(k) && v is not null)
                        {
                            pushData[k] = v;
                        }
                    }
                }

                // Custom data must not change the notification identity or recipient.
                pushData["notificationId"] = notification.Id.ToString();
                pushData["type"] = notification.Type.ToString();
                pushData["recipientAccountId"] = notification.RecipientAccountId.ToString();

                pushResult = await fcmService.SendPushToUserAsync(
                    notification.RecipientAccountId,
                    notification.Title,
                    notification.Content,
                    pushData,
                    cancellationToken);

                if (logger is not null)
                {
                    if (!pushResult.FirebaseConfigured)
                    {
                        if (logger.IsEnabled(LogLevel.Information))
                        {
                            logger.LogInformation(
                                "FCM push not dispatched for account {AccountId}: Firebase credentials not configured on server.",
                                notification.RecipientAccountId);
                        }
                    }
                    else if (pushResult.TargetedDeviceCount == 0)
                    {
                        if (logger.IsEnabled(LogLevel.Information))
                        {
                            logger.LogInformation(
                                "FCM push skipped for account {AccountId}: No registered device tokens found. Saved to DB notifications.",
                                notification.RecipientAccountId);
                        }
                    }
                    else if (pushResult.FailureCount > 0)
                    {
                        if (logger.IsEnabled(LogLevel.Warning))
                        {
                            logger.LogWarning(
                                "FCM push dispatched for account {AccountId} with partial/total failures: {SuccessCount}/{TotalCount} succeeded, {FailureCount} failed.",
                                notification.RecipientAccountId,
                                pushResult.SuccessCount,
                                pushResult.TargetedDeviceCount,
                                pushResult.FailureCount);
                        }
                    }
                    else if (logger.IsEnabled(LogLevel.Information))
                    {
                        logger.LogInformation(
                            "FCM push dispatched successfully to {SuccessCount} device(s) for account {AccountId}.",
                            pushResult.SuccessCount,
                            notification.RecipientAccountId);
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                logger?.LogError(ex, "Exception occurred while dispatching FCM push notification to account {AccountId}", notification.RecipientAccountId);
                pushResult = new FcmDispatchResult(0, 0, 1, fcmService.IsConfigured);
            }
        }

        return pushResult;
    }

    public async Task<IReadOnlyList<NotificationDto>> GetForUserAsync(
        Guid accountId,
        int limit = 50,
        bool unreadOnly = false,
        string? category = null,
        CancellationToken cancellationToken = default)
    {
        category = category?.Trim();
        var filterCategory = !string.IsNullOrEmpty(category) && !string.Equals(category, "all", StringComparison.OrdinalIgnoreCase);
        var rows = unitOfWork.NotificationRepository.ListForRecipient(accountId, unreadOnly, filterCategory ? category : null, limit);
        var items = rows.Select(n => MapToDto(n, n.Category, n.Link));
        if (filterCategory)
            items = items.Where(n => string.Equals(n.Category, category, StringComparison.OrdinalIgnoreCase));
        return await items.Take(limit).ToListAsync(cancellationToken);
    }

    public Task<int> GetUnreadCountAsync(Guid accountId, CancellationToken cancellationToken = default) =>
        unitOfWork.NotificationRepository.GetUnreadCountAsync(accountId, cancellationToken);

    public async Task<Result<bool>> MarkAsReadAsync(Guid notificationId, Guid accountId, CancellationToken cancellationToken = default)
    {
        var notification = await unitOfWork.NotificationRepository.GetByIdAsync(notificationId, cancellationToken);
        if (notification is null || notification.RecipientAccountId != accountId)
        {
            return Result.Failure<bool>(ApplicationError.NotFound("NOTIFICATION_NOT_FOUND", "Không tìm thấy thông báo."));
        }

        notification.IsRead = true;
        notification.UpdatedAt = DateTimeOffset.UtcNow;
        unitOfWork.NotificationRepository.Update(notification);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return Result.Success(true);
    }

    public async Task<Result<bool>> MarkAllAsReadAsync(Guid accountId, CancellationToken cancellationToken = default)
    {
        var list = await unitOfWork.NotificationRepository.GetUnreadByRecipientAccountIdAsync(accountId, cancellationToken);
        foreach (var noti in list)
        {
            noti.IsRead = true;
            noti.UpdatedAt = DateTimeOffset.UtcNow;
            unitOfWork.NotificationRepository.Update(noti);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success(true);
    }

    private static NotificationDto MapToDto(
        Notification n,
        string? explicitCategory = null,
        string? explicitLink = null)
    {
        var (category, link) = ResolveCategoryAndLink(n, explicitCategory, explicitLink);
        return new()
        {
            Id = n.Id,
            Title = n.Title,
            Content = n.Content,
            Type = n.Type,
            Category = category,
            Link = link,
            SentAt = n.SentAt,
            IsRead = n.IsRead
        };
    }

    private static (string Category, string? Link) ResolveCategoryAndLink(
        Notification n,
        string? explicitCategory = null,
        string? explicitLink = null)
    {
        var titleLower = (n.Title ?? string.Empty).ToLowerInvariant();
        var contentLower = (n.Content ?? string.Empty).ToLowerInvariant();
        var combined = $"{titleLower} {contentLower}";

        string category;
        if (!string.IsNullOrWhiteSpace(explicitCategory))
        {
            category = explicitCategory.Trim();
        }
        else if (combined.Contains("thu mua", StringComparison.Ordinal) ||
                 combined.Contains("mua đứt", StringComparison.Ordinal) ||
                 combined.Contains("buyout", StringComparison.Ordinal))
        {
            category = "Buyout";
        }
        else if (combined.Contains("thanh toán", StringComparison.Ordinal) ||
                 combined.Contains("giải ngân", StringComparison.Ordinal) ||
                 combined.Contains("quyết toán", StringComparison.Ordinal) ||
                 combined.Contains("lệnh chi", StringComparison.Ordinal) ||
                 combined.Contains("khiếu nại", StringComparison.Ordinal) ||
                 combined.Contains("hóa đơn", StringComparison.Ordinal) ||
                 combined.Contains("vietqr", StringComparison.Ordinal))
        {
            category = "Payment";
        }
        else if (combined.Contains("lịch hẹn", StringComparison.Ordinal) ||
                 combined.Contains("đặt lịch", StringComparison.Ordinal) ||
                 combined.Contains("khung giờ", StringComparison.Ordinal) ||
                 combined.Contains("có mặt tại quầy", StringComparison.Ordinal))
        {
            category = "Appointment";
        }
        else if (combined.Contains("ký gửi", StringComparison.Ordinal) ||
                 combined.Contains("hợp đồng", StringComparison.Ordinal) ||
                 combined.Contains("tiếp nhận", StringComparison.Ordinal) ||
                 combined.Contains("rút sớm", StringComparison.Ordinal) ||
                 combined.Contains("rút hàng sớm", StringComparison.Ordinal) ||
                 combined.Contains("sự cố", StringComparison.Ordinal) ||
                 combined.Contains("bồi thường", StringComparison.Ordinal) ||
                 combined.Contains("hết hạn", StringComparison.Ordinal) ||
                 combined.Contains("quyên góp", StringComparison.Ordinal))
        {
            category = "Consignment";
        }
        else
        {
            category = "System";
        }

        string? link = !string.IsNullOrWhiteSpace(explicitLink) ? explicitLink.Trim() : null;
        if (string.IsNullOrWhiteSpace(link))
        {
            var isStaffTargeted = titleLower.StartsWith("khách ", StringComparison.Ordinal) ||
                                  contentLower.Contains("của khách ", StringComparison.Ordinal) ||
                                  combined.Contains("cần duyệt", StringComparison.Ordinal);

            link = category switch
            {
                "Appointment" => isStaffTargeted ? "/shop/consignment" : "/appointments",
                "Consignment" => isStaffTargeted ? "/shop/consignment" : "/my-consignments",
                "Buyout" => isStaffTargeted ? "/shop/buyouts" : "/my-consignments",
                "Payment" => isStaffTargeted ? "/shop/settlement" : "/my-payouts",
                _ => null
            };
        }

        return (category, link);
    }
}
