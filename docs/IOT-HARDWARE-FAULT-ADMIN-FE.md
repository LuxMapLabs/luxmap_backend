# FE · Manager báo lỗi phần cứng IoT cho Admin

## Luồng thao tác

1. IoT báo lỗi phần cứng. BE tạo bản ghi sự cố (`Fault`) theo quy tắc chẩn đoán hiện tại.
2. Manager mở chi tiết sự cố, bấm **Báo Admin**, nhập ghi chú nếu cần và xác nhận gửi.
3. Khi API trả `200`, thông báo trong app đã được lưu cho từng Admin đang hoạt động. Email được xử lý nền.
4. Admin mở danh sách thông báo. Khi chọn thông báo của sự cố, FE dùng mã trong `entity_id` để tải chi tiết Fault.

## 1. Màn hình Manager

Tải chi tiết bằng `GET https://luxmap.com.vn/api/v1/faults/{id}`. Dùng `fault_id` để gửi báo cáo.

Hiện nút **Báo Admin** khi thỏa các điều kiện sau.

| Kiểm tra | Điều kiện |
| --- | --- |
| Người dùng | Role `manager` và thuộc phạm vi xã của Fault |
| Loại sự cố | `source_channel === "iot"`, `fault_type === "iot_hardware_fault"` và có `iot_anomaly_code` |
| Trạng thái | `fault_status` là `detected`, `confirmed` hoặc `in_progress`, đồng thời `recovered_at` là `null` |

Dùng dữ liệu Fault để quyết định hiển thị nút. Một mã lỗi trong chẩn đoán tức thời có thể chưa có `fault_id`. API chi tiết Fault hiện chưa trả trạng thái đã báo Admin và `allowed_actions` chưa có hành động này. BE luôn kiểm lại quyền và trạng thái khi nhận request.

Hộp xác nhận hiển thị mã sự cố, mã lỗi, node, mạch và ghi chú tùy chọn tối đa 500 ký tự. Khóa nút gửi trong lúc chờ phản hồi.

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

Gửi `{}` khi để trống ghi chú. BE lấy mã lỗi, xã, node, mạch, tủ và người báo từ Fault và phiên đăng nhập.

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
| `409` | `FAULT_ADMIN_REPORT_NOT_ALLOWED`. Tải lại chi tiết Fault vì loại, trạng thái hoặc tình trạng phục hồi có thể đã đổi. |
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

## Kiểm tra khi tích hợp

- Manager đúng xã gửi được Fault phần cứng đang mở. Nút ẩn với lỗi điện hoặc Fault đã đóng.
- Gửi hai lần cùng Fault trả cùng thời điểm báo. Admin thấy một thông báo cho mỗi tài khoản nhận.
- Admin mở đúng Fault và số chưa đọc giảm sau khi đánh dấu đã đọc.
- Email đang chờ hoặc thất bại vẫn hiển thị **Đã báo Admin** nếu POST đã trả `200`.

[Tài liệu chẩn đoán IoT](IOT-DIAGNOSTICS.md) · [OpenAPI hợp nhất](openapi/luxmap-v1.5.json)
