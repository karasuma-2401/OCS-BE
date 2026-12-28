# Kiểm thử edge case luồng ký gửi — 10/12/2026

## Phạm vi và môi trường

Lượt này mở rộng từ [happy path](QA_HAPPY_PATH_2026-12-10.md) theo yêu cầu của người dùng: rà soát code, kiểm thử trường hợp không hợp lệ và thao tác đồng thời, sửa lỗi tái hiện được và ghi lại thay đổi.

- PostgreSQL 17 và Redis 8 chạy trong hai container Docker tạm, chỉ mở trên localhost `55432` và `56379`. Mỗi test PostgreSQL dùng database UUID riêng hoặc bảng TEMP theo fixture hiện có.
- Test HTTP dùng host `Testing`, cookie và CSRF thật của ứng dụng; email và object storage trong host này được giả lập.
- Không dùng `.env`, không ghi vào Neon, không gửi email thật, không thực hiện chuyển khoản ngân hàng ở lượt edge case này. Lượt Neon/SMTP/R2 thật trước đó được ghi riêng trong báo cáo happy path.
- Không thay đổi cấu hình dịch vụ đang dùng của dự án. Docker ở đây phục vụ cô lập dữ liệu cho test âm và kiểm tra ràng buộc/transaction PostgreSQL.

## Lỗi tái hiện và thay đổi

### EC-01 — Quyết toán đồng thời làm exception thoát khỏi service

Hai request cùng tạo lệnh chi hoặc ghi nhận chuyển khoản có thể vượt qua kiểm tra ban đầu. Database vẫn ngăn ghi trùng bằng unique index/Serializable, nhưng service chưa xử lý đầy đủ exception ở `SaveChanges` và `Commit`. Xác nhận nhận tiền hai lần đồng thời cũng ném `DbUpdateConcurrencyException`.

Sửa `SettlementService.cs`: dùng chung `PersistAsync` để lưu và commit; xử lý concurrency, PostgreSQL serialization/deadlock (kể cả exception bị Npgsql bọc), cùng các unique constraint liên quan đến nguồn quyết toán/lệnh chi. Request thua trả conflict để tải lại; auto-confirm hoãn sang lần chạy tiếp theo. Transaction thuộc scope gọi được dispose/rollback; xóa tracked state sau lỗi. Không nuốt lỗi database không thuộc các trường hợp này.

Test ép hai context đọc cùng trạng thái trước khi lưu, kiểm tra chỉ có một payout/expense/notification và đúng tổng tiền. Test dùng chung ảnh cho hai payout còn kiểm tra lỗi có thể phát sinh tại commit.

### EC-02 — Khiếu nại và xác nhận nhận tiền tạo trạng thái mâu thuẫn

Trước sửa: pause xác nhận nhận tiền ngay trước khi lưu, lưu khiếu nại bằng context khác rồi cho xác nhận tiếp tục. Payout trở thành `Completed` trong khi `DisputeStatus=Open`, vì concurrency token cũ chỉ theo `Status` và khiếu nại không đổi status.

Sửa `ConfirmReceivedAsync`: đưa toàn bộ đọc trạng thái, hoàn tất payout, hợp đồng/sự cố liên quan và audit vào transaction Serializable. Khi khiếu nại chen vào, xác nhận trả conflict và không để lại audit hay trạng thái hoàn tất. Auto-confirm cũng xử lý serialization failure, giữ payout/hợp đồng mở khi đang có khiếu nại.

### EC-03 — Ghi chú xác nhận quá dài gây lỗi PostgreSQL

Ghi chú 1.001 ký tự đi vào `DisputeResolutionNote`/`AuditLogs.Reason` có giới hạn 1.000 và gây PostgreSQL `22001` thay vì validation.

Sửa `ConfirmReceivedAsync`: kiểm tra độ dài sau Trim trước khi ghi. Test xác minh 1.001 ký tự bị từ chối và không đổi trạng thái/khiếu nại; 1.000 ký tự vẫn xác nhận và giải quyết khiếu nại được.

### EC-04 — Dùng lại chứng từ bằng URL khác cách viết

`/api/storage/inspections/<key>.jpg` và `/api/Storage/inspections/<key>.jpg` trỏ đến cùng object nhưng phép so sánh chuỗi cũ coi là hai chứng từ. Test tái hiện payout thứ hai được ghi nhận chuyển khoản bằng cùng ảnh.

Sửa `RecordTransferAsync`: chuẩn hóa URL từ storage key đã kiểm tra, cố định prefix và percent-encoding từng segment trước khi so sánh/lưu. Test bổ sung cả alias `%2E` của dấu chấm, giữ payout thứ hai ở `Approved` và không thêm expense.

Tương thích dữ liệu cũ: các URL đã lưu với prefix/escaping không chuẩn được lọc và so sánh thêm theo storage key. Test mô phỏng legacy row xác minh không thể dùng lại ảnh này bằng URL chuẩn mới. Không backfill hoặc sửa lịch sử tài chính.

### EC-05 — Tạo lại QR ghi đè giao dịch đã thu tiền; tạo QR đồng thời sinh nhiều payment

Pause tạo QR `ForceNew` ngay trước khi lưu, cho webhook xác nhận payment cũ thành công rồi tiếp tục tạo QR. Code cũ trả thành công và có thể đổi payment đã thành công thành `Failed`, đồng thời tạo payment mới cho hóa đơn đã trả tiền. Hai yêu cầu tạo QR từ cùng hóa đơn cũng tạo được hai payment pending.

Sửa `VietQrPaymentService.InitiateAsync`: bao toàn bộ đọc hóa đơn/payment, hủy QR cũ và tạo QR mới trong transaction Serializable. Request thua trả conflict, giữ nguyên payment `Success`/invoice `Paid`, hoặc chỉ giữ một payment pending khi chưa trả tiền.

### EC-06 — Webhook VietQR trùng hoặc đụng xử lý hết hạn ném exception

Hai webhook cùng đối soát một payment, hoặc polling đánh dấu hết hạn sau khi webhook vừa thu tiền, làm PostgreSQL ném `40001` ra khỏi service.

Sửa dùng chung `SavePaymentAsync` trong partial `VietQrPaymentService` cho tạo/query/webhook và phí rút sớm. Xử lý lỗi ở cả lưu và commit, nhận diện lỗi Npgsql bị bọc, để scope transaction rollback khi cần thay vì gọi Rollback trên transaction đã kết thúc. Conflict dùng mã `POS.PAYMENT_CONFLICT`; webhook gửi lại sau đó vẫn được nhận là `AlreadyPaid` và không thêm thu tiền/lịch sử bán.

## Ma trận kiểm tra

| Nhóm | Trường hợp đã đưa vào kiểm tra |
|---|---|
| Đăng ký, OTP | Email trùng/sai, tài khoản pending, OTP sai/hết hạn/replay/sai purpose, resend/cooldown, gửi mail thất bại, giới hạn IP/email |
| Phiên và phân quyền | Tài khoản khóa, thu hồi phiên sau đổi mật khẩu/email, thiếu CSRF, khách khác xem/sửa payout, đọc hợp đồng/sản phẩm/biên lai chéo tài khoản, Staff/Customer gọi quyết toán Manager |
| Hồ sơ | Số điện thoại trùng, cập nhật nguyên tử, version cũ, khóa đổi ngân hàng khi có payout pending, masking dữ liệu audit |
| Đặt lịch | Ngày và số lượng không hợp lệ, slot ngừng hoạt động/đầy, đặt đồng thời không vượt sức chứa, rollback lịch khi lưu notification lỗi |
| Tiếp nhận | Thiếu chữ ký/thông tin, lịch chưa check-in, tạo trùng hợp đồng, sửa điều khoản ngoài quyền, commission sai |
| Kho và POS | Sản phẩm hết hạn/không sẵn sàng, cập nhật version cũ, bán cùng món đồng thời chỉ có một hóa đơn/thu tiền, đổi giỏ sau QR chưa trả |
| VietQR | Webhook lặp tuần tự/đồng thời, thiếu tiền, QR hết hạn chen với webhook, tạo QR đồng thời, tạo QR mới chen với webhook đã thu tiền |
| Quyết toán | Phí không hợp lệ, nguồn chưa đủ điều kiện, payout trùng, sửa ngân hàng/phí sau duyệt, từ chối và giải phóng nguồn, chứng từ trùng và alias |
| Nhận tiền/khiếu nại | Sai chủ sở hữu, sai trạng thái, xác nhận lặp tuần tự/đồng thời, khiếu nại chặn auto-confirm, xác nhận và khiếu nại chen nhau, biên 1.000/1.001 ký tự |
| Rút sớm/hết hạn | Hủy/từ chối rồi gửi lại, thanh toán lặp, trả hàng sau thanh toán, job hết hạn chạy lặp, chưa bàn giao không tự quyên góp |
| Redis | Giới hạn đăng nhập/OTP nguyên tử khi nhiều instance gửi đồng thời |

Các nhóm trên gồm test có sẵn được chạy lại và test mới. Đây không phải cam kết đã vét cạn mọi tổ hợp đầu vào, mọi lỗi mạng hay mọi hành vi trên giao diện.

## File mới và sửa trong lượt edge case

| File | Nội dung |
|---|---|
| `src/OCS.Api/Services/SettlementService.cs` | Transaction, conflict, canonical chứng từ và giới hạn ghi chú |
| `src/OCS.Api/Services/VietQrPaymentService.cs` | Transaction tạo QR, conflict khi tạo/query/webhook |
| `src/OCS.Api/Services/VietQrPaymentService.Withdrawals.cs` | Helper lưu payment dùng chung, unwrap lỗi Npgsql, cleanup transaction đúng ownership |
| `tests/OCS.Api.IntegrationTests/ConsignmentEdgeCasePostgresTests.cs` | Test PostgreSQL với gate trước SaveChanges để ép lịch chạy đồng thời; kiểm tra tiền, trạng thái, audit |
| `tests/OCS.Api.IntegrationTests/ConsignmentAccessEdgeCaseTests.cs` | Full flow HTTP rồi kiểm tra truy cập chéo khách, vai trò, CSRF và thao tác lặp |
| `docs/QA_EDGE_CASES_2026-12-10.md` | Báo cáo này |

Không commit/push/deploy. Giữ các thay đổi có sẵn từ lượt happy path, `backend/global.json` và `frontend/package-lock.json` của người dùng.

## Kết quả và bằng chứng

Đã bổ sung 14 test: 13 test PostgreSQL và 1 test HTTP gồm nhiều kiểm tra quyền/CSRF. Không có lỗi còn lại trong các lượt đạt bên dưới.

- Baseline: 517 passed, 1 failed, 1 skipped / 519. Failure là timeout trong `TestDatabase.DisposeAsync` lúc DROP database tạm; test đó đã chạy lại đạt ở lượt targeted, admin connection được tăng Command Timeout lên 120 giây cho lượt cuối. Không sửa logic ứng dụng để né timeout.
- Trước sửa concurrency: 6 failed, 1 passed / 7. Cash checkout đồng thời đã bảo toàn một lần bán; sáu test quyết toán mới tái hiện lỗi.
- Trước sửa giới hạn ghi chú: test PostgreSQL fail với `22001`; test HTTP phân quyền pass (1 failed, 1 passed / 2).
- Trước sửa alias chứng từ: 1 failed / 1, payout thứ hai nhận cùng ảnh qua URL khác cách viết.
- Trước sửa QR: webhook/hết hạn 2 failed / 2 với `40001`; tạo mới/tạo lại QR 2 failed / 2 vì request không bị từ chối và tạo dữ liệu không nhất quán.
- Toàn bộ backend sau sửa quyết toán (trước bốn test QR mới): 528 passed, 0 failed, 1 skipped / 529. Bao gồm toàn bộ PostgreSQL/Redis và các test từng timeout đã qua.
- Nhóm tiền/quyết toán sau sửa QR: 44 passed, 0 failed, 0 skipped; gồm cả 14 test mới và happy path HTTP. Sau bổ sung tương thích chứng từ legacy, chạy lại cùng nhóm: **44 passed, 0 failed, 0 skipped**, thời gian 49 giây (`edge-payment-compatible-final`). Không chạy lại toàn bộ solution sau hai thay đổi QR/legacy; dùng hồi quy tập trung các nhóm bị ảnh hưởng.
- Frontend: `npm test` — 189 passed, 0 failed.
- `git diff --check` đạt ở cả hai repo. Các cảnh báo nullable/analyzer có sẵn trong test không được sửa ngoài phạm vi. Hash `frontend/package-lock.json` vẫn là `C8E3447F497CD26D52F3D8C58AC766BF4399D7EF26D59DC4B1141F7D451E5F27`.
- Đã dọn hai container QA cùng volume dữ liệu giả sau khi test kết thúc; giữ log/TRX để đối chiếu.

Log/TRX ở `tests/OCS.Api.IntegrationTests/TestResults/` (Git ignored): `edge-baseline.*`, `edge-races-before.*`, `edge-fixes.*`, `edge-access-note-before.*`, `edge-proof-before.*`, `edge-final.*`, `edge-qr-before.*`, `edge-qr-create-before.*`, `edge-payment-final.*`, `edge-legacy-proof-before.*`, `edge-payment-compatible-final.*`. Log frontend được chuyển vào cùng thư mục: `edge-frontend.log`.

## Giới hạn và khôi phục

- Edge case được kiểm tra tự động ở HTTP/service/database và test frontend; không click tay toàn bộ trường hợp trên trình duyệt. Không thực hiện load test hoặc giả lập mọi kiểu mất kết nối Neon/SMTP/R2/ngân hàng.
- Thao tác đồng thời có thể trả HTTP 409 để người dùng tải lại thay vì tự lặp lệnh tài chính. Test xác minh không ghi trùng tiền hoặc giữ lại trạng thái dang dở.
- Không thêm migration, đổi schema hay cấu hình dịch vụ. Nếu cần khôi phục code, chỉ đảo các hunk của lượt này trong ba file service; giữ các diff khác của người dùng và lượt happy path.

## Chạy lại

Sau khi có PostgreSQL/Redis **cô lập cho test**:

```powershell
$env:OCS_TEST_POSTGRES = '<isolated-admin-connection-with-create-database;Command Timeout=120>'
$env:OCS_TEST_REDIS = '<isolated-redis-host:port>'
Remove-Item Env:OCS_REAL_QA_ENABLED -ErrorAction SilentlyContinue
dotnet test --no-restore

# Chỉ nhóm edge case mới
dotnet test --no-restore --filter 'FullyQualifiedName~ConsignmentEdgeCasePostgresTests|FullyQualifiedName~ConsignmentAccessEdgeCaseTests'
```

Database fixture có quyền CREATE/DROP database UUID do test tự tạo. Không trỏ biến test vào database có dữ liệu sử dụng chung. Test tích hợp Neon/SMTP/R2 thật vẫn bị skip mặc định để tránh phát sinh ghi ngoài ý muốn.

## Bổ sung sau kiểm tra CI của PR #40

Workflow [48595219572](https://github.com/karasuma-2401/OCS-BE/actions/runs/48595219572) dừng ở `Format Check`: 75 diagnostic `WHITESPACE` trong bốn file test mới (`ConsignmentAccessEdgeCaseTests`, `ConsignmentEdgeCasePostgresTests`, `ConsignmentHappyPathTests`, `RealServicesHappyPathTests`). `Build and Test` cùng `Docker Build Verification` bị skip do phụ thuộc bước format; không có kết quả test/build thất bại trong workflow này.

Đã chạy `dotnet format whitespace` giới hạn đúng bốn file trên để sửa xuống dòng/căn lề. Bản sửa CI không thay đổi production code, quy tắc nghiệp vụ, cấu hình workflow hay cấu hình SDK có sẵn trên máy. Log chẩn đoán và kiểm tra lại nằm trong thư mục `TestResults` được Git ignore, tiền tố `ci-format-`.

Kiểm tra local sau sửa: `dotnet format OCS.sln --verify-no-changes --no-restore --verbosity diagnostic` đạt, exit 0, `Formatted 0 of 455 files`; hai test HTTP `ConsignmentHappyPathTests` và `ConsignmentAccessEdgeCaseTests` ở cấu hình Release đạt **2 passed, 0 failed, 0 skipped**. Đối chiếu nội dung bốn file với HEAD sau khi bỏ khoảng trắng xác nhận không thay đổi ký tự code; `git diff --check` đạt.
