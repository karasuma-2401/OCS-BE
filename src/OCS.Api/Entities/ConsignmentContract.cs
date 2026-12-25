using OCS.Api.Entities;
using OCS.Api.Consts;

namespace OCS.Api.Entities;

public sealed class ConsignmentContract : BaseEntity
{
    public string ContractNumber { get; set; } = string.Empty;
    public decimal? EarlyWithdrawalFeeRate { get; set; }

    public Guid? CustomerId { get; set; }

    public string? CustomerNameSnapshot { get; set; }
    public string? CustomerPhoneSnapshot { get; set; }
    public string? CustomerEmailSnapshot { get; set; }
    public string? CustomerIdentitySnapshot { get; set; }
    public string? CustomerAddressSnapshot { get; set; }
    public string? BankCodeSnapshot { get; set; }
    public string? BankAccountNumberSnapshot { get; set; }
    public string? BankAccountHolderSnapshot { get; set; }

    public string? TermsSnapshot { get; set; }
    public string? TemplateTitleSnapshot { get; set; }
    public string? OrganizationNameSnapshot { get; set; }
    public string? HeaderTextSnapshot { get; set; }
    public string? FooterTextSnapshot { get; set; }
    /// <summary>Cách trình bày lúc ký; hợp đồng cũ chưa có thì dùng thể thức chuẩn.</summary>
    public string? TemplateLayoutSnapshot { get; set; }
    /// <summary>Tài liệu lúc ký, thông tin cửa hàng đã điền sẵn; hợp đồng cũ để trống.</summary>
    public string? TemplateContentSnapshot { get; set; }

    public string? EmployeeNameSnapshot { get; set; }
    public string? EmployeeTitleSnapshot { get; set; }
    public string? EmployeePhoneSnapshot { get; set; }

    public Guid? AppointmentId { get; set; }

    public Guid CreatedByEmployeeId { get; set; }

    public DateTimeOffset SignedAt { get; set; }

    public DateTimeOffset EndsAt { get; set; }

    public ExpiryHandling ExpiryHandling { get; set; }

    public ConsignmentContractStatus Status { get; set; } = ConsignmentContractStatus.Active;

    public int ActualItemCount { get; set; }

    public CustomerProfile? Customer { get; set; }

    public Appointment? Appointment { get; set; }

    public EmployeeProfile CreatedByEmployee { get; set; } = null!;

    public ICollection<Product> Products { get; set; } = new List<Product>();

    public ICollection<Payout> Payouts { get; set; } = new List<Payout>();

    public int GetTermDays() => (EndsAt.Date - SignedAt.Date).Days;

    public bool IsWithinTerm(DateTimeOffset occurredAt) =>
        occurredAt >= SignedAt && occurredAt <= EndsAt;
}
