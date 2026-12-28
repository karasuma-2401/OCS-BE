using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using OCS.Api.Context;

namespace OCS.Api.IntegrationTests;

[AttributeUsage(AttributeTargets.Method)]
public sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OCS_TEST_POSTGRES")))
        {
            Skip = "Set OCS_TEST_POSTGRES to an isolated PostgreSQL server with CREATE DATABASE permission.";
        }
    }
}

internal sealed class TestDatabase(string adminConnectionString, string databaseName) : IAsyncDisposable
{
    public string ConnectionString { get; } = new NpgsqlConnectionStringBuilder(adminConnectionString)
    { Database = databaseName, Pooling = false }.ConnectionString;

    public AppDbContext Context() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseNpgsql(ConnectionString)
        .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning))
        .Options);

    public static async Task<TestDatabase> CreateAsync(string? migration = null)
    {
        var admin = Environment.GetEnvironmentVariable("OCS_TEST_POSTGRES")
            ?? throw new InvalidOperationException("OCS_TEST_POSTGRES is required.");
        var name = "ocs_auth_test_" + Guid.NewGuid().ToString("N");
        var database = new TestDatabase(admin, name);
        await using var connection = new NpgsqlConnection(admin);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", connection);
        await command.ExecuteNonQueryAsync();
        try { await database.MigrateAsync(migration); return database; }
        catch { await database.DisposeAsync(); throw; }
    }

    public async Task MigrateAsync(string? migration = null)
    {
        await using var context = Context();
        await context.GetService<IMigrator>().MigrateAsync(migration);
    }

    public async Task<NpgsqlConnection> OpenAsync()
    {
        var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        return connection;
    }

    public async Task<Guid> AddLegacyAccountAsync(string? email, string accountType = "Customer", string status = "PendingActivation")
    {
        var id = Guid.NewGuid();
        await using var connection = await OpenAsync();
        await using var command = new NpgsqlCommand("""
            INSERT INTO "TAIKHOAN" ("Id", "FullName", "PhoneNumber", "Email", "AccountType", "Username", "Status", "CreatedAt")
            VALUES ($1, 'Legacy test', $2, $3, $4, $5, $6, now());
            """, connection);
        command.Parameters.AddWithValue(id);
        command.Parameters.AddWithValue(id.ToString("N")[..15]);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Text, Value = (object?)email ?? DBNull.Value });
        command.Parameters.AddWithValue(accountType);
        command.Parameters.AddWithValue("legacy_" + id.ToString("N"));
        command.Parameters.AddWithValue(status);
        await command.ExecuteNonQueryAsync();
        return id;
    }

    public async ValueTask DisposeAsync()
    {
        // Only names generated above can reach this operation. Never drop the supplied admin DB.
        if (!databaseName.StartsWith("ocs_auth_test_", StringComparison.Ordinal)
            || !Guid.TryParseExact(databaseName[14..], "N", out _))
        {
            throw new InvalidOperationException("Refusing to drop a database outside the test namespace.");
        }
        await using var connection = new NpgsqlConnection(adminConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"DROP DATABASE \"{databaseName}\" WITH (FORCE)", connection);
        await command.ExecuteNonQueryAsync();
    }
}
