# FE · Manager báo lỗi phần cứng IoT cho Admin

## Luồng thao tác

1. IoT báo lỗi phần cứng. BE tạo bản ghi sự cố (`Fault`) ở lượt đánh giá kế tiếp. `telemetry_stale` thuộc nhóm phần cứng, kể cả khi node online.
2. Manager mở chi tiết sự cố, bấm **Báo Admin**, nhập ghi chú nếu cần và xác nhận gửi.
3. Khi API trả `200`, thông báo trong app đã được lưu cho từng Admin đang hoạt động. Email được xử lý nền.
4. Admin mở danh sách thông báo. Khi chọn thông báo của sự cố, FE dùng mã trong `entity_id` để tải chi tiết Fault.

## 1. Màn hình Manager

Tải chi tiết bằng `GET https://luxmap.com.vn/api/v1/faults/{id}`. Dùng `fault_id` để gửi báo cáo.

Hiện nút **Báo Admin** khi thỏa các điều kiện sau.

| Kiểm tra | Điều kiện |
| --- | --- |
| Người dùng | Role `manager` và thuộc phạm vi xã của Fault |
| Loại sự cố | `source_channel === "iot"`, có `iot_anomaly_code` và `admin_report.status === "not_reported"` |
| Trạng thái | `detected`, `confirmed`, `in_progress`: gửi được cả khi `recovered_at` có giá trị. `rejected` cũ chỉ gửi được nếu BE xác minh tự từ chối do phục hồi qua audit; từ chối thủ công, `resolved`, `verified` không được báo mới. |

Dùng dữ liệu Fault để quyết định hiển thị nút. Một mã lỗi trong chẩn đoán tức thời có thể chưa có `fault_id`. Danh sách và chi tiết Fault đều trả `admin_report`. Dùng `not_reported` để hiện nút, `reported` để hiện **Đã báo Admin**, và `completed` để hiện **Admin đã hoàn thành**. Lỗi ngoài luồng này có `admin_report: null`. BE luôn kiểm lại quyền và trạng thái khi nhận request.

Hộp xác nhận hiển thị mã sự cố, mã lỗi, node, mạch và ghi chú tùy chọn tối đa 500 ký tự. Nếu recovered_at có giá trị, hiển thị “Đã tự phục hồi — gửi Admin kiểm tra” và thời điểm phục hồi. Không ẩn nút chỉ vì lỗi đã phục hồi. Với rejected cũ, API hiện không công bố audit/người duyệt trong Fault JSON; FE có thể cho thử gửi khi có recovered_at + not_reported và xử lý 409 nếu BE xác định từ chối thủ công hoặc thiếu bằng chứng. Khóa nút gửi trong lúc chờ phản hồi.

## 2. Gửi báo cáo

```http
POST https://luxmap.com.vn/api/v1/faults/FAULT-0034/report-to-admin
Authorization: Bearer <manager_access_token>
Content-Type: application/json
```

```json
{
  "note": "Node vẫn online nhưng không đọc được INA226."
}
```

Gửi `{}` khi để trống ghi chú. BE lấy mã lỗi, xã, node, mạch, tủ và người báo từ Fault và phiên đăng nhập. Không đổi fault_status hoặc recovered_at khi gửi. Với lỗi đã phục hồi, cả thông báo trong app và email có câu “Lỗi phần cứng đã tự phục hồi, Manager đề nghị kiểm tra.” cùng thời điểm phát hiện/phục hồi theo giờ Việt Nam. Nội dung là bản chụp lúc gửi; gửi lại giữ nguyên nội dung ban đầu.

Ví dụ HTTP `200`.

```json
{
  "fault_id": "FAULT-0034",
  "reported_to_admin_at": "2026-12-12T12:00:00Z",
  "notification_count": 2,
  "email_status": "queued"
}
```

Hiển thị **Đã báo Admin** sau `200`. `notification_count` là số thông báo đã lưu trong app. Đổi giờ UTC của `reported_to_admin_at` sang giờ địa phương khi hiển thị.

| `email_status` | Nhãn gợi ý |
| --- | --- |
| `queued` | Email đang chờ gửi hoặc chờ thử lại |
| `sent` | Máy chủ mail đã tiếp nhận tất cả email |
| `partial_failed` | Một số email không gửi được |
| `failed` | Email không gửi được |

Thông báo trong app vẫn có hiệu lực nếu email lỗi. BE tự thử lại tối đa ba lần gửi cho mỗi Admin. Khi request timeout, người dùng có thể bấm thử lại. Với cùng `fault_id`, API trả thông tin lượt báo đã lưu và trạng thái email hiện tại. Lần gọi lại giữ ghi chú ban đầu và không tạo thêm thông báo. Hiện chưa có endpoint GET riêng cho trạng thái gửi, nên FE hiển thị trạng thái nhận được từ POST và dùng nút thử lại cho lỗi request.

| HTTP | Mã lỗi và xử lý |
| --- | --- |
| `400` | Kiểm tra body JSON và độ dài ghi chú. |
| `401` | Phiên hết hạn hoặc thiếu thông tin đăng nhập. Dùng luồng xác thực hiện có. |
| `403` | Tài khoản không có quyền Manager. |
| `404` | `FAULT_NOT_FOUND`. Sự cố không tồn tại hoặc nằm ngoài phạm vi xã. |
| `409` | `FAULT_ADMIN_REPORT_NOT_ALLOWED`. Tải lại chi tiết Fault vì loại hoặc trạng thái đã đổi, hoặc rejected cũ không có bằng chứng tự phục hồi hợp lệ. Phục hồi tự nó không chặn gửi. |
| `409` | `FAULT_ADMIN_NO_RECIPIENT`. Hiển thị “Chưa có Admin đang hoạt động để nhận báo cáo”. |

## 3. Màn hình Admin

Dùng các API thông báo hiện có với token của `system_admin`.

| Thao tác | API |
| --- | --- |
| Tải thông báo chưa đọc | `GET https://luxmap.com.vn/api/v1/notifications?unread_only=true&page=1&page_size=20` |
| Lấy số chưa đọc | `GET https://luxmap.com.vn/api/v1/notifications/unread-count` |
| Đánh dấu đã đọc | `POST https://luxmap.com.vn/api/v1/notifications/{notificationId}/read` |
| Mở chi tiết | `GET https://luxmap.com.vn/api/v1/faults/{id}` với `id = entity_id` |

Dùng `items[]` trong danh sách thông báo. Mỗi item báo lỗi phần cứng có cấu trúc như sau.

```json
{
  "notification_id": "NTF-000042",
  "type": "fault_reported",
  "title": "Manager báo lỗi phần cứng IoT",
  "body": "Sự cố: FAULT-0034 · Không đọc được cảm biến INA226 (ina226_read_failed)",
  "entity_type": "fault",
  "entity_id": "FAULT-0034",
  "created_at": "2026-12-12T12:00:00Z",
  "read_at": null
}
```

`fault_reported` là loại thông báo dùng chung. Khi `entity_type === "fault"`, dùng `entity_id` để mở đúng sự cố và đánh dấu đã đọc bằng `notification_id`. Hiển thị `body` dưới dạng văn bản, giữ xuống dòng khi có. Đánh dấu đã đọc chỉ tác động lên thông báo.

**Điểm tích hợp FE**. Trong bản FE đã kiểm tra, luồng điều hướng thông báo Fault đang dùng `/dashboard?fault=...` của Manager/Superior. Admin cần đích trong phần Admin. Có thể dùng `/admin/iot-bridge?fault=FAULT-0034`, đọc tham số `fault` và tải chi tiết bằng API ở trên. Email đã trỏ đến đường dẫn này. Trang hiện tại có thể mở cho Admin, còn tự bật chi tiết từ tham số là phần FE cần bổ sung.

## 4. Admin hoàn thành sự cố

Khi `admin_report.status === "reported"`, Admin có thể hoàn thành lỗi còn mở dù đã phục hồi, hoặc lỗi rejected cũ đã được xác minh tự phục hồi. Từ chối thủ công và resolved/verified không được hoàn thành mới qua API này.

```http
POST /api/v1/faults/{id}/complete-admin-report
Authorization: Bearer <admin_access_token>
Content-Type: application/json
```

```json
{
  "note": "Đã thay INA226 và kiểm tra node gửi dữ liệu trở lại."
}
```

API trả HTTP 200 với đối tượng `admin_report` gồm `status`, `reported_at`, `completed_at`, `completed_by` và `completion_note`. Khi thành công, tải lại chi tiết Fault: lỗi còn mở chuyển `fault_status: "resolved"`; lỗi tự rejected cũ giữ rejected. Cả hai giữ recovered_at, có admin_report.status=completed. Việc hoàn thành kiểm tra không mở lại sự cố cũ. Manager nhận thông báo trong app và thấy trạng thái hoàn thành trên lần đọc tiếp theo.

HTTP 409 `FAULT_IN_ACTIVE_REPAIR` nghĩa là sự cố đang thuộc phiếu sửa chữa. HTTP 409 `FAULT_ADMIN_REPORT_NOT_ALLOWED` nghĩa là sự cố chưa được báo Admin hoặc đã đóng. Nếu người dùng gửi lại sau khi Admin đã hoàn thành, BE trả kết quả cũ.

## Kiểm tra khi tích hợp

- Manager đúng xã gửi được Fault phần cứng đang mở. Gửi được cả khi đã phục hồi. Nút ẩn với lỗi điện và resolved/verified; rejected cũ phải qua kiểm tra BE như trên.
- Gửi hai lần cùng Fault trả cùng thời điểm báo. Admin thấy một thông báo cho mỗi tài khoản nhận.
- Admin mở đúng Fault và số chưa đọc giảm sau khi đánh dấu đã đọc.
- Email đang chờ hoặc thất bại vẫn hiển thị **Đã báo Admin** nếu POST đã trả `200`.

[Tài liệu chẩn đoán IoT](IOT-DIAGNOSTICS.md) · [OpenAPI hợp nhất](openapi/luxmap-v1.5.json)


## Chống gửi trùng và dữ liệu cũ

Chống trùng theo fault_id, không theo thời điểm phục hồi. Gửi đồng thời hoặc gửi lại sau khi Admin hoàn thành trả lượt gửi đầu, không tạo thêm thông báo/email job. Retry SMTP giữ cơ chế cũ (tối đa ba lần, cùng Message-ID), không bảo đảm tuyệt đối một email trong trường hợp SMTP đã nhận nhưng kết nối bị ngắt trước xác nhận.

Code mới ghi nhận phục hồi bằng recovered_at, giữ trạng thái mở. Với dữ liệu cũ rejected: cần recovered_at khác null, confirmed_by null trong DB, có audit actor_kind=iot/action=rejected và không có audit quyết định confirmed/rejected của user. Không suy từ nội dung note. Thiếu bằng chứng trả 409, không migration hoặc tự mở lại Fault. telemetry_stale vẫn thuộc nhóm hardware. Đợt này cập nhật BE/OpenAPI/tài liệu, không sửa code giao diện.
