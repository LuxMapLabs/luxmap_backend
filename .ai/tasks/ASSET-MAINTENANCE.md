---
ticket: ASSET-MAINTENANCE
title: Asset register fields + maintenance log (C) and a maintenance work-order flow for cabinets and IoT nodes (B)
status: ready
phase: 2
owner: codex
branch: feat/ASSET-MAINTENANCE
---

## Why
Review 1 committee: asset management is thin (no install/maintenance data; the power-management unit should own poles) and
there is no last-maintenance time. Registration v1.3 line 46: the Manager manages poles, feeders, segments "and maintenance
history". Main electrical cabinets (`electrical_cabinet`) and IoT nodes (`iot_node`) are the equipment that needs PERIODIC
maintenance; poles/fixtures are mostly repaired on failure (already covered by repair work orders and, on branch
`feat/POLE-last-maintenance`, a derived `last_maintained_at` for poles — do not redo that).

## Decided by Mỹ (09/12/2026) — do not reopen, design within these
1. Build BOTH parts, in this order: **C** (data foundation) then **B** (field workflow). C must stand on its own.
2. **C — fields (all nullable):**
   - `electrical_cabinet`: `install_date` (date), `managing_unit` (text), `rated_capacity_kva` (double, finite, > 0), `maintenance_interval_months` (int, 1..120).
   - `iot_node`: `install_date`, `maintenance_interval_months`.
   - `pole`: `install_date`, `managing_unit`.
   Feeder count per cabinet is derived from `feeder`, never stored.
3. **C — maintenance log:** a new append-only table (working name `asset_maintenance`), one row per maintenance done on a
   cabinet or an IoT node: asset kind, asset id, commune, performed_at (date or timestamptz — propose), performed_by (account),
   note, optional work_order_id, data_source, created_at. Derived at read time: `last_maintained_at`,
   `next_maintenance_due` (= last + interval; null when either is unknown), and a "due / overdue" list for the Manager.
   Manual entries (back-filling history) by **Manager only**.
4. **B — workflow:** a NEW `task_kind` value `maintenance` (not a reuse of `repair`: repair is tied to faults and requires an
   `after` photo). A maintenance work order targets one or more cabinets and/or IoT nodes, follows the existing lifecycle
   (open → assigned → in_progress → done → verified / cancelled), is done by the Field Engineer from the mobile app OFFLINE,
   and on **done** the server writes the log row(s) in the same transaction (one audit event per SaveChanges rule).
5. IoT nodes exist only on the team's TESTBED: maintenance of a node is testbed data and must carry the node's `data_source`,
   never `field`. Cabinets keep their own `data_source`.
6. Out of scope: an automatic job that creates maintenance work orders when due; Excel import/export of the new fields
   (branch `feat/ASSET-IMPORT-sync` is pending and touches the same sheets — list what the follow-up needs, do not design it in).

## Phase 1 — THIS run: survey and specify. Do NOT change any code, migration, test or doc outside `.ai/results/`.
Write `.ai/results/ASSET-MAINTENANCE-p1.md` with, each item backed by file:line references you actually read:
1. **Schema (C and B):** exact tables/columns/types, CHECK constraints (finite doubles per CLAUDE.md), FKs (Restrict by default; a
   cascade only with its guard), indexes (commune-leading → `HasIndex("CommuneId")` rule), `ICommuneScoped` / `HasCommuneReference`,
   audit (`IAudited`), append-only enforcement (how existing immutable tables do it: `IImmutableRecord`), versioning if any, how
   the WO→asset target is stored for B (new link table? like `WorkOrderPoleTarget`), `PrefixedId` prefix if rows get display IDs,
   `copy_dev_to_supabase.py` PLAN entries. Migration name(s) and a symmetric Down().
2. **Module boundaries:** which module owns the log (Assets? WorkOrders? IOT owns `iot_node`); the ports needed so no reverse
   project reference is added (see CLAUDE.md "Ranh giới module").
3. **Endpoints and shapes (snake_case, Contract §0 conventions):** read fields on cabinet / IoT node / pole reads; create/update
   requests for the new fields (respect the PUT-is-full-replace trap in docs/agents/traps/assets.md — say how absent fields behave);
   manual log POST + history GET; due/overdue list (filters, pagination, sort that is not `ORDER BY` bare id);
   for B: create maintenance WO (request shape, validation, who can target what), how it appears in WO list/detail,
   `GET /work-orders/{id}/poles` equivalent for cabinets/nodes, evidence photo rules (which kinds allowed/required), complete.
4. **Capabilities:** which `LuxMapPolicies` capabilities change or are added; literal test expectations to update.
5. **B in every channel:** `task_kind` everywhere it is switched on (grep all), state machine and transitions, notifications,
   follow-up / `case_id` chains (does maintenance chain with anything?), statistics/report queries that group by task_kind,
   auto-dispatch / scheduling suggestions that assume a pole or segment, `/sync/bundle` and `/sync/push` (offline create/complete
   for the engineer, `client_op_id` idempotency, capability per operation). List every place that would silently mis-handle
   an unknown kind.
6. **Consumer impact:** exact list of what Web (WP5) and Android (WP6) must change, flagged BREAKING vs additive. Adding a value to
   `task_kind` is a published-enum change: say whether `task_kind` is in Contract §1 / the OpenAPI enum and what the drift entry
   must say.
7. **Test plan** for phase 2 (integration tests on PostGIS, break-tests for each new guard).
8. **Effort and split:** propose commits (C first, then B) and rough size.
9. **D-items:** every real ambiguity as `D-x` with options and your recommendation. Do not decide architecture yourself.

## Constraints
- Read first: CLAUDE.md, `.ai/README.md`, `docs/database/erd.md`, docs/agents/traps/{assets,commune-scope,faults-workorders,
  iot-lighting,migrations,testing}.md, `docs/contract-drift.md` (recent entries), `src/LuxMap.Modules.WorkOrders/**`,
  `src/LuxMap.Modules.Sync/**`, `src/LuxMap.Modules.Assets/**` (Crud, Entities), `src/LuxMap.Modules.IOT/Entities/**`,
  `src/LuxMap.Shared/**/LuxMapPolicies*`.
- Sandbox: no Docker/DB. Do not commit, stage, or touch git history. Hard stop after writing the phase-1 result file.

## Phase 1 decisions — signed by Mỹ 09/12/2026 ("Duyệt tất cả")
Every recommendation in `.ai/results/ASSET-MAINTENANCE-p1.md` §9 is APPROVED as written:
D-1 (A: log in Assets, typed XOR refs, WorkOrders target link table, DB-only node FK with catalog test, `AMT` prefix width 6),
D-2 (performed_at UTC timestamptz; next due = local date + calendar months, clamped; `maintenance_status` unknown|upcoming|due|overdue;
existing agenda timezone), D-3 (new nullable fields on PUT: absent keeps, explicit null clears), **D-4 = A** (Manager creates and assigns
online; engineer starts/completes offline; no engineer-created WOs, no new create capability), D-5 (inventory `/assets/*` only; map
`install_date` keeps its fixture meaning), D-6 (one commune, all targets completed together, standalone case, no follow-up, default
bundle carries maintenance, named segment bundle unchanged), **D-7 = A** (one log row per WO × target at the first done; recomplete edits
only the WO report; new visit = new WO), D-8 (one active maintenance WO per asset; cabinet and node distinct), D-9 (optional WO-level
`observation` evidence only), D-10 (retained node identity; new log/target needs an active node; block node deletion while an
unreleased target exists, in both delete paths), D-11 (manual POST requires client_op_id; WO link server-owned; no edit/delete of
history), D-12 (limits as proposed), D-13 (due list + manual WO create only; no scheduling-suggestion category).

## Phase 2 — implementation, in two runs
- **Run C (now): commits C1 + C2 of §8** — register fields, `asset_maintenance`, migration(s), manual log POST, history GET, due list,
  read fields, D-3 presence semantics, capability probes, drift entries, copy PLAN, tests. NO `task_kind` change in this run.
- **Run B (later, after C is verified):** B1 + B2.
Write `.ai/results/ASSET-MAINTENANCE-p2.md` (append a section per run) with real terminal output. Build with
`dotnet build --disable-build-servers`; tests need Docker which the sandbox lacks — write them, say "not run"; the owner runs them,
the break-tests, the OpenAPI export and commits. Do not commit, stage, or touch git history. Read migration Up()/Down() you generate
before finishing (CLAUDE.md "Bẫy chung"); remove any unrequested Drop/Alter and any stray `xmin` column.

## Addendum 09/12/2026 — poles in the maintenance log (Mỹ: "Cách A")
Run **C3**, on this branch before the PR, after C1/C2 and the merge of `dev` (which carries PR #348):
- `asset_maintenance.asset_kind` gains `pole` (typed XOR column `pole_id`, composite FK `(pole_id, commune_id)` → `pole`, Restrict;
  CHECK widened; commune-leading index; migration additive, `Down()` refuses while pole rows exist). Manual POST / history GET accept
  `asset_kind=pole`; the row copies the pole's `data_source`. Manager-only writes as for cabinets / nodes.
- **Pole `last_maintained_at` = the later of** (a) the latest completed done / verified repair covering the pole (PR #348's rule,
  `IPoleMaintenanceLookup`) and (b) `MAX(performed_at)` of its `asset_maintenance` rows. New field
  `last_maintenance_source`: `repair | maintenance | null`; `last_maintenance_work_order_id` is set only when the source is `repair`.
  Applies everywhere #348 returns the field (`GET /map/poles/{id}`, `/assets/poles` list and detail); one set-based query per page.
  This changes the published meaning of #348's field: write the drift entry (and update #348's PLM entry) saying so.
- Repair work orders are NOT copied into `asset_maintenance` (one source of truth each).
- **No** `maintenance_interval_months` on poles and poles are **not** in `/assets/maintenance-due` (not decided; add later if asked).
- Run B note only: a `maintenance` work order may later target poles; not in this run.

## Addendum 09/12/2026 — Run B scope (Mỹ: "Chỉ tủ và node")
- A `maintenance` work order targets **only** electrical cabinets and IoT nodes. Poles and fixtures are **never** targets
  (reject `asset_kind=pole` and any pole/fixture id with 400). This supersedes the "Run B note only" line of the pole addendum.
- Completing a maintenance WO does **not** create, retire or edit fixtures; lamp replacement stays a Manager asset edit.
- Everything else follows the signed Phase 1 decisions (D-4 = A, D-6, D-7 = A, D-8, D-9, D-10, D-13) and `.ai/results/ASSET-MAINTENANCE-p1.md` §3.3, §5, §5.1, §5.2.
