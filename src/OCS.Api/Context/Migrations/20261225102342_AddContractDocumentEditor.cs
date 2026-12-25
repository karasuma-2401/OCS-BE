using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace OCS.Api.Context.Migrations
{
    /// <inheritdoc />
    public partial class AddContractDocumentEditor : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "DefaultTerms",
                table: "ContractTemplates",
                type: "character varying(20000)",
                maxLength: 20000,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(6000)",
                oldMaxLength: 6000);

            migrationBuilder.AddColumn<string>(
                name: "ContentJson",
                table: "ContractTemplates",
                type: "text",
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Terms",
                table: "ContractDocuments",
                type: "character varying(20000)",
                maxLength: 20000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(6000)",
                oldMaxLength: 6000,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "TermsSnapshot",
                table: "ConsignmentContracts",
                type: "character varying(20000)",
                maxLength: 20000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(6000)",
                oldMaxLength: 6000,
                oldNullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TemplateContentSnapshot",
                table: "ConsignmentContracts",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ContractFields",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Key = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Label = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Value = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Version = table.Column<Guid>(type: "uuid", nullable: false),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContractFields", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ContractSampleValues",
                columns: table => new
                {
                    Key = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Value = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContractSampleValues", x => x.Key);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ContractFields_Key",
                table: "ContractFields",
                column: "Key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ContractFields_Label",
                table: "ContractFields",
                column: "Label",
                unique: true);

            // Thông tin cửa hàng lấy từ mẫu đang áp dụng; mẫu chưa lưu cách trình bày thì lấy đúng nội dung chuẩn đang in ra.
            migrationBuilder.Sql("""
                INSERT INTO "ContractFields" ("Key", "Label", "Value", "Version")
                SELECT f.key, f.label, LEFT(COALESCE(f.value, ''), 500), gen_random_uuid()
                FROM (SELECT 1) AS one
                LEFT JOIN LATERAL (
                    SELECT "OrganizationName" AS name, NULLIF("LayoutJson", '')::json AS layout
                    FROM "ContractTemplates" ORDER BY "IsActive" DESC, "Id" LIMIT 1
                ) AS t ON TRUE
                CROSS JOIN LATERAL (VALUES
                    (1, 'store.name', 'Tên cửa hàng', COALESCE(NULLIF(t.name, ''), 'CỬA HÀNG OLD CLOTHES STORE (OCS)')),
                    (2, 'store.address', 'Địa chỉ cửa hàng', CASE WHEN t.layout IS NULL THEN '123 Đường Thời Trang, Quận 1, TP. Hồ Chí Minh' ELSE t.layout ->> 'organizationAddress' END),
                    (3, 'store.phone', 'Điện thoại cửa hàng', CASE WHEN t.layout IS NULL THEN '1900 6868' ELSE t.layout ->> 'organizationPhone' END),
                    (4, 'store.taxCode', 'Mã số thuế cửa hàng', t.layout ->> 'organizationTaxCode'),
                    (5, 'store.place', 'Địa danh ký hợp đồng', CASE WHEN t.layout IS NULL THEN 'TP. Hồ Chí Minh' ELSE t.layout ->> 'place' END)
                ) AS f (position, key, label, value)
                ORDER BY f.position;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ContractFields");

            migrationBuilder.DropTable(
                name: "ContractSampleValues");

            migrationBuilder.DropColumn(
                name: "ContentJson",
                table: "ContractTemplates");

            migrationBuilder.DropColumn(
                name: "TemplateContentSnapshot",
                table: "ConsignmentContracts");

            migrationBuilder.AlterColumn<string>(
                name: "DefaultTerms",
                table: "ContractTemplates",
                type: "character varying(6000)",
                maxLength: 6000,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(20000)",
                oldMaxLength: 20000);

            migrationBuilder.AlterColumn<string>(
                name: "Terms",
                table: "ContractDocuments",
                type: "character varying(6000)",
                maxLength: 6000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(20000)",
                oldMaxLength: 20000,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "TermsSnapshot",
                table: "ConsignmentContracts",
                type: "character varying(6000)",
                maxLength: 6000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(20000)",
                oldMaxLength: 20000,
                oldNullable: true);
        }
    }
}
