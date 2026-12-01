# WO-AUTODISPATCH-3 — kết quả (01/12/2026)

Preview nhận `task_kinds`; thêm đề xuất `repair` và `pole_gps_update`. Hình dạng API: drift WO-AUTODISPATCH-3. Không migration,
không capability mới, `POST /work-orders` và `/work-orders/batch` không đổi hành vi.

## Bằng chứng

`dotnet build --disable-build-servers`: `0 Warning(s)`, `0 Error(s)`. `dotnet test --no-build` (mã thoát 0), trên bản đã sửa sau review:

```text
Passed!  - Failed:     0, Passed:    21, Skipped:     0, Total:    21 - LuxMap.IotBridge.Tests.dll
Passed!  - Failed:     0, Passed:   455, Skipped:     0, Total:   455 - LuxMap.Shared.Tests.dll
Passed!  - Failed:     0, Passed:    47, Skipped:     0, Total:    47 - LuxMap.Persistence.Tests.dll
Passed!  - Failed:     0, Passed:    90, Skipped:     0, Total:    90 - LuxMap.Infrastructure.Storage.Tests.dll
Passed!  - Failed:     0, Passed:  2144, Skipped:     7, Total:  2151 - LuxMap.Api.Tests.dll
```

Phá thử 17 chốt, mỗi chốt làm ít nhất một test đỏ (mã thoát 1), sau đó khôi phục: bỏ ưu tiên `repair`; GPS dùng bảng tải riêng;
GPS xếp trước sự cố; gộp hai loại sự cố một nhóm; ID cột so như chuỗi; ca GPS dùng cỡ ca sự cố; cột bị chặn chiếm giới hạn;
bỏ trần 200; đề xuất kiểm tra cho mọi sự cố mở; mặc định cả ba loại; nhận `survey` / mảng rỗng / trùng; giới hạn chung giữa các loại;
đề xuất cột đang có lệnh; chỉ đọc cột `field`; chỉ đọc kỹ sư theo sự cố.
Thêm 2 phá thử cho phần sửa sau review, đều đỏ: không cắt tiêu đề; bỏ giới hạn của `repair`. Lượt Codex xác nhận trên phần sửa: không có phát hiện.

OpenAPI xuất lại; `redocly lint` hợp lệ, 10 cảnh báo, bằng số cảnh báo của spec trên `origin/dev`.

## Review

Codex (`-p river`, chỉ đọc) trên commit `4e57cfc`: không có P1. Đã sửa tiêu đề vượt 200 ký tự (P2) và thêm test vượt giới hạn cho
`repair` (P3). Ghi drift: một cột có thể ở hai ca kiểm tra / sửa chữa (P3). Hai mục còn lại giữ nguyên, lý do ở dưới.

## Chưa kiểm

- Chưa chạy với dữ liệu thật: `luxmap_dev` không có cột thiếu toạ độ. `MaxPolesPerGpsOrder = 20` chưa có số đo thực địa.
- Một truy vấn cho mọi loại sự cố (chống một sự cố vào hai đề xuất) không có test bắt được; ghi ở traps.
- Có sẵn từ trước, không sửa: một ca có thể vượt 200 `fault_ids` nếu cấu hình `MaxPolesPerOrder` rất lớn hoặc một cột có hơn 200 sự cố mở.
- Chủ ý: preview đọc mọi cột chưa GPS trong phạm vi trước khi cắt 2000, để phần dư được liệt kê trong `skipped` (giống truy vấn sự cố).
- Chưa báo WP5 / WP6.
