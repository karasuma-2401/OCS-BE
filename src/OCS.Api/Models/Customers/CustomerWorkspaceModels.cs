namespace OCS.Api.Models.Customers;

public sealed record CustomerPage<T>(IReadOnlyList<T> Items, int TotalCount, int Page, int PageSize);
public sealed record CustomerListRow(Guid Id, string FullName, string PhoneNumber, string? Email, string Status,
    DateTimeOffset CreatedAt, int ContractCount, int ProductCount, int OnSaleCount, decimal PaidOut);
public sealed record CustomerDirectory(CustomerPage<CustomerListRow> Customers, int TotalCustomers, int ActiveCustomers, int ConsigningCustomers);
public sealed record CustomerMoney(decimal SalesRevenue, decimal Commission, decimal PendingPayout, decimal TransferredPayout,
    decimal CompletedPayout, decimal BuyoutPaid, decimal WithdrawalFees, decimal Compensation);
public sealed record CustomerOverview(Guid Id, string FullName, string PhoneNumber, string? Email, string Status,
    DateTimeOffset CreatedAt, DateTimeOffset? EmailVerifiedAt, string? IdentityNumber, string? Address,
    string? BankCode, string? BankAccountNumber, string? BankAccountHolderName,
    int ContractCount, int ProductCount, int OnSaleCount, int SoldCount, int BuyoutCount, CustomerMoney Money);
public sealed record CustomerHistoryRow(Guid Id, string Reference, string Title, string Status, DateTimeOffset At,
    decimal? Amount = null, int? ItemCount = null, string? Note = null, DateTimeOffset? EndAt = null);
