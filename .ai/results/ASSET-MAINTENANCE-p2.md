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

## Run B

Not performed or authorized in this run. Append its evidence here only after its own execution.
