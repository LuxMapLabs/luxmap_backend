# Asset register, maintenance history and work orders

Mỹ approved the Phase 1 recommendations on 09/12/2026. API additions below are **SELF-SIGNED**, provisional until FW;
see [ASSET-MAINTENANCE drift](contract-drift.md#asset-maintenance--sổ-tài-sản-và-lịch-sử-bảo-trì-c-09122026).
The Contract version is unchanged. Deploy migration `20261209132943_AddAssetRegisterAndMaintenanceHistory` and the additive `20261209143231_AddPoleAssetMaintenance` and `20261209153950_AddMaintenanceWorkOrders` before this application.

## Register fields

All eight fields are nullable, with no default or inferred backfill. They are accepted by the existing inventory POST/PUT
and returned by inventory list/detail:

| Inventory resource | Added writable fields |
|---|---|
| `/api/v1/assets/cabinets` | `install_date` (date), `managing_unit` (text), `rated_capacity_kva` (number), `maintenance_interval_months` (integer) |
| `/api/v1/assets/iot-nodes` | `install_date`, `maintenance_interval_months` |
| `/api/v1/assets/poles` | `install_date`, `managing_unit` |

POST omission/null means unknown. On PUT, **only these new keys preserve their existing values when omitted**;
explicit null clears them. Existing replacement semantics still apply to other keys, including pole `feeder_id`.
Dates must be `YYYY-MM-DD`; there is no guessed installation-age rule. `managing_unit` is trimmed, blank becomes null,
maximum 256 characters; it grants no permission or ownership transfer. Capacity is finite and strictly positive.
Intervals are integers 1..120. Invalid supplied values return 400 `VALIDATION_FAILED` with `details.field`.
Supplying unchanged register values preserves update stamps.

Cabinet and node reads add `last_maintained_at` (UTC timestamp or null), `next_maintenance_due` (date or null), and
`maintenance_status` (`unknown | upcoming | due | overdue`). Cabinet reads also add `feeder_count`, derived from `feeder_ids`.
Cabinet and node reads (list and detail) and due items also carry `active_maintenance_work_order_id` (string or null, AM-C11):
the maintenance work order that still holds the asset — exactly the hold that makes a new maintenance order answer 409
`ASSET_ALREADY_IN_MAINTENANCE`. It covers open, assigned, in progress, done-but-not-verified and returned orders, and becomes
null on verify or cancel. It is an id only; opening the order still follows work-order visibility.
Cabinet detail still nests its row under `cabinet`, and pole detail under `pole`. Node detail remains a direct row.
Pole `install_date` describes the structure. `active_fixture.install_date` and the map's existing `install_date` still describe
the fitting. `/iot/nodes` and map shapes do not gain these fields. Run B also includes cabinet/node register metadata
in `maintenance_assets` in the default offline bundle; the bundle's pole/segment map collections keep their existing shapes.
Bridge/source `POST /iot/nodes` and `PUT /iot/nodes/{nodeId}` explicitly reject `install_date` and
`maintenance_interval_months`, including null, with 400 and `details.field`; edit them through the inventory API.

## Maintenance endpoints

All routes use Bearer authentication and normal commune scope. No new capability or role is added.

| Method / route | Capability | Response |
|---|---|---|
| `POST /api/v1/assets/maintenance` | `ManageAssets` — Manager only | 201 + Location, or 200 on identical retry |
| `GET /api/v1/assets/maintenance/{maintenanceId}` | `ReadNetwork` — all four roles | one event; 404 outside scope |
| `GET /api/v1/assets/maintenance` | `ReadNetwork` | paged history |
| `GET /api/v1/assets/maintenance-due` | `ManageAssets` — Manager only | paged combined cabinet/node calendar |

Manual POST body:

```json
{
  "asset_kind": "cabinet",
  "asset_id": "CAB-001",
  "performed_at": "2026-11-20T03:00:00Z",
  "performed_by": "USR-004",
  "note": "Vệ sinh và kiểm tra đầu nối",
  "client_op_id": "7c828b22-424e-447d-89dd-936b0cf5f0b4"
}
```

`asset_kind` is `cabinet | iot_node | pole` (pole added in Run C3, Mỹ signed 09/12/2026). Every key above is required; UUID must be nonempty. The note is trimmed, nonblank,
maximum 2000 characters. `performed_at` must be finite, no later than server now + 5 minutes, normalized to UTC microseconds;
there is no lower age cutoff. The performer must exist and be assigned to the asset's commune, or be the entering Manager.
A locked/invited account can still be attributed historical work. Audit records the entering Manager separately from the performer.

Unknown/body-owned keys, including `commune_id`, `data_source`, `created_at`, `maintenance_id`, and `work_order_id`, return 400,
even when null. The server snapshots commune/source from the locked asset. Nodes require an active device and retain only
`calibration_rig` or `simulated`; cabinets and poles keep their own source. A cabinet visit does not maintain its nodes implicitly.

An event returns `{maintenance_id, asset_kind, asset_id, commune_id, performed_at, performed_by, performed_by_name,
note, work_order_id, data_source, created_at}`. IDs use `^AMT-[0-9]{6,}$`. Performer name is resolved at read time.
Manual events have `work_order_id: null`. No PATCH/DELETE/correction API is provided.

`client_op_id` is unique across this table. Same key plus the same normalized submitted values returns the original event
without another audit, even after the source changes or a node is deleted. Changed input returns 409 `IDEMPOTENCY_CONFLICT`.
A globally conflicting key outside the caller's scope returns conflict without disclosing its history. Missing/out-of-scope
asset/event IDs return 404 `ASSET_NOT_FOUND`; explicit foreign `commune_id` filters return 403 `COMMUNE_FORBIDDEN`.

History query parameters: `asset_kind`, `asset_id` (requires kind), repeated `commune_id`, CSV `data_source`, `work_order_id`,
`performed_by`, inclusive ISO timestamp `from`/`to`, `sort`, `page`, `page_size`. Reversed bounds and invalid enums/sorts return 400.
Sort is `-performed_at` by default; allowed `performed_at`, `-performed_at`, `created_at`, `-created_at`.
Ties use `created_at, length(maintenance_id), maintenance_id` in the selected direction, so IDs growing beyond six digits remain ordered.

## Pole last maintenance (Run C3)

The root of `GET /api/v1/map/poles/{id}`, each `/api/v1/assets/poles` list row, and `pole` inside inventory detail
return `last_maintained_at`, `last_maintenance_source` (`repair | maintenance | null`), and `last_maintenance_work_order_id`.
This **changes the meaning published by PR #348**: the time is now the later of its qualifying repair completion and
`MAX(performed_at)` of the pole's maintenance history. An older backfill never moves it backwards.
When maintenance wins, the work-order ID is null; when repair wins it identifies that repair. No candidate means all three null.
On equal timestamps repair retains attribution. Repair candidates retain #348's coverage, done/verified/non-null completion,
ordering and caller's work-order visibility rules; manual history uses commune scope and is visible independently of assignee.
Repair work orders are not copied into `asset_maintenance`.
Assets combines the existing materialized `IPoleMaintenanceLookup` result with one grouped history query for all IDs on a page:
two bounded queries (one per source), never one query per pole. WorkOrders source and its repair query are unchanged.

No pole interval or next-due field is added, and poles do not enter the due calendar. `asset_kind=pole` on the due route returns
400 `VALIDATION_FAILED` for `asset_kind`; history accepts it. Bbox GeoJSON and the offline bundle's pole map shape remain unchanged.
The final signed Run B addendum forbids pole/fixture work-order targets. Manual pole history remains supported.

## Calendar and due list

Last maintained time is `MAX(performed_at)`, independent of insertion order. Use its local date in
`WorkOrders:Agenda:TimeZone` (default `Asia/Ho_Chi_Minh`) as the base. For assets without a recorded visit, use
`install_date` as the base and return `last_maintained_at: null`. Add the current interval in calendar months, clamping
month ends. January 31 + one month is February 28/29. Edits to the interval or installation date are reflected at read time.
A missing base date or interval gives `next_maintenance_due: null` and `maintenance_status: unknown`.
Local today is `due`, earlier dates `overdue`, later dates `upcoming`.

The due list, cabinet and node inventory (list and detail), work-order asset list, and default sync bundle
(`maintenance_assets`) use this same calendar.

Due query parameters: `asset_kind` (`cabinet | iot_node` only), `asset_id` (requires kind), repeated `commune_id`, CSV `data_source`, `cabinet_id`
(the cabinet itself and its currently mounted nodes), CSV `status` (default `due,overdue`), inclusive `due_from`/`due_to` dates,
`sort`, `page`, `page_size`. Select `status=unknown` to find missing base dates or intervals. Date bounds exclude unknown dates.
Sort is `next_maintenance_due` by default; also `-next_maintenance_due`, `last_maintained_at`, `-last_maintained_at`.
Nulls sort last in both directions; ties use `asset_created_at, asset_kind, length(asset_id), asset_id`.
Filters/count/sort/page operate on cabinets and active nodes together in SQL. Detached active nodes can have `location: null`;
deleted nodes are omitted from due assets, but their recorded visits remain readable through the retained identity.

Due items: `{asset_kind, asset_id, cabinet_id, commune_id, data_source, location, install_date,
maintenance_interval_months, last_maintained_at, next_maintenance_due, maintenance_status, active_maintenance_work_order_id}`. Location is WGS84 `{lat,lng}` or null.
Both lists return `{page,page_size,total,items}`; defaults 1/50, page size capped at 200.

## Storage, rollback and consumer rollout

`asset_maintenance` belongs to Assets and is `ICommuneScoped`, `IAudited`, `IImmutableRecord`. Typed cabinet/node/pole references use
an XOR CHECK and same-commune Restrict FKs. Node history references `iot_node_identity`, preserving physical deletion behavior.
Pole history adds nullable `pole_id`, a database-only composite `(pole_id, commune_id)` Restrict FK and a commune-leading time index.
It reuses the existing DB-only `ak_pole_photo_target`, keeping `Pole.CommuneId` out of EF keys so the scope guard retains its behavior.
The snapshot does not describe that FK; migration catalog tests guard it.
The optional composite work-order FK is migration-only to keep Run C free of WorkOrders source changes; catalog tests cover it.
EF rejects updates/deletes, including the system write backdoor; a statement trigger rejects SQL UPDATE/DELETE/TRUNCATE.
Manual row and one audit save in the same transaction. Human maintenance events do not acquire algorithm/model versions.

Application rollback can retain the additive schema. After pole events exist, any rollback application serving history must
still understand the `pole` kind; the old C1/C2 reader alone cannot deserialize those rows. C3 Down refuses any pole row/reference before removing its column,
FK and indexes, then restores the two-kind checks. Existing cabinet/node history survives C3 Down/Up. Migration Down refuses when any added register value, maintenance row,
or maintenance audit exists. It neither rewrites nor deletes real history to force rollback. Empty Down drops only the new
table/trigger/sequence/fields/checks and restores the previous audit type CHECK; the shared immutable function remains.

WP5 can add inventory editors and history/due screens; preserve omitted keys when retrying old PUT payloads and keep one UUID
per manual operation. WP6 may read the additive inventory/history fields. Run C itself added no work-order/offline workflow. Run B below adds the approved fifth TaskKind value and asset targets. No claim of client rollout
or PostGIS acceptance is made here; owner verification/export is recorded in `tracking.html` and the Phase 2 result.

The copy tool includes history after users/assets/retained identities/work orders and resynchronizes AMT through its existing
catalog-based sequence logic. Visits by performers outside the selected account set are deliberately omitted, never reassigned
to a seed user; missing cabinet/identity/pole/optional-order parents also exclude a visit. Deleted-node history is retained.

Spreadsheet follow-up, after `feat/ASSET-IMPORT-sync` merges: carry the eight fields through the existing parsers/planners,
headers/templates/examples, validation, preservation semantics and exports, keeping structure vs fitting dates distinct.
Do not advertise unsupported columns or import event history as register upserts. An automatic job creating work orders remains separate work.


## Maintenance work orders — Run B

Mỹ signed D-4 A, D-6, D-7 A, D-8…10, D-13 and the final **cabinet/node only** addendum on 09/12/2026.
AM-B1…10 are SELF-SIGNED pending FW. **BREAKING enum extension:** every consumer must handle the fifth `task_kind=maintenance`.
No capability changes: Manager creates/batches/assigns/edits/reviews/cancels through `ManageWorkOrders`; assigned Field Engineer
starts/completes/uploads evidence through `ExecuteWorkOrders`; four roles read through `ReadWorkOrders`, with normal assignee scope.
No engineer-created work orders, new sync op, automatic maintenance scheduler, or scheduling-suggestion category.

Create through existing `POST /api/v1/work-orders` (or each item of `/batch`):

```json
{
  "task_kind": "maintenance",
  "title": "Maintain cabinet and controller",
  "asset_targets": [
    {"asset_kind": "cabinet", "asset_id": "CAB-001"},
    {"asset_kind": "iot_node", "asset_id": "NODE-001"}
  ],
  "assigned_to": "USR-004",
  "scheduled_date": "2026-12-15",
  "due_date": "2026-12-16",
  "note": "Inspect and clean terminals",
  "materials_note": "Brush and test equipment"
}
```

Require 1..200 distinct kind/ID pairs in one commune, preserving input order. **Only cabinets and IoT nodes**; pole/fixture kinds
or IDs return 400. Each target object contains exactly `asset_kind` and `asset_id`. The server derives commune; a missing,
foreign or deleted target returns 404 `ASSET_NOT_FOUND`; visible targets from different communes return 409 `CROSS_COMMUNE_REFERENCE`.
`commune_id`, `fault_ids`, `segment_id`, `segment_ids`, `pole_ids` are forbidden even null; WO ID/status/cluster/priority are server-owned.
Common title, active eligible assignee, schedule/due validation applies. Targets and kind cannot be patched. Batches remain all-or-nothing,
with `details.index` on errors. One active maintenance WO per cabinet/node; overlap returns 409 `ASSET_ALREADY_IN_MAINTENANCE`.
Cabinet and mounted node are separate assets, so maintaining either does not implicitly maintain the other.

Maintenance is a standalone case: parent/root/segment/cluster/priority null, `case_id=work_order_id`; fault/pole/segment/report arrays empty.
There is no follow-up into or out of maintenance (409). It follows open → assigned → in_progress → done → verified, with the existing
reassignment, cancellation-request, return and cancel rules. Targets stay reserved through done and return. Verify/cancel releases them.

Complete uses the existing route and `{report_note, materials_used?, performed_at?}`. Trimmed report must be 10..2000 characters;
`fault_outcomes` and `pole_locations` are forbidden even null. Timestamp normalization/future tolerance and step ordering are the common
offline rules. At **first done**, server creates one immutable AMT row per target, using the actor as performer, effective completed_at as
performed_at, the report as note, current locked asset commune/source, and server-owned work_order_id. `client_op_id` is null on these logs.
All logs, order changes, one WorkOrder/Completed audit with the log snapshots, notices and sync receipt (when present) save/commit together.
Return and recompletion preserve the original logs, including time, source, note and performer; only the WO report/completion timestamp changes.
A second actual visit requires a new WO. Verify/cancel never erases first-done history. Maintenance never creates/retires/edits fixtures,
changes faults or pole status, starts a feeder repair period, or changes lighting modes/credentials. Lamp replacement remains a Manager asset edit.

Observation photos are optional and attach to individual targets through the existing evidence routes. See [Evidence theo tài sản](#evidence-theo-tài-sản-am-b6ab).

List/detail/agenda add ordered `asset_targets: [{asset_kind,asset_id}]` (`[]` for other kinds). Detail also adds `maintenance_ids[]` in target order,
empty before first done and retained after return/recompletion. `GET /api/v1/work-orders/{id}/assets` uses `ReadWorkOrders` and normal pagination,
ordered by zero-based position. The parent must first pass commune **and assignee** scope. Other kinds return an empty page; maintenance `/poles` is empty.
Items contain `{work_order_id,position,asset_kind,asset_id,commune_id,data_source,cabinet_id,cabinet_name,location,install_date,
maintenance_interval_months,last_maintained_at,next_maintenance_due,maintenance_status,deleted_at}`. Data uses the same local calendar rules above.
Locations are nullable WGS84 `{lat,lng}`. Metadata is current, whereas the completion log retains its source snapshot. A detached node has no location.
After a closed order's node is deleted, identity/xã/deleted_at and last visit remain; current source/cabinet/location/install/interval/due are null,
status unknown. The identity stores none of those current fields; the reader never invents them from an old log.

Both node deletion routes (`DELETE /assets/iot-nodes/{nodeId}` and `DELETE /iot/nodes/{nodeId}`) check unreleased maintenance targets under the shared
node row lock, before any Bridge/MQTT side effects. They return 409 `ASSET_IN_USE` while held, including done or returned work. Existing deletion
rules still apply after release; permanent target/log references point to retained node identity. Cabinet FKs remain Restrict even after release.

Agenda groups maintenance under its commune without a road; navigation uses the first target's current location (null when unavailable).
Notices label it “bảo dưỡng”. Work-order status statistics JSON/CSV include maintenance after GPS when grouping by kind; commune/all filters include it,
segment filters exclude it. Repair timeliness remains repair-only. Maintenance consumes normal engineer-day/week load in dispatch and recurring-survey
selection, but preview explicitly rejects maintenance and suggestions keep their five categories. The due list remains the Manager's manual entry point.

### Evidence theo tài sản (AM-B6a/b)

Mỹ duyệt ngày 12/12/2026. WP5 và WP6 xác nhận ở FW trước khi hợp nhất vào Contract.

`POST /api/v1/work-orders/{id}/evidence` dùng `multipart/form-data`. Với phiếu `maintenance`, gửi:

| Trường | Giá trị |
|---|---|
| `file` | JPEG theo magic bytes, tối đa 16 MiB, toàn request tối đa 17 MiB |
| `kind` | `observation` |
| `captured_at`, `lat`, `lng` | Cùng quy ước evidence hiện hành |
| `asset_kind`, `asset_id` | Cặp bắt buộc, lấy nguyên từ một mục `asset_targets`, ví dụ `cabinet` và `CAB-001` |
| `client_op_id` | UUID tùy chọn, mobile giữ nguyên một UUID và form cho mỗi ảnh khi gửi lại |

`asset_kind` nhận đúng `cabinet` hoặc `iot_node`. ID có tiền tố tương ứng `CAB-` hoặc `NODE-` và ít nhất ba chữ số ASCII, tối đa 32 ký tự cả tiền tố.
Thiếu, rỗng hoặc sai định dạng nhận 400 `VALIDATION_FAILED` với `details.field`. Cùng mã khi phiếu bảo dưỡng gửi `pole_id`
hoặc phiếu loại khác gửi trường tài sản. Cặp đúng định dạng nhưng ngoài mục tiêu của phiếu nhận 404 `ASSET_NOT_FOUND`.
Phản hồi tra cứu chỉ dựa trên danh sách mục tiêu của phiếu. Quyền đọc phiếu, kỹ sư được giao, điều kiện `in_progress` cho ảnh mới,
`400 EVIDENCE_KIND_NOT_ALLOWED`, `409 WORK_ORDER_NOT_IN_PROGRESS`, `413 UPLOAD_TOO_LARGE` và `415 UNSUPPORTED_IMAGE_FORMAT` theo evidence hiện hành.

Upload mới trả 201. Cùng người gửi dùng lại UUID với cùng phiếu, nhãn và cặp tài sản trả 200 cùng ảnh nếu còn quyền, kể cả sau `complete`.
Dùng lại UUID với cặp khác (kể cả UUID của ảnh cũ cấp phiếu) trả 409 `IDEMPOTENCY_CONFLICT`.
Có thể nộp phiếu khi bất kỳ mục tiêu nào chưa có ảnh, kể cả khi phiếu chưa có ảnh nào.

POST 201/200 và GET `/api/v1/work-orders/{id}/evidence` trả `asset_kind`, `asset_id`. Ảnh cấp phiếu đã có và ảnh ngoài luồng bảo dưỡng trả cả hai trường `null`.
GET hỗ trợ `?asset_id=CAB-001`, lọc đúng ID trước khi đếm và phân trang. ID hợp lệ không có ảnh khớp trả trang rỗng.
Web nhóm ảnh theo cặp tài sản, hiển thị riêng ảnh cũ cấp phiếu và dùng lại đường dẫn original/thumbnail trên từng item.

Áp migration `LinkMaintenanceEvidenceToAssetTarget` rồi phát hành BE trước khi mobile gửi hai trường mới. Với ảnh đang chờ gửi từ app cũ,
kỹ sư cần chọn mục tiêu trước. Nếu ảnh đã xuất hiện ở cấp phiếu, giữ bản ghi cũ. Quay lui ứng dụng BE giữ schema bổ sung và tạm dừng luồng
upload mới trên mobile cho tới khi BE hỗ trợ lại. Hiển thị ảnh trong nhật ký tài sản sau verify thuộc lượt riêng.

### Offline use and consumer rollout

Default `GET /api/v1/sync/bundle` adds caller-assigned maintenance WOs in assigned/in_progress and `maintenance_assets[]`, with the exact target item
shape above. It packs **every** target, independent of GET asset page size, within the existing REPEATABLE READ snapshot. No credentials are included.
A maintenance-only bundle can have empty segment_ids, map collections and faults. Named `?segment_id=...` bundles stay segment-only and have empty
maintenance_assets. Android must request the default bundle for asset work and replace both WO and per-WO asset caches: done, reassigned, cancelled or
out-of-scope work disappears on refresh; return reintroduces it.

Push reuses `work_order_start` / `work_order_complete` with one stable UUID per queued step, capability checked on each operation. It invokes the same
lifecycle service and atomic save as HTTP. Retries/twin pushes match both op type and entity, never create duplicate AMT rows, and cannot impersonate
a different op with a spent key. An earlier failed step blocks later steps for that WO while unrelated orders proceed. There is no work_order_create or
manual maintenance-history op. Optional images upload separately **after start and before complete**; they are not binary JSON sync operations.

WP5: update enum/exhaustive switches, maintenance create/batch forms with cabinet/node selection, standalone case actions, target list/detail/agenda,
optional observation evidence, and status-statistic groups. Do not send fault/segment/pole fields in maintenance bodies. WP6: update generated enum/DTOs,
asset navigation, default-bundle cache and queue start/complete UI; no pole position/outcome/after-photo requirements on maintenance. Coordinate consumer
rollout before publishing these orders. Neither client repository nor client rollout was verified in this sandbox.

B migration adds `work_order_asset_target`, typed cabinet/node XOR and position CHECKs, full commune and FK indexes, partial unique active/per-WO
indexes, and two unique AMT WO×target indexes. All target FKs are Restrict and same-commune. Node-target FK is database-only, tested in catalog,
so WorkOrders never references IOT. C's database-only history→WO FK is preserved. Down refuses any maintenance WO, target, or maintenance-kind WO audit
before any drop; it preserves all C schema/history and never relabels maintenance as repair. Rollback application must understand the fifth kind once
stored; retain the additive schema. Copy PLAN includes the link after its parents and uses retained identity for deleted-node targets.
