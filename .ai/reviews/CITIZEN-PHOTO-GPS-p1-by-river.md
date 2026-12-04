# CITIZEN-PHOTO-GPS · Phase 1 · Review qua river

Đối chiếu đề xuất `cc2ca37` với backend tại `c160fc3`. Codex CLI `0.170.0` dùng provider `river`, model
`deepseek-ai/DeepSeek-V4.1-Flash-1017`, phiên chỉ đọc `01a23cb9-c759-7bd2-9c70-0aed48eb709c`, thoát mã 0.

## Kết luận của provider

Đề xuất đáp ứng yêu cầu về GPS lúc chụp, giờ chụp, quyền xem, bỏ EXIF và lưu hai cột nullable. Provider đề nghị
bổ sung quy ước triển khai và xử lý gửi lại, cùng cách đọc và chuẩn hóa multipart trước khi viết code.

| Mức | Phát hiện | Xử lý đề xuất |
|---|---|---|
| Cao | BE cũ chỉ bind các khóa multipart đang khai báo. Nếu WP5 bật trước, BE có thể nhận báo cáo nhưng bỏ metadata. Gửi lại y nguyên sau khi nâng BE có thể trả 409 vì hash mới khác. | Triển khai BE và migration trước khi bật metadata ở WP5. WP5 gửi lại đúng payload đã lưu cùng `client_op_id`, kể cả lượt bắt đầu trước khi bật tính năng. |
| Vừa | Quy tắc multipart cần giữ các giá trị rỗng đúng vị trí. Băm lượt gửi bỏ hẳn khóa và lượt gửi toàn phần rỗng có thể khác nhau nếu chuẩn hóa sau khi băm. | Đọc các giá trị lặp dưới dạng chuỗi thô. Parse tọa độ bằng invariant culture, chỉ nhận giờ chụp có `Z`/offset, chuẩn hóa UTC trước khi băm. Kiểm thử hai cách biểu diễn metadata vắng cho cùng biên nhận. |
| Thấp | Giá trị ngưỡng ảnh sai cấu hình có thể dẫn đến số không hữu hạn trên response. | Kiểm tra ngưỡng hữu hạn và dương ở `CitizenOptions.Validate`, ghi khóa cấu hình trong `docs/development.md`. |
| Thấp | Checklist Phase 1 chưa kiểm chứng log khi request lỗi. Giờ chụp cũng là dữ liệu do client cung cấp. | Canh lỗi và log không nhắc lại tọa độ/mẩu input. Mô tả `taken_at` là giờ chụp do client cung cấp. |

Provider có nêu phương án thử lại theo hash cũ nếu các cột ảnh đều rỗng. Review này đề nghị giữ quy tắc PB-3 kiểm nội dung.
Hàng cũ, lượt gửi trống metadata, và lượt có ảnh bị bỏ theo hạn mức đều có thể không có giá trị ảnh đã lưu. Các giá trị null
không đủ để nới điều kiện gửi lại. Triển khai BE trước và gửi lại đúng payload xử lý tình huống nâng cấp mà vẫn giữ PB-3.

## Kiểm chứng bổ sung

- Chương trình thử nhỏ trên ASP.NET Core 10.0.10 dùng `ReadFormAsync` đọc hai file xen kẽ với các phần `photo_lat` và
  `photo_lng` lặp. Thứ tự file và giá trị giữ nguyên, gồm cả phần rỗng. Khóa `photo_taken_at` bỏ hẳn không xuất hiện trong form.
  Chưa kiểm ở endpoint Citizen vì API còn là đề xuất.
- PROJ tại máy chạy `cs2cs EPSG:4326 EPSG:3405`. Cặp vĩ độ/kinh độ `10.7626 106.6822` chiếu được
  (`683743.45 1190346.09`); cặp `0 16` trả `* * inf`. `SpatialFunctions.DistanceMeters` gọi `ST_Transform` sang
  EPSG:3405 trước khi đo. Ca GPS hợp lệ về miền WGS 84 nhưng không chiếu được cần được kiểm trên PostGIS ở Phase 2.
  Đề nghị ghi rõ phản hồi `400 VALIDATION_FAILED` cho cặp GPS ảnh không chiếu được và kiểm ca này trước khi lưu object.
