using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OCS.Api.Context;

namespace OCS.Api.IntegrationTests;

public sealed class ProfileUpdateApiTests
{
    [Fact]
    public async Task SignedInAccountUpdatesOwnProfileAndInvalidOrTakenPhoneIsRejected()
    {
        await using var factory = new ConsignmentHappyPathFactory();
        await factory.SeedAsync();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        using var login = await SendAsync(client, HttpMethod.Post, "/api/auth/login",
            new { email = "qa.staff@example.com", password = ConsignmentHappyPathFactory.Password });
        login.EnsureSuccessStatusCode();

        using var updated = await SendAsync(client, HttpMethod.Put, "/api/profile", new { fullName = " QA Nhân Viên ", phoneNumber = "0900000009" });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);

        using var invalidPhone = await SendAsync(client, HttpMethod.Put, "/api/profile", new { fullName = "QA", phoneNumber = "123" });
        Assert.Equal(HttpStatusCode.BadRequest, invalidPhone.StatusCode);
        using var takenPhone = await SendAsync(client, HttpMethod.Put, "/api/profile", new { fullName = "QA", phoneNumber = "0900000002" });
        Assert.Equal(HttpStatusCode.Conflict, takenPhone.StatusCode);

        using var scope = factory.Services.CreateScope();
        var account = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Accounts.AsNoTracking()
            .SingleAsync(x => x.Email == "qa.staff@example.com");
        Assert.Equal("QA Nhân Viên", account.FullName);
        Assert.Equal("0900000009", account.PhoneNumber);
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path, object body)
    {
        var token = await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf");
        client.DefaultRequestHeaders.Remove("X-XSRF-TOKEN");
        client.DefaultRequestHeaders.Add("X-XSRF-TOKEN", token.GetProperty("token").GetString());
        using var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(body) };
        return await client.SendAsync(request);
    }
}
