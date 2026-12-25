namespace OCS.Api.Models.SystemConfig;

public sealed record CommissionTierRatesDto(
    decimal NoBrand,
    decimal LocalBrand,
    decimal Commercial,
    decimal Luxury);

public sealed record SystemConfigDto(
    int ConsignmentDurationDays,
    CommissionTierRatesDto CommissionTierRates,
    decimal EarlyWithdrawalFeeRate,
    int PayoutAutoConfirmHours,
    string Version,
    string ConsignmentExpiryHandling = "Return");

/// <summary>Giá trị điền sẵn khi lập hợp đồng ký gửi, dùng chung cho mọi mẫu.</summary>
public sealed record ContractDefaultsDto(int ConsignmentDurationDays, string ExpiryHandling, string Version);

public sealed record UpdateContractDefaultsRequest(int ConsignmentDurationDays, string? ExpiryHandling, string? Version);

public sealed record ReceptionDefaultsDto(
    int ConsignmentDurationDays,
    string ExpiryHandling,
    CommissionTierRatesDto CommissionTierRates);

public sealed record UpdateSystemConfigRequest(
    int ConsignmentDurationDays,
    CommissionTierRatesDto CommissionTierRates,
    decimal EarlyWithdrawalFeeRate,
    int PayoutAutoConfirmHours,
    string Version);
