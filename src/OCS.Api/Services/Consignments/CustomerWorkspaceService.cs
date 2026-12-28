using Microsoft.EntityFrameworkCore;
using OCS.Api.Consts;
using OCS.Api.Context;
using OCS.Api.Entities;
using OCS.Api.Models.Customers;

namespace OCS.Api.Services;

public sealed class CustomerWorkspaceService(AppDbContext db)
{
    private IQueryable<Account> Customers => db.Accounts.AsNoTracking().Where(a => a.AccountType == AccountType.Customer);
    private IQueryable<Product> Products(Guid id) => db.Products.AsNoTracking().Where(p =>
        (p.ConsignmentContract != null && p.ConsignmentContract.CustomerId == id) || (p.Buyout != null && p.Buyout.CustomerId == id));

    public async Task<CustomerDirectory> ListAsync(string? query, AccountStatus? status, int page, int pageSize, CancellationToken ct, bool activeContract = false)
    {
        var customers = Customers;
        if (!string.IsNullOrWhiteSpace(query))
        {
            var search = query.Trim().ToUpperInvariant();
#pragma warning disable CA1304, CA1311, CA1862 // Both EF providers translate ToUpper().Contains() to SQL UPPER/LIKE.
            customers = customers.Where(a => a.FullName.ToUpper().Contains(search) || a.PhoneNumber.Contains(search) || (a.Email != null && a.Email.ToUpper().Contains(search)));
#pragma warning restore CA1304, CA1311, CA1862
        }
        if (status.HasValue) customers = customers.Where(a => a.Status == status);
        if (activeContract) customers = customers.Where(a => db.ConsignmentContracts.Any(c => c.CustomerId == a.Id && c.Status == ConsignmentContractStatus.Active));
        var count = await customers.CountAsync(ct);
        var items = await customers.OrderByDescending(a => a.CreatedAt).ThenBy(a => a.Id).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(a => new CustomerListRow(a.Id, a.FullName, a.PhoneNumber, a.Email, a.Status.ToString(), a.CreatedAt,
                db.ConsignmentContracts.Count(c => c.CustomerId == a.Id),
                db.Products.Count(p => (p.ConsignmentContract != null && p.ConsignmentContract.CustomerId == a.Id) || (p.Buyout != null && p.Buyout.CustomerId == a.Id)),
                db.Products.Count(p => p.ConsignmentContract != null && p.ConsignmentContract.CustomerId == a.Id && p.Status == ProductStatus.OnSale),
                db.Payouts.Where(p => p.ConsignmentContract.CustomerId == a.Id && (p.Status == PayoutStatus.Transferred || p.Status == PayoutStatus.Completed)).Sum(p => (decimal?)p.TotalAmount) ?? 0))
            .ToListAsync(ct);
        return new(new(items, count, page, pageSize), await Customers.CountAsync(ct),
            await Customers.CountAsync(a => a.Status == AccountStatus.Active, ct),
            await Customers.CountAsync(a => db.ConsignmentContracts.Any(c => c.CustomerId == a.Id && c.Status == ConsignmentContractStatus.Active), ct));
    }

    public async Task<CustomerOverview?> OverviewAsync(Guid id, CancellationToken ct)
    {
        var account = await Customers.Include(a => a.CustomerProfile).SingleOrDefaultAsync(a => a.Id == id, ct);
        if (account is null) return null;
        var products = Products(id);
        var payouts = db.Payouts.AsNoTracking().Where(p => p.ConsignmentContract.CustomerId == id);
        var sales = db.SaleInvoiceLines.Where(l => l.Product.ConsignmentContract != null && l.Product.ConsignmentContract.CustomerId == id && l.SaleInvoice.PaymentStatus == InvoicePaymentStatus.Paid);
        var revenue = await sales.SumAsync(l => (decimal?)l.SalePrice, ct) ?? 0;
        var commission = await sales.SumAsync(l => (decimal?)(l.SalePrice * (l.Product.AgreedCommissionRate ?? 0) / 100), ct) ?? 0;
        var pending = await payouts.Where(p => p.Status == PayoutStatus.Pending || p.Status == PayoutStatus.Approved).SumAsync(p => (decimal?)p.TotalAmount, ct) ?? 0;
        var transferred = await payouts.Where(p => p.Status == PayoutStatus.Transferred).SumAsync(p => (decimal?)p.TotalAmount, ct) ?? 0;
        var completed = await payouts.Where(p => p.Status == PayoutStatus.Completed).SumAsync(p => (decimal?)p.TotalAmount, ct) ?? 0;
        var buyout = await db.Buyouts.Where(b => b.CustomerId == id && b.PaidAt != null).SumAsync(b => (decimal?)b.TotalPurchasePrice, ct) ?? 0;
        var fees = await db.EarlyWithdrawals.Where(w => w.CustomerId == id && w.PaidAt != null).SumAsync(w => (decimal?)w.TotalPenaltyAmount, ct) ?? 0;
        var compensation = await db.PayoutDetails.Where(d => d.Payout.ConsignmentContract.CustomerId == id && d.Type == PayoutLineType.Compensation && (d.Payout.Status == PayoutStatus.Transferred || d.Payout.Status == PayoutStatus.Completed))
            .SumAsync(d => (decimal?)d.Amount, ct) ?? 0;
        var profile = account.CustomerProfile;
        return new(id, account.FullName, account.PhoneNumber, account.Email, account.Status.ToString(), account.CreatedAt,
            account.EmailVerifiedAt, account.IdentityNumber, profile?.Address, profile?.BankCode, profile?.BankAccountNumber, profile?.BankAccountHolderName,
            await db.ConsignmentContracts.CountAsync(c => c.CustomerId == id, ct), await products.CountAsync(ct),
            await products.CountAsync(p => p.SourceType == ProductSourceType.Consignment && p.Status == ProductStatus.OnSale, ct),
            await products.CountAsync(p => p.SourceType == ProductSourceType.Consignment && p.Status == ProductStatus.Sold, ct),
            await db.Buyouts.CountAsync(b => b.CustomerId == id, ct), new(revenue, commission, pending, transferred, completed, buyout, fees, compensation));
    }

    public async Task<CustomerPage<CustomerHistoryRow>?> HistoryAsync(Guid id, string kind, int page, int pageSize, CancellationToken ct)
    {
        if (!await Customers.AnyAsync(a => a.Id == id, ct)) return null;
        var rows = HistoryRows(id, kind);
        var total = await rows.CountAsync(ct);
        var items = await rows.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new(items, total, page, pageSize);
    }

    private IQueryable<CustomerHistoryRow> HistoryRows(Guid id, string kind) => kind switch
    {
        "contracts" => db.ConsignmentContracts.AsNoTracking().Where(c => c.CustomerId == id).OrderByDescending(c => c.SignedAt).ThenBy(c => c.Id).Select(c => new CustomerHistoryRow(c.Id, c.ContractNumber, "Hợp đồng ký gửi", c.Status.ToString(), c.SignedAt, null, c.Products.Count, null, c.EndsAt)),
        "products" => Products(id).OrderByDescending(p => p.CreatedAt).ThenBy(p => p.Id).Select(p => new CustomerHistoryRow(p.Id, p.Barcode, p.Name, p.Status.ToString(), p.CreatedAt, p.ListedPrice, null,
            p.SourceType == ProductSourceType.Consignment ? "Ký gửi · " + p.ConsignmentContract!.ContractNumber : "Thu mua · " + p.Buyout!.BuyoutNumber, null)),
        "payouts" => db.Payouts.AsNoTracking().Where(p => p.ConsignmentContract.CustomerId == id).OrderByDescending(p => p.CreatedAt).ThenBy(p => p.Id).Select(p => new CustomerHistoryRow(p.Id, p.PayoutNumber, p.ConsignmentContract.ContractNumber, p.Status.ToString(), p.CreatedAt, p.TotalAmount, p.Details.Count,
            p.DisputeReason, p.CompletedAt ?? p.TransferredAt)),
        "buyouts" => db.Buyouts.AsNoTracking().Where(b => b.CustomerId == id).OrderByDescending(b => b.CreatedAt).ThenBy(b => b.Id).Select(b => new CustomerHistoryRow(b.Id, b.BuyoutNumber, "Phiếu thu mua", b.PaidAt != null ? "Paid" : b.Status.ToString(), b.CreatedAt, b.TotalPurchasePrice, db.BuyoutProposalItems.Count(i => i.BuyoutId == b.Id), b.RejectionReason, b.PaidAt)),
#pragma warning disable CA1305 // EF Core translates parameterless ToString() on DateOnly/TimeOnly inside SQL projection.
        "appointments" => db.Appointments.AsNoTracking().Where(a => a.CustomerId == id).OrderByDescending(a => a.CreatedAt).ThenBy(a => a.Id).Select(a => new CustomerHistoryRow(a.Id, "", a.AppointmentDate.ToString() + " · " + a.TimeSlot.StartTime.ToString(), a.Status.ToString(), a.CreatedAt, null, a.EstimatedItemCount, a.Note, null)),
#pragma warning restore CA1305
        "withdrawals" => db.EarlyWithdrawals.AsNoTracking().Where(w => w.CustomerId == id).OrderByDescending(w => w.RequestedAt).ThenBy(w => w.Id).Select(w => new CustomerHistoryRow(w.Id, "", "Yêu cầu rút hàng sớm", w.Status, w.RequestedAt, w.TotalPenaltyAmount, w.Items.Count, w.Reason, w.HandedOverAt)),
        "incidents" => db.IncidentReports.AsNoTracking().Where(i => i.Product.ConsignmentContract != null && i.Product.ConsignmentContract.CustomerId == id).OrderByDescending(i => i.CreatedAt).ThenBy(i => i.Id).Select(i => new CustomerHistoryRow(i.Id, i.Product.Barcode, i.Product.Name, i.Status.ToString(), i.CreatedAt, i.CompensationAmount, null, i.Description, i.ApprovedAt)),
        "expiry" => db.ExpiryProcessingItems.AsNoTracking().Where(i => i.Product.ConsignmentContract != null && i.Product.ConsignmentContract.CustomerId == id).OrderByDescending(i => i.ExpiryProcessing.CreatedAt).ThenBy(i => i.ExpiryProcessingId).ThenBy(i => i.ProductId).Select(i => new CustomerHistoryRow(i.ExpiryProcessingId, i.Product.Barcode, i.Product.Name, i.HandledAt != null ? "Handled" : i.ExpiryProcessing.Status.ToString(), i.ExpiryProcessing.CreatedAt, null, null, i.Note ?? i.ExpiryProcessing.Note, i.HandledAt)),
        _ => throw new ArgumentException("Unknown history kind", nameof(kind))
    };
}
