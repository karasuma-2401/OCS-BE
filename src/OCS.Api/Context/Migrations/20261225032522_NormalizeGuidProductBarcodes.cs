using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OCS.Api.Context.Migrations
{
    /// <inheritdoc />
    public partial class NormalizeGuidProductBarcodes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                LOCK TABLE "Products" IN SHARE ROW EXCLUSIVE MODE;
                DO $$
                DECLARE
                  item record;
                  prefix text;
                  date_part text;
                  next_seq bigint;
                  candidate text;
                BEGIN
                  FOR item IN
                    SELECT "Id", "Barcode", "CreatedAt"
                    FROM "Products"
                    WHERE "Barcode" ~ '^(BO|SO)-[0-9a-f]{32}$'
                    ORDER BY "CreatedAt", "Id"
                  LOOP
                    prefix := split_part(item."Barcode", '-', 1);
                    date_part := to_char(COALESCE(item."CreatedAt", now()) AT TIME ZONE 'Asia/Ho_Chi_Minh', 'YYMMDD');
                    SELECT COALESCE(MAX(substring("Barcode" FROM length(prefix || '-' || date_part || '-') + 1)::bigint), 0) + 1
                      INTO next_seq
                      FROM "Products"
                      WHERE "Barcode" ~ ('^' || prefix || '-' || date_part || '-[0-9]+$');
                    LOOP
                      candidate := prefix || '-' || date_part || '-' || lpad(next_seq::text, 4, '0');
                      EXIT WHEN NOT EXISTS (
                        SELECT 1 FROM "Products" WHERE upper(btrim("Barcode", E' \t\n\r')) = candidate
                      );
                      next_seq := next_seq + 1;
                    END LOOP;
                    UPDATE "Products" SET "Barcode" = candidate WHERE "Id" = item."Id";
                  END LOOP;
                END $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
