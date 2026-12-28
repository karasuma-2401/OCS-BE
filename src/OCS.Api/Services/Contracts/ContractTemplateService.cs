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
    private static readonly ApplicationError FieldChanged = ApplicationError.Conflict("CONTRACT_FIELD.CHANGED", "Trường vừa được người khác sửa. Hãy tải lại danh sách trường.");
    private static readonly ApplicationError FieldNotFound = ApplicationError.NotFound("CONTRACT_FIELD.NOT_FOUND", "Không tìm thấy trường. Hãy tải lại danh sách trường.");

    public async Task<ContractTemplateResponse> GetAsync(CancellationToken cancellationToken) =>
        Map(await ContractTemplateLibrary.ActiveAsync(db, cancellationToken), await ContractTemplateLibrary.FieldsAsync(db, cancellationToken)) with { IsActive = true };

    public async Task<ContractTemplateResponse> GetForSigningAsync(CancellationToken cancellationToken)
    {
        var template = await ContractTemplateLibrary.ActiveAsync(db, cancellationToken);
        var fields = await ContractTemplateLibrary.FieldsAsync(db, cancellationToken);
        return Map(template, fields) with
        {
            IsActive = true,
            Version = ContractContent.SigningVersion(template, ContractContent.Of(template, fields), fields),
            Content = ContractTemplateLibrary.ForSigning(template, fields)
        };
    }

    public async Task<IReadOnlyList<ContractTemplateResponse>> ListAsync(CancellationToken cancellationToken)
    {
        var active = await GetAsync(cancellationToken);
        var fields = await ContractTemplateLibrary.FieldsAsync(db, cancellationToken);
        var saved = await db.ContractTemplates.AsNoTracking().OrderBy(x => x.Id).ToListAsync(cancellationToken);
        return saved.Count == 0 ? [active] : saved.Select(x => Map(x, fields) with { IsActive = x.Id == active.Id }).ToList();
    }

    /// <summary>Nội dung khởi đầu của mẫu mới; thông tin cửa hàng luôn là trường để sửa ở một chỗ.</summary>
    public async Task<ContractTemplateResponse> GetStandardAsync(CancellationToken cancellationToken)
    {
        var standard = ContractTemplateLibrary.Standard();
        var layout = ContractTemplateLibrary.Layout(standard);
        var fields = await ContractTemplateLibrary.FieldsAsync(db, cancellationToken);
        return Map(standard, [.. fields.Select(field => new ContractField
        {
            Key = field.Key,
            Value = field.Key switch
            {
                "store.name" => standard.OrganizationName,
                "store.address" => layout.OrganizationAddress,
                "store.phone" => layout.OrganizationPhone,
                "store.place" => layout.Place,
                _ => field.Value
            }
        })]);
    }

    public async Task<Result<ContractTemplateResponse>> CreateAsync(UpdateContractTemplateRequest request, Guid actorId, CancellationToken cancellationToken)
    {
        var fields = await ContractTemplateLibrary.FieldsAsync(db, cancellationToken);
        var isFirst = !await db.ContractTemplates.AnyAsync(cancellationToken);
        var error = Validate(request, fields, willApply: isFirst);
        if (error is not null) return Result.Failure<ContractTemplateResponse>(error);
        var template = new ContractTemplate { IsActive = isFirst };
        db.ContractTemplates.Add(template);
        return await SaveAsync(template, request, fields, actorId, cancellationToken);
    }

    public async Task<Result<ContractTemplateResponse>> UpdateAsync(UpdateContractTemplateRequest request, Guid actorId, CancellationToken cancellationToken, int? id = null)
    {
        var activeId = (await ContractTemplateLibrary.ActiveAsync(db, cancellationToken)).Id;
        var targetId = id ?? activeId;
        var fields = await ContractTemplateLibrary.FieldsAsync(db, cancellationToken);
        var error = Validate(request, fields, willApply: targetId == activeId);
        if (error is not null) return Result.Failure<ContractTemplateResponse>(error);
        var template = await db.ContractTemplates.SingleOrDefaultAsync(x => x.Id == targetId, cancellationToken);
        // Mã 0 là mẫu chuẩn chưa lưu; lần lưu đầu tiên tạo mẫu đang áp dụng.
        if (template is null && targetId != 0) return Result.Failure<ContractTemplateResponse>(NotFound);
        // Trang mẫu bản cũ không gửi tài liệu; không cho ghi đè mẫu đã soạn trên trang mới.
        if ((template?.Version ?? Guid.Empty) != request.Version || (template is null && await db.ContractTemplates.AnyAsync(cancellationToken)) ||
            (template?.ContentJson is not null && request.Content is null))
            return Result.Failure<ContractTemplateResponse>(Changed);
        if (template is null) { template = new ContractTemplate { IsActive = true }; db.ContractTemplates.Add(template); }
        return await SaveAsync(template, request, fields, actorId, cancellationToken);
    }

    public async Task<Result<ContractTemplateResponse>> ApplyAsync(int id, Guid version, CancellationToken cancellationToken)
    {
        var template = await db.ContractTemplates.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (template is null) return Result.Failure<ContractTemplateResponse>(NotFound);
        if (template.Version != version) return Result.Failure<ContractTemplateResponse>(Changed);
        var fields = await ContractTemplateLibrary.FieldsAsync(db, cancellationToken);
        if (template.IsActive) return Result.Success(Map(template, fields));
        if (Incomplete(ContractContent.Of(template, fields)) is ApplicationError incomplete) return Result.Failure<ContractTemplateResponse>(incomplete);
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
        return Result.Success(Map(template, fields));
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

    private async Task<Result<ContractTemplateResponse>> SaveAsync(ContractTemplate template, UpdateContractTemplateRequest request, IReadOnlyList<ContractField> fields, Guid actorId, CancellationToken cancellationToken)
    {
        Apply(template, request, fields);
        template.Version = Guid.NewGuid();
        template.UpdatedAt = DateTimeOffset.UtcNow;
        template.UpdatedBy = actorId;
        try { await db.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateException ex) when (IsConflict(ex)) { return Result.Failure<ContractTemplateResponse>(Changed); }
        return Result.Success(Map(template, fields));
    }

    private static bool IsConflict(DbUpdateException ex) =>
        ex is DbUpdateConcurrencyException || ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    public async Task<Result<byte[]>> PreviewAsync(UpdateContractTemplateRequest request, CancellationToken cancellationToken)
    {
        var fields = await ContractTemplateLibrary.FieldsAsync(db, cancellationToken);
        var error = Validate(request, fields, willApply: false);
        if (error is not null) return Result.Failure<byte[]>(error);
        var template = new ContractTemplate(); Apply(template, request, fields);
        var defaults = await SystemConfigService.ReadEffectiveAsync(db, cancellationToken);
        var signedAt = DateTimeOffset.UtcNow;
        var sample = await SampleValuesAsync(cancellationToken);
        var contract = new ConsignmentContract
        {
            ContractNumber = sample["contractNumber"],
            EarlyWithdrawalFeeRate = defaults.EarlyWithdrawalFeeRate,
            CustomerNameSnapshot = sample["customerName"],
            CustomerPhoneSnapshot = sample["customerPhone"],
            CustomerIdentitySnapshot = sample["customerIdentity"],
            CustomerAddressSnapshot = sample["customerAddress"],
            CustomerEmailSnapshot = sample["customerEmail"],
            BankAccountNumberSnapshot = sample["bankAccountNumber"],
            BankCodeSnapshot = sample["bankCode"],
            BankAccountHolderSnapshot = sample["bankAccountHolder"],
            SignedAt = signedAt,
            EndsAt = signedAt.AddDays(defaults.ConsignmentDurationDays),
            ExpiryHandling = Enum.Parse<ExpiryHandling>(defaults.ConsignmentExpiryHandling)
        };
        // Giữ khớp với SAMPLE_PRODUCTS trong contractDocument.ts ở frontend.
        (Product Product, string Brand, string Category) Sample(string name, string barcode, string size, string material, int condition, decimal price, string brandName, string category)
        {
            var product = new Product { Name = name, Barcode = barcode, Size = size, Material = material, ConditionPercentage = condition };
            product.AssignConsignmentTerms(contract.Id, price, new Brand { Name = brandName, DefaultCommissionRate = 20 }, 20);
            return (product, brandName, category);
        }
        var products = new List<(Product Product, string Brand, string Category)>
        {
            Sample("Áo khoác denim", "OCS-MAU-001", "M", "Denim", 90, 250000, "Levi's", "Áo khoác"),
            Sample("Đầm linen dáng suông", "OCS-MAU-002", "S", "Linen", 95, 320000, "Zara", "Đầm")
        };
        var content = ContractContent.Fill(ContractTemplateLibrary.ForSigning(template, fields), new Dictionary<string, string?> { [ContractFieldCatalog.Note] = sample[ContractFieldCatalog.Note] });
        template.ContentJson = ContractContent.ToJson(content);
        return Result.Success(ContractPdfRenderer.Render(contract, sample["employeeName"], sample["employeeTitle"], sample["employeePhone"], products, template.DefaultTerms, null, true, template));
    }

    private static ApplicationError Invalid(string message) => ApplicationError.Validation("CONTRACT_TEMPLATE.INVALID", message);

    private static ApplicationError? Incomplete(ContractNode document) => ContractContent.Missing(document) is { Count: > 0 } missing
        ? ApplicationError.Validation("CONTRACT_TEMPLATE.INCOMPLETE", $"Mẫu áp dụng cho hợp đồng còn thiếu: {string.Join(", ", missing)}.") : null;

    /// <param name="willApply">Mẫu đang (hoặc sẽ) áp dụng thì phải đủ các phần bắt buộc; mẫu nháp được lưu dở.</param>
    private static ApplicationError? Validate(UpdateContractTemplateRequest request, IReadOnlyList<ContractField> fields, bool willApply)
    {
        if (request.Name is { Length: > 100 } || request.Name is not null && string.IsNullOrWhiteSpace(request.Name))
            return Invalid("Tên mẫu không được để trống và tối đa 100 ký tự.");
        if (request.Layout?.Validate() is string layoutError) return Invalid(layoutError);
        if (request.Content is not null)
            return ContractContent.Validate(request.Content, fields) is string contentError ? Invalid(contentError) : willApply ? Incomplete(request.Content) : null;
        if (string.IsNullOrWhiteSpace(request.Title) || request.Title.Length > 200 || request.OrganizationName is null || request.OrganizationName.Length > 200 ||
        request.HeaderText is null || request.HeaderText.Length > 1000 || request.FooterText is null || request.FooterText.Length > 1000 ||
        request.DefaultTerms is null || request.DefaultTerms.Length > ContractTermsFormatter.MaxTemplateDefaultTermsLength)
            return ApplicationError.Validation("CONTRACT_TEMPLATE.INVALID", $"Vui lòng kiểm tra tiêu đề và độ dài nội dung mẫu (điều khoản mặc định tối đa {ContractTermsFormatter.MaxTemplateDefaultTermsLength} ký tự).");
        // Thử với một tỷ lệ bất kỳ: điều khoản ghi cứng tỷ lệ sẽ làm hỏng việc lập hợp đồng khi tỷ lệ thay đổi.
        if (!ContractTermsFormatter.BuildEffectiveTerms(request.DefaultTerms, 12.34m).IsSuccess)
            return ApplicationError.Validation("CONTRACT_TEMPLATE.INVALID", $"Chỗ nói về phí rút hàng sớm trong điều khoản phải ghi \"tỷ lệ phí rút sớm {ContractTermsFormatter.FeeRateToken}%\" để hệ thống điền tỷ lệ của từng hợp đồng.");
        return null;
    }

    private static void Apply(ContractTemplate entity, UpdateContractTemplateRequest request, IReadOnlyList<ContractField> fields)
    {
        if (request.Name is not null) entity.Name = request.Name.Trim();
        if (request.Layout is not null) entity.LayoutJson = request.Layout.Trimmed().ToJson();
        if (request.Content is ContractNode content)
        {
            entity.ContentJson = ContractContent.ToJson(content);
            var title = ContractContent.Title(content);
            entity.Title = title.Length switch { 0 => entity.Title, > 200 => title[..200], _ => title };
            entity.OrganizationName = fields.FirstOrDefault(field => field.Key == "store.name")?.Value ?? request.OrganizationName.Trim();
            // Lời dẫn và đoạn kết đã nằm trong tài liệu.
            entity.HeaderText = entity.FooterText = "";
            entity.DefaultTerms = ContractContent.TermsText(content, _ => null);
        }
        else
        {
            entity.Title = request.Title.Trim(); entity.OrganizationName = request.OrganizationName.Trim();
            entity.HeaderText = request.HeaderText.Trim(); entity.FooterText = request.FooterText.Trim(); entity.DefaultTerms = request.DefaultTerms.Trim();
        }
        entity.PdfBackground = null;
        entity.FieldMappingsJson = JsonSerializer.Serialize(new { fieldMappings = request.FieldMappings ?? [] });
    }

    // ---------- Trường của cửa hàng ----------

    public async Task<IReadOnlyList<ContractFieldResponse>> ListFieldsAsync(CancellationToken cancellationToken)
    {
        var samples = await SampleValuesAsync(cancellationToken);
        return [.. ContractFieldCatalog.System.Select(field => field with { Sample = samples.GetValueOrDefault(field.Key) }),
            .. (await ContractTemplateLibrary.FieldsAsync(db, cancellationToken)).Select(Map)];
    }

    private async Task<Dictionary<string, string>> SampleValuesAsync(CancellationToken cancellationToken)
    {
        var samples = new Dictionary<string, string>(ContractFieldCatalog.Samples, StringComparer.Ordinal);
        foreach (var saved in await db.ContractSampleValues.AsNoTracking().ToListAsync(cancellationToken))
            if (samples.ContainsKey(saved.Key)) samples[saved.Key] = saved.Value;
        return samples;
    }

    public async Task<Result<IReadOnlyList<ContractFieldResponse>>> SaveSampleValuesAsync(SaveContractSampleValuesRequest request, CancellationToken cancellationToken)
    {
        var values = (request.Values ?? new Dictionary<string, string?>()).ToDictionary(item => item.Key, item => OneLine(item.Value), StringComparer.Ordinal);
        if (values.Count == 0 || values.Any(item => !ContractFieldCatalog.Samples.ContainsKey(item.Key) || item.Value.Length > 500))
            return Result.Failure<IReadOnlyList<ContractFieldResponse>>(ApplicationError.Validation("CONTRACT_FIELD.INVALID", "Dữ liệu mẫu chỉ nhập được cho trường tự động và tối đa 500 ký tự."));
        var saved = await db.ContractSampleValues.ToDictionaryAsync(x => x.Key, cancellationToken);
        foreach (var (key, value) in values)
        {
            if (saved.TryGetValue(key, out var current)) current.Value = value;
            else db.ContractSampleValues.Add(new ContractSampleValue { Key = key, Value = value });
        }
        try { await db.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateException ex) when (IsConflict(ex)) { return Result.Failure<IReadOnlyList<ContractFieldResponse>>(FieldChanged); }
        return Result.Success(await ListFieldsAsync(cancellationToken));
    }

    private static string OneLine(string? text) => string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    public async Task<Result<ContractFieldResponse>> SaveFieldAsync(int? id, SaveContractFieldRequest request, Guid actorId, CancellationToken cancellationToken)
    {
        var label = OneLine(request.Label);
        var value = OneLine(request.Value);
        if (label.Length is 0 or > 60 || label.IndexOfAny(['[', ']']) >= 0 || value.Length > 500)
            return Result.Failure<ContractFieldResponse>(ApplicationError.Validation("CONTRACT_FIELD.INVALID", "Tên trường từ 1 đến 60 ký tự, không có dấu ngoặc vuông; nội dung tối đa 500 ký tự."));
        var others = await db.ContractFields.AsNoTracking().Where(x => x.Id != id).Select(x => x.Label).ToListAsync(cancellationToken);
        if (others.Concat(ContractFieldCatalog.System.Select(x => x.Label)).Contains(label, StringComparer.CurrentCultureIgnoreCase))
            return Result.Failure<ContractFieldResponse>(ApplicationError.Conflict("CONTRACT_FIELD.EXISTS", $"Đã có trường tên \"{label}\". Hãy đặt tên khác."));
        ContractField? field;
        if (id is null) { field = new ContractField { Key = $"custom.{Guid.NewGuid():N}" }; db.ContractFields.Add(field); }
        else
        {
            field = await db.ContractFields.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
            if (field is null) return Result.Failure<ContractFieldResponse>(FieldNotFound);
            if (field.Version != request.Version) return Result.Failure<ContractFieldResponse>(FieldChanged);
        }
        field.Label = label;
        field.Value = value;
        field.Version = Guid.NewGuid();
        field.UpdatedBy = actorId;
        field.UpdatedAt = DateTimeOffset.UtcNow;
        try { await db.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateException ex) when (IsConflict(ex)) { return Result.Failure<ContractFieldResponse>(FieldChanged); }
        return Result.Success(Map(field));
    }

    public async Task<Result<bool>> DeleteFieldAsync(int id, CancellationToken cancellationToken)
    {
        var field = await db.ContractFields.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (field is null) return Result.Failure<bool>(FieldNotFound);
        var used = (await db.ContractTemplates.AsNoTracking().Where(x => x.ContentJson != null).ToListAsync(cancellationToken))
            .Where(x => ContractContent.Parse(x.ContentJson)?.All().Any(node => node.Type == "field" && node.Str("key") == field.Key) == true).Select(x => x.Name).ToList();
        if (used.Count > 0)
            return Result.Failure<bool>(ApplicationError.Conflict("CONTRACT_FIELD.IN_USE", $"Trường đang dùng trong mẫu {string.Join(", ", used)}. Hãy gỡ trường khỏi mẫu trước khi xóa."));
        db.ContractFields.Remove(field);
        try { await db.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateConcurrencyException) { return Result.Failure<bool>(FieldChanged); }
        return Result.Success(true);
    }

    private static ContractFieldResponse Map(ContractField x) => new(x.Key, x.Label, ContractFieldCatalog.StoreGroup, x.Value, x.Id, x.Version);

    private static ContractTemplateResponse Map(ContractTemplate x, IReadOnlyList<ContractField> fields)
    {
        List<ContractPdfFieldMapping> mappings = [];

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
            x.Id,
            x.Name,
            x.IsActive,
            ContractTemplateLibrary.Layout(x),
            ContractContent.Of(x, fields)
        );
    }
}
