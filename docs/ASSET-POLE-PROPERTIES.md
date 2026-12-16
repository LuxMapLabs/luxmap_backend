# Thuộc tính sở hữu và kích thước trụ

Các trường lưu trên Pole, độc lập với bóng đèn Fixture.

| JSON | Kiểu | Giá trị |
| --- | --- | --- |
| is_owned | boolean | Thuộc đơn vị quản lý, mặc định false |
| material | string/null | reinforced_concrete, wood, steel, other |
| height_m | number/null | Chiều cao mét, số hữu hạn > 0 |
| cross_section_size_mm | number/null | Kích thước ngang mm, số hữu hạn > 0 |
| cross_section_shape | string/null | round, square, polygon, other |

Kích thước ngang đo tại chân thân trụ, không tính đế móng. Trụ tròn đo đường kính ngoài, trụ vuông đo cạnh, trụ đa giác đo khoảng cách hai mặt đối diện. Với other, nếu có cross_section_size_mm, bắt buộc note có nội dung mô tả cách đo sau khi trim. Kiểm tra cả khi có GPS. POST và PUT trả 400 VALIDATION_FAILED với details.field=note khi vi phạm. PUT kiểm tra trạng thái cuối sau khi giữ các trường không được gửi. API PUT /assets/poles/{poleId}/note cũng không cho xóa ghi chú đang bắt buộc.

## API

- POST /api/v1/assets/poles: nhận 5 trường mới. Omission mặc định false cho is_owned, null cho các trường khác.
- PUT /api/v1/assets/poles/{poleId}: bỏ khóa thì giữ giá trị cũ. Gửi null xóa thông số nullable. is_owned chỉ nhận true/false, null bị từ chối.
- GET /api/v1/assets/poles: mỗi phần tử có 5 trường.
- GET /api/v1/assets/poles/{poleId}: các trường nằm trong pole.
- GET /api/v1/map/poles/{poleId}: các trường ở cấp gốc.

Phần JSON bổ sung:

```json
{
  "is_owned": true,
  "material": "reinforced_concrete",
  "height_m": 8,
  "cross_section_size_mm": 200,
  "cross_section_shape": "round"
}
```

## Excel và review

Sheet Cột điện thêm Thuộc đơn vị quản lý, Chất liệu trụ, Chiều cao trụ (m), Kích thước ngang trụ (mm), Hình dạng tiết diện trụ.

- Thuộc đơn vị quản lý: Có/Không, hoặc true/false.
- Chất liệu trụ: Bê tông cốt thép/Gỗ/Thép/Khác, hoặc mã JSON tương ứng.
- Hình dạng tiết diện trụ: Tròn/Vuông/Đa giác/Khác, hoặc mã JSON tương ứng.
- Chiều cao và kích thước phải là ô Number trong Excel, không nhập đơn vị hoặc số dạng chữ vào ô. Chuỗi "8.50" bị báo lỗi tại preview đúng sheet/dòng/trường. Số 8.50 và DB 8.5 không tạo diff vì được chuẩn hóa trước khi so sánh.
- Các cột không bắt buộc. File cũ thiếu cột và ô trống giữ giá trị trụ đang có. Trụ mới mặc định false/null.
- POST /api/v1/assets/import/workbook/preview kiểm tra giá trị, hiển thị diff và conflict của trụ.
- POST /api/v1/assets/import/workbook/commit lưu theo quyết định đã chọn.
- GET /api/v1/assets/export/workbook?commune_id=... xuất các trường theo mẫu. File xuất nhập lại qua preview giữ nguyên giá trị.

Migration AddPolePhysicalProperties bổ sung cột và ràng buộc DB. Trụ cũ nhận is_owned=false và các thông số mới null. Quyền API giữ theo chính sách tài sản hiện tại.

Preview xét dữ liệu cuối gồm giá trị đang lưu khi thiếu/để trống ô. Commit kiểm tra lại điều kiện ghi chú trong giao dịch. Các phiên preview tạo trước quy tắc mới phải preview lại (IMPORT_PREVIEW_STALE). Mẫu public/templates/assets-workbook.xlsx của web phải đồng bộ byte với template BE khi phát hành.

Contract và trạng thái duyệt: [ASSET-POLE-PHYSICAL trong contract-drift.md](contract-drift.md#asset-pole-physical--sở-hữu-và-thông-số-trụ-16122026), PR #379 đang mở và chưa có reviewDecision trên GitHub tại thời điểm đối chiếu.
