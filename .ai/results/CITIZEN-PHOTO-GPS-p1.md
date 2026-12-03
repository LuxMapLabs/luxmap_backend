# CITIZEN-PHOTO-GPS · Phase 1 · 03/12/2026

## Hiện trạng

- `PublicController.SubmitAsync` nhận file qua `IFormFileCollection`. Thứ tự mảng upload đi vào `CitizenPhoto.Position` (1–3).
- `PublicReportService.DistanceAsync` đã gọi `SpatialFunctions.DistanceMeters` trong phạm vi xã của mã QR. Trên `origin/dev`
  (`c160fc3`), `CitizenOptions.cs` khai `public double FarFromPoleMeters { get; init; } = 200;`. Nhánh riêng
  `fix/CITIZEN-distance-100m` (`f3335dc`) đề xuất đổi mặc định lúc **gửi** sang 100 m. Cấu hình triển khai chưa được kiểm tra.
- `CitizenReviewService.ReadDetailAsync` trả `photos = []` cho người chỉ có quyền đọc. Phản hồi của các thao tác duyệt
  cũng đi qua hàm này.

## Cách WP5 gửi metadata

Đề nghị giữ ba tên WP5 đưa ra và đọc các phần lặp theo từng khóa, giữ cả chuỗi rỗng. Với hai ảnh, có thể gửi
`photo_lat = ["10.7626", ""]`, `photo_lng = ["106.6822", ""]` và `photo_taken_at = ["", "2026-12-02T19:32:00+07:00"]`;
mỗi phần tử là một lần `FormData.append` với đúng tên khóa. Trong chi tiết, ảnh 1 có khoảng cách và `taken_at = null`;
ảnh 2 có `distance_m = null` và `taken_at = "2026-12-02T12:32:00Z"`.
Một trường JSON chứa danh sách metadata cũng ghép được theo thứ tự, nhưng cần quy ước parse JSON riêng trong multipart.

Đề nghị lưu số mét tại lúc nhận để Quản lý còn đọc được sau khi cột đổi tọa độ, đồng thời có thể dùng ngưỡng ảnh mới cho
các ảnh đã lưu. Dùng chung ngưỡng gửi có ít cấu hình hơn nhưng sẽ làm cách đánh dấu ảnh thay đổi mỗi khi chỉnh cờ vị trí lúc gửi.
Hai cột nullable cần migration vì khoảng cách và giờ chụp thuộc từng ảnh; ảnh đã được làm sạch theo PB-5 nên trước migration
không có dữ liệu để điền hai cột.

## Kiểm chứng sau khi được duyệt

- Test HTTP/PostGIS với nhiều file có giá trị rỗng xen kẽ, giờ chụp độc lập với GPS, phép đo theo mét, sai số lượng phần,
  cặp GPS thiếu/sai và giờ chụp thiếu offset. Xác nhận form cũ, ảnh cũ và ảnh bị bỏ do hạn mức.
- Kiểm tra metadata khác làm gửi lại cùng `client_op_id` trả 409, metadata giống trả biên nhận cũ, retry lượt gửi trước nâng
  cấp vẫn thành công. Kiểm tra JPEG lưu và thumbnail không còn EXIF, tọa độ thô không có trong response hay audit.
- Kiểm tra detail theo vai trò và xã, hai trường có thể null và ngưỡng lấy từ cấu hình. Cập nhật OpenAPI và kiểm tra bản
  sinh mô tả đúng các phần multipart lặp. Kiểm tra migration chỉ thêm hai cột nullable và CHECK khoảng cách.
