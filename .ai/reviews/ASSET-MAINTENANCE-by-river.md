# ASSET-MAINTENANCE — review by river (DeepSeek-V4.1-Flash), 10/12/2026

Reviewed `origin/dev...HEAD` at `8b70d42`, read-only, in three scoped passes (a first unscoped pass ran 2+ hours, lost the
network when the machine slept and was stopped without a report).

## Owner verification of the findings

| Finding | Verdict |
|---|---|
| C-P2: `location` (and `data_source`) of work-order assets declared non-null in OpenAPI, API returns null | Confirmed, fixed in `94dfc51` |
| C-P2: existing mobile builds fail on `task_kind=maintenance` in the default bundle | Known (breaking enum); merge waits for WP5 and WP6 |
| C-P3: statistics throws on an unknown `TaskKind` | Intentional fail-closed; no change |
| A: recomplete must not insert a second log | Holds: `StageWorkOrderAsync` returns early; covered by tests and a break-test |
| A: target locking order, deleted-node details, both delete paths | Holds (read in code, covered by concurrency and deletion tests) |

## Pass A — work orders

**Findings**

No confirmed P1, P2, or P3 defects in the 15 reviewed files.

The lifecycle paths in scope are consistent on inspection:

- `Act` locks the work-order row, reloads, then re-runs the filtered `Find` before applying transitions (`WorkOrderService.cs:631-639`).
- Asset targets are retained through `done`/`return` and released only on `verify`/`cancel` (`WorkOrderService.cs:760-765`), matching the entity contract (`WorkOrderAssetTarget.cs:7`).
- Creation checks for an existing unreleased target under lock (`WorkOrderMaintenance.cs:65-72`), with DB unique filtered indexes as the race backstop (`WorkOrderAssetTargetConfiguration.cs:41-47`).
- Reads go through `Find` (commune + assignee filters) before target/log lookups (`WorkOrderMaintenance.cs:131`, `WorkOrderService.cs:115`); evidence rechecks ownership under lock (`WorkOrderEvidence.cs:105-122`).
- Maintenance is excluded from pole coverage and follow-up chains (`WorkOrderPoles.cs:111`, `WorkOrderRules.cs:46`), and `asset_targets` is rejected for every other create/follow-up path (`WorkOrderService.cs:213,346`).

**Not Checked / Unverified Risks**

- **`StageWorkOrderAsync` idempotency is the critical dependency.** `WorkOrderService.Act` calls it on **every** `complete`, including a recomplete after `return` (`WorkOrderService.cs:691-693`). The reviewed code cannot prove it edits/reuses the first-done rows rather than inserting again. If it inserts, the new `ux_asset_maintenance_wo_*` catch at `WorkOrderService.cs:964-971` would turn a legitimate recomplete into `409 ASSET_ALREADY_IN_MAINTENANCE`. This is the highest-risk unverified item for D-7.
- `LockWorkOrderTargetsAsync` / `RequireWorkOrderTargetsVisibleAsync` were not read (Assets module, outside the allowed file list). I could not verify whether single-create `CreateMaintenanceCore.cs:65` enforces the same visibility/commune scope as the batch pre-check at `WorkOrderMaintenance.cs:108`, nor whether the lock method orders targets to avoid deadlocks when two batches list the same assets in reverse order.
- `DescribeWorkOrderTargetsAsync` was not read. `AssetsAsync` indexes its result with `details[Target(t)]` (`WorkOrderMaintenance.cs:150-153`); if a released target’s cabinet/node was later deleted and that method omits it, `/work-orders/{id}/assets` would throw rather than return the retained target.
- Migrations, Designer files, snapshot, OpenAPI, and docs were excluded as instructed; I did not verify the DB-only node FK, the exact unique-index names caught at `WorkOrderService.cs:965-966`, or `Down()` symmetry.
- Assets/Sync/IOT delete paths were not read. I could not verify that both node-deletion paths call `RequireNodeDeletableAsync`, or that sync push cannot create maintenance work orders as a field engineer.
- No tests, build, Docker, or database were run.

**Verdict:** within the reviewed files, no defect with a concrete failing scenario was confirmed. The remaining correctness of the requested invariants depends on the three unread collaborators noted above.

## Pass B — maintenance, IoT, migrations

**Findings**

No P1, P2, or P3 defects were confirmed in the reviewed files for the requested focus areas.

**What I verified**
- Commune scope: maintenance history/detail reads rely on the `HasCommuneScope` filter on `AssetMaintenance` (`AssetMaintenanceConfiguration` is configured at line 36, used by `AssetMaintenanceService.cs:59-60` and `:159-160`); due reads apply both the entity filter and `CommuneFilter.Narrow` (`AssetMaintenanceService.cs:219-224`); manual writes derive `commune_id` and `data_source` from a scoped cabinet/pole/node lookup and never accept them from the body (`AssetMaintenanceService.cs:62-123`), with typed XOR FKs in the migration enforcing parent/commune consistency.
- `client_op_id`: replay is checked before and after locking, compares the submitted facts only, and the unique partial index is caught and replayed on race (`AssetMaintenanceService.cs:76-84,104,134-141`). Concurrent different-target requests with the same op resolve to 409; same-target requests serialize on the asset lock.
- Node deletion: both hard-delete paths call `RequireNodeDeletableAsync` before mutating (`IotNodeRegistryService.cs:128-137`, `IotRegistrationStore.cs:363-370,403`); no third hard-delete path exists, and cabinet deletion cannot cascade to a node because that FK is `Restrict` (`IotConfigurations.cs:45-49`). Maintenance history references retained `iot_node_identity`, not the live node.
- Pole log vs repair: `PoleMaintenanceReader.cs:14-26` takes the later of repair and `MAX(performed_at)`, keeps repair attribution on equality, and clears the work-order id for maintenance-sourced values.
- Migrations: checks/FKs/immutability in `20261209132943` (`:88-119,193-198`), additive pole schema with a data-preserving `Down()` guard (`20261209143231:61-100`), and maintenance-WO target checks, one-active-target indexes, and guarded `Down()` (`20261209153950:32-133,139-172`). The composite alternate keys those FKs depend on (`ak_pole_photo_target`, `ak_work_order_work_order_id_commune_id`, `ak_electrical_cabinet_cabinet_id_commune_id`) exist in earlier migrations. The `asset_maintenance` immutability trigger is the existing reject-mutation function and is dropped before the table in `Down()`.

**Not checked**
- The `IActiveAssetMaintenanceLookup` implementation and work-order completion/cancel state machine in `Modules.WorkOrders` (outside the review list), including whether `released_at` is always set on cancel/close and whether concurrent completions are serialized before `StageWorkOrderAsync`.
- Work-order creation/target-table writes, `/sync/bundle` and `/sync/push` behavior, and notifications.
- Entities and configurations not listed (e.g. `AssetMaintenanceConfiguration`, `WorkOrderAssetTargetConfiguration`, `IPoleMaintenanceLookup` implementation).
- The prior definition of `ck_audit_event_entity_type` in earlier migrations, to prove the hard-coded list re-added in `Down()` is exactly the pre-change definition.
- `WarrantyOptions` timezone semantics (the due query's EF translation itself was assumed verified per instructions).
- Build and tests were not run: read-only environment, no Docker, and no test execution was permitted. All conclusions are from reading the reviewed files only.

## Pass C — sync, statistics, compatibility

**Findings**

**P2 — `maintenance_assets[].location` is specified as non-nullable but the API returns null**
- `src/LuxMap.Api/OpenApi/AssetMaintenanceOpenApiFilter.cs:64` only fixes `MaintenanceDueItem.location`. `MaintenanceTargetDetails.Location` (serialized as `maintenance_assets[]` in `/sync/bundle` and `/work-orders/{id}/assets`) is not covered; `src/LuxMap.Api/OpenApi/WorkOrderSchemaFilter.cs:27` touches that type but only rewrites `asset_kind`. The general `NullableReferenceSchemaFilter` is Citizen-namespace-only.
- Runtime really sends null: `src/LuxMap.Modules.Assets/Maintenance/WorkOrderMaintenance.cs:161` and the deleted-node identity branch at `:173-177` produce `Location = null`.
- Failing scenario: a workstation or Kotlin client generated from the spec types `location` as non-null `AssetLocation`. `GET /api/v1/work-orders/{id}/assets` for a completed maintenance order whose node was deleted after verification (allowed by D-10 once the target is released), or the default `/sync/bundle`, returns `"location": null`; the generated client fails to deserialize the response (or produces a non-null type containing null).

**P2 — default `/sync/bundle` now carries a `task_kind` value and a property that existing mobile builds do not know**
- `src/LuxMap.Modules.Sync/SyncBundleService.cs:76-80` and `:153`: the default bundle's `WorkOrders` now include maintenance orders, and `MaintenanceAssets` is emitted on every response (empty array for named-segment bundles), see `src/LuxMap.Modules.Sync/SyncContracts.cs:39-43`.
- Failing scenario: WP6 is deployed after the server. A field engineer calls `GET /api/v1/sync/bundle`; the bundle includes a maintenance order with `"task_kind": "maintenance"`. An existing app whose `task_kind` is a four-value enum fails decoding the whole bundle (or strict JSON decoding fails on the new `maintenance_assets` key), so offline sync stops entirely until every installed app is updated. This needs a release-gating/version negotiation note; the server change is otherwise correct per the signed decision.

**P3 — statistics endpoint now 500s on an unrecognized task kind**
- `src/LuxMap.Modules.Statistics/StatisticsService.cs:463`: the old fallback `_ => 4` was replaced with `_ => throw new InvalidOperationException(...)`.
- Failing scenario: during a rolling deployment or after a future `TaskKind` value is added to the database before every statistics replica is updated, `GET` work-order statistics throws and returns 500 for the entire report instead of grouping the unknown kind last as before. Current five values are handled correctly; the risk is the new fail-closed behavior.

**Not checked**
- Migrations, `LuxMapDbContextModelSnapshot`, and generated `luxmap-v1*.json` (excluded by instruction).
- IOT module node persistence/registration and delete paths; only the maintenance lookup and details projection were read for context.
- `WorkOrderService` beyond the TaskKind switches and the maintenance/sync call sites; not re-reviewed as a changed file.
- `SyncPushService` payload semantics beyond maintenance start/complete dispatch.
- Tests, builds, Docker, and any runtime/DB behavior (no execution performed).
- Backward compatibility of unchanged shapes was only checked where the diff touches them.

