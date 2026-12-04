using System;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OCS.Api.Context;

#nullable disable

namespace OCS.Api.Context.Migrations
{
    [DbContext(typeof(AppDbContext))]
    [Migration("20261127112000_AddReportsReadPermission")]
    public partial class AddReportsReadPermission : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                INSERT INTO "Permissions" ("Id", "Code", "Description", "Name")
                VALUES ('30000000-0000-0000-0000-000000000041', 'reports.read', 'Xem KPI, báo cáo doanh thu POS, hoa hồng ký gửi, lợi nhuận thu mua và xuất CSV.', 'Xem báo cáo tài chính')
                ON CONFLICT DO NOTHING;

                INSERT INTO "RolePermissions" ("PermissionId", "RoleId")
                VALUES
                    ('30000000-0000-0000-0000-000000000020', '20000000-0000-0000-0000-000000000003'),
                    ('30000000-0000-0000-0000-000000000041', '20000000-0000-0000-0000-000000000001'),
                    ('30000000-0000-0000-0000-000000000041', '20000000-0000-0000-0000-000000000003')
                ON CONFLICT DO NOTHING;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyColumnTypes: new[] { "uuid", "uuid" },
                keyValues: new object[] { new Guid("30000000-0000-0000-0000-000000000020"), new Guid("20000000-0000-0000-0000-000000000003") });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyColumnTypes: new[] { "uuid", "uuid" },
                keyValues: new object[] { new Guid("30000000-0000-0000-0000-000000000041"), new Guid("20000000-0000-0000-0000-000000000001") });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyColumnTypes: new[] { "uuid", "uuid" },
                keyValues: new object[] { new Guid("30000000-0000-0000-0000-000000000041"), new Guid("20000000-0000-0000-0000-000000000003") });

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Id",
                keyColumnType: "uuid",
                keyValue: new Guid("30000000-0000-0000-0000-000000000041"));
        }
    }
}
