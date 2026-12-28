using Microsoft.EntityFrameworkCore;
using OCS.Api.Common;
using OCS.Api.Consts;
using OCS.Api.Context;
using OCS.Api.Entities;
using OCS.Api.Models.SystemConfig;

namespace OCS.Api.Services;

public sealed class AuditLogQueryService(AppDbContext db)
{
    private static readonly TimeSpan VietnamOffset = VietnamTime.Offset;

    private static readonly string[] FinanceEntities =
    [
        nameof(FinancialTransaction),
        nameof(Payout),
        nameof(PayoutDetail),
        nameof(SaleInvoice),
        nameof(SaleInvoiceLine),
        nameof(EarlyWithdrawal),
        nameof(EarlyWithdrawalItem),
        nameof(Buyout)
    ];

    private static readonly string[] SecurityEntities =
    [
        nameof(SystemParameter),
        nameof(Role),
        nameof(Permission),
        nameof(RolePermission),
        nameof(AccountRole),
        nameof(Account),
        nameof(EmployeeProfile)
    ];

    private static readonly string[] OperationsEntities =
    [
        nameof(ConsignmentContract),
        nameof(ConsignmentDocument),
        nameof(Product),
        nameof(ProductImage),
        nameof(BuyoutInspection),
        nameof(BuyoutProposalItem),
        nameof(Appointment),
        nameof(AppointmentTimeSlot),
        nameof(IncidentReport),
        nameof(ExpiryProcessing),
        nameof(ExpiryProcessingItem),
        nameof(Brand),
        nameof(Category),
        nameof(ProductSize),
        nameof(ProductMaterial),
        nameof(StorageLocation),
        nameof(CustomerProfile)
    ];

    public async Task<Result<PagedAuditLogsDto>> SearchAsync(AuditLogFilterRequest filter, CancellationToken ct)
    {
        if (filter.From.HasValue && filter.To.HasValue && filter.From.Value > filter.To.Value)
            return Result.Failure<PagedAuditLogsDto>(ApplicationError.Validation("AUDIT_LOGS.RANGE", "Ngày bắt đầu phải nhỏ hơn hoặc bằng ngày kết thúc."));

        AuditActorType? actorType = null;
        if (!string.IsNullOrWhiteSpace(filter.ActorType))
        {
            if (!Enum.TryParse<AuditActorType>(filter.ActorType.Trim(), ignoreCase: true, out var parsedActor))
                return Result.Failure<PagedAuditLogsDto>(ApplicationError.Validation("AUDIT_LOGS.ACTOR_TYPE", "Loại tác nhân không hợp lệ."));
            actorType = parsedActor;
        }

        var normalizedCategory = string.IsNullOrWhiteSpace(filter.Category)
            ? null
            : filter.Category.Trim().ToLowerInvariant();
        if (normalizedCategory is not null and not ("all" or "finance" or "security" or "operations" or "system"))
            return Result.Failure<PagedAuditLogsDto>(ApplicationError.Validation("AUDIT_LOGS.CATEGORY", "Nhóm phân loại nhật ký không hợp lệ."));

        // Base query scoped by date range & search (used to compute consistent KPI summary counts).
        var baseQuery = db.AuditLogs.AsNoTracking().AsQueryable();

        if (filter.From.HasValue)
        {
            var startUtc = new DateTimeOffset(filter.From.Value.ToDateTime(TimeOnly.MinValue), VietnamOffset).ToUniversalTime();
            baseQuery = baseQuery.Where(x => x.OccurredAt >= startUtc);
        }

        if (filter.To.HasValue)
        {
            var endUtc = new DateTimeOffset(filter.To.Value.AddDays(1).ToDateTime(TimeOnly.MinValue), VietnamOffset).ToUniversalTime();
            baseQuery = baseQuery.Where(x => x.OccurredAt < endUtc);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim().ToLowerInvariant();
#pragma warning disable CA1304, CA1311, CA1862 // Both EF providers translate ToLower().Contains() to SQL LOWER/LIKE.
            baseQuery = baseQuery.Where(x =>
                x.EntityId.ToLower().Contains(term) ||
                (x.EntityDisplayName != null && x.EntityDisplayName.ToLower().Contains(term)) ||
                x.EntityType.ToLower().Contains(term) ||
                x.Action.ToLower().Contains(term) ||
                x.Source.ToLower().Contains(term) ||
                (x.Reason != null && x.Reason.ToLower().Contains(term)) ||
                (x.IpAddress != null && x.IpAddress.ToLower().Contains(term)) ||
                (x.CorrelationId != null && x.CorrelationId.ToLower().Contains(term)) ||
                (x.ActorAccount != null && (
                    x.ActorAccount.FullName.ToLower().Contains(term) ||
                    (x.ActorAccount.Username != null && x.ActorAccount.Username.ToLower().Contains(term)))));
#pragma warning restore CA1304, CA1311, CA1862
        }

        var hiddenNotificationCount = await baseQuery.CountAsync(x => x.EntityType == nameof(Notification), ct);

        var summaryBase = baseQuery.Where(x => x.EntityType != nameof(Notification));
        var summaryTotal = await summaryBase.CountAsync(ct);
        var financeCount = await summaryBase.CountAsync(x => FinanceEntities.Contains(x.EntityType), ct);
        var securityCount = await summaryBase.CountAsync(x => SecurityEntities.Contains(x.EntityType), ct);
        var operationsCount = await summaryBase.CountAsync(x => OperationsEntities.Contains(x.EntityType), ct);
        var systemActorCount = await summaryBase.CountAsync(x => x.ActorType == AuditActorType.System, ct);

        var summary = new AuditLogSummaryDto(
            summaryTotal,
            financeCount,
            securityCount,
            operationsCount,
            systemActorCount,
            hiddenNotificationCount);

        var query = baseQuery;

        var explicitNotificationEntity = string.Equals(filter.EntityType?.Trim(), nameof(Notification), StringComparison.OrdinalIgnoreCase);
        var explicitCorrelation = !string.IsNullOrWhiteSpace(filter.CorrelationId);
        var includeNotifications = filter.IncludeNotifications || explicitNotificationEntity || explicitCorrelation || normalizedCategory == "system";

        if (!includeNotifications)
        {
            query = query.Where(x => x.EntityType != nameof(Notification));
        }

        if (normalizedCategory is not null and not "all")
        {
            query = normalizedCategory switch
            {
                "finance" => query.Where(x => FinanceEntities.Contains(x.EntityType)),
                "security" => query.Where(x => SecurityEntities.Contains(x.EntityType)),
                "operations" => query.Where(x => OperationsEntities.Contains(x.EntityType)),
                "system" => query.Where(x => x.ActorType == AuditActorType.System || x.EntityType == nameof(Notification)),
                _ => query
            };
        }

        if (!string.IsNullOrWhiteSpace(filter.EntityType))
        {
            var entityType = filter.EntityType.Trim();
            query = query.Where(x => x.EntityType == entityType);
        }

        if (!string.IsNullOrWhiteSpace(filter.Action))
        {
            var action = filter.Action.Trim();
            query = action.ToUpperInvariant() switch
            {
                "CREATE" => query.Where(x => x.Action.EndsWith("Created") || x.Action.StartsWith("Create") || x.Action == "RoleAssigned" || x.Action == "PermissionGranted"),
                "UPDATE" => query.Where(x => x.Action.EndsWith("Updated") || x.Action.StartsWith("Update")),
                "DELETE" => query.Where(x => x.Action.EndsWith("Deleted") || x.Action.StartsWith("Delete") || x.Action == "RoleRevoked" || x.Action == "PermissionRevoked"),
                _ => query.Where(x => x.Action == action)
            };
        }

        if (actorType.HasValue)
        {
            query = query.Where(x => x.ActorType == actorType.Value);
        }

        if (explicitCorrelation)
        {
            var corr = filter.CorrelationId!.Trim();
            query = query.Where(x => x.CorrelationId == corr);
        }

        var page = Math.Max(1, filter.Page);
        var pageSize = Math.Clamp(filter.PageSize, 1, 500);
        var total = await query.CountAsync(ct);

        var rawItems = await query
            .OrderByDescending(x => x.OccurredAt)
            .ThenByDescending(x => x.RecordedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new
            {
                x.Id,
                x.ActorAccountId,
                ActorName = x.ActorAccount != null ? x.ActorAccount.FullName : null,
                ActorUsername = x.ActorAccount != null ? x.ActorAccount.Username : null,
                ActorType = x.ActorType.ToString(),
                x.Action,
                x.EntityType,
                x.EntityId,
                x.EntityDisplayName,
                x.Changes,
                x.Reason,
                x.Source,
                x.IpAddress,
                x.CorrelationId,
                x.OccurredAt,
                x.RecordedAt
            })
            .ToArrayAsync(ct);

        var correlationIds = rawItems
            .Select(x => x.CorrelationId)
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        Dictionary<string, int> correlationCounts;
        if (correlationIds.Length > 0)
        {
            var grouped = await db.AuditLogs.AsNoTracking()
                .Where(x => x.CorrelationId != null && correlationIds.Contains(x.CorrelationId))
                .GroupBy(x => x.CorrelationId!)
                .Select(g => new { CorrelationId = g.Key, Count = g.Count() })
                .ToArrayAsync(ct);
            correlationCounts = grouped.ToDictionary(x => x.CorrelationId, x => x.Count, StringComparer.Ordinal);
        }
        else
        {
            correlationCounts = [];
        }

        var items = rawItems.Select(x =>
        {
            var relatedCount = x.CorrelationId is not null && correlationCounts.TryGetValue(x.CorrelationId, out var groupCount)
                ? Math.Max(0, groupCount - 1)
                : 0;
            return new AuditLogItemDto(
                x.Id,
                x.ActorAccountId,
                x.ActorName,
                x.ActorUsername,
                x.ActorType,
                x.Action,
                x.EntityType,
                x.EntityId,
                x.EntityDisplayName,
                x.Changes,
                x.Reason,
                x.Source,
                x.IpAddress,
                x.CorrelationId,
                x.OccurredAt,
                x.RecordedAt,
                relatedCount);
        }).ToArray();

        return Result.Success(new PagedAuditLogsDto(items, page, pageSize, total, summary));
    }

    public async Task<Result<IReadOnlyList<AuditLogItemDto>>> GetRelatedAsync(string? correlationId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(correlationId))
            return Result.Failure<IReadOnlyList<AuditLogItemDto>>(ApplicationError.Validation("AUDIT_LOGS.CORRELATION_ID", "Mã phiên truy vết không được để trống."));

        var corr = correlationId.Trim();
        var rawItems = await db.AuditLogs.AsNoTracking()
            .Where(x => x.CorrelationId == corr)
            .OrderByDescending(x => x.OccurredAt)
            .ThenByDescending(x => x.RecordedAt)
            .Take(50)
            .Select(x => new
            {
                x.Id,
                x.ActorAccountId,
                ActorName = x.ActorAccount != null ? x.ActorAccount.FullName : null,
                ActorUsername = x.ActorAccount != null ? x.ActorAccount.Username : null,
                ActorType = x.ActorType.ToString(),
                x.Action,
                x.EntityType,
                x.EntityId,
                x.EntityDisplayName,
                x.Changes,
                x.Reason,
                x.Source,
                x.IpAddress,
                x.CorrelationId,
                x.OccurredAt,
                x.RecordedAt
            })
            .ToArrayAsync(ct);

        var relatedCount = Math.Max(0, rawItems.Length - 1);
        var items = rawItems.Select(x => new AuditLogItemDto(
            x.Id,
            x.ActorAccountId,
            x.ActorName,
            x.ActorUsername,
            x.ActorType,
            x.Action,
            x.EntityType,
            x.EntityId,
            x.EntityDisplayName,
            x.Changes,
            x.Reason,
            x.Source,
            x.IpAddress,
            x.CorrelationId,
            x.OccurredAt,
            x.RecordedAt,
            relatedCount)).ToArray();

        return Result.Success<IReadOnlyList<AuditLogItemDto>>(items);
    }
}
