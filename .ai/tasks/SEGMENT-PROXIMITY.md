---
ticket: SEGMENT-PROXIMITY
title: Chọn tuyến để giao phiếu — xếp tuyến gần trước và hiện khoảng cách
status: blocked        # chờ Mỹ chốt D-1…D-8 (results/SEGMENT-PROXIMITY-p1.md)
phase: 1
owner: claude
branch: docs/SEGMENT-PROXIMITY
contract_refs:
  - "mục 5.3 — GET /api/v1/assets/segments"
  - "mục 5.3.1 — SegmentListItem"
depends_on: [D-1, D-2, D-3, D-4, D-5, D-6, D-7, D-8]
---

## Bối cảnh

Từ phản hồi Review 1. Mỹ muốn mỗi kỹ sư (hoặc tổ) lo một khu vực liền nhau, như shipper có vùng riêng. Chưa có vùng chính thức, nên khi giao phiếu
survey / inspection / repair / pole_gps_update, Quản lý tự chọn các tuyến nằm gần nhau. Consumer chờ: **WP5** (màn chọn tuyến khi tạo phiếu).
Hiện `GET /assets/segments` chỉ lọc `commune_id[]`, `missing_geometry`, phân trang, và không đâu trong repo có khoảng cách giữa hai tuyến.

## Phải đọc trước

- `CLAUDE.md` + `docs/agents/traps/spatial-map.md` (BE-10: bốn quy tắc khoảng cách; ROAD-SEGMENT-GEOM-NULL)
- `docs/contract-drift.md` — ROAD-SEGMENT-GEOM-NULL (RG-4, RG-5, RG-7)
- `src/LuxMap.Modules.Assets/Crud/` — `AssetsController`, `AssetCrudService` (`ListSegmentsAsync`, `ListAsync`, `SegmentRow`), `AssetContracts`
- `src/LuxMap.Modules.WorkOrders/WorkOrderAgenda.cs` — tiền lệ đo khoảng cách tới tuyến, tuyến chưa hình xếp cuối

## Đề xuất đặc tả (chỉ hiện thực sau khi D-item được chốt)

### 1. Hình dạng (D-1)

Mở rộng `GET /api/v1/assets/segments`, capability `ReadNetwork` giữ nguyên, không migration.

| Tham số mới | Kiểu | Luật |
|---|---|---|
| `near_segment_id` | string, lặp được | Tuyến đã chọn (tuyến neo). Tối đa **200** (bằng trần `segment_ids` của phiếu khảo sát); trùng nhau thì tính một; rỗng / hơn 200 → `400` |
| `radius_m` | số | Tuỳ chọn, `0 < radius_m ≤ 50000`, hữu hạn (`NaN`, `Infinity` → `400`). Không có `near_segment_id` mà gửi → `400` |

Response: `SegmentListItem` thêm `distance_m` (`double | null`, mét, không làm tròn). `null` khi không gửi `near_segment_id`, khi tuyến chưa hình,
và trong `SegmentDetail.segment`. Không gửi `near_segment_id` → kết quả và thứ tự **y như hôm nay**.

```
GET /api/v1/assets/segments?near_segment_id=SEG-003&near_segment_id=SEG-007&radius_m=1000&page_size=50
```

### 2. Khoảng cách (D-2, D-3)

`distance_m` = khoảng cách ngắn nhất giữa **hai đường** (điểm gần nhất tới điểm gần nhất), đo trên EPSG:3405, lấy **nhỏ nhất** trên mọi tuyến neo.
Là đường chim bay: không biết sông, kênh hay đường đi thật.

### 3. Thứ tự và phân trang (D-4)

- Có `near_segment_id`: `(distance_m IS NULL), distance_m, created_at, length(segment_id), segment_id`.
- Tuyến neo **không** nằm trong `items` và không tính vào `total`.
- `commune_id`, `missing_geometry`, `radius_m` kết hợp AND, áp trước `total` và trước phân trang.

### 4. Tuyến chưa hình, phạm vi xã (D-5, D-6)

- Ứng viên chưa hình: không có `radius_m` → xếp cuối, `distance_m: null`; có `radius_m` → bị loại (không biết thì không "trong bán kính").
- Tuyến neo chưa hình → `409 SEGMENT_GEOMETRY_REQUIRED`, `details {segment_ids}` (mã có sẵn từ RG-7).
- Tuyến neo không tồn tại **hoặc** ngoài phạm vi xã → `404 ASSET_NOT_FOUND`, `details {segment_ids}`; một neo hỏng là hỏng cả request.
- Tuyến neo đọc qua query filter của người gọi. `commune_id` chỉ thu hẹp **kết quả**, không thu hẹp neo. Không có luật "cùng xã" riêng: mỗi tài khoản
  chỉ thuộc một xã (`ux_app_user_commune_user_id`), chỉ `system_admin` thấy nhiều xã và vai này không tạo phiếu (`ManageWorkOrders` = Quản lý).

### 5. Truy vấn và hiệu năng (D-7)

- Đọc hình các tuyến neo về .NET, gộp thành **một** `MultiLineString` (SRID 4326), truyền làm **tham số**. `ST_Distance` tới hình gộp = nhỏ nhất
  trên các neo. 🔴 Không để hình neo là subquery: `ST_Transform` chạy lại từng hàng (đo ở p1: 478 ms so với 25 ms).
- Có `radius_m`: lọc thô trước bằng `segment.Geom!.Intersects(envelope)` trên cột 4326 trần — envelope của hình gộp, nới `radius_m / 100_000` độ
  mỗi chiều (1° trong Việt Nam đo được ≥ 102 178 m, nên không rơi tuyến nào); rồi mới `DistanceMeters(...) <= radius_m`.
- Không có `radius_m`: xếp hạng toàn bộ tuyến trong phạm vi xã — không có gì để lọc thô, và đây là `ORDER BY`, không phải điều kiện join.
- `Geom != null` đứng trước mọi lời gọi `DistanceMeters` (RG-9).
- Truy vấn: neo → `count` → trang `(segment_id, distance_m)` → `SegmentRow` cho các ID của trang, gắn `distance_m` và giữ thứ tự. `ListAsync` giữ nguyên.
- Mục tiêu: < 500 ms với 2 000 tuyến trong phạm vi và 200 neo.

### 6. Tài liệu (D-8)

- `docs/contract-drift.md`: mục `SEGMENT-PROXIMITY`, **SELF-SIGNED**, cộng thêm, nền tạm tới FW. Contract không sửa ở ticket này.
- OpenAPI: xuất `luxmap-v1.json` → chạy generator → lint (`.ai/context/commands.md`).
- Báo WP5: hai tham số mới; `distance_m` là đường chim bay; chỉ gửi neo có `has_geometry = true`; tạo phiếu inspection / repair / pole_gps_update vẫn
  là một phiếu một tuyến qua `POST /work-orders/batch`; response thêm field nên client cũ không đổi.

## Yêu cầu (phase 2)

1. Hiện thực mục 1–5 theo D-item đã chốt.
2. Đăng ký drift, sinh lại OpenAPI, cập nhật `tracking.html`, soạn tin cho WP5.

Tiêu chí xong — mỗi dòng phải kiểm chứng được bằng một lệnh:

- [ ] `dotnet build` 0 warning, `dotnet test` mã thoát 0
- [ ] Test `SegmentProximityTests` trên PostGIS của test host: thứ tự **có thứ tự** (kể cả hoà 0 m với ID hai bên ngưỡng độ rộng); nhiều neo lấy nhỏ nhất;
      neo không có trong `items`; `radius_m` biên trong / ngoài; ứng viên chưa hình (có và không có `radius_m`); neo chưa hình 409; neo xã khác 404;
      tham số sai 400; không gửi tham số mới thì thứ tự như cũ
- [ ] Test văn bản SQL EF sinh (khuôn `MapQueryPlanTests`): `ST_Intersects(r.geom, @…)` trên cột trần, hình neo là tham số; dán `EXPLAIN` vào p2
- [ ] Phá thử: bỏ lọc thô, bỏ `Geom != null`, đổi `Min` / thứ tự → test đỏ
- [ ] `grep -n "near_segment_id" docs/openapi/luxmap-v1.5.json` có kết quả

## Phương án lớn hơn — KHÔNG thiết kế ở ticket này

**Vùng phụ trách theo kỹ sư** (bảng gán kỹ sư ↔ khu vực / tuyến, phân công tự động theo vùng). Đụng schema, quyền, WO-AUTODISPATCH và lịch khảo sát
định kỳ; là một quyết định riêng sau này. Gợi ý theo khoảng cách ở ticket này không cản nó: có vùng thì vẫn dùng được `near_segment_id` để lập vùng.

## KHÔNG ĐƯỢC làm

- Phase 1: không sửa `src/`, `tests/`, spec.
- Không tạo migration, không thêm bảng / index.
- Không sửa `docs/api-contract-v1.1.md`; không sửa tay `docs/openapi/*.json`.
- Không chạm `feat/ASSET-MAINTENANCE` (PR #351), không đụng chọn đích theo tủ điện / IoT node.
- Không tính khoảng cách bằng trừ toạ độ hay bằng API bị cấm; không `ST_Transform` quanh cột trong điều kiện lọc thô.
- Không chạy test trên `luxmap_dev`; stage theo đường dẫn; không push; PR vào `dev`, không stacked.

## Phase 1 dừng ở đâu

Khảo sát xong, ghi `results/SEGMENT-PROXIMITY-p1.md`, chờ Mỹ chốt D-item. Không viết code.
