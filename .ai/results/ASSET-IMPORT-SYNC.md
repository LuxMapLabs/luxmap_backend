# ASSET-IMPORT-SYNC

Implemented the ticket against the current multisheet workbook format, building on the provisional SELF-SIGNED WB decisions. No commit, staging, push, git-history change, migration, dependency change, CLAUDE.md edit, or OpenAPI edit. The pre-existing untracked task file was left untouched.

## Files changed

- `src/LuxMap.Modules.Assets/Import/AssetImportController.cs`: optional multipart `dry_run` (default false).
- `Import/ImportContracts.cs`: additive `WorkbookImportResult.dry_run` and per-kind `deleted` (fixtures always zero).
- `Import/AssetImportWorkbook.cs`: reuse existing planner/locks/transaction; separate delete rows, validate actions/duplicate refs, reverse-order deletes after all upserts; rollback previews while retaining successful counts/warnings; failures retain zero counts/empty warnings.
- `Import/AssetImportService.cs`: inject the existing CRUD service.
- New `Import/WorkbookSync.cs`: scoped external-ref resolution, CRUD delete dispatch, batched nearest-pole warnings.
- `Import/WorkbookSheets.cs`, `Import/WorkbookDocument.cs`: optional action column on four sheets; minimal headers for delete-only sheets; invalid actions reach row validation. Fixture header behavior stays unchanged.
- `Crud/AssetCrudService.cs`: pole delete joins an existing transaction; standalone CRUD still owns/commits its own transaction.
- `Export/AssetExportWorkbook.cs`: action dropdown matches the shared layout and regenerated templates, as required by the existing export/template consistency test. Exported action cells remain blank.
- New `tests/LuxMap.Api.Tests/AssetImportWorkbookSyncTests.cs`: preview inserts/updates/unchanged/deletes and stamp preservation, audit/notification rollback, QR cleanup/audit reuse, tree replacement/reverse deletes, FK refusals and rollback, unknown refs, action validation, minimal headers, duplicate actions, fixture header behavior, near/far DB/file neighbours, scope/no-GPS/self exclusion, warning cap across batches.
- `tests/LuxMap.Api.Tests/AssetWorkbookTestContext.cs`: optional preview flag in the upload helper.
- `scripts/make_asset_workbook_template.py`, both `docs/templates/assets-workbook*.xlsx`, `docs/templates/README.md`: action/dropdowns, preview instructions, result semantics.
- `docs/contract-drift.md`: appended additive WB-22…WB-25; owner regenerates OpenAPI.
- `tracking.html`: implementation and remaining owner verification. This report.

## Delete reuse and transaction behavior

Calls `AssetCrudService.DeletePoleAsync`, `DeleteFeederAsync`, `DeleteCabinetAsync`, and `DeleteSegmentAsync` directly. No duplicated FK preflight, raw delete implementation, ExecuteDelete, or guard bypass. CRUD performs tracked deletes through SaveChanges/CommuneWriteGuard and retains its existing audit path for QR/photo cleanup. Asset rows themselves retain existing CRUD audit behavior; no new asset audit mechanism was introduced.

The coordinator saves all upserts first, then deletes poles → feeders → cabinets → segments. The pole CRUD transaction adjustment preserves its lock, QR removal and photo removal inside the workbook transaction. CRUD `ASSET_IN_USE`/`ASSET_NOT_FOUND` failures become workbook row errors, retaining the refusal and table/constraint details. A CRUD refusal stops remaining deletes and immediately rolls back/clears tracking before any further query. Other unexpected failures are not swallowed. Unknown external refs are scoped row errors.

Successful previews execute this same path and explicitly roll back; counts and warnings survive only in the response. PostgreSQL sequences can advance on rolled-back inserts, as in existing failed imports; previews do not reserve IDs or freeze the later commit's outcome.

## Bounded near-duplicate query

After upserts/deletes, valid file pole refs resolve in one query to at most 5000 positioned poles. Each batch of at most 100 builds one SQL `UNION ALL` statement with at most 100 nearest-neighbour branches/results. Each branch scopes the commune, excludes the same ref/ID, filters the bare 4326 geometry with `ST_Intersects` against an explicit 4326 bounding box, then refines and orders using `SpatialFunctions.DistanceMeters` (3405) with `<= 3`. The conservative 0.001-degree bbox is only a coarse filter in Vietnam, never a metre measurement. No transformed geometry leaves SQL.

At most 51 proximity-query round trips for 5000 positioned input poles (one positions query + 50 batches), no per-row database calls, no materialized all-pairs result. Both DB and workbook neighbours share the transaction's saved positions. Each qualifying input row gets one warning naming the nearest other ref (ID fallback for a DB pole without a ref) and distance, on the ticket's requested `pole_lat` column. The combined warnings use the existing 100-entry cap with the real total retained.

## Verification — actual output

✅ API build, exit **0**:

```text
$ dotnet build src/LuxMap.Api --disable-build-servers --no-restore -m:1 -p:UseSharedCompilation=false
Build succeeded.
    0 Warning(s)
    0 Error(s)
Time Elapsed 00:00:01.37
```

✅ Test-project build, exit **0** (tests compiled, not executed):

```text
$ dotnet build tests/LuxMap.Api.Tests --disable-build-servers --no-restore -m:1 -p:UseSharedCompilation=false
Build succeeded.
    0 Warning(s)
    0 Error(s)
Time Elapsed 00:00:07.92
```

Initial `--no-restore` build failed NETSDK1004 because this worktree had no assets files. Restore succeeded from cached packages; online vulnerability lookup emitted NU1900 because the NuGet feed was unreachable. A subsequent restore used the command-line `-p:NuGetAudit=false` for this restricted-network build only; no repository setting/package manifest was changed. Final builds above are clean.

✅ Regenerated both templates with the supplied runtime (system python3 lacks openpyxl):

```text
$ /Users/nhm809/.cache/codex-runtimes/codex-primary-runtime/dependencies/python/bin/python3 scripts/make_asset_workbook_template.py
# exit 0
assets-workbook.xlsx: five asset sheets checked; action appended with dropdown on four only; guide title retained.
assets-workbook.example.xlsx: five asset sheets checked; action appended with dropdown on four only; guide title retained.
```

✅ Standalone manual probe, exit **0**, referencing the actual built service and invoking its query builder/OpenXml reader without a DB connection:

```text
$ dotnet /private/tmp/asset-sync-probe/bin/Debug/net10.0/probe.dll
Actual workbook query translated: 100 inputs, 99 UNION ALL operators; raw geom bbox, EPSG:3405 refinement; no DB connection.
assets-workbook.xlsx: actual OpenXml workbook reader accepted template, zero errors.
assets-workbook.example.xlsx: actual OpenXml workbook reader accepted template, zero errors.
delete-only.xlsx: minimal headers accepted for all four sheets; action values deferred to row validation.
invalid-action.xlsx: minimal headers accepted for all four sheets; action values deferred to row validation.
```

✅ `git diff --check`: exit 0, no output. `git diff --cached --name-only`: no output (nothing staged). Reviewed the implementation diff.

## Could not verify / owner follow-up

⚠️ **Tests not run.** Docker/Testcontainers/Postgres are unavailable by the ticket's sandbox constraint. No API/DB integration test, rollback/stamp/audit behavioral assertion, FK refusal execution, real distance result, EXPLAIN/GIST selection, 5000-row performance measurement, or sabotage check was executed. The standalone checks establish SQL translation and parsing, not database behavior.

Owner should run the workbook sync/workbook/export tests and existing CRUD pole-delete/QR/photo tests, then the full regression suite; perform the rollback/delete/distance guard sabotage checks, inspect the actual spatial query plan, and regenerate/lint OpenAPI. Excel/LibreOffice visual opening is also unverified. WP5/WP6 notification remains pending in drift; no messages sent.

📌 No implementation questions remain. `pole_lat` intentionally follows this ticket's warning-column requirement although current workbook geometry input is `geom_wkt`. Preview counts describe the transaction's current data; a later normal upload replans against the then-current data.
