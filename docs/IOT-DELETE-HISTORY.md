# Xóa IoT node/server và giữ lịch sử

Quyết định IOT-HARD-DELETE-1, 29/11/2026. Chưa thay đổi code FE.

## 1. Xóa node

Manager có phạm vi xã của node gọi (Bearer token, không body):

```http
DELETE https://luxmap.com.vn/api/v1/iot/nodes/NODE-004
```

Thành công: `204 No Content`. Hồ sơ node bị xóa vật lý khỏi `iot_node`; nguồn đang gán và relay được gỡ, quyền gửi MQTT của thiết bị bị thu hồi. Node không còn trong danh sách và không nhận lệnh mới; GET hồ sơ hoặc gọi xóa lại trả `404`. Không xóa tủ, feeder, trụ hay fixture.

Giữ nguyên:

- Các mẫu điện trong SQLite của Bridge, tra cứu theo feeder và khoảng gán cũ.
- Lịch sử lệnh và ACK, kể cả các chuyển trạng thái AUTO.
- Fault, lịch sử đợt lỗi, audit và lịch sử firmware, giữ mã node/xã ban đầu.

Các khóa ngoại lịch sử tham chiếu `iot_node_identity` thay vì hồ sơ đang hoạt động. Đây chỉ là định danh lịch sử, không có mật khẩu, nguồn đo hay quyền điều khiển. Migration tạo định danh cho node hiện có; trigger cùng transaction giữ định danh cho node được tạo/xóa sau đó. Không tái sử dụng mã node đã xóa.

Ví dụ đọc lịch sử sau khi xóa (dùng token có quyền đọc và đúng xã):

```http
GET https://luxmap.com.vn/api/v1/iot/feeders/FDR-009/electrical/history?page=1&page_size=20
GET https://luxmap.com.vn/api/v1/iot/feeders/FDR-009/diagnostics/history?page=1&page_size=20
GET https://luxmap.com.vn/api/v1/iot/nodes/NODE-004/command/history?page=1&page_size=20
```

Endpoint `/assets/iot-nodes/{nodeId}` là CRUD thiết bị gốc. Nếu có nguồn/lệnh cần thu hồi, DELETE tại đây trả `409`, hướng sang endpoint `/iot/nodes/{nodeId}` ở trên.

## 2. Chỉ gỡ khỏi feeder

Admin gọi:

```http
DELETE https://luxmap.com.vn/api/v1/iot/nodes/NODE-004/feeder
```

Body none, trả `204`. Chỉ gỡ nguồn đo, quyền MQTT và relay; giữ hồ sơ node trong tủ và giữ lịch sử. Có thể PUT để gắn lại cùng mã node. Đây là thao tác riêng với xóa node.

## 3. Xóa server

Admin gọi:

```http
DELETE https://luxmap.com.vn/api/v1/iot/servers/iot-server-01
```

Còn node đang dùng server: không xóa và không thu hồi key, trả `409`:

```json
{
  "error": {
    "code": "ASSET_IN_USE",
    "message": "IoT server còn node đang sử dụng; hãy xóa hoặc chuyển các node trước.",
    "details": {
      "server_id": "iot-server-01",
      "correlation_id": "<correlation-id>"
    }
  }
}
```

Xóa hoặc chuyển node sang server khác trước khi xóa server. Chỉ gỡ feeder vẫn giữ hồ sơ node gắn server cũ, nên chưa cho phép xóa server. BE tuần tự hóa xóa server và ghi nguồn theo `server_id` để không tạo node mồ côi khi hai request chạy đồng thời.

Không còn node dùng: BE yêu cầu Bridge thu hồi key/ngắt gateway rồi xóa bản ghi server trong DB, trả `204`. Không xóa dữ liệu lịch sử trên Bridge. Origin Bridge được lưu trong audit để các API lịch sử tiếp tục tra cứu. ID server đã xóa không tái sử dụng để tránh chuyển lịch sử sang server khác.

Server không tồn tại trong DB: `404`. Bridge không xác nhận thu hồi: `503`, giữ server trong DB để có thể thử lại. Server còn khai báo trong cấu hình tĩnh: `409`, cần quản trị triển khai gỡ cấu hình tĩnh trước. API này không tự tắt thiết bị ESP32 vật lý.

## 4. Triển khai

Cần apply migration `PreserveDeletedIotHistory` khi deploy BE. Không chạy migration trên VPS từ thao tác kiểm thử local. Rollback từ chối nếu lịch sử còn tham chiếu node đã xóa, thay vì xóa lịch sử hoặc tạo lại thiết bị giả.
