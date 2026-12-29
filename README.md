# OCS Backend — Hệ thống Quản lý Cửa hàng Ký gửi Quần áo (Old Clothes Store)

RESTful Web API cho hệ thống **OCS (Old Clothes Store)** — nền tảng số hóa toàn diện quy trình vận hành cửa hàng ký gửi thời trang tuần hoàn, từ đặt lịch tiếp nhận, thẩm định, lập hợp đồng PDF, định danh mã vạch độc bản, bán hàng Web POS (tiền mặt & VietQR), xử lý sự cố/rút sớm/hết hạn đến quyết toán minh bạch cho người ký gửi.

> **Đồ án môn học:** Phương pháp phát triển phần mềm hướng đối tượng (`SE100.R112`)  
> **Đơn vị:** Khoa Công nghệ Phần mềm — Trường Đại học Công nghệ Thông tin, ĐHQG-HCM (UIT)  
> **Giảng viên hướng dẫn:** ThS. Huỳnh Thị Hồ Mộng Trinh  
> **Repository Frontend:** [karasuma-2401/OCS-FE](https://github.com/karasuma-2401/OCS-FE)

---

## Mục lục

- [Tổng quan kiến trúc](#tổng-quan-kiến-trúc)
- [Công nghệ sử dụng](#công-nghệ-sử-dụng)
- [Phân hệ nghiệp vụ & Tính năng nổi bật](#phân-hệ-nghiệp-vụ--tính-năng-nổi-bật)
- [Cấu trúc mã nguồn](#cấu-trúc-mã-nguồn)
- [Chạy trên máy cá nhân (Local & Docker)](#chạy-trên-máy-cá-nhân-local--docker)
- [Biến môi trường & Lệnh CLI hỗ trợ](#biến-môi-trường--lệnh-cli-hỗ-trợ)
- [Kiểm thử tự động](#kiểm-thử-tự-động)
- [Tài liệu kỹ thuật](#tài-liệu-kỹ-thuật)
- [Thành viên thực hiện & Đóng góp (Contributors)](#thành-viên-thực-hiện--đóng-góp-contributors)

---

## Tổng quan kiến trúc

Backend được xây dựng theo kiến trúc **Monolithic N-tier tinh gọn** trên `.NET 10`, tách rõ tầng HTTP (`Controllers`), tầng xử lý nghiệp vụ (`Services`), tác vụ nền (`Jobs`), truy xuất dữ liệu (`Repositories` / `UnitOfWork`) và tầng thực thể (`Entities` / `AppDbContext` với 47 `DbSet`, 40 controllers). Toàn bộ lỗi nghiệp vụ được chuẩn hóa qua `Result<T>` / `ApplicationError` và phản hồi theo chuẩn RFC `ProblemDetails`.

<p align="center">
  <img src="docs/images/system-architecture.png" alt="Kiến trúc tổng thể hệ thống OCS" width="760" />
</p>

<p align="center">
  <img src="docs/images/backend-architecture.png" alt="Kiến trúc phân tầng OCS Backend" width="760" />
</p>

---

## Công nghệ sử dụng

| Thành phần | Công nghệ & Thư viện | Vai trò |
| --- | --- | --- |
| ⚙️ Core & API | `.NET 10`, `ASP.NET Core Web API`, `Scalar.AspNetCore` | Cung cấp REST API, OpenAPI & tài liệu tương tác `/scalar/v1` |
| 🗄️ Dữ liệu & ORM | `PostgreSQL (Neon)`, `Entity Framework Core 10`, `Npgsql` | Lưu trữ dữ liệu quan hệ, quản lý migration & Audit Interceptor |
| ⚡ Cache & Tác vụ nền | `Redis`, `Hangfire.AspNetCore`, `Hangfire.PostgreSql` | Distributed cache, nhắc lịch hẹn, xử lý hết hạn & tự hoàn tất quyết toán |
| 🔐 Xác thực & Bảo mật | `JWT Bearer`, `HttpOnly Cookie`, `BCrypt.Net-Next`, `Gmail SMTP` | Đăng nhập/OTP 5 phút, khóa tài khoản sau 5 lần sai, chống CSRF, RBAC chi tiết |
| ☁️ Lưu trữ & Thông báo | `Cloudflare R2 (AWSSDK.S3)`, `Firebase Cloud Messaging` | Lưu trữ ảnh sản phẩm/chứng từ và đẩy thông báo Web Push / In-app |
| 📄 Tài liệu & Mã vạch | `PDFsharp`, `DocumentFormat.OpenXml`, `ZXing.Net` | Xuất hợp đồng ký gửi & hóa đơn PDF, template Word/PDF, sinh mã vạch Code 128 |
| 💳 Thanh toán POS | `VietQR QuickLink` + `Webhook xác thực chữ ký` | Tạo mã QR động cho từng đơn hàng và ghi nhận thanh toán qua webhook |
| 🐳 Triển khai & Test | `Docker`, `Docker Compose`, `xUnit`, `WebApplicationFactory` | Đóng gói container, CI/CD GitHub Actions & kiểm thử tự động |

---

## Phân hệ nghiệp vụ & Tính năng nổi bật

1. **Xác thực, Tài khoản & Phân quyền (RBAC):**
   - Đăng ký, đăng nhập, xác thực OTP qua email (giới hạn thời gian & số lần thử), quên mật khẩu và quản lý hồ sơ cá nhân.
   - Phân quyền chi tiết theo từng quyền chức năng (ví dụ `incidents.review`, `settlements.manage`, `contracts.template.manage`, `appointments.slots.manage`...), kiểm tra trực tiếp ở tầng Backend; hỗ trợ tạo/chỉnh sửa/xóa an toàn vai trò tùy biến.
2. **Đặt lịch, Tiếp nhận & Ký gửi / Thu mua:**
   - Quản lý khung giờ đặt lịch (`ManagedTimeSlots`), nhắc lịch tự động bằng Hangfire (`AppointmentReminderJob`).
   - Kiểm định món đồ khi tiếp nhận, chốt giá và tỷ lệ hoa hồng theo hạng thương hiệu tại thời điểm lập hợp đồng (không bị ảnh hưởng nếu sau này thay đổi cấu hình hạng).
   - Hỗ trợ cả **Ký gửi** (`HD-...`) và **Thu mua đứt** (`BO-...`) với ngưỡng tự duyệt cấu hình được, cùng **Trình quản lý mẫu hợp đồng PDF/Word**.
3. **Kho hàng, Mã vạch độc bản & Remote Scanner:**
   - Mỗi sản phẩm mang mã định danh & mã vạch **Code 128** duy nhất (`OCS-...`, `BO-...`, `SO-...`), lưu vị trí kệ và toàn bộ lịch sử chuyển trạng thái hợp lệ.
   - Hỗ trợ phiên **Remote Scanner** ghép nối bằng QR để nhân viên dùng camera điện thoại quét mã gửi thẳng về máy quầy/kho.
4. **Web POS & Thanh toán VietQR:**
   - Tra cứu nhanh theo mã vạch/GUID, tính tiền mặt (tự tính tiền thừa) hoặc tạo mã **VietQR động** có thời hạn.
   - Hóa đơn bán lẻ (`INV...`) chỉ được chốt khi nhận webhook thanh toán hợp lệ, xuất in dạng PDF.
5. **Xử lý ngoại lệ & Quyết toán minh bạch:**
   - **Rút hàng sớm:** Tính phí rút sớm theo cấu hình, khóa sản phẩm không cho bán trên POS khi đang có phiếu rút sớm.
   - **Xử lý hết hạn:** Tác vụ nền `ExpiryProcessingJob` quét hằng ngày chuyển hàng quá hạn; hỗ trợ trả khách hoặc lập biên nhận quyên góp kèm chứng từ.
   - **Sự cố & Bồi thường:** Lập biên bản kèm ảnh chứng cứ, tạm giữ món hàng khỏi luồng bán, duyệt mức bồi thường.
   - **Quyết toán & Tự hoàn tất 48h:** Bảng đối soát tách rõ tiền bán, hoa hồng, phí dịch vụ và bồi thường; chặn lập nếu còn sự cố/hóa đơn treo; quy trình `Chờ duyệt → Đã duyệt → Đã chuyển → Hoàn tất`, kết hợp `PayoutAutoCompletionJob` tự xác nhận sau 48 giờ nếu khách quên bấm xác nhận.
6. **Audit Log & Báo cáo:**
   - `TimestampSaveChangesInterceptor` và `AuditSaveChangesInterceptor` ghi nhận tự động thay đổi dữ liệu và các thao tác nhạy cảm kèm lý do.
   - Cung cấp API báo cáo doanh thu POS, hoa hồng, thu mua và tổng quan vận hành cửa hàng.

---

## Cấu trúc mã nguồn

Toàn bộ API nằm trong `src/OCS.Api` với các thư mục chính:

```text
backend/
├── src/OCS.Api/
│   ├── Auditing/        # Ngữ cảnh audit (HttpAuditContext, SystemAuditContext)
│   ├── Authorization/   # PermissionAuthorizationHandler & policy provider
│   ├── Common/          # Result<T>, ApplicationError, PagedRequest/Response, VietnamTime
│   ├── Configuration/   # Options binding (Auth, Email, Firebase, Otp, R2, VietQr...)
│   ├── Consts/          # Enum trạng thái, vai trò, mã lỗi nghiệp vụ
│   ├── Context/         # AppDbContext (47 DbSet), Fluent Config, Migrations, Seeders
│   ├── Controllers/     # 40 REST API Controllers
│   ├── Email/           # EmailTemplateBuilder & SmtpEmailSender
│   ├── Entities/        # 48 domain entity files & BaseEntity
│   ├── Extensions/      # DI setup, Pipeline, CliCommandRunner
│   ├── HealthChecks/    # Kiểm tra Neon PostgreSQL, Redis, Cloudflare R2
│   ├── Interfaces/      # Abstractions cho Services & Repositories
│   ├── Jobs/            # 3 Hangfire background jobs
│   ├── Middleware/      # Xử lý request pipeline
│   ├── Models/          # DTOs request/response
│   ├── Repositories/    # UnitOfWork & Repositories
│   ├── Services/        # Nghiệp vụ theo domain (Auth, Consignments, Contracts, Inventory, Pos, Settlements...)
│   └── Storage/         # Cloudflare R2 storage & image validator
├── tests/
│   └── OCS.Api.IntegrationTests/  # Kiểm thử đơn vị & tích hợp (xUnit + WebApplicationFactory)
├── docs/                # Tài liệu kiến trúc, API contract, ERD, seed guide & hình ảnh
├── scripts/             # Script hỗ trợ khởi tạo dữ liệu mẫu (seed-full.ps1)
└── compose.yaml         # Docker Compose (api, redis, optional ngrok tunnel)
```

---

## Chạy trên máy cá nhân (Local & Docker)

**Yêu cầu:** Git, Docker Desktop và PostgreSQL (Neon hoặc local). Cài `.NET 10 SDK` nếu chạy trực tiếp hoặc chạy kiểm thử ngoài Docker.

1. **Clone repository và tạo file cấu hình:**

   ```powershell
   git clone https://github.com/karasuma-2401/OCS-BE.git
   cd OCS-BE
   Copy-Item .env.example .env
   ```

2. **Cập nhật `.env` theo `.env.example`** (xem chi tiết ở mục bên dưới). File `.env` chứa thông tin bí mật và không được commit.

3. **Build API, áp dụng migration và khởi chạy bằng Docker Compose:**

   ```powershell
   docker compose build api
   docker compose run --rm --no-deps api --apply-migrations
   docker compose up -d
   ```

   > Nếu muốn nạp dữ liệu cửa hàng mẫu đầy đủ để demo (32 sản phẩm đang bán, lịch hẹn, hợp đồng, hóa đơn POS, quyết toán...), tham khảo [docs/FULL_SHOP_SEED.md](docs/FULL_SHOP_SEED.md) hoặc chạy `api --seed-demo` trong môi trường `Development`.

4. **Kiểm tra hoạt động:**
   - Liveness: [http://localhost:5204/api/health/live](http://localhost:5204/api/health/live)
   - Readiness (Neon, Redis, R2): [http://localhost:5204/api/health](http://localhost:5204/api/health)
   - Tài liệu API (Scalar): [http://localhost:5204/scalar/v1](http://localhost:5204/scalar/v1)
   - Xem log: `docker compose logs -f api` | Dừng container: `docker compose down`

---

## Biến môi trường & Lệnh CLI hỗ trợ

Các nhóm biến chính trong [.env.example](.env.example):

- `ConnectionStrings__DefaultConnection`: Chuỗi kết nối PostgreSQL theo chuẩn Npgsql (nếu PostgreSQL chạy trên host, dùng `host.docker.internal` thay cho `localhost` khi chạy Docker).
- `Redis__ConnectionString`: Docker Compose tự đặt `redis:6379`. Khi chạy trực tiếp bằng `dotnet run`, để trống để dùng bộ nhớ tạm hoặc đặt `localhost:6379`.
- `Jwt__Key` & `Jwt__Issuer` / `Jwt__Audience`: Khóa ký JWT (tối thiểu 32 ký tự ngẫu nhiên).
- `Accounts__DefaultInternalPassword`: Mật khẩu mặc định khi tạo/đặt lại tài khoản nội bộ (để trống để vô hiệu hóa).
- `Email__*`: Thông tin Gmail SMTP (`Email__Username`, `Email__AppPassword`, `Email__FromAddress`) để gửi OTP và thông báo.
- `R2__*`: Thông tin kết nối Cloudflare R2 qua S3 API (`ServiceUrl`, `AccessKeyId`, `SecretAccessKey`, `BucketName`, `PublicBaseUrl`).
- `Firebase__*`: Thông số Firebase Admin SDK phục vụ Web Push FCM.
- `VietQr__*`: Cấu hình ngân hàng, số tài khoản, template QR và `WebhookSecret` cho thanh toán POS.

Một số cờ CLI tích hợp sẵn trong `OCS.Api` ([CliCommandRunner.cs](src/OCS.Api/Extensions/CliCommandRunner.cs)):
- `--apply-migrations`: Áp dụng EF Core migrations lên database.
- `--check-migrations`: Kiểm tra migration đang chờ trước khi deploy.
- `--check-barcodes`: Kiểm tra sản phẩm thiếu mã vạch hoặc trùng mã vạch.
- `--seed-demo` / `--seed-expiry-demo`: Khởi tạo dữ liệu demo (chỉ cho phép ở môi trường `Development` / `Testing`).

---

## Kiểm thử tự động

Dự án kiểm thử [OCS.Api.IntegrationTests](tests/OCS.Api.IntegrationTests/OCS.Api.IntegrationTests.csproj) sử dụng `xUnit` và `WebApplicationFactory<Program>` với **382 phương thức kiểm thử** (`[Fact]` / `[Theory]`), bao phủ unit test nghiệp vụ và integration test cho HTTP pipeline, xác thực JWT/Cookie/CSRF, phân quyền RBAC, hợp đồng, POS/VietQR, quyết toán và thông báo.

```powershell
dotnet test
```

---

## Tài liệu kỹ thuật

- [Kiến trúc Backend](docs/Architecture.md)
- [Đặc tả API Contract](docs/API_CONTRACT.md)
- [Mô hình dữ liệu](docs/DataModel.md) & [Luồng dữ liệu](docs/DataFlows.md)
- [Hướng dẫn khởi tạo dữ liệu mẫu](docs/FULL_SHOP_SEED.md)
- [Quy trình Barcode](docs/HUONG_DAN_BARCODE.md), [Quản lý mẫu PDF hợp đồng](docs/HUONG_DAN_QUAN_LY_MAU_PDF_HOP_DONG.md), [FCM Notifications](docs/FCM_NOTIFICATIONS.md)

---

## Thành viên thực hiện & Đóng góp (Contributors)

Dự án được thực hiện bởi **5 thành viên** lớp `SE100.R112` — Trường Đại học Công nghệ Thông tin (UIT):

| STT | Họ và tên | MSSV | Vai trò & Đóng góp chính |
| --- | --- | --- | --- |
| 1 | **Lê Minh Thắng** | `24521603` | Quản lý dự án & hạ tầng CI/CD (Azure, Neon, Redis, R2, GitHub Actions); phát triển phân hệ Xác thực (OTP, Quên mật khẩu), Sản phẩm & Kho, Thanh toán VietQR & Webhook, Quyết toán, Hangfire xử lý hết hạn, Hệ thống thông báo (FCM & In-app) |
| 2 | **Nguyễn Chí Nguyên** | `24521186` | Thiết kế Use Case, DFD, kiến trúc hệ thống & mô hình dữ liệu (`Entities`); phát triển phân hệ Quản lý tài khoản, Phân quyền RBAC, Quản lý nhân viên, Hồ sơ & Khách hàng, Rút hàng trước hạn |
| 3 | **Nguyễn Gia Hưng** | `24520604` | Thiết kế CSDL (ERD, lưu vết lịch sử theo thời gian), chuẩn hóa API Contract & xử lý lỗi `ProblemDetails`; phát triển API Catalog công khai, Lập/in Hợp đồng PDF, Mã định danh & in tem Barcode, Xử lý sự cố & bồi thường, Phê duyệt & giải ngân Quyết toán |
| 4 | **Nguyễn An Thùy** | `24521753` | Cấu hình Cloudflare R2; phát triển phân hệ Đặt lịch & nhắc lịch Hangfire, Tiếp nhận ký gửi, Kiểm định sản phẩm, Tính giá/hoa hồng, Tự động xác nhận quyết toán sau 48h, Báo cáo tài chính, Cấu hình hệ thống & Nhật ký kiểm toán (Audit Log) |
| 5 | **Nguyễn Ái My** | `24521092` | Đặc tả yêu cầu (FR/NFR) & Ma trận phân quyền CRUD; thiết kế mô hình thanh toán & đồng bộ POS, phối hợp kiểm thử & chuẩn hóa luồng nghiệp vụ khách hàng và cửa hàng |
