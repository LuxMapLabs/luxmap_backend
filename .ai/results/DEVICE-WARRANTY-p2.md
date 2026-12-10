# DEVICE-WARRANTY — kết quả phase 2 (10/12/2026)

Codex (gpt-6.1-sol) viết phần lớn code rồi hết hạn mức trước khi báo cáo; Claude đọc diff, sửa, rebase, test và phá thử.

## Đã làm

- `warranty_expiry` + `warranty_status` cho tủ và node: POST / PUT / đọc, workbook tài sản, CSV / GeoJSON tủ, Excel node.
- `GET /api/v1/statistics/asset-warranty` (`AssetWarranty.cs`), `counts` tách theo `(asset_kind, data_source)`.
  Vị từ `status` trong SQL dùng chung với `/statistics/warranty` (`WarrantyStatusFilter`); endpoint cũ giữ hành vi.
- Migration `AddDeviceWarrantyExpiry` (hai cột `date NULL`, Down từ chối khi còn ngày), template, OpenAPI (v1.26),
  drift DW-1…DW-5, `erd.md`, traps `assets.md`.

## Rebase (D-1)

PR #351 và #352 vào `dev` giữa chừng → rebase lên `8d7e5a1`, sinh lại migration và snapshot. Theo khuôn #351:

- PUT đi qua `AssetRegisterInput.Date(value, current, "warranty_expiry")`.
- `PUT /iot/nodes/{id}` có `warranty_expiry` → 400 (như `install_date`).
- #351 thay `request with { … }` trong `RegisterNodeAsync` bằng bản chép tay; auto-merge làm rơi `WarrantyExpiry`.
  Test nạp Excel bắt được, đã sửa.
- Hai test migration của #351 ghi tủ / node bằng entity hiện tại trên lược đồ cũ → dùng SQL (`OldSchemaDevice`).

## Sửa khi đọc diff

- Đăng ký lại node: chỉ commit khi ngày thật sự đổi (đường này trước nay rollback).
- Bỏ đường đọc ô không trim trong Excel node.
- Thêm test POST tủ / node, và test `commune_id` thu hẹp với tài khoản mọi xã (trước đó bỏ bộ lọc mà test vẫn xanh).

## Phá thử (`DeviceWarranty*`, 18 test)

| Phá | Test đỏ |
|---|---|
| PUT vắng thành xoá | `Put_absent_keeps_null_clears…(cabinet)` |
| `end <= last` → `end < last` | `Five_edges_match_Classify…` (0 và 90) |
| Bỏ lọc `commune_id` sau phép hợp | `Every_union_source_respects_scope…` |

Khôi phục: 18/18 xanh. Spec ghi "bỏ lọc xã ở một nguồn": lọc nằm sau phép hợp (cộng query filter toàn cục), nên phá ở đó.

## Test

`dotnet build LuxMap.slnx`: 0 lỗi, 4 cảnh báo `NU1903` có sẵn. Test chạy trên PostGIS riêng mỗi lượt.
Trên `dev` `8d7e5a1`: Shared 456, Persistence 47, IotBridge 23 xanh; Api 2417 xanh / 2 đỏ / 7 bỏ qua; Storage 89 xanh / 1 đỏ.
Ba test đỏ đỏ y như vậy trên `origin/dev` sạch (hai test work-order theo mốc ID cột, một test khung hình VFR trên máy Mac này).

Sau khi rebase lên `dev` `4b33092` (PR #353 sửa hai test mốc ID cột): Api 2418 xanh / 1 đỏ / 7 bỏ qua. Test đỏ là
`SurveyProcessingTests.Expired_lease_is_reclaimed_with_a_new_attempt` (vùng không đụng tới, xanh ở lượt đầy đủ trước đó);
chạy riêng lớp: 20/20 xanh — chập chờn. Storage còn đúng một test VFR đỏ như trên.

## CI của PR #354

Lượt đầu đỏ cả hai shard ở bước build: CI chạy `-warnaserror`, `OldSchemaDevice` đưa chuỗi nội suy thẳng vào
`SqlQueryRaw` (`EF1002`). Sửa theo khuôn `var idSql`. Build lại với cờ của CI (máy này phải thêm
`-p:WarningsNotAsErrors=NU1903`, cảnh báo log CI không có): 0 lỗi; OpenAPI sinh lại không đổi; 4 test migration xanh.

## Merge `dev` sau PR #355

Lượt CI thứ hai đỏ ở `NU1903` (advisory của `Microsoft.Bcl.Cryptography` đã tới CI); PR #355 có bản vá, đã merge trước
rồi đưa `dev` vào nhánh này. Ngoài hai conflict tài liệu có một lệch ngữ nghĩa: đối chiếu Excel của #355 không biết
`warranty_expiry` của tủ, nên đổi hạn bị coi là `UNCHANGED`. Đã thêm vào snapshot, kiểm ngày ở preview, bí danh
`Hết bảo hành`, một test (phá thử đỏ), và bổ sung hai cột vào `Designer.cs` của `AddReviewedAssetImport`.
Build `-warnaserror` 0 cảnh báo; Api 2423 xanh / 7 bỏ qua; Storage còn đúng test VFR đỏ như trên.

## Còn lại

- WP5: dùng endpoint mới, bỏ `within_days: 30` và bộ lọc client ở card Quản lý (D-9). Chưa báo.
- `.env` của worktree tạo từ `.env.example` (gitignore).
- Push và mở PR vào `dev` (Dylan duyệt 10/12/2026); chờ review, chưa merge.
