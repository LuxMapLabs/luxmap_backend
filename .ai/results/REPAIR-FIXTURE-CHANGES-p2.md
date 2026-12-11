# REPAIR-FIXTURE-CHANGES — Phase 2

Implemented RFC-1…10, including the previously later /poles and inventory metadata items.
Branch: feat/REPAIR-FIXTURE-CHANGES. No commit or push; Contract/OpenAPI JSON untouched.

## Files changed
- `.ai/results/REPAIR-FIXTURE-CHANGES-p2.md`
- `docs/contract-drift.md`
- `docs/development.md`
- `scripts/copy_dev_to_supabase.py`
- `src/LuxMap.Modules.Assets/Configurations/AssetConfigurations.cs`
- `src/LuxMap.Modules.Assets/Crud/AssetContracts.cs`
- `src/LuxMap.Modules.Assets/Crud/AssetCrudService.cs`
- `src/LuxMap.Modules.Assets/Crud/FixtureInput.cs`
- `src/LuxMap.Modules.Assets/Entities/Fixture.cs`
- `src/LuxMap.Modules.Sync/SyncContracts.cs`
- `src/LuxMap.Modules.Sync/SyncPushService.cs`
- `src/LuxMap.Modules.WorkOrders/Configurations/WorkOrderConfigurations.cs`
- `src/LuxMap.Modules.WorkOrders/Configurations/WorkOrderFixtureChangeConfiguration.cs`
- `src/LuxMap.Modules.WorkOrders/Entities/RepairEvidence.cs`
- `src/LuxMap.Modules.WorkOrders/Entities/WorkOrderFixtureChange.cs`
- `src/LuxMap.Modules.WorkOrders/WorkOrderEvidence.cs`
- `src/LuxMap.Modules.WorkOrders/WorkOrderFixtureChanges.cs`
- `src/LuxMap.Modules.WorkOrders/WorkOrderPoles.cs`
- `src/LuxMap.Modules.WorkOrders/WorkOrderRequests.cs`
- `src/LuxMap.Modules.WorkOrders/WorkOrderResponses.cs`
- `src/LuxMap.Modules.WorkOrders/WorkOrderService.cs`
- `src/LuxMap.Modules.WorkOrders/WorkOrdersController.cs`
- `src/LuxMap.Persistence/Migrations/20261211032210_AddWorkOrderFixtureChanges.Designer.cs`
- `src/LuxMap.Persistence/Migrations/20261211032210_AddWorkOrderFixtureChanges.cs`
- `src/LuxMap.Persistence/Migrations/LuxMapDbContextModelSnapshot.cs`
- `src/LuxMap.Shared/Contracts/Errors/ErrorCodes.cs`
- `tests/LuxMap.Api.Tests/SurveyPublicationTests.cs`
- `tests/LuxMap.Api.Tests/WorkOrderFixtureChangeTests.cs`
- `tests/LuxMap.Api.Tests/WorkOrderRepairStatusTests.cs`
- `tests/LuxMap.Api.Tests/WorkOrderTests.cs`
- `tests/LuxMap.Persistence.Tests/FixtureReplacementBatchTests.cs`
- `tracking.html`

## Migration
- `20261211032210_AddWorkOrderFixtureChanges` — generated with dotnet ef, Up/Down and offline SQL inspected.
- Adds report table, scoped Restrict FKs/indexes/CHECKs, fixture.manufacturer and fixture_label evidence checks.
- Same-commune pole FK is DB-only; Down refuses retained reports/manufacturer/label data before symmetric removal.

## Tests added
PostGIS tests are in WorkOrderFixtureChangeTests.cs (partial WorkOrderTests, shared AssetDatabaseCollection):
- `Fixture_actions_save_reports_at_complete_and_apply_only_at_verify` — All four actions, missing inventory, deferred writes, retirement/install, pole-derived source, fault/status outcomes, single Completed/Verified audits.
- `Fixture_warranty_uses_the_replacement_date_and_never_stores_months` — Null, zero and 120 months; expiry from replacement date; months round-trip without a column.
- `Fixture_complete_checks_in_service_state_without_writes` — Replaced requires an active fixture; installed_new requires none; no completion writes on failure.
- `Fixture_reports_require_only_fault_poles_and_allow_optional_road_poles` — Only fault-bearing poles are required; optional poles on the order may also be reported.
- `Fixture_changes_are_rejected_on_every_other_work_order_kind` — Inspection, survey, GPS and maintenance reject the field through HTTP and sync.
- `Fixture_input_is_validated_in_the_service_for_http_and_sync` — Service validation of action/date/watt/count/months/text bounds through HTTP and sync, with pole_ids.
- `Fixture_report_rejects_duplicates_unrelated_poles_server_fields_and_action_only_fields` — Duplicate/unrelated poles, not_fixed note, server-owned fields and action-only metadata.
- `Fixture_label_is_repair_only_requires_a_target_and_substitutes_for_a_missing_reason` — Repair-only labels, required pole membership, mandatory label or reason, valid label upload/verification.
- `Fixture_return_resubmission_replaces_the_entire_report_and_audits_each_submission` — Return/resubmit overwrites retained keys, removes omitted keys, preserves submission audit history.
- `Fixture_verify_refuses_changed_inventory_and_rolls_back_everything` — Retired/replaced/installed inventory between completion and verification yields FIXTURE_STATE_CHANGED and no writes.
- `Fixture_not_fixed_releases_the_fault_for_another_repair_which_can_close_it` — not_fixed releases the link; the still-in_progress fault can be assigned to and closed by another repair.
- `Fixture_sync_conflicts_keep_pole_details_and_do_not_record_receipts` — All five completion conflict codes preserve details.pole_ids in sync; rejected operations leave no receipt.
- `Fixture_sync_completion_replays_and_keeps_the_report_for_verification` — Successful offline completion/replay stores one report/audit and defers fixture creation to verification.
- `Fixture_inventory_metadata_round_trips_and_codes_include_retired_fittings` — Inventory create/update/read manufacturer/model/code, own-code update, omission clears manufacturer, retired codes remain taken.
- `Fixture_verify_rechecks_completion_requirements_and_writes_nothing_on_error` — Verification rechecks required reports, action state, label and code uniqueness; error rolls back order/fault/status/assets.
- `Fixture_mixed_repairs_close_only_fixed_poles_and_release_every_link` — Mixed outcomes close only fixed poles, omit not_fixed from status publication and release all links.
- `Fixture_replacement_date_survives_return_and_month_end_warranty_uses_calendar_months` — Engineer date survives return/resubmit; Jan-31 + one calendar month = Feb-28.
- `Fixture_changes_reject_duplicate_codes_in_a_submission_but_allow_them_in_another_commune` — Duplicate submission codes name both poles; identical codes in another commune are allowed.
- `Fixture_changes_do_not_leak_through_another_engineer_or_commune` — Foreign/unrelated poles rejected; report reads/writes remain limited to the assigned engineer/commune.
- `Fixture_change_schema_has_same_commune_restrict_foreign_keys_and_full_commune_index` — Catalog: six Restrict FKs, same-commune pole FK, full commune index; cross-commune update rejected.
- `Fixture_verify_locks_the_pole_and_in_service_fixture_even_for_an_in_place_repair` — FOR NO KEY UPDATE proves verification locks pole and active fixture even without fixture writes.
- `Fixture_replacement_cannot_retire_a_fixture_before_its_recorded_installation` — Existing removed-after-install invariant produces a per-pole 400 before any retirement.
- `A_single_save_retires_the_old_fixture_before_inserting_its_replacement_and_linking_the_report` — no-DB EF batch ordering test in FixtureReplacementBatchTests.cs.
- Existing repair-status helper now submits explicit in-place reports; teardown removes report rows before parents; direct service constructor updated.

## Verification
✅ `dotnet build --disable-build-servers -m:1 -p:RestoreDisableParallel=true` passed; final source also rebuilt with `--no-restore`.
Final command: `dotnet build --disable-build-servers --no-restore -m:1` (exit 0). Actual output:
```text
    23 Warning(s)
    0 Error(s)

Time Elapsed 00:00:08.21
```
- Warnings are NU1900: sandbox network cannot retrieve NuGet vulnerability data; audit was not disabled.
- CLI used temporary DOTNET_CLI_HOME/NUGET_HTTP_CACHE_PATH and the existing package cache; single-node MSBuild avoids sandbox IPC hangs.
✅ `dotnet ef migrations has-pending-model-changes … --no-build`: “No changes have been made to the model since the last migration.”
✅ Offline migration SQL generated; `git diff --check` clean; no Contract/OpenAPI JSON changes.
✅ No-DB batch assertion invoked directly with a temporary console harness (exit 0):
`PASS: replacement batches retire, insert, then link in a single save.`
⚠️ VSTest could not start even that no-DB test: `SocketException (13): Permission denied` binding its listener; `Test Run Aborted.`

## Deviations / least-surprising choices
- Report note (≤2000) stays on the report; it is not copied into fixture.note (existing ≤1000).
- Zero months stores replaced_on exactly. Existing WarrantyWindow remains inclusive: expiring on that date, expired the following day.
- Existing removal CHECK also rejects replaced_on before the old installation date (per-pole 400).
- Inventory previously only read lamp_code/lamp_model; POST/PUT now accept them to implement the requested duplicate-code checks, with full-replacement semantics.
- Resubmission replaces the logical set atomically: EF overwrites all fields of retained keys, deletes omitted keys and inserts new keys, rather than physically deleting/reinserting identical keys.
- These choices are also recorded in docs/contract-drift.md; no undecided architectural choice remains.

## Left undone / remaining verification
⚠️ PostGIS integration tests, break-tests and migration apply/rollback/reapply not run: no Docker/Postgres in this sandbox, as specified.
⚠️ OpenAPI export/generator/lint intentionally deferred to the user; generated JSON and docs/api-contract-v1.1.md were not edited.
- No commit, as requested. tracking.html and development instructions updated.

## Owner verification (Claude, 11/12/2026)
- Fixed a Codex test that assumed the order listed one pole (a second pole shares the planted road).
- Inventory PUT: omitted `manufacturer` / `lamp_model` / `lamp_code` are now **kept**, null clears (AM-C2); Codex's "omitted clears"
  would have wiped lamp codes on every edit from the current web form.
- Added RFC-11 (declared poles publish `normal`, still dated `completed_at`) and RFC-12 (`WorkOrders:RequireFixtureChanges`,
  default off; test host sets it on) with tests `Fixture_declared_poles_return_to_normal_at_verify_dated_at_completion` and
  `Fixture_reports_stay_optional_for_the_old_app_until_required_by_configuration`.
- Break-tests, each red then restored: RFC-11 union, RFC-12 early return, FIXTURE_STATE_CHANGED, not_fixed exclusion, PUT keep.
- Migration up / down to `AddReviewedAssetImport` / reapply on a throwaway PostGIS container: clean. Down refusal with data not exercised.
- OpenAPI regenerated; lint needed the same untyped-object fix for `SyncConflict.details` as `SyncError.details`.
