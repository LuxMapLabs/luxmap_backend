---
ticket: SEGMENT-PROXIMITY
phase: 1
agent: claude
branch: docs/SEGMENT-PROXIMITY
date: 2026-12-10
status: done           # khảo sát xong; D-item đã chốt 10/12/2026
---

## Đã làm gì

- Đọc đường đọc tuyến hiện tại (nền `origin/dev` `7098a40`), luật khoảng cách BE-10, `WorkOrderAgenda`, spec đã xuất.
- Đo trên một container PostGIS dùng một lần (`imresamu/postgis:17-3.5`, đã tắt), dữ liệu **tổng hợp**. Không chạm `luxmap_dev`.
- Viết đặc tả đề xuất ở `.ai/tasks/SEGMENT-PROXIMITY.md`. Không sửa code, không build, không chạy test.

Ghi nhận về code hiện tại:

- `AssetsController.ListSegmentsAsync` nhận `commune_id[]`, `missing_geometry`, `PageQuery`; thứ tự `created_at, length(id), id` (`ListAsync`).
- `SegmentListItem` chỉ dùng ở danh sách và `SegmentDetail.segment`; `LuxMapJsonOptions` không bỏ `null`, nên `distance_m` sẽ luôn có mặt.
- Phiếu khảo sát nhận `segment_ids` tối đa 200 (`WorkOrderService.cs:208`); mỗi tài khoản một xã (`ux_app_user_commune_user_id`).
- `ix_road_segment_geom` (GIST) và `ix_road_segment_commune_id` đã có.

## Bằng chứng

PostGIS 3.5.3. Khoảng cách tới `MultiLineString` bằng nhỏ nhất trên các neo:

```
$ docker exec -i <probe> psql -U postgres -q < probe.sql
  to_a  | to_b  | to_multi
--------+-------+----------
 1748.7 | 109.3 |    109.3
```

Điểm gần nhất so với tâm–tâm, tuyến neo dài 200 m (cơ sở cho D-2):

```
                 name                 | length_m | nearest_m | centroid_m
--------------------------------------+----------+-----------+------------
 2 km road starting at the anchor end |     2000 |         0 |       1098
 200 m road 500 m north               |      197 |       498 |        498
 4 km road passing 50 m south         |     4000 |        50 |       1684
```

Số mét của 1° trên EPSG:3405 (cơ sở cho độ nới envelope `radius_m / 100_000`):

```
 lat  |  lng  | m_per_deg_lat | m_per_deg_lng
  8.5 | 104.8 |        110555 |        110061
 11.0 | 106.5 |        110607 |        109280
 11.0 | 109.4 |        110887 |        109558
 16.0 | 108.2 |        110775 |        107147
 23.4 | 105.3 |        110706 |        102178
 23.4 | 102.1 |        110825 |        102287
```

20 000 tuyến tổng hợp, 10 xã. Xếp hạng một xã (2 000 tuyến), hình neo là **hằng** (cách tham số được lập kế hoạch):

```
anchors=1    Execution Time: 2.646 ms
anchors=10   Execution Time: 3.874 ms
anchors=50   Execution Time: 9.284 ms
anchors=200  Execution Time: 25.026 ms
```

Cùng việc đó nhưng hình neo lấy bằng subquery trong câu SQL:

```
1 neo, 2 000 tuyến      Execution Time: 5.175 ms
200 neo, 2 000 tuyến    Execution Time: 478.145 ms
200 neo, 20 000 tuyến   Execution Time: 5689.887 ms   (không bán kính, người gọi toàn hệ thống)
```

`radius_m = 1000`, lọc thô rồi tinh chỉnh — đi `ix_road_segment_geom`, không rơi tuyến nào:

```
Bitmap Heap Scan on road_segment (actual rows=60 loops=1)
  ->  Bitmap Index Scan on ix_road_segment_geom (actual rows=96 loops=1)
Execution Time: 0.826 ms

 within_radius | lost
            60 |    0
```

Giới hạn của số đo: SQL viết tay, chưa phải SQL EF sinh; dữ liệu tổng hợp, tuyến 4 đỉnh (tuyến thật nhiều đỉnh hơn); trường hợp 20 000 tuyến với
hình neo là hằng **chưa đo**.

## File đã đổi

| File | Đổi gì |
|---|---|
| `.ai/tasks/SEGMENT-PROXIMITY.md` | Ticket + đặc tả đề xuất |
| `.ai/results/SEGMENT-PROXIMITY-p1.md` | File này |
| `tracking.html` | Một dòng: Phase 1 xong, chờ D-item |

## D-item — đã chốt

**Mỹ ký cả tám theo hướng đề xuất (in đậm), 10/12/2026**, trả lời trong chat. Đăng ký ở `docs/contract-drift.md`, mục SEGMENT-PROXIMITY.

| # | Câu hỏi | Các hướng (**đậm** = đề xuất) | Ảnh hưởng nếu chọn sai |
|---|---|---|---|
| D-1 | Làm ở đâu, hình dạng nào? | **A: thêm `near_segment_id` (lặp) + `radius_m` vào `GET /assets/segments`, thêm `distance_m` vào `SegmentListItem`.** B: endpoint riêng `/assets/segments/nearby`. C: không làm BE, web tự tính từ hình ở `/map/segments` | B: hai danh sách tuyến phải giữ khớp nhau. C: không tốn BE, nhưng `/map/segments` bắt buộc `bbox`, thiếu tuyến chưa hình, web tự làm lại sắp xếp và phân trang |
| D-2 | "Khoảng cách" là gì? Mỹ nói "theo tâm" | **A: điểm gần nhất giữa hai đường.** B: tâm–tâm. C: trả cả hai, sắp theo A | A: tuyến dài chạm một đầu được 0 m dù phần lớn nằm xa (web đã có `length_m` để nhìn ra). B: hai tuyến nối nhau hiện cách 1,1 km; tuyến chạy sát 50 m hiện 1,7 km; tâm đường cong có thể nằm ngoài đường. Nếu "theo tâm" ý là **bán kính quanh tuyến đã chọn** thì A đúng ý đó |
| D-3 | Chọn nhiều tuyến thì đo từ đâu? | **A: nhỏ nhất tới bất kỳ tuyến đã gửi.** B: từ tâm của cả nhóm đã chọn. Với A, web muốn khu vực cố định quanh tuyến đầu thì chỉ gửi tuyến đầu | A: mỗi lần chọn thêm, khu vực nới ra và có thể kéo dài thành chuỗi. B: tuyến sát một đầu nhóm bị đẩy xuống; khoảng cách khó giải thích |
| D-4 | Tuyến đã chọn có trong kết quả không? | **A: không; web đã giữ chúng.** B: có, `distance_m = 0` | B: trộn với hàng xóm cũng 0 m, web phải tự lọc, trang bị hụt |
| D-5 | Tuyến chưa vẽ hình | **A: ứng viên xếp cuối với `null`, bị loại khi có `radius_m`; neo chưa hình → 409 `SEGMENT_GEOMETRY_REQUIRED`.** B: neo chưa hình bị bỏ qua nếu còn neo khác | B: khoảng cách tính thiếu neo mà không ai biết |
| D-6 | Neo ngoài xã / nhiều xã | **A: một neo không thấy được → 404 cả request; `commune_id` chỉ lọc kết quả; không thêm luật cùng xã.** B: ép kết quả cùng xã với neo | B: chỉ khác với `system_admin` (không tạo phiếu); thêm luật không ai cần |
| D-7 | Bán kính và mục tiêu hiệu năng | **A: `radius_m` tuỳ chọn, không mặc định, trần 50 000; tối đa 200 neo; < 500 ms với 2 000 tuyến; kiểm bằng văn bản SQL EF sinh + `EXPLAIN` dán vào p2.** B: mặc định một bán kính (vd 1 000 m). C: assert plan dùng GIST | B: ẩn tuyến mà người dùng không hề đặt giới hạn. C: bảng nhỏ, planner có thể chọn index xã — test chập chờn |
| D-8 | Công bố | **A: drift SELF-SIGNED, không sửa Contract, sinh lại OpenAPI, báo WP5.** B: lên version Contract ngay | B: đổi tài liệu chung cho một thay đổi chưa ai dùng |

Chưa hỏi nhưng ghi để biết: khoảng cách là đường chim bay — hai tuyến cách 50 m qua kênh không phải "gần" để đi lại. Repo không có đồ thị đường đi.

## Lệch Contract phát hiện được

Drift SEGMENT-PROXIMITY (SP-1…SP-8): quyết định đã ký, code chưa viết.

## Chưa làm / cố ý bỏ

- Không viết code, không migration, không sửa Contract / spec.
- Không thiết kế vùng phụ trách theo kỹ sư (ghi tên ở ticket, quyết định sau).
- Ngoài phạm vi, thấy khi đọc: `docs/openapi/luxmap-v1.5.json` chỉ khai tham số `page`, không khai `page_size`, ở các danh sách đã xem
  (segments, poles, faults, work-orders). Có từ trước, không sửa ở đây.
