namespace OCS.Api.Models.SystemConfig;

public sealed record AuditLogFilterRequest(
    DateOnly? From = null,
    DateOnly? To = null,
    string? EntityType = null,
    string? Action = null,
    string? ActorType = null,
    string? Search = null,
    int Page = 1,
    int PageSize = 20,
    string? Category = null,
    string? CorrelationId = null,
    bool IncludeNotifications = false);

public sealed record AuditLogItemDto(
    Guid Id,
    Guid? ActorAccountId,
    string? ActorName,
    string? ActorUsername,
    string ActorType,
    string Action,
    string EntityType,
    string EntityId,
    string? EntityDisplayName,
    string Changes,
    string? Reason,
    string Source,
    string? IpAddress,
    string? CorrelationId,
    DateTimeOffset OccurredAt,
    DateTimeOffset RecordedAt,
    int RelatedCount);

public sealed record AuditLogSummaryDto(
    int TotalCount,
    int FinanceCount,
    int SecurityCount,
    int OperationsCount,
    int SystemActorCount,
    int HiddenNotificationCount);

public sealed record PagedAuditLogsDto(
    IReadOnlyList<AuditLogItemDto> Items,
    int Page,
    int PageSize,
    int TotalCount,
    AuditLogSummaryDto? Summary = null);
