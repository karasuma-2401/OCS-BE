using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using OCS.Api.Auditing;
using OCS.Api.Configuration;
using OCS.Api.Consts;
using OCS.Api.Context;
using OCS.Api.Context.Interceptors;
using OCS.Api.Entities;
using OCS.Api.Interfaces.Services;
using OCS.Api.Interfaces.Repositories;
using OCS.Api.Repositories;
using OCS.Api.Services;

namespace OCS.Api.IntegrationTests;

public sealed class ConsignmentHappyPathTests
{
    [Fact]
    public async Task NewCustomerCanRegisterConsignSellAndConfirmReceiptThroughHttp()
    {
        await using var factory = new ConsignmentHappyPathFactory();
        await factory.SeedAsync();
        using var customer = factory.CreateClient(ClientOptions());
        using var staff = factory.CreateClient(ClientOptions());
        using var manager = factory.CreateClient(ClientOptions());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await RunScenarioAsync(customer, staff, manager, db, _ =>
        {
            var inbox = factory.Services.GetRequiredService<TestInboxEmailSender>();
            return Task.FromResult(Regex.Match(Assert.Single(inbox.SentMessages).Body, @"\b\d{6}\b").Value);
        });
    }

    internal static async Task RunScenarioAsync(HttpClient customer, HttpClient staff, HttpClient manager,
        AppDbContext db, Func<string, Task<string>> readOtpAsync, HappyPathScenarioOptions? options = null)
    {
        options ??= new($"consignor-{Guid.NewGuid():N}@example.com", ConsignmentHappyPathFactory.Password,
            "qa.staff@example.com", "qa.manager@example.com", ConsignmentHappyPathFactory.BrandId,
            ConsignmentHappyPathFactory.CategoryId, ConsignmentHappyPathFactory.LocationId);
        var customerEmail = options.CustomerEmail;
        var customerPhone = $"09{System.Security.Cryptography.RandomNumberGenerator.GetInt32(10000000, 100000000)}";

        // Start anonymously and use the real registration, OTP and cookie-session endpoints.
        using var anonymous = await customer.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        var registration = await SendAsync(customer, HttpMethod.Post, "/api/auth/register", new
        {
            fullName = "Nguyễn Ký Gửi",
            email = customerEmail,
            phoneNumber = customerPhone,
            password = options.Password
        });
        var code = await readOtpAsync(customerEmail);
        Assert.Equal(6, code.Length);
        await SendAsync(customer, HttpMethod.Post, "/api/auth/otp/verify", new
        {
            challengeId = registration.GetProperty("challengeId").GetGuid(),
            code,
            continuationToken = registration.GetProperty("continuationToken").GetString()
        });
        var login = await LoginAsync(customer, customerEmail, options.Password);
        var customerId = login.GetProperty("user").GetProperty("id").GetGuid();
        Assert.Contains("Customer", login.GetProperty("user").GetProperty("roles").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal(customerId, (await GetAsync(customer, "/api/auth/me")).GetProperty("user").GetProperty("id").GetGuid());

        var appointmentDate = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7)).AddDays(1);
        var slots = await GetAsync(customer, $"/api/appointments/available-slots?date={appointmentDate:yyyy-MM-dd}");
        var slot = slots.EnumerateArray().First(item => item.GetProperty("isAvailable").GetBoolean());
        var appointment = await SendAsync(customer, HttpMethod.Post, "/api/appointments", new
        {
            appointmentDate,
            timeSlotId = slot.GetProperty("id").GetGuid(),
            estimatedItemCount = 1
        });
        var appointmentId = appointment.GetProperty("id").GetGuid();
        Assert.Equal("Scheduled", appointment.GetProperty("status").GetString());
        Assert.Equal(appointmentId, Assert.Single((await GetAsync(customer, "/api/appointments/my-history")).EnumerateArray()).GetProperty("id").GetGuid());

        await LoginAsync(staff, options.StaffEmail, options.Password);
        await LoginAsync(manager, options.ManagerEmail, options.Password);
        await SendAsync(staff, HttpMethod.Patch, $"/api/appointments/{appointmentId}/status", new { status = "CheckedIn" });
        var reception = await SendAsync(staff, HttpMethod.Post, $"/api/appointments/{appointmentId}/start-reception", new { });
        Assert.Equal(customerId, reception.GetProperty("customerId").GetGuid());

        // Staff adds the new customer's recipient details through the same endpoint as the reception UI.
        var profile = await GetAsync(staff, $"/api/contracts/customers/{customerId}");
        await SendAsync(staff, HttpMethod.Put, $"/api/contracts/customers/{customerId}", new
        {
            version = profile.GetProperty("version").GetUInt32(),
            profileVersion = profile.GetProperty("profileVersion").GetUInt32(),
            email = customerEmail,
            address = "123 Đường Kiểm Thử",
            bankCode = "VCB",
            bankAccountNumber = "123456789",
            bankAccountHolderName = "NGUYEN KY GUI"
        });
        var template = await GetAsync(staff, "/api/consignments/reception-template");
        var contract = await SendAsync(staff, HttpMethod.Post, "/api/consignments/reception", new
        {
            appointmentId,
            intakeType = "Consignment",
            actualItemCount = 1,
            termDays = 60,
            expiryHandling = "Return",
            templateVersion = template.GetProperty("version").GetGuid(),
            earlyWithdrawalFeeRate = template.GetProperty("earlyWithdrawalFeeRate").GetDecimal(),
            signature = new { contentType = "image/png", data = ConsignmentHappyPathFactory.PngBase64 },
            customerInfo = new
            {
                fullName = "Nguyễn Ký Gửi",
                phoneNumber = customerPhone,
                email = customerEmail,
                address = "123 Đường Kiểm Thử",
                bankCode = "VCB",
                bankAccountNumber = "123456789",
                bankAccountHolderName = "NGUYEN KY GUI"
            },
            items = new[] { new
            {
                name = "Áo khoác QA", categoryId = options.CategoryId,
                brandId = options.BrandId, size = "M", conditionPercentage = 95,
                approvalStatus = "Approved", listedPrice = 1000000m, commissionRate = 20m
            } }
        });
        var contractId = contract.GetProperty("contractId").GetGuid();
        var product = Assert.Single(contract.GetProperty("createdProducts").EnumerateArray());
        var productId = product.GetProperty("id").GetGuid();
        Assert.Equal(800000m, contract.GetProperty("totalCustomerPayout").GetDecimal());
        Assert.Equal("Completed", (await GetAsync(customer, $"/api/appointments/{appointmentId}")).GetProperty("status").GetString());

        var detail = await GetAsync(staff, $"/api/inventory/{productId}");
        Assert.Equal("PendingProcessing", detail.GetProperty("product").GetProperty("status").GetString());
        var located = await SendAsync(staff, HttpMethod.Put, $"/api/inventory/{productId}/location", new
        {
            expectedVersion = detail.GetProperty("product").GetProperty("version").GetGuid(),
            locationId = options.LocationId
        });
        var offered = await SendAsync(staff, HttpMethod.Post, $"/api/inventory/{productId}/offer", new
        {
            expectedVersion = located.GetProperty("version").GetGuid()
        });
        Assert.Equal("OnSale", offered.GetProperty("status").GetString());
        var lookup = await GetAsync(staff, $"/api/pos/lookup/{product.GetProperty("barcode").GetString()}");
        Assert.True(lookup.GetProperty("canAddToCart").GetBoolean());
        var invoice = await SendAsync(staff, HttpMethod.Post, "/api/pos/checkout/cash", new
        {
            productIds = new[] { productId },
            cashGiven = 1000000m
        });
        Assert.Equal(1000000m, invoice.GetProperty("totalAmount").GetDecimal());
        Assert.Equal(0m, invoice.GetProperty("changeAmount").GetDecimal());

        var preview = await GetAsync(manager, $"/api/settlements/contracts/{contractId}/preview");
        Assert.Equal(JsonValueKind.Null, preview.GetProperty("blockReason").ValueKind);
        Assert.Equal(800000m, preview.GetProperty("totalAmount").GetDecimal());
        var payout = await SendAsync(manager, HttpMethod.Post, $"/api/settlements/contracts/{contractId}/payouts", new
        {
            serviceFee = 0m,
            serviceFeeDescription = (string?)null
        });
        var payoutId = payout.GetProperty("id").GetGuid();
        Assert.Equal("Pending", payout.GetProperty("status").GetString());
        Assert.Equal("VCB", payout.GetProperty("bankCode").GetString());
        Assert.Equal("123456789", payout.GetProperty("bankAccountNumber").GetString());
        var approved = await SendAsync(manager, HttpMethod.Post, $"/api/settlements/payouts/{payoutId}/approve", new { });
        Assert.Equal("Approved", approved.GetProperty("status").GetString());

        // Upload and proof retrieval use the real controllers in both test hosts.
        await SetCsrfAsync(manager);
        using var image = new ByteArrayContent(Convert.FromBase64String(ConsignmentHappyPathFactory.PngBase64));
        image.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        using var uploadBody = new MultipartFormDataContent { { image, "file", "qa-transfer.png" } };
        using var uploadResponse = await manager.PostAsync("/api/storage/upload?folder=inspections", uploadBody);
        var upload = await ReadSuccessAsync(uploadResponse);
        var proofPath = new Uri(upload.GetProperty("url").GetString()!, UriKind.Absolute).AbsolutePath;
        var transferred = await SendAsync(manager, HttpMethod.Post, $"/api/settlements/payouts/{payoutId}/transfer", new
        {
            proofUrl = proofPath,
            bankTransactionReference = "QA-SIMULATED-TRANSFER-001"
        });
        Assert.Equal("Transferred", transferred.GetProperty("status").GetString());
        var customerPayout = Assert.Single((await GetAsync(customer, "/api/customer/payouts")).EnumerateArray());
        Assert.Equal(payoutId, customerPayout.GetProperty("id").GetGuid());
        Assert.Equal(800000m, customerPayout.GetProperty("totalAmount").GetDecimal());
        using var proofResponse = await customer.GetAsync($"/api/customer/payouts/{payoutId}/proof");
        Assert.Equal(HttpStatusCode.OK, proofResponse.StatusCode);
        Assert.Equal(Convert.FromBase64String(ConsignmentHappyPathFactory.PngBase64), await proofResponse.Content.ReadAsByteArrayAsync());

        var completed = await SendAsync(customer, HttpMethod.Post, $"/api/customer/payouts/{payoutId}/confirm-received", new { });
        Assert.Equal("Completed", completed.GetProperty("status").GetString());
        Assert.NotEqual(JsonValueKind.Null, completed.GetProperty("customerConfirmedAt").ValueKind);
        var tracking = Assert.Single((await GetAsync(customer, "/api/customers/me/consignments")).EnumerateArray());
        Assert.Equal(contractId, tracking.GetProperty("contractId").GetGuid());
        Assert.Equal("Completed", tracking.GetProperty("status").GetString());
        Assert.Equal(800000m, tracking.GetProperty("settledAmount").GetDecimal());
        Assert.Equal("Sold", Assert.Single(tracking.GetProperty("products").EnumerateArray()).GetProperty("status").GetString());

        var invoiceId = invoice.GetProperty("invoiceId").GetGuid();
        var transactions = await db.FinancialTransactions.AsNoTracking()
            .Where(x => x.SaleInvoiceId == invoiceId || x.PayoutId == payoutId).ToArrayAsync();
        Assert.Equal(2, transactions.Length);
        Assert.Equal(1000000m, Assert.Single(transactions, x => x.Type == FinancialTransactionType.Income).Amount);
        Assert.Equal(800000m, Assert.Single(transactions, x => x.Type == FinancialTransactionType.Expense).Amount);
        Assert.True(await db.Notifications.AnyAsync(x => x.RecipientAccountId == customerId && x.Link == $"/my-payouts?id={payoutId}"));
        Assert.True(await db.AuditLogs.AnyAsync(x => x.EntityId == payoutId.ToString() && x.Action == "ConfirmReceived"));
    }

    private static WebApplicationFactoryClientOptions ClientOptions() => new() { BaseAddress = new Uri("https://localhost") };

    private static Task<JsonElement> LoginAsync(HttpClient client, string email, string password) =>
        SendAsync(client, HttpMethod.Post, "/api/auth/login", new { email, password });

    private static async Task SetCsrfAsync(HttpClient client)
    {
        var token = await GetAsync(client, "/api/auth/csrf");
        client.DefaultRequestHeaders.Remove("X-XSRF-TOKEN");
        client.DefaultRequestHeaders.Add("X-XSRF-TOKEN", token.GetProperty("token").GetString());
    }

    private static async Task<JsonElement> SendAsync(HttpClient client, HttpMethod method, string path, object body)
    {
        await SetCsrfAsync(client);
        using var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(body) };
        using var response = await client.SendAsync(request);
        return await ReadSuccessAsync(response);
    }

    private static async Task<JsonElement> GetAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        return await ReadSuccessAsync(response);
    }

    private static async Task<JsonElement> ReadSuccessAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{response.RequestMessage?.Method} {response.RequestMessage?.RequestUri}: {(int)response.StatusCode} {body}");
        return JsonSerializer.Deserialize<JsonElement>(body);
    }
}

internal sealed record HappyPathScenarioOptions(string CustomerEmail, string Password, string StaffEmail,
    string ManagerEmail, Guid BrandId, Guid CategoryId, Guid LocationId);

// A reusable, isolated host: never loads .env, starts background jobs, or connects to real services.
public sealed class ConsignmentHappyPathFactory : WebApplicationFactory<Program>
{
    public const string Password = "QaPassword123@";
    public const string PngBase64 = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";
    public static readonly Guid SlotId = Guid.Parse("51000000-0000-0000-0000-000000000001");
    public static readonly Guid BrandId = Guid.Parse("51000000-0000-0000-0000-000000000002");
    public static readonly Guid CategoryId = Guid.Parse("51000000-0000-0000-0000-000000000003");
    public static readonly Guid LocationId = Guid.Parse("51000000-0000-0000-0000-000000000004");
    private const string JwtKey = "qa-only-jwt-key-with-at-least-32-bytes";
    private readonly string _databaseName = $"happy-path-{Guid.NewGuid()}";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureLogging(logging => logging.ClearProviders().AddConsole().SetMinimumLevel(LogLevel.Error));
        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = "",
            ["Redis:ConnectionString"] = "",
            ["R2:ServiceUrl"] = "",
            ["R2:BucketName"] = "qa-only",
            ["Email:Provider"] = "TestSink",
            ["Firebase:ProjectId"] = "",
            ["Jwt:Issuer"] = "qa",
            ["Jwt:Audience"] = "qa",
            ["Jwt:Key"] = JwtKey
        }));
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
            services.RemoveAll<AppDbContext>();
            services.AddDbContext<AppDbContext>((provider, options) => options.UseInMemoryDatabase(_databaseName)
                .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .AddInterceptors(provider.GetRequiredService<TimestampSaveChangesInterceptor>(), provider.GetRequiredService<AuditSaveChangesInterceptor>()));
            services.RemoveAll<IEmailSender>();
            services.RemoveAll<IAuthRepository>();
            services.AddScoped<IAuthRepository>(provider =>
            {
                var proxy = DispatchProxy.Create<IAuthRepository, InMemoryAuthRepository>();
                ((InMemoryAuthRepository)(object)proxy).Target = new AuthRepository(provider.GetRequiredService<AppDbContext>());
                return proxy;
            });
            services.AddSingleton<TestInboxEmailSender>();
            services.AddSingleton<IEmailSender>(provider => provider.GetRequiredService<TestInboxEmailSender>());
            services.Configure<OtpOptions>(options => options.SecretKey = JwtKey);
            services.AddSingleton(DispatchProxy.Create<IAmazonS3, MemoryObjectStore>());
            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                options.TokenValidationParameters.ValidIssuer = "qa";
                options.TokenValidationParameters.ValidAudience = "qa";
                options.TokenValidationParameters.IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(JwtKey));
            });
        });
    }

    public async Task SeedAsync(IServiceProvider? services = null)
    {
        using var scope = (services ?? Services).CreateScope();
        scope.ServiceProvider.GetRequiredService<SystemAuditContext>().Initialize("HappyPathSeed");
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
        foreach (var (email, phone, name, role) in new[]
        {
            ("qa.staff@example.com", "0900000001", "QA Staff", Role.StaffRoleId),
            ("qa.manager@example.com", "0900000002", "QA Manager", Role.ManagerRoleId)
        })
        {
            var account = new Account
            {
                FullName = name,
                Email = email,
                PhoneNumber = phone,
                AccountType = AccountType.Internal,
                Username = email[..email.IndexOf('@', StringComparison.Ordinal)],
                Status = AccountStatus.Active,
                EmailVerifiedAt = DateTimeOffset.UtcNow,
                PasswordHash = hasher.HashPassword(Password),
                EmployeeProfile = new EmployeeProfile()
            };
            account.EmployeeProfile.Id = account.Id;
            account.AccountRoles.Add(new AccountRole { AccountId = account.Id, RoleId = role });
            db.Accounts.Add(account);
        }
        db.AppointmentTimeSlots.Add(new AppointmentTimeSlot { Id = SlotId, StartTime = new TimeOnly(9, 0), EndTime = new TimeOnly(10, 0), MaxCustomers = 10 });
        db.Brands.Add(new Brand { Id = BrandId, Name = "QA Brand", DefaultCommissionRate = 20m });
        db.Categories.Add(new Category { Id = CategoryId, Name = "Áo khoác" });
        db.StorageLocations.Add(new StorageLocation { Id = LocationId, Code = "QA-A1", Name = "Kệ QA" });
        db.ContractTemplates.Add(new ContractTemplate { Id = 1 });
        await db.SaveChangesAsync();
    }

    public class MemoryObjectStore : DispatchProxy
    {
        private readonly Dictionary<string, (byte[] Content, string ContentType)> _objects = new();

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            return targetMethod?.Name switch
            {
                nameof(IAmazonS3.PutObjectAsync) when args?[0] is PutObjectRequest request => PutAsync(request),
                nameof(IAmazonS3.GetObjectAsync) when args?[0] is GetObjectRequest request => GetAsync(request),
                nameof(IDisposable.Dispose) => null,
                _ => throw new NotSupportedException(targetMethod?.Name)
            };
        }

        private async Task<PutObjectResponse> PutAsync(PutObjectRequest request)
        {
            using var memory = new MemoryStream();
            await request.InputStream.CopyToAsync(memory);
            _objects[request.Key] = (memory.ToArray(), request.ContentType);
            return new PutObjectResponse { HttpStatusCode = HttpStatusCode.OK };
        }

        private Task<GetObjectResponse> GetAsync(GetObjectRequest request)
        {
            if (!_objects.TryGetValue(request.Key, out var value))
                throw new AmazonS3Exception("QA object not found") { StatusCode = HttpStatusCode.NotFound };
            var response = new GetObjectResponse { ResponseStream = new MemoryStream(value.Content), ContentLength = value.Content.Length };
            response.Headers.ContentType = value.ContentType;
            return Task.FromResult(response);
        }
    }

    // PostgreSQL row locks have no equivalent in InMemory; all reads/writes still use the real repository.
    public class InMemoryAuthRepository : DispatchProxy
    {
        public required IAuthRepository Target { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod?.Name switch
        {
            nameof(IAuthRepository.LockAccountAsync) or nameof(IAuthRepository.LockRoleAsync) => Task.CompletedTask,
            _ => targetMethod!.Invoke(Target, args)
        };
    }

}
