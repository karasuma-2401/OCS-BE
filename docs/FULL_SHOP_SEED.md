# Khởi tạo toàn bộ cửa hàng mẫu OCS

Dùng sau khi chuẩn bị một database PostgreSQL **mới, rỗng** (hoặc đã drop sạch toàn bộ schema `public` và `hangfire`). Dữ liệu có tài khoản, phiếu thu chi và quyết toán giả lập để demo. Không dùng làm sổ sách vận hành thật.

## Phạm vi dữ liệu mẫu

| Màn hình | Dữ liệu và thao tác có thể thử |
|---|---|
| Web khách (`/catalog`) | 32 mẫu V2 đang bán từ `V2-0001` đến `V2-0032`, **mỗi mẫu có 3 ảnh** (1 ảnh bìa + 2 ảnh cận cảnh chất liệu/chi tiết cùng món đồ, tổng 96 ảnh R2). Phủ đủ bộ lọc mức giá (gồm 4 món từ 500.000 đ trở lên) và bộ lọc size (`S, M, L, XL, 29, 30, 31, 32, 38, FreeSize`) |
| Kho và danh mục | 60 mã hàng (32 V2 đang bán + 28 lịch sử/nghiệp vụ), 6 danh mục, 21 thương hiệu đủ 4 hạng (`NoBrand`, `LocalBrand`, `Commercial`, `Luxury`), 4 vị trí kệ `K-01..K-04`, 2 món chờ duyệt nhập bán (`LS-0110`, `LS-0125`) |
| Tài khoản và khách hàng | 3 nhân sự, 10 hồ sơ khách, 4 tài khoản đăng nhập. Phân quyền lấy từ migration của OCS |
| Tiếp nhận và hợp đồng | 6 khung giờ (sáng 9h–12h và chiều 14h–17h), 14 lịch hẹn (9 đã tiếp nhận, 1 `CheckedIn` hôm nay sẵn sàng lập hợp đồng, 1 `Scheduled` hôm nay của `ngoc@gmail.com`, 1 `Scheduled` ngày mai, 1 hủy, 1 vắng mặt). Có 9 hợp đồng `KG-SG-001..009`, dùng mẫu 10 điều "Hợp đồng ký gửi thời trang đầy đủ" đang áp dụng sẵn |
| Thu mua | 12 kiểm định và đề xuất: 10 đã chi tiền trong 6 ngày gần nhất, `MD-SG-111` chờ duyệt, `MD-SG-112` đã duyệt chờ chi tiền & nhập kho |
| POS và báo cáo (mặc định 7 ngày đẹp ngay) | 11 hóa đơn POS trải đều cả 7 ngày gần nhất (Tiền mặt & VietQR), 18 món đã bán. Tổng thu 4.208.500 đ (4.190.000 đ POS + 18.500 đ phí rút sớm), tổng chi 2.538.500 đ (1.375.000 đ thu mua + 1.163.500 đ quyết toán) |
| Rút hàng, sự cố và hết hạn | 3 rút sớm (`V2-0003` chờ duyệt 26.000 đ, `LS-0119` đã duyệt chờ thu 12.000 đ & bàn giao, `LS-0116` đã hoàn tất). 3 sự cố (`LS-0107` chờ duyệt, `LS-0118` cần kiểm tra lại, `LS-0115` đã bồi thường). 3 xử lý hết hạn (`LS-0108` chờ trả, `LS-0109` đã quyên góp có biên nhận `QG-SG-001`, `LS-0117` đã trả xong) |
| Quyết toán | Đủ cả 4 trạng thái + 1 hợp đồng sẵn sàng lập mới: `KG-SG-007` đủ ĐK lập cuối đợt (435.000 đ), `CT-SG-001` chờ duyệt (285.000 đ), `CT-SG-004` đã duyệt chờ chuyển khoản (427.500 đ), `CT-SG-003` đã chuyển khoản chờ `ngoc@gmail.com` xác nhận (386.250 đ), `CT-SG-002` & `CT-SG-005` đã hoàn tất (777.250 đ) |
| Cấu hình và thông báo | Thời hạn 60 ngày, phí rút sớm 10%, tự xác nhận sau 48 giờ, hoa hồng theo 4 hạng, mẫu tem, lịch sử kho, nhật ký kiểm toán và 12 thông báo gắn đủ `Category` & `Link` |

## Chạy bằng Docker Desktop và PowerShell

1. Tạo DB đích mới (hoặc drop sạch dữ liệu cũ: `DROP SCHEMA public CASCADE; CREATE SCHEMA public; DROP SCHEMA IF EXISTS hangfire CASCADE;`). Giữ API tắt hoặc tách khỏi DB này trong lúc chạy seed để Hangfire không tạo bảng trước.
2. Tạo file `.env.seed` tại gốc `backend`, cùng cấp với `compose.yaml`:

```dotenv
ConnectionStrings__DefaultConnection=Host=db.example.org;Port=5432;Database=ocs_review;Username=REPLACE;Password=REPLACE;SSL Mode=VerifyFull
R2__ServiceUrl=https://REPLACE.r2.cloudflarestorage.com
R2__BucketName=ocs
R2__AccessKeyId=REPLACE
R2__SecretAccessKey=REPLACE
OCS_SEED_ADMIN_PASSWORD=REPLACE
OCS_SEED_MANAGER_PASSWORD=REPLACE
OCS_SEED_STAFF_PASSWORD=REPLACE
OCS_SEED_CUSTOMER_PASSWORD=REPLACE
```

Đặt mật khẩu tối thiểu 8 ký tự và tối đa 72 byte UTF-8, có chữ hoa, chữ thường, chữ số và ký tự đặc biệt.

| Vai trò | Email | Biến mật khẩu |
|---|---|---|
| Quản trị | admin@gmail.com | `OCS_SEED_ADMIN_PASSWORD` |
| Quản lý | manager@gmail.com | `OCS_SEED_MANAGER_PASSWORD` |
| Nhân viên | staff@gmail.com | `OCS_SEED_STAFF_PASSWORD` |
| Khách ký gửi | ngoc@gmail.com | `OCS_SEED_CUSTOMER_PASSWORD` |

3. Chạy seed lần đầu kèm thư mục ảnh đã chuẩn bị sẵn tại `src\OCS.Api\SeedAssets\Images` (gồm 32 ảnh bìa + 64 ảnh cận cảnh):

```powershell
.\scripts\seed-full.ps1 -Target 'db.example.org/ocs_review' -Images '.\src\OCS.Api\SeedAssets\Images'
```

Những lần drop DB và seed lại sau (khi 96 ảnh đã nằm sẵn trên R2), có thể bỏ `-Images`:

```powershell
.\scripts\seed-full.ps1 -Target 'db.example.org/ocs_review'
```

4. Kiểm tra bằng [full-shop-check.sql](sql/full-shop-check.sql) ngay sau khi seed (trước khi mở PDF hợp đồng hoặc ghi giao dịch mới). Cả 25 dòng cần trả về `ok = true`.
