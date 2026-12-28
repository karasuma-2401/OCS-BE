using Hangfire;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Mvc;
using OCS.Api.Interfaces.Services;
using OCS.Api.Middleware;
using OCS.Api.Services;
using Scalar.AspNetCore;

namespace OCS.Api.Extensions;

public static class WebApplicationExtensions
{
    public static WebApplication UseOcsApi(this WebApplication app)
    {
        app.UseForwardedHeaders();
        app.UseExceptionHandler();
        app.UseStatusCodePages(async context =>
        {
            var service = context.HttpContext.RequestServices.GetRequiredService<IProblemDetailsService>();
            await service.WriteAsync(new ProblemDetailsContext
            {
                HttpContext = context.HttpContext,
                ProblemDetails = new ProblemDetails { Status = context.HttpContext.Response.StatusCode }
            });
        });

        if (app.Environment.IsDevelopment())
        {
            app.MapOpenApi();
            app.MapScalarApiReference();
        }

        app.UseCors(AuthenticationExtensions.CorsPolicyName);
        app.UseStaticFiles();

        if (!app.Environment.IsDevelopment())
        {
            app.UseHttpsRedirection();
        }

        app.UseAuthentication();
        app.UseAuthorization();
        app.UseMiddleware<CsrfValidationMiddleware>();
        app.MapControllers();
        app.MapHealthChecks("/api/health", new HealthCheckOptions
        {
            Predicate = registration => registration.Tags.Contains("ready"),
            ResponseWriter = HealthCheckResponseWriter.WriteAsync
        });
        app.MapHealthChecks("/api/health/live", new HealthCheckOptions
        {
            Predicate = _ => false,
            ResponseWriter = HealthCheckResponseWriter.WriteAsync
        });

        RegisterRecurringJobs(app.Configuration);
        return app;
    }

    private static void RegisterRecurringJobs(IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        try
        {
            RecurringJob.AddOrUpdate<IAppointmentReminderJob>(
                "appointment-reminder-job",
                job => job.ExecuteAsync(CancellationToken.None),
                "*/15 * * * *");
            RecurringJob.AddOrUpdate<ExpiryProcessingJob>(
                "consignment-expiry-job",
                job => job.ExecuteAsync(CancellationToken.None),
                "* * * * *");
            RecurringJob.AddOrUpdate<PayoutAutoCompletionJob>(
                "consignment-payout-auto-complete",
                job => job.ExecuteAsync(CancellationToken.None),
                "*/15 * * * *");
        }
        catch
        {
            // In environments without active database or tests, recurring job registration can be safely ignored
        }
    }
}
