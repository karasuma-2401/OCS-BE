using Microsoft.Extensions.Configuration;
using OCS.Api.Authorization;
using OCS.Api.Common;
using OCS.Api.Consts;
using OCS.Api.Entities;
using OCS.Api.Interfaces.Repositories;
using OCS.Api.Services;
using OCS.Api.Models.Accounts;

namespace OCS.Api.IntegrationTests;

public sealed class AccountManagementServiceTests
{
    private static IConfiguration TestConfiguration() => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Accounts:DefaultInternalPassword"] = "UnitTestPassword1!" }).Build();

    [Theory]
    [InlineData(null)]
    [InlineData("weak")]
    public async Task MissingOrInvalidConfiguredDefaultCannotCreateOrResetAccount(string? configuredPassword)
    {
        var admin = CreateAccount(Role.AdminRoleId, "Admin");
        var staff = CreateAccount(Role.StaffRoleId, "Staff");
        staff.PasswordHash = "existing-hash";
        using var unitOfWork = new TestUnitOfWork(admin, staff);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Accounts:DefaultInternalPassword"] = configuredPassword }).Build();
        var service = new AccountManagementService(unitOfWork, new PasswordHasher(), configuration);
        var request = new CreateStaffAccountRequest("Staff A", "staff@example.com", "0900000000", "staff_a", null, "Staff", new DateOnly(2026, 11, 5), true);
        var create = await service.CreateStaffAccountAsync(admin.Id, request);
        var reset = await service.ResetPasswordAsync(admin.Id, staff.Id, new ResetAccountPasswordRequest(null, true));
        Assert.Equal("ACCOUNT.DEFAULT_PASSWORD_UNAVAILABLE", create.Error!.Code);
        Assert.Equal("ACCOUNT.DEFAULT_PASSWORD_UNAVAILABLE", reset.Error!.Code);
        Assert.Null(unitOfWork.Auth.CreatedAccount);
        Assert.Equal("existing-hash", staff.PasswordHash);
    }

    [Fact]
    public async Task AdminCanResetStaffPasswordAndRevokeSessions()
    {
        var admin = CreateAccount(Role.AdminRoleId, "Admin");
        var staff = CreateAccount(Role.StaffRoleId, "Staff");
        using var unitOfWork = new TestUnitOfWork(admin, staff);
        var service = new AccountManagementService(unitOfWork, new PasswordHasher(), TestConfiguration());

        var result = await service.ResetPasswordAsync(admin.Id, staff.Id,
            new ResetAccountPasswordRequest(null, true));

        Assert.True(result.IsSuccess);
        Assert.True(new PasswordHasher().VerifyPassword("UnitTestPassword1!", staff.PasswordHash!));
        Assert.Equal(staff.Id, unitOfWork.Auth.SessionsRevokedFor);
        Assert.Equal("PasswordReset", unitOfWork.Auth.AuditLogs.Single().Action);
        Assert.Equal(admin.Id, unitOfWork.Auth.AuditLogs.Single().ActorAccountId);
        Assert.Equal("{}", unitOfWork.Auth.AuditLogs.Single().Changes);
        Assert.True(unitOfWork.Committed);
    }

    [Fact]
    public async Task OtherAdminCannotResetRootAdminPassword()
    {
        var admin = CreateAccount(Role.AdminRoleId, "Admin");
        var root = CreateAccount(Role.AdminRoleId, "Admin");
        root.Username = "ocs_admin";
        root.PasswordHash = "old-hash";
        using var unitOfWork = new TestUnitOfWork(admin, root);
        var service = new AccountManagementService(unitOfWork, new PasswordHasher(), TestConfiguration());

        var result = await service.ResetPasswordAsync(admin.Id, root.Id,
            new ResetAccountPasswordRequest("Example123!"));

        Assert.Equal("ACCOUNT.PROTECTED_ADMIN", result.Error?.Code);
        Assert.Equal("old-hash", root.PasswordHash);
        Assert.Null(unitOfWork.Auth.SessionsRevokedFor);
        Assert.Empty(unitOfWork.Auth.AuditLogs);
    }

    [Fact]
    public async Task DelegatedResetIsLimitedToAccountsWithoutExtraPermissions()
    {
        var manager = CreateAccount(Role.ManagerRoleId, "Manager");
        var staff = CreateAccount(Role.StaffRoleId, "Staff");
        using var unitOfWork = new TestUnitOfWork(manager, staff);
        unitOfWork.Auth.Permissions[manager.Id] = [PermissionCatalog.AccountsResetPassword, PermissionCatalog.ScreenPos];
        unitOfWork.Auth.Permissions[staff.Id] = [PermissionCatalog.ScreenPos, PermissionCatalog.SettlementsManage];
        var service = new AccountManagementService(unitOfWork, new PasswordHasher(), TestConfiguration());

        var blocked = await service.ResetPasswordAsync(manager.Id, staff.Id, new ResetAccountPasswordRequest("Example123!"));
        Assert.Equal("ACCOUNT.PRIVILEGE_EXCEEDED", blocked.Error?.Code);
        Assert.Null(staff.PasswordHash);

        unitOfWork.Auth.Permissions[staff.Id] = [PermissionCatalog.ScreenPos];
        Assert.True((await service.ResetPasswordAsync(manager.Id, staff.Id, new ResetAccountPasswordRequest("Example123!"))).IsSuccess);
        Assert.NotNull(staff.PasswordHash);
    }

    [Fact]
    public async Task AdminCannotResetOwnPassword()
    {
        var admin = CreateAccount(Role.AdminRoleId, "Admin");
        using var unitOfWork = new TestUnitOfWork(admin);
        var service = new AccountManagementService(unitOfWork, new PasswordHasher(), TestConfiguration());

        var result = await service.ResetPasswordAsync(admin.Id, admin.Id,
            new ResetAccountPasswordRequest("Example123!"));

        Assert.Equal("ACCOUNT.SELF_PASSWORD_RESET", result.Error?.Code);
    }

    [Fact]
    public async Task CustomerCannotReceiveDefaultPassword()
    {
        var admin = CreateAccount(Role.AdminRoleId, "Admin");
        var customer = CreateAccount(Role.CustomerRoleId, "Customer");
        customer.AccountType = AccountType.Customer;
        using var unitOfWork = new TestUnitOfWork(admin, customer);
        var service = new AccountManagementService(unitOfWork, new PasswordHasher(), TestConfiguration());

        var result = await service.ResetPasswordAsync(admin.Id, customer.Id,
            new ResetAccountPasswordRequest(null, true));

        Assert.Equal("ACCOUNT.INVALID_PASSWORD", result.Error?.Code);
        Assert.Null(customer.PasswordHash);
    }

    [Fact]
    public async Task AdminHistoryIncludesPasswordResetWithoutPassword()
    {
        var admin = CreateAccount(Role.AdminRoleId, "Admin");
        var staff = CreateAccount(Role.StaffRoleId, "Staff");
        using var unitOfWork = new TestUnitOfWork(admin, staff);
        unitOfWork.Auth.AuditLogs.Add(new AuditLog
        {
            ActorAccountId = admin.Id,
            ActorType = AuditActorType.User,
            Action = "PasswordReset",
            EntityType = nameof(Account),
            EntityId = staff.Id.ToString("D"),
            Source = "Accounts.ResetPassword"
        });
        var service = new AccountManagementService(unitOfWork, new PasswordHasher(), TestConfiguration());

        var result = await service.GetAccountHistoryAsync(admin.Id, new PagedRequest(), staff.Id);

        Assert.True(result.IsSuccess);
        Assert.Equal("PasswordReset", result.Data!.Items.Single().Action);
        Assert.Empty(result.Data.Items.Single().Changes.EnumerateObject());
    }

    [Fact]
    public async Task AccountListPassesRoleFilterToRepository()
    {
        var admin = CreateAccount(Role.AdminRoleId, "Admin");
        using var unitOfWork = new TestUnitOfWork(admin);
        var service = new AccountManagementService(unitOfWork, new PasswordHasher(), TestConfiguration());

        var result = await service.GetPagedAccountsAsync(admin.Id, new PagedRequest(), null,
            null, null, "manager");

        Assert.True(result.IsSuccess);
        Assert.Equal(Role.ManagerRoleId, unitOfWork.Auth.LastRoleFilter);
    }

    [Fact]
    public async Task AccountListRejectsUnknownRole()
    {
        var admin = CreateAccount(Role.AdminRoleId, "Admin");
        using var unitOfWork = new TestUnitOfWork(admin);
        var service = new AccountManagementService(unitOfWork, new PasswordHasher(), TestConfiguration());

        var result = await service.GetPagedAccountsAsync(admin.Id, new PagedRequest(), null,
            null, null, "Owner");

        Assert.Equal("ACCOUNT.INVALID_ROLE", result.Error?.Code);
    }

    [Fact]
    public async Task AdminCanUpdateAccountIdentityAndEmailRequiresActivation()
    {
        var admin = CreateAccount(Role.AdminRoleId, "Admin");
        var staff = CreateAccount(Role.StaffRoleId, "Staff");
        staff.Email = "old@example.com";
        staff.Username = "old_staff";
        using var unitOfWork = new TestUnitOfWork(admin, staff);
        var service = new AccountManagementService(unitOfWork, new PasswordHasher(), TestConfiguration());

        var result = await service.UpdateAccountInfoAsync(admin.Id, staff.Id,
            new UpdateAccountInfoRequest("New Name", "new@example.com", "0900000000", "new_staff"));

        Assert.True(result.IsSuccess);
        Assert.Equal("New Name", staff.FullName);
        Assert.Equal("new_staff", result.Data!.Username);
        Assert.Equal(AccountStatus.PendingActivation, staff.Status);
        Assert.Null(staff.EmailVerifiedAt);
        Assert.Equal(staff.Id, unitOfWork.Auth.SessionsRevokedFor);
    }

    [Fact]
    public async Task ChangingOnlyContactInfoDoesNotRevokeSessions()
    {
        var admin = CreateAccount(Role.AdminRoleId, "Admin");
        var staff = CreateAccount(Role.StaffRoleId, "Staff");
        staff.Email = "staff@example.com";
        staff.Username = "staff";
        using var unitOfWork = new TestUnitOfWork(admin, staff);
        var service = new AccountManagementService(unitOfWork, new PasswordHasher(), TestConfiguration());

        var result = await service.UpdateAccountInfoAsync(admin.Id, staff.Id,
            new UpdateAccountInfoRequest("New Name", "STAFF@example.com", "0900000000", "staff"));

        Assert.True(result.IsSuccess);
        Assert.Equal(AccountStatus.Active, staff.Status);
        Assert.NotNull(staff.EmailVerifiedAt);
        Assert.Null(unitOfWork.Auth.SessionsRevokedFor);
    }

    [Fact]
    public async Task DelegatedIdentityUpdateIsLimitedToAccountsWithoutExtraPermissions()
    {
        var manager = CreateAccount(Role.ManagerRoleId, "Manager");
        var staff = CreateAccount(Role.StaffRoleId, "Staff");
        staff.Username = "staff";
        using var unitOfWork = new TestUnitOfWork(manager, staff);
        unitOfWork.Auth.Permissions[staff.Id] = [PermissionCatalog.SettlementsManage];
        var service = new AccountManagementService(unitOfWork, new PasswordHasher(), TestConfiguration());

        var result = await service.UpdateAccountInfoAsync(manager.Id, staff.Id,
            new UpdateAccountInfoRequest("New Name", "new@example.com", "0900000000", "new_staff"));

        Assert.Equal("ACCOUNT.PRIVILEGE_EXCEEDED", result.Error?.Code);
        Assert.Equal("staff", staff.Username);
    }

    [Fact]
    public async Task RootAdminIdentityCannotBeChanged()
    {
        var admin = CreateAccount(Role.AdminRoleId, "Admin");
        var root = CreateAccount(Role.AdminRoleId, "Admin");
        root.Username = "ocs_admin";
        root.Email = "root@example.com";
        using var unitOfWork = new TestUnitOfWork(admin, root);
        var service = new AccountManagementService(unitOfWork, new PasswordHasher(), TestConfiguration());

        var result = await service.UpdateAccountInfoAsync(admin.Id, root.Id,
            new UpdateAccountInfoRequest("Root", "other@example.com", "0900000000", "ocs_admin"));

        Assert.Equal("ACCOUNT.PROTECTED_ADMIN", result.Error?.Code);
        Assert.Equal("root@example.com", root.Email);
    }

    [Fact]
    public async Task LastActiveAdminCannotChangeEmail()
    {
        var admin = CreateAccount(Role.AdminRoleId, "Admin");
        admin.Email = "admin@example.com";
        admin.Username = "admin";
        using var unitOfWork = new TestUnitOfWork(admin);
        var service = new AccountManagementService(unitOfWork, new PasswordHasher(), TestConfiguration());

        var result = await service.UpdateAccountInfoAsync(admin.Id, admin.Id,
            new UpdateAccountInfoRequest("Admin", "other@example.com", "0900000000", "admin"));

        Assert.Equal("ACCOUNT.LAST_ADMIN", result.Error?.Code);
        Assert.Equal(AccountStatus.Active, admin.Status);
    }

    [Fact]
    public async Task RootAdminCannotBeLockedDeactivatedOrDemoted()
    {
        var admin = CreateAccount(Role.AdminRoleId, "Admin");
        var root = CreateAccount(Role.AdminRoleId, "Admin");
        root.Username = "ocs_admin";
        using var unitOfWork = new TestUnitOfWork(admin, root);
        var service = new AccountManagementService(unitOfWork, new PasswordHasher(), TestConfiguration());

        var lockResult = await service.ChangeLockStatusAsync(admin.Id, root.Id,
            new ChangeAccountLockRequest(true));
        var statusResult = await service.ChangeStatusAsync(admin.Id, root.Id,
            new ChangeAccountStatusRequest("Deactivated"));
        var roleResult = await service.UpdateRolesAsync(admin.Id, root.Id,
            new UpdateAccountRolesRequest(["Staff"]));

        Assert.Equal("ACCOUNT.PROTECTED_ADMIN", lockResult.Error?.Code);
        Assert.Equal("ACCOUNT.PROTECTED_ADMIN", statusResult.Error?.Code);
        Assert.Equal("ACCOUNT.PROTECTED_ADMIN", roleResult.Error?.Code);
        Assert.Equal(AccountStatus.Active, root.Status);
        Assert.Equal(Role.AdminRoleId, root.AccountRoles.Single().RoleId);
        Assert.Null(unitOfWork.Auth.SessionsRevokedFor);
    }

    [Fact]
    public async Task AdminCanCreateManagerPendingActivation()
    {
        var admin = CreateAccount(Role.AdminRoleId, "Admin");
        using var unitOfWork = new TestUnitOfWork(admin);
        var service = new AccountManagementService(unitOfWork, new PasswordHasher(), TestConfiguration());
        var request = new CreateInternalAccountRequest("Manager A", "manager@example.com",
            "0900000000", "manager_a", "Example123!", "Quản lý",
            new DateOnly(2026, 11, 5), "Manager");

        var result = await service.CreateInternalAccountAsync(admin.Id, request);

        Assert.True(result.IsSuccess);
        Assert.Equal(AccountStatus.PendingActivation, unitOfWork.Auth.CreatedAccount!.Status);
        Assert.Equal(Role.ManagerRoleId, unitOfWork.Auth.CreatedAccount.AccountRoles.Single().RoleId);
        Assert.Equal("Manager", result.Data!.Roles.Single());
        Assert.True(new PasswordHasher().VerifyPassword("Example123!",
            unitOfWork.Auth.CreatedAccount.PasswordHash!));
    }

    [Fact]
    public async Task AdminCanCreateManagerWithDefaultPassword()
    {
        var admin = CreateAccount(Role.AdminRoleId, "Admin");
        using var unitOfWork = new TestUnitOfWork(admin);
        var service = new AccountManagementService(unitOfWork, new PasswordHasher(), TestConfiguration());
        var request = new CreateInternalAccountRequest("Manager A", "manager@example.com",
            "0900000000", "manager_a", null, "Quản lý",
            new DateOnly(2026, 11, 5), "Manager", UseDefaultPassword: true);

        var result = await service.CreateInternalAccountAsync(admin.Id, request);

        Assert.True(result.IsSuccess);
        Assert.Equal(AccountStatus.PendingActivation, unitOfWork.Auth.CreatedAccount!.Status);
        Assert.True(new PasswordHasher().VerifyPassword("UnitTestPassword1!",
            unitOfWork.Auth.CreatedAccount.PasswordHash!));
    }

    [Fact]
    public async Task ManagerCanCreateStaffWithDefaultPassword()
    {
        var manager = CreateAccount(Role.ManagerRoleId, "Manager");
        using var unitOfWork = new TestUnitOfWork(manager);
        var service = new AccountManagementService(unitOfWork, new PasswordHasher(), TestConfiguration());
        var request = new CreateStaffAccountRequest("Staff A", "staff@example.com",
            "0900000000", "staff_a", null, "Nhân viên",
            new DateOnly(2026, 11, 5), UseDefaultPassword: true);

        var result = await service.CreateStaffAccountAsync(manager.Id, request);

        Assert.True(result.IsSuccess);
        Assert.True(new PasswordHasher().VerifyPassword("UnitTestPassword1!",
            unitOfWork.Auth.CreatedAccount!.PasswordHash!));
        Assert.Equal("Staff", result.Data!.Roles.Single());
    }

    [Fact]
    public async Task NullPasswordWithNoSelectionUsesDefaultPassword()
    {
        var admin = CreateAccount(Role.AdminRoleId, "Admin");
        using var unitOfWork = new TestUnitOfWork(admin);
        var service = new AccountManagementService(unitOfWork, new PasswordHasher(), TestConfiguration());
        var request = new CreateStaffAccountRequest("Staff A", "staff@example.com",
            "0900000000", "staff_a", null, "Nhân viên", new DateOnly(2026, 11, 5));

        var result = await service.CreateStaffAccountAsync(admin.Id, request);

        Assert.True(result.IsSuccess);
        Assert.True(new PasswordHasher().VerifyPassword("UnitTestPassword1!",
            unitOfWork.Auth.CreatedAccount!.PasswordHash!));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("Example123!", true)]
    [InlineData("weak", false)]
    public async Task CreateStaffRejectsInvalidPasswordSelection(string? password, bool useDefaultPassword)
    {
        var admin = CreateAccount(Role.AdminRoleId, "Admin");
        using var unitOfWork = new TestUnitOfWork(admin);
        var service = new AccountManagementService(unitOfWork, new PasswordHasher(), TestConfiguration());
        var request = new CreateStaffAccountRequest("Staff A", "staff@example.com",
            "0900000000", "staff_a", password, "Nhân viên",
            new DateOnly(2026, 11, 5), useDefaultPassword);

        var result = await service.CreateStaffAccountAsync(admin.Id, request);

        Assert.Equal("ACCOUNT.INVALID_PASSWORD", result.Error?.Code);
        Assert.Null(unitOfWork.Auth.CreatedAccount);
    }

    [Fact]
    public async Task ManagerCannotCreateAdmin()
    {
        var manager = CreateAccount(Role.ManagerRoleId, "Manager");
        using var unitOfWork = new TestUnitOfWork(manager);
        var service = new AccountManagementService(unitOfWork, new PasswordHasher(), TestConfiguration());
        var request = new CreateInternalAccountRequest("Admin A", "admin@example.com",
            "0900000000", "admin_a", "Example123!", "Admin",
            new DateOnly(2026, 11, 5), "Admin");

        var result = await service.CreateInternalAccountAsync(manager.Id, request);

        Assert.Equal("ACCOUNT.FORBIDDEN", result.Error?.Code);
        Assert.Null(unitOfWork.Auth.CreatedAccount);
    }

    [Fact]
    public async Task DeactivatingStaffRevokesSessionsAndReactivationRestoresActive()
    {
        var admin = CreateAccount(Role.AdminRoleId, "Admin");
        var staff = CreateAccount(Role.StaffRoleId, "Staff");
        using var unitOfWork = new TestUnitOfWork(admin, staff);
        var service = new AccountManagementService(unitOfWork, new PasswordHasher(), TestConfiguration());

        var disabled = await service.ChangeStatusAsync(admin.Id, staff.Id,
            new ChangeAccountStatusRequest("Deactivated"));
        Assert.True(disabled.IsSuccess);
        Assert.Equal(AccountStatus.Deactivated, staff.Status);
        Assert.Equal(staff.Id, unitOfWork.Auth.SessionsRevokedFor);

        var enabled = await service.ChangeStatusAsync(admin.Id, staff.Id,
            new ChangeAccountStatusRequest("Active"));
        Assert.True(enabled.IsSuccess);
        Assert.Equal(AccountStatus.Active, staff.Status);
    }

    [Fact]
    public async Task ManagerCannotDeactivateManager()
    {
        var manager = CreateAccount(Role.ManagerRoleId, "Manager");
        var target = CreateAccount(Role.ManagerRoleId, "Manager");
        using var unitOfWork = new TestUnitOfWork(manager, target);
        var service = new AccountManagementService(unitOfWork, new PasswordHasher(), TestConfiguration());

        var result = await service.ChangeStatusAsync(manager.Id, target.Id,
            new ChangeAccountStatusRequest("Deactivated"));

        Assert.Equal("ACCOUNT.NOT_FOUND", result.Error?.Code);
        Assert.Equal(AccountStatus.Active, target.Status);
    }

    [Fact]
    public async Task ManagerCanUpdateStaffProfile()
    {
        var manager = CreateAccount(Role.ManagerRoleId, "Manager");
        var staff = CreateAccount(Role.StaffRoleId, "Staff");
        staff.EmployeeProfile = new EmployeeProfile { Id = staff.Id, JobTitle = "Cũ", HiredOn = new DateOnly(2026, 1, 1) };
        using var unitOfWork = new TestUnitOfWork(manager, staff);
        var service = new AccountManagementService(unitOfWork, new PasswordHasher(), TestConfiguration());

        var result = await service.UpdateEmployeeProfileAsync(manager.Id, staff.Id,
            new UpdateEmployeeProfileRequest("Tên mới", "0900000000", "Bán hàng", new DateOnly(2026, 2, 1)));

        Assert.True(result.IsSuccess);
        Assert.Equal("Tên mới", staff.FullName);
        Assert.Equal("Bán hàng", result.Data!.JobTitle);
    }

    [Fact]
    public async Task AdminCanReplaceStaffRoleAndRevokeSessions()
    {
        var admin = CreateAccount(Role.AdminRoleId, "Admin");
        var staff = CreateAccount(Role.StaffRoleId, "Staff");
        using var unitOfWork = new TestUnitOfWork(admin, staff);
        var service = new AccountManagementService(unitOfWork, new PasswordHasher(), TestConfiguration());

        var result = await service.UpdateRolesAsync(admin.Id, staff.Id,
            new UpdateAccountRolesRequest(["Manager"]));

        Assert.True(result.IsSuccess);
        Assert.Equal(["Manager"], result.Data!.Roles);
        Assert.Equal([Role.ManagerRoleId], staff.AccountRoles.Select(ar => ar.RoleId));
        Assert.Equal(staff.Id, unitOfWork.Auth.SessionsRevokedFor);
        Assert.True(unitOfWork.Committed);
    }

    [Fact]
    public async Task DelegatedRoleAssignmentCannotGrantMoreThanTheRequesterHolds()
    {
        var manager = CreateAccount(Role.ManagerRoleId, "Manager");
        var staff = CreateAccount(Role.StaffRoleId, "Staff");
        using var unitOfWork = new TestUnitOfWork(manager, staff);
        var custom = new Role { Code = "KeToan", Name = "Kế toán" };
        unitOfWork.Auth.Roles.Add(custom);
        unitOfWork.Auth.Permissions[manager.Id] = [PermissionCatalog.AccountsRoles, PermissionCatalog.SettlementsRead];
        unitOfWork.Auth.Permissions[custom.Id] = [PermissionCatalog.SettlementsManage];
        var service = new AccountManagementService(unitOfWork, new PasswordHasher(), TestConfiguration());

        foreach (var code in new[] { "Admin", "KeToan" })
            Assert.Equal("ACCOUNT.PRIVILEGE_EXCEEDED", (await service.UpdateRolesAsync(
                manager.Id, staff.Id, new UpdateAccountRolesRequest([code]))).Error?.Code);
        Assert.Equal("ACCOUNT.INVALID_ROLES", (await service.UpdateRolesAsync(
            manager.Id, staff.Id, new UpdateAccountRolesRequest(["Customer"]))).Error?.Code);
        Assert.Equal(Role.StaffRoleId, staff.AccountRoles.Single().RoleId);

        unitOfWork.Auth.Permissions[custom.Id] = [PermissionCatalog.SettlementsRead];
        var result = await service.UpdateRolesAsync(manager.Id, staff.Id, new UpdateAccountRolesRequest(["ketoan"]));
        Assert.Equal(["KeToan"], result.Data!.Roles);
        Assert.Equal(custom.Id, staff.AccountRoles.Single().RoleId);
    }

    [Fact]
    public async Task CreatingAnAccountWithACustomRoleNeedsTheRoleAssignmentPermission()
    {
        var manager = CreateAccount(Role.ManagerRoleId, "Manager");
        using var unitOfWork = new TestUnitOfWork(manager);
        var custom = new Role { Code = "KeToan", Name = "Kế toán" };
        unitOfWork.Auth.Roles.Add(custom);
        var service = new AccountManagementService(unitOfWork, new PasswordHasher(), TestConfiguration());
        var request = new CreateInternalAccountRequest("Kế toán A", "ketoan@example.com",
            "0900000000", "ketoan_a", "Example123!", "Kế toán", new DateOnly(2026, 11, 5), "KeToan");

        Assert.Equal("ACCOUNT.FORBIDDEN", (await service.CreateInternalAccountAsync(manager.Id, request)).Error?.Code);
        Assert.Null(unitOfWork.Auth.CreatedAccount);

        unitOfWork.Auth.Permissions[manager.Id] = [PermissionCatalog.AccountsRoles];
        Assert.Equal(["KeToan"], (await service.CreateInternalAccountAsync(manager.Id, request)).Data!.Roles);
        Assert.Equal(custom.Id, unitOfWork.Auth.CreatedAccount!.AccountRoles.Single().RoleId);
    }

    [Fact]
    public async Task AdminCannotRemoveLastActiveAdminRole()
    {
        var admin = CreateAccount(Role.AdminRoleId, "Admin");
        using var unitOfWork = new TestUnitOfWork(admin);
        var service = new AccountManagementService(unitOfWork, new PasswordHasher(), TestConfiguration());

        var result = await service.UpdateRolesAsync(admin.Id, admin.Id,
            new UpdateAccountRolesRequest(["Staff"]));

        Assert.Equal("ACCOUNT.LAST_ADMIN", result.Error?.Code);
        Assert.Equal(Role.AdminRoleId, admin.AccountRoles.Single().RoleId);
    }

    [Fact]
    public async Task AdminCannotAssignInternalRoleToCustomer()
    {
        var admin = CreateAccount(Role.AdminRoleId, "Admin");
        var customer = CreateAccount(Role.CustomerRoleId, "Customer");
        customer.AccountType = AccountType.Customer;
        using var unitOfWork = new TestUnitOfWork(admin, customer);
        var service = new AccountManagementService(unitOfWork, new PasswordHasher(), TestConfiguration());

        var result = await service.UpdateRolesAsync(admin.Id, customer.Id,
            new UpdateAccountRolesRequest(["Staff"]));

        Assert.Equal("ACCOUNT.ROLE_TYPE_MISMATCH", result.Error?.Code);
        Assert.Equal(Role.CustomerRoleId, customer.AccountRoles.Single().RoleId);
    }

    [Fact]
    public async Task AdminCanDemoteSelfWhenAnotherActiveAdminExists()
    {
        var admin = CreateAccount(Role.AdminRoleId, "Admin");
        var secondAdmin = CreateAccount(Role.AdminRoleId, "Admin");
        using var unitOfWork = new TestUnitOfWork(admin, secondAdmin);
        var service = new AccountManagementService(unitOfWork, new PasswordHasher(), TestConfiguration());

        var result = await service.UpdateRolesAsync(admin.Id, admin.Id,
            new UpdateAccountRolesRequest(["Staff"]));

        Assert.True(result.IsSuccess);
        Assert.Equal(Role.StaffRoleId, admin.AccountRoles.Single().RoleId);
        Assert.Equal(admin.Id, unitOfWork.Auth.SessionsRevokedFor);
    }

    [Fact]
    public async Task LockingStaffRevokesSessions()
    {
        var admin = CreateAccount(Role.AdminRoleId, "Admin");
        var staff = CreateAccount(Role.StaffRoleId, "Staff");
        using var unitOfWork = new TestUnitOfWork(admin, staff);
        var service = new AccountManagementService(unitOfWork, new PasswordHasher(), TestConfiguration());

        var result = await service.ChangeLockStatusAsync(admin.Id, staff.Id, new ChangeAccountLockRequest(true));

        Assert.True(result.IsSuccess);
        Assert.Equal(AccountStatus.Locked, staff.Status);
        Assert.Equal(staff.Id, unitOfWork.Auth.SessionsRevokedFor);
        Assert.True(unitOfWork.Committed);
    }

    [Fact]
    public async Task ManagerCannotLockAnotherManager()
    {
        var manager = CreateAccount(Role.ManagerRoleId, "Manager");
        var target = CreateAccount(Role.ManagerRoleId, "Manager");
        using var unitOfWork = new TestUnitOfWork(manager, target);
        var service = new AccountManagementService(unitOfWork, new PasswordHasher(), TestConfiguration());

        var result = await service.ChangeLockStatusAsync(manager.Id, target.Id, new ChangeAccountLockRequest(true));

        Assert.False(result.IsSuccess);
        Assert.Equal("ACCOUNT.NOT_FOUND", result.Error?.Code);
        Assert.Equal(AccountStatus.Active, target.Status);
        Assert.Null(unitOfWork.Auth.SessionsRevokedFor);
    }

    [Fact]
    public async Task AdminCannotLockOwnAccount()
    {
        var admin = CreateAccount(Role.AdminRoleId, "Admin");
        using var unitOfWork = new TestUnitOfWork(admin);
        var service = new AccountManagementService(unitOfWork, new PasswordHasher(), TestConfiguration());

        var result = await service.ChangeLockStatusAsync(admin.Id, admin.Id, new ChangeAccountLockRequest(true));

        Assert.False(result.IsSuccess);
        Assert.Equal("ACCOUNT.SELF_LOCK", result.Error?.Code);
        Assert.Equal(AccountStatus.Active, admin.Status);
    }

    private static Account CreateAccount(Guid roleId, string roleCode)
    {
        var account = new Account
        {
            Id = Guid.NewGuid(),
            AccountType = AccountType.Internal,
            Status = AccountStatus.Active,
            EmailVerifiedAt = DateTimeOffset.UtcNow
        };
        account.AccountRoles.Add(new AccountRole
        {
            AccountId = account.Id,
            RoleId = roleId,
            Role = new Role { Id = roleId, Code = roleCode }
        });
        return account;
    }

    private sealed class TestUnitOfWork(params Account[] accounts) : IUnitOfWork
    {
        public TestAuthRepository Auth { get; } = new(accounts);
        public IAuthRepository AuthRepository => Auth;
        public IProductRepository ProductRepository => throw new NotSupportedException();
        public IAppointmentRepository AppointmentRepository => throw new NotSupportedException();
        public INotificationRepository NotificationRepository => throw new NotSupportedException();
        public ICustomerProfileRepository CustomerProfileRepository => throw new NotSupportedException();
        public bool Committed { get; private set; }
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(1);
        public Task BeginTransactionAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task CommitTransactionAsync(CancellationToken cancellationToken = default)
        {
            Committed = true;
            return Task.CompletedTask;
        }
        public Task RollbackTransactionAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<bool> ReloadAccountAsync(Account account, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public void Dispose() { }
    }

    private sealed class TestAuthRepository(params Account[] accounts) : IAuthRepository
    {
        public Guid? SessionsRevokedFor { get; private set; }
        public Account? CreatedAccount { get; private set; }
        public Guid? LastRoleFilter { get; private set; }
        public List<AuditLog> AuditLogs { get; } = [];
        public List<Role> Roles { get; } =
        [
            new() { Id = Role.AdminRoleId, Code = "Admin" }, new() { Id = Role.ManagerRoleId, Code = "Manager" },
            new() { Id = Role.StaffRoleId, Code = "Staff" }, new() { Id = Role.CustomerRoleId, Code = "Customer" }
        ];
        /// <summary>Quyền theo mã tài khoản hoặc mã vai trò.</summary>
        public Dictionary<Guid, List<string>> Permissions { get; } = [];
        public Task<List<Role>> GetRolesAsync(CancellationToken cancellationToken = default) => Task.FromResult(Roles);
        public Task<List<string>> GetEffectivePermissionsAsync(Guid accountId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Permissions.GetValueOrDefault(accountId) ?? []);
        public Task<List<string>> GetRolePermissionCodesAsync(IReadOnlyCollection<Guid> roleIds, CancellationToken cancellationToken = default) =>
            Task.FromResult(roleIds.SelectMany(id => Permissions.GetValueOrDefault(id) ?? []).ToList());
        public Task<Account?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult(accounts.FirstOrDefault(a => a.Id == id));
        public Task LockAccountAsync(Guid accountId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task LockRoleAsync(Guid roleId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<int> CountActiveAdminsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(accounts.Count(a => a.Status == AccountStatus.Active
                && a.EmailVerifiedAt != null && a.AccountRoles.Any(ar => ar.RoleId == Role.AdminRoleId)));
        public Task<int> RevokeSessionsAsync(Guid accountId, DateTimeOffset revokedAt, CancellationToken cancellationToken = default)
        {
            SessionsRevokedFor = accountId;
            return Task.FromResult(1);
        }

        public Task<PagedResponse<Account>> GetPagedAccountsAsync(PagedRequest paging, string? search,
            AccountType? accountType, AccountStatus? status, bool staffOnly, Guid? roleId,
            CancellationToken cancellationToken = default)
        {
            LastRoleFilter = roleId;
            return Task.FromResult(new PagedResponse<Account>([], paging.Page, paging.PageSize, 0));
        }
        public Task<PagedResponse<AuditLog>> GetPagedAccountAuditLogsAsync(PagedRequest paging,
            Guid? accountId, CancellationToken cancellationToken = default)
        {
            var logs = AuditLogs.Where(log => accountId is null || log.EntityId == accountId.Value.ToString("D")).ToList();
            return Task.FromResult(new PagedResponse<AuditLog>(logs, paging.Page, paging.PageSize, logs.Count));
        }
        public void AddAuditLog(AuditLog auditLog) => AuditLogs.Add(auditLog);
        public Task<Account?> GetByEmailAsync(string email, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> ExistsEmailAsync(string email, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<Account?> GetByUsernameAsync(string username, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Account?> GetByPhoneAsync(string phone, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> ExistsUsernameAsync(string username, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<bool> ExistsPhoneAsync(string phone, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public void AddAccount(Account account) => CreatedAccount = account;
        public void ReplaceAccountRoles(Account account, IReadOnlyCollection<Guid> roleIds)
        {
            foreach (var role in account.AccountRoles.Where(ar => !roleIds.Contains(ar.RoleId)).ToList())
                account.AccountRoles.Remove(role);
            foreach (var roleId in roleIds.Where(id => account.AccountRoles.All(ar => ar.RoleId != id)))
                account.AccountRoles.Add(new AccountRole { AccountId = account.Id, RoleId = roleId });
        }
        public Task<OtpChallenge?> GetOtpChallengeByIdAsync(Guid challengeId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> CountOtpChallengesInWindowAsync(string normalizedEmail, DateTimeOffset windowStart,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OtpChallenge?> GetLatestOtpChallengeAsync(Guid accountId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<List<OtpChallenge>> GetActiveOtpChallengesAsync(Guid accountId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task ReloadChallengeAsync(OtpChallenge challenge, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public void AddOtpChallenge(OtpChallenge challenge) => throw new NotSupportedException();
        public Task<AuthSession?> GetSessionByIdAsync(Guid sessionId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public void AddSession(AuthSession session) => throw new NotSupportedException();
    }
}
