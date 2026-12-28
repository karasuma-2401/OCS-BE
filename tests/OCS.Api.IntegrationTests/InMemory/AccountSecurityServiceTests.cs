using System.Reflection;
using Microsoft.EntityFrameworkCore;
using OCS.Api.Consts;
using OCS.Api.Context;
using OCS.Api.Entities;
using OCS.Api.Interfaces.Repositories;
using OCS.Api.Interfaces.Services;
using OCS.Api.Models.Auth;
using OCS.Api.Repositories;
using OCS.Api.Services;

namespace OCS.Api.IntegrationTests;

public class AccountSecurityServiceTests
{
    public class AuthProxy : DispatchProxy
    {
        public AppDbContext Db { get; set; } = null!;
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name == nameof(IAuthRepository.LockAccountAsync)) return Task.CompletedTask;
            if (targetMethod.Name == nameof(IAuthRepository.RevokeSessionsAsync))
            {
                var sessions = Db.AuthSessions.Where(s => s.AccountId == (Guid)args![0]! && s.RevokedAt == null).ToList();
                foreach (var session in sessions) session.RevokedAt = (DateTimeOffset)args![1]!;
                return Task.FromResult(sessions.Count);
            }
            throw new NotSupportedException(targetMethod.Name);
        }
    }
    private sealed class Hasher : IPasswordHasher
    {
        public string HashPassword(string password) => "hash:" + password;
        public bool VerifyPassword(string password, string passwordHash) => passwordHash == HashPassword(password);
    }
    private static async Task<(AppDbContext Db, Account Account, AccountSecurityService Service)> CreateAsync(AccountType type = AccountType.Customer)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var account = new Account { Id = Guid.NewGuid(), AccountType = type, FullName = "Profile User", Email = "profile@example.com", PhoneNumber = "0912345678", PasswordHash = "hash:OldPassword123!", Status = AccountStatus.Active };
        db.Accounts.Add(account);
        db.CustomerProfiles.Add(new CustomerProfile { Id = account.Id, Account = account });
        db.AuthSessions.AddRange(new AuthSession { AccountId = account.Id, ExpiresAt = DateTimeOffset.UtcNow.AddHours(1) }, new AuthSession { AccountId = account.Id, ExpiresAt = DateTimeOffset.UtcNow.AddHours(2) });
        db.FcmDeviceTokens.Add(new FcmDeviceToken { AccountId = account.Id, Token = "device-token" });
        await db.SaveChangesAsync();
        var auth = DispatchProxy.Create<IAuthRepository, AuthProxy>();
        ((AuthProxy)(object)auth).Db = db;
        var uow = new UnitOfWork(db, null!, auth, null!, null!, null!);
        return (db, account, new AccountSecurityService(db, uow, new Hasher(), TimeProvider.System));
    }
    [Fact]
    public async Task PasswordChangeVerifiesCurrentPasswordAndRevokesEverySession()
    {
        var (db, account, service) = await CreateAsync();
        await using var cleanup = db;
        var wrong = await service.ChangePasswordAsync(account.Id, new("wrong", "NewPassword123!"), default);
        Assert.False(wrong.IsSuccess);
        Assert.Equal("hash:OldPassword123!", account.PasswordHash);
        Assert.All(db.AuthSessions, s => Assert.Null(s.RevokedAt));
        var result = await service.ChangePasswordAsync(account.Id, new("OldPassword123!", "NewPassword123!"), default);
        Assert.True(result.IsSuccess);
        Assert.Equal("hash:NewPassword123!", account.PasswordHash);
        Assert.All(db.AuthSessions, s => Assert.NotNull(s.RevokedAt));
        Assert.DoesNotContain("Password123", Assert.Single(db.AuditLogs).Changes);
    }
    [Fact]
    public async Task DeactivationPersistsSurveyWithoutPasswordsAndDisablesAccess()
    {
        var (db, account, service) = await CreateAsync();
        await using var cleanup = db;
        var result = await service.DeactivateAsync(account.Id, new("OldPassword123!", "privacy", "My feedback"), default);
        Assert.True(result.IsSuccess);
        Assert.Equal(AccountStatus.Deactivated, account.Status);
        Assert.Equal(CustomerStatus.Suspended, (await db.CustomerProfiles.SingleAsync()).Status);
        Assert.Empty(db.FcmDeviceTokens);
        Assert.All(db.AuthSessions, s => Assert.NotNull(s.RevokedAt));
        var log = Assert.Single(db.AuditLogs);
        Assert.Contains("privacy", log.Changes);
        Assert.Contains("My feedback", log.Changes);
        Assert.DoesNotContain("OldPassword", log.Changes);
        Assert.Single(db.Accounts);
    }
    [Theory]
    [InlineData("contract")]
    [InlineData("appointment")]
    [InlineData("buyout")]
    [InlineData("withdrawal")]
    public async Task UnfinishedActivityPreventsDeactivation(string activity)
    {
        var (db, account, service) = await CreateAsync();
        await using var cleanup = db;
        if (activity == "contract") db.ConsignmentContracts.Add(new ConsignmentContract { CustomerId = account.Id, Status = ConsignmentContractStatus.Active });
        if (activity == "appointment") db.Appointments.Add(new Appointment { CustomerId = account.Id, Status = AppointmentStatus.Scheduled });
        if (activity == "buyout") db.Buyouts.Add(new Buyout { CustomerId = account.Id, Status = BuyoutStatus.Approved });
        if (activity == "withdrawal") db.EarlyWithdrawals.Add(new EarlyWithdrawal { CustomerId = account.Id, Status = "Approved" });
        await db.SaveChangesAsync();
        var result = await service.DeactivateAsync(account.Id, new("OldPassword123!", "privacy", null), default);
        Assert.Equal("ACCOUNT.UNFINISHED_ACTIVITY", result.Error!.Code);
        Assert.Equal(AccountStatus.Active, account.Status);
        Assert.Empty(db.AuditLogs);
        Assert.All(db.AuthSessions, s => Assert.Null(s.RevokedAt));
    }
    [Fact]
    public async Task InternalAccountsCannotDeactivateThemselves()
    {
        var (db, account, service) = await CreateAsync(AccountType.Internal);
        await using var cleanup = db;
        var result = await service.DeactivateAsync(account.Id, new("OldPassword123!", "privacy", null), default);
        Assert.Equal("ACCOUNT.DELETION_FORBIDDEN", result.Error!.Code);
        Assert.Equal(AccountStatus.Active, account.Status);
    }
    [Fact]
    public async Task RepeatedWrongPasswordsAreRateLimited()
    {
        var (db, account, service) = await CreateAsync();
        await using var cleanup = db;
        for (var i = 0; i < 5; i++) await service.ChangePasswordAsync(account.Id, new("wrong", "NewPassword123!"), default);
        var result = await service.ChangePasswordAsync(account.Id, new("OldPassword123!", "NewPassword123!"), default);
        Assert.Equal("AUTH.RATE_LIMITED", result.Error!.Code);
    }

    [Fact]
    public async Task DeactivationRequiresPasswordAndOtherReasonDetails()
    {
        var (db, account, service) = await CreateAsync();
        await using var cleanup = db;
        var noDetails = await service.DeactivateAsync(account.Id, new("OldPassword123!", "other", "  "), default);
        Assert.Equal("ACCOUNT.REASON_REQUIRED", noDetails.Error!.Code);
        var wrongPassword = await service.DeactivateAsync(account.Id, new("wrong", "privacy", null), default);
        Assert.Equal("AUTH.PASSWORD_INCORRECT", wrongPassword.Error!.Code);
        Assert.Equal(AccountStatus.Active, account.Status);
        Assert.Empty(db.AuditLogs);
    }

    [Fact]
    public async Task UnsettledPaymentPreventsDeactivationEvenForACompletedContract()
    {
        var (db, account, service) = await CreateAsync();
        await using var cleanup = db;
        var contract = new ConsignmentContract { CustomerId = account.Id, Status = ConsignmentContractStatus.Completed };
        db.Payouts.Add(new Payout { ConsignmentContract = contract, Status = PayoutStatus.Transferred });
        await db.SaveChangesAsync();
        var result = await service.DeactivateAsync(account.Id, new("OldPassword123!", "privacy", null), default);
        Assert.Equal("ACCOUNT.UNFINISHED_ACTIVITY", result.Error!.Code);
        Assert.Equal(AccountStatus.Active, account.Status);
    }

    [Fact]
    public void SecurityEndpointsRequireAuthenticationAndDeactivationRequiresCustomerRole()
    {
        var change = typeof(OCS.Api.Controllers.AuthController).GetMethod("ChangePassword")!;
        Assert.NotNull(change.GetCustomAttribute<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>());
        var deactivate = typeof(OCS.Api.Controllers.AuthController).GetMethod("Deactivate")!;
        Assert.Equal("Customer", deactivate.GetCustomAttribute<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>()!.Roles);
        Assert.Null(deactivate.GetCustomAttribute<Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute>());
    }
}
