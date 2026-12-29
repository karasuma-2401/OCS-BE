namespace OCS.Api.Authorization;

public static class PermissionCatalog
{
    public const string ManagePermissions = "permissions.manage";
    public const string AccountsRead = "accounts.read";
    public const string AccountsCreate = "accounts.create";
    public const string AccountsUpdate = "accounts.update";
    public const string AccountsStatus = "accounts.status";
    public const string AccountsRoles = "accounts.roles";
    public const string AccountsHistory = "accounts.history";
    public const string AccountsResetPassword = "accounts.reset-password";
    public const string CustomersRead = "customers.read";
    public const string CustomersUpdate = "customers.update";
    public const string AppointmentsCreate = "appointments.create";
    public const string AppointmentsOwnRead = "appointments.own.read";
    public const string AppointmentsOwnCancel = "appointments.own.cancel";
    public const string AppointmentsStaffRead = "appointments.staff.read";
    public const string AppointmentsStaffUpdate = "appointments.staff.update";
    public const string AppointmentsStaffReception = "appointments.staff.reception";
    public const string StoreInventory = "products.store.manage";
    public const string StockCount = "products.stock-count";
    public const string CatalogsManage = "catalogs.manage";
    public const string ProductsCreate = "products.create";
    public const string ProductsRead = "products.read";
    public const string ProductsApprove = "products.approve";
    public const string ProductsOffer = "products.offer";
    public const string ProductsLocation = "products.location.update";
    public const string ProductsLocationsManage = "products.locations.manage";
    public const string ProductsPrice = "products.price.update";
    public const string WithdrawalRead = "withdrawals.read";
    public const string WithdrawalApprove = "withdrawals.approve";
    public const string WithdrawalPayment = "withdrawals.payment";
    public const string WithdrawalHandover = "withdrawals.handover";
    public const string ExpiryRead = "expiry.read";
    public const string ExpiryReturn = "expiry.return";
    public const string ExpiryDonate = "expiry.donate";
    public const string ExpiryMarkUnclaimed = "expiry.mark-unclaimed";
    public const string ScreenPos = "screens.pos";
    public const string ScreenInventory = "screens.inventory";
    public const string ScreenConsignment = "screens.consignment";
    public const string ScreenCustomers = "screens.customers";
    public const string ScreenSettlement = "screens.settlement";
    public const string ScreenReports = "screens.reports";
    public const string ScreenSettings = "screens.settings";
    public const string ScreenAccounts = "screens.accounts";
    public const string IncidentsRead = "incidents.read";
    public const string IncidentsCreate = "incidents.create";
    public const string IncidentsReview = "incidents.review";
    public const string SettlementsRead = "settlements.read";
    public const string SettlementsCreate = "settlements.create";
    public const string SettlementsManage = "settlements.manage";
    public const string ReportsRead = "reports.read";
    public const string SettingsRead = "settings.read";
    public const string SettingsUpdate = "settings.update";
    public const string AuditLogsRead = "audit_logs.read";
    public const string ContractsRead = "contracts.read";
    public const string ContractTemplatesManage = "contracts.template.manage";
    public const string TimeSlotsManage = "appointments.slots.manage";
    public const string LabelTemplateUpdate = "products.label-template.update";

    public static readonly IReadOnlyList<PermissionDefinition> All =
    [
        new(WithdrawalRead, "Xem yêu cầu rút sớm", "Xem yêu cầu rút hàng sớm.", 1001),
        new(WithdrawalApprove, "Duyệt rút sớm", "Duyệt và từ chối yêu cầu rút sớm.", 1002),
        new(WithdrawalPayment, "Thu phí rút sớm", "Ghi nhận thu đủ phí rút sớm.", 1003),
        new(WithdrawalHandover, "Giao hàng rút sớm", "Xác nhận giao hàng rút sớm.", 1004),
        new(CustomersRead, "Xem hồ sơ khách", "Tra cứu hồ sơ khách hàng.", 1),
        new(AccountsCreate, "Tạo tài khoản nội bộ", "Cấp tài khoản nhân viên.", 2),
        new(AppointmentsCreate, "Đặt lịch ký gửi", "Khách hàng tạo lịch hẹn của mình.", 3),
        new(ManagePermissions, "Quản lý phân quyền", "Xem và chỉnh quyền của các vai trò.", 4),
        new(AccountsRead, "Xem tài khoản", "Xem danh sách và chi tiết tài khoản.", 5),
        new(AccountsUpdate, "Sửa thông tin tài khoản", "Cập nhật thông tin và hồ sơ nhân viên.", 6),
        new(AccountsStatus, "Đổi trạng thái tài khoản", "Khóa, mở khóa và vô hiệu hóa tài khoản.", 7),
        new(AccountsRoles, "Gán vai trò tài khoản", "Thay đổi vai trò của tài khoản nội bộ.", 8),
        new(AccountsHistory, "Xem lịch sử tài khoản", "Xem nhật ký thay đổi tài khoản.", 9),
        new(AccountsResetPassword, "Đặt lại mật khẩu", "Đặt lại mật khẩu cho tài khoản.", 10),
        new(AppointmentsStaffRead, "Xem lịch hẹn tại cửa hàng", "Xem lịch hẹn của khách tại cửa hàng.", 11),
        new(AppointmentsStaffUpdate, "Cập nhật lịch hẹn", "Cập nhật trạng thái lịch hẹn.", 12),
        new(AppointmentsStaffReception, "Tiếp nhận lịch hẹn", "Bắt đầu tiếp nhận từ lịch hẹn.", 13),
        new(ProductsCreate, "Tạo sản phẩm", "Thêm sản phẩm vào kho.", 14),
        new(ScreenPos, "Màn hình POS", "Hiển thị tab bán hàng POS.", 15),
        new(ScreenInventory, "Màn hình Kho hàng", "Hiển thị tab kho hàng.", 16),
        new(ScreenConsignment, "Màn hình Ký gửi", "Hiển thị tab tiếp nhận ký gửi.", 17),
        new(ScreenCustomers, "Màn hình Khách hàng", "Hiển thị tab khách hàng.", 18),
        new(ScreenSettlement, "Màn hình Quyết toán", "Hiển thị tab quyết toán.", 19),
        new(ScreenReports, "Màn hình Báo cáo", "Hiển thị tab báo cáo.", 20),
        new(ScreenSettings, "Màn hình Cấu hình", "Hiển thị tab cấu hình.", 21),
        new(ScreenAccounts, "Màn hình Tài khoản", "Hiển thị tab quản lý tài khoản.", 22),
        new(AppointmentsOwnRead, "Xem lịch hẹn của mình", "Khách hàng xem lịch hẹn của chính mình.", 23),
        new(AppointmentsOwnCancel, "Hủy lịch hẹn của mình", "Khách hàng hủy lịch hẹn của chính mình.", 24),
        new(ProductsRead, "Xem kho", "Xem sản phẩm và lịch sử kho.", 25),
        new(ProductsApprove, "Duyệt sản phẩm", "Duyệt hoặc từ chối sản phẩm.", 26),
        new(ProductsOffer, "Đưa sản phẩm lên bán", "Đưa sản phẩm đủ điều kiện lên bán, không cần duyệt kho.", 27),
        new(ProductsLocation, "Chuyển vị trí sản phẩm", "Cập nhật vị trí lưu kho.", 28),
        new(ProductsLocationsManage, "Quản lý vị trí kho", "Tạo vị trí lưu kho.", 29),
        new(ProductsPrice, "Đổi giá bán", "Cập nhật giá hàng mua đứt hoặc hàng cửa hàng.", 30),
        new(CustomersUpdate, "Cập nhật hồ sơ khách", "Cập nhật thông tin liên hệ và nhận tiền của khách.", 31),
        new(ExpiryRead, "Xem hàng hết hạn", "Xem phiếu xử lý hàng ký gửi hết hạn.", 32),
        new(ExpiryReturn, "Giao trả hàng hết hạn", "Xác nhận bàn giao hàng cho người ký gửi.", 33),
        new(ExpiryDonate, "Bàn giao hàng quyên góp", "Xác nhận bàn giao cho tổ chức nhận.", 34),
        new(ExpiryMarkUnclaimed, "Duyệt hàng không nhận", "Duyệt chuyển hàng không nhận sang quyên góp.", 35),
        new(IncidentsRead, "Xem biên bản sự cố", "Tra cứu biên bản sự cố sản phẩm.", 36),
        new(IncidentsCreate, "Lập biên bản sự cố", "Ghi nhận sản phẩm hư hỏng hoặc thất lạc.", 37),
        new(IncidentsReview, "Duyệt biên bản sự cố", "Phê duyệt bồi thường hoặc yêu cầu kiểm tra lại.", 38),
        new(SettlementsRead, "Xem quyết toán", "Xem bảng kê và trạng thái giải ngân.", 39),
        new(SettlementsManage, "Quản lý quyết toán", "Duyệt, từ chối, điều chỉnh lệnh chi và ghi nhận giải ngân.", 40),
        new(ReportsRead, "Xem báo cáo tài chính", "Xem KPI, báo cáo doanh thu POS, hoa hồng ký gửi, lợi nhuận thu mua và xuất CSV.", 41),
        new(SettingsRead, "Xem cấu hình tham số", "Xem các tham số vận hành của cửa hàng.", 42),
        new(SettingsUpdate, "Sửa cấu hình tham số", "Cập nhật mặc định ký gửi, số khách mỗi khung giờ, hoa hồng, phí rút sớm, thời gian tự xác nhận và ngưỡng tự duyệt thu mua.", 43),
        new(AuditLogsRead, "Xem nhật ký quản trị", "Tra cứu lịch sử thay đổi quan trọng trong hệ thống.", 44),
        new(StoreInventory, "Quản lý hàng cửa hàng", "Nhập hàng trực tiếp, xem và sửa giá vốn, ghi giảm.", 45),
        new(CatalogsManage, "Quản lý danh mục", "Hiển thị tab danh mục; thêm và sửa danh mục, thương hiệu, kích thước, chất liệu.", 46),
        new(SettlementsCreate, "Lập lệnh chi", "Lập lệnh chi chờ duyệt cho hợp đồng đã kết thúc; không gồm duyệt và giải ngân.", 47),
        new(StockCount, "Kiểm kê kho", "Quét và đối chiếu hàng đang ở cửa hàng; không tự thay đổi tồn kho.", 49),
        new(ContractsRead, "Xem danh sách hợp đồng", "Tra cứu mọi hợp đồng ký gửi trong mục Quản lý hợp đồng.", 50),
        new(ContractTemplatesManage, "Quản lý mẫu hợp đồng", "Tạo, sửa, áp dụng và xóa mẫu hợp đồng cùng các trường thông tin.", 51),
        new(TimeSlotsManage, "Quản lý khung giờ hẹn", "Thêm khung giờ, đổi số khách tối đa và ngừng áp dụng khung giờ.", 52),
        new(LabelTemplateUpdate, "Sửa mẫu tem mã vạch", "Đổi khổ giấy và nội dung in trên tem mã vạch.", 53)
    ];

    /// <summary>Quyền khách hàng dùng cho dữ liệu của chính mình; mọi quyền còn lại thuộc khu vực cửa hàng.</summary>
    public static readonly IReadOnlySet<string> CustomerCodes = new HashSet<string>(StringComparer.Ordinal)
    {
        AppointmentsCreate, AppointmentsOwnRead, AppointmentsOwnCancel
    };

    /// <summary>Quyền luôn có hiệu lực với Admin để hệ thống không bao giờ mất người quản trị.</summary>
    public static readonly IReadOnlySet<string> RequiredAdminCodes = new HashSet<string>(StringComparer.Ordinal)
    {
        ManagePermissions, ScreenSettings, AccountsRead, AccountsRoles, ScreenAccounts,
        IncidentsRead, IncidentsCreate, IncidentsReview, SettlementsRead, SettlementsCreate, SettlementsManage,
        ScreenReports, ReportsRead, SettingsRead, SettingsUpdate, AuditLogsRead
    };

    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> DefaultRolePermissions =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            ["Admin"] = [.. RequiredAdminCodes, ContractsRead, ContractTemplatesManage, TimeSlotsManage, LabelTemplateUpdate, CatalogsManage, StoreInventory, StockCount, ScreenInventory, ProductsRead, ProductsOffer, ProductsLocation, ProductsPrice],
            ["Manager"] =
            [
                WithdrawalRead, WithdrawalApprove, WithdrawalPayment, WithdrawalHandover, CustomersRead, CustomersUpdate, AccountsCreate, AccountsRead, AccountsUpdate, AccountsStatus,
                AppointmentsStaffRead, AppointmentsStaffUpdate, AppointmentsStaffReception,
                CatalogsManage, StoreInventory, StockCount, ProductsCreate, ProductsRead, ProductsApprove, ProductsOffer, ProductsLocation, ProductsLocationsManage, ProductsPrice, ExpiryRead, ExpiryReturn, ExpiryDonate, ExpiryMarkUnclaimed, ScreenPos, ScreenInventory, ScreenConsignment, ScreenCustomers,
                ScreenSettlement, ScreenReports, ScreenAccounts,
                IncidentsRead, IncidentsCreate, IncidentsReview, SettlementsRead, SettlementsCreate, SettlementsManage, ReportsRead,
                ContractsRead, ContractTemplatesManage, TimeSlotsManage, LabelTemplateUpdate, ScreenSettings, SettingsRead, SettingsUpdate
            ],
            ["Staff"] =
            [
                WithdrawalRead, WithdrawalApprove, WithdrawalPayment, WithdrawalHandover, CustomersRead, CustomersUpdate, AppointmentsStaffRead, AppointmentsStaffUpdate,
                AppointmentsStaffReception, CatalogsManage, StockCount, ProductsCreate, ProductsRead, ProductsOffer, ProductsLocation, ExpiryRead, ExpiryReturn, ExpiryDonate, ScreenPos, ScreenInventory,
                ScreenConsignment, ScreenCustomers, ScreenSettlement, ScreenReports,
                IncidentsRead, IncidentsCreate, SettlementsRead, SettlementsCreate
            ],
            ["Customer"] = [.. CustomerCodes]
        };

    public static IReadOnlyList<string> DefaultsFor(string roleCode) =>
        DefaultRolePermissions.TryGetValue(roleCode, out var permissions) ? permissions : [];

    public static readonly IReadOnlySet<string> KnownCodes = All.Select(item => item.Code)
        .ToHashSet(StringComparer.Ordinal);

    /// <summary>Quyền thực tế của tài khoản: quyền đã gán, cộng quyền quản trị cốt lõi nếu là Admin.</summary>
    public static List<string> Effective(IEnumerable<string> granted, bool isAdmin) =>
        (isAdmin ? granted.Concat(RequiredAdminCodes) : granted).Distinct(StringComparer.Ordinal).ToList();

    public static Guid IdFor(int number) => Guid.Parse($"30000000-0000-0000-0000-{number:000000000000}");
}

public sealed record PermissionDefinition(string Code, string Name, string Description, int Number);
