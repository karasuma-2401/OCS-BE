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
    string ConsignmentExpiryHandling = "Return",
    int AppointmentSlotMaxCustomers = 5);

/// <summary>Giá trị điền sẵn khi lập hợp đồng ký gửi, dùng chung cho mọi mẫu.</summary>
public sealed record ContractDefaultsDto(int ConsignmentDurationDays, string ExpiryHandling);

public sealed record ReceptionDefaultsDto(
    int ConsignmentDurationDays,
    string ExpiryHandling,
    CommissionTierRatesDto CommissionTierRates);

public sealed record UpdateSystemConfigRequest(
    int ConsignmentDurationDays,
    CommissionTierRatesDto CommissionTierRates,
    decimal EarlyWithdrawalFeeRate,
    int PayoutAutoConfirmHours,
    string Version,
    string? ConsignmentExpiryHandling = null,
    int? AppointmentSlotMaxCustomers = null);
