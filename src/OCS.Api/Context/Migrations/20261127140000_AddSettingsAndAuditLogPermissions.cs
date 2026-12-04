using System;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OCS.Api.Context;

#nullable disable

namespace OCS.Api.Context.Migrations
{
    [DbContext(typeof(AppDbContext))]
    [Migration("20261127140000_AddSettingsAndAuditLogPermissions")]
    public partial class AddSettingsAndAuditLogPermissions : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                INSERT INTO "Permissions" ("Id", "Code", "Description", "Name")
                VALUES
                    ('30000000-0000-0000-0000-000000000042', 'settings.read', 'Xem các tham số vận hành của cửa hàng.', 'Xem cấu hình hệ thống'),
                    ('30000000-0000-0000-0000-000000000043', 'settings.update', 'Cập nhật thời hạn ký gửi, hoa hồng theo hạng, phí rút sớm và thời gian Auto-confirm.', 'Sửa cấu hình hệ thống'),
                    ('30000000-0000-0000-0000-000000000044', 'audit_logs.read', 'Tra cứu lịch sử thay đổi quan trọng trong hệ thống.', 'Xem nhật ký quản trị')
                ON CONFLICT DO NOTHING;

                INSERT INTO "RolePermissions" ("PermissionId", "RoleId")
                VALUES
                    ('30000000-0000-0000-0000-000000000042', '20000000-0000-0000-0000-000000000003'),
                    ('30000000-0000-0000-0000-000000000043', '20000000-0000-0000-0000-000000000003'),
                    ('30000000-0000-0000-0000-000000000044', '20000000-0000-0000-0000-000000000003')
                ON CONFLICT DO NOTHING;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyColumnTypes: new[] { "uuid", "uuid" },
                keyValues: new object[] { new Guid("30000000-0000-0000-0000-000000000042"), new Guid("20000000-0000-0000-0000-000000000003") });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyColumnTypes: new[] { "uuid", "uuid" },
                keyValues: new object[] { new Guid("30000000-0000-0000-0000-000000000043"), new Guid("20000000-0000-0000-0000-000000000003") });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyColumnTypes: new[] { "uuid", "uuid" },
                keyValues: new object[] { new Guid("30000000-0000-0000-0000-000000000044"), new Guid("20000000-0000-0000-0000-000000000003") });

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Id",
                keyColumnType: "uuid",
                keyValue: new Guid("30000000-0000-0000-0000-000000000042"));

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Id",
                keyColumnType: "uuid",
                keyValue: new Guid("30000000-0000-0000-0000-000000000043"));

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Id",
                keyColumnType: "uuid",
                keyValue: new Guid("30000000-0000-0000-0000-000000000044"));
        }
    }
}
