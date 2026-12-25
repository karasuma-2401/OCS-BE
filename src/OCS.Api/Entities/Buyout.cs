using OCS.Api.Entities;
using OCS.Api.Consts;

namespace OCS.Api.Entities;

/// <summary>
/// Phiếu mua đứt từ khách ký gửi
/// </summary>
public sealed class Buyout : BaseEntity
{
    public string BuyoutNumber { get; set; } = string.Empty;

    public Guid CustomerId { get; set; }

    public Guid CreatedByEmployeeId { get; set; }

    public Guid? ApprovedByEmployeeId { get; set; }

    public decimal TotalPurchasePrice { get; set; }
    public byte[]? SignatureContent { get; set; }
    public string? SignatureContentType { get; set; }
    public byte[]? EmployeeSignatureContent { get; set; }
    public string? EmployeeSignatureContentType { get; set; }

    public Guid Version { get; set; } = Guid.NewGuid();
    public DateTimeOffset? PaidAt { get; set; }
    public Guid? PaidByEmployeeId { get; set; }
    public string? RejectionReason { get; set; }
    public bool IsAutoApproved { get; set; }
    public string? ApprovalDecisionReason { get; set; }
    public decimal? AppliedApprovalThreshold { get; set; }
    public Guid? ApprovalConfigurationVersion { get; set; }
    public DateTimeOffset? ApprovalDecidedAt { get; set; }

    public BuyoutStatus Status { get; set; }
        = BuyoutStatus.Pending;

    public CustomerProfile Customer { get; set; } = null!;

    public EmployeeProfile CreatedByEmployee { get; set; } = null!;

    public EmployeeProfile? ApprovedByEmployee { get; set; }

    public ICollection<Product> Products { get; set; }
        = new List<Product>();
}
