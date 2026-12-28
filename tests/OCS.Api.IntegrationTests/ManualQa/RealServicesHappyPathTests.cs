using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using dotenv.net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OCS.Api.Consts;
using OCS.Api.Context;
using OCS.Api.Context.Interceptors;
using OCS.Api.Entities;
using OCS.Api.Interfaces.Services;
using OCS.Api.Services;

namespace OCS.Api.IntegrationTests;

[AttributeUsage(AttributeTargets.Method)]
public sealed class RealServicesQaFactAttribute : FactAttribute
{
    public RealServicesQaFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("OCS_REAL_QA_ENABLED") != "true")
            Skip = "Requires explicit dev/test authorization, a running local API, real-service settings and an OTP recipient.";
    }
}

public sealed class RealServicesHappyPathTests
{
    [RealServicesQaFact]
    public async Task NeonSmtpAndR2SupportTheCompleteConsignmentHappyPath()
    {
        var apiUrl = new Uri(Required("OCS_REAL_QA_API_URL"));
        Assert.True(apiUrl.IsLoopback, "Real-service QA is restricted to a local API instance.");
        var settings = DotEnv.Fluent().WithExceptions().WithEnvFiles(Required("OCS_REAL_QA_ENV_FILE")).Read();
        var connectionString = settings["ConnectionStrings__DefaultConnection"];
        var customerEmail = Required("OCS_REAL_QA_EMAIL");
        var otpFile = Required("OCS_REAL_QA_OTP_FILE");
        var resultsDirectory = Path.GetDirectoryName(otpFile)!;
        Directory.CreateDirectory(resultsDirectory);
        var runId = Guid.NewGuid().ToString("N")[..12];
        var password = "Qa!A1" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped<SystemAuditContext>();
        services.AddScoped<IAuditContext>(provider => provider.GetRequiredService<SystemAuditContext>());
        services.AddScoped<TimestampSaveChangesInterceptor>();
        services.AddScoped<AuditSaveChangesInterceptor>();
        services.AddSingleton<IPasswordHasher, PasswordHasher>();
        services.AddDbContext<AppDbContext>((provider, options) => options.UseNpgsql(connectionString)
            .AddInterceptors(provider.GetRequiredService<TimestampSaveChangesInterceptor>(), provider.GetRequiredService<AuditSaveChangesInterceptor>()));
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        scope.ServiceProvider.GetRequiredService<SystemAuditContext>().Initialize("RealServiceHappyPathSeed");
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());

        var brand = await db.Brands.FirstOrDefaultAsync(item => item.IsActive);
        if (brand is null) { brand = new Brand { Name = $"QA Brand {runId}", DefaultCommissionRate = 20 }; db.Brands.Add(brand); }
        var category = await db.Categories.FirstOrDefaultAsync(item => item.IsActive);
        if (category is null) { category = new Category { Name = $"QA Category {runId}" }; db.Categories.Add(category); }
        var location = await db.StorageLocations.FirstOrDefaultAsync(item => item.IsActive);
        if (location is null) { location = new StorageLocation { Code = $"QA-{runId}", Name = "QA Happy Path" }; db.StorageLocations.Add(location); }
        if (!await db.AppointmentTimeSlots.AnyAsync(item => item.IsActive))
            db.AppointmentTimeSlots.Add(new AppointmentTimeSlot { StartTime = new TimeOnly(9, 0), EndTime = new TimeOnly(10, 0), MaxCustomers = 10 });

        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
        var staff = CreateAccount("Staff", Role.StaffRoleId);
        var manager = CreateAccount("Manager", Role.ManagerRoleId);
        var accountIds = new[] { staff.Id, manager.Id };
        db.Accounts.AddRange(staff, manager);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        try
        {
            using var customerClient = Client();
            using var staffClient = Client();
            using var managerClient = Client();
            using (var ready = await customerClient.GetAsync("/api/health"))
                Assert.True(ready.IsSuccessStatusCode, await ready.Content.ReadAsStringAsync());

            var options = new HappyPathScenarioOptions(customerEmail, password, staff.Email!, manager.Email!, brand.Id, category.Id, location.Id);
            await ConsignmentHappyPathTests.RunScenarioAsync(customerClient, staffClient, managerClient, db, async email =>
            {
                await File.WriteAllTextAsync(Path.Combine(resultsDirectory, "qa-real-otp-request.json"),
                    JsonSerializer.Serialize(new { Email = email, RequestedAt = DateTimeOffset.UtcNow }));
                Console.WriteLine("REAL_QA_WAITING_FOR_EMAIL_OTP: enter the received 6-digit code in the configured ignored OTP file.");
                using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(4));
                while (!timeout.IsCancellationRequested)
                {
                    if (File.Exists(otpFile))
                    {
                        var code = (await File.ReadAllTextAsync(otpFile, timeout.Token)).Trim();
                        if (Regex.IsMatch(code, @"^\d{6}$")) { File.Delete(otpFile); return code; }
                    }
                    await Task.Delay(500, timeout.Token);
                }
                throw new TimeoutException("No registration OTP was supplied within four minutes.");
            }, options);

            var summary = await db.ConsignmentContracts.AsNoTracking().Where(item => item.Customer!.Account.Email == customerEmail)
                .Select(item => new
                {
                    item.Id,
                    item.ContractNumber,
                    item.Status,
                    Payouts = item.Payouts.Select(payout => new { payout.PayoutNumber, payout.TotalAmount, payout.Status, payout.CustomerConfirmedAt }).ToArray()
                })
                .ToArrayAsync();
            await File.WriteAllTextAsync(Path.Combine(resultsDirectory, "qa-real-services-result.json"), JsonSerializer.Serialize(summary));
        }
        finally
        {
            // Preserve financial history; retire only the two temporary internal accounts created by this run.
            using var cleanupScope = provider.CreateScope();
            cleanupScope.ServiceProvider.GetRequiredService<SystemAuditContext>().Initialize("RealServiceHappyPathCleanup");
            var cleanupDb = cleanupScope.ServiceProvider.GetRequiredService<AppDbContext>();
            foreach (var account in await cleanupDb.Accounts.Where(account => accountIds.Contains(account.Id)).ToListAsync())
                account.Status = AccountStatus.Deactivated;
            foreach (var session in await cleanupDb.AuthSessions.Where(session => accountIds.Contains(session.AccountId) && session.RevokedAt == null).ToListAsync())
                session.RevokedAt = DateTimeOffset.UtcNow;
            await cleanupDb.SaveChangesAsync();
        }

        HttpClient Client() => new(new HttpClientHandler()) { BaseAddress = apiUrl, Timeout = TimeSpan.FromSeconds(60) };
        Account CreateAccount(string role, Guid roleId)
        {
            var account = new Account
            {
                FullName = $"QA {role} {runId}",
                Username = $"qa_{role.ToLowerInvariant()}_{runId}",
                Email = $"qa.{role.ToLowerInvariant()}.{runId}@example.com",
                PhoneNumber = $"09{RandomNumberGenerator.GetInt32(10000000, 100000000)}",
                AccountType = AccountType.Internal,
                Status = AccountStatus.Active,
                EmailVerifiedAt = DateTimeOffset.UtcNow,
                PasswordHash = hasher.HashPassword(password)
            };
            account.EmployeeProfile = new EmployeeProfile { Id = account.Id, JobTitle = role };
            account.AccountRoles.Add(new AccountRole { AccountId = account.Id, RoleId = roleId });
            return account;
        }
    }

    private static string Required(string name) => Environment.GetEnvironmentVariable(name)
        ?? throw new InvalidOperationException($"Missing real-service QA setting: {name}");
}
