using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OCS.Api.Authorization;
using OCS.Api.Common;
using OCS.Api.Consts;
using OCS.Api.Entities;
using OCS.Api.Models.Products;
using OCS.Api.Services;
using static OCS.Api.Context.Seeds.FullShopCatalog;

namespace OCS.Api.Context.Seeds;

internal sealed class FullShopSeeder(AppDbContext dbContext)
{
    private static Guid Id(int group, int number) => Guid.Parse($"{group:D2}000000-0000-0000-0000-{number:D12}");

    private static readonly Guid StaffId = Id(10, 3);
    private static readonly Guid ManagerId = Id(10, 2);

    private readonly Dictionary<string, int> _barcodeSequences = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _contractSequences = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _buyoutSequences = new(StringComparer.Ordinal);

    private string NextBarcode(string prefix, DateTimeOffset createdAt)
    {
        var shortDate = VietnamTime.ToVietnamTime(createdAt).ToString("yyMMdd", CultureInfo.InvariantCulture);
        var key = $"{prefix}-{shortDate}-";
        var next = _barcodeSequences.GetValueOrDefault(key) + 1;
        _barcodeSequences[key] = next;
        return $"{key}{next:D4}";
    }

    private string NextContractNumber(DateTimeOffset signedAt)
    {
        var dateStamp = VietnamTime.ToVietnamTime(signedAt).ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var key = $"HD-{dateStamp}-";
        var next = _contractSequences.GetValueOrDefault(key) + 1;
        _contractSequences[key] = next;
        return $"{key}{next:000}";
    }

    private string NextBuyoutNumber(DateTimeOffset createdAt)
    {
        var dateStamp = VietnamTime.ToVietnamTime(createdAt).ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var key = $"BO-{dateStamp}-";
        var next = _buyoutSequences.GetValueOrDefault(key) + 1;
        _buyoutSequences[key] = next;
        return $"{key}{next:D4}";
    }

    private static string AppointmentTracking(DateOnly date, int sequence) =>
        $"APT-{date:yyMMdd}-{1000 + sequence:D4}";

    public async Task CreateShopAsync(
        Dictionary<string, string> passwords,
        Dictionary<int, ProductPhotoSet> photos,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(now.AddHours(7).DateTime);
        DateTimeOffset VnAt(int dayOffset, int hour, int minute = 0) =>
            new DateTimeOffset(today.AddDays(dayOffset).ToDateTime(new TimeOnly(hour, minute)), TimeSpan.FromHours(7)).ToUniversalTime();

        var intake = VnAt(-14, 10);
        await EnsureAdminPermissionsAsync(cancellationToken);
        AddAccounts(passwords, intake.AddDays(-85), today.AddDays(-99));
        var slotMap = AddSlots(intake.AddDays(-85));
        await dbContext.SaveChangesAsync(cancellationToken);

        // Separate physical pieces for history & workflow states. Only the 32 storefront items are visible for sale.
        var stock = Catalog.Select(item => new Stock(item.Number, item, item.Cost == null ? item.Contract : null)).ToList();
        void AddPiece(int number, int model, int? contract) =>
            stock.Add(new Stock(number, Catalog.Single(x => x.Number == model), contract));

        // Contract 1 (Phạm Bảo Ngọc) sold pieces -> Payout #1 (Pending)
        AddPiece(101, 28, 1);
        AddPiece(102, 29, 1);
        // Contract 2 (Nguyễn Thu Trang) sold pieces -> Payout #2 (Completed)
        AddPiece(103, 10, 2);
        AddPiece(104, 12, 2);
        // Buyout & StoreOwned sold pieces for POS & Profit reports
        AddPiece(105, 18, null); // Buyout
        AddPiece(106, 24, null); // StoreOwned
        // Contract 2 exception & approval pieces
        AddPiece(107, 15, 2); // IncidentPending (Pending)
        AddPiece(110, 26, 2); // PendingProcessing (Pending approval)
        AddPiece(119, 14, 2); // OnSale + IsReservedForWithdrawal = true (Approved EarlyWithdrawal)
        // Contract 3 (Phạm Bảo Ngọc, expired) -> ExpiryProcessing Return/Pending
        AddPiece(108, 13, 3);
        // Contract 4 (Nguyễn Thu Trang, expired & completed) -> ExpiryProcessing Donate/Completed + Receipt
        AddPiece(109, 32, 4);
        // Contract 5 (Phạm Bảo Ngọc) sold pieces -> Payout #3 (Transferred, waiting for customer confirmation!)
        AddPiece(111, 5, 5);
        AddPiece(112, 6, 5);
        // Contract 6 (Trần Mai Chi) sold + compensated + completed early withdrawal -> Payout #4 (Approved)
        AddPiece(113, 7, 6);
        AddPiece(114, 8, 6);
        AddPiece(115, 4, 6); // Incident Compensated (linked in Payout #4)
        AddPiece(116, 11, 6); // EarlyWithdrawn (Completed early withdrawal)
        // Contract 7 (Võ Hoàng Yến, expired) -> 1 Returned (Completed) + 1 Sold (ready for live settlement creation!)
        AddPiece(117, 1, 7);
        AddPiece(122, 2, 7);
        // Contract 8 (Phạm Bảo Ngọc, completed) -> Payout #5 (Completed, visible in customer payout history!)
        AddPiece(123, 30, 8);
        AddPiece(124, 31, 8);
        // Contract 9 (Đặng Minh Anh) -> 1 NeedsRecheck incident + 1 PendingProcessing
        AddPiece(118, 9, 9);
        AddPiece(125, 4, 9);
        // Additional Buyout & StoreOwned sold pieces to fill all 7 days of Reports & Dashboard
        AddPiece(120, 20, null); // Buyout
        AddPiece(121, 21, null); // Buyout
        AddPiece(126, 22, null); // StoreOwned
        AddPiece(127, 23, null); // StoreOwned
        AddPiece(128, 25, null); // StoreOwned

        var customerIds = new[] { Id(10, 4), Id(10, 10), Id(10, 11), Id(10, 12), Id(10, 13) };
        var customers = await dbContext.CustomerProfiles.Include(c => c.Account)
            .Where(c => customerIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, cancellationToken);

        var template = FullShopContractTemplate.Create();
        template.IsActive = true;
        template.Version = Guid.NewGuid();
        dbContext.ContractTemplates.Add(template);
        var fields = await ContractTemplateLibrary.FieldsAsync(dbContext, cancellationToken);

        (int Number, Guid CustomerId, int SignedDayOffset, int Hour, ExpiryHandling Handling, ConsignmentContractStatus Status, string Note)[] contractSpecs =
        [
            (1, Id(10, 4), -14, 9, ExpiryHandling.Return, ConsignmentContractStatus.Active, "Đầm, sơ mi và áo khoác thu đông."),
            (2, Id(10, 10), -14, 10, ExpiryHandling.Return, ConsignmentContractStatus.Active, "Quần dài, áo len và phụ kiện."),
            (3, Id(10, 4), -62, 9, ExpiryHandling.Return, ConsignmentContractStatus.Active, "Hẹn trả khăn lụa khi hết hạn ký gửi."),
            (4, Id(10, 10), -69, 10, ExpiryHandling.Donate, ConsignmentContractStatus.Completed, "Quyên góp khăn choàng nếu hết hạn chưa bán."),
            (5, Id(10, 4), -45, 11, ExpiryHandling.Return, ConsignmentContractStatus.Active, "Đầm dự tiệc và đầm linen dáng ngắn."),
            (6, Id(10, 11), -20, 14, ExpiryHandling.Return, ConsignmentContractStatus.Active, "Chân váy, đầm hoa, sơ mi và quần kaki."),
            (7, Id(10, 12), -65, 15, ExpiryHandling.Return, ConsignmentContractStatus.Active, "Áo khoác blazer và áo phao mùa đông."),
            (8, Id(10, 4), -50, 16, ExpiryHandling.Return, ConsignmentContractStatus.Completed, "Giày Converse và áo thun cơ bản."),
            (9, Id(10, 13), -18, 14, ExpiryHandling.Return, ConsignmentContractStatus.Active, "Quần tây ống suông và áo sơ mi công sở.")
        ];

        var contracts = new Dictionary<int, ConsignmentContract>();
        foreach (var spec in contractSpecs)
        {
            var owner = customers[spec.CustomerId];
            var count = stock.Count(x => x.Contract == spec.Number);
            var signed = VnAt(spec.SignedDayOffset, spec.Hour);
            var appointmentDate = DateOnly.FromDateTime(signed.AddHours(7).DateTime);
            dbContext.Appointments.Add(new Appointment
            {
                Id = Id(20, spec.Number),
                TrackingNumber = AppointmentTracking(appointmentDate, spec.Number),
                CustomerId = owner.Id,
                TimeSlotId = slotMap[new TimeOnly(spec.Hour, 0)],
                AppointmentDate = appointmentDate,
                EstimatedItemCount = count,
                Status = AppointmentStatus.Completed,
                CreatedAt = signed.AddDays(-3),
                Note = spec.Note
            });
            var contract = new ConsignmentContract
            {
                Id = Id(50, spec.Number),
                ContractNumber = NextContractNumber(signed),
                AppointmentId = Id(20, spec.Number),
                CustomerId = owner.Id,
                CustomerNameSnapshot = owner.Account.FullName,
                CustomerPhoneSnapshot = owner.Account.PhoneNumber,
                CustomerAddressSnapshot = owner.Address,
                BankCodeSnapshot = owner.BankCode,
                BankAccountNumberSnapshot = owner.BankAccountNumber,
                BankAccountHolderSnapshot = owner.BankAccountHolderName,
                ActualItemCount = count,
                CreatedByEmployeeId = StaffId,
                CreatedAt = signed,
                SignedAt = signed,
                EndsAt = signed.AddDays(60),
                EarlyWithdrawalFeeRate = 10m,
                CustomerEmailSnapshot = owner.Account.Email,
                EmployeeNameSnapshot = "Lê Thảo Vy",
                EmployeeTitleSnapshot = "Nhân viên cửa hàng",
                EmployeePhoneSnapshot = "0900000003",
                ExpiryHandling = spec.Handling,
                Status = spec.Status
            };
            if (!ContractTemplateLibrary.Snapshot(contract, template, fields).IsSuccess)
                throw new InvalidOperationException("Không thể tạo bản chụp mẫu hợp đồng.");
            dbContext.ConsignmentContracts.Add(contract);
            contracts.Add(spec.Number, contract);
        }

        // Active & recent appointments for today/tomorrow reception demo
        dbContext.Appointments.AddRange(
            new Appointment
            {
                Id = Id(20, 10),
                TrackingNumber = AppointmentTracking(today, 10),
                CustomerId = Id(10, 14),
                TimeSlotId = slotMap[new TimeOnly(14, 0)],
                AppointmentDate = today,
                EstimatedItemCount = 5,
                Status = AppointmentStatus.CheckedIn,
                CreatedAt = now.AddDays(-2),
                Note = "Khách đã đến quầy mang 5 món áo sơ mi và chân váy."
            },
            new Appointment
            {
                Id = Id(20, 11),
                TrackingNumber = AppointmentTracking(today, 11),
                CustomerId = Id(10, 4),
                TimeSlotId = slotMap[new TimeOnly(15, 0)],
                AppointmentDate = today,
                EstimatedItemCount = 3,
                Status = AppointmentStatus.Scheduled,
                CreatedAt = now.AddDays(-1),
                Note = "Ký gửi thêm 2 áo len và 1 túi đeo vai."
            },
            new Appointment
            {
                Id = Id(20, 12),
                TrackingNumber = AppointmentTracking(today.AddDays(1), 12),
                CustomerId = Id(10, 12),
                TimeSlotId = slotMap[new TimeOnly(10, 0)],
                AppointmentDate = today.AddDays(1),
                EstimatedItemCount = 4,
                Status = AppointmentStatus.Scheduled,
                CreatedAt = now.AddDays(-1),
                Note = "Váy công sở và áo sơ mi."
            },
            new Appointment
            {
                Id = Id(20, 13),
                TrackingNumber = AppointmentTracking(today.AddDays(-1), 13),
                CustomerId = Id(10, 15),
                TimeSlotId = slotMap[new TimeOnly(10, 0)],
                AppointmentDate = today.AddDays(-1),
                EstimatedItemCount = 4,
                CreatedAt = now.AddDays(-4),
                Status = AppointmentStatus.Cancelled,
                CancellationReason = "Khách bận công tác, xin đổi sang tuần sau."
            },
            new Appointment
            {
                Id = Id(20, 14),
                TrackingNumber = AppointmentTracking(today.AddDays(-2), 14),
                CustomerId = Id(10, 16),
                TimeSlotId = slotMap[new TimeOnly(11, 0)],
                AppointmentDate = today.AddDays(-2),
                EstimatedItemCount = 3,
                CreatedAt = now.AddDays(-5),
                Status = AppointmentStatus.NoShow,
                Note = "Đã gọi nhắc lịch nhưng khách không đến."
            });

        AddSettings();
        var categories = Groups.ToDictionary(g => g.Number, g => new Category
        {
            Id = Id(30, g.Number),
            Name = g.Name,
            CreatedAt = intake.AddDays(-80)
        });
        var brands = Labels.ToDictionary(b => b.Name, b => new Brand
        {
            Id = Id(40, b.Number),
            Name = b.Name,
            Tier = b.Tier,
            DefaultCommissionRate = b.Rate,
            CreatedAt = intake.AddDays(-80)
        });
        dbContext.Categories.AddRange(categories.Values);
        dbContext.Brands.AddRange(brands.Values);
        string[] racks = ["Áo khoác và sơ mi", "Đầm và chân váy", "Quần dài và short", "Giày và phụ kiện"];
        for (var i = 0; i < racks.Length; i++)
        {
            dbContext.StorageLocations.Add(new StorageLocation
            {
                Id = Id(45, i + 1),
                Code = $"K-{i + 1:D2}",
                Name = racks[i],
                CreatedAt = intake.AddDays(-80)
            });
        }

        // Paid buyout timestamps within the last 6 days so Reports default 7-day window shows buyout costs & profit immediately.
        var buyoutPayTimes = new Dictionary<int, DateTimeOffset>
        {
            [16] = VnAt(-6, 9, 30),
            [17] = VnAt(-6, 11, 0),
            [105] = VnAt(-6, 14, 0),
            [18] = VnAt(-5, 10, 0),
            [120] = VnAt(-5, 14, 30),
            [19] = VnAt(-4, 9, 45),
            [121] = VnAt(-4, 15, 0),
            [20] = VnAt(-3, 10, 30),
            [21] = VnAt(-3, 15, 15),
            [27] = VnAt(-2, 11, 0),
        };

        var products = new Dictionary<int, Product>();
        foreach (var (number, item, contract) in stock)
        {
            var brand = brands[item.Brand];
            var rack = item.Category switch { 1 or 6 => 1, 2 => 2, 3 => 3, _ => 4 };
            var isBuyout = !contract.HasValue && !item.StoreOwned;
            var created = contract.HasValue
                ? contracts[contract.Value].SignedAt.AddMinutes(number)
                : isBuyout
                    ? buyoutPayTimes[number].AddHours(1)
                    : intake.AddHours(3).AddMinutes(number);

            var barcodePrefix = contract.HasValue
                ? ProductBarcodeGenerator.ConsignmentPrefix
                : item.StoreOwned
                    ? ProductBarcodeGenerator.StoreOwnedPrefix
                    : ProductBarcodeGenerator.BuyoutPrefix;

            var product = new Product
            {
                Id = Id(70, number),
                Barcode = NextBarcode(barcodePrefix, created),
                Name = item.Name,
                Size = item.Size,
                Material = item.Material,
                Color = item.Color,
                Category = categories[item.Category],
                Brand = brand,
                ConditionPercentage = item.Condition,
                Description = item.Note,
                CreatedAt = created,
                StorageLocationId = Id(45, rack)
            };
            if (contract.HasValue)
            {
                product.AssignConsignmentTerms(contracts[contract.Value].Id, item.Price, brand);
            }
            else if (item.StoreOwned)
            {
                product.AssignStoreTerms(item.Price, item.Cost!.Value);
            }
            else
            {
                var customerForBuyout = number switch
                {
                    105 or 18 or 19 => Id(10, 15),
                    120 or 121 or 20 or 21 => Id(10, 16),
                    _ => Id(10, 11)
                };
                var buyout = AddBuyout(number, item, brand, categories[item.Category], customerForBuyout, buyoutPayTimes[number], BuyoutStatus.Approved, paid: true);
                product.AssignBuyoutTerms(buyout.Id, item.Price, buyout.TotalPurchasePrice);
            }

            var photoSet = photos[item.Number];
            product.Images.Add(new ProductImage
            {
                Id = Id(71, number),
                Url = photoSet.Cover,
                ImageType = ProductImageType.Cover,
                SortOrder = 0,
                CreatedAt = created
            });
            product.Images.Add(new ProductImage
            {
                Id = Id(72, number),
                Url = photoSet.Detail1,
                ImageType = ProductImageType.Detail,
                SortOrder = 1,
                CreatedAt = created
            });
            product.Images.Add(new ProductImage
            {
                Id = Id(73, number),
                Url = photoSet.Detail2,
                ImageType = ProductImageType.Detail,
                SortOrder = 2,
                CreatedAt = created
            });

            dbContext.Products.Add(product);
            products.Add(number, product);
            dbContext.InventoryEvents.Add(new InventoryEvent
            {
                ProductId = product.Id,
                ActorAccountId = StaffId,
                Action = "Location",
                NewValue = $"K-{rack:D2}",
                Reason = "Nhập hàng tại cửa hàng",
                OccurredAt = created
            });
            History(product, null, created, "Nhập kho");
            if (number is not (110 or 125))
            {
                product.ApprovalStatus = ProductApprovalStatus.Approved;
                product.OfferForSale();
                History(product, ProductStatus.PendingProcessing, created.AddMinutes(15), "Duyệt và trưng bày");
            }
        }

        // Open buyouts for Manager review & Staff payout demos
        var pendingProposal = Catalog.Single(x => x.Number == 17);
        var pendingBuyout = AddBuyout(111, pendingProposal, brands[pendingProposal.Brand], categories[pendingProposal.Category], Id(10, 11), now.AddHours(-2), BuyoutStatus.Pending, paid: false);

        var approvedProposal = Catalog.Single(x => x.Number == 16);
        var approvedBuyout = AddBuyout(112, approvedProposal, brands[approvedProposal.Brand], categories[approvedProposal.Category], Id(10, 14), now.AddHours(-4), BuyoutStatus.Approved, paid: false);

        foreach (var contract in contracts.Values)
            AddDocument(contract, template);

        // 11 paid POS invoices spread evenly across the last 7 days so Dashboard & Reports charts look full immediately.
        AddInvoice(1, VnAt(-6, 15, 20), PaymentMethod.Cash, Id(10, 12), products[103], products[104]);
        AddInvoice(2, VnAt(-5, 11, 10), PaymentMethod.VietQr, Id(10, 11), products[101], products[102]);
        AddInvoice(3, VnAt(-5, 16, 45), PaymentMethod.Cash, null, products[105]);
        AddInvoice(4, VnAt(-4, 10, 30), PaymentMethod.VietQr, Id(10, 15), products[111], products[112]);
        AddInvoice(5, VnAt(-4, 17, 15), PaymentMethod.Cash, Id(10, 16), products[113], products[114]);
        AddInvoice(6, VnAt(-3, 14, 0), PaymentMethod.VietQr, Id(10, 17), products[120], products[126]);
        AddInvoice(7, VnAt(-2, 11, 30), PaymentMethod.Cash, Id(10, 18), products[121], products[127]);
        AddInvoice(8, VnAt(-2, 16, 10), PaymentMethod.VietQr, Id(10, 14), products[123], products[124]);
        AddInvoice(9, VnAt(-1, 13, 40), PaymentMethod.VietQr, Id(10, 13), products[122]);
        AddInvoice(10, VnAt(-1, 18, 5), PaymentMethod.Cash, null, products[128]);
        AddInvoice(11, now.AddMinutes(-20), PaymentMethod.VietQr, Id(10, 4), products[106]);

        // Create incidents first so the compensated incident on contract #6 can be linked in Approved payout #4.
        var compensatedIncident = AddIncidents(products, now, VnAt(-3, 16));

        // 5 payouts spanning EVERY status: Pending, Approved, Transferred (for ngoc@gmail.com!), and 2 Completed (within 7 days).
        var payout1 = AddPayout(1, contracts[1], VnAt(-1, 10), PayoutStatus.Pending, now, null, products[101], products[102]);
        AddPayout(2, contracts[2], VnAt(-3, 10), PayoutStatus.Completed, now, null, products[103], products[104]);
        var payout3 = AddPayout(3, contracts[5], VnAt(-1, 14), PayoutStatus.Transferred, now, null, products[111], products[112]);
        AddPayout(4, contracts[6], VnAt(-1, 16), PayoutStatus.Approved, now, compensatedIncident, products[113], products[114]);
        AddPayout(5, contracts[8], VnAt(-2, 17), PayoutStatus.Completed, now, null, products[123], products[124]);

        AddWithdrawalsAndExpiries(products, contracts, now, VnAt(-2, 15));
        AddNotifications(now, products, contracts, pendingBuyout, approvedBuyout, payout1, payout3);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private async Task EnsureAdminPermissionsAsync(CancellationToken cancellationToken)
    {
        if (!await dbContext.Roles.AnyAsync(r => r.Id == Role.AdminRoleId, cancellationToken))
            return;

        string[] extraAdminCodes =
        [
            PermissionCatalog.AccountsCreate,
            PermissionCatalog.AccountsUpdate,
            PermissionCatalog.AccountsStatus,
            PermissionCatalog.AccountsHistory,
            PermissionCatalog.AccountsResetPassword,
            PermissionCatalog.ExpiryRead,
            PermissionCatalog.ExpiryMarkUnclaimed
        ];

        var permissionIds = await dbContext.Permissions
            .Where(p => extraAdminCodes.Contains(p.Code))
            .Select(p => p.Id)
            .ToListAsync(cancellationToken);

        if (permissionIds.Count == 0) return;

        var existingIds = (await dbContext.RolePermissions
            .Where(rp => rp.RoleId == Role.AdminRoleId && permissionIds.Contains(rp.PermissionId))
            .Select(rp => rp.PermissionId)
            .ToListAsync(cancellationToken)).ToHashSet();

        foreach (var permissionId in permissionIds)
        {
            if (!existingIds.Contains(permissionId))
            {
                dbContext.RolePermissions.Add(new RolePermission
                {
                    RoleId = Role.AdminRoleId,
                    PermissionId = permissionId
                });
            }
        }
    }

    private void AddAccounts(Dictionary<string, string> passwords, DateTimeOffset created, DateOnly hired)
    {
        var hasher = new PasswordHasher();
        (Guid Id, string Name, string Phone, string Username, Guid Role)[] staffAccounts =
        [
            (Id(10, 1), "Nguyễn Hữu Minh", "0900000001", "admin", Role.AdminRoleId),
            (Id(10, 2), "Trần Ngọc Hà", "0900000002", "manager", Role.ManagerRoleId),
            (Id(10, 3), "Lê Thảo Vy", "0900000003", "staff", Role.StaffRoleId)
        ];

        foreach (var (id, name, phone, username, roleId) in staffAccounts)
        {
            var account = new Account
            {
                Id = id,
                PhoneNumber = phone,
                CreatedAt = created,
                Username = username,
                FullName = name,
                AccountType = AccountType.Internal,
                Status = AccountStatus.Active,
                Email = $"{username}@gmail.com",
                EmailVerifiedAt = created,
                ActivatedAt = created,
                PasswordHash = hasher.HashPassword(passwords[username])
            };

            var profile = new EmployeeProfile
            {
                Id = id,
                Account = account,
                JobTitle = roleId == Role.StaffRoleId ? "Nhân viên cửa hàng" : roleId == Role.ManagerRoleId ? "Quản lý" : "Quản trị viên",
                HiredOn = hired
            };

            dbContext.Accounts.Add(account);
            dbContext.EmployeeProfiles.Add(profile);
            dbContext.AccountRoles.Add(new AccountRole { AccountId = id, RoleId = roleId });
        }

        (Guid Id, string Name, string Phone, string Address, string Bank, string Holder)[] customerAccounts =
        [
            (Id(10, 4), "Phạm Bảo Ngọc", "0901234567", "42 Nguyễn Thượng Hiền, Quận 3, TP.HCM", "VCB", "PHAM BAO NGOC"),
            (Id(10, 10), "Nguyễn Thu Trang", "0908123456", "18 Lê Văn Sỹ, Quận Phú Nhuận, TP.HCM", "ACB", "NGUYEN THU TRANG"),
            (Id(10, 11), "Trần Mai Chi", "0912345678", "35 Trần Não, TP. Thủ Đức, TP.HCM", "TCB", "TRAN MAI CHI"),
            (Id(10, 12), "Võ Hoàng Yến", "0987654321", "26 Cách Mạng Tháng Tám, Quận 1, TP.HCM", "MB", "VO HOANG YEN"),
            (Id(10, 13), "Đặng Minh Anh", "0933456789", "105 Phan Xích Long, Phú Nhuận, TP.HCM", "BIDV", "DANG MINH ANH"),
            (Id(10, 14), "Bùi Gia Hân", "0977123456", "88 Nguyễn Đình Chiểu, Quận 3, TP.HCM", "TPB", "BUI GIA HAN"),
            (Id(10, 15), "Lý Thanh Trúc", "0918234567", "210 Điện Biên Phủ, Bình Thạnh, TP.HCM", "VCB", "LY THANH TRUC"),
            (Id(10, 16), "Ngô Khánh Linh", "0909876543", "14 Võ Văn Tần, Quận 3, TP.HCM", "ACB", "NGO KHANH LINH"),
            (Id(10, 17), "Hoàng Phương Thảo", "0945678901", "67 Thảo Điền, TP. Thủ Đức, TP.HCM", "TCB", "HOANG PHUONG THAO"),
            (Id(10, 18), "Phan Thảo Nhi", "0966789012", "195 Hai Bà Trưng, Quận 1, TP.HCM", "MB", "PHAN THAO NHI")
        ];

        foreach (var (id, name, phone, address, bank, holder) in customerAccounts)
        {
            var isDemoLogin = id == Id(10, 4);
            var account = new Account
            {
                Id = id,
                PhoneNumber = phone,
                CreatedAt = created,
                Email = isDemoLogin ? "ngoc@gmail.com" : $"khach{phone}@gmail.com",
                EmailVerifiedAt = isDemoLogin ? created : null,
                PasswordHash = isDemoLogin ? hasher.HashPassword(passwords["customer"]) : null,
                ActivatedAt = created,
                FullName = name,
                AccountType = AccountType.Customer,
                Status = AccountStatus.Active
            };

            var profile = new CustomerProfile
            {
                Id = id,
                Account = account,
                Address = address,
                BankCode = bank,
                BankAccountNumber = $"0000{phone}",
                BankAccountHolderName = holder,
                Status = CustomerStatus.Active
            };

            dbContext.Accounts.Add(account);
            dbContext.CustomerProfiles.Add(profile);
            dbContext.AccountRoles.Add(new AccountRole { AccountId = id, RoleId = Role.CustomerRoleId });
        }
    }

    private Dictionary<TimeOnly, Guid> AddSlots(DateTimeOffset created)
    {
        (Guid Id, TimeOnly Start, TimeOnly End, int Max)[] timeSlots =
        [
            (Guid.Parse("11111111-0000-0000-0000-000000000001"), new TimeOnly(9, 0), new TimeOnly(10, 0), 3),
            (Guid.Parse("11111111-0000-0000-0000-000000000002"), new TimeOnly(10, 0), new TimeOnly(11, 0), 3),
            (Guid.Parse("11111111-0000-0000-0000-000000000003"), new TimeOnly(11, 0), new TimeOnly(12, 0), 3),
            (Guid.Parse("11111111-0000-0000-0000-000000000004"), new TimeOnly(14, 0), new TimeOnly(15, 0), 3),
            (Guid.Parse("11111111-0000-0000-0000-000000000005"), new TimeOnly(15, 0), new TimeOnly(16, 0), 3),
            (Guid.Parse("11111111-0000-0000-0000-000000000006"), new TimeOnly(16, 0), new TimeOnly(17, 0), 3)
        ];

        var slotMap = new Dictionary<TimeOnly, Guid>();
        foreach (var (id, start, end, max) in timeSlots)
        {
            dbContext.AppointmentTimeSlots.Add(new AppointmentTimeSlot
            {
                Id = id,
                StartTime = start,
                EndTime = end,
                MaxCustomers = max,
                CreatedAt = created,
                IsActive = true
            });
            slotMap[start] = id;
        }
        return slotMap;
    }

    private sealed record Stock(int Number, Item Model, int? Contract);

    private void History(Product product, ProductStatus? from, DateTimeOffset at, string reason) =>
        dbContext.ProductStatusHistories.Add(new ProductStatusHistory
        {
            ProductId = product.Id,
            PreviousStatus = from,
            NewStatus = product.Status,
            OccurredAt = at,
            ChangedByAccountId = StaffId,
            Reason = reason
        });

    private void AddSettings()
    {
        dbContext.BarcodeLabelTemplates.Add(new BarcodeLabelTemplate { Version = Guid.NewGuid() });
        void Setting(string key, string value, string description) =>
            dbContext.SystemParameters.Add(new SystemParameter { Key = key, Value = value, Description = description });
        Setting(SystemParameterKeys.ConsignmentDurationDays, "60", "Thời hạn ký gửi mặc định (ngày)");
        Setting(SystemParameterKeys.ConsignmentExpiryHandling, "Return", "Trả khách khi hết hạn");
        Setting(SystemParameterKeys.PayoutAutoConfirmHours, "48", "Thời gian tự xác nhận quyết toán (giờ)");
        Setting(SystemParameterKeys.EarlyWithdrawalFeeRate, "10", "Phí rút sớm (%)");
        Setting(SystemParameterKeys.CommissionTierRates, """{"noBrand":35,"localBrand":30,"commercial":25,"luxury":20}""", "Hoa hồng theo hạng (%)");
    }

    private void AddDocument(ConsignmentContract contract, ContractTemplate template)
    {
        var snapshot = JsonSerializer.SerializeToUtf8Bytes(new
        {
            template.Title,
            template.OrganizationName,
            template.HeaderText,
            template.FooterText,
            Note = "Dữ liệu minh họa OCS",
            CustomerName = contract.CustomerNameSnapshot,
            CustomerPhone = contract.CustomerPhoneSnapshot,
            Products = contract.Products.Select(p => new
            {
                p.Id,
                p.Name,
                p.Barcode,
                p.Size,
                Brand = p.Brand.Name,
                Category = p.Category.Name,
                p.Material,
                p.ConditionPercentage,
                p.ListedPrice,
                CommissionRate = p.AgreedCommissionRate,
                Images = p.Images.OrderBy(i => i.SortOrder).Select(i => i.Url)
            })
        }, JsonSerializerOptions.Web);
        dbContext.ContractDocuments.Add(new ContractDocument
        {
            ContractId = contract.Id,
            Content = snapshot,
            CreatedAt = contract.SignedAt,
            Terms = contract.TermsSnapshot,
            TemplateVersion = template.Version.ToString("N")
        });
    }

    private Buyout AddBuyout(
        int number,
        Item item,
        Brand brand,
        Category category,
        Guid customerId,
        DateTimeOffset at,
        BuyoutStatus status,
        bool paid)
    {
        var inspection = new BuyoutInspection
        {
            Id = Id(61, number),
            CreatedAt = at,
            CustomerId = customerId,
            InspectedByEmployeeId = StaffId,
            Name = item.Name,
            Size = item.Size,
            Material = item.Material,
            Description = item.Note,
            ConditionPercentage = item.Condition,
            Brand = brand,
            Category = category,
            InspectionNotes = "Đã kiểm tra đường may, bề mặt vải, khóa kéo và phụ kiện."
        };
        var buyoutCreatedAt = at.AddMinutes(10);
        var buyout = new Buyout
        {
            Id = Id(60, number),
            BuyoutNumber = NextBuyoutNumber(buyoutCreatedAt),
            CustomerId = inspection.CustomerId,
            CreatedAt = buyoutCreatedAt,
            CreatedByEmployeeId = StaffId,
            TotalPurchasePrice = item.Cost!.Value,
            ApprovalDecisionReason = "Disabled",
            Status = status
        };
        if (status == BuyoutStatus.Approved)
        {
            buyout.ApprovedByEmployeeId = ManagerId;
            buyout.ApprovalDecidedAt = at.AddMinutes(30);
        }
        if (paid)
        {
            buyout.PaidAt = at.AddHours(1);
            buyout.PaidByEmployeeId = StaffId;
            dbContext.FinancialTransactions.Add(new FinancialTransaction
            {
                BuyoutId = buyout.Id,
                CustomerId = buyout.CustomerId,
                Amount = buyout.TotalPurchasePrice,
                Type = FinancialTransactionType.Expense,
                PaymentMethod = PaymentMethod.Cash,
                Status = FinancialTransactionStatus.Success,
                CreatedAt = buyout.PaidAt.Value,
                OccurredAt = buyout.PaidAt.Value,
                PerformedByEmployeeId = StaffId
            });
        }
        dbContext.BuyoutProposalItems.Add(new BuyoutProposalItem
        {
            Buyout = buyout,
            Inspection = inspection,
            ListedPrice = item.Price
        });
        return buyout;
    }

    private void AddInvoice(int number, DateTimeOffset date, PaymentMethod method, Guid? buyer, params Product[] items)
    {
        var vnTime = VietnamTime.ToVietnamTime(date);
        var invoice = new SaleInvoice
        {
            Id = Id(80, number),
            InvoiceNumber = $"INV{vnTime:yyyyMMddHHmmss}{100 + number:D3}",
            SoldByEmployeeId = StaffId,
            TotalAmount = items.Sum(x => x.ListedPrice),
            CreatedAt = date,
            PaymentStatus = InvoicePaymentStatus.Paid
        };
        foreach (var product in items)
        {
            invoice.Lines.Add(new SaleInvoiceLine { ProductId = product.Id, SalePrice = product.ListedPrice });
            product.MarkSold();
            product.StorageLocationId = null;
            History(product, ProductStatus.OnSale, date, $"Thanh toán tại quầy {invoice.InvoiceNumber}");
        }
        dbContext.SaleInvoices.Add(invoice);
        dbContext.FinancialTransactions.Add(new FinancialTransaction
        {
            Id = Id(81, number),
            SaleInvoiceId = invoice.Id,
            CustomerId = buyer,
            Amount = invoice.TotalAmount,
            Type = FinancialTransactionType.Income,
            PaymentMethod = method,
            PaymentReference = $"OCS{vnTime:yyMMdd}{number:D4}",
            Status = FinancialTransactionStatus.Success,
            OccurredAt = date,
            CreatedAt = date,
            PerformedByEmployeeId = StaffId
        });
    }

    private IncidentReport AddIncidents(Dictionary<int, Product> products, DateTimeOffset now, DateTimeOffset compApprovedAt)
    {
        // 1. Pending incident on product 107 (contract 2)
        var tote = products[107];
        tote.Status = ProductStatus.IncidentPending;
        dbContext.IncidentReports.Add(new IncidentReport
        {
            Id = Id(85, 1),
            ProductId = tote.Id,
            CreatedByEmployeeId = StaffId,
            Type = IncidentType.Damaged,
            Status = IncidentStatus.Pending,
            CreatedAt = now.AddDays(-1),
            Description = "Quai túi bị bung chỉ khi kiểm kho. Chờ quản lý xem xét mức bồi thường."
        });
        History(tote, ProductStatus.OnSale, now.AddDays(-1), "Tạm ngưng bán để kiểm tra quai túi");

        // 2. NeedsRecheck incident on product 118 (contract 9)
        var trousers = products[118];
        trousers.Status = ProductStatus.IncidentPending;
        dbContext.IncidentReports.Add(new IncidentReport
        {
            Id = Id(85, 2),
            ProductId = trousers.Id,
            CreatedByEmployeeId = StaffId,
            Type = IncidentType.Damaged,
            Status = IncidentStatus.NeedsRecheck,
            CreatedAt = now.AddDays(-2),
            Description = "Gấu quần có vết xước nhẹ sau khi khách thử đồ.",
            ReviewNote = "Cần chụp rõ vết xước gần gấu quần và đối chiếu tình trạng lúc tiếp nhận."
        });
        History(trousers, ProductStatus.OnSale, now.AddDays(-2), "Tạm ngưng bán chờ bổ sung ảnh kiểm tra sự cố");

        // 3. Compensated incident on product 115 (contract 6), linked inside Approved payout #4
        var shirt = products[115];
        shirt.Status = ProductStatus.Compensated;
        shirt.StorageLocationId = null;
        var compensated = new IncidentReport
        {
            Id = Id(85, 3),
            ProductId = shirt.Id,
            CreatedByEmployeeId = StaffId,
            ApprovedByEmployeeId = ManagerId,
            Type = IncidentType.Lost,
            Status = IncidentStatus.Compensated,
            CompensationAmount = shirt.ListedPrice,
            CreatedAt = compApprovedAt.AddHours(-6),
            ApprovedAt = compApprovedAt,
            Description = "Thất lạc áo sơ mi sọc xanh trong đợt kiểm kê cuối tuần.",
            ReviewNote = "Duyệt bồi thường 100% giá niêm yết đã thỏa thuận."
        };
        dbContext.IncidentReports.Add(compensated);
        History(shirt, ProductStatus.OnSale, compApprovedAt.AddHours(-6), "Lập biên bản sự cố thất lạc");
        History(shirt, ProductStatus.IncidentPending, compApprovedAt, "Đã duyệt bồi thường sự cố");
        return compensated;
    }

    private Payout AddPayout(
        int n,
        ConsignmentContract contract,
        DateTimeOffset at,
        PayoutStatus status,
        DateTimeOffset now,
        IncidentReport? compensatedIncident,
        params Product[] items)
    {
        var payoutId = Id(82, n);
        var payout = new Payout
        {
            Id = payoutId,
            PayoutNumber = $"PO-{at:yyyyMMddHHmmss}-{payoutId:N}"[..28],
            ConsignmentContractId = contract.Id,
            CreatedByEmployeeId = StaffId,
            Status = status,
            CreatedAt = at,
            BankCode = contract.BankCodeSnapshot,
            BankAccountNumber = contract.BankAccountNumberSnapshot,
            BankAccountHolder = contract.BankAccountHolderSnapshot
        };
        foreach (var sold in items)
        {
            payout.Details.Add(new PayoutDetail
            {
                ProductId = sold.Id,
                Type = PayoutLineType.SaleProceeds,
                Amount = sold.ListedPrice,
                Description = $"Tiền bán {sold.Name} ({sold.Barcode})",
                CreatedAt = payout.CreatedAt
            });
            payout.Details.Add(new PayoutDetail
            {
                ProductId = sold.Id,
                Type = PayoutLineType.Commission,
                Amount = -sold.CalculateEstimatedStoreCommission(),
                Description = $"Hoa hồng {sold.Name} ({sold.Barcode})",
                CreatedAt = payout.CreatedAt
            });
        }
        if (compensatedIncident is not null)
        {
            payout.Details.Add(new PayoutDetail
            {
                IncidentReportId = compensatedIncident.Id,
                Type = PayoutLineType.Compensation,
                Amount = compensatedIncident.CompensationAmount,
                Description = $"Bồi thường sự cố: {compensatedIncident.Product.Name} ({compensatedIncident.Product.Barcode})",
                CreatedAt = payout.CreatedAt
            });
        }
        payout.TotalAmount = payout.Details.Sum(x => x.Amount);
        dbContext.Payouts.Add(payout);

        if (status is PayoutStatus.Approved or PayoutStatus.Transferred or PayoutStatus.Completed)
        {
            payout.ApprovedAt = at.AddHours(1);
            payout.ApprovedByEmployeeId = ManagerId;
        }
        if (status is PayoutStatus.Transferred or PayoutStatus.Completed)
        {
            payout.TransferredAt = at.AddHours(2);
            payout.BankTransactionReference = $"FT{at:yyyyMMdd}{n:D4}";
            payout.AutoConfirmAt = status == PayoutStatus.Transferred
                ? now.AddHours(48)
                : at.AddHours(50);
            dbContext.FinancialTransactions.Add(new FinancialTransaction
            {
                PayoutId = payout.Id,
                CustomerId = contract.CustomerId,
                Amount = payout.TotalAmount,
                Type = FinancialTransactionType.Expense,
                PaymentMethod = PaymentMethod.BankTransfer,
                BankCode = payout.BankCode,
                BankAccountNumber = payout.BankAccountNumber,
                BankAccountHolderName = payout.BankAccountHolder,
                BankTransactionReference = payout.BankTransactionReference,
                Status = FinancialTransactionStatus.Success,
                CreatedAt = payout.TransferredAt.Value,
                OccurredAt = payout.TransferredAt.Value,
                PerformedByEmployeeId = ManagerId
            });
        }
        if (status == PayoutStatus.Completed)
        {
            payout.CustomerConfirmedAt = payout.CompletedAt = at.AddHours(5);
        }
        return payout;
    }

    private void AddWithdrawalsAndExpiries(
        Dictionary<int, Product> products,
        Dictionary<int, ConsignmentContract> contracts,
        DateTimeOffset now,
        DateTimeOffset completedWithdrawalAt)
    {
        // 1. Pending EarlyWithdrawal on product 3 (Phạm Bảo Ngọc, IsReservedForWithdrawal remains false until approved)
        var jacket = products[3];
        var pendingFee = jacket.ListedPrice * contracts[1].EarlyWithdrawalFeeRate!.Value / 100m;
        dbContext.EarlyWithdrawals.Add(new EarlyWithdrawal
        {
            Id = Id(88, 1),
            CustomerId = Id(10, 4),
            Status = "Pending",
            PaymentStatus = InvoicePaymentStatus.Unpaid,
            RequestedAt = now.AddHours(-3),
            CreatedAt = now.AddHours(-3),
            TotalPenaltyAmount = pendingFee,
            Reason = "Khách muốn lấy lại áo khoác denim để đi du lịch cuối tuần.",
            Items =
            {
                new EarlyWithdrawalItem
                {
                    ProductId = jacket.Id,
                    ListedPrice = jacket.ListedPrice,
                    PenaltyRate = contracts[1].EarlyWithdrawalFeeRate!.Value,
                    PenaltyAmount = pendingFee
                }
            }
        });

        // 2. Approved EarlyWithdrawal on product 119 (Nguyễn Thu Trang, reserved for withdrawal, ready to collect fee & handover)
        var belt = products[119];
        belt.IsReservedForWithdrawal = true;
        var approvedFee = belt.ListedPrice * contracts[2].EarlyWithdrawalFeeRate!.Value / 100m;
        dbContext.EarlyWithdrawals.Add(new EarlyWithdrawal
        {
            Id = Id(88, 2),
            CustomerId = Id(10, 10),
            Status = "Approved",
            PaymentStatus = InvoicePaymentStatus.Unpaid,
            RequestedAt = now.AddHours(-8),
            CreatedAt = now.AddHours(-8),
            ApprovedAt = now.AddHours(-5),
            ProcessedByEmployeeId = ManagerId,
            TotalPenaltyAmount = approvedFee,
            Reason = "Khách cần dùng lại thắt lưng da để phối đồ chụp ảnh.",
            Items =
            {
                new EarlyWithdrawalItem
                {
                    ProductId = belt.Id,
                    ListedPrice = belt.ListedPrice,
                    PenaltyRate = contracts[2].EarlyWithdrawalFeeRate!.Value,
                    PenaltyAmount = approvedFee
                }
            }
        });

        // 3. Completed EarlyWithdrawal on product 116 (Trần Mai Chi, paid Cash + handed over)
        var kaki = products[116];
        kaki.Status = ProductStatus.EarlyWithdrawn;
        kaki.StorageLocationId = null;
        var completedFee = kaki.ListedPrice * contracts[6].EarlyWithdrawalFeeRate!.Value / 100m;
        var completedWithdrawal = new EarlyWithdrawal
        {
            Id = Id(88, 3),
            CustomerId = Id(10, 11),
            Status = "Completed",
            PaymentStatus = InvoicePaymentStatus.Paid,
            RequestedAt = completedWithdrawalAt.AddHours(-4),
            CreatedAt = completedWithdrawalAt.AddHours(-4),
            ApprovedAt = completedWithdrawalAt.AddHours(-2),
            ProcessedByEmployeeId = ManagerId,
            PaidAt = completedWithdrawalAt.AddHours(-1),
            PaidByEmployeeId = StaffId,
            HandedOverAt = completedWithdrawalAt,
            HandedOverByEmployeeId = StaffId,
            HandoverEvidence = "Khách nhận trực tiếp tại quầy và ký xác nhận phiếu rút hàng.",
            TotalPenaltyAmount = completedFee,
            Reason = "Khách thay đổi kế hoạch ký gửi, xin nhận lại quần kaki.",
            Items =
            {
                new EarlyWithdrawalItem
                {
                    ProductId = kaki.Id,
                    ListedPrice = kaki.ListedPrice,
                    PenaltyRate = contracts[6].EarlyWithdrawalFeeRate!.Value,
                    PenaltyAmount = completedFee
                }
            }
        };
        dbContext.EarlyWithdrawals.Add(completedWithdrawal);
        History(kaki, ProductStatus.OnSale, completedWithdrawalAt, "Khách đã thanh toán phí và nhận lại hàng rút sớm");
        dbContext.FinancialTransactions.Add(new FinancialTransaction
        {
            Id = Id(89, 3),
            CustomerId = completedWithdrawal.CustomerId,
            EarlyWithdrawalId = completedWithdrawal.Id,
            Type = FinancialTransactionType.Income,
            Amount = completedFee,
            PaymentMethod = PaymentMethod.Cash,
            PaymentReference = $"EW{VietnamTime.ToVietnamTime(completedWithdrawalAt):yyMMdd}0003",
            Status = FinancialTransactionStatus.Success,
            OccurredAt = completedWithdrawal.PaidAt.Value,
            CreatedAt = completedWithdrawal.PaidAt.Value,
            PerformedByEmployeeId = StaffId
        });

        // ExpiryProcessing 1: Contract 3 (product 108, Return / Pending)
        var contract3 = contracts[3];
        var scarf = products[108];
        scarf.Status = ProductStatus.Expired;
        History(scarf, ProductStatus.OnSale, contract3.EndsAt, "Hết thời hạn ký gửi");
        dbContext.ExpiryProcessings.Add(new ExpiryProcessing
        {
            Id = Id(90, 3),
            CreatedAt = contract3.EndsAt,
            Type = ExpiryProcessingType.Return,
            Status = ExpiryProcessingStatus.Pending,
            CollectionDeadline = contract3.EndsAt.AddDays(7),
            Items = { new ExpiryProcessingItem { ProductId = scarf.Id } }
        });

        // ExpiryProcessing 2: Contract 4 (product 109, Donate / Completed + DonationReceipt)
        var contract4 = contracts[4];
        var shawl = products[109];
        var donateAt = contract4.EndsAt.AddDays(1);
        shawl.Status = ProductStatus.Donated;
        shawl.StorageLocationId = null;
        History(shawl, ProductStatus.OnSale, contract4.EndsAt, "Hết thời hạn ký gửi");
        History(shawl, ProductStatus.Expired, donateAt, "Bàn giao quyên góp theo thỏa thuận");
        var receiptId = Id(91, 1);
        var receiptNumber = $"QG-{receiptId:N}";
        var donateDetail = new ExpiryProcessingItem
        {
            ProductId = shawl.Id,
            HandledByEmployeeId = StaffId,
            HandledAt = donateAt,
            RecipientOrganization = "Tủ áo cộng đồng (mẫu)",
            Evidence = $"Biên bản bàn giao {receiptNumber}"
        };
        var donateProcessing = new ExpiryProcessing
        {
            Id = Id(90, 4),
            CreatedAt = contract4.EndsAt,
            Type = ExpiryProcessingType.Donate,
            Status = ExpiryProcessingStatus.Completed,
            ProcessedByEmployeeId = StaffId,
            ConfirmedAt = donateAt,
            RecipientOrganization = donateDetail.RecipientOrganization,
            Evidence = donateDetail.Evidence,
            Items = { donateDetail }
        };
        dbContext.ExpiryProcessings.Add(donateProcessing);
        dbContext.DonationReceipts.Add(new DonationReceipt
        {
            Id = receiptId,
            ExpiryProcessingId = donateProcessing.Id,
            ReceiptNumber = receiptNumber,
            ContractNumber = contract4.ContractNumber,
            CustomerName = contract4.CustomerNameSnapshot,
            RecipientOrganization = donateProcessing.RecipientOrganization,
            Evidence = donateProcessing.Evidence,
            HandledByEmployeeId = StaffId,
            HandledAt = donateAt,
            ProductsJson = JsonSerializer.Serialize(new[]
            {
                new DonationReceiptProductDto(shawl.Id, shawl.Barcode, shawl.Name, shawl.ListedPrice)
            })
        });

        // ExpiryProcessing 3: Contract 7 (product 117, Return / Completed)
        var contract7 = contracts[7];
        var returnedBlazer = products[117];
        var returnAt = contract7.EndsAt.AddDays(2);
        returnedBlazer.Status = ProductStatus.Returned;
        returnedBlazer.StorageLocationId = null;
        History(returnedBlazer, ProductStatus.OnSale, contract7.EndsAt, "Hết thời hạn ký gửi");
        History(returnedBlazer, ProductStatus.Expired, returnAt, "Bàn giao trả khách ký gửi");
        dbContext.ExpiryProcessings.Add(new ExpiryProcessing
        {
            Id = Id(90, 7),
            CreatedAt = contract7.EndsAt,
            Type = ExpiryProcessingType.Return,
            Status = ExpiryProcessingStatus.Completed,
            CollectionDeadline = contract7.EndsAt.AddDays(7),
            ProcessedByEmployeeId = StaffId,
            ConfirmedAt = returnAt,
            Note = "Khách đã nhận lại áo blazer trực tiếp tại cửa hàng.",
            Items =
            {
                new ExpiryProcessingItem
                {
                    ProductId = returnedBlazer.Id,
                    HandledByEmployeeId = StaffId,
                    HandledAt = returnAt,
                    Note = "Đã kiểm tra tình trạng và bàn giao đủ."
                }
            }
        });
    }

    private void AddNotifications(
        DateTimeOffset now,
        Dictionary<int, Product> products,
        Dictionary<int, ConsignmentContract> contracts,
        Buyout pendingBuyout,
        Buyout approvedBuyout,
        Payout pendingPayout,
        Payout transferredPayout)
    {
        void Notify(int recipient, string category, string link, string title, string content, int minutesAgo, bool isRead = false) =>
            dbContext.Notifications.Add(new Notification
            {
                RecipientAccountId = Id(10, recipient),
                Type = NotificationType.System,
                Category = category,
                Link = link,
                Title = title,
                Content = content,
                IsRead = isRead,
                SentAt = now.AddMinutes(-minutesAgo),
                CreatedAt = now.AddMinutes(-minutesAgo)
            });

        // Manager notifications
        Notify(2, "Buyout", "/shop/buyouts", "Cần duyệt phiếu mua đứt", $"Kiểm tra đề xuất {pendingBuyout.BuyoutNumber} (Măng tô tối màu dáng dài) trước khi thanh toán.", 15);
        Notify(2, "Consignment", "/shop/incidents", "Sự cố tại kho cần duyệt", $"Túi tote {products[107].Barcode} thuộc hợp đồng {contracts[2].ContractNumber} đang chờ thẩm định bồi thường.", 45);
        Notify(2, "Payment", "/shop/settlement", "Lệnh quyết toán chờ duyệt", $"Lệnh chi {pendingPayout.PayoutNumber} (285.000 đ) của khách Phạm Bảo Ngọc đang chờ duyệt.", 90);
        Notify(2, "Consignment", "/shop/withdrawals", "Yêu cầu rút hàng sớm mới", $"Khách Phạm Bảo Ngọc yêu cầu rút sớm áo bomber denim {products[3].Barcode}.", 180, isRead: true);

        // Staff notifications
        Notify(3, "Appointment", "/shop/consignment", "Khách đã check-in tại quầy", "Khách Bùi Gia Hân đã check-in khung giờ 14:00, sẵn sàng lập hợp đồng.", 20);
        Notify(3, "Buyout", "/shop/buyouts", "Phiếu mua đứt đã duyệt chờ chi", $"Phiếu {approvedBuyout.BuyoutNumber} đã được quản lý duyệt, sẵn sàng chi tiền và nhập kho.", 60);
        Notify(3, "Consignment", "/shop/expiry", "Hàng hết hạn chờ trả khách", $"Liên hệ khách của hợp đồng {contracts[3].ContractNumber} để hẹn trả khăn vuông {products[108].Barcode}.", 120);
        Notify(3, "Consignment", "/shop/incidents", "Cần bổ sung biên bản sự cố", $"Quản lý yêu cầu bổ sung ảnh vết xước cho quần tây {products[118].Barcode}.", 300, isRead: true);

        // Customer (ngoc@gmail.com) notifications
        Notify(4, "Payment", "/my-consignments", "Cửa hàng đã chuyển khoản quyết toán", $"Lệnh chi {transferredPayout.PayoutNumber} (386.250 đ) đã chuyển khoản. Vui lòng kiểm tra và xác nhận đã nhận tiền.", 30);
        Notify(4, "Appointment", "/appointments", "Nhắc lịch hẹn ký gửi hôm nay", "Bạn có lịch hẹn ký gửi vào khung giờ 15:00–16:00 hôm nay tại cửa hàng OCS.", 75);
        Notify(4, "Consignment", "/my-withdrawals", "Đã tiếp nhận yêu cầu rút hàng sớm", $"Cửa hàng đang xem xét yêu cầu rút áo bomber denim {products[3].Barcode} (phí dự kiến 26.000 đ).", 180, isRead: true);

        // Admin notification
        Notify(1, "System", "/shop/reports", "Cửa hàng mẫu OCS đã sẵn sàng", "Đã khởi tạo 32 sản phẩm đang bán (96 ảnh bìa & cận cảnh) cùng dữ liệu vận hành 7 ngày gần nhất.", 5);
    }
}
