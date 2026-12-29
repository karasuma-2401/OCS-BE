using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OCS.Api.Context.Migrations
{
    /// <inheritdoc />
    public partial class AddStockCountPermission : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                INSERT INTO "Permissions" ("Id", "Code", "Description", "Name")
                VALUES ('30000000-0000-0000-0000-000000000049', 'products.stock-count', 'Quét và đối chiếu hàng đang ở cửa hàng; không tự thay đổi tồn kho.', 'Kiểm kê kho')
                ON CONFLICT DO NOTHING;

                INSERT INTO "RolePermissions" ("PermissionId", "RoleId")
                VALUES
                    ('30000000-0000-0000-0000-000000000049', '20000000-0000-0000-0000-000000000001'),
                    ('30000000-0000-0000-0000-000000000049', '20000000-0000-0000-0000-000000000002'),
                    ('30000000-0000-0000-0000-000000000049', '20000000-0000-0000-0000-000000000003')
                ON CONFLICT DO NOTHING;

                UPDATE "Permissions" SET "Description" = 'Nhập hàng trực tiếp, xem và sửa giá vốn, ghi giảm.'
                WHERE "Id" = '30000000-0000-0000-0000-000000000045';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE "Permissions" SET "Description" = 'Nhập hàng trực tiếp, xem và sửa giá vốn, ghi giảm và kiểm kê.'
                WHERE "Id" = '30000000-0000-0000-0000-000000000045';

                DELETE FROM "RolePermissions" WHERE "PermissionId" = '30000000-0000-0000-0000-000000000049';
                DELETE FROM "Permissions" WHERE "Id" = '30000000-0000-0000-0000-000000000049';
                """);
        }
    }
}
