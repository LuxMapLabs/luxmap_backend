# ASSET-MAINTENANCE — Phase 1 survey and proposed specification

Date: 09/12/2026. Agent: Codex. Survey baseline: `feat/ASSET-MAINTENANCE`, HEAD `0f3abaf`.

**Phase 1 only. Nothing below authorizes implementation.** Names, shapes, constraints and ports marked proposed are a concrete recommendation for Mỹ to review; unresolved choices are collected as D-items in §9. This file is the only write of this run. No staging, commit, migration generation, Docker, DB, build or test execution. The task file was already untracked on entry and was not edited. No tracking/dashboard or Contract/drift update in this phase, as explicitly required by `.ai/tasks/ASSET-MAINTENANCE.md:38` and `:70`.

## 0. Scope, sources and observed baseline

The fixed decisions are C first, then B; eight nullable register fields; a cabinet/node append-only maintenance log; manual history entered only by Manager; a new `maintenance` WO kind; log insertion at **done**, in the completion transaction; per-asset provenance; no due-generation job or spreadsheet changes (`.ai/tasks/ASSET-MAINTENANCE.md:17–36`). Pole last-maintenance derivation on the other branch is excluded (`:15`). Registration supports Manager maintenance history and engineers working assigned tasks (`docs/registration/FA26SE222_v1.3.md:45–48`).

Read: `CLAUDE.md`/the `AGENTS.md` symlink, `.ai/README.md`, `.ai/context/{sources,commands}.md`, README, ticket, ERD, the six required trap files, recent/relevant drift entries, and the relevant Assets CRUD/entities/configuration, IOT entities/registry/deletion, WorkOrders, Sync, policy, persistence and statistics paths cited below. The code is the baseline surveyed, not a claim about production DB contents. ERD is a target rather than live schema (`docs/database/erd.md:7–9`); no live catalog was inspected.

Observed terminal evidence (read-only):

```text
$ git branch --show-current
feat/ASSET-MAINTENANCE
$ git rev-parse --short HEAD
0f3abaf
$ ls -l AGENTS.md CLAUDE.md
AGENTS.md -> CLAUDE.md
$ git status --short
?? .ai/tasks/ASSET-MAINTENANCE.md
$ git diff --stat
[no output]
```

Source/spec inspection, produced by a Python command reading the consolidated JSON, counting literal `task_kind` in the Contract, and searching `src/**/*.cs` for the proposed table names:

```text
HEAD: 0f3abaf
TaskKind: inspection,repair,survey,pole_gps_update
Contract literal task_kind occurrences: 0
Existing maintenance tables in source:
asset_maintenance False
work_order_asset_target False
Status:
?? .ai/tasks/ASSET-MAINTENANCE.md
```

This does **not** prove a live DB lacks either table. Exact existing enum declaration: `src/LuxMap.Modules.WorkOrders/Entities/WorkOrder.cs:13`; OpenAPI enum: `docs/openapi/luxmap-v1.5.json:34422–34430`. The Contract's old §1 enum location is now **§3.1**, and it does **not** list `task_kind` (`docs/api-contract-v1.1.md:49–51`, `:292–310`). Its omission does not make the published OpenAPI enum safe to extend without consumer coordination.

## 1. Proposed schema, constraints and migrations

### 1.1 C — register fields

All existing rows receive NULL, with no inferred dates, units, capacity or interval. No new NOT NULL/default/backfill. Exact additions from the ticket:

| Table | Column | PostgreSQL / CLR type | Nullable | Proposed named CHECK |
|---|---|---|---|---|
| `electrical_cabinet` | `install_date` | `date` / `DateOnly?` | yes | none beyond date type |
| `electrical_cabinet` | `managing_unit` | `text` / `string?` | yes | `ck_cabinet_managing_unit`: NULL or trimmed length 1..256, D-12 |
| `electrical_cabinet` | `rated_capacity_kva` | `double precision` / `double?` | yes | `ck_cabinet_rated_capacity`: NULL or finite and > 0 |
| `electrical_cabinet` | `maintenance_interval_months` | `integer` / `int?` | yes | `ck_cabinet_maintenance_interval`: NULL or 1..120 |
| `iot_node` | `install_date` | `date` / `DateOnly?` | yes | none beyond date type |
| `iot_node` | `maintenance_interval_months` | `integer` / `int?` | yes | `ck_iot_node_maintenance_interval`: NULL or 1..120 |
| `pole` | `install_date` | `date` / `DateOnly?` | yes | none beyond date type |
| `pole` | `managing_unit` | `text` / `string?` | yes | `ck_pole_managing_unit`: NULL or trimmed length 1..256, D-12 |

Capacity SQL must be explicit:

```sql
CHECK (rated_capacity_kva IS NULL OR
       (rated_capacity_kva > 0
        AND rated_capacity_kva <> 'NaN'::float8
        AND rated_capacity_kva <> 'Infinity'::float8
        AND rated_capacity_kva <> '-Infinity'::float8))
CHECK (maintenance_interval_months IS NULL OR
       maintenance_interval_months BETWEEN 1 AND 120)
```

Use service validation plus JSON finite-double handling; annotations alone do not cover other callers. PostgreSQL's NaN comparison behavior and nullable CHECK pitfalls are documented in `docs/agents/traps/migrations.md:69–111`. Do not add a date CHECK based on `now()`; future install-date policy is D-12.

Existing owners/interfaces remain: cabinet and pole are Assets `ICommuneScoped`/`IUpdateStamped`, node is IOT `ICommuneScoped` (`src/LuxMap.Modules.Assets/Entities/ElectricalCabinet.cs:24–49`, `Entities/Pole.cs:29`, `:109–124`; `src/LuxMap.Modules.IOT/Entities/IotNode.cs:28–77`). Use existing `HasCommuneScope`/`HasCommuneReference`, and `AssetStamp.Touch` for register edits. Do not put `IAudited` on the node: heartbeats update it frequently (`docs/agents/traps/iot-lighting.md:125–133`). Do not put `IAudited` on pole/cabinet merely to audit maintenance rows (`docs/agents/traps/assets.md:537–547`). Cabinet feeder count is a scoped query/`feeder_ids.Count`, never a new DB column (`src/LuxMap.Modules.Assets/Crud/AssetCrudService.cs:1421–1429`).

### 1.2 C — `asset_maintenance` (proposed physical shape; D-1, D-2, D-4, D-7, D-10, D-11)

Recommend Assets ownership. Avoid an unconstrained polymorphic `(kind, id)` FK: store two nullable typed references plus an XOR, and expose `asset_kind`/`asset_id` on the wire. This follows real same-commune composite FKs and cross-module configuration rather than pretending a text ID can reference either of two tables (`src/LuxMap.Modules.IOT/Configurations/FaultOriginNodeConfiguration.cs:8–27`; `src/LuxMap.Modules.WorkOrders/Configurations/WorkOrderConfigurations.cs:79–90`).

| Column | Exact proposed type/nullability | Meaning |
|---|---|---|
| `maintenance_id` | `text NOT NULL` PK | DB `luxmap_format_id('AMT', nextval('asset_maintenance_id_seq'), 6)`; proposed `PrefixedIds.AssetMaintenance`, D-1 |
| `asset_kind` | `text NOT NULL` | proposed wire/storage enum `cabinet | iot_node` |
| `cabinet_id` | `text NULL` | cabinet reference, present only for cabinet kind |
| `node_id` | `text NULL` | retained node identity reference, present only for node kind |
| `commune_id` | `text NOT NULL` | server-derived from asset; never accepted from body |
| `performed_at` | `timestamp with time zone NOT NULL` | actual time, UTC/microseconds, D-2 |
| `performed_by` | `text NOT NULL` | `app_user.user_id`; worker, distinct from Manager entering old history |
| `note` | `text NOT NULL` | trimmed 1..2000 characters proposed; automatic rows copy completion report |
| `work_order_id` | `text NULL` | optional same-commune existing WO; manual-link policy D-11 |
| `data_source` | `text NOT NULL` | immutable snapshot from the asset at recording/completion |
| `client_op_id` | `uuid NULL` | mandatory for manual POST, NULL for automatic WO rows, D-11 |
| `created_at` | `timestamp with time zone NOT NULL DEFAULT now()` | server recording time, not the time maintenance happened |

`AssetMaintenance : ICommuneScoped, IAudited, IImmutableRecord`; `HasCommuneScope()` and `HasCommuneReference(x => x.CommuneId)`. There is no assignee filter on global asset history. That history conveys that work occurred; access to the linked WO/detail/evidence still goes through the WO's own filter. Audit records the entering actor, so no extra `recorded_by` column is required. Performer lookup and historical attribution need D-4.

Exact proposed CHECKs:

```sql
CONSTRAINT ck_asset_maintenance_kind CHECK (asset_kind IN ('cabinet','iot_node')),
CONSTRAINT ck_asset_maintenance_target CHECK (
  (asset_kind = 'cabinet' AND cabinet_id IS NOT NULL AND node_id IS NULL) OR
  (asset_kind = 'iot_node' AND node_id IS NOT NULL AND cabinet_id IS NULL)),
CONSTRAINT ck_asset_maintenance_note CHECK
  (char_length(btrim(note)) BETWEEN 1 AND 2000),
CONSTRAINT ck_asset_maintenance_data_source CHECK
  (data_source IN ('field','public_imagery','calibration_rig','simulated')),
CONSTRAINT ck_asset_maintenance_node_source CHECK
  (asset_kind <> 'iot_node' OR data_source IN ('calibration_rig','simulated')),
CONSTRAINT ck_asset_maintenance_time CHECK (performed_at <= created_at + interval '5 minutes')
```

Last CHECK/tolerance is proposed (D-12), matching the existing offline clock approach, not an assertion the ticket chose five minutes. Check finite timestamptz values in the service and, if needed for direct SQL protection, with `isfinite(performed_at)`/`isfinite(created_at)` in the same time CHECK. All fields needed by each XOR branch are explicitly non-null: a SQL CHECK accepts UNKNOWN (`docs/agents/traps/migrations.md:105–111`). No persisted `last_maintained_at`, `next_maintenance_due`, `overdue`, or `feeder_count`.

All FKs **Restrict**, no new cascade:

- `(cabinet_id, commune_id)` → `electrical_cabinet(cabinet_id, commune_id)`, existing alternate key (`src/LuxMap.Modules.Assets/Configurations/AssetConfigurations.cs:159–185`).
- `(node_id, commune_id)` → **`iot_node_identity(node_id, commune_id)`**, configured by IOT; do not pin permanent history to the deletable active `iot_node`. Identity and historical FK precedent: `src/LuxMap.Modules.IOT/Entities/IotNodeIdentity.cs:8–29`, `Configurations/FaultOriginNodeConfiguration.cs:23–27`. Its existing commune cascade is unchanged; this new history's direct commune Restrict FK prevents deleting a commune that has maintenance history.
- `commune_id` → `administrative_unit(commune_id)` via `HasCommuneReference`.
- `performed_by` → `app_user(user_id)`.
- `(work_order_id, commune_id)` → `work_order(work_order_id, commune_id)`; existing WO alternate key (`src/LuxMap.Modules.WorkOrders/Configurations/WorkOrderConfigurations.cs:35–36`). Nullable component uses MATCH SIMPLE, not MATCH FULL (`docs/agents/traps/assets.md:221–229`). WorkOrders configures this extension of the Assets entity, so Assets does not reference WorkOrders.

Proposed indexes (give exact `HasDatabaseName`; explicit full FK indexes beside partial ones):

| Name | Columns / predicate |
|---|---|
| `ix_asset_maintenance_commune_id` | `(commune_id)`; explicitly `HasIndex("CommuneId")` |
| `ix_asset_maintenance_cabinet_time` | `(cabinet_id, commune_id, performed_at DESC, maintenance_id)` |
| `ix_asset_maintenance_node_time` | `(node_id, commune_id, performed_at DESC, maintenance_id)` |
| `ix_asset_maintenance_commune_time` | `(commune_id, performed_at DESC, maintenance_id)` |
| `ix_asset_maintenance_performed_by` | `(performed_by)` |
| `ix_asset_maintenance_work_order` | `(work_order_id, commune_id)` |
| `ux_asset_maintenance_client_op` | UNIQUE `(client_op_id) WHERE client_op_id IS NOT NULL` |
| B adds `ux_asset_maintenance_wo_cabinet` | UNIQUE `(work_order_id, cabinet_id) WHERE work_order_id IS NOT NULL AND cabinet_id IS NOT NULL` |
| B adds `ux_asset_maintenance_wo_node` | UNIQUE `(work_order_id, node_id) WHERE work_order_id IS NOT NULL AND node_id IS NOT NULL` |

Last two implement the **recommended once-per-WO/target** policy, which cannot be implemented until D-7 is signed. They do not prevent two distinct manual visits to the same asset. Use `created_at, length(maintenance_id), maintenance_id` for API ties, never index order on text ID as a correctness rule; these indexes support asset/time filtering but may need a small final sort. No speculative materialized due-date index: due is derived. The full commune index rule is explicit in `docs/agents/traps/migrations.md:18–39`.

Append-only enforcement has **two layers**:

1. `IImmutableRecord` lets `LuxMapDbContext.EnforceImmutableRecords` reject EF Modified/Deleted, sync and async, including the system-write backdoor (`src/LuxMap.Persistence/LuxMapDbContext.cs:79–108`).
2. Migration installs `asset_maintenance_immutable BEFORE UPDATE OR DELETE OR TRUNCATE ... FOR EACH STATEMENT EXECUTE FUNCTION luxmap_reject_processing_mutation()`, matching `src/LuxMap.Persistence/Migrations/20261002095348_AddSurveyProcessing.cs:301–317`. It returns SQLSTATE 55000 except the existing **test-only** `SET LOCAL luxmap.audit_purge` path. This is protection against application mistakes, not tamper-proof storage against SQL superusers (`docs/agents/traps/faults-workorders.md:81–101`).

Manual POST: one maintenance row + one new `audit_event`, proposed `AuditEntityType.AssetMaintenance` / existing `AuditAction.Created`, same SaveChanges/transaction. Preallocate the AMT ID before audit as WO does (`src/LuxMap.Modules.WorkOrders/WorkOrderService.cs:276–297`). Multi-target completion: stage N `IAudited` log rows + WO changes + **one** `WorkOrder/Completed` audit containing every inserted record's ID, asset, performer, time and source. Never N additional audits in that save: the guard counts one event across all changed `IAudited` entities (`src/LuxMap.Persistence/Audit/AuditWriteGuard.cs:16–21`). Register fields continue existing stamp behavior, not a new global auditing policy.

No model/artifact/firmware FK is proposed for this human maintenance event. It is neither an automatic detection nor a measured algorithm result. Existing immutable firmware history is separate (`src/LuxMap.Modules.IOT/Entities/IotNode.cs:80–96`); the automatic-result rule is `CLAUDE.md:314–318`. Do not invent model versions to make a maintenance log look like CV output.

### 1.3 B — WO and its asset targets (D-1, D-6, D-8, D-10)

Append `Maintenance` to `TaskKind`, preserving the four wire values. Expand the generated `ck_work_order_task_kind` enum CHECK via the existing `HasContractEnum` mapping (`src/LuxMap.Modules.WorkOrders/Configurations/WorkOrderConfigurations.cs:41`). Add:

```sql
CONSTRAINT ck_work_order_maintenance_target CHECK
 (task_kind <> 'maintenance' OR
  (segment_id IS NULL AND cluster_id IS NULL
   AND parent_work_order_id IS NULL AND root_work_order_id IS NULL))
```

Recommend a separate WorkOrders-owned `work_order_asset_target` analogous to the ordered pole targets (`src/LuxMap.Modules.WorkOrders/Entities/WorkOrder.cs:94–123`; `Configurations/WorkOrderConfigurations.cs:110–148`):

| Column | Type |
|---|---|
| `work_order_id` | `text NOT NULL` |
| `position` | `integer NOT NULL`, zero-based request order |
| `commune_id` | `text NOT NULL`, from asset and same as WO |
| `asset_kind` | `text NOT NULL`, `cabinet | iot_node` |
| `cabinet_id` | `text NULL` |
| `node_id` | `text NULL` |
| `released_at` | `timestamp with time zone NULL`; set on verify/cancel, not done/return |

PK `(work_order_id, position)`; `ck_wo_asset_target_position (position >= 0)`, `ck_wo_asset_target_kind`, `ck_wo_asset_target_reference` with the same typed XOR above. Entity implements `ICommuneScoped, IAudited`, **not** `IImmutableRecord` because release changes. `HasCommuneScope`, `HasCommuneReference`, explicit full commune index. Restrict composite FKs to WO, cabinet, node identity. The node FK can be **DB-only raw SQL** in this migration to avoid referencing IOT from WorkOrders or WorkOrders from IOT just for this type; catalog tests must guard it, matching the documented DB-only constraint pattern (`docs/agents/traps/assets.md:361–373`). This is a proposed tradeoff, D-1.

Proposed indexes:

- `ix_wo_asset_target_commune_id (commune_id)` explicitly mapped.
- `ix_wo_asset_target_work_order_commune (work_order_id, commune_id)`.
- `ix_wo_asset_target_cabinet_commune (cabinet_id, commune_id)` and `ix_wo_asset_target_node_commune (node_id, commune_id)` for FK/history lookups.
- `ux_wo_asset_target_order_cabinet` UNIQUE `(work_order_id, cabinet_id) WHERE cabinet_id IS NOT NULL` and analogous `ux_wo_asset_target_order_node`.
- Recommended D-8 backstop: `ux_wo_asset_target_cabinet_active` UNIQUE `(cabinet_id) WHERE cabinet_id IS NOT NULL AND released_at IS NULL`, and analogous `ux_wo_asset_target_node_active`.

A cabinet and one of its nodes are distinct assets and may both be targets. Completing a cabinet does not implicitly maintain all its nodes, nor vice versa. No pole/fixture targets. One WO targets one commune, but may contain targets with different `data_source`; each log retains its asset's source (D-6). Do not add `data_source = field` to WO or derive a node's source from its cabinet: node CHECK is stricter than the cabinet's (`src/LuxMap.Modules.IOT/Configurations/IotConfigurations.cs:15–21`; `docs/agents/traps/assets.md:378–380`).

Cross-row rules (maintenance-only target table, >=1 target, no fault/segment/pole links) require service validation; a row CHECK cannot count child rows or inspect another table. Recommend also explicit tests of every writer, rather than introducing cross-table triggers without a decision. The composite FKs enforce asset/WO commune matching even on direct SQL writes.

### 1.4 Migration and copy plan

Proposed migrations, generated **only in Phase 2 after D-items/schema approval** (`.ai/context/sources.md`, prohibitions; `docs/agents/traps/migrations.md:5–16`):

1. **`AddAssetRegisterAndMaintenanceHistory` (C):** add the eight nullable columns/checks; create AMT sequence/table/indexes/FKs/immutable trigger; widen audit entity enum CHECK for `asset_maintenance`. WorkOrders' extension configuration contributes the optional WO FK; IOT contributes the node-history FK. No change to task kinds or WO behavior. `Down`: first refuse if maintenance rows or `asset_maintenance` audits exist, or any added register value is non-NULL; otherwise drop own trigger, table, sequence, new register CHECKs/columns, restore previous audit CHECK. Do not drop the shared immutable function. This is structurally symmetric when empty and safely refuses destructive rollback with real history.
2. **`AddMaintenanceWorkOrders` (B):** widen task-kind CHECK, add maintenance WO CHECK, target table/FKs/indexes and automatic-log unique indexes. `Down`: refuse if any maintenance WO, target, or maintenance-kind WO audit exists; then drop own target table/indexes and maintenance CHECK, remove B-only unique log indexes, restore the four-value CHECK. Keep all C schema. If D-7 chooses per-completion generations instead, this migration also needs its decided generation column/index and symmetric guarded removal; do not silently change this proposal.

Read Up/Down before apply; no stray index drops, physical xmin column, or unrelated alterations. App rollback should keep additive schema; after B data exists the old app must not process maintenance rows. Down must not relabel maintenance as repair or delete append-only audit to pass the guard (`docs/agents/traps/migrations.md:113–130`).

`scripts/copy_dev_to_supabase.py:87–134` already orders users/assets/identities before work orders, and `:374–376` refuses unplanned tables. Add C `("asset_maintenance", <IN_COMMUNES plus performer/asset/optional-WO closure>, "created_at, length(maintenance_id), maintenance_id")` **after** work_order and before any later dependents. Add B `("work_order_asset_target", <IN_COMMUNES plus parent/asset closure>, "work_order_id, position")` after WO and assets/identities. Make AMT sequence resynchronization follow existing prefixed-sequence handling. New register columns ride the existing table copy automatically. Copy deleted-node maintenance through `iot_node_identity`, not through an inner join to active nodes. The script copies selected accounts only (`:88–95`): maintainers must explicitly choose whether to copy a missing performer or omit that row with an explained filter; never rewrite `performed_by` to a seed account. Include this in the Phase 2 copy tests/review.

## 2. Module boundaries and ports (proposed, D-1)

Existing direction is IOT → Assets and WorkOrders → Faults/Identity/Notifications, with Assets already reachable by WorkOrders through the graph; WorkOrders source already uses Assets CRUD/entities (`src/LuxMap.Modules.{IOT,Assets,WorkOrders,Sync}/LuxMap.Modules.*.csproj`; `src/LuxMap.Modules.WorkOrders/WorkOrderService.cs:3–9`). Assets cannot see IOT; `ICabinetDeviceLookup` is deliberately narrow (`src/LuxMap.Modules.Assets/ICabinetDeviceLookup.cs:6–30`). Sync sits above business modules and delegates (`docs/agents/traps/faults-workorders.md:227–254`).

Recommended division:

| Responsibility | Owner / proposed seam |
|---|---|
| Register fields | Assets: pole/cabinet; IOT: node; existing CRUD/registry services |
| Maintenance entity, manual history, due calculation and list | Assets; C works without the new WO kind |
| Node asset metadata/source/current availability | New Assets-declared **`IMaintenanceNodeLookup`**, implemented/registered in IOT; never SQL-query IOT tables from Assets |
| Completing maintenance WOs | WorkOrders validates lifecycle/ownership/targets, then calls Assets maintenance staging service using the **same caller DbContext**; service stages records, never saves/commits/audits independently |
| History→node FK | IOT adds `IEntityTypeConfiguration<AssetMaintenance>`, same precedent as fault origin node |
| History→WO FK | WorkOrders adds `IEntityTypeConfiguration<AssetMaintenance>`; Assets carries the scalar string only |
| WO node targets | WorkOrders scalar node IDs + approved DB-only node-identity composite FK; metadata/locking via the Assets-declared node lookup |
| Active maintenance references during node deletion | New Assets-declared **`IActiveAssetMaintenanceLookup`**, implemented by WorkOrders; node delete/maintenance creation use the same node lock, then recheck active targets; IOT never references WorkOrders |
| Offline pack/push | Sync calls the same WorkOrders/Assets readers/writers; no new business mutation path |

`IMaintenanceNodeLookup` needs (proposed contract, not an existing API): a composable scalar query over node ID/commune/source/install/interval/cabinet/location/deleted state for due pagination; batch reads by ID; and scoped lock-and-reread for current nodes, accepting the caller's DbContext. Both sides of the due UNION must use the **same EF context/provider**, with translatable scalar projections and all filtering/counting before pagination. A port that returns a page from IOT and then merges it with a cabinet page is incorrect. Alternative: a separate Maintenance module above Assets/IOT/WorkOrders; that needs new project/wiring and reverse lookup ports for read enrichment, so is larger. Mỹ must choose (D-1).

Do not extend `ICabinetDeviceLookup.DevicesAsync` into a secret-bearing node registry response. No credentials/hashes/Bridge secrets enter maintenance DTOs or snapshots (`src/LuxMap.Modules.IOT/Registry/IotNodeContracts.cs:11–46`). Avoid injecting a request-bound context into jobs/singletons; these operations use the context passed by their caller, as the Notifier/lookup guidance requires (`docs/agents/traps/faults-workorders.md:203–207`).

## 3. Proposed endpoints and wire shapes

All new JSON is snake_case; prefixed display IDs opaque; timestamps UTC `Z`, dates `YYYY-MM-DD`; paged responses `{page,page_size,total,items}` with default 1/50 and max 200; errors use the existing envelope/correlation headers (`docs/api-contract-v1.1.md:55–71`, `:122–135`). Invalid enum/integer enum input is 400; use `WireEnum` on query strings. Request DTO additions/new requests should follow `sealed class` + `init`, with presence-aware update readers; do not perpetuate historical record/request validation traps (`CLAUDE.md:280–284`). All endpoint names below are proposals.

### 3.1 C — extend existing reads/writes (D-3, D-5, D-12)

| Existing surface | Proposed additive fields |
|---|---|
| `GET /assets/cabinets` items; `GET /assets/cabinets/{id}` under `cabinet` | `install_date`, `managing_unit`, `rated_capacity_kva`, `maintenance_interval_months`, `last_maintained_at`, `next_maintenance_due`, `maintenance_status`, `feeder_count` |
| `GET /assets/iot-nodes` items; `GET /assets/iot-nodes/{id}` | `install_date`, `maintenance_interval_months`, `last_maintained_at`, `next_maintenance_due`, `maintenance_status` |
| `GET /assets/poles` items; `GET /assets/poles/{id}` under `pole` | pole-structure `install_date`, `managing_unit`; **no** new pole maintenance log/last-maintenance calculation |

Current wrapper/projection anchors: `src/LuxMap.Modules.Assets/Crud/AssetContracts.cs:614–681`, `:757–769`, `:923–977`; `AssetCrudService.cs:107–119`, `:219–238`, `:1304–1332`, `:1410–1434`; `src/LuxMap.Modules.IOT/Registry/IotNodeRegistryService.cs:42–62`, `Registry/IotNodeContracts.cs:19–46`.

Recommend inventory surfaces only. **Do not reinterpret** existing `/map/poles.properties.install_date`: it is the active fixture's date, not the pole structure's (`src/LuxMap.Modules.Map/Features/MapProperties.cs:48–64`; `Features/MapQueryService.cs:139`, `:182`). Existing `active_fixture.install_date` also keeps its meaning. Adding structural fields to map/detail/sync pole properties would be a separate explicitly named extension, D-5, not automatic propagation. No new field is needed on map cabinets/nodes merely to edit a register; the new maintenance-target reader supplies navigation metadata.

POST/PUT additions:

- Cabinets: the four register fields on existing create/update requests; pole: two fields; node: two fields. POST missing/null → NULL. Full existing required fields stay required. `commune_id` remains server-owned on updates, and derived for node creation.
- **Recommended explicit exception for new nullable PUT fields:** absent → keep existing; explicit null → clear; supplied value → validate/replace. Parse all supplied fields before assigning tracked values. Use presence-aware `JsonElement`/optional input helper, adding accurate schema filtering, not plain `DateOnly?`/`double?` that cannot distinguish absence. This is D-3, not a silent change to the existing full-replacement rule. Existing `feeder_id` omission still clears it, while pole note and feeder cabinet already have deliberate keep-on-absence exceptions (`docs/agents/traps/assets.md:27–37`, `:295–305`, `:374–375`).
- Normalize `managing_unit` by trim, blank→NULL (proposed 256-character limit); it is an informational name, **not** a FK, role grant, or ownership/commune transfer. Capacity finite >0; interval integer 1..120. Unchanged inputs must not touch stamps (`docs/agents/traps/assets.md:309–323`). Do not add install-before-fixture or install-before-maintenance constraints that would block correcting old register data without approval.

There are **two node API surfaces**. C register editing is proposed on `/assets/iot-nodes` (Manager/ManageAssets), not by granting Manager the Admin `ManageSettings` endpoints. Bridge `POST /iot/nodes` creates active `iot_node` through its registration flow; absent C fields naturally remain NULL. Prefer returning/enriching register data from the asset inventory only, and editing it there after Bridge registration, D-5. Document this for WP5; do not silently accept new keys on `/iot/nodes` and discard them. Source/detail GET `/iot/nodes/{id}` concerns Bridge source configuration rather than the asset registry (`src/LuxMap.Modules.IOT/IotDiagnosticsController.cs:285–362`; `docs/contract-drift.md:3440–3445`).

### 3.2 C — manual log/history/due

Proposed routes:

| Route | Capability | Result |
|---|---|---|
| `POST /assets/maintenance` | `ManageAssets` (Manager) | 201 + `Location: /api/v1/assets/maintenance/{maintenance_id}` + log item; identical retry 200 |
| `GET /assets/maintenance/{maintenance_id}` | `ReadNetwork` | one log item, 404 outside scope |
| `GET /assets/maintenance` | `ReadNetwork` | paged history; filters below |
| `GET /assets/maintenance-due` | `ManageAssets` (Manager) | paged per-asset due state; no automatic generation |

Manual request (illustrative values, not test output):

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

Proposed returned log item: `{maintenance_id, asset_kind, asset_id, commune_id, performed_at, performed_by, performed_by_name, note, work_order_id, data_source, created_at}`. Names are resolved at read time; missing/forbidden linked WO does not grant access to its detail. No client-owned commune/source/created time/display ID. Proposed manual `work_order_id` policy is **server-owned/absent** pending D-11; the nullable column is still useful in C and used by B. If Mỹ permits backfilled WO links, explicitly require a visible same-commune WO and define deduplication with B before accepting the field.

Look up the asset through its scope, acquire its lock, reread source and commune, validate performer, stage one row/audit and save once. A node requires an active node when entering new history; historical GET can resolve its retained identity after deletion (D-10). Node log source copies `calibration_rig` or `simulated`; cabinet source copies the cabinet's source even if it carries a node. Register/source changes later never rewrite history. Explicit foreign commune filters → 403 `COMMUNE_FORBIDDEN`; guessed foreign asset/history ID → 404 `ASSET_NOT_FOUND`; invalid field/kind/date/performer → 400. No PATCH/DELETE history endpoint.

Manual idempotency proposal: `client_op_id` required nonempty UUID, globally unique within this table. Same key + same normalized submitted values/asset returns original without audit; changed input returns 409 `IDEMPOTENCY_CONFLICT`. Check existing operation before recomputing the current asset source on a replay. A conflicting key now outside scope yields conflict without leaking that row. Catch 23505 on the named index, rollback then scoped reread. This follows the existing replay/rollback pattern (`docs/agents/traps/assets.md:545–547`; `src/LuxMap.Modules.Sync/SyncPushService.cs:133–145`), not a claim the new endpoint already exists.

History filters: optional `asset_kind`, `asset_id` (kind required with ID), repeated `commune_id`, CSV `data_source`, `work_order_id`, `performed_by`, ISO `from`/`to` inclusive on `performed_at`. Reject reversed bounds/unknown enum. Default `-performed_at`; optional `performed_at`, `-performed_at`, `created_at`, `-created_at`. Tie by `created_at, length(maintenance_id), maintenance_id` in the requested direction. Compute total after **all** filters, then page.

Read-time rule (D-2): `last_maintained_at = MAX(performed_at)` over that asset's recorded events, irrespective of insertion order; backfilled older visits cannot move it backward. `next_maintenance_due` proposed as **date**, by converting last time to the existing agenda timezone, taking local date, then adding calendar months (month-end clamped). NULL if no last event or interval NULL; installation is **not** a substitute for an unknown maintenance event. `maintenance_status = unknown | upcoming | due | overdue`: unknown if next NULL; due if date equals local today; overdue if less; upcoming if greater. This is a new proposed enum, D-2, not an extension of any existing status enum. Use the same configured timezone as the existing warranty/agenda calendar, without a new config key (`docs/agents/traps/assets.md:327–332`).

Due query: `asset_kind`, `asset_id` with kind, repeated `commune_id`, CSV `data_source`, optional `cabinet_id` (cabinet itself and/or its mounted nodes, constrained further by kind), CSV `status` (default `due,overdue`; explicitly `unknown` to see missing baselines), `due_from`/`due_to` inclusive date bounds, `page`, `page_size`, `sort`. Unknown-date rows cannot match date bounds. `sort = next_maintenance_due` by default, optional negative/date or ±`last_maintained_at`; NULL last in both directions, then `asset_created_at, asset_kind, length(asset_id), asset_id`. Return items `{asset_kind, asset_id, cabinet_id, commune_id, data_source, location, install_date, maintenance_interval_months, last_maintained_at, next_maintenance_due, maintenance_status}`. Count/filters/sort/page must operate on the **combined** cabinet/node relation in SQL; names/enrichment can follow for that page. Deleted identities are history-only and do not appear as due assets. No summing field and testbed results into an unlabeled maintenance KPI.

### 3.3 B — creation, targets, evidence, complete

Proposed extension to `POST /work-orders` and batch, **Manager**, existing `ManageWorkOrders`:

```json
{
  "task_kind": "maintenance",
  "title": "Bảo trì tủ và bộ điều khiển testbed",
  "asset_targets": [
    {"asset_kind": "cabinet", "asset_id": "CAB-001"},
    {"asset_kind": "iot_node", "asset_id": "NODE-001"}
  ],
  "assigned_to": "USR-004",
  "scheduled_date": "2026-12-15",
  "due_date": "2026-12-16",
  "note": "Kiểm tra định kỳ",
  "materials_note": "Dụng cụ vệ sinh"
}
```

Proposed validation: 1..200 distinct `(asset_kind,asset_id)` targets, no blanks/unknown kind/pole/fixture, preserve input order; derive commune from first asset, require every target in the same commune and caller scope. Reject `commune_id`, `fault_ids`, `segment_id`, `segment_ids`, `pole_ids`, client WO ID/status/cluster/priority. A missing/out-of-scope target gives 404; visible cross-commune combination 409 `CROSS_COMMUNE_REFERENCE`; duplicate/shape > cap gives 400; active-target overlap gives proposed 409 `ASSET_ALREADY_IN_MAINTENANCE` (D-8). Assignee must satisfy existing active eligible Field Engineer rule in the commune; scheduled <= due, title 1..200. Keep targets immutable in PATCH, and reject `asset_targets` on all non-maintenance kinds. This requires a new CreateCore branch **before** its generic fault/segment fallback (`src/LuxMap.Modules.WorkOrders/WorkOrderService.cs:195–220`). Batch errors retain `details.index` and roll back the entire batch (`:156–184`).

List/detail/agenda: add `asset_targets: [{asset_kind,asset_id}]` (ordered; `[]` for other kinds) and optionally an `asset_target_count` only if WP5 needs it (not required for implementation). Maintenance `segment_id`, `cluster_id`, `priority_score`, `parent_work_order_id` are NULL; `fault_ids`, `pole_ids`, `segment_ids`, pole report arrays are empty; `case_id = work_order_id`. Common people/times/status/cancellation/allowed_actions retain meaning. Detail can add `maintenance_ids[]` ordered by target, referencing first-done records under recommended D-7. Existing item/detail population is at `WorkOrderService.cs:80–153`, response inheritance at `WorkOrderResponses.cs:9–23`.

Proposed **`GET /work-orders/{id}/assets`**: `ReadWorkOrders`, paged `{page,page_size,total,items}`. Look up the WO through **commune + assignee filter first**. Maintenance targets only, ordered by `position` (request order, not distance). Item `{position,asset_kind,asset_id,commune_id,data_source,cabinet_id,cabinet_name,location,install_date,maintenance_interval_months,last_maintained_at,next_maintenance_due,maintenance_status,deleted_at}`. Deleted node after closed work remains identifiable with `location:null`/`deleted_at`; no fabricated coordinates. Proposed behavior for non-maintenance is 200 with an empty list, symmetrical to maintenance `/poles` returning empty. Do not expand a cabinet into every node/feeder/pole. Source/current details are current reads; completed log source remains historical. Target visibility follows the parent before any metadata lookup (`docs/agents/traps/faults-workorders.md:113–115`; `src/LuxMap.Modules.WorkOrders/WorkOrderPoles.cs:104–119`).

Evidence recommendation D-9: reuse existing `/work-orders/{id}/evidence`, permit **optional `observation` only** for maintenance; forbid `before`/`after` and any `pole_id`. Photos belong to the whole order, without new per-asset columns. No required after photo and no CV/pole-photo publication. JPEG rules/storage/retry/assignee/in_progress checks stay as existing (`src/LuxMap.Modules.WorkOrders/WorkOrderEvidence.cs:48–121`, `:237–255`; `WorkOrdersController.cs:90–114`). Explicitly add maintenance to `AllowedKinds`; its current default is `[]`, so merely adding the enum would refuse every upload. Required per-target proof would need a larger evidence-target design and a different offline ordering; it must be selected explicitly.

Complete: same `POST /work-orders/{id}/complete`, existing `ExecuteWorkOrders`, assigned engineer only. Request `{report_note,materials_used?,performed_at?}`; report >=10 trimmed characters; forbid `fault_outcomes` and `pole_locations`. Proposed first version completes **every** target, no partial target reports (D-6). `performed_at` uses existing service normalization/clock ordering and becomes log `performed_at`; `performed_by` is server ActorId, not sent. `created_at` is server now; source/commune come from each locked current asset. No changes to faults, pole status, baseline, feeder repairs, control mode or credentials.

Transaction sequence: scoped WO lookup → lock WO → **reload tracked state and recheck assignee/status** → batch-read visible targets → lock nodes in ordinal ID order, then cabinets in ordinal ID order → reread asset metadata/source → validate entire set → preallocate log IDs → stage all logs and WO done/report/completed_at → stage one `work_order/completed` audit including log snapshots → stage existing Manager notice → one SaveChanges → commit. Asset log stage must not save separately. On a race/error rollback before state/conflict queries. Cross-request replay should be resolved by sync record or approved idempotency mechanism, never by blindly treating any already-done WO as the caller's successful action (`WorkOrderService.cs:611–665`, `:724–765`, `:931–957`; `SyncPushService.cs:364–389`).

D-7 recommended behavior: create at first done once per WO/target; return retains records; recomplete corrects the WO report without inserting or rewriting those records; original maintenance fact/time stays visible. If rework is a genuinely new visit, create a new WO. This avoids counting report corrections as new maintenance, but requires explicit acceptance because ordinary return clears `completed_at` (`WorkOrderService.cs:727–729`). Alternative generation-based append is described in §9. Do not defer the first log insertion to verify: that would contradict the signed task.

## 4. Capabilities and literal expectations

Recommend **reuse existing capabilities**, no matrix role changes: C register writes/manual/due → `ManageAssets=[manager]`; asset history/register reads → `ReadNetwork=[superior,manager,field_engineer,system_admin]`; B create/batch/assign/reassign/edit/verify/return/cancel → `ManageWorkOrders=[manager]`; B read/targets → `ReadWorkOrders` all four; start/complete/evidence → `ExecuteWorkOrders=[field_engineer]` plus service/parent assignee enforcement; sync door → `SyncOffline=[field_engineer]`, each start/complete op → `ExecuteWorkOrders`. Manual history remains unavailable to engineers, including through sync. Policy source: `src/LuxMap.Shared/Authorization/LuxMapPolicies.cs:139–160`.

No blanket `ManageWorkOrders` expansion for offline create. D-4 is blocking if the ticket really requires engineer-created WOs; that needs a **separate maintenance-only capability/route and per-op rule**, not permission to create arbitrary repairs/surveys. Existing POST/batch are Manager-only (`src/LuxMap.Modules.WorkOrders/WorkOrdersController.cs:66–75`; `tests/LuxMap.Api.Tests/RoleCapabilityMatrixTests.cs:64–67`).

Literal tests: `tests/LuxMap.Shared.Tests/CapabilityMatrixTests.cs:26–41` and `tests/LuxMap.Api.Tests/RoleCapabilityMatrixTests.cs:64–67` currently encode the roles above. Under reuse, **keep those literals**, add endpoint probes/behavior tests for the four roles on new manual/due/history/target endpoints and verify metadata coverage in `CapabilityPolicyCoverageTests`. If D-4 adds a named capability, add literal `[field_engineer]` expectations to both matrix tests in the same change plus a representative HTTP probe; do not derive expected roles from `LuxMapPolicies.Matrix` (`CLAUDE.md:237–243`). Every new action uses a capability; no new machine exception/anonymous action is appropriate.

## 5. B across every channel — grep inventory and required treatment

Read-only search used:

```sh
rg -n 'TaskKind|task_kind|taskKind|task kind' src --glob '!**/Migrations/**'
rg -n 'TaskKind|task_kind|repair|inspection|survey|pole_gps' src/LuxMap.Modules.Statistics --glob '*.cs'
```

The following covers the production matches and adjacent paths that depend on targets/state without mentioning the enum. Historical migration Designer/snapshot matches are excluded from behavioral grep; only the new migration/snapshot should change. No Web/Android implementation repository is available in this worktree, so §6 is an API/UI checklist, not verified consumer file paths.

| Actual location read | Existing behavior / maintenance treatment |
|---|---|
| `src/LuxMap.Modules.WorkOrders/Entities/WorkOrder.cs:13`, `Configurations/WorkOrderConfigurations.cs:18–41` | Four-value enum/DB mapping. Add fifth + explicit maintenance invariant; keep existing survey/GPS constraints. |
| `WorkOrderRequests.cs:14–49`, `:63–98`; `WorkOrderService.cs:195–220`, `:476–480` | Create switches only GPS/survey before fault fallback; otherwise maintenance is wrongly validated as fault/segment work. Add explicit branch, target field parsing and immutable PATCH rejection. Follow-up body must not accept new target keys accidentally. |
| `WorkOrderService.cs:156–184` | Batch currently prelocks only faults; collect and prelock the union of maintenance nodes/cabinets before per-item writes too, in the same global order. Mixed batches need one documented lock order; do not acquire per-item asset locks in differing order. |
| `WorkOrderService.cs:80–153`; `WorkOrderResponses.cs:9–23` | Generic enum reads work, but no asset targets are emitted. Populate list/detail/agenda and sync detail consistently; batch queries, no per-row node lookup. |
| `WorkOrderRules.cs:9–18`, `:26–60`; `WorkOrderService.cs:509–551`, `:555–604` | Eligible/Proposes correctly return false for non-fault kinds. Lifecycle common; retain assign/start/done/verify, return→in_progress, cancellation requests/reset. Assign validates eligible engineer. Reassign in_progress resets started_at as before. Add exhaustive maintenance state/ownership assertions. |
| `WorkOrderRules.cs:42–46`; `WorkOrderService.cs:332–372` | Follow-up only survey→inspection/repair and inspection→repair. Recommend maintenance standalone, no incoming/outgoing chain (D-6); root/parent NULL, `case_id=self`; follow-up 409. Do not fall through to inspection fault carry-over. |
| `WorkOrderService.cs:618–665`, `:671–755` | Repair-only after-photo, fault transitions, repair-status publication and feeder repair closure; GPS movement/publication; inspection outcomes; survey pending-photo check. Keep all restricted to their kinds. Maintenance needs its own locked log branch; otherwise it can reach done with **no log**. Return/recomplete semantics need D-7. |
| `WorkOrderService.cs:931–979` | Named conflict catches currently cover fault/GPS targets only; add active asset/log unique conflict handling, rollback-first, scoped current state, and asset/log audit snapshots. |
| `WorkOrderNotices.cs:18–42`, `:51–56` | **Silent wrong default:** unknown kind is labeled “khảo sát”. Add explicit Maintenance→“bảo trì”; same notification types/recipients/Clip, no new type needed. Assignment/completion/return/verify/cancel/reschedule/overdue notices still stage with business save. |
| `WorkOrderEvidence.cs:83–88`, `:100–121`, `:230–246` | Unknown kind rejects all photos. Add explicit observation rule; reject pole link for maintenance; replay must compare same parent/label/link. Evidence list/original/thumbnail continue parent visibility. |
| `WorkOrderPoles.cs:104–109` | **Silent broadening risk:** `kind != PoleGpsUpdate` admits every future kind to whole-road targeting if segment is populated. Explicitly restrict whole-road branch to inspection/repair plus actual survey segment links; maintenance has no pole branch. Assert maintenance `/poles` empty. |
| `WorkOrderPolePhotoService.cs:37–60`; `WorkOrderPolePhotoVideoUpload.cs`/`WorkOrderPolePhotoVideo.cs` target path | Photo/clip target checks rely on shared pole targets, not an enum whitelist. Keep maintenance out; it cannot upload/confirm pole observations or publish faults/status through these endpoints. |
| `WorkOrderAttachments.cs:137–138` | Attachments restricted to GPS kind; maintenance remains unsupported (409), unless D-9 explicitly expands scope. No silent repurposing. |
| `WorkOrderFeederRepair.cs:31–33` | Explicit repair-only physical feeder repair workflow; maintenance must not open suppression/repair periods or close/recover IoT faults. |
| `ActiveWorkOrderLookup.cs:36`, `:45`, `:93`; `WorkOrderFaultEligibility.cs:37` | Inspection append/review and active repair queries explicitly name those kinds. Maintenance carries no fault links and must never reserve/hide faults. Keep filters and add negative regression. |
| `WorkOrderAgenda.cs:157–209`, `:213–238`, `:300–305` | Generic state selection keeps maintenance but **silent null navigation:** location reads faults/road only. Add first target's cabinet/node-location fallback; no invented segment. Keep segment_ids empty and existing no-road commune group (D-6). Existing PointDistanceAsync uses PostGIS from a visible WO row, so reuse it for target points. Detached/deleted target has null location. |
| `AutoDispatchQueries.cs:79–103`; `AutoDispatchPlanner.cs:128–162` | Whitelist inspection/repair/GPS; keep `maintenance` preview request a deliberate 400 in this ticket. Planner otherwise uses repair-vs-inspection fallback label and fault/road/cabinet grouping. **Do not feed maintenance into that path.** Due list is manual input to Manager creation; no auto-generation job. |
| `AutoDispatchQueries.cs:48–57`; `AutoDispatchPlanner.cs:45–85` | Load board counts all noncancelled scheduled WOs already. Maintenance must consume the same engineer-day/week load when other proposals/recurring survey choose engineers. Test it; do not filter maintenance out. |
| `SchedulingSuggestions.cs:127–132`, `:157–169`, `:205–230` | Five suggestion categories/fault eligibility/GPS/survey blocking assume poles/segments. Leave categories unchanged; do not treat maintenance as a survey visit or GPS blocker. New maintenance-due endpoint handles C; adding a new suggestion category is an API decision (D-13). |
| `SurveyRecurringService.cs`, `SurveyRecurringContracts.cs:5–36`; `Jobs/SurveyRecurringGenerateJob.cs:52`; `WorkOrderService.cs:302–321` | Recurrence is survey-specific and stages only survey targets. Keep it so; no maintenance interval→auto-order scheduler. Existing maintenance WOs still count in shared engineer load. |
| `Jobs/WorkOrderOverdueJob.cs:28–32` | State/date predicate generic, already includes maintenance. This is notification of an existing WO overdue, **not** the excluded automatic creation of maintenance WOs. Keep it with maintenance notification label. |
| `Jobs/PolePhotoCopyJob.cs:83` | GPS verified-only photo-copy job; maintenance must not copy evidence into pole gallery. |
| `WorkOrderPeople.cs:27–50`; `WorkOrderSort.cs` | Generic names, verified audit lookup and null-last chronological sorts can be reused; target-rich detail must preserve these. New maintenance audit stays WorkOrder/Verified for verifier lookup. |
| `src/LuxMap.Modules.Survey/Ingest/SurveyIngestService.cs:49`; `Review/StationaryLuxEvaluator.cs:37–38` | Explicit survey-only ingest/evaluation. Keep maintenance out of sweeps/lux publication. No survey model/firmware version row for maintenance. |
| `src/LuxMap.Modules.Statistics/StatisticsService.cs:362`, `:421–465`; `StatisticsContracts.cs:132–152`; `StatisticsController.cs:192–198` | Raw WO status grouping already counts fifth kind; **silent fallback rank** `_=>4` currently receives it. Add explicit maintenance rank after GPS and test JSON/CSV totals; no-segment maintenance excluded by segment filter, included in commune/all filter. `repair-timeliness` remains repair-only. No new mixed-source maintenance KPI; any later log analytics must filter/group source per target. |
| `src/LuxMap.Api/OpenApi/WorkOrderSchemaFilter.cs:26–71` | Descriptions enumerate four creation kinds, immutable PATCH keys and two completion payloads. Add asset_targets schemas/forbidden rules, new GET target shape and update descriptions. |
| `src/LuxMap.Api/Http/ApiConventionsSetup.cs:78` | TaskKind mention is an example in a model-binding error comment, not dispatch logic; preserve sanitized validation errors. |
| `docs/openapi/tools/gen_consolidated_spec.py:63`, `:281`, `:390`, `:441`, `:667` | Generated descriptions/stubs/overrides still describe existing kinds/targets. Update generator + export raw spec, regenerate consolidated spec; do not hand-edit JSON. Preview description must continue to exclude maintenance. |
| `scripts/seed_mock_set.py:103`, `:242` | Seeder reads kind from its CSV source and writes work_order; do not change historical seeds to demonstrate maintenance or invent task data. New explicit kind-dependent seed handling only if a maintenance fixture is deliberately introduced later. |

### 5.1 Offline bundle — required functional change (D-4, D-6)

Current bundle is REPEATABLE READ, full snapshot, segment-oriented; its five parts are read by the owning services (`src/LuxMap.Modules.Sync/SyncContracts.cs:10–39`; `SyncBundleService.cs:47–80`). `MySegmentsAsync` only follows WO segment, survey segments and linked faults/poles (`:109–122`); `WorkOrdersAsync` filters by those relations (`:142–155`). **A maintenance WO with no fault/segment is dropped completely**, even if assigned to the caller.

Proposed default bundle: include all caller-assigned maintenance WOs in assigned/in_progress **in addition** to existing segment/unassigned-pole behavior. Keep `segment_ids` free of null. Add `maintenance_assets[]` with the same scalar target metadata as `/work-orders/{id}/assets`, each including `work_order_id`/position; no credentials. A maintenance-only bundle validly has `segment_ids:[]`, empty map collections and faults, plus WO details/assets. Use the same snapshot/context for node-port and log reads. Include all targets required offline; a capped page must not silently omit the remainder (max 200 per WO, explicit bundle size failure if a global cap is approved).

Named `?segment_id=…` currently means exactly those segments, including the unassigned-pole exception being disabled (`SyncBundleService.cs:53–55`, `:83–103`). Recommendation D-6: keep named bundles segment-only; maintenance is guaranteed by **default** bundle. Android must request the default pack for asset-only work. Alternative explicit `work_order_id` filter is a new API requiring approval; do not smuggle cabinets/nodes onto arbitrary roads or silently change named-filter semantics. Done/verified/cancelled/reassigned/out-of-scope orders disappear from the next replacement snapshot, with their per-WO cached assets removed too; returned maintenance reappears.

### 5.2 Offline push, create ambiguity and replay

Reuse `work_order_start` and `work_order_complete`: existing sync op enum is five values, text op_type parsing rejects unknown entries individually (`src/LuxMap.Modules.Sync/Entities/SyncOperation.cs:4–11`; `SyncPushService.cs:75–85`, `:183–205`). No new op type is needed **to execute** maintenance. Complete payload has `work_order_id`, `report_note`, `materials_used?`, `performed_at?`; no fault_outcomes/pole_locations. Both call the same WorkOrderService.Act as HTTP (`SyncPushService.cs:221–234`, `:273–277`, `:384–389`).

Each step uses its own `client_op_id` UUID. `sync_operation` PK `(user_id,client_op_id)` records op_type+entity ID atomically with business save; early replay and racing duplicate checks must match **both** (`Configurations/SyncOperationConfiguration.cs:15–25`; `SyncPushService.cs:117–145`, `:364–377`). Maintenance log uniques additionally protect once-per-WO/target semantics. Queue start before complete; a failed step blocks later steps for that WO, while unrelated WOs proceed (`SyncPushService.cs:66–105`, `:148–150`). Reset context/transaction between operations (`:444–447`). Reassignment/out-of-scope gives conflict with null server state; validation/permission rejection remains rejected; 409 transition/overlap is conflict. Keep capability per op (`:198–205`), even if the sync door is engineer-only.

**Offline creation is unresolved, not implemented by the current sync system.** Ticket §5 explicitly mentions offline create/complete, while the signed workflow and existing role policy describe Manager-created assigned tasks. There is no work_order_create op (`Entities/SyncOperation.cs:4–11`), and `ManageWorkOrders` is Manager-only. D-4 asks Mỹ to select the intent. Recommended baseline is Manager creates/assigns online; engineer creates a local **completion report**, starts/completes offline, and server creates log rows. If literal engineer-created WOs are required, Phase 2 must also specify/add:

- maintenance-only `CreateMaintenanceWorkOrders` capability `[field_engineer]`, isolated from ordinary Manager creation; a dedicated route/service entry which forces maintenance kind, self-assignment and same-commune approved targets;
- a new `work_order_create` (or explicitly named maintenance-create) sync op, service-owned idempotency key and **persisted server-ID mapping** returned on replay; a client temporary reference separate from WO display IDs;
- resolving subsequent queued start/complete references after create, including dependent-failure blocking; current Parsed.EntityId is required for existing step ops and cannot refer to a WO ID that does not exist yet (`SyncPushService.cs:210–219`, `:266–277`, `:334–335`);
- policy, parse/apply/server-state/replay/cross-store-key handling, sync-operation CHECK, OpenAPI generator, literal role tests and offline migrations/cache changes together. New client keys cannot authorize manual asset-history POST for an engineer.

These are conditional required work, **not** a claim Phase 1 satisfied literal offline WO creation. Estimate separately in §8.

Photos remain outside sync JSON (`SyncController.cs:47–49`). Under the recommended optional-photo rule, the engineer may upload locally queued observation images after `start` sync and **before** complete sync; sending complete first makes a new upload fail because WO is done. Replay of an already-uploaded image keeps its existing key behavior. Android must preserve this ordering; binary upload does not become a fictitious sync op. Server log insertion at done cannot silently wait for photo verification.

## 6. Consumer impact and publication

### Web WP5

| Impact | Exact required behavior |
|---|---|
| Additive C | Cabinet editor/read table: install date, managing unit, capacity kVA, nullable interval; pole editor/read table: structural install date/managing unit distinct from fixture date; node asset inventory editor: install date/interval. Show unknown as blank/unknown, not zero or today's date. Submit explicit null to clear under proposed PUT rule. |
| Additive C | Read last/next/status returned by backend; add paged history with performer/time/source/WO link; Manager-only backfill form and due list with filters/paging/order. No client-side due formula, stored feeder count, or inferred source. History cannot be edited/deleted. |
| **BREAKING published enum B** | Generated `TaskKind` type, exhaustive switches, labels/colors/filter/selectors/count group order must accept `maintenance`; do not default it to survey or repair. Existing repair/survey/GPS builders are invalid for it. |
| Additive B, required to use feature | Manager create/batch uses ordered mixed cabinet/node targets, one commune, eligible engineer; distinct target details/navigation, no fault/pole route required. Expose overlap errors and immutable targets. |
| Additive B, required for review | WO list/detail/agenda target summaries; maintenance review shows report, actual worker/time, inserted history rows, source per target, optional observation evidence. Return/recomplete log behavior must be visible; no after-photo requirement, fault outcomes, GPS report, repair-period control, or follow-up button. |
| B statistics/report | Handle fifth group in raw WO status chart/CSV/report PDFs; repair-timeliness remains repair-only. Report-email endpoint transports FE PDF, so it needs no new server renderer (`docs/contract-drift.md:3–26`). |

### Android WP6

| Impact | Exact required behavior |
|---|---|
| **BREAKING published enum B** | Update network/domain/Room enum converters, exhaustive UI and worker dispatch to maintenance. Preserve a safe unknown-kind behavior for older/newer server mismatches; never turn unknown into survey. Local schema upgrade must preserve queued work. |
| Additive B, required for offline | Download default bundle, persist asset-only WOs and `maintenance_assets`, replacement/cache deletion semantics by WO; a zero-segment bundle must not be treated as empty work. Store per-target source/install/interval/location and null location states, no credentials. |
| Additive B | Cabinet/node target screen and navigation, report/materials/performed_at entry, same common lifecycle and cancellation-request rules; no fault/GPS controls or mandatory after image. |
| Additive B, required for replay | Separate UUID per start/complete/photo; stable resend keys; persist queue ordering and conflict display after reassignment/return; optional binary photo upload between start and complete. Show server timestamp/history results after reconciliation. |
| Conditional **BREAKING workflow** D-4 | If engineer creates WOs offline: add temporary-reference/UUID mapping, create→start→upload→complete dependencies and rejection recovery. This is additional to merely accepting `maintenance`. |

C numeric/date/text keys and B new endpoints/arrays are additive if existing enum consumers tolerate unknown fields. The fifth TaskKind value is a **published closed-enum compatibility risk/BREAKING for strict generated consumers**, even though it appends rather than renames a value. Existing OpenAPI publishes four values; Contract §3.1 lacks this enum entirely (§0 evidence). Do not describe the change as harmless because that table omits it.

Phase 2 drift entry proposed name **ASSET-MAINTENANCE**, with numbered AM-* items, must state Mỹ's fixed decision/date and approved D-items, C/B endpoints/constraints/fields, structural-vs-fixture date semantics, exact fifth wire value and explicit **BREAKING consumer handling**, role/assignee policy, node testbed source and deletion-history behavior, done-time atomic logs/recompletion semantics, offline pack/creation decision, evidence policy, no auto-generation/import changes, migration/rollback limitations, WP5/WP6 rollout status. Mark API surface SELF-SIGNED/provisional until FW confirmation; silence is ESCALATE, not approval (`CLAUDE.md:33–45`, `:62–63`; `docs/api-contract-v1.1.md:28–39`). Do not invent a Contract version number in this phase. Phase 2 should propose adding task_kind to the actual enum section after approval, export `luxmap-v1.json`, regenerate via the tool script and lint (`docs/agents/traps/assets.md:210–212`). Deliver consumers before Managers can issue maintenance WOs to old apps; UI rollout is not itself an enum safety guarantee if old clients still list the same commune's new rows.

**Spreadsheet follow-up only:** after `feat/ASSET-IMPORT-sync` merges, carry the eight fields through CSV/GeoJSON/workbook planners, parsers, headers/template/example, validation, optional PUT-like preservation on upsert, export/readback and tests; distinguish pole install from fixture install; consider IoT sheet support already handled on that branch. Review duplicate/blank/unknown-column behavior and keep source/commune controls. Current workbook delegates to shared planners and rejects populated unknown columns (`docs/agents/traps/assets.md:549–569`), so advertising columns before that follow-up would lose/reject data. Do not design or edit those sheets/planners in this task, and never import maintenance logs as asset-register upserts.

## 7. Phase 2 verification plan — not run in Phase 1

Use real per-run PostGIS integration hosts (`LuxMapTestHost`); asset writers in `AssetDatabaseCollection`; independent account/commune prefixes and boundary fixtures. No dev DB, fixed IDs, seed account mutation, or global purge (`docs/agents/traps/testing.md:5–19`, `:29–58`, `:117–129`). Keep actual exit codes and outputs; no claimed test count until run. Every new guard requires a break-test, restore via cp/touch, rebuild (`:63–69`).

| Area | Meaningful cases and break-test |
|---|---|
| C migration/model | Apply/down/reapply on isolated empty DB; compare exact columns/nullability/CHECK/FK/trigger/index names to catalog, existing indexes/constraints retained; no pending model diff. Down refuses real new values/logs/audits. Remove each CHECK/FK/trigger/index under test → targeted negative assertion must fail. Check raw-SQL node target FK is present despite absent EF relationship. |
| Capacity/interval inputs | NULL, valid tiny positive capacity, zero/negative, NaN/±Infinity via SQL and JSON/string JSON; interval 0/1/120/121/fractional; non-ISO dates, explicit null and absent keys. Remove service check separately from DB CHECK so 400 vs 500 cannot be mistaken for success. |
| Register preservation | Old complete PUT preserves **new omitted fields** while existing feeder omission still clears, note keeps; explicit null clears; same value leaves stamps; source changes do not rewrite log. Break presence reader/Touch check separately. No install-date substitution into fixture/map dates. |
| Scope and source | All four roles, anonymous/machine refusal, foreign commune filter 403, foreign asset ID 404, own read; wrong asset/WO commune via direct DB denied. EF new entity foreign insert with valid audit must trip write guard; test both sync/async and old/new scope changes where mutable. Break query filter, entry point check, composite FK, write guard independently. Node logged field/public_imagery denied in service and SQL; cabinet field remains valid. |
| Log integrity/audit | EF update/delete denied sync/async even backdoor; raw UPDATE/DELETE/TRUNCATE 55000 in isolated test DB. Manual row needs exactly one audit with actual entering actor and distinct performer; missing/two audits fail. Multi-target complete records correct full list in one audit. Break `IImmutableRecord`, SQL trigger, IAudited/Record call separately, not merely one combined test that the other layer masks. |
| Manual replay/history | Identical retry 200; changed input same UUID 409; twin POST exactly one row/audit; out-of-scope old key no leak; from/to/sort/paging; backfilled older date does not change MAX; two distinct maintenance visits stay separate. Break replay check and unique-error path as a pair where one deliberately backs up the other; record which mutation tests are meaningful. |
| Due calendar | No log or NULL interval gives unknown/null next; do not start from install. Jan31+month/leap year, VN midnight vs UTC, due equal today vs overdue yesterday, interval change recomputes, separate asset/node even in same cabinet, source filters before count/page. Test combined >200 mixed cabinet/node rows, unknown-date null-last, equal times and AMT/asset IDs across width boundary inserted in one transaction. Break date MAX/month-add/UNION filtering individually. |
| B creation/overlap | Cabinet-only/node-only/mixed; same commune and mixed sources; 0/200/201, duplicates/unknown kind, client-owned fields, nonmaintenance target field rejected, fault/pole/segment fields forbidden. Active uniqueness under racing creates and reversed mixed batch target order; all-or-nothing batch errors retain index. Break maintenance branch, target whitelist, each active unique constraint and lock/recheck. |
| Node lifecycle | New logs require active node; retained history after node physical delete stays readable; due omits deleted identities; open maintenance blocks both node delete API paths before revocation/remote effects (D-10). Concurrent delete/create/complete/source-change tests under common locks; source snapshot either old committed or new committed, no fabricated field value. Remove deletion guard in each path independently. |
| B lifecycle | Manager cannot execute, engineer cannot manage/manual log; other assignee same commune 404 (including target/evidence paths). Every valid transition; illegal transition 409; cancellation requests/reset; target release only verify/cancel; standalone case/follow-up rejects. Remove parent lookup/assignee predicate and state checks separately. |
| Done transaction | N targets yield N rows, same performed_at/performer, source per asset; no log at start/verify; induced last-row save failure rolls back WO/logs/audit/notice/sync receipt. Race two complete keys: one transition/log set; same sync key replay true. Return and recomplete match signed D-7, with no history rewriting or duplicate visits. Break stage call and same-transaction placement. |
| Evidence and exclusion | Maintenance accepts optional observation, forbids before/after/pole_id; no photo still completes if D-9 approved; duplicate photo key safe; no pole photo/video/GPS/sweep/fault/feeder-repair side effects. Break explicit kind mapping/target restriction. |
| Bundle | Maintenance-only (zero segments), mixed normal+maintenance, returned/reassigned/done/foreign, node deletion/history, named-segment policy, full snapshot cleanup and same point-in-time metadata/logs. Remove default maintenance inclusion → offline asset-only test must fail. |
| Push | start→complete with real performed times, replay/concurrent replay, wrong op key/WO key reuse, failed start blocks complete on same WO but not another; denial host refuses ExecuteWorkOrders while SyncOffline allowed. Logs/notifications/audit and sync receipt rollback together. Conditional create mapping tests if D-4 expands scope. |
| Surrounding channels | Notification says bảo trì (never khảo sát); agenda keeps target location/null and no fictitious segment; maintenance counts in load/WO status JSON+CSV but not repair timeliness; previews explicitly reject maintenance, survey recurring produces only surveys. Break default labels/stat rank and generic target predicate. |
| Public schema | Fifth TaskKind + AMT ID pattern + typed nullable fields/targets/new routes + x-luxmap-capability/roles; PATCH excludes immutable asset_targets; no credentials. Semantic raw/consolidated OpenAPI diff and lint; old routes/shapes unchanged except approved additive fields. |
| Copy tool | C/B table PLAN ordering and selected-account/asset/identity/WO closure, AMT sequence sync, retained deleted-node logs, no omission without explanation. No live copy to Supabase in this verification. |

Representative existing test anchors to extend/read in Phase 2: `tests/LuxMap.Api.Tests/{SyncTests,WorkOrderPoleGpsTests,WorkOrderBatchTests,WorkOrderAutoDispatchTests,SchedulingSuggestionTests,IotNodeTests,OpenApiSpecTests,PrefixedIdOrderingTests,VersionedResultColumnTests}.cs`; `tests/LuxMap.Persistence.Tests/AuditGuardTests.cs`; `tests/LuxMap.Shared.Tests/{CapabilityMatrixTests,WorkOrderRuleTests,PrefixedIdTests}.cs`. Do not add maintenance to `VersionedResultColumn` merely to satisfy a guessed convention; prove it is a human event as described in §1.

Phase 2 commands after permission/environment are available: `dotnet build --disable-build-servers`, relevant tests then full nonbenchmark suite with `--disable-build-servers`; isolated migration catalog/apply/down/reapply tests; raw OpenAPI export + generator + lint using `.ai/context/commands.md`; manually exercise Manager→engineer offline→Manager review and cache replacement in clients. These are **plans**, not terminal evidence of passing checks.

## 8. Effort and proposed split

Estimates are engineering judgment, not measured execution counts. Architectural/API/D-item review precedes work. C must be reviewable/deployable with no maintenance task kind; pole last-maintenance and spreadsheet branch remain separate (`.ai/tasks/ASSET-MAINTENANCE.md:15–36`). Proposed commits, each with its own required Phase 2 tracking/drift/results updates as applicable, after tests and diff review:

| Order / proposed Conventional Commit | Scope | Rough effort |
|---|---|---|
| C1 `feat(assets): add asset register and immutable maintenance schema` | Eight fields, maintenance entity/checks/FKs/indexes/trigger/audit type, migration/copy PLAN and schema tests | 2–3 engineer-days |
| C2 `feat(assets): expose maintenance history and due assets` | CRUD presence semantics/read fields, node port, manual/history/due APIs, roles/calendar/replay/OpenAPI/docs/tests; C usable here | 3–4 days |
| B1 `feat(work-orders): add maintenance asset targets and lifecycle` | Enum/migration/target reader/create/batch/completion audit+log transaction/release/evidence/notifications/agenda/stats; update source docs/tests | 3–5 days |
| B2 `feat(sync): pack and replay asset maintenance work` | Default offline bundle/assets, common service push/replay/guards, semantic spec/consumer contract and integration regressions | 2–3 days |

Recommended baseline total **10–15 engineer-days BE**, plus review/consumer work. Literal engineer offline WO creation adds roughly **2–4 BE days**, plus Android temporary-ID migration/queue work; per-asset mandatory evidence or append-only correction/versioning would also increase scope. WP5 approximately 3–5 days, WP6 approximately 4–6 days after agreed schema; no claim about their source or capacity. Do not split schema and invariant tests into a later optional ticket. Publish no maintenance WOs until both consumers accept the new enum/target/offline behavior.

## 9. D-items — options and recommendations, not decisions

All remain **OPEN for Mỹ**. Fixed C-before-B, field selection/ranges, node provenance, new kind, log at done, and excluded work are not reopened.

| ID | Real ambiguity / options | Recommendation and consequence |
|---|---|---|
| **D-1** | Log owner/target representation/ID and ports. A: Assets log + typed XOR references + WorkOrders target link + DB-only node target FK; B: new top-level Maintenance module; C: WorkOrders log or unconstrained generic asset ID. | **A**, exact proposal §1–2, `AMT` six-digit minimum display prefix. C stands alone; no reverse project refs. Accept catalog-test responsibility for raw node FK. B has cleaner top-level coordination but larger module/wiring/read seams; C couples standalone history to WO or loses real FK protection. |
| **D-2** | `performed_at` date vs timestamptz; next due date vs instant; calendar and due boundary. | **UTC timestamptz performed time, local date next due**, calendar-month clamping, today=due, earlier=overdue, missing last/interval=unknown. Shared existing agenda timezone, no new key. Confirm new `maintenance_status` enum. Date-only history would require another offline conversion rule and lose within-day ordering. |
| **D-3** | New nullable fields on full-replace PUT: omission clears, omission preserves, or all keys required. | **Omission preserves, explicit null clears** for only the eight new fields; explicit documented exception and presence reader/schema/tests. This prevents old editor clients wiping new metadata. Existing field semantics remain as surveyed. |
| **D-4 (blocking B scope)** | Ticket says offline create/complete, current capabilities allow only Manager to create WOs. A: Manager creates, engineer executes offline/creates completion report; B: engineer creates self-assigned maintenance WOs offline. | **A** based on existing policy and registration, but cannot silently interpret away literal ticket §5. If **B**, approve new maintenance-only capability/route/op and temporary-ID dependency mapping in §5.2; never broaden ManageWorkOrders. Manual history still Manager-only. |
| **D-5** | Where register read/edit fields appear, especially two node APIs and map pole install-date collision. | **Inventory `/assets/*` only**, Bridge registration can leave NULL then Manager edits registry; map fixture install_date keeps its published meaning. If WP5 needs new fields in `/iot/nodes`/map, approve exact added fields/rights rather than reusing an existing field with changed meaning. |
| **D-6** | One/multi-commune mixed targets, per-target completion/skip, case chains, agenda and named-segment pack semantics. | **One commune, mixed asset sources allowed, complete all targets at one performed_at, standalone case, no follow-up, existing no-road agenda group**. Default bundle includes maintenance; named segment bundle remains segment-only. Partial per-target visits would need report DTOs/times and log uniqueness reconsideration. |
| **D-7 (blocking log schema)** | A done log is immutable; return clears CompletedAt and engineer can complete again. A: one recorded visit per WO/target at first done; B: new append-only generation per successful done; C: correction/supersession events. | **A** for minimum coherent event count: retained original log/time/note, recompletion edits only WO report, new actual visit→new WO. Make this visible. **B** supports genuine repeated work but can double-count corrected submissions; needs completion generation in schema/uniques and explicit UI. **C** supports correcting wrong facts but requires a decided correction model/due aggregation, beyond this minimal proposal. Do not move insertion to verify or mutate/delete old logs. |
| **D-8** | May multiple active maintenance WOs target the same cabinet/node? Are cabinet and node overlapping targets? | **One active WO per identical typed asset** through verify/cancel, partial unique indexes + lock checks; cabinet and node distinct, allowed together. No implied descendant maintenance. Allowing overlaps instead removes active indexes but needs a scheduling/display policy. |
| **D-9** | Maintenance evidence: optional WO observations; required WO photo; required per-asset before/after. | **Optional WO-level observation**, no after requirement and no per-asset evidence FK in first version; `pole_id` forbidden. Required per-asset evidence needs typed link validation/new schema/upload ordering and an explicit requirement before design. Attachments stay GPS-only. |
| **D-10** | Active-vs-retained node FK, detached/deleted targets and delete races. | **History/target node FK to retained identity**; new target/log requires active node; allow detached active node with null location (manager may need to maintain a spare), D-6 same-commune/source rules unchanged. Block physical deletion with unreleased maintenance targets via common node lock + port in **both** deletion paths before remote revocation; closed target/history survives. Due list excludes deleted nodes. Alternative active-node Restrict FK permanently changes existing history-preserving deletion, so requires explicit acceptance. |
| **D-11** | Manual entry optional WO link, idempotency, correction of erroneous history. | **Require client_op_id for manual POST; WO link server-owned in first version**, automatic linkage by B. No update/delete correction path; approving correction requires D-7C. If manual historical WO linking is required, choose allowed WO kinds/statuses and duplication policy first; never let a manual link preempt the automatic unique row or fabricate done. |
| **D-12** | Unspecified text limits, date validity and manual performer eligibility. | Proposed managing_unit trim/blank→NULL max256; log note trimmed1..2000; performed_at at most server now+5min, finite, no lower age cutoff; install_date accepts any valid date (no guessed commissioning rule). Performer must be an existing account selectable within the asset commune, not necessarily currently active, or Manager self; auditor retains entering actor. If historical performers have left the commune/no account, decide attribution handling rather than falsifying their identity. No new account/role/organization model. |
| **D-13** | Should due assets be added to scheduling suggestions/preview, or just the new Manager due list? | **Due list + manual WO create**, preview explicitly rejects maintenance and existing five suggestion groups remain unchanged; exclude auto-generation job as already decided. Adding a preview/suggestion category is possible but needs a separate approved input/output and sizing scope, not a silent fallback to repair. |

These proposals build on existing SELF-SIGNED WO/IoT drift (FR-2, PG, CAB, IOT node deletion, ST-12); they are provisional until approved/reconciled, not a substitute for recording approved API decisions in `docs/contract-drift.md` during Phase 2. No new deviation or progress claim was published outside the allowed result artifact in this run.

## Verification status at Phase 1 stop

- ✅ **Verified:** read-only source/spec survey and terminal evidence above; current four-value TaskKind, absence from Contract enum table, target-dependent WO/sync paths, immutable/audit/scope enforcement patterns and two node API/deletion surfaces.
- ⚠️ **Could not verify in this phase:** live DB schema/catalog, migrations, build/tests, runtime SQL translation/performance, actual Web/Android compatibility or offline user flow. No Docker/DB/build/test commands were run.
- 📌 **Remaining assumptions:** D-1…D-13 require decisions; no Phase 2 implementation is authorized by this report. Stop after writing this file, with no stage/commit/dashboard/Contract/code changes.
