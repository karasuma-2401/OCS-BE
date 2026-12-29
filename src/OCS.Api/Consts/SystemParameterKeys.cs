namespace OCS.Api.Consts;

public static class SystemParameterKeys
{
    public const string PayoutAutoConfirmHours = "payout.auto_confirm_hours";
    public const int DefaultAutoConfirmHours = 48;
    public const int MinAutoConfirmHours = 1;
    public const int MaxAutoConfirmHours = 720;

    public const string ConsignmentDurationDays = "consignment.default_duration_days";
    public const int DefaultConsignmentDurationDays = 30;
    public const int MinConsignmentDurationDays = 1;
    public const int MaxConsignmentDurationDays = 365;

    public const string ConsignmentExpiryHandling = "consignment.default_expiry_handling";
    public const string DefaultConsignmentExpiryHandling = "Return";

    public const string AppointmentSlotMaxCustomers = "appointment.default_slot_max_customers";
    public const int DefaultAppointmentSlotMaxCustomers = 5;
    public const int MinAppointmentSlotMaxCustomers = 1;
    public const int MaxAppointmentSlotMaxCustomers = 200;

    public const string CommissionTierRates = "commission.tier_rates";

    public const string EarlyWithdrawalFeeRate = "early_withdrawal.default_fee_rate";
    public const decimal DefaultEarlyWithdrawalFeeRate = 10m;
}
