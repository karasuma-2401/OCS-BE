using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OCS.Api.Common;
using OCS.Api.Context;

namespace OCS.Api.Services;

public static class ProductBarcodeGenerator
{
    public const string ConsignmentPrefix = "OCS";
    public const string BuyoutPrefix = "BO";
    public const string StoreOwnedPrefix = "SO";

    public static async Task<string> GenerateAsync(
        AppDbContext db,
        string prefix,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var batch = await GenerateBatchAsync(db, prefix, now, 1, ct);
        return batch[0];
    }

    public static async Task<IReadOnlyList<string>> GenerateBatchAsync(
        AppDbContext db,
        string prefix,
        DateTimeOffset now,
        int count,
        CancellationToken ct)
    {
        if (count <= 0) return [];

        if (db.Database.IsNpgsql())
            await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(605235034148744)", ct);

        var shortDate = VietnamTime.ToVietnamTime(now).ToString("yyMMdd", CultureInfo.InvariantCulture);
        var fullPrefix = $"{prefix}-{shortDate}-";

        var existingCodes = await db.Products.AsNoTracking()
            .Where(p => p.Barcode.StartsWith(fullPrefix))
            .Select(p => p.Barcode)
            .ToListAsync(ct);

        var maxSequence = 0;
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Track(string? code)
        {
            if (string.IsNullOrWhiteSpace(code)) return;
            var trimmed = code.Trim();
            used.Add(trimmed);
            if (!trimmed.StartsWith(fullPrefix, StringComparison.OrdinalIgnoreCase)) return;
            var suffix = trimmed.AsSpan(fullPrefix.Length);
            if (int.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) && parsed > maxSequence)
                maxSequence = parsed;
        }

        foreach (var code in existingCodes)
            Track(code);

        foreach (var local in db.Products.Local)
            Track(local.Barcode);

        var results = new List<string>(count);
        var next = maxSequence + 1;
        while (results.Count < count)
        {
            var candidate = fullPrefix + next.ToString("D4", CultureInfo.InvariantCulture);
            next++;
            if (used.Add(candidate))
                results.Add(candidate);
        }

        return results;
    }

    public static bool IsBarcodeUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: "IX_Products_Barcode" or "IX_Products_Barcode_Normalized"
        };
}
