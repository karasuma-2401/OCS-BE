using Microsoft.EntityFrameworkCore;
using OCS.Api.Context;
using OCS.Api.Context.Seeds;

namespace OCS.Api.Extensions;

internal static class CliCommandRunner
{
    public static async Task<bool> TryRunAsync(WebApplication app, string[] args)
    {
        if (args.Contains("--check-barcodes", StringComparer.Ordinal))
        {
            await using var scope = app.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var missing = await db.Products.CountAsync(p => p.Barcode == null || p.Barcode.Trim() == "");
#pragma warning disable CA1304, CA1311 // EF Core dich ToUpper sang SQL.
            var duplicateGroups = await db.Products.Where(p => p.Barcode != null && p.Barcode.Trim() != "")
                .GroupBy(p => p.Barcode!.Trim().ToUpper()).CountAsync(g => g.Count() > 1);
#pragma warning restore CA1304, CA1311
            Console.WriteLine($"Products without barcode: {missing}; duplicate barcode groups: {duplicateGroups}.");
            return true;
        }

        if (args.Contains("--check-migrations", StringComparer.Ordinal))
        {
            await using var scope = app.Services.CreateAsyncScope();
            var pending = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.GetPendingMigrationsAsync();
            var pendingIds = pending.ToArray();
            if (pendingIds.Length > 0)
            {
                throw new InvalidOperationException($"Database migrations are pending: {string.Join(", ", pendingIds)}. Review the auth migration runbook before deployment.");
            }

            return true;
        }

        if (args.Contains("--apply-migrations", StringComparer.Ordinal))
        {
            await using var scope = app.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
            return true;
        }

        if (args.Contains("--inspect-expiry-demo", StringComparer.Ordinal))
        {
            await using var scope = app.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<ExpiryDemoSeeder>().InspectAsync();
            return true;
        }

        if (args.Contains("--seed-expiry-demo", StringComparer.Ordinal))
        {
            EnsureDemoSeedingAllowed(app, "Expiry demo seeding");

            await using var scope = app.Services.CreateAsyncScope();
            var seeded = await scope.ServiceProvider.GetRequiredService<ExpiryDemoSeeder>().SeedAsync();
            Console.WriteLine($"Expiry demo records ready: {seeded} processing cases.");
            return true;
        }

        if (args.Contains("--seed-demo", StringComparer.Ordinal) || args.Contains("--seed-inventory-locations", StringComparer.Ordinal))
        {
            EnsureDemoSeedingAllowed(app, "Demo seeding");

            await using var scope = app.Services.CreateAsyncScope();
            var seeder = scope.ServiceProvider.GetRequiredService<DevelopmentDataSeeder>();
            if (args.Contains("--seed-demo", StringComparer.Ordinal))
            {
                await seeder.SeedAsync();
            }
            else
            {
                await seeder.SeedInventoryLocationsAsync();
            }

            return true;
        }

        return false;
    }

    private static void EnsureDemoSeedingAllowed(WebApplication app, string operation)
    {
        if (!app.Environment.IsDevelopment() && !app.Environment.IsEnvironment("Testing"))
        {
            throw new InvalidOperationException($"{operation} is only allowed in Development or Testing.");
        }
    }
}
