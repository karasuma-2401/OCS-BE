using Microsoft.EntityFrameworkCore;
using OCS.Api.Common;
using OCS.Api.Consts;
using OCS.Api.Entities;
using OCS.Api.Models.Contracts;

namespace OCS.Api.Services;

public sealed partial class ContractService
{
    public Task<Result<ContractDetailDto>> GetDetailAsync(Guid id, CancellationToken cancellationToken) =>
        GetDetailAsync(id.ToString(), cancellationToken);

    public async Task<Result<ContractDetailDto>> GetDetailAsync(string idOrNumber, CancellationToken cancellationToken)
    {
        var parsedGuid = Guid.TryParse(idOrNumber, out var parsed) ? parsed : Guid.Empty;
        var contract = await db.ConsignmentContracts
            .Include(x => x.Customer).ThenInclude(x => x!.Account)
            .Include(x => x.Appointment).ThenInclude(x => x!.Customer).ThenInclude(x => x!.Account)
            .Include(x => x.Products).ThenInclude(x => x.Brand)
            .Include(x => x.Products).ThenInclude(x => x.Category)
            .Include(x => x.CreatedByEmployee).ThenInclude(x => x.Account)
            .AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == parsedGuid || x.ContractNumber == idOrNumber, cancellationToken);

        if (contract is null)
            return Result.Failure<ContractDetailDto>(ApplicationError.NotFound("CONTRACT.NOT_FOUND", "Không tìm thấy hợp đồng."));

        Account? directCustomerAccount = null;
        CustomerProfile? directCustomerProfile = null;
        if (contract.CustomerId.HasValue)
        {
            directCustomerAccount = contract.Customer?.Account ?? await db.Accounts.AsNoTracking().SingleOrDefaultAsync(a => a.Id == contract.CustomerId.Value, cancellationToken);
            directCustomerProfile = contract.Customer ?? await db.CustomerProfiles.AsNoTracking().SingleOrDefaultAsync(cp => cp.Id == contract.CustomerId.Value, cancellationToken);
        }

        Account? directEmployeeAccount = null;
        EmployeeProfile? directEmployeeProfile = null;
        if (contract.CreatedByEmployeeId != Guid.Empty)
        {
            directEmployeeAccount = contract.CreatedByEmployee?.Account ?? await db.Accounts.AsNoTracking().SingleOrDefaultAsync(a => a.Id == contract.CreatedByEmployeeId, cancellationToken);
            directEmployeeProfile = contract.CreatedByEmployee ?? await db.EmployeeProfiles.AsNoTracking().SingleOrDefaultAsync(ep => ep.Id == contract.CreatedByEmployeeId, cancellationToken);
        }

        var document = await db.ContractDocuments.AsNoTracking().SingleOrDefaultAsync(x => x.ContractId == contract.Id, cancellationToken);
        var template = ContractTemplateLibrary.FromContract(contract, document);

        static string? DataUrl(byte[]? image, string? type) =>
            image is { Length: > 0 } ? $"data:{(string.IsNullOrWhiteSpace(type) ? "image/png" : type)};base64,{Convert.ToBase64String(image)}" : null;
        var sigDataUrl = DataUrl(document?.SignatureContent, document?.SignatureContentType);
        var employeeSignature = DataUrl(document?.EmployeeSignatureContent, document?.EmployeeSignatureContentType);

        string? snapCustName = null;
        string? snapCustPhone = null;

        if (document?.Content is { Length: > 0 } content && content[0] == (byte)'{')
        {
            try
            {
                using var jsonDoc = System.Text.Json.JsonDocument.Parse(content);
                var root = jsonDoc.RootElement;
                if (root.TryGetProperty("customerName", out var p5) || root.TryGetProperty("CustomerName", out p5))
                    snapCustName = p5.GetString();
                if (root.TryGetProperty("customerPhone", out var p6) || root.TryGetProperty("CustomerPhone", out p6))
                    snapCustPhone = p6.GetString();
            }
            catch (System.Text.Json.JsonException) { }
        }

        var products = contract.Products
            .Where(x => x.ApprovalStatus != Consts.ProductApprovalStatus.Rejected)
            .OrderBy(x => x.CreatedAt)
            .Select(x => new ContractDetailProductDto(
                x.Id,
                x.Name,
                x.Barcode,
                x.Size,
                x.ConditionPercentage,
                x.ListedPrice,
                x.AgreedCommissionRate,
                x.Brand?.Name ?? "",
                x.Category?.Name ?? "",
                x.Material,
                x.Description
            )).ToList();

        if (products.Count == 0 && document?.Content is { Length: > 0 } cnt && cnt[0] == (byte)'{')
        {
            try
            {
                using var jsonDoc = System.Text.Json.JsonDocument.Parse(cnt);
                var root = jsonDoc.RootElement;
                if ((root.TryGetProperty("products", out var pArr) || root.TryGetProperty("Products", out pArr)) &&
                    pArr.ValueKind == System.Text.Json.JsonValueKind.Array)
                {
                    foreach (var item in pArr.EnumerateArray())
                    {
                        var pId = (item.TryGetProperty("id", out var idElem) || item.TryGetProperty("Id", out idElem)) && Guid.TryParse(idElem.GetString(), out var gid) ? gid : Guid.Empty;
                        var pName = (item.TryGetProperty("name", out var nElem) || item.TryGetProperty("Name", out nElem)) ? nElem.GetString() ?? "" : "";
                        var pBarcode = (item.TryGetProperty("barcode", out var bElem) || item.TryGetProperty("Barcode", out bElem)) ? bElem.GetString() ?? "" : "";
                        var pSize = (item.TryGetProperty("size", out var sElem) || item.TryGetProperty("Size", out sElem)) ? sElem.GetString() ?? "" : "";
                        var pCond = (item.TryGetProperty("conditionPercentage", out var cpElem) || item.TryGetProperty("ConditionPercentage", out cpElem)) && cpElem.TryGetInt32(out var cp) ? cp : 100;
                        var pPrice = (item.TryGetProperty("listedPrice", out var lpElem) || item.TryGetProperty("ListedPrice", out lpElem)) && lpElem.TryGetDecimal(out var lp) ? lp : 0m;
                        decimal? pComm = (item.TryGetProperty("commissionRate", out var crElem) || item.TryGetProperty("CommissionRate", out crElem)) && crElem.TryGetDecimal(out var cr) ? cr : null;
                        var pBrand = (item.TryGetProperty("brand", out var brElem) || item.TryGetProperty("Brand", out brElem) || item.TryGetProperty("brandName", out brElem)) ? brElem.GetString() ?? "" : "";
                        var pCat = (item.TryGetProperty("category", out var ctElem) || item.TryGetProperty("Category", out ctElem) || item.TryGetProperty("categoryName", out ctElem)) ? ctElem.GetString() ?? "" : "";

                        products.Add(new ContractDetailProductDto(
                            pId, pName, pBarcode, pSize, pCond, pPrice, pComm, pBrand, pCat
                        ));
                    }
                }
            }
            catch (System.Text.Json.JsonException) { }
        }

        var customerName = !string.IsNullOrWhiteSpace(contract.CustomerNameSnapshot)
            ? contract.CustomerNameSnapshot
            : (!string.IsNullOrWhiteSpace(directCustomerAccount?.FullName)
                ? directCustomerAccount!.FullName
                : (!string.IsNullOrWhiteSpace(contract.Customer?.Account?.FullName)
                    ? contract.Customer!.Account.FullName
                    : (!string.IsNullOrWhiteSpace(contract.Appointment?.Customer?.Account?.FullName)
                        ? contract.Appointment!.Customer!.Account.FullName
                        : (!string.IsNullOrWhiteSpace(snapCustName) ? snapCustName : "Khách hàng"))));

        var customerPhone = !string.IsNullOrWhiteSpace(contract.CustomerPhoneSnapshot)
            ? contract.CustomerPhoneSnapshot
            : (!string.IsNullOrWhiteSpace(directCustomerAccount?.PhoneNumber)
                ? directCustomerAccount!.PhoneNumber
                : (!string.IsNullOrWhiteSpace(contract.Customer?.Account?.PhoneNumber)
                    ? contract.Customer!.Account.PhoneNumber
                    : (!string.IsNullOrWhiteSpace(contract.Appointment?.Customer?.Account?.PhoneNumber)
                        ? contract.Appointment!.Customer!.Account.PhoneNumber
                        : (!string.IsNullOrWhiteSpace(snapCustPhone) ? snapCustPhone : ""))));

        var customerEmail = !string.IsNullOrWhiteSpace(contract.CustomerEmailSnapshot)
            ? contract.CustomerEmailSnapshot
            : (directCustomerAccount?.Email ?? contract.Customer?.Account?.Email ?? contract.Appointment?.Customer?.Account?.Email);

        var customerIdentity = !string.IsNullOrWhiteSpace(contract.CustomerIdentitySnapshot)
            ? contract.CustomerIdentitySnapshot
            : (directCustomerAccount?.IdentityNumber ?? contract.Customer?.Account?.IdentityNumber ?? contract.Appointment?.Customer?.Account?.IdentityNumber);

        var customerAddress = !string.IsNullOrWhiteSpace(contract.CustomerAddressSnapshot)
            ? contract.CustomerAddressSnapshot
            : (directCustomerProfile?.Address ?? contract.Customer?.Address ?? contract.Appointment?.Customer?.Address);

        var bankCode = !string.IsNullOrWhiteSpace(contract.BankCodeSnapshot)
            ? contract.BankCodeSnapshot
            : (directCustomerProfile?.BankCode ?? contract.Customer?.BankCode ?? contract.Appointment?.Customer?.BankCode);

        var bankAccountNumber = !string.IsNullOrWhiteSpace(contract.BankAccountNumberSnapshot)
            ? contract.BankAccountNumberSnapshot
            : (directCustomerProfile?.BankAccountNumber ?? contract.Customer?.BankAccountNumber ?? contract.Appointment?.Customer?.BankAccountNumber);

        var bankAccountHolderName = !string.IsNullOrWhiteSpace(contract.BankAccountHolderSnapshot)
            ? contract.BankAccountHolderSnapshot
            : (directCustomerProfile?.BankAccountHolderName ?? contract.Customer?.BankAccountHolderName ?? contract.Appointment?.Customer?.BankAccountHolderName);

        var employeeName = !string.IsNullOrWhiteSpace(contract.EmployeeNameSnapshot)
            ? contract.EmployeeNameSnapshot
            : (!string.IsNullOrWhiteSpace(directEmployeeAccount?.FullName)
                ? directEmployeeAccount!.FullName
                : (!string.IsNullOrWhiteSpace(contract.CreatedByEmployee?.Account?.FullName)
                    ? contract.CreatedByEmployee.Account.FullName
                    : "Nhân viên tiếp nhận"));

        var employeeTitle = !string.IsNullOrWhiteSpace(contract.EmployeeTitleSnapshot)
            ? contract.EmployeeTitleSnapshot
            : (directEmployeeProfile?.JobTitle ?? contract.CreatedByEmployee?.JobTitle);

        var employeePhone = !string.IsNullOrWhiteSpace(contract.EmployeePhoneSnapshot)
            ? contract.EmployeePhoneSnapshot
            : (directEmployeeAccount?.PhoneNumber ?? contract.CreatedByEmployee?.Account?.PhoneNumber);

        var detail = new ContractDetailDto(
            contract.Id,
            contract.ContractNumber,
            contract.SignedAt,
            contract.EndsAt,
            contract.ExpiryHandling.ToString(),
            contract.Status.ToString(),
            customerName,
            customerPhone,
            customerEmail,
            customerIdentity,
            customerAddress,
            bankCode,
            bankAccountNumber,
            bankAccountHolderName,
            employeeName,
            employeeTitle,
            employeePhone,
            template.DefaultTerms,
            sigDataUrl,
            products,
            template.Title,
            template.OrganizationName,
            template.HeaderText,
            template.FooterText,
            contract.EarlyWithdrawalFeeRate,
            ContractLayout.Parse(template.LayoutJson),
            ContractTemplateLibrary.Document(template),
            employeeSignature
        );

        return Result.Success(detail);
    }

    public Task<byte[]?> GetPdfAsync(Guid id, CancellationToken cancellationToken) => RenderPdfAsync(id, true, cancellationToken);

    public Task<byte[]?> GetCustomerPreviewPdfAsync(Guid id, CancellationToken cancellationToken) => RenderPdfAsync(id, false, cancellationToken);

    private async Task<byte[]?> RenderPdfAsync(Guid id, bool persist, CancellationToken cancellationToken)
    {
        var existing = await db.ContractDocuments.SingleOrDefaultAsync(x => x.ContractId == id, cancellationToken);
        if (existing?.Content is { Length: > 0 } bytes && (bytes.AsSpan().StartsWith("%PDF"u8) || bytes.AsSpan().StartsWith("PK"u8)))
            return bytes;

        var contract = await db.ConsignmentContracts
            .Include(x => x.Customer).ThenInclude(x => x!.Account)
            .Include(x => x.Products).ThenInclude(x => x.Brand)
            .Include(x => x.Products).ThenInclude(x => x.Category)
            .Include(x => x.CreatedByEmployee).ThenInclude(x => x.Account)
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

        if (contract is null) return null;

        var template = ContractTemplateLibrary.FromContract(contract, existing);
        var pdfProducts = contract.Products
            .Where(x => x.ApprovalStatus != Consts.ProductApprovalStatus.Rejected)
            .OrderBy(x => x.CreatedAt)
            .Select(x => (x, x.Brand?.Name ?? "", x.Category?.Name ?? "")).ToList();

        var employeeAccount = contract.CreatedByEmployee?.Account;
        var terms = string.IsNullOrWhiteSpace(template.DefaultTerms) ? null : template.DefaultTerms;
        var signatureBytes = existing?.SignatureContent;

        var pdf = ContractPdfRenderer.Render(
            contract,
            employeeAccount?.FullName ?? "",
            contract.CreatedByEmployee?.JobTitle ?? "",
            employeeAccount?.PhoneNumber ?? "",
            pdfProducts,
            terms,
            signatureBytes,
            preview: !persist,
            template: template,
            employeeSignature: existing?.EmployeeSignatureContent);

        if (!persist) return pdf;

        if (existing is not null)
        {
            existing.Content = pdf;
        }
        else
        {
            db.ContractDocuments.Add(new ContractDocument
            {
                ContractId = contract.Id,
                Content = pdf,
                Terms = terms,
                TemplateVersion = template.Version.ToString("N"),
                SignatureContent = signatureBytes,
                SignatureContentType = "image/png"
            });
        }
        await db.SaveChangesAsync(cancellationToken);
        return pdf;
    }

    public async Task<IReadOnlyList<ContractListItem>> ListAsync(
        int page,
        string? query = null,
        string? status = null,
        DateTimeOffset? fromDate = null,
        DateTimeOffset? toDate = null,
        CancellationToken cancellationToken = default)
    {
        var q = db.ConsignmentContracts.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query))
        {
            var trimmed = query.Trim().ToUpperInvariant();
#pragma warning disable CA1304, CA1311, CA1862 // EF Core dich ToUpper sang SQL.
            q = q.Where(x => x.ContractNumber.ToUpper().Contains(trimmed) ||
                             (x.CustomerNameSnapshot != null && x.CustomerNameSnapshot.ToUpper().Contains(trimmed)) ||
                             (x.CustomerPhoneSnapshot != null && x.CustomerPhoneSnapshot.Contains(trimmed)) ||
                             (x.Customer != null && x.Customer.Account != null && x.Customer.Account.FullName.ToUpper().Contains(trimmed)) ||
                             (x.Customer != null && x.Customer.Account != null && x.Customer.Account.PhoneNumber.Contains(trimmed)) ||
                             (x.Appointment != null && x.Appointment.Customer != null && x.Appointment.Customer.Account != null && x.Appointment.Customer.Account.FullName.ToUpper().Contains(trimmed)) ||
                             (x.Appointment != null && x.Appointment.Customer != null && x.Appointment.Customer.Account != null && x.Appointment.Customer.Account.PhoneNumber.Contains(trimmed)));
#pragma warning restore CA1304, CA1311, CA1862
        }
        if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse<ConsignmentContractStatus>(status, true, out var parsedStatus))
        {
            q = q.Where(x => x.Status == parsedStatus);
        }
        if (fromDate.HasValue)
        {
            var from = fromDate.Value.ToUniversalTime();
            q = q.Where(x => x.SignedAt >= from);
        }
        if (toDate.HasValue)
        {
            var to = toDate.Value.ToUniversalTime();
            q = q.Where(x => x.SignedAt <= to);
        }

        var items = await q.OrderByDescending(x => x.SignedAt).ThenBy(x => x.Id)
            .Skip((Math.Clamp(page, 1, 10000) - 1) * 20).Take(20)
            .Select(x => new
            {
                x.Id,
                x.ContractNumber,
                x.CustomerNameSnapshot,
                x.CustomerId,
                x.SignedAt,
                Status = x.Status.ToString()
            })
            .ToListAsync(cancellationToken);

        var missingCustomerIds = items
            .Where(x => string.IsNullOrWhiteSpace(x.CustomerNameSnapshot) && x.CustomerId.HasValue)
            .Select(x => x.CustomerId!.Value)
            .Distinct()
            .ToList();

        var customerNameMap = missingCustomerIds.Count > 0
            ? await db.Accounts.AsNoTracking()
                .Where(a => missingCustomerIds.Contains(a.Id))
                .ToDictionaryAsync(a => a.Id, a => a.FullName, cancellationToken)
            : new Dictionary<Guid, string>();

        return items.Select(x => new ContractListItem(
            x.Id,
            x.ContractNumber,
            !string.IsNullOrWhiteSpace(x.CustomerNameSnapshot)
                ? x.CustomerNameSnapshot
                : (x.CustomerId.HasValue && customerNameMap.TryGetValue(x.CustomerId.Value, out var name) && !string.IsNullOrWhiteSpace(name)
                    ? name
                    : "Khách hàng"),
            x.SignedAt,
            true,
            x.Status
        )).ToList();
    }
}
