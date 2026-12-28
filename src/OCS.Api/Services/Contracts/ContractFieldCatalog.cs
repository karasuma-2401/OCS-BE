using System.Globalization;
using OCS.Api.Common;
using OCS.Api.Consts;
using OCS.Api.Entities;
using OCS.Api.Models.Contracts;

namespace OCS.Api.Services;

/// <summary>Trường hệ thống chèn được vào mẫu và cách lấy giá trị từ hợp đồng; giữ khớp với contractFields.ts ở frontend.</summary>
public static class ContractFieldCatalog
{
    public const string FeeRate = "feeRate";
    public const string Note = "note";
    public const string StoreGroup = "Cửa hàng";

    public static readonly IReadOnlyList<ContractFieldResponse> System =
    [
        new("contractNumber", "Số hợp đồng", "Hợp đồng"),
        new("signDateLong", "Ngày ký viết đủ", "Hợp đồng"),
        new("signDate", "Ngày ký", "Hợp đồng"),
        new("endDate", "Ngày kết thúc", "Hợp đồng"),
        new("termDays", "Số ngày ký gửi", "Hợp đồng"),
        new("expiryHandling", "Xử lý khi hết hạn", "Hợp đồng"),
        new(FeeRate, "Tỷ lệ phí rút sớm", "Hợp đồng"),
        new("productCount", "Số sản phẩm", "Hợp đồng"),
        new("listedTotal", "Tổng giá niêm yết", "Hợp đồng"),
        new("payoutTotal", "Tổng tiền dự kiến nhận", "Hợp đồng"),
        new(Note, "Ghi chú tiếp nhận", "Hợp đồng"),
        new("customerName", "Họ tên khách hàng", "Khách hàng"),
        new("customerIdentity", "Số CCCD khách hàng", "Khách hàng"),
        new("customerAddress", "Địa chỉ khách hàng", "Khách hàng"),
        new("customerPhone", "Điện thoại khách hàng", "Khách hàng"),
        new("customerEmail", "Email khách hàng", "Khách hàng"),
        new("bankAccount", "Tài khoản nhận tiền", "Khách hàng"),
        new("bankAccountNumber", "Số tài khoản", "Khách hàng"),
        new("bankCode", "Ngân hàng", "Khách hàng"),
        new("bankAccountHolder", "Chủ tài khoản", "Khách hàng"),
        new("employeeName", "Họ tên nhân viên", "Nhân viên"),
        new("employeeTitle", "Chức vụ nhân viên", "Nhân viên"),
        new("employeePhone", "Điện thoại nhân viên", "Nhân viên")
    ];

    /// <summary>Dữ liệu mẫu ban đầu của các trường tự động. Ngày, thời hạn, phí và tổng tiền được tính từ mẫu nên không có ở đây.</summary>
    public static readonly IReadOnlyDictionary<string, string> Samples = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["contractNumber"] = "HD-MAU-001",
        [Note] = "Ghi chú của lần tiếp nhận",
        ["customerName"] = "Nguyễn Văn Mẫu",
        ["customerIdentity"] = "000000000000",
        ["customerAddress"] = "Địa chỉ của khách hàng",
        ["customerPhone"] = "0900000000",
        ["customerEmail"] = "khach@example.com",
        ["bankAccountNumber"] = "0000000000",
        ["bankCode"] = "VCB",
        ["bankAccountHolder"] = "NGUYEN VAN MAU",
        ["employeeName"] = "Trần Thị Mẫu",
        ["employeeTitle"] = "Nhân viên",
        ["employeePhone"] = "0900000001"
    };

    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    public static string LabelOf(string key) => System.FirstOrDefault(field => field.Key == key)?.Label ?? key;

    public static string Money(decimal value) => decimal.Round(value).ToString("N0", Vietnamese);

    public static Dictionary<string, string?> Values(ConsignmentContract contract, string? employeeName, string? employeeTitle, string? employeePhone, IReadOnlyList<Product> products)
    {
        var signed = VietnamTime.ToVietnamTime(contract.SignedAt);
        var ends = VietnamTime.ToVietnamTime(contract.EndsAt);
        return new(StringComparer.Ordinal)
        {
            ["contractNumber"] = contract.ContractNumber,
            ["signDateLong"] = $"ngày {signed:dd} tháng {signed:MM} năm {signed:yyyy}",
            ["signDate"] = signed.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
            ["endDate"] = ends.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
            ["termDays"] = (ends.Date - signed.Date).Days.ToString(CultureInfo.InvariantCulture),
            ["expiryHandling"] = contract.ExpiryHandling == ExpiryHandling.Return ? "trả lại cho Bên B" : "quyên góp từ thiện theo chính sách của Bên A",
            [FeeRate] = contract.EarlyWithdrawalFeeRate?.ToString("0.##", CultureInfo.InvariantCulture),
            ["productCount"] = products.Count.ToString(CultureInfo.InvariantCulture),
            ["listedTotal"] = Money(products.Sum(Listed)),
            ["payoutTotal"] = Money(products.Sum(Payout)),
            ["customerName"] = contract.CustomerNameSnapshot,
            ["customerIdentity"] = contract.CustomerIdentitySnapshot,
            ["customerAddress"] = contract.CustomerAddressSnapshot,
            ["customerPhone"] = contract.CustomerPhoneSnapshot,
            ["customerEmail"] = contract.CustomerEmailSnapshot,
            ["bankAccount"] = BankAccount(contract),
            ["bankAccountNumber"] = contract.BankAccountNumberSnapshot,
            ["bankCode"] = contract.BankCodeSnapshot,
            ["bankAccountHolder"] = contract.BankAccountHolderSnapshot,
            ["employeeName"] = employeeName,
            ["employeeTitle"] = employeeTitle,
            ["employeePhone"] = employeePhone
        };
    }

    public static decimal Listed(Product product) => product.AgreedListedPrice ?? product.ListedPrice;

    public static decimal Payout(Product product) => Listed(product) * (1 - (product.AgreedCommissionRate ?? 0) / 100);

    private static string? BankAccount(ConsignmentContract contract)
    {
        if (string.IsNullOrWhiteSpace(contract.BankAccountNumberSnapshot)) return null;
        var bank = string.IsNullOrWhiteSpace(contract.BankCodeSnapshot) ? "" : $" ({contract.BankCodeSnapshot.Trim()})";
        var holder = string.IsNullOrWhiteSpace(contract.BankAccountHolderSnapshot) ? "" : $" - {contract.BankAccountHolderSnapshot.Trim()}";
        return contract.BankAccountNumberSnapshot.Trim() + bank + holder;
    }
}
