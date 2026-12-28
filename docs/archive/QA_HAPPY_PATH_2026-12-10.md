# Kiểm thử happy path: đăng ký → ký gửi → nhận tiền

Ngày thực hiện: **10/12/2026**, múi giờ Việt Nam. Lượt đầu: **local, dữ liệu giả, chuyển tiền mô phỏng**. Lượt bổ sung dùng Neon dev/test, SMTP App Password và R2 thật được ghi riêng ở cuối báo cáo.

## Kết quả lượt đầu

Đã thực hiện trọn luồng bằng **giao diện trình duyệt** và bằng **test HTTP tự động**. Sản phẩm bán giá **1.000.000đ**, hoa hồng cửa hàng **20% = 200.000đ**, phí dịch vụ **0đ**, khách xác nhận nhận **800.000đ**. Lệnh chi và hợp đồng đều kết thúc ở `Completed`.

Không bổ sung kịch bản edge case. Bộ test hiện có được chạy để kiểm tra hồi quy sau thay đổi.

## Phạm vi và môi trường

- Frontend: React/Vite; truy cập `http://localhost:3000`.
- Backend QA: ứng dụng API thật được khởi chạy qua `WebApplicationFactory`, environment `Testing`, database EF Core InMemory riêng cho từng test.
- Email OTP được nhận qua `TestInboxEmailSender`; lưu trữ ảnh/chứng từ dùng S3 adapter trong bộ nhớ. Không gửi email, kết nối R2/Firebase hoặc chuyển tiền thật.
- Cookie đăng nhập, phân quyền theo vai trò, CSRF, controller, service nghiệp vụ, repository đọc/ghi, timestamp và audit interceptor được sử dụng trong kịch bản HTTP.
- Khóa dòng PostgreSQL được thay bằng thao tác rỗng trong adapter **chỉ dành cho test**; transaction InMemory được bỏ qua có chủ đích. Kết quả không xác nhận tính đúng đắn của SQL, migration, ràng buộc hoặc cạnh tranh giao dịch trên PostgreSQL.
- Không chạy ứng dụng backend bằng cấu hình `.env` thật; không thay đổi database bên ngoài workspace.

## Các bước đã kiểm tra

| Bước | Vai trò | Kết quả mong đợi và thực tế |
| --- | --- | --- |
| Truy cập khi chưa đăng ký | Khách vãng lai | Hiển thị biểu mẫu đăng ký; API `/auth/me` trả 401 khi chưa có phiên |
| Đăng ký tài khoản | Khách | Tạo tài khoản chờ kích hoạt và challenge OTP, chuyển tới màn hình kiểm tra email |
| Xác thực OTP | Khách | Dán mã 6 số từ hộp thư giả, kích hoạt thành công, chuyển sang đăng nhập |
| Đăng nhập | Khách | Đăng nhập bằng email/mật khẩu mới; có cookie phiên, vai trò `Customer` và quyền đặt lịch |
| Đặt lịch | Khách | Chọn ngày 11/12, khung 09:00–10:00, 1 món; lịch được lưu và có trong lịch sử |
| Tiếp nhận theo lịch | Staff | Xem đúng khách theo lịch, cập nhật địa chỉ/tài khoản ngân hàng, thêm sản phẩm đạt thẩm định |
| Xem và ký hợp đồng | Staff + khách giả | Đúng giá 1.000.000đ, hoa hồng 20%, dự kiến khách nhận 800.000đ; vẽ chữ ký và lưu thành công |
| Kiểm tra sau tiếp nhận | Staff | Có mã hợp đồng/barcode; sản phẩm `PendingProcessing`, lịch hẹn `Completed` |
| Xếp kệ và mở bán | Staff | Chọn kệ `QA-A1`, lưu vị trí, xác nhận đưa lên bán; sản phẩm `OnSale` |
| Bán hàng POS | Staff | Thêm đúng món, nhận đủ 1.000.000đ tiền mặt giả, tiền thừa 0đ; xuất hóa đơn thành công, sản phẩm `Sold` |
| Lập quyết toán | Manager | Hàng đã bán hết nên được quyết toán trước ngày hết hạn; bảng kê +1.000.000đ tiền bán, −200.000đ hoa hồng, thực chi 800.000đ |
| Duyệt lệnh chi | Manager | `Pending` → `Approved`; hiển thị đúng tài khoản thụ hưởng |
| Chứng từ và chuyển khoản | Manager | Tải ảnh PNG giả, ghi mã giao dịch mô phỏng; `Approved` → `Transferred`, lưu giao dịch chi và thông báo cho khách |
| Đối chiếu khoản nhận | Khách | Xem được 800.000đ, bảng kê 2 dòng, ngân hàng, mã giao dịch và ảnh chứng từ qua endpoint bảo vệ |
| Xác nhận đã nhận tiền | Khách | `Transferred` → `Completed`; ghi nhận thời điểm khách xác nhận |
| Theo dõi ký gửi sau nhận tiền | Khách | Hợp đồng “Đã hoàn tất”, 1 sản phẩm đã bán, đã quyết toán 800.000đ |

Test HTTP còn đối chiếu database: đúng 1 giao dịch thu 1.000.000đ và 1 giao dịch chi 800.000đ, thông báo dẫn tới lệnh chi của khách và audit `ConfirmReceived`.

## Dữ liệu minh chứng trên trình duyệt

Tất cả thông tin dưới đây là dữ liệu QA giả, không phải giao dịch thật:

| Đối tượng | Giá trị |
| --- | --- |
| Tài khoản khách | `ui.consignor@example.com` |
| Nhân viên / quản lý | `qa.staff@example.com` / `qa.manager@example.com` |
| Mã lịch hẹn | `APT-261210-3636` |
| Hợp đồng | `HD-20261210-001` |
| Sản phẩm / barcode | Áo khoác QA UI / `OCS-261210-0001` |
| Hóa đơn | `INV20261210134303836` |
| Lệnh chi | `PO-20261210134354-4ae865f43a` |
| Mã chuyển khoản mô phỏng | `QA-SIMULATED-UI-TRANSFER-001` |
| Kết quả cuối | Lệnh chi “Đã hoàn tất”; hợp đồng “Đã hoàn tất”; đã quyết toán **800.000đ** |

## Lỗi đã tìm và sửa

### Thông tin bên nhận ký gửi thay đổi trên bản xem/in sau lưu

**Tái hiện:** mở tiếp nhận theo lịch, xem hợp đồng và ký; bản xem trước ghi `QA Staff`, chức vụ `Staff`, điện thoại `0900000001`. Sau khi lưu, bản xem/in ghi “Nhân viên tiếp nhận”, không có chức vụ/điện thoại. Khi mẫu chưa cấu hình tên tổ chức, tên mặc định cũng khác bản xem trước.

**Nguyên nhân:** `ReceptionPrintModal` đọc `(contract as any).employeeName`, nhưng `ReceptionContractResult` từ API không có trường này. Component cha không truyền thông tin nhân viên; bản in cũng không truyền chức vụ/điện thoại xuống `UnifiedContractSheet`. Hai chỗ dùng tên tổ chức mặc định khác nhau.

**Thay đổi:**

| File | Nội dung |
| --- | --- |
| `frontend/src/components/shop/reception/ConsignmentReceptionModal.tsx` | Truyền tên, vai trò và điện thoại của nhân viên hiện tại vào bản xem/in, cùng nguồn dữ liệu với bản xem trước khi ký |
| `frontend/src/components/shop/reception/ReceptionPrintModal.tsx` | Thêm prop nhân viên có kiểu dữ liệu rõ ràng; truyền đủ ba trường cho `UnifiedContractSheet`; bỏ cách đọc trường không tồn tại qua `any`; thống nhất tên tổ chức mặc định |
| `frontend/tests/contract-web-render.test.mjs` | Thêm test hồi quy xác nhận tên, chức vụ, điện thoại và tổ chức mặc định xuất hiện trong HTML của bản xem/in |

Test render mới và các test hợp đồng hiện có đều đạt. Đây là sửa đổi hiển thị/in; không thay đổi quy tắc tính tiền, API nghiệp vụ hoặc schema database. Chưa kiểm tra máy in vật lý.

## Test tự động được bổ sung

File: `backend/tests/OCS.Api.IntegrationTests/ConsignmentHappyPathTests.cs`.

- `NewCustomerCanRegisterConsignSellAndConfirmReceiptThroughHttp`: một kịch bản liên tục từ anonymous → register → OTP → login → appointment → reception/signature → inventory → cash POS → settlement → proof upload/read → customer confirmation → completed contract.
- Dùng ba HTTP client có cookie riêng cho Customer, Staff và Manager. Lấy CSRF token thật trước các mutation; không dùng header bypass CSRF.
- Seed chỉ danh mục, thương hiệu, kệ, khung giờ, mẫu hợp đồng và hai tài khoản nội bộ giả. Tài khoản khách, lịch hẹn, hợp đồng, sản phẩm, hóa đơn và lệnh chi đều được tạo qua API.
- `ConsignmentHappyPathFactory`, `MemoryObjectStore` và `InMemoryAuthRepository` chỉ phục vụ kiểm thử, không được đăng ký trong ứng dụng production.

## Kết quả chạy kiểm tra lượt đầu

| Kiểm tra | Kết quả |
| --- | --- |
| Frontend `npm test` | **189 passed, 0 failed** |
| Frontend test render hợp đồng | **3 passed, 0 failed** |
| Frontend `npm run build` | **Passed**, bao gồm TypeScript và Vite |
| Backend happy path mới | **1 passed, 0 failed** |
| Backend toàn bộ solution | **480 passed, 0 failed, 38 skipped**, tổng 518 |
| `git diff --check` ở cả hai repository | **Passed** |

38 test bị bỏ qua thuộc PostgreSQL/Redis và các test phụ thuộc chúng; chưa cấu hình hạ tầng kiểm thử riêng cho lần chạy này. Không coi các test skipped là passed.

Build vẫn có cảnh báo bundle Vite lớn hơn 500 kB và cảnh báo nullable/analyzer sẵn có trong bộ test backend. Không mở rộng sang tối ưu bundle, nâng dependency hoặc xử lý cảnh báo ngoài phạm vi.

Log cuối được giữ trong `backend/tests/OCS.Api.IntegrationTests/TestResults/`: `qa-happy-path-full.trx`, `qa-backend-tests.log`, `qa-frontend-tests.log`, `qa-frontend-build.log` (thư mục kết quả được Git ignore).

## Lưu ý cấu hình local và bảo toàn thay đổi

- Ban đầu thiếu `pdfjs-dist` trong `node_modules`, khiến build TypeScript lỗi. Đã khôi phục dependency bằng `npm ci --ignore-scripts`; không sửa manifest hoặc lockfile. Build sau đó đạt.
- `.env` frontend hiện trỏ API tới `http://localhost:5204/api`. Dùng cùng hostname `localhost` cho frontend/API; `127.0.0.1` và `localhost` là hai site khác nhau đối với cookie `SameSite=Lax`, có thể gây lỗi CSRF. Không sửa `.env` của người dùng.
- Có một lần công cụ chọn tệp bị treo. Đã khôi phục qua input file của trình duyệt và hoàn thành upload, chuyển khoản mô phỏng, đọc chứng từ và xác nhận nhận tiền. Đây không được ghi nhận là lỗi sản phẩm.
- Giữ nguyên thay đổi có sẵn trong `backend/global.json` và `frontend/package-lock.json`. Hash SHA-256 lockfile trước/sau cài dependency: `C8E3447F497CD26D52F3D8C58AC766BF4399D7EF26D59DC4B1141F7D451E5F27`.
- Không commit, push, deploy hoặc thực hiện giao dịch ngoài môi trường QA local.
- Sau kiểm thử đã dừng frontend/API QA, xóa host tạm và dữ liệu giả trong bộ nhớ; chỉ giữ code test, bản sửa, báo cáo và log kết quả.

## Chạy lại

Từ `backend`:

```powershell
dotnet test tests/OCS.Api.IntegrationTests --filter FullyQualifiedName~ConsignmentHappyPathTests
dotnet test OCS.sln
```

Từ `frontend`:

```powershell
npm test
npm run build
```

Muốn kiểm chứng môi trường gần production hơn, cần một lần chạy riêng với PostgreSQL, Redis, email và object storage dành cho test. Lần kiểm thử này không xác nhận chuyển tiền ngân hàng thật, SMTP thật, R2 thật, FCM, in vật lý hoặc các nhánh VietQR, hết hạn, rút hàng, sự cố và khiếu nại.

## Lượt bổ sung: Neon dev/test, SMTP App Password và R2 thật

Người dùng xác nhận Neon trong `backend/.env` chỉ dùng cho dev/test. Cấu hình dịch vụ hiện có được giữ nguyên; không thay SMTP/R2/Neon bằng các dịch vụ local.

- Image `ocs-api:local` đã build thành công bằng `docker compose build api` và Dockerfile gốc. Đây là xác nhận build image, chưa phải kết quả kiểm thử runtime trong container.
- Sau trao đổi về vai trò Docker, lượt kiểm thử nghiệp vụ bổ sung chạy API local ở environment `Development`, sử dụng `.env` hiện có. Docker không phải điều kiện bắt buộc để kiểm tra các tích hợp này.
- Stack PostgreSQL/Mailpit/MinIO thay thế được dựng nhầm trong lúc chuẩn bị đã bị dừng và gỡ cấu hình; stack này chưa được dùng để kết luận nghiệp vụ.
- Kiểm tra chỉ đọc phát hiện Neon thiếu migration `20261209031031_PersistNotificationCategoryAndLink`. Đã đọc migration và áp dụng thành công trên database dev/test: thêm hai cột nullable `Category` và `Link` vào `Notifications`, không xóa hay ghi đè hàng dữ liệu hiện có. Lần kiểm tra sau không còn migration chờ áp dụng.
- API readiness đã xác nhận kết nối Neon và R2. SMTP thật đã gửi OTP thành công tới một Gmail alias do người dùng cung cấp hộp thư nhận; không lưu App Password hoặc thông tin xác thực vào báo cáo/source.
- Người dùng đã xác nhận thư đến hộp thư thật bằng ảnh và cung cấp OTP. Mã được dùng để kích hoạt tài khoản, sau đó file OTP tạm đã được xóa.
- **Test `NeonSmtpAndR2SupportTheCompleteConsignmentHappyPath` đã Passed (1/1)**. Luồng HTTP dùng repository, transaction và khóa dòng PostgreSQL thật; lưu hợp đồng/sản phẩm/hóa đơn/lệnh chi trên Neon; gửi OTP bằng SMTP thật; tải chứng từ và đọc lại chứng từ qua R2 thật; khách xác nhận nhận tiền và hợp đồng kết thúc ở `Completed`.
- Hai tài khoản nội bộ QA có tên/email riêng của lượt chạy đã được tự động vô hiệu hóa và thu hồi phiên trong phần cleanup. Lịch sử tài chính và tài khoản khách QA được giữ lại trên Neon dev/test để đối chiếu; không thay đổi quyền/tài khoản nội bộ có sẵn.
- API local do agent khởi chạy đã được dừng sau khi hoàn tất kiểm thử. Không có API/container QA tiếp tục thực hiện tác vụ nền của lượt chạy này.
- `.env` hiện để Redis trống, nên API local dùng memory cache theo cấu hình phát triển. Lượt này không xác nhận Redis thật hoặc hành vi nhiều instance.

Minh chứng lượt dịch vụ thật:

| Đối tượng | Kết quả |
| --- | --- |
| Hợp đồng trên Neon | `5b3bbb06-a1ab-4e34-a8bb-fde913d1d3d9` / `HD-20261210-001` |
| Lệnh chi trên Neon | `PO-20261210144236-af09d2d52b` |
| Tiền bán / hoa hồng / thực chi | 1.000.000đ / 200.000đ / **800.000đ** |
| Khách xác nhận | **21:42:41 ngày 10/12/2026** (giờ Việt Nam) |
| Trạng thái cuối | Lệnh chi `Completed`, hợp đồng `Completed`, đã quyết toán 800.000đ |
| SMTP | Gửi thật thành công; người dùng xác nhận nhận được thư |
| R2 | Upload ảnh PNG thật; API kiểm tra object tồn tại và khách tải lại đúng nội dung chứng từ |
| Mã OTP | Được sử dụng và xóa khỏi file tạm; không ghi mã vào báo cáo |

Thay đổi mã kiểm thử bổ sung:

| File | Nội dung |
| --- | --- |
| `ConsignmentHappyPathTests.cs` | Tách kịch bản HTTP dùng chung; cho phép truyền tài khoản/catalog của lượt kiểm thử; sinh email/số điện thoại QA riêng; chọn khung giờ khả dụng từ API; đối chiếu giao dịch và audit đúng đối tượng của lượt chạy; bổ sung username hợp lệ cho fixture nội bộ |
| `RealServicesHappyPathTests.cs` | Test chỉ chạy khi bật `OCS_REAL_QA_ENABLED=true`; đọc cấu hình thật từ file `.env` được chỉ định, nhận OTP từ file tạm Git ignored; tạo hai tài khoản nội bộ QA có mật khẩu ngẫu nhiên, tự vô hiệu hóa và thu hồi phiên sau lượt chạy; giữ lịch sử tài chính để đối chiếu |

Kịch bản InMemory sau khi tách phần dùng chung đã chạy lại thành công (1/1). Lượt dịch vụ thật cũng thành công (1/1). Lượt dịch vụ thật vẫn mô phỏng việc cửa hàng chuyển tiền; endpoint ghi nhận chứng từ không thực hiện chuyển khoản ngân hàng.

Log bổ sung nằm trong `tests/OCS.Api.IntegrationTests/TestResults/`: `qa-docker-real-services-build.log`, `qa-neon-schema-check.log`, `qa-neon-migration.log`, `qa-real-api.log`, `qa-real-services-tests.log`, `qa-real-services.trx`, `qa-real-services-result.json`. File OTP tạm được xóa ngay khi test đọc được mã hợp lệ.

Docker restore có cảnh báo `NU1903` cho dependency bắc cầu `Microsoft.Bcl.Cryptography 10.0.2` ([GHSA-jhxf-6qff-p2jg](https://github.com/advisories/GHSA-jhxf-6qff-p2jg)). Chưa nâng dependency hoặc đánh giá khả năng ảnh hưởng trong lượt happy path này.

Chạy lại test tích hợp thật chỉ sau khi xác nhận database dev/test và hộp thư nhận:

```powershell
# Chạy API local bằng cấu hình .env hiện có
dotnet run --project src/OCS.Api --launch-profile http

# Trong terminal khác, dùng đường dẫn tuyệt đối tới .env và file OTP tạm trong TestResults
$env:OCS_REAL_QA_ENABLED = 'true'
$env:OCS_REAL_QA_API_URL = 'http://localhost:5204'
$env:OCS_REAL_QA_ENV_FILE = '<absolute-path-to-backend>/.env'
$env:OCS_REAL_QA_EMAIL = '<authorized-new-test-email>'
$env:OCS_REAL_QA_OTP_FILE = '<absolute-path-to-backend>/tests/OCS.Api.IntegrationTests/TestResults/qa-real-otp.txt'
dotnet test tests/OCS.Api.IntegrationTests --filter FullyQualifiedName~RealServicesHappyPathTests
```

Khi test báo `REAL_QA_WAITING_FOR_EMAIL_OTP`, người nhận cung cấp mã 6 số vào file OTP đã cấu hình trong vòng 4 phút. Test này tạo dữ liệu thật trên môi trường dev/test và upload chứng từ lên R2; mặc định bị skip nếu không bật rõ `OCS_REAL_QA_ENABLED=true`.
