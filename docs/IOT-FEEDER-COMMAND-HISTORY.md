# Feeder: node điều khiển và lịch sử lệnh

Quyết định IOT-FEEDER-COMMAND-HISTORY-1 (29/11/2026, SELF-SIGNED). Thay đổi BE/OpenAPI, không sửa FE.

## 1. Node đang gắn feeder

```http
GET https://luxmap.com.vn/api/v1/assets/feeders?page=1&page_size=20
GET https://luxmap.com.vn/api/v1/assets/feeders/FDR-012
```

Cả bản ghi danh sách và `feeder` trong chi tiết bỏ `control`, thêm `node_id`. Ví dụ rút gọn:

```json
{
  "feeder": {
    "feeder_id": "FDR-012",
    "node_id": "NODE-006",
    "power_state": "normal",
    "lamp_state": "on"
  }
}
```

Ưu tiên liên kết nguồn Bridge trực tiếp. Thiết bị dùng kênh relay cũ vẫn có mã node từ liên kết relay; bảng và xử lý relay nội bộ không bị xóa. Chưa có liên kết hoặc đã gỡ/xóa node thì `node_id` null. Offline không làm mất mã đang gán. Mã này không đảm bảo gửi lệnh sẽ thành công: BE vẫn kiểm quyền, nguồn và kết nối gateway.

FE đọc `feeder.node_id`, rồi gửi POST `/api/v1/iot/nodes/{nodeId}/command` bằng token Manager đúng xã. GET `/api/v1/iot/nodes/{nodeId}/command` vẫn đọc lệnh thành công gần nhất. Không đổi body gửi lệnh, không có bước gán relay riêng cho luồng Bridge.

## 2. Lịch sử lệnh theo feeder

```http
GET https://luxmap.com.vn/api/v1/iot/feeders/FDR-012/command/history?page=1&page_size=20
```

Bearer token có ReadNetwork, feeder trong phạm vi xã. Body none. `page` từ 1, `page_size` tối đa 200. Feeder ngoài phạm vi hoặc không tồn tại trả 404. Feeder chưa có lệnh trả trang rỗng. Thứ tự mới nhất trước theo thời điểm yêu cầu/sự kiện, có thứ tự phụ ổn định.

Ví dụ minh họa rút gọn:

```json
{
  "page": 1,
  "page_size": 20,
  "total": 1,
  "items": [{
    "command_id": "2d98ee31b3744530a7be08921858a837",
    "node_id": "NODE-006",
    "feeder_id": "FDR-012",
    "server_id": "iot-server-01",
    "device_id": "LUXMAP-P001",
    "mode": "MANUAL",
    "command": "ON",
    "auto_schedule": null,
    "requested_by": "Nguyễn Tiến",
    "requested_at": "2026-11-29T09:42:00Z",
    "bridge_accepted_at": "2026-11-29T09:42:00.100Z",
    "status": "success"
  }]
}
```

Giữ các trường `auto_type`, `expires_at`, `executed_at`, `acknowledged_at`, `late_ack` của DTO hiện tại; chúng không được liệt kê hết trong ví dụ rút gọn. `status`: pending/success/expired, giữ hạn thực thi 20 giây và kiểm ACK muộn có thời điểm thực thi hợp lệ. Chuyển trạng thái AUTO do node báo có `requested_by: sensor` và giữ loại AUTO.

Lệnh thủ công lấy `feeder_id` đã lưu trong audit lúc gửi. AUTO đối chiếu giờ sự kiện với khoảng gán node/device/server vào feeder. Chuyển node sang feeder khác không chuyển theo lịch sử cũ. Nhiều node qua các lần thay được gộp chung rồi phân trang. Xóa node/server vẫn giữ lịch sử và mã node gốc trên từng item. Không suy đoán feeder cho bản ghi cũ thiếu feeder_id.

## 3. Endpoint cũ đã bỏ

`GET /api/v1/iot/nodes/{nodeId}/command/history` không còn được phục vụ (404) và bị gỡ khỏi OpenAPI. Cần đổi URL phía client sang feeder. Không cần migration mới vì audit đã lưu feeder_id và khoảng gán nguồn. Không chạy lại nạp firmware chỉ để đổi các API này.
