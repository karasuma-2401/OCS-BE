using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OCS.Api.Context.Migrations
{
    /// <inheritdoc />
    public partial class AddContractEmployeeSignature : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte[]>(
                name: "EmployeeSignatureContent",
                table: "ContractDocuments",
                type: "bytea",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EmployeeSignatureContentType",
                table: "ContractDocuments",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "EmployeeSignatureContent",
                table: "Buyouts",
                type: "bytea",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EmployeeSignatureContentType",
                table: "Buyouts",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            // Cách xử lý khi hết hạn chuyển từ mẫu đang áp dụng sang dữ liệu mặc định dùng chung.
            migrationBuilder.Sql("""
                INSERT INTO "SystemParameters" ("Key", "Value", "Description")
                SELECT 'consignment.default_expiry_handling', 'Donate', 'Cách xử lý mặc định khi hết hạn ký gửi'
                FROM "ContractTemplates"
                WHERE "IsActive" AND "FieldMappingsJson" ~* '"defaultExpiryHandling"\s*:\s*"Donate"'
                ON CONFLICT ("Key") DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EmployeeSignatureContent",
                table: "ContractDocuments");

            migrationBuilder.DropColumn(
                name: "EmployeeSignatureContentType",
                table: "ContractDocuments");

            migrationBuilder.DropColumn(
                name: "EmployeeSignatureContent",
                table: "Buyouts");

            migrationBuilder.DropColumn(
                name: "EmployeeSignatureContentType",
                table: "Buyouts");
        }
    }
}
