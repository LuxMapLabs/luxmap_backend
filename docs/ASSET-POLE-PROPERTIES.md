# Thuộc tính sở hữu và kích thước trụ

Các trường lưu trên Pole, độc lập với bóng đèn Fixture. Chất liệu và hình dạng là văn bản tự do, không còn danh sách lựa chọn cố định.

| JSON | Kiểu | Quy tắc |
| --- | --- | --- |
| is_owned | boolean | Thuộc đơn vị quản lý, mặc định false; không nhận null |
| material | string/null | Nhập tùy ý, trim, tối đa 128 ký tự; ví dụ Thép mạ kẽm, Composite |
| height_m | number/null | Chiều cao mét, hữu hạn > 0 hoặc null |
| cross_section_size_mm | number/null | Kích thước ngang mm, hữu hạn > 0 hoặc null |
| cross_section_shape | string/null | Nhập tùy ý, trim, tối đa 128 ký tự; ví dụ Tròn, Lục giác, Bát giác |

Bỏ `material_other`, `cross_section_shape_other` khỏi request/response và DB. Không có điều kiện bắt buộc mô tả cách đo, kể cả khi có kích thước. `note` dành riêng cho ghi chú vị trí/hiện trường. Quy tắc ghi chú vị trí cho trụ mới chưa GPS trong Excel vẫn giữ.

## API ghi và đọc

- POST `/api/v1/assets/poles`: thiếu/null trường nullable mặc định null. Chuỗi rỗng/trắng chuẩn hóa thành null.
- PUT `/api/v1/assets/poles/{poleId}`: không gửi trường vật lý thì giữ dữ liệu; gửi null xóa, chuỗi trắng xóa văn bản. Các quy tắc PUT khác không thay đổi.
- GET `/api/v1/assets/poles`: trong từng item; GET `/api/v1/assets/poles/{poleId}`: trong `pole`; GET `/api/v1/map/poles/{poleId}`: cấp gốc.
- PUT `/api/v1/assets/poles/{poleId}/note` độc lập với thông số vật lý. Quyền và phạm vi xã không đổi.

Phần trường vật lý trong JSON POST/PUT:

```json
{
  "is_owned": true,
  "material": "Thép mạ kẽm",
  "height_m": 8.5,
  "cross_section_size_mm": null,
  "cross_section_shape": "Lục giác",
  "note": null
}
```

Có thể gửi `material` và `cross_section_shape` là null ngay cả khi có kích thước. Văn bản quá 128 ký tự hoặc sai kiểu JSON trả 400 VALIDATION_FAILED, details.field là tên trường. Số đo phải hữu hạn và lớn hơn 0 nếu nhập.

## Excel import/export

Sheet Cột điện giữ năm cột: Thuộc đơn vị quản lý, Chất liệu trụ, Chiều cao trụ (m), Kích thước ngang trụ (mm), Hình dạng tiết diện trụ.

- Chất liệu trụ và Hình dạng tiết diện trụ nhập tự do, không dropdown. Giữ nguyên nội dung sau trim, không đổi chữ hoa/thường hoặc dịch thành mã enum.
- Bỏ cột Chất liệu khác và Hình dạng tiết diện khác. File cũ có dữ liệu ở hai cột đã bỏ sẽ báo cột không hỗ trợ; chuyển nội dung sang cột chính trước khi nhập để tránh mất thông tin.
- Ô trống/thiếu cột giữ giá trị đang có; trụ mới mặc định false/null. Muốn xóa thông số đã lưu dùng PUT null, không dùng ô Excel trống.
- Chiều cao/kích thước nhập ô Number, không nhập số dạng chữ. Số 8.50 và 8.5 không tạo diff.
- Preview `/api/v1/assets/import/workbook/preview` kiểm độ dài, kiểu số, hiển thị diff; commit `/api/v1/assets/import/workbook/commit` lưu các dòng đã chọn.
- GET `/api/v1/assets/export/workbook?commune_id=...` xuất nguyên văn trường chính. Xuất rồi preview lại không tạo conflict khi dữ liệu không đổi.
- Preview cũ phải tạo lại (409 IMPORT_PREVIEW_STALE). Mẫu BE và web đồng bộ, không sửa code giao diện.

## Migration và triển khai

`PolePhysicalFreeText` mở rộng hai cột chính lên 128 ký tự, bỏ CHECK lựa chọn cố định. Dữ liệu cũ: reinforced_concrete → Bê tông cốt thép, wood → Gỗ, steel → Thép; round → Tròn, square → Vuông, polygon → Đa giác. Khi mã cũ là other, lấy mô tả `_other` nếu có, nếu không lấy Khác. Null vẫn null. Sau khi chuyển mới xóa hai cột `_other`.

Down khôi phục mã chuẩn và đưa các giá trị tự do vào cột `_other` với lựa chọn other trước khi thu hẹp cột. Không tự sao chép note. Apply migration cùng bản BE mới; consumer phải bỏ hai trường cũ và không kiểm enum cố định. Chưa sửa code giao diện, chưa merge.
