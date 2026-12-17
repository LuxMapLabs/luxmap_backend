# Thuộc tính sở hữu và kích thước trụ

Các trường lưu trên Pole, độc lập với bóng đèn Fixture.

| JSON | Kiểu | Giá trị |
| --- | --- | --- |
| is_owned | boolean | Thuộc đơn vị quản lý, mặc định false |
| material | string/null | reinforced_concrete, wood, steel, other |
| material_other | string/null | Tên chất liệu tự nhập khi material=other, tối đa 128 ký tự |
| height_m | number/null | Chiều cao mét, số hữu hạn > 0 |
| cross_section_size_mm | number/null | Kích thước ngang mm, số hữu hạn > 0 |
| cross_section_shape | string/null | round, square, polygon, other |
| cross_section_shape_other | string/null | Tên tiết diện và cách đo khi cross_section_shape=other, tối đa 128 ký tự |

Kích thước ngang đo tại chân thân trụ, không tính đế móng. Trụ tròn đo đường kính ngoài, trụ vuông đo cạnh, trụ đa giác đo khoảng cách hai mặt đối diện.

Nếu `cross_section_shape=other` và có `cross_section_size_mm`, bắt buộc `cross_section_shape_other` có nội dung tên hình dạng và cách đo sau khi trim. Kiểm tra cả khi có GPS, trên trạng thái cuối sau cập nhật. Thiếu trả 400 VALIDATION_FAILED với `details.field=cross_section_shape_other`.

`note` dành cho ghi chú vị trí/hiện trường và không dùng để đáp ứng điều kiện cách đo. Có mô tả hợp lệ trong trường mới thì `note` có thể null. API PUT `/assets/poles/{poleId}/note` hoạt động độc lập, kể cả hồ sơ cũ chưa có mô tả. Quy tắc vị trí hiện có vẫn giữ, như Excel yêu cầu ghi chú cho trụ mới chưa có GPS.

## API

- POST /api/v1/assets/poles: nhận 7 trường thông số/sở hữu. Omission mặc định false cho is_owned, null cho các trường khác.
- PUT /api/v1/assets/poles/{poleId}: bỏ khóa thì giữ giá trị cũ. Gửi null xóa thông số nullable. is_owned chỉ nhận true/false, null bị từ chối.
- GET /api/v1/assets/poles: mỗi phần tử có 7 trường thông số/sở hữu.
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

Sheet Cột điện có Thuộc đơn vị quản lý, Chất liệu trụ, Chiều cao trụ (m), Kích thước ngang trụ (mm), Hình dạng tiết diện trụ, Chất liệu khác và Hình dạng tiết diện khác.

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


## Tên tự nhập cho lựa chọn Khác

`material_other` và `cross_section_shape_other` là trường tùy chọn, trim, tối đa 128 ký tự. Có thể ghi Composite/Gang cho chất liệu hoặc Lục giác/Bát giác cho tiết diện. Khi vẫn chọn other, chưa có tên thì null và FE có thể hiển thị Khác.

- POST vắng/null mặc định null. PUT bỏ khóa giữ tên đang có khi lựa chọn tương ứng vẫn là other; null hoặc chuỗi trắng xóa tên.
- Chỉ cho nhập tên có nội dung khi lựa chọn tương ứng là other. Nếu gửi tên cùng material=steel hoặc shape=round, API trả 400 VALIDATION_FAILED với details.field tương ứng.
- Chuyển từ other sang lựa chọn chuẩn hoặc null tự xóa tên tương ứng khi không gửi tên mới (hoặc gửi null). Không cần gửi thêm request xóa tên.
- `cross_section_shape_other` chứa tên hình dạng và cách đo. Khi other + có kích thước, trường này bắt buộc. Kích thước null thì không bắt buộc; `note` chỉ là ghi chú vị trí, không liên quan điều kiện này.
- GET danh sách trụ và chi tiết inventory trả tên cùng các thông số trụ, chi tiết map trả ở cấp gốc. Không thêm vào map layer/sync.

```json
{
  "material": "other",
  "material_other": "Composite",
  "cross_section_shape": "other",
  "cross_section_shape_other": "Lục giác, đo khoảng cách giữa hai mặt đối diện tại chân trụ",
  "cross_section_size_mm": 200,
  "note": null
}
```

Excel sheet Cột điện thêm **Chất liệu khác** và **Hình dạng tiết diện khác**. Chất liệu khác không bắt buộc. Hình dạng tiết diện khác bắt buộc khi Khác + có kích thước; không bắt buộc khi kích thước null. Thiếu cột/ô trống giữ tên cũ khi vẫn chọn Khác, trụ mới mặc định null. Chuyển lựa chọn trong file sang loại chuẩn tự xóa tên cũ; preview thể hiện cả thay đổi xóa tự động. Preview/commit kiểm tra lựa chọn cuối cùng, độ dài và quy tắc mô tả cách đo trong cross_section_shape_other. File xuất có hai cột này và nhập lại không tạo conflict nếu dữ liệu không đổi. Các preview phiên bản cũ phải tạo lại (IMPORT_PREVIEW_STALE).

Migration `AddPoleOtherDescriptions` bổ sung hai cột nullable và ràng buộc chỉ cho lưu tên với lựa chọn other. Dữ liệu cũ không tự gán tên. Mẫu web đồng bộ cùng mẫu BE; hướng dẫn giao diện là phần tích hợp sau, đợt này chỉ sửa file Excel của FE.


## Chuyển quy tắc cách đo sang Hình dạng tiết diện khác (17/12/2026)

Không thay schema DB và không tự chép note sang trường mới, vì note cũ có thể mô tả vị trí. Các hồ sơ other + có kích thước nhưng thiếu mô tả sẽ cần bổ sung khi sửa thông số hoặc import cập nhật. Sửa riêng ghi chú vị trí vẫn được. Preview cũ phải tạo lại (IMPORT_PREVIEW_STALE).

FE đặt nhãn/hint cho ô Hình dạng tiết diện khác: “Nhập tên hình dạng và cách đo, ví dụ Lục giác, đo giữa hai mặt đối diện tại chân trụ”. BE kiểm tra có nội dung và giới hạn 128 ký tự, không đánh giá ý nghĩa văn bản. Lỗi hiển thị tại cross_section_shape_other. Đợt này chỉ đồng bộ mẫu Excel của web, không đổi mã giao diện.
