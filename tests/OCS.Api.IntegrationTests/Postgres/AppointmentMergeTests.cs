using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using OCS.Api.Authorization;
using OCS.Api.Consts;
using OCS.Api.Controllers;
using OCS.Api.Entities;
using OCS.Api.Interfaces.Repositories;
using OCS.Api.Models.Appointments;
using OCS.Api.Repositories;
using OCS.Api.Services;

namespace OCS.Api.IntegrationTests;

public sealed class AppointmentMergeTests
{
    [Theory]
    [InlineData(nameof(AppointmentsController.GetAppointments), PermissionCatalog.AppointmentsStaffRead)]
    [InlineData(nameof(AppointmentsController.UpdateStatus), PermissionCatalog.AppointmentsStaffUpdate)]
    [InlineData(nameof(AppointmentsController.StartReception), PermissionCatalog.AppointmentsStaffReception)]
    public void StaffOperationsRequireTheirPermission(string action, string permission)
    {
        var method = typeof(AppointmentsController).GetMethod(action)!;
        Assert.Equal(permission, Assert.Single(method.GetCustomAttributes<AuthorizeAttribute>()).Policy);
    }

    [Fact]
    public void StatusRequestAcceptsFrontendStringEnum()
    {
        var request = JsonSerializer.Deserialize<UpdateAppointmentStatusRequest>("{\"Status\":\"CheckedIn\"}");
        Assert.NotNull(request);
        Assert.Equal(AppointmentStatus.CheckedIn, request.Status);
    }

    [PostgresFact]
    public async Task BookingAndNotificationCommitTogether()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var context = database.Context();
        var account = new Account { Id = Guid.NewGuid(), FullName = "Test customer", PhoneNumber = "0901234567", AccountType = AccountType.Customer };
        context.CustomerProfiles.Add(new CustomerProfile { Id = account.Id, Account = account });
        var slot = new AppointmentTimeSlot { Id = Guid.NewGuid(), StartTime = new TimeOnly(0, 1), EndTime = new TimeOnly(0, 2), MaxCustomers = 3 };
        context.AppointmentTimeSlots.Add(slot);
        await context.SaveChangesAsync();

        using var unit = new UnitOfWork(context, new ProductRepository(context), new AuthRepository(context), new AppointmentRepository(context), new NotificationRepository(context), new CustomerProfileRepository(context));
        var request = new CreateAppointmentRequest { AppointmentDate = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7)).AddDays(1), TimeSlotId = slot.Id, EstimatedItemCount = 1 };
        var service = new AppointmentService(unit, new NotificationService(unit));
        var result = await service.CreateAsync(account.Id, request);
        Assert.True(result.IsSuccess);
        Assert.Equal(1, await context.Appointments.CountAsync());
        Assert.Equal(1, await context.Notifications.CountAsync());

        using var failingUnit = new UnitOfWork(context, new ProductRepository(context), new AuthRepository(context), new AppointmentRepository(context), new FailingNotificationRepository(), new CustomerProfileRepository(context));
        var failing = new AppointmentService(failingUnit, new NotificationService(failingUnit));
        await Assert.ThrowsAsync<InvalidOperationException>(() => failing.CreateAsync(account.Id, request));
        await using var verify = database.Context();
        Assert.Equal(1, await verify.Appointments.CountAsync());
        Assert.Equal(1, await verify.Notifications.CountAsync());
    }

    private sealed class FailingNotificationRepository : INotificationRepository
    {
        public void Add(Notification notification) => throw new InvalidOperationException("Simulated notification failure.");
        public void Update(Notification notification) => throw new NotSupportedException();
        public IAsyncEnumerable<Notification> ListForRecipient(Guid accountId, bool unreadOnly, string? category, int limit) => throw new NotSupportedException();
        public Task<int> GetUnreadCountAsync(Guid accountId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<Notification>> GetUnreadByRecipientAccountIdAsync(Guid accountId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Notification?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
