using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OCS.Api.Consts;
using OCS.Api.Context;
using OCS.Api.Controllers;
using OCS.Api.Entities;

namespace OCS.Api.IntegrationTests;

public sealed class ProfileControllerTests
{
    private static (AppDbContext Db, ProfileController Controller, Account User, AuthSession Current) Create()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var user = new Account { FullName = "Original", PhoneNumber = "0912345678", AccountType = AccountType.Customer, Status = AccountStatus.Active, PhoneVerifiedAt = DateTimeOffset.UtcNow };
        var current = new AuthSession { Account = user, AccountId = user.Id, ExpiresAt = DateTimeOffset.UtcNow.AddHours(2) };
        db.Accounts.Add(user); db.AuthSessions.Add(current); db.SaveChanges();
        var controller = new ProfileController(db, TimeProvider.System) { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()), new Claim("sid", current.Id.ToString())], "test")) } } };
        return (db, controller, user, current);
    }

    [Fact]
    public async Task UpdatePreservesBankAndClearsPhoneVerificationOnlyWhenChanged()
    {
        var (db, controller, user, _) = Create(); await using var cleanup = db;
        var profile = new CustomerProfile { Id = user.Id, Account = user, BankCode = "VCB", BankAccountNumber = "123" };
        db.CustomerProfiles.Add(profile); await db.SaveChangesAsync();
        Assert.IsType<OkObjectResult>(await controller.Update(new(" New Name ", "0987654321"), default));
        Assert.Equal("New Name", user.FullName); Assert.Null(user.PhoneVerifiedAt);
        Assert.Equal("VCB", profile.BankCode); Assert.Equal("123", profile.BankAccountNumber);
    }

    [Fact]
    public async Task UpdateRejectsDuplicatePhoneAndInvalidName()
    {
        var (db, controller, user, _) = Create(); await using var cleanup = db;
        db.Accounts.Add(new Account { FullName = "Other", PhoneNumber = "0987654321", AccountType = AccountType.Customer }); await db.SaveChangesAsync();
        Assert.Equal(409, Assert.IsType<ObjectResult>(await controller.Update(new("New", "0987654321"), default)).StatusCode);
        Assert.Equal(400, Assert.IsType<ObjectResult>(await controller.Update(new("  ", "0912345678"), default)).StatusCode);
        Assert.Equal("Original", user.FullName);
    }

    [Fact]
    public async Task SessionRevocationCannotAffectAnotherAccountOrCurrentSession()
    {
        var (db, controller, user, current) = Create(); await using var cleanup = db;
        var other = new AuthSession { AccountId = Guid.NewGuid(), ExpiresAt = DateTimeOffset.UtcNow.AddHours(1) };
        var own = new AuthSession { AccountId = user.Id, ExpiresAt = DateTimeOffset.UtcNow.AddHours(1) };
        var expired = new AuthSession { AccountId = user.Id, ExpiresAt = DateTimeOffset.UtcNow.AddHours(-1) };
        db.AuthSessions.AddRange(other, own, expired); await db.SaveChangesAsync();
        Assert.IsType<NotFoundResult>(await controller.Revoke(other.Id, default));
        Assert.Equal(400, Assert.IsType<ObjectResult>(await controller.Revoke(current.Id, default)).StatusCode);
        var list = JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(await controller.Sessions(default)).Value);
        Assert.Equal(2, list.GetArrayLength());
        Assert.True(list[0].GetProperty("IsCurrent").GetBoolean());
        Assert.IsType<NoContentResult>(await controller.Revoke(own.Id, default));
        Assert.NotNull(own.RevokedAt); Assert.Null(other.RevokedAt); Assert.Null(current.RevokedAt);
    }

    [Fact]
    public async Task SummaryOnlyCountsOwnPendingAndApprovedPayouts()
    {
        var (db, controller, user, _) = Create(); await using var cleanup = db;
        var own = new ConsignmentContract { CustomerId = user.Id };
        var other = new ConsignmentContract { CustomerId = Guid.NewGuid() };
        db.ConsignmentContracts.AddRange(own, other);
        db.Payouts.AddRange(
            new Payout { ConsignmentContract = own, TotalAmount = 100, Status = PayoutStatus.Pending },
            new Payout { ConsignmentContract = own, TotalAmount = 200, Status = PayoutStatus.Approved },
            new Payout { ConsignmentContract = own, TotalAmount = 500, Status = PayoutStatus.Transferred },
            new Payout { ConsignmentContract = other, TotalAmount = 999, Status = PayoutStatus.Pending });
        await db.SaveChangesAsync();
        var data = JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(await controller.Summary(default)).Value);
        Assert.Equal(300, data.GetProperty("pendingPayout").GetDecimal());
        Assert.Equal(0, data.GetProperty("upcomingAppointments").GetInt32());
    }
}
