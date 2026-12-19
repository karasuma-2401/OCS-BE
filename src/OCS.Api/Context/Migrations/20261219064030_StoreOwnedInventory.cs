using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OCS.Api.Context.Migrations
{
    /// <inheritdoc />
    public partial class StoreOwnedInventory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Products_Source",
                table: "Products");

            migrationBuilder.AddColumn<string>(
                name: "Color",
                table: "Products",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "IntakeRequestId",
                table: "Products",
                type: "uuid",
                nullable: true);

            migrationBuilder.InsertData(
                table: "Permissions",
                columns: new[] { "Id", "Code", "Description", "Name" },
                values: new object[] { new Guid("30000000-0000-0000-0000-000000000045"), "products.store.manage", "Nhập hàng trực tiếp, xem và sửa giá vốn, ghi giảm và kiểm kê.", "Quản lý hàng cửa hàng" });

            migrationBuilder.InsertData(
                table: "RolePermissions",
                columns: new[] { "PermissionId", "RoleId" },
                values: new object[] { new Guid("30000000-0000-0000-0000-000000000045"), new Guid("20000000-0000-0000-0000-000000000001") });

            // Preserve grants already configured by the store.
            migrationBuilder.Sql("""
                INSERT INTO "RolePermissions" ("RoleId", "PermissionId")
                SELECT '20000000-0000-0000-0000-000000000003', "Id" FROM "Permissions"
                WHERE "Code" IN ('products.store.manage', 'screens.inventory', 'products.read',
                    'products.offer', 'products.location.update', 'products.price.update')
                ON CONFLICT DO NOTHING;
                UPDATE "Permissions" SET "Name" = 'Đổi giá bán',
                    "Description" = 'Cập nhật giá hàng mua đứt hoặc hàng cửa hàng.'
                WHERE "Code" = 'products.price.update';
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Products_IntakeRequestId",
                table: "Products",
                column: "IntakeRequestId",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Products_Source",
                table: "Products",
                sql: "(\r\n    \"SourceType\" = 'Consignment'\r\n    AND \"ConsignmentContractId\" IS NOT NULL\r\n    AND \"BuyoutId\" IS NULL\r\n    AND \"PurchasePrice\" IS NULL\r\n    AND \"AgreedCommissionRate\" IS NOT NULL\r\n    AND \"AgreedBrandTier\" IS NOT NULL\r\n)\r\nOR\r\n(\r\n    \"SourceType\" = 'Buyout'\r\n    AND \"ConsignmentContractId\" IS NULL\r\n    AND \"BuyoutId\" IS NOT NULL\r\n    AND \"PurchasePrice\" IS NOT NULL\r\n    AND \"AgreedCommissionRate\" IS NULL\r\n    AND \"AgreedBrandTier\" IS NULL\r\n)\r\nOR\r\n(\r\n    \"SourceType\" = 'StoreOwned'\r\n    AND \"ConsignmentContractId\" IS NULL\r\n    AND \"BuyoutId\" IS NULL\r\n    AND \"PurchasePrice\" IS NOT NULL\r\n    AND \"ListedPrice\" > 0\r\n    AND \"AgreedCommissionRate\" IS NULL\r\n    AND \"AgreedBrandTier\" IS NULL\r\n    AND \"AgreedListedPrice\" IS NULL\r\n)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Products_IntakeRequestId",
                table: "Products");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Products_Source",
                table: "Products");

            // Keep existing inventory grants, which may predate this migration.
            migrationBuilder.Sql("""
                DELETE FROM "RolePermissions" WHERE "PermissionId" = '30000000-0000-0000-0000-000000000045';
                UPDATE "Permissions" SET "Name" = 'Đổi giá hàng mua đứt',
                    "Description" = 'Cập nhật giá hàng mua đứt.'
                WHERE "Code" = 'products.price.update';
                """);

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Id",
                keyValue: new Guid("30000000-0000-0000-0000-000000000045"));

            migrationBuilder.DropColumn(
                name: "Color",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "IntakeRequestId",
                table: "Products");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Products_Source",
                table: "Products",
                sql: "(\r\n    \"SourceType\" = 'Consignment'\r\n    AND \"ConsignmentContractId\" IS NOT NULL\r\n    AND \"BuyoutId\" IS NULL\r\n    AND \"PurchasePrice\" IS NULL\r\n    AND \"AgreedCommissionRate\" IS NOT NULL\r\n    AND \"AgreedBrandTier\" IS NOT NULL\r\n)\r\nOR\r\n(\r\n    \"SourceType\" = 'Buyout'\r\n    AND \"ConsignmentContractId\" IS NULL\r\n    AND \"BuyoutId\" IS NOT NULL\r\n    AND \"PurchasePrice\" IS NOT NULL\r\n    AND \"AgreedCommissionRate\" IS NULL\r\n    AND \"AgreedBrandTier\" IS NULL\r\n)");
        }
    }
}
