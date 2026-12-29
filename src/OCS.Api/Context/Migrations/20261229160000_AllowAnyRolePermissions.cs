using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OCS.Api.Context.Migrations
{
    /// <inheritdoc />
    public partial class AllowAnyRolePermissions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Bốn quyền mới thay cho chỗ khóa cứng Admin/Manager trong code, nên cấp sẵn cho hai vai trò đó.
            // Quyền sửa thời hạn ký gửi (48) gộp vào quyền sửa tham số (43).
            migrationBuilder.Sql("""
                INSERT INTO "Permissions" ("Id", "Code", "Description", "Name")
                VALUES
                    ('30000000-0000-0000-0000-000000000050', 'contracts.read', 'Tra cứu mọi hợp đồng ký gửi trong mục Quản lý hợp đồng.', 'Xem danh sách hợp đồng'),
                    ('30000000-0000-0000-0000-000000000051', 'contracts.template.manage', 'Tạo, sửa, áp dụng và xóa mẫu hợp đồng cùng các trường thông tin.', 'Quản lý mẫu hợp đồng'),
                    ('30000000-0000-0000-0000-000000000052', 'appointments.slots.manage', 'Thêm khung giờ, đổi số khách tối đa và ngừng áp dụng khung giờ.', 'Quản lý khung giờ hẹn'),
                    ('30000000-0000-0000-0000-000000000053', 'products.label-template.update', 'Đổi khổ giấy và nội dung in trên tem mã vạch.', 'Sửa mẫu tem mã vạch')
                ON CONFLICT DO NOTHING;

                UPDATE "Permissions" SET "Name" = 'Xem cấu hình tham số'
                WHERE "Id" = '30000000-0000-0000-0000-000000000042';
                UPDATE "Permissions" SET "Name" = 'Sửa cấu hình tham số',
                    "Description" = 'Cập nhật mặc định ký gửi, số khách mỗi khung giờ, hoa hồng, phí rút sớm, thời gian tự xác nhận và ngưỡng tự duyệt thu mua.'
                WHERE "Id" = '30000000-0000-0000-0000-000000000043';

                INSERT INTO "RolePermissions" ("PermissionId", "RoleId")
                VALUES
                    ('30000000-0000-0000-0000-000000000021', '20000000-0000-0000-0000-000000000001'),
                    ('30000000-0000-0000-0000-000000000042', '20000000-0000-0000-0000-000000000001'),
                    ('30000000-0000-0000-0000-000000000043', '20000000-0000-0000-0000-000000000001'),
                    ('30000000-0000-0000-0000-000000000050', '20000000-0000-0000-0000-000000000001'),
                    ('30000000-0000-0000-0000-000000000051', '20000000-0000-0000-0000-000000000001'),
                    ('30000000-0000-0000-0000-000000000052', '20000000-0000-0000-0000-000000000001'),
                    ('30000000-0000-0000-0000-000000000053', '20000000-0000-0000-0000-000000000001'),
                    ('30000000-0000-0000-0000-000000000050', '20000000-0000-0000-0000-000000000003'),
                    ('30000000-0000-0000-0000-000000000051', '20000000-0000-0000-0000-000000000003'),
                    ('30000000-0000-0000-0000-000000000052', '20000000-0000-0000-0000-000000000003'),
                    ('30000000-0000-0000-0000-000000000053', '20000000-0000-0000-0000-000000000003')
                ON CONFLICT DO NOTHING;

                DELETE FROM "RolePermissions" WHERE "PermissionId" = '30000000-0000-0000-0000-000000000048';
                DELETE FROM "Permissions" WHERE "Id" = '30000000-0000-0000-0000-000000000048';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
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

                DELETE FROM "RolePermissions"
                WHERE "RoleId" = '20000000-0000-0000-0000-000000000001' AND "PermissionId" IN (
                    '30000000-0000-0000-0000-000000000021',
                    '30000000-0000-0000-0000-000000000042',
                    '30000000-0000-0000-0000-000000000043');
                DELETE FROM "RolePermissions" WHERE "PermissionId" IN (
                    '30000000-0000-0000-0000-000000000050', '30000000-0000-0000-0000-000000000051',
                    '30000000-0000-0000-0000-000000000052', '30000000-0000-0000-0000-000000000053');
                DELETE FROM "Permissions" WHERE "Id" IN (
                    '30000000-0000-0000-0000-000000000050', '30000000-0000-0000-0000-000000000051',
                    '30000000-0000-0000-0000-000000000052', '30000000-0000-0000-0000-000000000053');

                UPDATE "Permissions" SET "Name" = 'Xem cấu hình hệ thống'
                WHERE "Id" = '30000000-0000-0000-0000-000000000042';
                UPDATE "Permissions" SET "Name" = 'Sửa cấu hình hệ thống',
                    "Description" = 'Cập nhật thời hạn ký gửi, hoa hồng theo hạng, phí rút sớm và thời gian Auto-confirm.'
                WHERE "Id" = '30000000-0000-0000-0000-000000000043';
                """);
        }
    }
}
