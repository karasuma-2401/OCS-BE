using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OCS.Api.Context.Migrations
{
    /// <inheritdoc />
    public partial class AddContractDurationPermission : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                INSERT INTO "Permissions" ("Id", "Code", "Description", "Name")
                VALUES ('30000000-0000-0000-0000-000000000048', 'contracts.default-duration.update', 'Đổi số ngày điền sẵn khi lập hợp đồng ký gửi; hợp đồng đã tạo không thay đổi.', 'Sửa thời hạn ký gửi mặc định')
                ON CONFLICT DO NOTHING;

                INSERT INTO "RolePermissions" ("PermissionId", "RoleId")
                VALUES
                    ('30000000-0000-0000-0000-000000000048', '20000000-0000-0000-0000-000000000001'),
                    ('30000000-0000-0000-0000-000000000048', '20000000-0000-0000-0000-000000000003')
                ON CONFLICT DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM "RolePermissions" WHERE "PermissionId" = '30000000-0000-0000-0000-000000000048';
                DELETE FROM "Permissions" WHERE "Id" = '30000000-0000-0000-0000-000000000048';
                """);
        }
    }
}
