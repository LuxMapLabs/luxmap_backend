# POLE-STATUS-SOURCE

Hiện thực theo PSS-1…PSS-4 trong [contract drift](../../docs/contract-drift.md). Nền `2930c67`, commit hiện thực `e883395`.

## Bằng chứng

- Trước sửa, thêm assertion vào `Fixture_declared_poles_return_to_normal_at_verify_dated_at_completion`.
  Kết quả chạy qua HTTP và PostGIS là `Expected: "repair"`, `Actual: "cv"`. Mã thoát 1.
- Bản cuối chạy 34 ca hồi quy API, gồm RFC-11, ảnh AI/ảnh kỹ sư, GPS, sweep, import, phân quyền mã phiếu,
  ghi từ API cũ và migration up/down/up. Mã thoát 0.

  ```text
  Passed!  - Failed:     0, Passed:    34, Skipped:     0, Total:    34
  ```

- `dotnet build --disable-build-servers --no-restore` trả mã 0, `0 Warning(s)`, `0 Error(s)`.
  Hai bản OpenAPI đã sinh lại. Redocly báo `Your API description is valid` và 11 cảnh báo được ghi trên dev.
  Trình sinh TypeScript 7.13.0 của WP5 nhận `source_channel?: "cv" | "iot" | "field_report" | "repair" | null`
  và `work_order_id?: string | null` từ spec hợp nhất.
- Đợt chạy đầy đủ trên bản trước chốt xử lý writer cũ: 2.513 test API đạt, 7 skip.
  Một ca ảnh trả HTTP 500 từ `ReadTokensAsync` lúc đăng nhập fixture, rồi đạt trong đợt 34 ca.
  Một ca `Generated_vfr_frame_codes_and_rotation_match_actual_pts(rotate: False)` đỏ ở Storage với `Actual: 84`,
  cùng kết quả khi chạy riêng trên commit gốc `2930c67`.

Migration chỉ chạy trên container test. Chưa kiểm bản ghi thật của `POLE-0005` sau triển khai.

Sau khi xử lý [review River](../reviews/POLE-STATUS-SOURCE-by-river.md), build sạch và 34 test API chạy lại đạt.
Suite Persistence đạt 49/49, gồm ca enum mới. OpenAPI raw sinh lại khớp byte với file đã commit.
