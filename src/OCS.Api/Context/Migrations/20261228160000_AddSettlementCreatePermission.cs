using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OCS.Api.Context.Migrations
{
    /// <inheritdoc />
    public partial class AddSettlementCreatePermission : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Roles that could already create payouts keep that ability; Staff gains read and create only.
            migrationBuilder.Sql("""
                INSERT INTO "Permissions" ("Id", "Code", "Description", "Name")
                VALUES ('30000000-0000-0000-0000-000000000047', 'settlements.create', 'Lập lệnh chi chờ duyệt cho hợp đồng đã kết thúc; không gồm duyệt và giải ngân.', 'Lập lệnh chi')
                ON CONFLICT DO NOTHING;

                UPDATE "Permissions"
                SET "Description" = 'Duyệt, từ chối, điều chỉnh lệnh chi và ghi nhận giải ngân.'
                WHERE "Id" = '30000000-0000-0000-0000-000000000040';

                INSERT INTO "RolePermissions" ("PermissionId", "RoleId")
                SELECT '30000000-0000-0000-0000-000000000047'::uuid, "RoleId"
                FROM "RolePermissions"
                WHERE "PermissionId" = '30000000-0000-0000-0000-000000000040'
                ON CONFLICT DO NOTHING;

                INSERT INTO "RolePermissions" ("PermissionId", "RoleId")
                VALUES
                    ('30000000-0000-0000-0000-000000000039', '20000000-0000-0000-0000-000000000002'),
                    ('30000000-0000-0000-0000-000000000047', '20000000-0000-0000-0000-000000000002')
                ON CONFLICT DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Staff may have held settlements.read before this migration, so that grant is left in place.
            migrationBuilder.Sql("""
                DELETE FROM "RolePermissions" WHERE "PermissionId" = '30000000-0000-0000-0000-000000000047';
                DELETE FROM "Permissions" WHERE "Id" = '30000000-0000-0000-0000-000000000047';

                UPDATE "Permissions"
                SET "Description" = 'Tạo và gửi lệnh chi trả cho người ký gửi.'
                WHERE "Id" = '30000000-0000-0000-0000-000000000040';
                """);
        }
    }
}
