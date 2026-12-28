using System.Text;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OCS.Api.Extensions;
using OCS.Api.Interfaces.Services;
using OCS.Api.Services;

namespace OCS.Api.Context.Seeds;

internal static class FullShopSeedCommand
{
    private const string Source = "FullShopSeedV2";
    private static readonly string[] LoginRoles = ["ADMIN", "MANAGER", "STAFF", "CUSTOMER"];

    public static async Task RunAsync(WebApplicationBuilder builder)
    {
        // This command never loads the developer's .env or starts web/background services.
        var connection = Required("ConnectionStrings__DefaultConnection");
        var target = new NpgsqlConnectionStringBuilder(connection);
        if (string.IsNullOrWhiteSpace(target.Database) || string.IsNullOrWhiteSpace(target.Host) ||
            Required("OCS_SEED_TARGET") != $"{target.Host}/{target.Database}")
            throw new InvalidOperationException("OCS_SEED_TARGET phải khớp chính xác Host/Database của PostgreSQL.");

        // Keep this one-shot CLI independent of Windows Event Log and web logging sinks.
        builder.Logging.ClearProviders();
        var config = new ConfigurationBuilder().AddEnvironmentVariables().Build();
        builder.Services.AddDatabase(config).AddObjectStorage(config);
        builder.Services.AddScoped<SystemAuditContext>();
        builder.Services.AddScoped<IAuditContext>(sp => sp.GetRequiredService<SystemAuditContext>());
        builder.Services.AddScoped<FullShopSeeder>();
        builder.Services.AddScoped<FullShopPhotos>();
        await using var app = builder.Build();
        await using var scope = app.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        services.GetRequiredService<SystemAuditContext>().Initialize(Source);
        var db = services.GetRequiredService<AppDbContext>();
        var ct = app.Lifetime.ApplicationStopping;
        await db.Database.OpenConnectionAsync(ct);
        var actual = await db.Database.SqlQueryRaw<string>("""SELECT current_database() AS "Value" """).SingleAsync(ct);
        if (actual != target.Database)
            throw new InvalidOperationException("Tên DB thực tế không khớp cấu hình.");
        Console.WriteLine($"PostgreSQL {target.Host}/{actual}");

        var empty = await db.Database.SqlQueryRaw<bool>("""
            SELECT NOT EXISTS (SELECT FROM pg_catalog.pg_tables
                WHERE schemaname NOT IN ('pg_catalog', 'information_schema')
                  AND schemaname NOT LIKE 'pg_%') AS "Value"
            """).SingleAsync(ct);
        if (empty)
            await db.Database.MigrateAsync(ct);
        else if (!(await db.Database.GetAppliedMigrationsAsync(ct)).SequenceEqual(db.Database.GetMigrations()))
            throw new InvalidOperationException("DB đã có bảng và migration khác phiên bản. Hãy kiểm tra lại DB đích.");

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(793121, 20261228)", ct);
        if (await db.AuditLogs.AnyAsync(a => a.Source == Source, ct))
        {
            Console.WriteLine("Đã seed FullShopSeedV2. Giữ nguyên dữ liệu và mật khẩu hiện tại.");
            return;
        }
        if (await db.Accounts.AnyAsync(ct) || await db.Products.AnyAsync(ct) ||
            await db.ConsignmentContracts.AnyAsync(ct) || await db.Buyouts.AnyAsync(ct) ||
            await db.Appointments.AnyAsync(ct) || await db.SaleInvoices.AnyAsync(ct) ||
            await db.FinancialTransactions.AnyAsync(ct) || await db.Payouts.AnyAsync(ct) ||
            await db.Brands.AnyAsync(ct) || await db.Categories.AnyAsync(ct) ||
            await db.StorageLocations.AnyAsync(ct) || await db.AppointmentTimeSlots.AnyAsync(ct) ||
            await db.ContractTemplates.AnyAsync(ct) || await db.BarcodeLabelTemplates.AnyAsync(ct) ||
            await db.SystemParameters.AnyAsync(ct))
            throw new InvalidOperationException("DB đã có dữ liệu. Bộ seed toàn shop chỉ dành cho DB mới.");

        var passwords = LoginRoles.ToDictionary(role => role, role => Required($"OCS_SEED_{role}_PASSWORD"),
            StringComparer.OrdinalIgnoreCase);
        if (passwords.Values.Any(p => p.Length < 8 || Encoding.UTF8.GetByteCount(p) > 72 ||
                               !p.Any(char.IsUpper) || !p.Any(char.IsLower) || !p.Any(char.IsDigit) ||
                               !p.Any(c => !char.IsLetterOrDigit(c) && !char.IsWhiteSpace(c))))
            throw new InvalidOperationException("Mật khẩu cần tối thiểu 8 ký tự đến 72 byte, có chữ hoa, thường, số và ký tự đặc biệt.");
        foreach (var key in new[] { "ServiceUrl", "BucketName", "AccessKeyId", "SecretAccessKey" })
            Required($"R2__{key}");

        var photos = await services.GetRequiredService<FullShopPhotos>().PrepareAsync(ct);
        await services.GetRequiredService<FullShopSeeder>().CreateShopAsync(passwords, photos, ct);
        if (!await db.AuditLogs.AnyAsync(a => a.Source == Source, ct))
            throw new InvalidOperationException("Thiếu nhật ký seed.");
        var count = await db.Products.CountAsync(ct);
        var visible = await db.Products.CountAsync(p => p.Status == Consts.ProductStatus.OnSale &&
            !p.IsReservedForWithdrawal && p.Category.IsActive && p.Brand.IsActive &&
            ((p.SourceType == Consts.ProductSourceType.Consignment && p.Barcode.StartsWith("OCS-")) ||
             (p.SourceType == Consts.ProductSourceType.Buyout && p.Barcode.StartsWith("BO-")) ||
             (p.SourceType == Consts.ProductSourceType.StoreOwned && p.Barcode.StartsWith("SO-"))) &&
            p.Images.Any(i => i.ImageType == Consts.ProductImageType.Cover) &&
            p.Images.Count(i => i.ImageType == Consts.ProductImageType.Detail) == 2, ct);
        if (visible != 32 || count != 60 || await db.ConsignmentContracts.AnyAsync(
                c => c.ActualItemCount != c.Products.Count, ct) ||
            await db.SaleInvoices.AnyAsync(i => i.TotalAmount != i.Lines.Sum(l => l.SalePrice), ct) ||
            await db.Payouts.AnyAsync(p => p.TotalAmount != p.Details.Sum(d => d.Amount), ct))
            throw new InvalidOperationException("Kiểm tra kho, hợp đồng hoặc tổng tiền không khớp. Hủy giao dịch.");
        await transaction.CommitAsync(ct);
        Console.WriteLine($"Đã tạo dữ liệu OCS với {count} món, gồm 32 sản phẩm V2 đang bán (mỗi món 3 ảnh).");
    }

    private static string Required(string key) =>
        Environment.GetEnvironmentVariable(key) is { } value && !string.IsNullOrWhiteSpace(value)
            ? value : throw new InvalidOperationException($"Thiếu biến môi trường {key}.");
}
