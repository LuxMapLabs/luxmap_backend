---
ticket: DEVICE-WARRANTY
title: Bảo hành tủ điện và node IoT, danh sách bảo hành gộp ba loại tài sản
status: review         # D-1…D-10 chốt 10/12/2026; phase 2 xong, chưa push
phase: 2
owner: codex
branch: feat/DEVICE-WARRANTY   # từ origin/dev 7098a40
contract_refs:
  - "mục 0 — snake_case, phân trang, ngày YYYY-MM-DD"
  - "mục 3.3 — lưu trữ và cảnh báo hết bảo hành (D-R16)"
  - "drift BE-31 W-1…W-7, CAB-1…CAB-8, WB-12…WB-21, ASSET-IMPORT-SYNC, IOT-NODE-EXPORT-1"
depends_on: []         # D-1: làm trên origin/dev, không chờ PR #351; D-10: migration đã duyệt
---

## Bối cảnh

WP5 muốn dashboard bảo hành phủ cả tủ điện và node IoT, không chỉ bóng đèn, với trạng thái sắp hết hạn và quá hạn. Hiện chỉ
`fixture` có `warranty_expiry`; `GET /api/v1/statistics/warranty` (BE-31) liệt kê theo cột và bộ đèn đang dùng. Dashboard Cấp
giám sát đang dùng endpoint đó nên **giữ nguyên**. Dashboard Quản lý cần một danh sách gộp và số đếm theo trạng thái trong một lần gọi.

## Phải đọc trước

- `CLAUDE.md` + `docs/agents/traps/assets.md` (BE-31, CABINET, `updated_by`) + `migrations.md` + `commune-scope.md`
- `docs/contract-drift.md` mục BE-31, CABINET, ASSET-WORKBOOK-MULTISHEET, ASSET-IMPORT-SYNC
- `src/LuxMap.Shared/Contracts/Warranty/WarrantyWindow.cs`, `Modules.Assets/Warranty/WarrantyCalendar.cs`
- `Modules.Statistics/{StatisticsController,StatisticsService,StatisticsContracts}.cs`
- `Modules.Assets/{Crud,Import,Export}`, `Modules.IOT/{Registry,IotNodeImport.cs,IotNodeExport.cs,IotRegistrationStore.cs}`

## Yêu cầu (D-1…D-10 đã chốt đúng như dưới đây)

1. `warranty_expiry` nullable (`date`) trên `electrical_cabinet` và `iot_node`: tạo, sửa, chi tiết / danh sách, Excel nạp và xuất.
2. `GET /api/v1/statistics/asset-warranty`: danh sách gộp `fixture | cabinet | iot_node`, số đếm theo trạng thái, `format=csv`.
3. `GET /api/v1/statistics/warranty` **không đổi** hình dạng, bộ lọc, thứ tự, mặc định.
4. Một số "sắp hết hạn" cho mọi consumer (D-9).

### Ghi (D-2, D-3, D-4)

| Đường ghi | Capability | `warranty_expiry` |
|---|---|---|
| `POST /assets/cabinets` | `ManageAssets` | vắng / `null` = không ghi |
| `PUT /assets/cabinets/{id}` | `ManageAssets` | **vắng = giữ**, `null` = xoá |
| `POST /assets/iot-nodes` | `ManageAssets` | vắng / `null` = không ghi |
| `PUT /assets/iot-nodes/{id}` | `ManageAssets` | **vắng = giữ**, `null` = xoá |
| `POST /iot/nodes` | `ManageSettings` | khác rỗng = ghi (cả node đã có); vắng / `null` = giữ |
| `POST /iot/nodes/import` | `ManageSettings` | cột tùy chọn; như `POST /iot/nodes` |
| `POST /assets/import/workbook`, `/assets/import/cabinets` | như hiện nay | cột tùy chọn; ô trống / thiếu cột = **giữ** |

`PUT /iot/nodes/{id}` (cấu hình nguồn) không nhận trường này. Không thêm capability.

### Đọc

`warranty_expiry` + `warranty_status` trên `GET /assets/cabinets[/{id}]` và `GET /assets/iot-nodes[/{id}]` (`ReadNetwork`).
**Không** thêm vào `/map/cabinets`, `/map/iot-nodes`, `/iot/nodes`, `/sync/bundle`.

### Danh sách gộp (D-5…D-8)

- Capability `ReadStatistics` (Cấp giám sát, Quản lý, Quản trị; Kỹ sư hiện trường → 403 `ROLE_FORBIDDEN`).
- Query: `asset_kind` (CSV), `status` (CSV), `commune_id` (lặp, `CommuneFilter.Narrow`), `data_source` (CSV), `within_days`
  (0…3650, cùng nghĩa W-3: đổi cửa sổ `expiring`), `format`, `page`, `page_size`.
- Response: `today`, `expiring_within_days`, `page`, `page_size`, `total`, `counts[]`, `items[]`.
- Item: `asset_kind, asset_id, name, pole_id, segment_id, segment_name, cabinet_id, cabinet_name, commune_id, data_source,
  warranty_expiry, warranty_status, days_remaining`.

| `asset_kind` | `asset_id` | `name` | `pole_id` / `segment_*` | `cabinet_*` | `data_source` |
|---|---|---|---|---|---|
| `fixture` (đang dùng) | `FIX-…` | `external_ref` của cột, có thể `null` | của cột | `null` | của **cột** (như W-4) |
| `cabinet` | `CAB-…` | `cabinet_name` | `null` | chính nó | của tủ |
| `iot_node` | mã node | `null` (node không có tên) | `null` | tủ đang gắn, `null` khi đã tháo | của node |

- Thứ tự: hạn sớm nhất trước, `unknown` cuối; hoà theo `fixture, cabinet, iot_node`, rồi `created_at, length(id), id`.
- `counts[]`: một dòng cho mỗi cặp (`asset_kind`, `data_source`) có tài sản: `{asset_kind, data_source, active, expiring,
  expired, unknown, total}`. Theo `commune_id`, `data_source`, `within_days`; **bỏ qua** `status` và `asset_kind` để tile không nhảy
  khi bấm. `unknown` đếm riêng.
- CSV: chỉ `items`, bỏ phân trang, tối đa 10 000 (413 `EXPORT_TOO_LARGE`), qua `CsvExport.Write`, tên `asset-warranty-<today>.csv`.

### Luật bảo hành — không chép

- Phân loại bằng `WarrantyWindow.Classify`; "hôm nay" qua `WarrantyCalendar`.
- Lọc `status` trong SQL: tách vị từ hiện có của `WarrantyAsync` thành **một** helper dùng chung cho hai endpoint.
- `counts`: SQL nhóm theo (`asset_kind`, `data_source`, `warranty_expiry`), phân loại bằng `Classify` ở bộ nhớ.
- D-R16: không job, không xoá, không lưu cột trạng thái.

### Excel

- Workbook tài sản, sheet `Tủ điện`: `external_ref, cabinet_name, geom_wkt, warranty_expiry, action`. CSV / GeoJSON `cabinets`
  nhận cột / property `warranty_expiry`. Ngày `YYYY-MM-DD` hoặc ngày Excel nguyên. Dòng `action = delete` bỏ qua cột này.
- Export workbook ghi cột này; file xuất trước thay đổi (không có cột) vẫn nạp được và giữ giá trị.
- Template: `scripts/make_asset_workbook_template.py`, `docs/templates/assets-workbook*.xlsx`, `cabinets*.csv`, `README.md`.
- Node: sheet `Nodes` (nạp và xuất) thêm `warranty_expiry` sau `radius_km`; `Details` thêm cùng cột. Bộ đọc node đổi serial
  ngày Excel cho **riêng** cột này; công thức vẫn bị từ chối. Giới hạn 100 dòng giữ nguyên.

### Code và dữ liệu

- `Modules.Statistics` thêm ProjectReference tới `Modules.IOT` (không vòng: IOT chỉ tham chiếu Shared, Persistence, Assets,
  Faults) để hợp ba nguồn trong SQL.
- Enum mới `WarrantyAssetKind { Fixture, Cabinet, IotNode }` (wire `fixture | cabinet | iot_node`). Không dùng chung
  `MaintenanceAssetKind` của PR #351 (có `pole`, không có `fixture`).
- Migration `AddDeviceWarrantyExpiry`: hai cột `date NULL`, không default / backfill / index; `Down()` từ chối khi còn giá trị.
- `copy_dev_to_supabase.py`: **không** đổi `PLAN` (không bảng mới; cột đọc từ `information_schema`). DB đích phải apply migration
  trước khi chép.
- OpenAPI: `[CsvExport]`; hai request `PUT` dùng `JsonElement` phải khai trong `JsonElementFieldSchemaFilter`; thêm `SUMMARY`
  và dòng version ở `gen_consolidated_spec.py`; xuất lại hai file spec, lint.
- Docs: mục drift `DEVICE-WARRANTY` (SELF-SIGNED), `traps/assets.md` BE-31, `docs/database/erd.md`, XML doc của
  `WarrantyStatus` (đang nói chỉ bóng đèn), `tracking.html`.

## Tiêu chí xong (phase 2)

- [ ] `dotnet build` 0 warning mới; `dotnet test LuxMap.slnx` — đọc mã thoát, ghi rõ test đỏ có sẵn nếu còn.
- [ ] `WarrantyTests` hiện có xanh **không sửa** (endpoint cũ không đổi).
- [ ] `DeviceWarrantyTests` (`AssetDatabaseCollection`): `PUT` vắng giữ / `null` xoá / ngày sai 400 cho tủ và node; năm mép cửa sổ
  trên cả ba loại, từng dòng khớp `Classify`; `unknown` không vào `active`; `counts` khớp item và không đổi theo `status` /
  `asset_kind`; bộ đèn đã tháo không có, node đã tháo tủ vẫn có; thứ tự và phân trang khi nhiều loại cùng hạn; xã ngoài phạm vi;
  Kỹ sư 403; `calibration_rig` có mặt và lọc được; CSV.
- [ ] Nạp / xuất: workbook round-trip tủ; ô trống giữ; file không có cột vẫn nạp; node import tạo và cập nhật; ô ngày kiểu Excel;
  export node nạp lại được.
- [ ] Migration test: `Down()` từ chối khi có giá trị.
- [ ] Phá thử rồi khôi phục: (a) `PUT` vắng thành xoá, (b) lệch một mép của vị từ `status`, (c) bỏ lọc xã ở một nguồn của phép hợp.
- [ ] OpenAPI xuất lại, `npx @redocly/cli lint docs/openapi/luxmap-v1.5.json` đạt.

## KHÔNG ĐƯỢC làm

- Không sửa, rebase, push hay merge PR #351 / nhánh `feat/ASSET-MAINTENANCE`; không dựng nhánh chồng lên nó.
- Không đổi `GET /api/v1/statistics/warranty`.
- Chỉ tạo đúng một migration `AddDeviceWarrantyExpiry` (D-10).
- Không viết lại luật bảo hành ngoài `WarrantyWindow` và helper lọc dùng chung.
- Không sửa `docs/api-contract-v1.1.md`.
- Không chạy test trên `luxmap_dev`. Stage theo đường dẫn tường minh. Không trailer `Co-Authored-By`. Không push khi chưa hỏi.
- Không thêm: job nhắc hạn, thông báo, bảo hành cột / mạch, trường `install_date` (thuộc #351), lọc `segment_id` ở danh sách gộp.

## Phase

Phase 1 (spec, D-item) xong. Phase 2: hiện thực theo mục Yêu cầu; kết quả ghi `results/DEVICE-WARRANTY-p2.md`.
