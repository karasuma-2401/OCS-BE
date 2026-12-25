using Microsoft.EntityFrameworkCore;
using Npgsql;
using OCS.Api.Common;
using OCS.Api.Consts;
using OCS.Api.Context;
using OCS.Api.Entities;
using OCS.Api.Interfaces.Services;
using OCS.Api.Models.Contracts;
using System.Text.Json;

namespace OCS.Api.Services;

public sealed class ContractTemplateService(AppDbContext db) : IContractTemplateService
{
    private static readonly ApplicationError Changed = ApplicationError.Conflict("CONTRACT_TEMPLATE.CHANGED", "Mẫu đã thay đổi. Hãy tải lại trước khi lưu.");
    private static readonly ApplicationError NotFound = ApplicationError.NotFound("CONTRACT_TEMPLATE.NOT_FOUND", "Không tìm thấy mẫu hợp đồng. Hãy tải lại danh sách.");

    public async Task<ContractTemplateResponse> GetAsync(CancellationToken cancellationToken) =>
        Map(await ContractTemplateLibrary.ActiveAsync(db, cancellationToken)) with { IsActive = true };

    public async Task<IReadOnlyList<ContractTemplateResponse>> ListAsync(CancellationToken cancellationToken)
    {
        var active = await GetAsync(cancellationToken);
        var saved = await db.ContractTemplates.AsNoTracking().OrderBy(x => x.Id).ToListAsync(cancellationToken);
        return saved.Count == 0 ? [active] : saved.Select(x => Map(x) with { IsActive = x.Id == active.Id }).ToList();
    }

    public ContractTemplateResponse GetStandard() => Map(ContractTemplateLibrary.Standard());

    public async Task<Result<ContractTemplateResponse>> CreateAsync(UpdateContractTemplateRequest request, Guid actorId, CancellationToken cancellationToken)
    {
        var error = Validate(request);
        if (error is not null) return Result.Failure<ContractTemplateResponse>(error);
        var template = new ContractTemplate { IsActive = !await db.ContractTemplates.AnyAsync(cancellationToken) };
        db.ContractTemplates.Add(template);
        return await SaveAsync(template, request, actorId, cancellationToken);
    }

    public async Task<Result<ContractTemplateResponse>> UpdateAsync(UpdateContractTemplateRequest request, Guid actorId, CancellationToken cancellationToken, int? id = null)
    {
        var error = Validate(request);
        if (error is not null) return Result.Failure<ContractTemplateResponse>(error);
        var targetId = id ?? (await ContractTemplateLibrary.ActiveAsync(db, cancellationToken)).Id;
        var template = await db.ContractTemplates.SingleOrDefaultAsync(x => x.Id == targetId, cancellationToken);
        // Mã 0 là mẫu chuẩn chưa lưu; lần lưu đầu tiên tạo mẫu đang áp dụng.
        if (template is null && targetId != 0) return Result.Failure<ContractTemplateResponse>(NotFound);
        if ((template?.Version ?? Guid.Empty) != request.Version || (template is null && await db.ContractTemplates.AnyAsync(cancellationToken)))
            return Result.Failure<ContractTemplateResponse>(Changed);
        if (template is null) { template = new ContractTemplate { IsActive = true }; db.ContractTemplates.Add(template); }
        return await SaveAsync(template, request, actorId, cancellationToken);
    }

    public async Task<Result<ContractTemplateResponse>> ApplyAsync(int id, Guid version, CancellationToken cancellationToken)
    {
        var template = await db.ContractTemplates.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (template is null) return Result.Failure<ContractTemplateResponse>(NotFound);
        if (template.Version != version) return Result.Failure<ContractTemplateResponse>(Changed);
        if (template.IsActive) return Result.Success(Map(template));
        // Bỏ áp dụng mẫu cũ trước, vì cơ sở dữ liệu chỉ cho phép một mẫu đang áp dụng.
        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(cancellationToken) : null;
        try
        {
            foreach (var current in await db.ContractTemplates.Where(x => x.IsActive).ToListAsync(cancellationToken)) current.IsActive = false;
            await db.SaveChangesAsync(cancellationToken);
            template.IsActive = true;
            await db.SaveChangesAsync(cancellationToken);
            if (transaction is not null) await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsConflict(ex)) { return Result.Failure<ContractTemplateResponse>(Changed); }
        return Result.Success(Map(template));
    }

    public async Task<Result<bool>> DeleteAsync(int id, CancellationToken cancellationToken)
    {
        var template = await db.ContractTemplates.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (template is null) return Result.Failure<bool>(NotFound);
        if (id == (await ContractTemplateLibrary.ActiveAsync(db, cancellationToken)).Id)
            return Result.Failure<bool>(ApplicationError.Conflict("CONTRACT_TEMPLATE.IN_USE", "Mẫu đang áp dụng nên chưa xóa được. Hãy áp dụng mẫu khác trước."));
        db.ContractTemplates.Remove(template);
        try { await db.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateConcurrencyException) { return Result.Failure<bool>(Changed); }
        return Result.Success(true);
    }

    private async Task<Result<ContractTemplateResponse>> SaveAsync(ContractTemplate template, UpdateContractTemplateRequest request, Guid actorId, CancellationToken cancellationToken)
    {
        Apply(template, request);
        template.Version = Guid.NewGuid();
        template.UpdatedAt = DateTimeOffset.UtcNow;
        template.UpdatedBy = actorId;
        try { await db.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateException ex) when (IsConflict(ex)) { return Result.Failure<ContractTemplateResponse>(Changed); }
        return Result.Success(Map(template));
    }

    private static bool IsConflict(DbUpdateException ex) =>
        ex is DbUpdateConcurrencyException || ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    public Result<byte[]> Preview(UpdateContractTemplateRequest request)
    {
        var error = Validate(request);
        if (error is not null) return Result.Failure<byte[]>(error);
        var template = new ContractTemplate(); Apply(template, request);
        var signedAt = DateTimeOffset.UtcNow;
        var contract = new ConsignmentContract
        {
            ContractNumber = "HD-MAU-001",
            CustomerNameSnapshot = "Khách hàng mẫu",
            CustomerPhoneSnapshot = "0900000000",
            SignedAt = signedAt,
            EndsAt = signedAt.AddDays(request.DefaultTermDays ?? 60),
            ExpiryHandling = Enum.Parse<ExpiryHandling>(request.DefaultExpiryHandling ?? "Return", true)
        };
        var brand = new Brand { Name = "Thương hiệu mẫu", DefaultCommissionRate = 20 };
        var product = new Product { Name = "Sản phẩm mẫu", Barcode = "MÃ SẢN PHẨM", Size = "M", ConditionPercentage = 90 };
        product.AssignConsignmentTerms(contract.Id, 250000, brand, 20);
        var products = new List<(Product Product, string Brand, string Category)> { (product, brand.Name, "Danh mục mẫu") };
        return Result.Success(ContractPdfRenderer.Render(contract, "Nhân viên mẫu", "Nhân viên", "0900000001", products, template.DefaultTerms, null, true, template));
    }

    private static ApplicationError? Validate(UpdateContractTemplateRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Title) || request.Title.Length > 200 || request.OrganizationName is null || request.OrganizationName.Length > 200 ||
        request.HeaderText is null || request.HeaderText.Length > 1000 || request.FooterText is null || request.FooterText.Length > 1000 ||
        request.DefaultTerms is null || request.DefaultTerms.Length > ContractTermsFormatter.MaxTemplateDefaultTermsLength ||
        request.DefaultTermDays is < 1 or > 60 ||
        !Enum.TryParse<ExpiryHandling>(request.DefaultExpiryHandling ?? "Return", true, out var expiryHandling) ||
        !Enum.IsDefined(expiryHandling))
            return ApplicationError.Validation("CONTRACT_TEMPLATE.INVALID", $"Vui lòng kiểm tra tiêu đề và độ dài nội dung mẫu (điều khoản mặc định tối đa {ContractTermsFormatter.MaxTemplateDefaultTermsLength} ký tự).");
        if (request.Name is { Length: > 100 } || request.Name is not null && string.IsNullOrWhiteSpace(request.Name))
            return ApplicationError.Validation("CONTRACT_TEMPLATE.INVALID", "Tên mẫu không được để trống và tối đa 100 ký tự.");
        if (request.Layout?.Validate() is string layoutError)
            return ApplicationError.Validation("CONTRACT_TEMPLATE.INVALID", layoutError);
        // Thử với một tỷ lệ bất kỳ: điều khoản ghi cứng tỷ lệ sẽ làm hỏng việc lập hợp đồng khi tỷ lệ thay đổi.
        if (!ContractTermsFormatter.BuildEffectiveTerms(request.DefaultTerms, 12.34m, isCustomApprovedTerms: false).IsSuccess)
            return ApplicationError.Validation("CONTRACT_TEMPLATE.INVALID", $"Chỗ nói về phí rút hàng sớm trong điều khoản phải ghi \"tỷ lệ phí rút sớm {ContractTermsFormatter.FeeRateToken}%\" để hệ thống điền tỷ lệ của từng hợp đồng.");
        return null;
    }

    private static void Apply(ContractTemplate entity, UpdateContractTemplateRequest request)
    {
        if (request.Name is not null) entity.Name = request.Name.Trim();
        if (request.Layout is not null) entity.LayoutJson = request.Layout.Trimmed().ToJson();
        entity.Title = request.Title.Trim(); entity.OrganizationName = request.OrganizationName.Trim();
        entity.HeaderText = request.HeaderText.Trim(); entity.FooterText = request.FooterText.Trim(); entity.DefaultTerms = request.DefaultTerms.Trim();
        entity.PdfBackground = null;
        var payload = new
        {
            fieldMappings = request.FieldMappings ?? [],
            defaultTermDays = request.DefaultTermDays ?? 60,
            defaultExpiryHandling = string.IsNullOrWhiteSpace(request.DefaultExpiryHandling) ? "Return" : request.DefaultExpiryHandling
        };
        entity.FieldMappingsJson = JsonSerializer.Serialize(payload);
    }

    private static ContractTemplateResponse Map(ContractTemplate x)
    {
        List<ContractPdfFieldMapping> mappings = [];
        int defaultTermDays = 60;
        string defaultExpiryHandling = "Return";

        if (!string.IsNullOrWhiteSpace(x.FieldMappingsJson))
        {
            try
            {
                var trimmed = x.FieldMappingsJson.Trim();
                if (trimmed.StartsWith('['))
                {
                    mappings = JsonSerializer.Deserialize<List<ContractPdfFieldMapping>>(trimmed) ?? [];
                }
                else if (trimmed.StartsWith('{'))
                {
                    using var doc = JsonDocument.Parse(trimmed);
                    var root = doc.RootElement;
                    if (root.TryGetProperty("fieldMappings", out var fm))
                        mappings = JsonSerializer.Deserialize<List<ContractPdfFieldMapping>>(fm.GetRawText()) ?? [];
                    if (root.TryGetProperty("defaultTermDays", out var td) && td.TryGetInt32(out var tdv))
                        defaultTermDays = tdv;
                    if (root.TryGetProperty("defaultExpiryHandling", out var eh))
                        defaultExpiryHandling = eh.GetString() ?? "Return";
                }
            }
            catch { }
        }

        return new(
            x.Title,
            x.OrganizationName,
            x.HeaderText,
            x.FooterText,
            x.DefaultTerms,
            x.Version,
            x.UpdatedAt,
            x.PdfBackground is null ? null : Convert.ToBase64String(x.PdfBackground),
            mappings,
            defaultTermDays,
            defaultExpiryHandling,
            x.Id,
            x.Name,
            x.IsActive,
            ContractTemplateLibrary.Layout(x)
        );
    }
}
