# POLE-LAST-MAINTENANCE — implementation report

Date: 2026-12-09. Implemented in the supplied worktree; nothing staged or committed, no push or git-history mutation.
The pre-existing untracked `.ai/tasks/POLE-LAST-MAINTENANCE.md` was read and left unchanged.

## Exact definition and rationale

For each visible pole, choose the visible work order with `task_kind = repair`, `wo_status IN (done, verified)` and non-null
`completed_at` having the greatest `completed_at`. Return that timestamp as `last_maintained_at` (UTC ISO-8601 Z) and its ID as
`last_maintenance_work_order_id`. If none qualifies, both fields are null. The completion time is used, never `closed_at` or
verification time. Ties break by descending `created_at`, ID length, then ID. No bare prefixed-ID chronological ordering.
Inspection, survey and pole_gps_update do not count. Open, assigned, in_progress and cancelled repairs do not count even if they
retain a completion timestamp.

Coverage uses the existing `WorkOrderPoleService.Targets` definition, extracted into a shared `CoveredPoles` query:

- The pole has a non-null current segment matching the order's segment (except pole_gps_update) or a `work_order_segment` row.
- Or a `work_order_pole_target` row names it.
- Or a `work_order_fault` row links a fault whose `pole_id` names it; released links still count, as in the existing pole list.

Photos and repair evidence do not independently establish coverage because the existing pole list does not use them as links.
There is no new association. Coverage follows **current** relationships; moving a pole or changing links can change the derived
answer. This is not a historical snapshot or proof that every pole on an order's road was individually repaired.

All query filters remain enabled (pole, order, segment link, explicit target, fault link, fault). In particular, the existing
work-order assignee filter also applies: a field engineer's result includes only their readable orders. Managers see readable
repairs throughout their commune. Both detail services read the scoped pole before invoking the lookup, preserving 404 outside scope.
These choices and the provisional SELF-SIGNED API addition are documented at the END of `docs/contract-drift.md`, PLM-1…4.

## Surface and module boundary

Added two nullable read-only fields to map pole detail, inventory `PoleListItem`, and the nested `pole` in inventory pole detail.
No changes to bbox GeoJSON properties, write requests, offline bundles, entities, schema, migrations, dependencies, project
references, CLAUDE.md, or OpenAPI JSON. `AGENTS.md` remains a symlink to CLAUDE.md.
Assets owns the small `IPoleMaintenanceLookup` port and result record. WorkOrders implements/registers it; Map reuses the Assets
port. Existing direct-construction tests now supply the real implementation.

## Query shape

Inventory pagination happens first. One lookup call supplies every pole ID on that page. An empty page issues no maintenance
query. For a nonempty page, one EF query combines scoped poles with qualifying repairs, tests the shared coverage predicate with
EXISTS, groups by pole ID, and selects the first repair in the ordering above. Only one selected timestamp/ID per matching pole
is materialized, then mapped into the response in memory. There is no per-row database call or loading all repair history into memory.

A temporary console harness outside the repository copied the coverage and lookup query expressions verbatim and replaced only
materialization with `ToQueryString()`. EF/Npgsql translated the query successfully without connecting to a database. The emitted
SQL has a grouped pole-key subquery and a LEFT JOIN to a ROW_NUMBER-ranked subquery (`row <= 1`). This verifies translation and
SQL shape, not database execution, plan quality or latency. Actual emitted excerpts:

```sql
        WHERE (@ef_filter__IsSystemWide5 OR w.commune_id = ANY (@ef_filter__CommuneIds4)) AND (@ef_filter__p8 OR w.assigned_to IS NULL) AND w.task_kind = 'repair' AND w.wo_status IN ('done', 'verified') AND w.completed_at IS NOT NULL
        WHERE (@ef_filter__IsSystemWide17 OR w3.commune_id = ANY (@ef_filter__CommuneIds16)) AND w3.work_order_id = w0.work_order_id AND f0.pole_id = p.pole_id)) AND p.pole_id = ANY (@poleIds)
    GROUP BY p.pole_id
        SELECT p0.pole_id AS "PoleId", w4.completed_at AS "CompletedAt", w4.work_order_id AS "WorkOrderId", 1 AS c, ROW_NUMBER() OVER(PARTITION BY p0.pole_id ORDER BY w4.completed_at DESC, w4.created_at DESC, length(w4.work_order_id)::int DESC, w4.work_order_id DESC) AS row
    WHERE s0.row <= 1
```

## Files changed

- `src/LuxMap.Modules.Assets/IPoleMaintenanceLookup.cs`
- `src/LuxMap.Modules.Assets/Crud/AssetContracts.cs`
- `src/LuxMap.Modules.Assets/Crud/AssetCrudService.cs`
- `src/LuxMap.Modules.Map/Features/PoleMapDetail.cs`
- `src/LuxMap.Modules.Map/Features/PoleDetailService.cs`
- `src/LuxMap.Modules.WorkOrders/PoleMaintenanceLookup.cs`
- `src/LuxMap.Modules.WorkOrders/WorkOrderPoles.cs`
- `src/LuxMap.Modules.WorkOrders/WorkOrdersModule.cs`
- `tests/LuxMap.Api.Tests/PoleLastMaintenanceTests.cs`
- `tests/LuxMap.Api.Tests/AssetReadShapeTests.cs`
- `tests/LuxMap.Api.Tests/PoleDetailEndpointTests.cs`
- `tests/LuxMap.Api.Tests/StationaryLuxBaselineTests.cs`
- `tests/LuxMap.Api.Tests/SurveyPublicationTests.cs`
- `docs/contract-drift.md`
- `tracking.html`
- `.ai/results/POLE-LAST-MAINTENANCE.md`

## Verification — terminal evidence

The initial normal parallel build stopped after restore with exit code 1 (10-minute timeout, no compiler errors printed).
`--no-restore` initially reported NETSDK1004 because this fresh worktree lacked `project.assets.json`. Offline restore from the
existing local package cache with one MSBuild node succeeded; no package version or repository configuration changed:

```sh
dotnet restore tests/LuxMap.Api.Tests --source /Users/nhm809/.nuget/packages -p:NuGetAudit=false --disable-build-servers -m:1 -p:BuildInParallel=false
```

Exit code 0. Output included:

```text
  Restored /Users/nhm809/Documents/LuxMap/wt/pole-last-maintenance/src/LuxMap.Api/LuxMap.Api.csproj (in 128 ms).
  Restored /Users/nhm809/Documents/LuxMap/wt/pole-last-maintenance/tests/LuxMap.Api.Tests/LuxMap.Api.Tests.csproj (in 62 ms).
```

```sh
dotnet build src/LuxMap.Api --disable-build-servers --no-restore -m:1 -p:BuildInParallel=false
```

Exit code 0. Actual final output:

```text
Build succeeded.
    0 Warning(s)
    0 Error(s)

Time Elapsed 00:00:24.62
```

```sh
dotnet build tests/LuxMap.Api.Tests --disable-build-servers --no-restore -m:1 -p:BuildInParallel=false
```

Exit code 0 after the last test edit. Actual final output:

```text
Build succeeded.
    0 Warning(s)
    0 Error(s)

Time Elapsed 00:00:07.28
```

`git diff --check`: exit code 0, no output. `git diff --cached --stat`: no output (nothing staged).
SQL translation harness: exit code 0. Source diff reviewed, including shared coverage, DI wiring and explicit response-key tests.

**Tests not run.** Per the ticket, Docker/Testcontainers/Postgres cannot run in this sandbox. No test invocation, migration apply,
DB access or live API request was attempted. No pass count is claimed; mutation/sabotage tests were not run either.

## Tests added / updated

Integration coverage in the existing `WorkOrderTests` partial class uses its isolated accounts/communes and FK-ordered teardown
under `AssetDatabaseCollection`:

- No repair → both fields null on map detail, inventory detail and list.
- One done repair → its completion; later verified repair wins even when creation order is reversed.
- Cancelled/in_progress/open/assigned repairs and completed inspection/survey orders are ignored.
- One inventory page contains distinct road-linked, fault-only (released link), and untouched pole results.
- Timestamp JSON ends with Z and parses as UTC.
- Assignee filtering retained; foreign pole returns 404 on both detail endpoints.
- SQL interceptor checks exactly one maintenance statement for page_size=1 and page_size=200.
- Bbox properties contain neither new field.

Existing map/inventory exact-key tests include the two additions. Direct PoleDetailService test constructors were updated.

## Remaining / open questions

- Owner must run integration tests and their relevant existing regression suites on Testcontainers/PostGIS, including
  `WorkOrderTests`, `AssetReadShapeTests`, `PoleDetailEndpointTests`, `StationaryLuxBaselineTests`, and `SurveyPublicationTests`.
- No manual live behavior, teardown, query-count assertion, Postgres execution plan or bbox latency was verified here.
- Owner regenerates OpenAPI; generated files were deliberately left unchanged. WP5/WP6 have not been notified.
- No blocking implementation question remains. Current-link coverage and assignee-limited maintenance history are explicit
  limitations of reusing the existing scoped pole-list definition; changing either requires a separately agreed definition.
- No commit was made at the user's explicit instruction.
