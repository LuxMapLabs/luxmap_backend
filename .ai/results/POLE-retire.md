# POLE-RETIRE — implementation evidence

User authorized implementation of `.ai/tasks/POLE-retire.md` and explicitly prohibited committing. The ticket records Mỹ's schema/API decision; implementation proceeded within that approved scope. No commit, push, migration apply, or server operation was performed. Generated OpenAPI JSON was not edited.

Implementation and the complete list of hidden/preserved readers, batch skip reasons, and rollback limits: [`docs/pole-retirement.md`](../../docs/pole-retirement.md). Progress remains in `tracking.html` only.

## Build (actual output)

Dependencies restored from the existing local cache; no dependency manifest changed:

```text
dotnet restore --disable-build-servers --source /Users/nhm809/.nuget/packages -p:NuGetAudit=false --disable-parallel -m:1
```

NuGet auditing was disabled only for this offline restore invocation; repository audit settings are unchanged. An initial normal build stalled during restore. An unrestricted build approval request failed with `approval request failed` (no rejection reason supplied); cached restore unblocked the build inside the sandbox.

```text
dotnet build --no-restore --disable-build-servers -m:1
Build succeeded.
    0 Warning(s)
    0 Error(s)

Time Elapsed 00:00:09.48
```

All integration tests, including the new retirement/workbook cases and additions to QR, sync and survey-publication tests, compiled. Per the ticket's explicit sandbox/no-Docker instruction, integration tests were **not run**. No test pass count or live database behavior is claimed. Runtime guard sabotage checks remain for the PostGIS run.

## Offline migration/model inspection (actual output)

A temporary design-time factory was used only to scaffold the single migration without starting the application host, then deleted. Its compiled helper is absent from the final source tree. A separate temporary console reads the module catalog/model and calls `HasPendingModelChanges`, `IMigrator.GenerateScript` in both directions and `ToQueryString`; it does not open a database connection.

```text
dotnet /private/tmp/luxmap-pole-model-check/bin/Debug/net10.0/Check.dll
Pending model changes: False
Generated Up SQL: 5119 characters; Down SQL: 1955 characters
Pole retirement triggers in Up: 20
Work-order pole coverage translated to SQL: 2352 characters
```

Reviewed generated `/private/tmp/pole-retire-up.sql` and `/private/tmp/pole-retire-down.sql`: Up drops only the two authorized indexes, adds one nullable timestamp, rebuilds the partial indexes, creates 19 direct pole triggers and one indirect work-order/fault trigger. Down removes these triggers/functions/column and restores both old unique indexes. Snapshot diff contains only the new column and the two filters. Rollback after code reuse requires resolving duplicate codes first; it must not purge history automatically.

## Other checks

```text
Python ast.parse(docs/openapi/tools/gen_consolidated_spec.py): OpenAPI generator Python syntax: OK
git diff --check: exit 0, no output
git diff --name-only -- 'docs/openapi/*.json': no output
```

## Limits surfaced

A future-dated active fitting cannot receive today's UTC removal date without violating the existing CHECK, so retirement returns 400 until the dossier is corrected. Current maintenance-due supports only cabinet/node; no pole category was invented. Historical sweep coverage keeps its immutable GIS snapshot. Integration tests, migration apply/down/reapply, and runtime sabotage need the isolated Docker/PostGIS test environment.

**Claude kiểm (18/12):** đổi luật mã bóng theo cách A, sửa 3 test mới, chạy toàn bộ test và phá thử chốt trả mã.
