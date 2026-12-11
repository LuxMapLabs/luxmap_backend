# ASSET-MAINTENANCE — Phase 2 implementation evidence

## Run C — C1 + C2 only (09/12/2026)

Agent: Codex. Branch `feat/ASSET-MAINTENANCE`; working baseline HEAD `afb794f`.
Read `CLAUDE.md` / the `AGENTS.md` symlink, `.ai/README.md`, sources/commands, the task including Mỹ's signed
09/12/2026 approval, Phase 1 result, ERD, authorization guide, relevant traps and implementation.
The signed recommendations are the implementation basis; the API additions remain SELF-SIGNED pending FW.

**No staging, commit, push, Docker, database apply, or test execution.** C1/C2 are review groupings, not created commits.
WorkOrders and Sync source, `TaskKind`, their workflows/requests/responses, pole last-maintenance and spreadsheet
import/export implementation are unchanged. No dependency or configuration key was added. Progress is in `tracking.html`.

### C1 — data foundation

- Added the eight nullable register fields to cabinet/pole/node entities, mappings and migration, without defaults/backfill.
  Capacity excludes NaN and both infinities and must be >0; intervals are 1..120; unit text has the approved limit.
- Added Assets-owned `AssetMaintenance`: `ICommuneScoped`, `IAudited`, `IImmutableRecord`; typed cabinet/node XOR,
  AMT prefix with minimum width six, finite performed/created time and five-minute clock bound, note/source checks,
  Restrict references and the explicit full commune index alongside time/target/replay indexes.
- Node history is mapped in IOT to the retained `iot_node_identity`, not the active node. The optional same-commune WO FK
  is **database-only in this C migration**, to honor this run's explicit prohibition on WorkOrders source changes.
  This preserves the approved physical FK/Restrict invariant; its exact name is catalog-asserted by the new test and
  documented in `docs/agents/traps/assets.md`. B must preserve/adopt that existing constraint when adding its own mapping.
- Added audit entity type and the statement-level immutable trigger using the existing shared function.
  No invented artifact/model version for a human event. Automatic WO log writers/unique indexes remain B scope.
- Generated `20261209132943_AddAssetRegisterAndMaintenanceHistory` and its Designer/snapshot. Read Up/Down, added the
  explicit raw FK/trigger and guarded Down. Up contains only the requested additive schema and audit CHECK replacement;
  no unrelated DropIndex/DropColumn/AlterColumn or physical `xmin`. Down refuses any new register value, log or maintenance
  audit before dropping its own additions; it retains the shared immutable function.
- Added copy PLAN closure after users/assets/identities/work orders. Existing catalog-driven sequence handling includes AMT.
  Retained deleted-node histories remain eligible; visits with an excluded performer or missing selected parent are deliberately
  omitted, never relabeled. The omission is documented beside PLAN and in the API notes; no live copy was attempted.

### C2 — usable standalone history/calendar

- Added presence-aware register input and typed Swagger fields: POST absent/null means null; PUT absent preserves and
  explicit null clears only the new keys. All new inputs are validated before tracked assignments. Existing replacement
  behavior remains; unchanged register values preserve stamps.
- Inventory cabinet/node list/detail includes last/due/status; cabinets derive feeder count. Pole inventory includes structural
  install date and managing unit, leaving fixture/map date meaning intact. No new fields are packed into Sync or map.
- Added `IMaintenanceNodeLookup` with a composable active-node query on the caller's DbContext and lock/reread. No new
  reverse project references. Node maintenance and registry writes share the device row lock; cabinet edits/logs share
  the cabinet row lock. History and replay remain readable after physical node deletion.
- Added four routes under `/assets`: manual POST, single/history GET and Manager due GET. Reused existing capabilities;
  no matrix changes. Manual and due services also check Manager when called outside their controller.
- Manual POST validates performer/current commune (or Manager self), time/note and nonempty operation key; snapshots source
  from the locked asset; stages the row plus exactly one audit in one save/transaction. Auditor and performer can differ.
  Replay compares normalized submitted facts before consulting current source/active state. Named unique conflict handling
  rolls back before reread; a key outside scope does not disclose its record. Unknown/server-owned body keys are rejected.
- Calendar uses MAX(actual performed time), the existing agenda timezone and PostgreSQL calendar-month clamping. Missing
  last/interval stays unknown; no installation fallback. Combined cabinet/node filtering, status/date filtering, count,
  null-last sort and pagination remain in SQL. IDs tie by length before text. Detached active nodes can have null location;
  deleted identities are history-only. Cabinet/node maintenance is independent.
- Bridge/source POST/PUT `/iot/nodes` explicitly reject the two inventory-only node keys (including null), returning 400
  with `details.field` and the inventory destination. Other existing unknown-key behavior is preserved. Their seven published
  fields stay unchanged; Bridge registration can leave register data null and Manager edits it through `/assets/iot-nodes`.
- Added narrow OpenAPI operation/schema filters and generator annotations, **without running export or editing generated JSON**.
  API notes, README link, AM-C1…AM-C7 drift, ERD, regional traps and dashboard are updated in their proper layers.

### Tests written and compiled — not run

| File | Coverage added |
|---|---|
| `tests/LuxMap.Api.Tests/AssetMaintenanceTests.cs` | POST/PUT register values, omission/null/unchanged stamps, structural date, input rejection, manual normalization/source snapshot/actor vs performer, identical and conflicting concurrent replay, one audit, foreign IDs/filter/key, literal four-role probes, anonymous/machine refusal, direct service role guards, server-owned keys, history bounds/sorts, timezone/leap/month clamp/backfill, interval recomputation, unknown dates, combined >200 mixed rows and source filtering, node deletion/history/replay, EF immutability, audit count and scope guards, common asset locks with FOR NO KEY UPDATE, rejection on Bridge/source routes. |
| `tests/LuxMap.Api.Tests/AssetMaintenanceMigrationTests.cs` | Disposable isolated PostGIS apply/down/reapply, no pending model changes, exact checks/indexes/FKs/trigger catalog, DB-only WO FK, nullable columns, direct SQL capacity/interval/text/XOR/source/time/unique/same-commune probes, SQL UPDATE/DELETE/TRUNCATE rejection, each register/log/audit rollback guard. A second isolated DB checks actual AMT/CAB/NODE width crossings with equal transaction times, ordered history and combined due null-last ordering, and restores sequences in finally. |
| `tests/LuxMap.Api.Tests/OpenApiSpecTests.cs` | Typed nullable register fields, omitted-key contract, strict manual shape, nullable due location, AMT pattern, routes/capabilities/roles/page_size, unchanged four-value TaskKind and seven-field Bridge/source shapes. |
| `tests/LuxMap.Shared.Tests/PrefixedIdTests.cs` | Literal AMT registration, 29 distinct prefixes/sequences, AMT growth past padding width. Existing database prefix tests also enumerate the new spec. |
| `scripts/tests/test_asset_maintenance_copy_plan.py` | Production PLAN predicate executed against an in-memory schema by the owner test: selected-account/parent closure, retained identity without active node, ordering and sequence collision handling. Only syntax compilation was run here. |

No passing test count is claimed. Docker/PostGIS integration tests, full tests and guard break-tests are **not run**;
the task explicitly assigns their execution to the owner. The source and test assemblies do compile.

### Real terminal evidence

Read-only scope/history checks:

```text
$ git branch --show-current
feat/ASSET-MAINTENANCE
$ git rev-parse --short HEAD
afb794f
$ ls -l AGENTS.md
lrwxr-xr-x@ 1 nhm809  staff  9 Dec  9 19:01 AGENTS.md -> CLAUDE.md
$ git diff --cached --stat
[no output]
$ git diff --name-only -- src/LuxMap.Modules.WorkOrders src/LuxMap.Modules.Sync docs/openapi/luxmap-v1.json docs/openapi/luxmap-v1.5.json docs/api-contract-v1.1.md
[no output]
```

The initial bare `dotnet build --disable-build-servers` produced no progress and was cancelled (exit 1 after cancellation);
its output was not treated as success. The next no-restore attempt identified missing `project.assets.json` (NETSDK1004).
Restored the existing dependencies from the local cache, without a dependency edit or network restore:

```text
$ dotnet restore --source /Users/nhm809/.nuget/packages --disable-parallel -p:NuGetAudit=false -m:1
  Restored /Users/nhm809/Documents/LuxMap/wt/asset-maintenance/tests/LuxMap.Shared.Tests/LuxMap.Shared.Tests.csproj (in 5 ms).
  Restored /Users/nhm809/Documents/LuxMap/wt/asset-maintenance/src/LuxMap.Modules.WorkOrders/LuxMap.Modules.WorkOrders.csproj (in 2 ms).
  Restored /Users/nhm809/Documents/LuxMap/wt/asset-maintenance/src/LuxMap.Modules.Sync/LuxMap.Modules.Sync.csproj (in 3 ms).
  Restored /Users/nhm809/Documents/LuxMap/wt/asset-maintenance/tests/LuxMap.Infrastructure.Storage.Tests/LuxMap.Infrastructure.Storage.Tests.csproj (in 3 ms).
  Restored /Users/nhm809/Documents/LuxMap/wt/asset-maintenance/tests/LuxMap.Api.Tests/LuxMap.Api.Tests.csproj (in 38 ms).
```

The audit flag above is only an offline restore invocation, not a project setting or advisory suppression change.
Final solution build, including the new test sources (exit 0):

```text
$ dotnet build --disable-build-servers --no-restore -m:1 -p:UseSharedCompilation=false
  LuxMap.Shared.Tests -> /Users/nhm809/Documents/LuxMap/wt/asset-maintenance/tests/LuxMap.Shared.Tests/bin/Debug/net10.0/LuxMap.Shared.Tests.dll

Build succeeded.
    0 Warning(s)
    0 Error(s)

Time Elapsed 00:00:11.92
```

Migration tooling initially stalled while resolving the application host and was interrupted. A transient, model-only
`IDesignTimeDbContextFactory` used `PersistenceServiceCollectionExtensions.Configure`, the same 13-module assembly catalog
as Program, empty scope, and an unused localhost:1 connection without opening it. It was removed immediately after scaffolding;
the final build does not contain it. No database was contacted or migrated.

```text
$ MSBUILDDISABLENODEREUSE=1 dotnet ef migrations add AddAssetRegisterAndMaintenanceHistory -p src/LuxMap.Persistence -s src/LuxMap.Api -o Migrations --no-build
Done. To undo this action, use 'ef migrations remove'
$ test ! -e src/LuxMap.Api/AssetMaintenanceScaffoldFactory.cs && echo 'Temporary scaffold factory removed'
Temporary scaffold factory removed
```

Manual verification used a temporary console harness in `/private/tmp/asset-maintenance-query`, referencing the built application,
with the same persistence configuration/catalog and real `MaintenanceNodeLookup`. It invokes the production Assets/Dates query
and calls `ToQueryString` with a source/date filter, ordering and Take(200), plus model comparison and migration SQL generation.
It never opens the unused connection. It caught and led to fixing a text-enum vs constant-enum UNION comparison before handoff.
Final SQL excerpts and results (exit 0):

```text
$ dotnet /private/tmp/asset-maintenance-query/bin/Debug/net10.0/query.dll
-- @zone='Asia/Ho_Chi_Minh'
...
    WHERE (@ef_filter__IsSystemWide8 OR a1.commune_id = ANY (@ef_filter__CommuneIds7)) AND ((u."AssetKind" = 0 AND a1.cabinet_id = u."AssetId") OR (u."AssetKind" = 1 AND a1.node_id = u."AssetId"))) AS "Last", CASE
...
    UNION ALL
...
WHERE u."DataSource" IN ('field', 'simulated') AND CASE
...
        WHERE (@ef_filter__IsSystemWide8 OR a4.commune_id = ANY (@ef_filter__CommuneIds7)) AND ((u."AssetKind" = 0 AND a4.cabinet_id = u."AssetId") OR (u."AssetKind" = 1 AND a4.node_id = u."AssetId"))) AT TIME ZONE @zone AS date) + CAST(COALESCE(u."MaintenanceIntervalMonths"::text, '') || ' months' AS interval) AS date)
END, u."AssetCreatedAt", u."AssetKind", length(u."AssetId")::int, u."AssetId"
LIMIT @p
Pending model changes: False
Migration: 20261209132943_AddAssetRegisterAndMaintenanceHistory
Up includes history FK and immutable trigger: True
Down guard precedes DROP TABLE: True
Up has unrequested drops/alters or xmin: False
```

SQL script files were rendered to `/private/tmp/asset-maintenance-{up,down}.sql`; they were not applied. SQL translation and
model agreement do not prove PostgreSQL execution, query performance, rollback behavior, or HTTP behavior.

```text
$ python3 -m py_compile scripts/copy_dev_to_supabase.py scripts/tests/test_asset_maintenance_copy_plan.py docs/openapi/tools/gen_consolidated_spec.py
[no output; exit 0]
$ git diff --check
[no output; exit 0]
```

### Owner run — real output (Claude, 09/12/2026)

PostGIS via Testcontainers, worktree `feat/ASSET-MAINTENANCE`:

```
dotnet build --disable-build-servers                         0 Warning(s) 0 Error(s)
~AssetMaintenance                                            Passed!  - Failed: 0, Passed: 45, Skipped: 0, Total: 45
LuxMap.Shared.Tests                                          Passed!  - Failed: 0, Passed: 456, Total: 456
python3 -I -m unittest (copy plan)                           Ran 1 test ... OK
dotnet test --disable-build-servers (full, first run)        LuxMap.Api.Tests Failed: 6, Passed: 2287, Skipped: 7, Total: 2300
                                                             Storage.Tests  Failed: 1 (ffmpeg VFR, see below)
6 Api failures re-run after fixes                            Passed!  - Failed: 0, Passed: 64 + DeviceRegistryTests 18/18
```

Fixes made by the owner:
- `Concurrent_key_reuse_on_distinct_assets_rolls_back_the_losing_audit` used `string.Contains` on the jsonb `after_state`
  (`42883: operator does not exist: jsonb ~~ jsonb`); it now filters the loaded states in memory.
- `PoleSegmentNullableTests`, `PoleGeomNullableTests`, `CabinetMultiNodeMigrationTests` roll back past this migration and then read
  or write whole entities (`42703 column install_date does not exist`). Per `docs/agents/traps/testing.md` they now project / use SQL
  with only the columns every schema has.
- `CabinetTests`, `AssetReadShapeTests`, `DeviceRegistryTests` literal key lists gain the new keys (AM-C1, AM-C6).
- OpenAPI: `gen_consolidated_spec.py` had no summaries for the 4 new operations (`KeyError`); added. The Bridge
  `RegisterNodeRequest` / `UpdateNodeRequest` lost `additionalProperties: false` because of the new `[JsonExtensionData]` bag;
  `AssetMaintenanceOpenApiFilter` keeps their published closed shape. Export → generator → Redocly lint: valid; diff only adds.
- `Generated_vfr_frame_codes_and_rotation_match_actual_pts(rotate: False)` fails identically on `45faea1` (dev + PR #348, no
  maintenance code): local ffmpeg 9.1 timing, not this change; CI on dev is green.

Break-tests (each restored with `cp`, then 45/45 pass again):

| Broken guard | Red test |
|---|---|
| Migration without the `asset_maintenance_immutable` trigger | `Catalog_raw_SQL_guards_and_guarded_down_up_preserve_the_approved_C_schema` |
| Cabinet log copies `field` instead of the cabinet's source | `Manual_history_is_normalized_replayable_attributed_and_source_is_a_snapshot` |
| Absent PUT register field clears instead of keeping | `Register_PUT_omission_preserves_explicit_null_clears_and_unchanged_values_keep_stamps` |

### Owner verification / remaining limits

1. Run targeted C tests and then the full nonbenchmark suite on the isolated test hosts with Docker available:

   ```sh
   dotnet build --disable-build-servers
   dotnet test --disable-build-servers --filter 'FullyQualifiedName~AssetMaintenance|FullyQualifiedName~OpenApiSpecTests|FullyQualifiedName~PrefixedIdTests'
   dotnet test --disable-build-servers
   python3 -m unittest discover -s scripts/tests -p 'test_asset_maintenance_copy_plan.py'
   ```

2. Run the planned independent break-tests, restoring with cp/touch and rebuilding: presence parsing/stamps; role service checks
   separately from endpoint policies; query scope and entry-point narrowing separately; audit marker/staging; immutable EF marker
   separately from SQL trigger; each CHECK/FK/index including the raw WO FK; replay check and unique-error fallback together where
   one backs up the other; MAX/timezone/month-add and UNION-before-pagination; explicit locks, retained-node lookup and source snapshot.
   The migration test's TRUNCATE/Down probes must remain confined to its disposable database.
3. Export raw OpenAPI, run the existing generator and Redocly lint using `.ai/context/commands.md`. Review the semantic raw/consolidated
   diff and generated client types. The JSON snapshots and Contract text intentionally remain untouched until this owner step.
4. Exercise Manager register create/edit → manual history/retry → due/history reads through actual HTTP, all four roles and foreign scope;
   confirm WP5 inventory dates do not overwrite fixture dates. Verify node source/deletion races and check an EXPLAIN if the combined
   calendar exceeds the response budget. No Web/Android client or live runtime flow was verified in this sandbox.
5. Review and commit only after that acceptance. No push is authorized. Run B, Excel follow-up and pole last-maintenance remain excluded.

- ✅ **Verified:** final solution/test compilation; Python syntax; generated migration Up/Down review; production query SQL rendering,
  model/snapshot agreement and migration script rendering without DB access; clean whitespace check; scoped source diff and no staging.
- ⚠️ **Could not verify:** test or break-test results, live catalog/migration apply/down/reapply, HTTP behavior, concurrency outcomes,
  SQL execution/performance, generated OpenAPI/lint and Web/Android compatibility. These are owner steps, not claimed passing checks.
- 📌 **Remaining assumptions:** no unsigned D-item was selected. C uses the signed recommendations. Runtime acceptance and consumer
  rollout remain unproven; the optional WO FK is documented as migration-only to satisfy this run's stricter source scope.

## Run B — B1 + B2 (audit completed 10/12/2026)

Resumed the usage-limited, uncommitted Run B on `feat/ASSET-MAINTENANCE`, HEAD `9a25827`.
Read AGENTS.md (still a symlink), sources/task/commands, Phase 1 §§3.3/5/5.1/5.2 and signed decisions,
this handoff, applicable regional traps, current source and the complete tracked/untracked Run B diff.
Mỹ's final addendum is decisive: **cabinet/node only**. No poles/fixtures, engineer-created orders,
automatic maintenance scheduler, new suggestion category or new capability. API additions remain SELF-SIGNED pending FW.

**No test execution, Docker, database apply, staging, commit, push or git-history mutation.**
The earlier C/C3 owner outputs below are historical evidence and are not Run B test results.

### Checklist audit — implemented in the working tree

| Requirement | Implementation and coverage |
|---|---|
| D-4 A, creation/validation | Manager-only existing create/batch endpoints; explicit maintenance branch; 1..200 distinct ordered cabinet/node targets, typed strict item shape, reject poles/fixtures and wrong IDs, forbidden commune/fault/segment/pole/server-owned keys including null, active visible targets, same commune and existing eligible assignee/date/title rules. PATCH targets/kind immutable; batch union locks and indexed all-or-nothing errors. `WorkOrderMaintenance.cs`, Requests/Service and API/concurrency tests. |
| D-5, inventory boundaries | Existing C register/editor routes retained. B's scalar target reads/default bundle include current cabinet/node maintenance metadata; map pole/segment payloads and fixture dates retain their meanings. |
| D-6, lifecycle/case | Standalone case, empty fault/pole/segment targets, no incoming/outgoing follow-up. Existing assign/reassign/unassign, cancellation request/reset, start/complete/return/verify/cancel flow. Maintenance Act scopes WO before locking, reloads and rechecks assignee/status after lock. |
| D-7 A, same save | First done stages one immutable visit per target, then WO, one WorkOrder/Completed audit containing every log snapshot, notices and any sync receipt in the same SaveChanges/transaction. Performer is assigned engineer; time equals effective normalized completion; source/commune copied per locked asset. Return/recomplete retain original IDs/time/source/note/performer. No logs at start or verify; fresh visit needs a new WO. Assets staging performs no save/audit of its own. |
| D-8, uniqueness | Ordered `work_order_asset_target` typed XOR, Restrict same-commune FKs, scope/audit markers, full commune index, per-order target uniques and per-asset unreleased uniques. Done/return retain reservations; verify/cancel release. Separate log unique indexes enforce one WO×cabinet/node visit. Named unique conflicts roll back before returning 409; sync receipt uniqueness stays owned by Sync. |
| D-9, evidence/exclusions | Optional WO-level observation through existing image pipeline/replay; before/after/pole_id rejected. No required image, pole photo/video target, PDF, sweep/lux publication, fixture edit, fault/status publication or feeder-repair effects. |
| D-10, node lifecycle | Both inventory DeleteAsync and Bridge DetachNodeAsync(deleteNode:true) invoke the Assets port implemented by WorkOrders after the shared node lock, before source/MQTT/history side effects. Unreleased targets block deletion even at done/return. New targets/logs require active nodes; closed targets/logs retain identity after deletion. Reader keeps id/commune/deleted_at/last time without fabricating current source/location/register data. |
| Reads/notifications | List/detail/agenda expose ordered asset_targets; detail adds first-done maintenance_ids; paged GET /work-orders/{id}/assets scopes the parent first, other kinds return empty, maintenance /poles empty. Agenda uses first asset location or null and no fictitious road. Existing notice types/recipients label maintenance bảo trì. |
| Statistics/D-13 | Explicit fifth-kind rank for JSON/CSV; commune/all counts include maintenance, segment-filtered counts exclude asset-only work; repair timeliness remains repair-only. Shared dispatch/recurrence load counts maintenance; preview still rejects it and five suggestion categories are unchanged. |
| Sync bundle | Default snapshot includes caller assigned/in_progress maintenance even with zero segments, plus **all** ordered maintenance_assets without page truncation. Same context/REPEATABLE READ snapshot as existing parts. Named segment bundles remain segment-only. Done/reassigned/cancelled/foreign work disappears; return reappears. |
| Sync push | Existing start/complete call the same Act as HTTP, with per-op capability and atomic UUID/type/entity receipt. Replay/twin batches cannot add visits; failure blocks later steps on that WO only. No create/manual-history op or engineer create capability. Binary observation upload remains between synced start and completion. |
| Every TaskKind site | Grepped source excluding historical migrations/bin/obj. Enum/mapping, create/target branches, FollowUpKinds, evidence kinds, notice switch, statistics rank, agenda and pole coverage account for maintenance. Survey ingest/recurrence/photo-copy, repair lookups/timeliness/feeder repair, GPS attachment, scheduling and dispatch paths retain their explicit kind restrictions. |
| Publication/docs/copy | Typed narrow cabinet/node OpenAPI target schema, fifth TaskKind, target route, PATCH/completion constraints; generator summaries cover assets/agenda/poles/lifecycle/batch/sync/stats/delete paths. AM-B1…10, README/API notes, ERD, regional traps, state machines and tracking updated. Copy PLAN targets follow WO/assets/retained identity with selected-parent closure; test written. No generated JSON/Contract edit. |

Most runtime work was already present in the interrupted run. This continuation completed the audit, added missing lifecycle,
closed-node-deletion, detached/foreign target-reader and independent audit-only Down coverage; corrected stale offline-shape
and three-kind documentation; clarified OpenAPI completion/agenda/poles descriptions and removed unused new test imports.
No unrelated production refactor, dependency/configuration change, or old migration edit was needed.

### Migration review

Read both methods of **20261209153950_AddMaintenanceWorkOrders** and its Designer/snapshot diff.
Up adds the target table, requested indexes, raw retained-node same-commune Restrict FK, maintenance invariants and fifth-kind
CHECK replacement. The requested CHECK replacement is the only drop in Up: **no unrequested DropIndex/DropColumn/AlterColumn
or physical xmin**. All existing C/C3 columns, history triggers/FKs and indexes are preserved.
Down first refuses maintenance WO/target or nested before/after maintenance audit data, then removes only B objects and
restores the four-kind CHECK. It never rewrites history to force rollback. The added migration test independently exercises
the audit-only guard for both before_state and after_state, as well as ordinary data refusal. Not applied here.

### Tests written/compiled, NOT RUN

- `WorkOrderMaintenanceTests.cs`: creation/shape/roles/scope, ordered paging, first done and one audit/source per target,
  return/recomplete, reservations/release, optional observation, both node delete guards, retained identity,
  cross-commune conflict, cancellation/reschedule/reassignment and execution/review role rules, deletion after cancellation.
- `WorkOrderMaintenanceConcurrencyTests.cs`: reverse-order creates/batches, explicit shared asset locks with FOR NO KEY UPDATE,
  stale assignee recheck, deletion/source races, concurrent completions, refused shared save rolling back order/log/audit/notice/receipt.
- `WorkOrderMaintenanceReadTests.cs`: list/agenda target metadata/location including detached first target, foreign parent and
  nonmaintenance reader behavior, JSON/CSV stats, unchanged suggestions, shared load and default bundle > ordinary page size.
- `WorkOrderMaintenanceSyncTests.cs`: maintenance-only/named/reassigned/done/returned bundles, concurrent replay and wrong op key,
  capability rejection per operation, dependent failure isolation, refusal of offline creation.
- `MaintenanceWorkOrderMigrationTests.cs`: isolated C preservation/up/down/reapply, model/catalog/CHECK/FK/index/unique probes,
  target/log uniqueness and lossy rollback refusal including before/after audit-only guards.
- Updated OpenApiSpecTests, latest C catalog expectations, direct service constructor and FK-safe WorkOrderTests teardown;
  copy-plan test covers retained identity and selected-parent closure.

No passing test count is claimed. Even Python unit tests were not run. Owner must execute all integration, regression and
independent break-tests on disposable PostGIS hosts; no live database or client behavior was verified here.

### Real terminal evidence — this continuation

```text
$ git branch --show-current
feat/ASSET-MAINTENANCE
$ git rev-parse --short HEAD
9a25827
$ ls -l AGENTS.md
lrwxr-xr-x@ 1 nhm809  staff  9 Dec  9 19:01 AGENTS.md -> CLAUDE.md
```

The initial incremental solution build returned exit 0, 0 warnings/errors (1.84 s). After adding the new test coverage,
the full affected test assembly recompiled and exposed an existing warning in unchanged HEAD source:

```text
$ dotnet build --disable-build-servers --no-restore -m:1 -p:UseSharedCompilation=false
.../tests/LuxMap.Api.Tests/CabinetMultiNodeMigrationTests.cs(41,47): warning EF1002
Build succeeded.
    1 Warning(s)
    0 Error(s)
Time Elapsed 00:00:08.83
```

`git show HEAD:tests/LuxMap.Api.Tests/CabinetMultiNodeMigrationTests.cs` confirms the warned registry-owned interpolated
SqlQueryRaw statement predates this diff; it was not changed as part of B.
Final rebuild after unused-import cleanup also exited 0: 1 existing warning, 0 errors, 00:00:08.19
(`/private/tmp/asset-maintenance-b-final-build.log`). No tests were invoked by either build.

A temporary console probe under `/private/tmp/asset-maintenance-query`, referencing the built application and actual module
catalog/persistence/node adapter, generated SQL and schemas without opening its unused localhost:1 connection.
It rendered the production due query, parent/target join, retained identity lookup, production CoveredPoles query, B Up/Down
SQL, model/snapshot comparison and production Swagger schema filters. This is a manual metadata/translation check, **not a test run**.

```text
$ dotnet /private/tmp/asset-maintenance-query/bin/Debug/net10.0/query.dll
[exit 0; SQL/schema output redirected to /private/tmp/asset-maintenance-b-probe.log]
Pending model changes: False
Migration: 20261209153950_AddMaintenanceWorkOrders
Up includes node-target FK and both log uniqueness indexes: True
Down guard precedes DROP TABLE: True
Up has unrequested drops/alters or xmin: False
Enum TaskKind: inspection,repair,survey,pole_gps_update,maintenance
Schema MaintenanceTarget: asset_kind,asset_id
MaintenanceTarget allowed enum: cabinet,iot_node
Schema PatchWorkOrderRequest: title,due_date,scheduled_date,materials_note
Schema SyncBundle: generated_at,segment_ids,segments,poles,open_faults,work_orders,maintenance_assets
```

SQL also contains scoped parent/target predicates, numeric-width-safe WO ordering then target position, retained-identity-only
projection, and an explicit maintenance exclusion in production pole coverage. Up/Down scripts are at
`/private/tmp/asset-maintenance-b-{up,down}.sql`; neither was applied. Schema filtering verified the new WorkOrderAssetItem
scalar fields and detail's asset_targets/maintenance_ids; it does not prove route export or consumer generation.

```text
$ Swagger__Enabled=true Cors__AllowedOrigins__0=https://localhost:3000 dotnet swagger tofile --output /private/tmp/asset-maintenance-b-openapi.json src/LuxMap.Api/bin/Debug/net10.0/LuxMap.Api.dll v1
[no output; stalled, interrupted with Ctrl-C; exit 130, not success]
$ python3 -m py_compile scripts/copy_dev_to_supabase.py scripts/tests/test_asset_maintenance_copy_plan.py docs/openapi/tools/gen_consolidated_spec.py
[no output; exit 0]
$ git diff --check
[no output; exit 0]
$ git diff --cached --stat
[no output]
$ git diff --name-only -- docs/api-contract-v1.1.md docs/openapi/luxmap-v1.json docs/openapi/luxmap-v1.5.json
[no output]
```

### Owner verification / open questions

1. Run the compiled maintenance/WorkOrder/OpenAPI/migration/sync/stats tests plus copy-plan tests, then required full suites
   with Docker/PostGIS. Run independent guard break-tests (each unique/FK/scope/audit/staging/delete path, lock/recheck,
   bundle inclusion/replay) and restore with cp/touch/rebuild. Tests must use isolated test hosts, never luxmap_dev.
2. Export actual raw OpenAPI, generate the consolidated spec and lint; review all semantic changes and WP5/WP6 enum/cache/types.
   The CLI stall here means no full export/lint success is claimed; production schema-filter generation alone passed.
3. Exercise actual Manager create/assign → offline engineer start/optional observation/complete → Manager return/recomplete/verify,
   verify replacement bundle cleanup and both node deletion paths. Review migration apply/down/reapply and SQL performance.
4. Review and stage/commit only when the owner chooses. No staging, commit or push was performed here.

- ✅ **Verified:** solution and test-source compilation, production SQL/schema rendering, no pending model changes,
  B Up/Down source/script review, Python syntax, whitespace and empty index/generated-spec diff.
- ⚠️ **Could not verify:** tests/break-tests, live HTTP/DB/catalog/concurrency/rollback behavior, query performance,
  full OpenAPI export/generator/lint, Web/Android acceptance. Build has one pre-existing EF1002 warning.
- 📌 **Open questions:** none about the signed Run B requirements; remaining work is owner runtime verification and consumer rollout.


### Run B — owner verification (10/12/2026)

Codex wrote tests but could not run them (no Docker). Owner run on the worktree, HEAD `9a25827` plus the uncommitted Run B diff:

```
dotnet test LuxMap.slnx --disable-build-servers
  IotBridge   Passed 23     Shared Passed 456     Persistence Passed 47
  Storage     Failed 1, Passed 89   (ffmpeg VFR, local ffmpeg 9.1 — pre-existing)
  Api         Failed 2, Passed 2374, Skipped 7, Total 2383
              (the same 2 WorkOrderTests as on plain dev 7098a40: reserved POLE IDs taken in a full local run; pass alone)
```

Migration `AddMaintenanceWorkOrders` Up()/Down() read: only drop is the widened `ck_work_order_task_kind`; `Down()` refuses while maintenance orders, targets or audits exist.
OpenAPI exported → `gen_consolidated_spec.py` → Redocly lint valid.

Break-tests (restored with `cp`, files compared):

| Broken | Red |
|---|---|
| Both layers rejecting non-cabinet/node targets (kind check + `CAB-`/`NODE-` prefix check) removed | `WorkOrderTests.Maintenance_shape_validation_rejects_nonassets_duplicates_foreign_targets_and_immutable_edits` |
| `RequireNodeDeletableAsync` never blocks | `WorkOrderTests.Maintenance_node_delete_guards_both_routes_until_verify_then_retains_target_identity` |
| Logs written on every done, not first only | `WorkOrderTests.Maintenance_first_done_writes_every_target_in_one_audit_and_recompletion_preserves_…` |
| `Down()` guard turned into a NOTICE | `MaintenanceWorkOrderMigrationTests.Maintenance_schema_preserves_C_enforces_typed_scope_and_uniques_and_refuses_…` |

Note: removing only the kind check left the shape test green because the id-prefix check rejects `POLE-…` independently; the two layers are redundant by design.

## Run C3 — poles in maintenance history (09/12/2026)

Agent: Codex. Implemented only the signed final addendum (“Cách A”) on the existing branch containing C1/C2 and PR #348.
Read `CLAUDE.md` / `AGENTS.md`, `.ai/README.md`, sources/commands, the complete task/addendum, this prior result,
regional traps, existing C1/C2 and #348 implementation/tests, drift, API notes and ERD before changing their areas.
**No staging, commit, push, git-history mutation, Docker, database apply, or test execution.**

### Changes and scope

- Added `MaintenanceAssetKind.Pole` and nullable typed `AssetMaintenance.PoleId`. Three-way XOR and kind CHECKs reject
  missing/multiple/wrong typed targets. New migration **`20261209143231_AddPoleAssetMaintenance`**, Designer and snapshot;
  neither `20261209132943_AddAssetRegisterAndMaintenanceHistory` file was edited.
- The new composite pole FK is Restrict and database-only, reusing the existing `ak_pole_photo_target` from
  `AddWorkOrderPolePhotos`, as `pole_asset_photo` already does. Mapping a new principal key in EF would turn
  `Pole.CommuneId` into a key property and change the existing `CommuneWriteGuard` behavior. Catalog/SQL tests guard the raw FK;
  a model assertion ensures CommuneId stays outside Pole's EF keys. No redundant unique constraint is added to Pole.
- Added explicit pole/commune and commune-leading pole/time indexes; retained the full commune index. Read final Up/Down
  and rendered SQL. Up only adds the nullable column/indexes/FK and replaces the two requested CHECKs. Down checks for any pole
  history/reference before any DROP, then restores the old two-kind checks. It preserves cabinet/node history and the shared
  pole target key. No unrelated column/index removal, alteration or physical `xmin` in Up.
- Manual POST and history reads now accept poles. POST checks scope before locking, locks the pole, rereads scalar metadata,
  snapshots commune/source, and reuses Manager/performer/time/note/replay/audit/immutability behavior. No repair is copied into
  history. History projection/filter/replay all account for the new typed ID. Copy PLAN includes selected pole-parent closure.
- Added Assets-owned `PoleMaintenanceReader`, shared by map detail and inventory pole list/detail. It compares #348's visible
  repair completion with grouped `MAX(performed_at)`. Output adds nullable `last_maintenance_source=repair|maintenance|null`;
  work-order ID is populated only for repair. A backfill cannot replace a newer event. Equal timestamps retain repair attribution.
- **Query interpretation:** the current `IPoleMaintenanceLookup` returns a materialized dictionary. To honor this run's explicit
  prohibition on WorkOrders changes, C3 retains its existing batched repair query and adds **one grouped history query per page**:
  two bounded queries total, one per source, never N+1. Combination happens in Assets. This interpretation and tie behavior were
  surfaced in chat and are recorded in AM-C9/API notes; there is no claim of one combined SQL statement.
- No pole maintenance interval, due date or calendar membership. Due `asset_kind=pole` is rejected with the existing field error.
  OpenAPI filter distinguishes three-kind history from two-kind due and publishes the nullable source enum. Generator text is
  updated, but generated JSON/Contract are unchanged for the owner's export step. Bbox properties and offline shapes are unchanged.
- Updated AM-C8…AM-C10 drift and a supersession note on #348's PLM entry, `docs/asset-maintenance.md`, ERD, regional trap,
  README link text and the existing tracking cards. C1/C2's earlier PostGIS evidence is explicitly separate from unrun C3 tests.
- `TaskKind`, WorkOrders and Sync source remain unchanged. Two direct map-service test constructors now wrap the existing repair
  lookup in the new reader; the shared WorkOrderTests teardown purges its own maintenance rows under the existing test-only
  purge setting before parent/account cleanup. This is test fixture cleanup, not a work-order workflow change.

### Tests written and compiled — not run

- `AssetMaintenanceTests`: pole POST/history IDs and source snapshot, normalized and conflicting retries, concurrent identical
  replay/one audit, literal four-role POST probes, foreign asset/history visibility, Restrict deletion, exclusion from calendar,
  EF immutability and read/write/audit guards, shared pole row lock using FOR NO KEY UPDATE. Existing cabinet cases are retained.
- `AssetMaintenanceMigrationTests`: C3 upgrade/down/reapply with old cabinet history, exact FK/index catalog, preservation of
  the shared target key, no EF Pole.CommuneId key, three-way XOR and missing/foreign parent rejection, pole deletion restriction,
  SQL immutability and refusal of lossy Down. Updated existing C1/C2 latest-catalog expectations for the new FK/indexes.
- Existing #348 `PoleLastMaintenanceTests`: source/null assertions on every existing case; manual-only, repair-newer,
  manual-newer, older backfill, equal-time repair attribution and assignee visibility across all three read surfaces;
  no duplicate repair history; one batched query per source for both page sizes; bbox source field exclusion.
- `OpenApiSpecTests`, `AssetReadShapeTests`, `PoleDetailEndpointTests`: additive source shape, three history kinds, two calendar
  kinds, no pole interval/due fields. Copy-plan test adds valid/missing/excluded pole-parent cases.

**All tests and break-tests are not run.** Docker/PostGIS is unavailable in this sandbox, as stated in the task.
No passing test count or live HTTP/migration/concurrency acceptance is claimed. Python syntax compilation is not a test run.

### Real terminal evidence

Scaffolded using a temporary model-only factory with Program's module catalog and an unused localhost:1 connection;
no connection was opened. The factory was removed immediately after scaffolding and is absent from the final source/build.
The generated migration was narrowed to reuse the existing database-only pole key, preserving the established guard behavior.

```text
$ MSBUILDDISABLENODEREUSE=1 dotnet ef migrations add AddPoleAssetMaintenance -p src/LuxMap.Persistence -s src/LuxMap.Api -o Migrations --no-build
Done. To undo this action, use 'ef migrations remove'

$ dotnet build --disable-build-servers --no-restore -m:1 -p:UseSharedCompilation=false
Build succeeded.
.../tests/LuxMap.Api.Tests/CabinetMultiNodeMigrationTests.cs(41,47): warning EF1002: Method 'SqlQueryRaw' inserts interpolated strings directly into the SQL ...
    1 Warning(s)
    0 Error(s)
Time Elapsed 00:00:13.73
```

The warning is in an untouched existing test. Intermediate compilation identified a required fixture CabinetName and direct
map-service constructor updates; both were corrected before the successful final build above.

A temporary console probe under `/private/tmp/asset-maintenance-c3` invoked the **production** PoleMaintenanceReader with an
empty repair-port stub and logged EF's generated query execution plan. A connection interceptor deliberately throws before
opening, so this verifies translation only. It also compares model/snapshot and renders migration SQL without applying it.

```text
$ dotnet /private/tmp/asset-maintenance-c3/bin/Debug/net10.0/query.dll
... SELECT a.pole_id AS PoleId, max(a.performed_at) AS PerformedAt
    FROM asset_maintenance AS a
    WHERE (@ef_filter__IsSystemWide2 || a.commune_id = ANY(@ef_filter__CommuneIds))
      && ((a.pole_id != NULL) && a.pole_id = ANY(@poleIds))
    GROUP BY a.pole_id ...
Production history query translated; connection intercepted before opening.
Pending model changes: False
Migration: 20261209143231_AddPoleAssetMaintenance
Up has unrelated drops/alters/xmin: False
Down guard precedes DROP: True
```

The SQL-like excerpt above is EF's execution-plan printer, before final SQL null-semantics processing, not SQL executed on Postgres.
Final scripts are `/private/tmp/asset-maintenance-c3/up.sql` and `down.sql`; both were read, neither applied.

```text
$ python3 -m py_compile scripts/copy_dev_to_supabase.py scripts/tests/test_asset_maintenance_copy_plan.py docs/openapi/tools/gen_consolidated_spec.py
[no output; exit 0]
$ git diff --check
[no output; exit 0]
$ git diff --cached --stat
[no output]
$ git diff --name-only -- src/LuxMap.Modules.WorkOrders src/LuxMap.Modules.Sync src/LuxMap.Shared src/LuxMap.Persistence/Migrations/20261209132943_AddAssetRegisterAndMaintenanceHistory.cs src/LuxMap.Persistence/Migrations/20261209132943_AddAssetRegisterAndMaintenanceHistory.Designer.cs docs/api-contract-v1.1.md docs/openapi/luxmap-v1.json docs/openapi/luxmap-v1.5.json
[no output]
```

### Owner verification remaining

Run C3/C1/C2 plus #348 on Docker/PostGIS, including migration/catalog/guard tests and changed read-shape/schema tests, then the
normal nonbenchmark suite. Include `CommuneWriteScopeTests`, the two map-service fixture classes and copy-plan test.
Break-test the pole XOR/FK, rollback guard, snapshot source/lock, replay/audit, MAX vs insertion time, source/WO-ID selection,
repair visibility and per-page batching. Restore break-tests with cp/touch and rebuild. Export raw OpenAPI → generator → lint,
review client changes and exercise the three pole read surfaces with each source/role before release. No production database
was migrated. A rollback reader serving stored pole events must retain support for that enum kind.

- ✅ **Verified:** solution and test assemblies compile with build servers disabled; Python syntax; final migration/SQL/diff review;
  model/snapshot agreement and production grouped-query translation without DB access; no protected-source diff or staged changes.
- ⚠️ **Could not verify:** tests/break-tests, PostGIS apply/down/reapply, HTTP, concurrency, performance or OpenAPI/client acceptance.
- 📌 **Remaining assumptions:** “one set-based query per page” is implemented per source to keep WorkOrders unchanged; ties retain
  repair. These choices are explicit in AM-C9 and API notes. Run B is untouched and not performed by C3.


### Run C3 — owner run, real output (Claude, 09/12/2026)

```
dotnet build --disable-build-servers                       0 Error(s)
AssetMaintenance|AssetReadShape|PoleDetail|StationaryLux|SurveyPublication|OpenApiSpec|WorkOrderTests
                                                           Passed!  - Failed: 0, Passed: 613, Skipped: 2, Total: 615
LuxMap.Shared.Tests                                        Passed!  - Failed: 0, Passed: 456
copy plan unittest                                         OK
full dotnet test                                           Api: Failed 2, Passed 2338, Skipped 7, Total 2347
                                                           Storage: Failed 1 (ffmpeg VFR, local ffmpeg 9.1)
```

The 2 Api failures (`Work_order_poles_excludes_unrelated_unassigned_poles…`, `Scheduling_paging_keeps_ids_in_numeric_order…`)
fail identically on plain `origin/dev` 7098a40 in a full local run (reserved POLE-9999/10000/999999 taken by another class);
CI runs work orders in a separate job. Both pass when their class runs alone (421/421).

Break-tests (restored with `cp`, 4/4 green again):

| Broken | Red |
|---|---|
| Pole log ignored (repair only) | `Manual_pole_history_and_repairs_compete_by_actual_time_on_all_three_reads` |
| Log always wins over a later repair | that test + `Equal_manual_and_repair_times_keep_repair_attribution` |
| Equal times go to the log | `Equal_manual_and_repair_times_keep_repair_attribution` |
| `AddPoleAssetMaintenance.Down()` guard removed | `Pole_migration_preserves_old_rows_enforces_XOR_and_scope_and_refuses_lossy_down` |

OpenAPI exported → generator → Redocly lint valid; removed lines only touch this branch's unreleased maintenance operations.

### AM-C6 — first maintenance due date (11/12/2026)

Updated the shared calendar query used by the due list, cabinet/node inventory, work-order assets, and the default sync bundle.
The PostGIS API tests verify default filtering and date bounds, month-end clamping, missing inputs, precedence of recorded
visits, and the null last-visit timestamp before any maintenance is recorded.

```text
Tests against the old calculation:
Test Run Failed.
Total tests: 3
     Failed: 3

dotnet build LuxMap.slnx --no-restore --disable-build-servers -warnaserror:
Build succeeded.
    0 Warning(s)
    0 Error(s)

AssetMaintenance | WorkOrderTests.Maintenance_ | OpenApiSpecTests:
Test Run Successful.
Total tests: 136
     Passed: 136
```

Re-exported both OpenAPI files. Only the due-list `status` query description changed. Redocly validated the generated
spec with the same 11 warnings as the base branch.

The solution run used real PostGIS and EMQX. Its only failure was the previously recorded
`Generated_vfr_frame_codes_and_rotation_match_actual_pts(rotate: False)` on local FFmpeg 9.1. The complete Storage
suite passed with FFmpeg/ffprobe 8.1.2. Across the projects, 3,112 tests passed and five API tests were skipped by their attributes.

```text
LUXMAP_MQTT_E2E=1 dotnet test LuxMap.slnx --no-build --no-restore --disable-build-servers --settings luxmap.runsettings -m:1:
Passed!  - Failed:     0, Passed:  2495, Skipped:     5, Total:  2500 - LuxMap.Api.Tests.dll
Failed!  - Failed:     1, Passed:    89, Skipped:     0, Total:    90 - LuxMap.Infrastructure.Storage.Tests.dll
Passed!  - Failed:     0, Passed:    23, Skipped:     0, Total:    23 - LuxMap.IotBridge.Tests.dll
Passed!  - Failed:     0, Passed:    48, Skipped:     0, Total:    48 - LuxMap.Persistence.Tests.dll
Passed!  - Failed:     0, Passed:   456, Skipped:     0, Total:   456 - LuxMap.Shared.Tests.dll

python3 -m unittest discover -s scripts/tests:
Ran 22 tests in 1.234s
OK

Storage suite with FFmpeg/ffprobe 8.1.2:
Passed!  - Failed:     0, Passed:    90, Skipped:     0, Total:    90
```
