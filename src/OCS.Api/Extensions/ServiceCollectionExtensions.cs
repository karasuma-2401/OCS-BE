using System.Net;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using OCS.Api.Auditing;
using OCS.Api.Configuration;
using OCS.Api.Context;
using OCS.Api.Context.Interceptors;
using OCS.Api.Context.Seeds;
using OCS.Api.Interfaces.Repositories;
using OCS.Api.Interfaces.Services;
using OCS.Api.Repositories;
using OCS.Api.Services;

namespace OCS.Api.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddOcsApi(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddControllers();
        services.AddApiConventions();
        services.AddOpenApi();
        services.AddHttpContextAccessor();
        services.Configure<ForwardedHeadersOptions>(options =>
        {
            var addresses = (configuration.GetSection("ReverseProxy:KnownProxies").Get<string[]>() ?? [])
                .Where(address => !string.IsNullOrWhiteSpace(address)).ToArray();
            // An empty known-proxy list means the middleware would trust everyone, so disable it.
            options.ForwardedHeaders = addresses.Length == 0
                ? ForwardedHeaders.None
                : ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
            foreach (var address in addresses)
            {
                if (!IPAddress.TryParse(address, out var proxy))
                {
                    throw new InvalidOperationException("Invalid trusted reverse proxy address.");
                }

                options.KnownProxies.Add(proxy);
            }
        });
        services.AddScoped<SystemAuditContext>();
        services.AddScoped<IAuditContext, HttpAuditContext>();

        services
            .AddDatabase(configuration)
            .AddRepositories()
            .AddServices(configuration)
            .AddCaching(configuration)
            .AddBackgroundJobs(configuration)
            .AddObjectStorage(configuration)
            .AddJwtAuthentication(configuration)
            .AddCorsPolicy(configuration)
            .AddDependencyHealthChecks();

        return services;
    }

    public static IServiceCollection AddDatabase(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection");

        services.AddScoped<TimestampSaveChangesInterceptor>();
        services.AddScoped<AuditSaveChangesInterceptor>();

        services.AddDbContext<AppDbContext>((provider, options) =>
        {
            if (!string.IsNullOrWhiteSpace(connectionString))
            {
                options.UseNpgsql(connectionString);
            }

            options.AddInterceptors(
                provider.GetRequiredService<TimestampSaveChangesInterceptor>(),
                provider.GetRequiredService<AuditSaveChangesInterceptor>());
        });

        return services;
    }

    public static IServiceCollection AddRepositories(this IServiceCollection services)
    {
        services.AddScoped<IProductRepository, ProductRepository>();
        services.AddScoped<IAuthRepository, AuthRepository>();
        services.AddScoped<IAppointmentRepository, AppointmentRepository>();
        services.AddScoped<INotificationRepository, NotificationRepository>();
        services.AddScoped<ICustomerProfileRepository, CustomerProfileRepository>();
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        return services;
    }

    public static IServiceCollection AddServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddSingleton(TimeProvider.System);
        services.Configure<EmailOptions>(configuration.GetSection(EmailOptions.SectionName));
        services.Configure<OtpOptions>(configuration.GetSection(OtpOptions.SectionName));
        services.Configure<AuthOptions>(configuration.GetSection(AuthOptions.SectionName));
        services.Configure<FirebaseOptions>(configuration.GetSection(FirebaseOptions.SectionName));
        services.AddHttpClient("FcmClient");
        services.Configure<VietQrOptions>(configuration.GetSection(VietQrOptions.SectionName));

        var emailProvider = configuration["Email:Provider"];
        if (string.Equals(emailProvider, "TestSink", StringComparison.OrdinalIgnoreCase))
        {
            services.AddSingleton<TestInboxEmailSender>();
            services.AddSingleton<IEmailSender>(sp => sp.GetRequiredService<TestInboxEmailSender>());
        }
        else
        {
            services.AddScoped<IEmailSender, SmtpEmailSender>();
        }

        services.AddScoped<IOtpRateLimiter, OtpRateLimiter>();
        services.AddScoped<ILoginRateLimiter, LoginRateLimiter>();
        services.AddScoped<IOtpService, OtpService>();
        services.AddScoped<PasswordResetService>();
        services.AddScoped<AccountSecurityService>();
        services.AddScoped<IPasswordHasher, PasswordHasher>();
        services.AddScoped<ITokenService, TokenService>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IAccountManagementService, AccountManagementService>();
        services.AddScoped<IProductService, ProductService>();
        services.AddScoped<InventoryService>();
        services.AddScoped<CatalogService>();
        services.AddScoped<ExpiryProcessingService>();
        services.AddScoped<IncidentService>();
        services.AddScoped<SettlementService>();
        services.AddScoped<ReportService>();
        services.AddScoped<SystemConfigService>();
        services.AddScoped<AuditLogQueryService>();
        services.AddScoped<PayoutAutoCompletionJob>();
        services.AddScoped<ExpiryProcessingJob>();
        services.AddScoped<BuyoutService>();
        services.AddScoped<EarlyWithdrawalService>();
        services.AddScoped<IFcmService, FcmNotificationService>();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddScoped<IAppointmentService, AppointmentService>();
        services.AddScoped<IManagedTimeSlotService, ManagedTimeSlotService>();
        services.AddScoped<IBarcodeLabelTemplateService, BarcodeLabelTemplateService>();
        services.AddScoped<IContractService, ContractService>();
        services.AddScoped<IContractTemplateService, ContractTemplateService>();
        services.AddScoped<IConsignmentService, ConsignmentService>();
        services.AddScoped<ICustomerProfileService, CustomerProfileService>();
        services.AddScoped<CustomerWorkspaceService>();
        services.AddScoped<CustomerConsignmentService>();
        services.AddScoped<PrivateProductImageStore>();
        services.AddScoped<IPaymentGatewayAdapter, VietQrQuickLinkAdapter>();
        services.AddScoped<IVietQrPaymentService, VietQrPaymentService>();
        services.AddScoped<IPosService, PosService>();
        services.AddSingleton<IRemoteScannerSessionService, RemoteScannerSessionService>();
        services.AddScoped<IAppointmentReminderJob, AppointmentReminderJob>();
        services.AddScoped<DevelopmentDataSeeder>();
        services.AddScoped<ExpiryDemoSeeder>();

        services.AddAntiforgery(options =>
        {
            options.HeaderName = "X-XSRF-TOKEN";
            options.Cookie.Name = "ocs_antiforgery";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        });

        return services;
    }
}
