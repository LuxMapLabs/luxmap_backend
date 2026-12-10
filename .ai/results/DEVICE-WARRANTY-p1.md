---
ticket: DEVICE-WARRANTY
phase: 1
agent: claude
branch: feat/DEVICE-WARRANTY
date: 2026-12-10
status: done
---

## Đã làm gì

- Khảo sát bảo hành ở `Modules.Statistics`, `Modules.Assets` (trường, nạp, xuất), `Modules.IOT` (đăng ký, nạp / xuất node) trên
  `origin/dev` 7098a40.
- Đối chiếu file của PR #351 và cách web (`luxmap-web` `origin/dev` a361cb8, chỉ đọc) gọi bảo hành.
- Viết đặc tả `.ai/tasks/DEVICE-WARRANTY.md`. Không sửa code, không migration, không chạy test.

## Hiện trạng

- Chỉ `fixture.warranty_expiry` tồn tại. Tủ và node không có.
- Một định nghĩa duy nhất: `WarrantyWindow`; mặc định 90 ngày (`Assets:Warranty:ExpiringWithinDays`); `unknown` đã tách khỏi `active`.
- `GET /statistics/warranty`: một hàng mỗi cột, mặc định loại `calibration_rig`, `within_days` đổi cửa sổ.
- Mọi node đăng ký qua `POST /iot/nodes` (và nạp Excel node) bị gán cứng `calibration_rig`; DB chỉ cho node
  `calibration_rig | simulated`.
- Workbook tài sản **không có** sheet IoT; Excel của node là `POST /iot/nodes/import` và `GET /iot/nodes/export` (Quản trị).
- Web: card Quản lý gửi `within_days: 30` **và** tự lọc `days_remaining <= 30`; dashboard Cấp giám sát gửi `within_days: 90`.

## Bằng chứng

Lệnh: `git log` / `gh pr view 351` / `git diff --name-only origin/dev...origin/feat/ASSET-MAINTENANCE | grep …` / `grep` trên
nhánh này / `git -C ../luxmap-web grep … origin/dev`.

```
7098a40 Merge pull request #350 from LuxMapLabs/fix/IOT-feeder-history-timeout
--- pr351 (state, isDraft, base, mergeable)
OPEN	false	dev	MERGEABLE
--- merged?
no
--- overlap
docs/contract-drift.md
docs/database/erd.md
docs/openapi/luxmap-v1.5.json
docs/openapi/luxmap-v1.json
docs/openapi/tools/gen_consolidated_spec.py
scripts/copy_dev_to_supabase.py
src/LuxMap.Api/OpenApi/JsonElementFieldSchemaFilter.cs
src/LuxMap.Modules.Assets/Configurations/AssetConfigurations.cs
src/LuxMap.Modules.Assets/Crud/AssetContracts.cs
src/LuxMap.Modules.Assets/Crud/AssetCrudService.cs
src/LuxMap.Modules.Assets/Entities/ElectricalCabinet.cs
src/LuxMap.Modules.IOT/Configurations/IotConfigurations.cs
src/LuxMap.Modules.IOT/Entities/IotNode.cs
src/LuxMap.Modules.IOT/Registry/IotNodeContracts.cs
src/LuxMap.Modules.IOT/Registry/IotNodeRegistryService.cs
src/LuxMap.Modules.Statistics/StatisticsService.cs
src/LuxMap.Persistence/Migrations/LuxMapDbContextModelSnapshot.cs
tracking.html
--- node register source (IotDiagnosticsController.cs)
328:            DataSource = DataSource.CalibrationRig,
--- node check (IotConfigurations.cs)
21:                "data_source IN ('calibration_rig', 'simulated')"));
--- default 90 (WarrantyCalendar.cs)
21:    public int ExpiringWithinDays { get; init; } = 90;
--- default exclusion (StatisticsService.cs)
540:            : poles.Where(p => p.DataSource != DataSource.CalibrationRig);
--- web (origin/dev) a361cb8 2026-12-08
dashboardAPI.ts:107:      within_days: params.within_days || 30, // Mặc định 1 tháng (30 ngày)
dashboardAPI.ts:121:        (i) => i.days_remaining != null && i.days_remaining <= 30
dashboardSaga.ts:102:        fetchWarrantyStatistics({ within_days: 30, status: 'expired,expiring', ...paging })
dashboardSaga.ts:118:      (i) => i.days_remaining != null && i.days_remaining <= 30
superiorDashboardSaga.ts:64:        within_days: 90,
```

`gh pr view 351` trả `isDraft = false`: PR **không còn ở trạng thái draft** như lúc giao việc, nhưng mô tả vẫn ghi
*"Do not merge yet"* (chờ WP5 / WP6 xác nhận `task_kind = maintenance`).

## File đã đổi

| File | Đổi gì |
|---|---|
| `.ai/tasks/DEVICE-WARRANTY.md` | Mới — đặc tả |
| `.ai/results/DEVICE-WARRANTY-p1.md` | Mới — file này |
| `tracking.html` | Một dòng trạng thái ticket |

## D-item — cần Mỹ chốt

**Đã chốt 10/12/2026:** Mỹ trả lời *"Sign all"* — D-1…D-10 theo cột *Đề xuất*.

| # | Câu hỏi | Các hướng | Đề xuất | Chọn sai thì |
|---|---|---|---|---|
| **D-1** | Thứ tự với PR #351 (chưa merge; trùng entity, contracts, service, snapshot, spec) | (a) làm trên `origin/dev` ngay, bên merge sau tự hoà giải; (b) chờ #351 | **(a)**. #351 đang bị giữ chờ client, không nên chặn yêu cầu này theo. Giá phải trả: #351 phải rebase và **sinh lại snapshot** (EF vẫn apply migration cũ ngày hơn, vì xét từng migration chưa chạy). Nếu #351 vào `dev` trước phase 2 thì rebase lên đó và dùng khuôn `AssetRegisterInput` | (a): mất công rebase PR 99 file. (b): WP5 chờ không hạn |
| **D-2** | `PUT` tủ / node không gửi `warranty_expiry` | (a) giữ, `null` mới xoá; (b) xoá như `PUT /assets/fixtures` | **(a)** — form web hiện chưa có trường này; cùng khuôn `feeder_id`, `note` và 8 trường của #351. Khác `PUT` bộ đèn, phải ghi rõ trong spec | (b): lần sửa tủ đầu tiên sau khi nhập hạn sẽ xoá sạch hạn |
| **D-3** | Node nhập hạn ở đâu | (a) cả `/assets/iot-nodes` (Quản lý) lẫn `POST /iot/nodes` + Excel node (Quản trị), gửi lại với ngày khác thì cập nhật; (b) chỉ `/assets/iot-nodes` | **(a)** — web đăng ký node bằng cả hai; xuất → điền ngày → nạp lại là cách điền bù hàng loạt. Đường `POST /iot/nodes` không xoá được hạn (xoá qua `PUT /assets/iot-nodes`) | (b): yêu cầu "Excel import" cho node không đạt |
| **D-4** | Excel | (a) cột tùy chọn ở sheet `Tủ điện` (+ CSV / GeoJSON tủ) và sheet `Nodes`, ô trống = giữ; (b) thêm sheet IoT vào workbook tài sản | **(a)**. (b) phải viết lại đường đăng ký node (MQTT, server, feeder) trong một transaction all-or-nothing. Hệ quả của (a): người dùng xoá hạn bằng form, không bằng Excel. File xuất mới không nạp được vào server cũ | (b): phạm vi tăng nhiều lần |
| **D-5** | Endpoint và quyền | (a) `GET /statistics/asset-warranty`, `ReadStatistics`; (b) dưới `/assets/…`, `ReadNetwork` (thêm Kỹ sư hiện trường); (c) thêm `asset_kind` vào endpoint cũ | **(a)** — cùng người xem với endpoint cũ. (c) trái yêu cầu giữ nguyên | (b): Kỹ sư thấy báo cáo mà BE-31 không mở cho họ |
| **D-6** | Hàng nào có trong danh sách | (a) chỉ tài sản thật: bộ đèn **đang dùng**, mọi tủ, mọi node còn trong `iot_node` (kể cả đã tháo tủ); (b) thêm cột không có đèn thành hàng `unknown` | **(a)** — `asset_id` không bao giờ `null`. Hệ quả: `unknown` của `fixture` **nhỏ hơn** endpoint cũ đúng bằng số cột không có đèn. Xoá hẳn node (đường có sẵn) mất luôn hạn của nó — D-R16 nói về hết hạn, không cấm xoá tay | (b): tile đếm "bóng" gồm cả chỗ không có bóng |
| **D-7** | `data_source` mặc định của danh sách gộp | (a) lấy **mọi** nguồn, mỗi hàng mang `data_source`, `counts` luôn tách theo nguồn; (b) loại `calibration_rig` như ST-1 / W-4 | **(a)**, ngoại lệ có tên của ST-1: đây là sổ thiết bị, và **mọi node đăng ký thật đều là `calibration_rig`** nên theo (b) tab IoT gần như trống. Số không bị gộp lặng lẽ vì `counts` tách nguồn; web cộng hoặc truyền `data_source` | (a) mà web cộng bừa: tile trộn testbed với hiện trường. (b): cảnh báo hạn của node testbed không bao giờ hiện |
| **D-8** | `within_days` và `counts` | `within_days`: (a) đổi cửa sổ `expiring` như W-3; (b) lọc hàng hết hạn trong N ngày. `counts`: (a) nằm trong response, bỏ qua `status` / `asset_kind`; (b) endpoint riêng | **(a) và (a)** — một nghĩa với endpoint cũ; "sắp hết trong N ngày" = `within_days=N&status=expiring`. Một lần gọi đủ cho tile | (b) `within_days`: cùng tham số hai nghĩa ở hai endpoint |
| **D-9** | Số "sắp hết hạn" dùng chung | (a) giữ **90** ở BE, web bỏ `within_days: 30` và bộ lọc 30 ở client, hiện `expiring_within_days` của response; (b) đổi BE thành 30; (c) đưa vào `system_setting` cho Quản trị sửa | **(a)** — không đổi gì ở BE; card Quản lý sẽ hiện nhiều hàng hơn (≤ 90 ngày). (b) chỉ là một dòng cấu hình nhưng đổi `warranty_status` trên bản đồ, kiểm kê và gói offline mobile (31…90 ngày thành `active`). (c) cần migration seed + màn cấu hình, làm sau được | (b): trạng thái đổi trên mọi bề mặt. Không sửa web: BE và card vẫn hai số |
| **D-10** | Migration (cần duyệt trước phase 2) | `AddDeviceWarrantyExpiry`: `electrical_cabinet.warranty_expiry`, `iot_node.warranty_expiry` (`date NULL`); `Down()` (a) từ chối khi còn giá trị; (b) xoá cột thẳng | **Duyệt, (a)** — như AM-C7. Chỉ thêm cột, app bản cũ chạy tiếp được; rollback app thì giữ schema. Phương án khác đã xét: bảng `warranty` chung — thừa cho một ngày trên mỗi tài sản và tách đôi nguồn với `fixture.warranty_expiry` | (b): rollback schema mất dữ liệu nhập tay |

## Dự thảo mục drift (chép vào `docs/contract-drift.md` khi phase 2, theo D-item đã chốt)

> **DEVICE-WARRANTY — bảo hành tủ điện, node IoT và danh sách gộp.** SELF-SIGNED, chạm API, **chỉ thêm**, nền tạm tới FW.
> DW-1 `warranty_expiry` trên tủ và node (`PUT` vắng giữ, `null` xoá). DW-2 `warranty_status` của W-1/W-2 áp cho tủ và node.
> DW-3 `GET /statistics/asset-warranty`, enum `asset_kind : fixture | cabinet | iot_node`, `counts[]` tách `data_source`; mặc định
> mọi nguồn (ngoại lệ của ST-1). DW-4 cột Excel / CSV mới; `/statistics/warranty` không đổi.
> **Phải báo:** WP5 (endpoint mới, bỏ ngưỡng 30 ở card Quản lý, cột Excel). WP6 không đổi.

## Lệch Contract phát hiện được

Không phát hiện lệch mới. Contract §3.3 chỉ nói bảo hành của bóng; phần mở rộng đi vào mục drift trên.

## Chưa làm / cố ý bỏ

- Không code, không migration, không test (phase 1).
- Bảo hành cột và mạch, job / thông báo nhắc hạn, lọc `segment_id` ở danh sách gộp: không được yêu cầu.
- Chưa đo dữ liệu thật trên VPS (số tủ / node, nguồn của node đang có); D-7 dựa trên đường ghi trong code.
