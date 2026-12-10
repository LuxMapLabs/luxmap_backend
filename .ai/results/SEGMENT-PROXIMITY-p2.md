---
ticket: SEGMENT-PROXIMITY
phase: 2
agent: claude
branch: feat/SEGMENT-PROXIMITY
date: 2026-12-10
status: done
---

## Đã làm gì

- `GET /api/v1/assets/segments` nhận `near_segment_id` (lặp được) và `radius_m`; `SegmentListItem` thêm `distance_m` — đúng D-1…D-8 (drift SP-1…SP-8).
- Không gửi tham số mới: đường code cũ (`ListAsync`) giữ nguyên. Không migration, không đổi capability.
- Test viết trước (18 ca đỏ khi chưa có code), cộng một test trên SQL EF sinh.
- Sinh lại OpenAPI; ghi hai bẫy vào `docs/agents/traps/spatial-map.md`.

## Bằng chứng

Test của ticket (19 ca):

```
$ dotnet test tests/LuxMap.Api.Tests --filter "FullyQualifiedName~SegmentProximityTests"
Passed!  - Failed:     0, Passed:    19, Skipped:     0, Total:    19
```

Phá thử — mỗi dòng sửa một chốt rồi chạy lại 19 ca; mã nguồn đã khôi phục (`cmp` khớp):

```
[coarse box too tight] exit=1 failed=['A_radius_keeps_the_roads_within_it_boundary_included_and_drops_undrawn_ones', 'The_coarse_box_loses_nothing_close_to_the_radius']
[no coarse box] exit=1 failed=['The_query_boxes_the_bare_column_and_binds_the_picked_roads_as_a_parameter']
[no id-length tiebreak] exit=1 failed=['Equal_distances_order_by_creation_then_id_length_then_id']
[only the first picked road] exit=1 failed=['Several_picked_roads_take_the_smallest_distance']
[NaN radius accepted] exit=1 failed=['Bad_parameters_are_refused']
[no 200 cap] exit=1 failed=['At_most_200_roads_can_be_picked_and_the_radius_may_reach_50_km']
[picked roads listed] exit=1 failed=[7 test]
[unseen anchor ignored] exit=1 failed=['A_picked_road_the_caller_cannot_see_is_404_like_one_that_does_not_exist', 'At_most_200_roads_can_be_picked_and_the_radius_may_reach_50_km']
[commune_id not applied] exit=1 failed=['Commune_id_narrows_the_results_but_not_the_picked_roads']
```

Thời gian qua HTTP (test tạm, đã xoá), 2 000 tuyến tổng hợp trong một xã, trang 200:

```
HTTP 2000 roads, picked=1: median 7 ms, max 14 ms
HTTP 2000 roads, picked=200: median 37 ms, max 38 ms
HTTP 2000 roads, picked=1&radius_m=1000: median 2 ms, max 2 ms
HTTP 2000 roads, picked=200&radius_m=1000: median 100 ms, max 101 ms
```

`EXPLAIN ANALYZE` trên SQL EF sinh, có `radius_m`:

```
Sort  (actual time=0.142..0.143 rows=23 loops=1)
  ->  Bitmap Heap Scan on road_segment r  (actual rows=23 loops=1)
        ->  Bitmap Index Scan on ix_road_segment_geom  (actual rows=34 loops=1)
Execution Time: 0.152 ms
```

Build và spec:

```
$ dotnet build src/LuxMap.Api
    0 Warning(s)
    0 Error(s)
$ npx @redocly/cli lint docs/openapi/luxmap-v1.5.json
Your API description is valid. You have 10 warnings.      # dev cũng 10
```

Cả bộ `dotnet test` — **không xanh**, chạy hai lượt trên máy local:

```
lượt 1 (cả solution)
  LuxMap.Infrastructure.Storage.Tests  Failed: 1, Passed: 89   SurveyFrameMediaTests...actual_pts(rotate: False)
  LuxMap.Api.Tests                     Failed: 2, Passed: 2301, Skipped: 7
    WorkOrderTests.Work_order_poles_excludes_unrelated_unassigned_poles_and_lists_fault_targets_last
    WorkOrderTests.Scheduling_paging_keeps_ids_in_numeric_order_across_the_width_boundary
  (IotBridge 23, Shared 455, Persistence 47: đạt)
lượt 2 (Api.Tests)
  Failed: 3, Passed: 2300, Skipped: 7
    hai ca WorkOrderTests như trên
    SurveyIngestTests.Concurrent_create_returns_one_id_and_one_audit_and_conflicting_body_is_409 (500)
```

- Hai ca `WorkOrderTests`: đỏ vì ID ghim sẵn (`POLE-9999`…, `POLE-999999`) đã tồn tại; chạy riêng thì đạt. Test của ticket không tạo cột.
- Ca `SurveyIngestTests`: chạy riêng đạt.
- Ca video: chạy riêng vẫn đỏ (ffmpeg 9.1 trên máy này); project Storage không bị ticket chạm.
- Đối chứng trên `origin/dev` sạch (`7098a40`): **đang chạy lúc viết file này.**

## File đã đổi

| File | Đổi gì |
|---|---|
| `src/LuxMap.Modules.Assets/Crud/SegmentProximity.cs` | Mới: kiểm tham số, truy vấn xếp hạng, hai lỗi |
| `src/LuxMap.Modules.Assets/Crud/AssetCrudService.cs` | Nhánh đọc theo khoảng cách |
| `src/LuxMap.Modules.Assets/Crud/AssetsController.cs`, `AssetContracts.cs` | Hai tham số, `distance_m` |
| `tests/LuxMap.Api.Tests/SegmentProximityTests.cs` | Mới, 19 ca |
| `docs/openapi/*.json` | Sinh lại |
| `docs/contract-drift.md`, `docs/agents/traps/spatial-map.md`, `tracking.html`, `.ai/**` | Trạng thái và bẫy |

## D-item — cần Mỹ chốt

Không có.

## Tin cho WP5 (chưa gửi)

> `GET /api/v1/assets/segments` có thêm `near_segment_id` (lặp được, tối đa 200) và `radius_m` (mét, > 0, ≤ 50000, tuỳ chọn). Khi gửi, danh sách trả
> các tuyến **khác** theo thứ tự gần nhất, mỗi dòng có `distance_m` (đường chim bay, điểm gần nhất tới điểm gần nhất; `null` nếu tuyến chưa vẽ hình).
> Chỉ gửi tuyến đã chọn có `has_geometry = true`, nếu không nhận 409 `SEGMENT_GEOMETRY_REQUIRED`. Muốn khu vực cố định quanh tuyến đầu thì chỉ gửi
> tuyến đầu. Không gửi hai tham số thì response như cũ, thêm `distance_m: null`. Phiếu inspection / repair / pole_gps_update vẫn một phiếu một tuyến,
> tạo nhiều bằng `POST /work-orders/batch`.

## Chưa làm / cố ý bỏ

- Chưa deploy; chưa thử trên dữ liệu thật hay trên web.
- Chưa có agent thứ hai review.
- `feat/ASSET-MAINTENANCE` (PR #351) không bị chạm; hai nhánh cùng sửa `AssetContracts.cs` / spec / drift nên bên merge sau phải rebase.
