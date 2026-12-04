# CITIZEN-PHOTO-GPS · Phase 2 · 04/12/2026

Mỹ duyệt CPG-1…CPG-4 sau review qua river. `POST /api/v1/public/reports` nhận metadata lúc chụp theo từng file.
Chỉ ảnh được giữ có khoảng cách được tính và lưu. Dùng chung khóa cột với lượt gửi, tính xong mọi khoảng cách
trước khi ghi ảnh. GPS ảnh chỉ dùng lúc tiếp nhận. `CitizenPhotoItem` trả hai trường nullable cho người có quyền duyệt
trong phạm vi xã. Chi tiết trả ngưỡng ảnh từ `Citizen:PhotoFarThresholdMeters`, mặc định 50 m.

## Kiểm chứng

- `dotnet build src/LuxMap.Api --disable-build-servers` thành công, 0 lỗi và 0 cảnh báo.
- Lượt kiểm thử `CitizenReportTests|CitizenReviewTests` trên PostGIS test riêng trả
  `Failed: 0, Passed: 86, Skipped: 0`. Kiểm nội dung phản hồi HTTP, vị trí phần rỗng, đổi giờ sang UTC,
  trường hợp GPS lỗi phép chiếu, metadata vắng, gửi lại, quyền theo vai trò/xã, EXIF đã bỏ và dữ liệu thô
  không xuất hiện trong audit hoặc nội dung lỗi validation.
- Phá thử chốt cặp GPS, offset, băm metadata và xử lý lỗi phép chiếu cho
  `Failed: 4, Passed: 4, Skipped: 0`, mã thoát 1. Đã phục hồi bản gốc trước khi chạy lại.
- `dotnet test --disable-build-servers` trả mã 0. API có `Failed: 0, Passed: 2200, Skipped: 7`.
  Bốn project test còn lại đạt 455 + 21 + 47 + 90 ca.
- `20261203164059_AddCitizenPhotoCaptureMetadata` chỉ thêm `distance_m`, `taken_at` và CHECK `ck_citizen_photo_distance_m`.
  SQL sinh bởi EF đã chạy Up/Down trên PostgreSQL cô lập với một ảnh có sẵn. Up giữ ảnh và để metadata null, CHECK từ chối
  số âm, NaN và ±Infinity. Down bỏ hai cột mới và giữ ảnh. EF báo `No changes have been made to the model since the last migration.`
- Hai bản OpenAPI đều mô tả ba mảng multipart tùy chọn, dãy lặp theo key và hai thuộc tính ảnh nullable. Redocly xác nhận
  spec hợp lệ, 10 cảnh báo như bản gốc.

## Triển khai

Áp migration và phát hành BE trước khi WP5 bật gửi metadata. Lượt gửi lại dùng đúng nội dung ban đầu cho cùng
`client_op_id`. Nếu quay lui ứng dụng, giữ hai cột để bảo toàn metadata đã ghi. Chưa triển khai lên môi trường dùng chung.
