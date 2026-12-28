using Hangfire;
using Microsoft.Extensions.Logging;
using OCS.Api.Common;
using OCS.Api.Consts;
using OCS.Api.Entities;
using OCS.Api.Interfaces.Repositories;
using OCS.Api.Interfaces.Services;
using OCS.Api.Models.Notifications;

namespace OCS.Api.Services;

public sealed partial class AppointmentReminderJob(
    IUnitOfWork unitOfWork,
    INotificationService notificationService,
    ILogger<AppointmentReminderJob> logger,
    SystemAuditContext? auditContext = null) : IAppointmentReminderJob
{
    [DisableConcurrentExecution(timeoutInSeconds: 300)]
    public async Task ExecuteAsync(CancellationToken cancellationToken = default)
    {
        auditContext?.Initialize(nameof(AppointmentReminderJob), Guid.NewGuid().ToString("N"));

        var now = VietnamTime.Now().DateTime; // Vietnam local time UTC+7
        var today = DateOnly.FromDateTime(now);
        var windowStart = TimeOnly.FromDateTime(now);
        var windowEndDateTime = now.AddHours(2);
        var windowEnd = windowEndDateTime.Date > now.Date
            ? TimeOnly.MaxValue
            : TimeOnly.FromDateTime(windowEndDateTime);

        LogJobTriggered(logger, now, windowStart, windowEnd);

        var upcomingAppointments = await unitOfWork.AppointmentRepository.GetUpcomingAppointmentsForReminderAsync(
            today,
            windowStart,
            windowEnd,
            cancellationToken);

        if (upcomingAppointments.Count == 0)
        {
            LogNoPendingAppointments(logger);
            return;
        }

        var sentCount = 0;
        var dispatched = new List<Notification>();
        var utcNow = DateTimeOffset.UtcNow;

        foreach (var appointment in upcomingAppointments)
        {
            // Idempotency check: strictly skip if reminder was already sent
            if (appointment.ReminderSentAt.HasValue)
            {
                continue;
            }

            var startTimeStr = appointment.TimeSlot.StartTime.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
            var endTimeStr = appointment.TimeSlot.EndTime.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);

            var reminderNotice = NotificationHelper.Create(
                appointment.CustomerId,
                "Nhắc nhở: Lịch hẹn ký gửi sắp diễn ra",
                $"Quý khách có lịch hẹn ký gửi mã {appointment.TrackingNumber} vào khung giờ {startTimeStr} - {endTimeStr} hôm nay tại cửa hàng OCS. Quý khách vui lòng chuẩn bị quần áo và đến đúng giờ để được nhân viên tiếp nhận tốt nhất.",
                "Appointment",
                "/appointments",
                utcNow);

            // Persist the notification and ReminderSentAt atomically before pushing FCM.
            unitOfWork.NotificationRepository.Add(reminderNotice);
            appointment.ReminderSentAt = utcNow;
            appointment.UpdatedAt = utcNow;
            unitOfWork.AppointmentRepository.Update(appointment);
            dispatched.Add(reminderNotice);
            sentCount++;
        }

        if (sentCount > 0)
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await NotificationHelper.DispatchAllAsync(notificationService, dispatched, cancellationToken);
            LogRemindersSent(logger, sentCount);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "AppointmentReminderJob triggered at {Now} for appointments between {Start} and {End}")]
    private static partial void LogJobTriggered(ILogger logger, DateTime now, TimeOnly start, TimeOnly end);

    [LoggerMessage(Level = LogLevel.Information, Message = "No pending appointments need reminders at this time.")]
    private static partial void LogNoPendingAppointments(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Successfully sent reminders for {SentCount} appointments.")]
    private static partial void LogRemindersSent(ILogger logger, int sentCount);
}
