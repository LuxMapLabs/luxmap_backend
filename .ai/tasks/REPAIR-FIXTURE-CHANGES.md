---
ticket: REPAIR-FIXTURE-CHANGES
title: Phiếu sửa chữa khai bộ đèn đã sửa / thay / lắp mới, Quản lý verify thì mới ghi vào tài sản
status: ready          # Mỹ chốt D-1…D-10 theo đề xuất 11/12/2026; phase 2 chưa bắt đầu
phase: 2
owner: claude
branch: docs/REPAIR-FIXTURE-CHANGES-spec
contract_refs:
  - "POST /work-orders/{id}/complete, POST /sync/push (op complete)"
  - "POST /work-orders/{id}/evidence — kind"
  - "GET /work-orders/{id}, GET /work-orders/{id}/poles"
  - "Fixture (inventory /assets/fixtures)"
depends_on: []
---

## Bối cảnh

WP6 (mobile) làm màn kết thúc phiếu sửa chữa: với từng cột, kỹ sư khai đã sửa tại chỗ, thay bộ, lắp mới hay chưa sửa được,
kèm thông tin bộ đèn và ảnh tem nhãn. Hiện `complete` chỉ nhận `report_note`, `materials_used`, `performed_at`. Bộ đèn chỉ đổi
được qua inventory (`PUT /assets/fixtures/{id}/removal` rồi `POST /assets/fixtures`), nên lịch sử bộ đèn không gắn với phiếu.
Yêu cầu WP6 ngày 11/12/2026, trả lời câu hỏi của BE cùng ngày. Ưu tiên của WP6: mục 1–3 và mã lỗi trước, mục 4–5 sau.

## Phải đọc trước

- `CLAUDE.md`; `docs/agents/traps/faults-workorders.md` (audit, khoá, sync), `assets.md` (ONE-FIXTURE, slot, bảo hành),
  `media-storage.md` (ảnh), `migrations.md`
- `src/LuxMap.Modules.WorkOrders/WorkOrderService.cs` — `Act` (complete / return / verify; `repairVerify`, khoá cột theo thứ tự)
- `src/LuxMap.Modules.WorkOrders/WorkOrderPoles.cs`, `WorkOrderEvidence.cs`, `Entities/RepairEvidence.cs`
- `src/LuxMap.Modules.Assets/Crud/AssetCrudService.cs` — `RetireFixtureAsync`, tạo fixture, `ActiveFixtureConflict`, slot
- `src/LuxMap.Modules.Sync/SyncPushService.cs` — op `complete`
- `src/LuxMap.Modules.Faults/FaultTransitions.cs`, `WorkOrderFaultEligibility.cs`

## Hiện trạng đã kiểm (code `dev` c9de403)

- **Verify phiếu sửa chữa** chuyển **mọi** sự cố `in_progress` của phiếu sang `resolved → verified`, công bố trạng thái cột cho
  sự cố đèn vừa verify (`IRepairStatusPublication`), và release mọi link (`released_at`). Không có ngoại lệ theo cột.
- **Luồng sự cố** chỉ cho `confirmed → in_progress → resolved → verified`. Không có đường lùi `in_progress → confirmed`.
- **Ghép sự cố vào phiếu mới** (`WorkOrderFaultEligibility`) nhận mọi sự cố mở chưa có link, kể cả `in_progress`. `start` chỉ đẩy
  `confirmed → in_progress`, còn `in_progress` bị bỏ qua; verify vẫn đóng được nó.
- **Bộ đèn:** có `lamp_code` (≤64), `lamp_model` (≤128), `lamp_watt`, `lamp_count` (1..4), `install_date`, `removed_date`,
  `warranty_expiry`, `note`, `slot`. **Không có `manufacturer`.** Một cột tối đa một bộ đang dùng
  (`ux_fixture_pole_slot_active`, lỗi `POLE_HAS_ACTIVE_FIXTURE`).
- **`lamp_code`** unique theo `(commune_id, lamp_code)` khi khác null, **kể cả bộ đã gỡ**. Chưa có mã lỗi riêng cho trùng
  `lamp_code` (mới có `EXTERNAL_REF_TAKEN` cho tài sản).
- **`warranty_status`** = `active | expiring | expired | unknown`, tính từ `warranty_expiry` (null → `unknown`).
- **Evidence:** `kind` = `before | after | observation`. Phiếu sửa chữa phải có ảnh `after` mới `complete` được.
- `GET /work-orders/{id}/poles` đã trả `lamp_watt`, `lamp_count`, `fixture_count`, `work_order_fault_ids`, nhưng không trả
  `fixture_id`, `warranty_expiry`, `lamp_model`.

## Đặc tả đề xuất

### Bề mặt API

**`POST /work-orders/{id}/complete`** (và op `complete` của `/sync/push`, cùng service) nhận thêm `fixture_changes[]`, chỉ ở
phiếu `repair`; phiếu khác gửi trường này → 400. Mỗi phần tử:

| Trường | Kiểu | Luật |
|---|---|---|
| `pole_id` | string | Cột thuộc phiếu (trả về từ `/poles`), không trùng trong mảng |
| `action` | `repaired_in_place \| replaced \| installed_new \| not_fixed` | bắt buộc |
| `replaced_on` | date `YYYY-MM-DD` | bắt buộc với `replaced` / `installed_new`; ngày thay do kỹ sư khai (D-6) |
| `manufacturer` | string ≤128 \| null | chỉ `replaced` / `installed_new` |
| `lamp_model` | string ≤128 \| null | như trên — dùng tên trường sẵn có, không thêm `model` |
| `lamp_code` | string ≤64 \| null | như trên; trùng trong xã → 409 `LAMP_CODE_TAKEN` |
| `lamp_watt`, `lamp_count` | int | bắt buộc với `replaced` / `installed_new`; cùng luật bộ đèn hiện có |
| `warranty_months` | int 0..120 \| null | 0 = không bảo hành, null = không biết (D-7) |
| `label_photo_missing_reason` | string 1..500 \| null | thay cho ảnh `fixture_label` (D-8) |
| `note` | string ≤2000 \| null | **bắt buộc** với `not_fixed` |

Server lưu kèm `old_fixture_id` = bộ đang lắp của cột lúc nộp (null nếu không có). **Nộp lại** (sau khi bị trả về) thì danh sách
mới **thay toàn bộ** danh sách cũ; mọi lần nộp vào audit `Completed`.

**`POST /work-orders/{id}/evidence`** thêm `kind = fixture_label`: chỉ phiếu `repair`, bắt buộc `pole_id` thuộc phiếu.

**`GET /work-orders/{id}`** trả `fixture_changes[]` đã nộp (mọi trường trên + `old_fixture_id`, `new_fixture_id`).
`new_fixture_id` null cho tới khi verify, và luôn null với `repaired_in_place` / `not_fixed`.

**Mục 4–5 của WP6 (sau):** `/work-orders/{id}/poles` thêm `fixture_id`, `warranty_expiry`, `manufacturer`, `lamp_model` của bộ
đang lắp. Inventory bộ đèn thêm `manufacturer` (đọc, POST, PUT theo luật thay toàn phần hiện có).

### Kiểm tra — ở cả `complete` lẫn `verify`

| Action | Cột phải đang có bộ đèn? | Lỗi |
|---|---|---|
| `replaced` | có | không có → 409 `FIXTURE_NOT_IN_SERVICE` |
| `installed_new` | không | có → 409 `FIXTURE_ALREADY_IN_SERVICE` |
| `repaired_in_place` | **không bắt** (DB có thể thiếu bộ đèn có thật, D-4) | — |
| `not_fixed` | không bắt | — |

- Thiếu mục cho cột cần khai → 409 `FIXTURE_CHANGES_REQUIRED` (cột nào cần: D-3).
- `replaced` / `installed_new` thiếu ảnh `fixture_label` của cột đó và không có `label_photo_missing_reason`
  → 409 `FIXTURE_LABEL_REQUIRED`.
- **Lúc verify:** bộ đang lắp của cột khác `old_fixture_id` đã lưu → 409 `FIXTURE_STATE_CHANGED`, **không tự gỡ**.
- Mọi lỗi theo cột mang `details.pole_ids` (string[]), qua cả HTTP lẫn `/sync/push`.

### Khi Quản lý verify (một transaction, một audit `Verified`)

Khoá: work order → các cột theo thứ tự ordinal (như hiện có) → bộ đèn. Sau đó, với từng cột:

- `replaced`: gỡ bộ cũ (`removed_date = replaced_on`), tạo bộ mới (`install_date = replaced_on`, `commune_id` và `data_source`
  lấy từ cột, `fixture_type` / `power_source` là giá trị duy nhất của enum: `led_road_lamp` / `grid`), ghi `new_fixture_id`.
- `installed_new`: tạo bộ mới như trên.
- `repaired_in_place`: không đổi bộ đèn.
- `not_fixed`: sự cố của cột **giữ mở** (D-2); không công bố trạng thái cột.
- Sự cố của các cột còn lại đóng như hiện nay.

## D-item — Mỹ chốt theo đề xuất, 11/12/2026 (drift REPAIR-FIXTURE-CHANGES, SELF-SIGNED)

D-7 chốt phương án **`warranty_expiry = replaced_on`**, không lưu `warranty_months`, không đổi `warranty_status`.
Hai câu hỏi phụ không có đề xuất trong bản nháp, nên Claude chọn mặc định ít ràng buộc hơn. Mỹ có thể đổi:
D-2: phiếu vẫn `verified` được dù không đóng được sự cố nào (Quản lý tự quyết trả về).
D-3: phiếu sửa chữa mạch theo cùng luật "cột có `work_order_fault_ids`", không có luật riêng.

- **D-1 — Thời điểm ghi tài sản:** lưu lúc `complete`, ghi bộ đèn lúc `verify`. *WP6 đồng ý.* Đề xuất: chốt.
- **D-2 — Sự cố của cột `not_fixed` sau verify.** Luồng sự cố không có đường lùi. Đề xuất: giữ `in_progress`, release link như mọi
  link khi phiếu đóng. Sự cố quay lại danh sách ghép được vào phiếu mới, và phiếu mới verify thì đóng được (đã kiểm ở trên).
  Phương án khác: thêm `in_progress → confirmed`, nhưng đổi luồng là đổi luật FE đã code theo (CLAUDE.md, mục luồng
  `fault_status`) → không đề xuất. Cần chốt thêm: không đóng được sự cố nào thì phiếu vẫn `verified`, hay Quản lý phải trả về?
- **D-3 — Cột nào bắt buộc khai:** đề xuất mọi cột có `work_order_fault_ids` khác rỗng. Cột chỉ thuộc tuyến được giao thì không bắt,
  nhưng được khai. Phiếu sửa chữa mạch (`segment_outage`, `WorkOrderFeederRepair`) thì sao?
- **D-4 — `repaired_in_place` trên cột DB chưa có bộ đèn:** nhận theo đề nghị WP6, không ghi bộ đèn. Đề xuất: `GET /work-orders/{id}`
  gắn `fixture_missing: true` vào mục đó để Quản lý nhập tài sản sau.
- **D-5 — Bảng mới** `work_order_fixture_change`. Khoá `(work_order_id, pole_id)`, `ICommuneScoped`, FK Restrict cùng xã tới phiếu,
  cột, bộ đèn cũ / mới. Không cascade. Nộp lại thì xoá dòng cũ, ghi dòng mới trong cùng transaction; lịch sử các lần nộp nằm ở audit.
  Thêm vào `PLAN` của `copy_dev_to_supabase.py`.
- **D-6 — `replaced_on`:** ngày kỹ sư khai, giữ nguyên qua các lần nộp lại, dùng cho ngày gỡ, ngày lắp và mốc bảo hành.
  *WP6 đề nghị.* Giới hạn đề xuất: không sau hôm nay (giờ địa phương), không trước `assigned_at` của phiếu.
- **D-7 — Phân biệt "không bảo hành" với "không biết".** WP6 xin lưu `warranty_months` trên bộ đèn. Đề xuất thay thế, không đổi schema
  bảo hành: `warranty_months = 0` → `warranty_expiry = replaced_on`, tức bộ đèn hết bảo hành ngay khi lắp (`expired`), khác `unknown`
  của null. Nếu FE cần hiện chữ "không bảo hành" riêng thì phải thêm giá trị `none` vào `warranty_status` — đổi enum FE đã hardcode,
  hệ quả lớn hơn. Mỹ chọn một trong hai.
- **D-8 — `fixture_label`:** bắt buộc với `replaced` / `installed_new`, miễn khi có `label_photo_missing_reason`. *WP6 đề nghị.*
  Thêm giá trị vào `kind` evidence là đổi bề mặt API → ghi drift.
- **D-9 — `lamp_code`:** WP6 xin nhận tuỳ chọn. Index hiện có chặn trùng cả với bộ đã gỡ, nên bộ thay vào không dùng lại được mã của
  bộ cũ. Giữ như vậy không? Thêm mã lỗi `LAMP_CODE_TAKEN` (kiểm thân thiện trước, index là chốt cuối) cho cả inventory.
- **D-10 — Cột `manufacturer`** (text ≤128, nullable) trên `fixture`. Migration cộng thêm, `Down()` đối xứng.

## Bổ sung sau phản hồi WP6 — Mỹ chốt 11/12/2026

- **D-11 — Công bố `normal` khi verify:** mở rộng tập cột của RS-2 sang mọi cột khai `replaced`, `installed_new` hoặc
  `repaired_in_place`, kể cả khi cột không có sự cố đèn trên phiếu. `other_open_fault` vẫn áp. **Giữ RS-3:** mốc quan sát là
  `completed_at`, không phải lúc verify, nên sweep sau lúc sửa vẫn thắng. WP6 đề nghị dùng giờ verify; không nhận vì ghi đè
  quan sát thật sau lúc sửa. Cột kẹt `dim` sau thay bóng (baseline của bộ cũ) là việc riêng, chưa đặc tả.
- **D-12 — Chuyển tiếp cho app cũ:** cấu hình `WorkOrders:RequireFixtureChanges`, mặc định `false`. Tắt: thiếu
  `fixture_changes` thì `complete` chạy như cũ (không `FIXTURE_CHANGES_REQUIRED`). Có gửi thì kiểm đầy đủ, kể cả
  `FIXTURE_LABEL_REQUIRED`. Bật bằng biến môi trường khi app mới phát hành.
- **D-13 — Đợt sau, không làm trong ticket này:** cờ "Cần đổi bảo hành" + nút "Đã xử lý", API bộ đèn đã gỡ,
  `installed_by_work_order_id` trên bộ đèn (liên kết phiếu → bộ mới đã có qua `new_fixture_id`).

## Mã lỗi mới

`FIXTURE_CHANGES_REQUIRED`, `FIXTURE_NOT_IN_SERVICE`, `FIXTURE_ALREADY_IN_SERVICE`, `FIXTURE_LABEL_REQUIRED`,
`FIXTURE_STATE_CHANGED`, `LAMP_CODE_TAKEN` — tất cả 409, theo cột thì có `details.pole_ids`.

## Tiêu chí xong (phase 2)

- [ ] Test tích hợp PostGIS cho từng action ở `complete`, `return` rồi nộp lại (thay toàn bộ), `verify`.
- [ ] Verify phá thử: đổi bộ đèn giữa complete và verify → 409 `FIXTURE_STATE_CHANGED`, không ghi gì.
- [ ] Cùng thao tác qua `/sync/push` ra cùng mã lỗi, có `details.pole_ids`.
- [ ] Một audit mỗi `SaveChanges`; bộ đèn mới mang `commune_id` / `data_source` của cột.
- [ ] Sự cố của cột `not_fixed` vẫn mở sau verify; ghép được vào phiếu mới và đóng được ở phiếu đó.
- [ ] Xuất OpenAPI → generator → lint; drift ghi các quyết định; `tracking.html`.

## KHÔNG ĐƯỢC làm

- Không viết code, không tạo migration ở phase 1.
- Không thêm giá trị `fault_status`, không đổi luồng sự cố (trừ khi D-2 chốt khác).
- Không đổi `warranty_status` khi D-7 chưa chốt.
- Không ghi bộ đèn ở `complete`.
- Không nhận `commune_id` / `data_source` từ client.

## Phase 1 dừng ở đâu

Đã chốt. Phase 2 hiện thực theo bản này; lệch khỏi bản chốt thì dừng, ghi lại, hỏi.
