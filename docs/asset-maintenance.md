# Asset register and maintenance history — Run C

Mỹ approved the Phase 1 recommendations on 09/12/2026. API additions below are **SELF-SIGNED**, provisional until FW;
see [ASSET-MAINTENANCE drift](contract-drift.md#asset-maintenance--sổ-tài-sản-và-lịch-sử-bảo-trì-c-09122026).
The Contract version is unchanged. Deploy migration `20261209132943_AddAssetRegisterAndMaintenanceHistory` and the additive `20261209143231_AddPoleAssetMaintenance` before this application.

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
Cabinet detail still nests its row under `cabinet`, and pole detail under `pole`. Node detail remains a direct row.
Pole `install_date` describes the structure. `active_fixture.install_date` and the map's existing `install_date` still describe
the fitting. These fields are inventory-only: `/iot/nodes`, map and offline bundle shapes do not gain them.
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
400 `VALIDATION_FAILED` for `asset_kind`; history accepts it. Bbox GeoJSON and offline bundle shapes remain unchanged.
A future maintenance work order might target poles in Run B; it is not implemented here.

## Calendar and due list

Last maintained time is `MAX(performed_at)`, independent of insertion order. Convert it to the existing
`WorkOrders:Agenda:TimeZone` (default `Asia/Ho_Chi_Minh`), take its local date, then add the current interval in calendar months,
clamping month ends. January 31 + one month is February 28/29. Interval edits recompute the date at read time.
Missing last visit or interval gives null next date and `unknown`; installation is never used as a substitute.
Local today is `due`, earlier dates `overdue`, later dates `upcoming`.

Due query parameters: `asset_kind` (`cabinet | iot_node` only), `asset_id` (requires kind), repeated `commune_id`, CSV `data_source`, `cabinet_id`
(the cabinet itself and its currently mounted nodes), CSV `status` (default `due,overdue`), inclusive `due_from`/`due_to` dates,
`sort`, `page`, `page_size`. Select `status=unknown` to find missing history/interval. Date bounds exclude unknown dates.
Sort is `next_maintenance_due` by default; also `-next_maintenance_due`, `last_maintained_at`, `-last_maintained_at`.
Nulls sort last in both directions; ties use `asset_created_at, asset_kind, length(asset_id), asset_id`.
Filters/count/sort/page operate on cabinets and active nodes together in SQL. Detached active nodes can have `location: null`;
deleted nodes are omitted from due assets, but their recorded visits remain readable through the retained identity.

Due items: `{asset_kind, asset_id, cabinet_id, commune_id, data_source, location, install_date,
maintenance_interval_months, last_maintained_at, next_maintenance_due, maintenance_status}`. Location is WGS84 `{lat,lng}` or null.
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
per manual operation. WP6 may read the additive inventory/history fields. Run C adds no offline write operation, maintenance
work-order kind, target, evidence or lifecycle behavior; existing `TaskKind` keeps its four values. No claim of client rollout
or PostGIS acceptance is made here; owner verification/export is recorded in `tracking.html` and the Phase 2 result.

The copy tool includes history after users/assets/retained identities/work orders and resynchronizes AMT through its existing
catalog-based sequence logic. Visits by performers outside the selected account set are deliberately omitted, never reassigned
to a seed user; missing cabinet/identity/pole/optional-order parents also exclude a visit. Deleted-node history is retained.

Spreadsheet follow-up, after `feat/ASSET-IMPORT-sync` merges: carry the eight fields through the existing parsers/planners,
headers/templates/examples, validation, preservation semantics and exports, keeping structure vs fitting dates distinct.
Do not advertise unsupported columns or import event history as register upserts. An automatic job creating work orders remains separate work.
