# Xuất danh sách IoT node hiện có

## API

```http
GET https://luxmap.com.vn/api/v1/iot/nodes/export
Authorization: Bearer <access_token>
```

Tải tất cả node còn gắn tủ trong phạm vi xã của tài khoản, giống tập node hiện tại của GET /iot/nodes.
Không truyền page/page_size. Có thể lọc một hoặc nhiều xã:

```http
GET https://luxmap.com.vn/api/v1/iot/nodes/export?commune_id=COM-070
GET https://luxmap.com.vn/api/v1/iot/nodes/export?commune_id=COM-070&commune_id=COM-002
```

Quyền `ReadNetwork`: Admin, Manager, Superior và Field Engineer theo scope đã được cấp.
`commune_id` chỉ thu hẹp phạm vi; yêu cầu xã ngoài scope trả 403 `COMMUNE_FORBIDDEN`.

Phản hồi thành công là **file Excel, không phải JSON**:

```http
HTTP/1.1 200 OK
Content-Type: application/vnd.openxmlformats-officedocument.spreadsheetml.sheet
Content-Disposition: attachment; filename=iot-nodes-20261202-080000.xlsx
Cache-Control: no-store
```

Postman: chọn **Send and Download** hoặc lưu phần response thành file `.xlsx`. Body để none.
Các URL VPS chỉ dùng được sau khi BE có thay đổi này được deploy.

## Các sheet

**Nodes** chỉ chứa node có nguồn đang hoạt động và hợp lệ trong DB/cấu hình; giữ đúng 7 cột của API import:

| server_id | feeder_id | device_id | nominal_voltage | nominal_current_ma | nominal_power_mw | radius_km |
|---|---|---|---|---|---|---|
| iot-server-01 | FDR-009 | LUXMAP-P001 | 5 | 93.55 | 500 | 1 |

Các chỉ số và bán kính là ô số Excel. Không thêm node_id/cabinet_id vào sheet này vì parser import không nhận cột ngoài mẫu.
Có thể dùng các dòng làm đầu vào POST /iot/nodes/import; import giữ luật kiểm quyền Admin, trùng nguồn, xã, tủ, feeder và vùng phủ hiện có.
Mỗi lần import tối đa **100 dòng**: nếu xuất nhiều hơn 100 dòng, chia thành nhiều file trước khi import.
Xuất không tự tạo/sửa node, không cấp key và không bảo đảm import sẽ thành công nếu tài sản/cấu hình đã thay đổi sau khi xuất.

**Details** chứa đầy đủ các node được xuất, kể cả node chưa cấu hình nguồn, với các cột:

`node_id`, `server_id`, `device_id`, `feeder_id`, `cabinet_id`, `commune_id`, `lat`, `lng`, `radius_km`,
`nominal_voltage`, `nominal_current_ma`, `nominal_power_mw`, `source_status`.

- `source_status=configured`: nguồn còn hiệu lực và hợp lệ, feeder cùng tủ/xã; có dòng tương ứng trong Nodes.
- `source_status=unconfigured`: nguồn chưa có, đã gỡ, sai ngưỡng hoặc liên kết không hợp lệ; các trường nguồn để trống.
- Tọa độ lấy từ tủ điện hiện tại. Bán kính lấy từ node đang lưu.
- source_status **không phải** trạng thái kết nối online/offline; file không truy vấn trạng thái trực tiếp từ Bridge.

**Guide** giải thích phạm vi, các sheet và giới hạn import. Dòng đầu là header, được cố định khi cuộn; Nodes/Details có bộ lọc.

## Giới hạn và dữ liệu

- Giới hạn 5000 node/file, không cắt bớt âm thầm; vượt giới hạn trả 413 `EXPORT_TOO_LARGE` với `details.max_rows=5000`.
- Không có node phù hợp: vẫn trả 200 với workbook có header và Guide, không có dòng node giả.
- Node đã xóa hoặc đã gỡ khỏi tủ không nằm trong file hiện tại. Không xuất lịch sử điện, lệnh hoặc lỗi ở API này.
- Đọc dữ liệu nhất quán trong transaction snapshot; không gọi Bridge, nên Bridge offline vẫn xuất được cấu hình đã lưu.
- Không xuất MQTT secret, password, credential hash hoặc URL Bridge nội bộ.
- Mã được ghi thành ô văn bản, không thực thi công thức Excel.
- Không cần migration hoặc nạp firmware; không sửa code FE.
