# Khởi tạo toàn bộ cửa hàng mẫu OCS

Dùng sau khi chuẩn bị một database PostgreSQL **mới, rỗng** (hoặc đã drop sạch toàn bộ schema `public` và `hangfire`). Dữ liệu có tài khoản, phiếu thu chi và quyết toán giả lập để demo. Không dùng làm sổ sách vận hành thật.

## Quy ước mã đồng bộ với hệ thống thật

| Đối tượng | Định dạng mã |
|---|---|
| Sản phẩm ký gửi (`Consignment`) | `OCS-yyMMdd-XXXX` |
| Sản phẩm mua đứt (`Buyout`) | `BO-yyMMdd-XXXX` |
| Sản phẩm của shop (`StoreOwned`) | `SO-yyMMdd-XXXX` |
| Hợp đồng ký gửi | `HD-yyyyMMdd-XXX` |
| Lịch hẹn | `APT-yyMMdd-XXXX` |
| Phiếu thu mua | `BO-yyyyMMdd-XXXX` |
| Hóa đơn POS | `INVyyyyMMddHHmmssXXX` |
| Lệnh quyết toán | `PO-yyyyMMddHHmmss-<id>` (28 ký tự) |
| Biên nhận quyên góp | `QG-<id>` |

## Phạm vi dữ liệu mẫu

| Màn hình | Dữ liệu và thao tác có thể thử |
|---|---|
| Web khách (`/catalog`) | 32 sản phẩm đang bán, **mỗi mẫu có 3 ảnh** (1 ảnh bìa + 2 ảnh cận cảnh chất liệu/chi tiết cùng món đồ, tổng 96 ảnh R2). Phủ đủ bộ lọc mức giá (gồm 4 món từ 500.000 đ trở lên) và bộ lọc size (`S, M, L, XL, 29, 30, 31, 32, 38, FreeSize`) |
| Kho và danh mục | 60 mã hàng (32 đang bán + 28 lịch sử/nghiệp vụ) theo đúng tiền tố nguồn `OCS-` / `BO-` / `SO-`, 6 danh mục, 21 thương hiệu đủ 4 hạng (`NoBrand`, `LocalBrand`, `Commercial`, `Luxury`), 4 vị trí kệ `K-01..K-04`, 2 món chờ duyệt nhập bán |
| Kiểm kê kho | 38 món còn tại cửa hàng (27 ký gửi, 7 mua đứt, 4 hàng cửa hàng), gồm 1 món hết hạn chờ trả và 2 món đang có biên bản sự cố. Đăng nhập `staff@gmail.com` để quét. Mã của 18 món đã bán dùng để thử trường hợp ngoài danh sách |
| Tài khoản và khách hàng | 3 nhân sự, 10 hồ sơ khách, 4 tài khoản đăng nhập. Phân quyền lấy từ migration của OCS |
| Tiếp nhận và hợp đồng | 6 khung giờ (sáng 9h–12h và chiều 14h–17h), 14 lịch hẹn có mã `APT-...` (9 đã tiếp nhận, 1 `CheckedIn` hôm nay sẵn sàng lập hợp đồng, 1 `Scheduled` hôm nay của `ngoc@gmail.com`, 1 `Scheduled` ngày mai, 1 hủy, 1 vắng mặt). Có 9 hợp đồng `HD-...`, dùng mẫu 10 điều "Hợp đồng ký gửi thời trang đầy đủ" đang áp dụng sẵn |
| Thu mua | 12 kiểm định và đề xuất `BO-...`: 10 đã chi tiền trong 6 ngày gần nhất, 1 chờ duyệt, 1 đã duyệt chờ chi tiền & nhập kho |
| POS và báo cáo (mặc định 7 ngày đẹp ngay) | 11 hóa đơn POS `INV...` trải đều cả 7 ngày gần nhất (Tiền mặt & VietQR), 18 món đã bán. Tổng thu 4.208.500 đ (4.190.000 đ POS + 18.500 đ phí rút sớm), tổng chi 2.538.500 đ (1.375.000 đ thu mua + 1.163.500 đ quyết toán) |
| Rút hàng, sự cố và hết hạn | 3 rút sớm (1 chờ duyệt 26.000 đ, 1 đã duyệt chờ thu 12.000 đ & bàn giao, 1 đã hoàn tất). 3 sự cố (1 chờ duyệt, 1 cần kiểm tra lại, 1 đã bồi thường). 3 xử lý hết hạn (1 chờ trả, 1 đã quyên góp có biên nhận `QG-...`, 1 đã trả xong) |
| Quyết toán | Đủ cả 4 trạng thái + 1 hợp đồng sẵn sàng lập mới: 1 hợp đồng đủ ĐK lập cuối đợt (435.000 đ), 1 chờ duyệt (285.000 đ), 1 đã duyệt chờ chuyển khoản (427.500 đ), 1 đã chuyển khoản chờ `ngoc@gmail.com` xác nhận (386.250 đ), 2 đã hoàn tất (777.250 đ) |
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

4. Kiểm tra bằng [full-shop-check.sql](sql/full-shop-check.sql) ngay sau khi seed (trước khi mở PDF hợp đồng hoặc ghi giao dịch mới). Cả 28 dòng cần trả về `ok = true`.
