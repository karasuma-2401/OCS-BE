using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OCS.Api.Authorization;
using OCS.Api.Common;
using OCS.Api.Consts;
using OCS.Api.Context;
using OCS.Api.Entities;
using OCS.Api.Interfaces.Services;
using OCS.Api.Models.Incidents;

namespace OCS.Api.Services;

public sealed class IncidentService(
    AppDbContext db,
    TimeProvider clock,
    INotificationService? notifications = null)
{
    private const int ProductSearchLimit = 8;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private IQueryable<IncidentReport> Details() => db.IncidentReports
        .Include(x => x.Product).ThenInclude(x => x.ConsignmentContract).ThenInclude(c => c!.Customer)
        .Include(x => x.Product).ThenInclude(x => x.Images)
        .Include(x => x.ApprovedByEmployee).ThenInclude(x => x!.Account);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1304", Justification = "EF Core translates ToLower into SQL LOWER.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1311", Justification = "EF Core translates ToLower into SQL LOWER.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1862", Justification = "StringComparison overloads are not translated by EF Core PostgreSQL.")]
    public async Task<Result<IncidentProductLookup>> FindProductAsync(string barcode, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(barcode) || barcode.Trim().Length > 100)
            return Invalid<IncidentProductLookup>("INCIDENT.BARCODE", "Mã sản phẩm không hợp lệ.");
        var value = barcode.Trim().ToLowerInvariant();
        var product = await db.Products.AsNoTracking()
            .Include(x => x.ConsignmentContract).Include(x => x.Images)
            .OrderBy(x => x.Barcode)
            .FirstOrDefaultAsync(x => x.Barcode.ToLower() == value, ct);
        return product is null
            ? NotFound<IncidentProductLookup>("Không tìm thấy sản phẩm có mã này.")
            : Result.Success(MapLookup(product));
    }

    /// <summary>
    /// Finds products by barcode, name, contract or consignor. Products that cannot be reported are still
    /// returned with the reason, so staff can tell them apart from an unknown barcode.
    /// An empty query suggests products that can be reported.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1304", Justification = "EF Core translates ToLower into SQL LOWER.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1311", Justification = "EF Core translates ToLower into SQL LOWER.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1862", Justification = "StringComparison overloads are not translated by EF Core PostgreSQL.")]
    public async Task<Result<IReadOnlyList<IncidentProductLookup>>> SearchProductsAsync(string? q, CancellationToken ct)
    {
        var keyword = q?.Trim().ToLowerInvariant() ?? string.Empty;
        if (keyword.Length > 100)
            return Invalid<IReadOnlyList<IncidentProductLookup>>("INCIDENT.QUERY", "Từ khóa tìm kiếm tối đa 100 ký tự.");
        var products = db.Products.AsNoTracking().Include(x => x.ConsignmentContract).Include(x => x.Images).AsQueryable();
        products = keyword.Length == 0
            ? products.Where(x => x.SourceType == ProductSourceType.Consignment && x.Status == ProductStatus.OnSale)
            : products.Where(x => x.Barcode.ToLower().Contains(keyword) || x.Name.ToLower().Contains(keyword) ||
                (x.ConsignmentContract != null && (x.ConsignmentContract.ContractNumber.ToLower().Contains(keyword) ||
                    (x.ConsignmentContract.CustomerNameSnapshot != null && x.ConsignmentContract.CustomerNameSnapshot.ToLower().Contains(keyword)))));
        var items = await products
            .OrderByDescending(x => x.Barcode.ToLower() == keyword)
            .ThenByDescending(x => x.SourceType == ProductSourceType.Consignment && x.Status == ProductStatus.OnSale)
            .ThenByDescending(x => x.CreatedAt).ThenBy(x => x.Id)
            .Take(ProductSearchLimit).AsSplitQuery().ToListAsync(ct);
        return Result.Success<IReadOnlyList<IncidentProductLookup>>(items.Select(MapLookup).ToArray());
    }

    private static IncidentProductLookup MapLookup(Product product)
    {
        var blockReason = product.SourceType != ProductSourceType.Consignment
            ? $"{product.SourceLabel()}: không thuộc diện bồi thường ký gửi."
            : product.Status switch
            {
                ProductStatus.OnSale => null,
                ProductStatus.PendingProcessing => "Chưa được đưa lên bán.",
                ProductStatus.Sold => "Đã bán.",
                ProductStatus.IncidentPending => "Đang có biên bản chờ xử lý.",
                ProductStatus.Compensated => "Đã bồi thường.",
                ProductStatus.Expired => "Đã hết hạn ký gửi.",
                ProductStatus.Returned => "Đã trả lại khách.",
                ProductStatus.EarlyWithdrawn => "Khách đã rút trước hạn.",
                ProductStatus.Donated => "Đã quyên góp.",
                _ => "Không còn ở trạng thái đang bán."
            };
        return new IncidentProductLookup(product.Id, product.Barcode, product.Name,
            product.Status.ToString(), product.AgreedListedPrice ?? product.ListedPrice,
            product.ConsignmentContract?.ContractNumber, product.ConsignmentContract?.CustomerNameSnapshot,
            product.Images.OrderBy(x => x.SortOrder).Select(x => x.Url).ToArray(),
            product.SourceType.ToString(), blockReason is null, blockReason);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1304", Justification = "EF Core translates ToLower into SQL LOWER.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1311", Justification = "EF Core translates ToLower into SQL LOWER.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1862", Justification = "StringComparison overloads are not translated by EF Core PostgreSQL.")]
    public async Task<Result<PagedResponse<IncidentResponse>>> ListAsync(IncidentQuery query, CancellationToken ct)
    {
        if (query.Page < 1 || query.PageSize is < 1 or > 100 || (long)(query.Page - 1) * query.PageSize > int.MaxValue)
            return Invalid<PagedResponse<IncidentResponse>>("INCIDENT.PAGING", "Phân trang không hợp lệ.");
        IQueryable<IncidentReport> rows = Details().AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.Status))
        {
            if (!Enum.TryParse<IncidentStatus>(query.Status, true, out var status) || !Enum.IsDefined(status))
                return Invalid<PagedResponse<IncidentResponse>>("INCIDENT.STATUS", "Trạng thái biên bản không hợp lệ.");
            rows = rows.Where(x => x.Status == status);
        }
        if (!string.IsNullOrWhiteSpace(query.Q))
        {
            var q = query.Q.Trim().ToLowerInvariant();
            rows = rows.Where(x => x.Product.Barcode.ToLower().Contains(q) || x.Product.Name.ToLower().Contains(q) ||
                x.Product.ConsignmentContract!.ContractNumber.ToLower().Contains(q) ||
                (x.Product.ConsignmentContract!.CustomerNameSnapshot != null && x.Product.ConsignmentContract.CustomerNameSnapshot.ToLower().Contains(q)));
        }
        var count = await rows.CountAsync(ct);
        var items = await rows.OrderBy(x => x.Status).ThenByDescending(x => x.CreatedAt)
            .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).AsSplitQuery().ToListAsync(ct);
        var payoutMap = await LoadPayoutMapAsync(items.Select(x => x.Id).ToArray(), ct);
        return Result.Success(new PagedResponse<IncidentResponse>(
            items.Select(item => Map(item, payoutInfo: payoutMap.TryGetValue(item.Id, out var payout) ? payout : null)).ToArray(),
            query.Page, query.PageSize, count));
    }

    public async Task<Result<IncidentResponse>> DetailAsync(Guid id, CancellationToken ct)
    {
        var report = await Details().AsNoTracking().AsSplitQuery().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (report is null) return NotFound<IncidentResponse>("Không tìm thấy biên bản sự cố.");
        var idText = id.ToString();
        var history = await db.AuditLogs.AsNoTracking().Where(x => x.EntityType == nameof(IncidentReport) && x.EntityId == idText)
            .OrderBy(x => x.OccurredAt).Select(x => new IncidentAuditEvent(x.Id, x.Action,
                x.ActorAccountId == null ? null : x.ActorAccountId.ToString(), x.ActorType.ToString(), x.Reason, x.Changes, x.OccurredAt))
            .ToArrayAsync(ct);
        var payoutMap = await LoadPayoutMapAsync([report.Id], ct);
        return Result.Success(Map(report, history: history, payoutInfo: payoutMap.TryGetValue(report.Id, out var payout) ? payout : null));
    }

    public async Task<Result<IncidentResponse>> CreateAsync(Guid actor, CreateIncidentRequest request, CancellationToken ct)
    {
        if (request.ProductId == Guid.Empty || !Enum.IsDefined(request.Type) ||
            string.IsNullOrWhiteSpace(request.Description) || request.Description.Trim().Length > 2000)
            return Invalid<IncidentResponse>("INCIDENT.REQUEST", "Thông tin biên bản chưa hợp lệ.");
        var evidence = NormalizeEvidence(request.EvidenceUrls);
        if (evidence is null || evidence.Length == 0)
            return Invalid<IncidentResponse>("INCIDENT.EVIDENCE", "Cần tải lên ít nhất một ảnh chứng cứ hợp lệ.");

        await using var tx = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct) : null;
        var product = await db.Products.Include(x => x.ConsignmentContract).SingleOrDefaultAsync(x => x.Id == request.ProductId, ct);
        if (product is null || product.SourceType != ProductSourceType.Consignment || product.ConsignmentContractId is null)
            return NotFound<IncidentResponse>("Chỉ lập biên bản cho sản phẩm ký gửi.");
        if (product.Status != ProductStatus.OnSale)
            return Conflict<IncidentResponse>("Sản phẩm không còn ở trạng thái đang bán.");
        if (await db.IncidentReports.AnyAsync(x => x.ProductId == product.Id, ct))
            return Conflict<IncidentResponse>("Sản phẩm đã có biên bản sự cố.");

        var now = clock.GetUtcNow();
        var report = new IncidentReport
        {
            ProductId = product.Id,
            CreatedByEmployeeId = actor,
            Type = request.Type,
            Description = request.Description.Trim(),
            EvidenceUrls = JsonSerializer.Serialize(evidence, JsonOptions),
            Status = IncidentStatus.Pending,
            CreatedAt = now
        };
        product.Status = ProductStatus.IncidentPending;
        product.InventoryVersion = Guid.NewGuid();
        product.UpdatedAt = now;
        db.IncidentReports.Add(report);
        db.ProductStatusHistories.Add(new ProductStatusHistory
        {
            ProductId = product.Id,
            PreviousStatus = ProductStatus.OnSale,
            NewStatus = ProductStatus.IncidentPending,
            ChangedByAccountId = actor,
            OccurredAt = now,
            Reason = "Tạm giữ sản phẩm trong khi thẩm định biên bản sự cố"
        });
        var contractNumber = product.ConsignmentContract?.ContractNumber ?? string.Empty;
        var pendingNotices = new List<Notification>();
        var reviewers = await NotificationHelper.GetInternalRecipientsByPermissionAsync(
            db, PermissionCatalog.IncidentsReview, excludeAccountId: actor, requireManagerOrAdmin: true, cancellationToken: ct);
        foreach (var reviewerId in reviewers)
        {
            pendingNotices.Add(NotificationHelper.Create(
                reviewerId,
                "Sự cố tại kho cần duyệt",
                $"Sản phẩm {product.Name} ({product.Barcode}) thuộc hợp đồng {contractNumber} có biên bản sự cố mới đang chờ thẩm định bồi thường.",
                "Consignment",
                "/shop/incidents",
                now,
                actor));
        }
        if (product.ConsignmentContract?.CustomerId is Guid customerId && customerId != Guid.Empty)
        {
            pendingNotices.Add(NotificationHelper.Create(
                customerId,
                "Thông báo ghi nhận sự cố sản phẩm ký gửi",
                $"Cửa hàng đã lập biên bản sự cố cho sản phẩm {product.Name} ({product.Barcode}) thuộc hợp đồng {contractNumber} và đang thẩm định mức bồi thường.",
                "Consignment",
                "/my-consignments",
                now,
                actor));
        }
        if (pendingNotices.Count > 0) db.Notifications.AddRange(pendingNotices);
        await db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
        if (pendingNotices.Count > 0) await NotificationHelper.DispatchAllAsync(notifications, pendingNotices, ct);
        return Result.Success(Map(report, product));
    }

    public async Task<Result<IncidentResponse>> ResubmitAsync(Guid id, Guid actor, ResubmitIncidentRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Description) || request.Description.Trim().Length > 2000)
            return Invalid<IncidentResponse>("INCIDENT.DESCRIPTION", "Mô tả sự cố không hợp lệ.");
        await using var tx = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct) : null;
        var report = await Details().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (report is null) return NotFound<IncidentResponse>("Không tìm thấy biên bản sự cố.");
        if (report.Status != IncidentStatus.NeedsRecheck) return Conflict<IncidentResponse>("Biên bản không chờ bổ sung.");
        var existing = ReadEvidence(report.EvidenceUrls);
        var added = request.EvidenceUrls is null ? [] : NormalizeEvidence(request.EvidenceUrls);
        if (added is null) return Invalid<IncidentResponse>("INCIDENT.EVIDENCE", "Đường dẫn ảnh chứng cứ không hợp lệ.");
        var evidence = existing.Concat(added).Distinct(StringComparer.Ordinal).ToArray();
        if (evidence.Length > 10) return Invalid<IncidentResponse>("INCIDENT.EVIDENCE_LIMIT", "Tối đa 10 ảnh cho mỗi biên bản.");
        var now = clock.GetUtcNow();
        report.Description = request.Description.Trim();
        report.EvidenceUrls = JsonSerializer.Serialize(evidence, JsonOptions);
        report.Status = IncidentStatus.Pending;
        report.ReviewNote = null;
        report.UpdatedAt = now;
        var pendingNotices = new List<Notification>();
        var reviewers = await NotificationHelper.GetInternalRecipientsByPermissionAsync(
            db, PermissionCatalog.IncidentsReview, excludeAccountId: actor, requireManagerOrAdmin: true, cancellationToken: ct);
        foreach (var reviewerId in reviewers)
        {
            pendingNotices.Add(NotificationHelper.Create(
                reviewerId,
                "Biên bản sự cố đã bổ sung chờ duyệt lại",
                $"Nhân viên đã bổ sung chứng cứ cho biên bản sự cố sản phẩm {report.Product.Name} ({report.Product.Barcode}), vui lòng thẩm định lại.",
                "Consignment",
                "/shop/incidents",
                now,
                actor));
        }
        if (pendingNotices.Count > 0) db.Notifications.AddRange(pendingNotices);
        await db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
        if (pendingNotices.Count > 0) await NotificationHelper.DispatchAllAsync(notifications, pendingNotices, ct);
        return Result.Success(Map(report));
    }

    public async Task<Result<IncidentResponse>> ApproveAsync(Guid id, Guid actor, ApproveIncidentRequest request, CancellationToken ct)
    {
        if (request.CompensationAmount <= 0 || request.Note?.Length > 1000)
            return Invalid<IncidentResponse>("INCIDENT.COMPENSATION", "Số tiền bồi thường hoặc ghi chú không hợp lệ.");
        if (decimal.Round(request.CompensationAmount, 2) != request.CompensationAmount)
            return Invalid<IncidentResponse>("INCIDENT.COMPENSATION", "Số tiền bồi thường chỉ được có tối đa hai chữ số thập phân.");
        await using var tx = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct) : null;
        var report = await Details().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (report is null) return NotFound<IncidentResponse>("Không tìm thấy biên bản sự cố.");
        if (report.Status != IncidentStatus.Pending) return Conflict<IncidentResponse>("Biên bản không còn chờ duyệt.");
        var agreedPrice = report.Product.AgreedListedPrice ?? report.Product.ListedPrice;
        if (request.CompensationAmount > agreedPrice)
            return Invalid<IncidentResponse>("INCIDENT.COMPENSATION_CAP", "Mức bồi thường không được vượt giá đã thỏa thuận.");
        if (request.CompensationAmount < agreedPrice && string.IsNullOrWhiteSpace(request.Note))
            return Invalid<IncidentResponse>("INCIDENT.COMPENSATION_REASON", "Cần ghi lý do khi bồi thường thấp hơn giá đã thỏa thuận.");

        var now = clock.GetUtcNow();
        report.Status = IncidentStatus.Approved;
        report.CompensationAmount = request.CompensationAmount;
        report.ApprovedByEmployeeId = actor;
        report.ApprovedAt = now;
        report.ReviewNote = request.Note?.Trim();
        report.Product.Status = ProductStatus.Compensated;
        report.Product.InventoryVersion = Guid.NewGuid();
        report.Product.UpdatedAt = now;
        db.ProductStatusHistories.Add(new ProductStatusHistory
        {
            ProductId = report.ProductId,
            PreviousStatus = ProductStatus.IncidentPending,
            NewStatus = ProductStatus.Compensated,
            ChangedByAccountId = actor,
            OccurredAt = now,
            Reason = $"Đã duyệt bồi thường {request.CompensationAmount:N2}"
        });

        Payout? linkedPayout = null;
        if (report.Product.ConsignmentContract is { Status: not ConsignmentContractStatus.Cancelled } contract &&
            !await db.PayoutDetails.AnyAsync(x => x.IncidentReportId == report.Id && !x.IsReleased, ct))
        {
            var compensationAmount = request.CompensationAmount;
            var bankCode = FirstNonEmpty(contract.BankCodeSnapshot, contract.Customer?.BankCode);
            var bankAccountNumber = FirstNonEmpty(contract.BankAccountNumberSnapshot, contract.Customer?.BankAccountNumber);
            var bankAccountHolder = FirstNonEmpty(contract.BankAccountHolderSnapshot, contract.Customer?.BankAccountHolderName);
            var line = new PayoutDetail
            {
                Type = PayoutLineType.Compensation,
                Description = $"Bồi thường sự cố: {report.Product.Name} ({report.Product.Barcode})",
                Amount = compensationAmount,
                IncidentReportId = report.Id,
                CreatedAt = now
            };

            var openPending = await db.Payouts
                .Include(x => x.Details)
                .OrderByDescending(x => x.CreatedAt)
                .FirstOrDefaultAsync(x => x.ConsignmentContractId == contract.Id && x.Status == PayoutStatus.Pending, ct);

            if (openPending is not null)
            {
                line.PayoutId = openPending.Id;
                openPending.Details.Add(line);
                openPending.TotalAmount = decimal.Round(openPending.TotalAmount + compensationAmount, 2, MidpointRounding.AwayFromZero);
                openPending.BankCode = FirstNonEmpty(openPending.BankCode, bankCode);
                openPending.BankAccountNumber = FirstNonEmpty(openPending.BankAccountNumber, bankAccountNumber);
                openPending.BankAccountHolder = FirstNonEmpty(openPending.BankAccountHolder, bankAccountHolder);
                openPending.UpdatedAt = now;
                linkedPayout = openPending;
            }
            else
            {
                linkedPayout = new Payout
                {
                    PayoutNumber = $"PO-{now:yyyyMMddHHmmss}-{Guid.NewGuid():N}"[..28],
                    ConsignmentContractId = contract.Id,
                    CreatedByEmployeeId = actor,
                    BankCode = bankCode,
                    BankAccountNumber = bankAccountNumber,
                    BankAccountHolder = bankAccountHolder,
                    TotalAmount = compensationAmount,
                    Status = PayoutStatus.Pending,
                    CreatedAt = now,
                    Details = [line]
                };
                db.Payouts.Add(linkedPayout);
            }
        }

        var pendingNotices = new List<Notification>();
        if (report.Product.ConsignmentContract?.CustomerId is Guid customerId && customerId != Guid.Empty)
        {
            var payoutHint = linkedPayout is not null ? $" (đưa vào lệnh chi {linkedPayout.PayoutNumber})" : string.Empty;
            pendingNotices.Add(NotificationHelper.Create(
                customerId,
                "Đã duyệt bồi thường sự cố sản phẩm",
                $"Sự cố sản phẩm {report.Product.Name} ({report.Product.Barcode}) đã được duyệt bồi thường {request.CompensationAmount:N0} đ{payoutHint}.",
                "Payment",
                "/my-consignments",
                now,
                actor));
        }
        if (report.CreatedByEmployeeId != actor &&
            await NotificationHelper.IsActiveInternalAccountAsync(db, report.CreatedByEmployeeId, ct))
        {
            pendingNotices.Add(NotificationHelper.Create(
                report.CreatedByEmployeeId,
                "Biên bản sự cố đã được duyệt bồi thường",
                $"Biên bản sự cố sản phẩm {report.Product.Name} ({report.Product.Barcode}) đã được duyệt mức bồi thường {request.CompensationAmount:N0} đ.",
                "Consignment",
                "/shop/incidents",
                now,
                actor));
        }
        if (pendingNotices.Count > 0) db.Notifications.AddRange(pendingNotices);

        await db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
        if (pendingNotices.Count > 0) await NotificationHelper.DispatchAllAsync(notifications, pendingNotices, ct);
        return Result.Success(Map(report, payoutInfo: linkedPayout is null
            ? null
            : (linkedPayout.Id, linkedPayout.PayoutNumber, linkedPayout.Status.ToString())));
    }

    public async Task<Result<IncidentResponse>> RequestRecheckAsync(Guid id, Guid actor, RequestIncidentRecheckRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length > 1000)
            return Invalid<IncidentResponse>("INCIDENT.RECHECK_REASON", "Cần ghi lý do yêu cầu kiểm tra lại.");
        await using var tx = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct) : null;
        var report = await Details().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (report is null) return NotFound<IncidentResponse>("Không tìm thấy biên bản sự cố.");
        if (report.Status != IncidentStatus.Pending) return Conflict<IncidentResponse>("Biên bản không còn chờ duyệt.");
        var now = clock.GetUtcNow();
        report.Status = IncidentStatus.NeedsRecheck;
        report.ReviewNote = request.Reason.Trim();
        report.UpdatedAt = now;
        var pendingNotices = new List<Notification>();
        if (report.CreatedByEmployeeId != actor &&
            await NotificationHelper.IsActiveInternalAccountAsync(db, report.CreatedByEmployeeId, ct))
        {
            pendingNotices.Add(NotificationHelper.Create(
                report.CreatedByEmployeeId,
                "Cần bổ sung biên bản sự cố",
                $"Quản lý yêu cầu bổ sung thông tin cho biên bản sự cố sản phẩm {report.Product.Name} ({report.Product.Barcode}). Lý do: {report.ReviewNote}.",
                "Consignment",
                "/shop/incidents",
                now,
                actor));
        }
        if (pendingNotices.Count > 0) db.Notifications.AddRange(pendingNotices);
        await db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
        if (pendingNotices.Count > 0) await NotificationHelper.DispatchAllAsync(notifications, pendingNotices, ct);
        return Result.Success(Map(report));
    }

    private static string[]? NormalizeEvidence(IReadOnlyList<string>? values)
    {
        if (values is null || values.Count > 10) return null;
        var normalized = new List<string>();
        foreach (var raw in values)
        {
            if (string.IsNullOrWhiteSpace(raw) || raw.Length > 2048) return null;
            var value = raw.Trim();
            if (Uri.TryCreate(value, UriKind.Absolute, out var uri))
                value = uri.AbsolutePath;
            if (!value.StartsWith("/api/storage/inspections/", StringComparison.OrdinalIgnoreCase)) return null;
            var key = value["/api/storage/inspections/".Length..];
            if (string.IsNullOrWhiteSpace(key) || key.Contains('\\') || key.Split('/').Any(part => part is "" or "." or "..") ||
                value.Contains('?') || value.Contains('#')) return null;
            normalized.Add(value);
        }
        return normalized.Distinct(StringComparer.Ordinal).ToArray();
    }

    private static string[] ReadEvidence(string values)
    {
        try { return JsonSerializer.Deserialize<string[]>(values, JsonOptions) ?? []; }
        catch (JsonException) { return []; }
    }

    private async Task<Dictionary<Guid, (Guid Id, string Number, string Status)>> LoadPayoutMapAsync(
        Guid[] incidentIds, CancellationToken ct)
    {
        if (incidentIds.Length == 0) return [];
        var rows = await db.PayoutDetails.AsNoTracking()
            .Where(x => !x.IsReleased && x.IncidentReportId != null && incidentIds.Contains(x.IncidentReportId.Value))
            .Select(x => new { IncidentId = x.IncidentReportId!.Value, x.PayoutId, x.Payout.PayoutNumber, x.Payout.Status })
            .ToArrayAsync(ct);
        return rows.GroupBy(x => x.IncidentId)
            .ToDictionary(g => g.Key, g =>
            {
                var row = g.First();
                return (row.PayoutId, row.PayoutNumber, row.Status.ToString());
            });
    }

    private static string? FirstNonEmpty(string? primary, string? fallback) =>
        !string.IsNullOrWhiteSpace(primary) ? primary.Trim() : string.IsNullOrWhiteSpace(fallback) ? null : fallback.Trim();

    private static IncidentResponse Map(
        IncidentReport report,
        Product? product = null,
        IReadOnlyList<IncidentAuditEvent>? history = null,
        (Guid Id, string Number, string Status)? payoutInfo = null)
    {
        product ??= report.Product;
        return new IncidentResponse(report.Id, report.ProductId, product.Barcode, product.Name,
            product.ConsignmentContract?.ContractNumber, product.ConsignmentContract?.CustomerNameSnapshot,
            report.Type.ToString(), report.Status.ToString(), report.Description, ReadEvidence(report.EvidenceUrls),
            product.AgreedListedPrice ?? product.ListedPrice, report.CompensationAmount,
            report.CreatedByEmployeeId, report.ApprovedByEmployeeId, report.ApprovedByEmployee?.Account.FullName, report.CreatedAt,
            report.ApprovedAt, report.ReviewNote, history,
            product.ConsignmentContractId, payoutInfo?.Id, payoutInfo?.Number, payoutInfo?.Status);
    }

    private static Result<T> Invalid<T>(string code, string message) => Result.Failure<T>(ApplicationError.Validation(code, message));
    private static Result<T> NotFound<T>(string message) => Result.Failure<T>(ApplicationError.NotFound("INCIDENT.NOT_FOUND", message));
    private static Result<T> Conflict<T>(string message) => Result.Failure<T>(ApplicationError.Conflict("INCIDENT.STATE", message));
}
