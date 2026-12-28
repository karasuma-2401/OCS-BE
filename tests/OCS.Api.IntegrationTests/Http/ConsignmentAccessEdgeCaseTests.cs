using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OCS.Api.Context;
using OCS.Api.Services;

namespace OCS.Api.IntegrationTests;

public sealed class ConsignmentAccessEdgeCaseTests
{
    [Fact]
    public async Task OtherCustomersAreIsolatedAndStaffCanReadButNotApproveOrDisbursePayouts()
    {
        await using var factory = new ConsignmentHappyPathFactory();
        await factory.SeedAsync();
        var options = new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") };
        using var owner = factory.CreateClient(options);
        using var outsider = factory.CreateClient(options);
        using var staff = factory.CreateClient(options);
        using var manager = factory.CreateClient(options);
        using var anonymous = factory.CreateClient(options);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var inbox = factory.Services.GetRequiredService<TestInboxEmailSender>();
        await ConsignmentHappyPathTests.RunScenarioAsync(owner, staff, manager, db,
            _ => Task.FromResult(Regex.Match(Assert.Single(inbox.SentMessages).Body, @"\b\d{6}\b").Value));
        var payout = await db.Payouts.AsNoTracking().SingleAsync();
        var product = await db.Products.AsNoTracking().SingleAsync();
        var contractId = payout.ConsignmentContractId;

        using var registration = await SendAsync(outsider, HttpMethod.Post, "/api/auth/register", new
        {
            fullName = "QA Other Customer",
            email = "qa.other@example.com",
            phoneNumber = "0900000099",
            password = ConsignmentHappyPathFactory.Password
        });
        registration.EnsureSuccessStatusCode();
        var challenge = await registration.Content.ReadFromJsonAsync<JsonElement>();
        using var verification = await SendAsync(outsider, HttpMethod.Post, "/api/auth/otp/verify", new
        {
            challengeId = challenge.GetProperty("challengeId").GetGuid(),
            continuationToken = challenge.GetProperty("continuationToken").GetString(),
            code = Regex.Match(inbox.SentMessages.Last().Body, @"\b\d{6}\b").Value
        });
        verification.EnsureSuccessStatusCode();
        using var login = await SendAsync(outsider, HttpMethod.Post, "/api/auth/login", new
        {
            email = "qa.other@example.com",
            password = ConsignmentHappyPathFactory.Password
        });
        login.EnsureSuccessStatusCode();

        foreach (var path in new[]
        {
            $"/api/customer/payouts/{payout.Id}", $"/api/customer/payouts/{payout.Id}/proof",
            $"/api/customers/me/consignments/{contractId}/document",
            $"/api/customers/me/consignments/{contractId}/products/{product.Id}"
        })
        {
            using var response = await outsider.GetAsync(path);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
        foreach (var action in new[] { "confirm-received", "dispute" })
        {
            using var response = await SendAsync(outsider, HttpMethod.Post, $"/api/customer/payouts/{payout.Id}/{action}", new { reason = "Không phải lệnh chi của tôi" });
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
        using var outsiderList = await outsider.GetAsync("/api/customer/payouts");
        Assert.Equal("[]", await outsiderList.Content.ReadAsStringAsync());

        foreach (var client in new[] { owner, outsider })
        {
            using var read = await client.GetAsync($"/api/settlements/payouts/{payout.Id}");
            Assert.Equal(HttpStatusCode.Forbidden, read.StatusCode);
            using var approve = await SendAsync(client, HttpMethod.Post, $"/api/settlements/payouts/{payout.Id}/approve", new { });
            Assert.Equal(HttpStatusCode.Forbidden, approve.StatusCode);
        }
        using var staffRead = await staff.GetAsync($"/api/settlements/payouts/{payout.Id}");
        Assert.Equal(HttpStatusCode.OK, staffRead.StatusCode);
        foreach (var (method, action, body) in new (HttpMethod, string, object)[]
        {
            (HttpMethod.Post, "approve", new { }),
            (HttpMethod.Post, "reject", new { reason = "Không hợp lệ" }),
            (HttpMethod.Put, "payment", new { bankCode = "ACB", bankAccountNumber = "1", bankAccountHolder = "A", reason = "Đổi" }),
            (HttpMethod.Put, "service-fee", new { serviceFee = 0, reason = "Đổi" }),
            (HttpMethod.Post, "transfer", new { proofUrl = "x", bankTransactionReference = "x" })
        })
        {
            using var response = await SendAsync(staff, method, $"/api/settlements/payouts/{payout.Id}/{action}", body);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
        // Staff reaches payout creation: this contract is already settled, so the state check answers, not authorization.
        using var staffCreate = await SendAsync(staff, HttpMethod.Post, $"/api/settlements/contracts/{contractId}/payouts", new { serviceFee = 0 });
        Assert.Equal(HttpStatusCode.Conflict, staffCreate.StatusCode);
        using var staffCreateWithFee = await SendAsync(staff, HttpMethod.Post, $"/api/settlements/contracts/{contractId}/payouts",
            new { serviceFee = 1000, serviceFeeDescription = "Phí" });
        Assert.Equal(HttpStatusCode.Forbidden, staffCreateWithFee.StatusCode);
        Assert.Contains("SETTLEMENT.SERVICE_FEE_FORBIDDEN", await staffCreateWithFee.Content.ReadAsStringAsync());
        using var managerCreateWithFee = await SendAsync(manager, HttpMethod.Post, $"/api/settlements/contracts/{contractId}/payouts",
            new { serviceFee = 1000, serviceFeeDescription = "Phí" });
        Assert.Equal(HttpStatusCode.Conflict, managerCreateWithFee.StatusCode);
        using var anonymousRead = await anonymous.GetAsync($"/api/customer/payouts/{payout.Id}");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousRead.StatusCode);

        // A valid authenticated cookie alone must not authorize a mutation without CSRF.
        owner.DefaultRequestHeaders.Remove("X-XSRF-TOKEN");
        using var missingCsrf = await owner.PostAsJsonAsync($"/api/customer/payouts/{payout.Id}/confirm-received", new { });
        Assert.Equal(HttpStatusCode.Forbidden, missingCsrf.StatusCode);
        Assert.Contains("AUTH.CSRF_INVALID", await missingCsrf.Content.ReadAsStringAsync());

        using var lateDispute = await SendAsync(owner, HttpMethod.Post, $"/api/customer/payouts/{payout.Id}/dispute", new { reason = "Đã hoàn tất" });
        Assert.Equal(HttpStatusCode.Conflict, lateDispute.StatusCode);
        using var repeatConfirmation = await SendAsync(owner, HttpMethod.Post, $"/api/customer/payouts/{payout.Id}/confirm-received", new { });
        Assert.Equal(HttpStatusCode.OK, repeatConfirmation.StatusCode);

        db.ChangeTracker.Clear();
        Assert.Single(await db.FinancialTransactions.Where(x => x.PayoutId == payout.Id).ToListAsync());
        Assert.Equal(1, await db.AuditLogs.CountAsync(x => x.Action == "ConfirmReceived" && x.EntityId == payout.Id.ToString()));
        Assert.Null((await db.Payouts.SingleAsync()).DisputeStatus);
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path, object body)
    {
        using var csrf = await client.GetAsync("/api/auth/csrf");
        csrf.EnsureSuccessStatusCode();
        var token = await csrf.Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Remove("X-XSRF-TOKEN");
        client.DefaultRequestHeaders.Add("X-XSRF-TOKEN", token.GetProperty("token").GetString());
        using var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(body) };
        return await client.SendAsync(request);
    }
}
