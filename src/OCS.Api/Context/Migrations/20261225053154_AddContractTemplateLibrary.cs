using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace OCS.Api.Context.Migrations
{
    /// <inheritdoc />
    public partial class AddContractTemplateLibrary : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_ContractTemplates_Singleton",
                table: "ContractTemplates");

            migrationBuilder.AlterColumn<int>(
                name: "Id",
                table: "ContractTemplates",
                type: "integer",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer")
                .Annotation("Npgsql:IdentitySequenceOptions", "'2', '1', '', '', 'False', '1'")
                .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn);

            migrationBuilder.AddColumn<bool>(
                name: "IsActive",
                table: "ContractTemplates",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "LayoutJson",
                table: "ContractTemplates",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Name",
                table: "ContractTemplates",
                type: "character varying(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "Mẫu hợp đồng ký gửi");

            migrationBuilder.AddColumn<string>(
                name: "TemplateLayoutSnapshot",
                table: "ConsignmentContracts",
                type: "text",
                nullable: true);

            // Mẫu đã có từ trước tiếp tục là mẫu đang áp dụng.
            migrationBuilder.Sql("""UPDATE "ContractTemplates" SET "IsActive" = TRUE WHERE "Id" = 1;""");

            migrationBuilder.CreateIndex(
                name: "IX_ContractTemplates_IsActive",
                table: "ContractTemplates",
                column: "IsActive",
                unique: true,
                filter: "\"IsActive\"");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ContractTemplates_IsActive",
                table: "ContractTemplates");

            migrationBuilder.DropColumn(
                name: "IsActive",
                table: "ContractTemplates");

            migrationBuilder.DropColumn(
                name: "LayoutJson",
                table: "ContractTemplates");

            migrationBuilder.DropColumn(
                name: "Name",
                table: "ContractTemplates");

            migrationBuilder.DropColumn(
                name: "TemplateLayoutSnapshot",
                table: "ConsignmentContracts");

            migrationBuilder.AlterColumn<int>(
                name: "Id",
                table: "ContractTemplates",
                type: "integer",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer")
                .OldAnnotation("Npgsql:IdentitySequenceOptions", "'2', '1', '', '', 'False', '1'")
                .OldAnnotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn);

            migrationBuilder.AddCheckConstraint(
                name: "CK_ContractTemplates_Singleton",
                table: "ContractTemplates",
                sql: "\"Id\" = 1");
        }
    }
}
