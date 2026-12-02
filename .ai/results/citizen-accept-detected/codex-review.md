**VERIFIED — The lifecycle change is small, but the ticket needs a few corrections.** This was a static, read-only review; I did not run tests.

1. **VERIFIED — Removing the transition changes acceptance to `detected`.** The constructor already sets `Detected`, `FieldReport`, pole-derived scope/source, and Manager `reported_by`; the immediate confirmation is at `src/LuxMap.Modules.Faults/FaultReportService.cs:217`. `CitizenReviewService.AcceptAsync` is its only caller (`src/LuxMap.Modules.Citizen/CitizenReviewService.cs:169`).

   **VERIFIED — It is not literally the only production edit needed to satisfy the ticket.** The creation audit explicitly includes `ConfirmedBy` (`FaultReportService.cs:221`), so removal leaves `"confirmed_by": null`; audit serialization uses default JSON options without null omission (`src/LuxMap.Persistence/Audit/AuditTrail.cs:50`; `src/LuxMap.Shared/Serialization/LuxMapJsonOptions.cs:23`). Remove that payload member if “does not contain confirmed_by” is intentional, and remove the now-unused constructor dependency at `FaultReportService.cs:88`.

2. **VERIFIED — The inspection path works structurally.** Manager creates an inspection using `fault_ids`; scope-filtered faults determine its commune, and assignment requires an unlocked field engineer covering that commune (`src/LuxMap.Modules.WorkOrders/WorkOrderService.cs:205`, `:408`; `AutoDispatchQueries.cs:18`). Capabilities admit Manager management and engineer execution/sync (`src/LuxMap.Shared/Authorization/LuxMapPolicies.cs:154`). Work orders have commune and assignee filters (`src/LuxMap.Persistence/Conventions/CommuneScopeBuilderExtensions.cs:101`).

   **VERIFIED — Correct the ticket’s “inspection only accepts detected” statement.** Inspection accepts all open statuses; **Proposes** limits inspection proposals to detected (`src/LuxMap.Modules.WorkOrders/WorkOrderRules.cs:9`). Suggestions and auto-dispatch use that rule without requiring CV source (`SchedulingSuggestions.cs:170`; `AutoDispatchQueries.cs:88`).

   **VERIFIED — Engineers submit outcomes on completion; Manager verification confirms `fault_present`, with that verifying Manager as `confirmed_by`.** It is not the accepting Manager unless they are the same person (`WorkOrderService.cs:626`, `:685`; `src/LuxMap.Modules.Faults/FaultTransitions.cs:26`).

   **VERIFIED — `fault_absent` is an operational follow-up, not a permanent hold.** Non-IoT faults remain detected, but verification releases every link (`WorkOrderService.cs:695`, `:707`). Manager must then PATCH `fault_status=rejected`, preferably with an explanatory note, or arrange another inspection. Confirm/reject remains available because only active repairs suppress review (`src/LuxMap.Modules.Faults/FaultReviewRules.cs:18`). No automatic-rejection change is needed.

3. **VERIFIED — Duplicate handling already includes detected QR faults.** Accept checks open statuses and effective type; detail uses the same open set for candidates and acceptable types; merge accepts any open fault on that pole without changing it (`CitizenReviewService.cs:46`, `:157`, `:202`, `:306`, `:334`). A second report therefore receives `OPEN_FAULT_EXISTS` and can merge.

   **VERIFIED — Detected already includes engineer reports, so it is not a CV-only backend state** (`FaultReportService.cs:165`). QR construction assigns neither cluster nor IoT origin; IoT auto-attachment requires an origin node (`FaultReportService.cs:210`; `src/LuxMap.Modules.WorkOrders/ActiveWorkOrderLookup.cs:27`). Published observations also suppress duplicate lamp faults across sources; they do **not** automatically upgrade the existing QR fault (`src/LuxMap.Modules.Survey/Review/ReviewedPolePhotoPublisher.cs:70`).

4. **VERIFIED — Other consumers need no lifecycle rewrite.** Fault lists preserve status/source; Manager actions come from review rules (`src/LuxMap.Modules.Faults/FaultQueryService.cs:156`). Map open-fault counts include detected, while lamp status remains independently published (`src/LuxMap.Modules.Map/Features/MapQueryService.cs:149`, `:171`). Acceptance and inspection confirmation do not publish lamp status (`CitizenReviewService.cs:168`; `WorkOrderService.cs:685`).

   **VERIFIED — Statistics retain their existing meaning:** fixture statistics use current pole status; citizen feedback and screening use report decisions, not eventual fault confirmation (`src/LuxMap.Modules.Statistics/StatisticsService.cs:85`, `:155`, `:295`). Thus screening agreement remains **triage agreement**, even after later fault rejection. Acceptance emits no notice; assignment/completion/verification retain their notices (`FaultReportService.cs:199`; `WorkOrderService.cs:448`, `:734`).

   **VERIFIED — Sync includes detected open faults and assigned inspection details**, including unsegmented poles through active assignments (`src/LuxMap.Modules.Sync/SyncBundleService.cs:53`, `:129`; `FaultQueryService.cs:103`). Citizen photos remain Manager-only (`CitizenReviewService.cs:328`).

5. **VERIFIED — No public confirmation promise exists.** Public lookup returns pole metadata; receipt exposes no queue/fault status (`src/LuxMap.Modules.Citizen/PublicReportService.cs:34`, `:58`).

   **ASSUMPTION — Required documentation work:** supersede D-18 through CAD; update CQ-3/PC-6 (`docs/contract-drift.md:2199`, `:2258`), citizen trap (`docs/agents/traps/citizen.md:71`), inspection guidance (`docs/agents/traps/faults-workorders.md:150`), XML comments (`CitizenReportsController.cs:70`, `CitizenReviewService.cs:117`, `FaultReportService.cs:190`), generator description (`docs/openapi/tools/gen_consolidated_spec.py:456`), regenerated specs, and tracking. Preserve historical decisions.

6. **VERIFIED — Two tests encode immediate confirmation:** `Accepting_makes_a_confirmed_field_report_fault_from_the_poles_data_and_the_report_points_at_it` and `Citizen_accept_on_unassigned_pole_keeps_location_commune_source_and_audits` (`tests/LuxMap.Api.Tests/CitizenReviewTests.cs:42`, `:83`).

   **ASSUMPTION — Add integrated tests:** accept→detected/null confirmation/audits/actions/map/statistics; assignment→engineer bundle/start/complete→Manager verification; absent→released link→manual rejection; second QR→409→merge. Restore `Apply(Confirmed)` as the mutation: the new pre-inspection assertions must fail.

7. **VERIFIED — Web already routes detected faults to inspection** (`wt-web-citizen-cv-b/src/pages/dashboard/ManagerDashboardPage.tsx:91`; `src/pages/work-schedule/components/PoleSelector.tsx:62`). **ASSUMPTION — Tell WP5/WP6:** accepted means triaged, repair must wait, and absent requires manual rejection; mobile behavior remains unverified.

   **ASSUMPTION — Smallest plan:** correct ticket wording; update decision/docs; change transition/payload/dependency; add focused tests; run full suite and mutation; regenerate/lint specs; review, update tracking, commit. Exclude migrations, historical data changes, FSM/capability changes, automatic rejection, client edits, and CV-auto slice C.

CHANGE-TICKET: correct inspection eligibility, resolve audit-field absence, and add absent/release, duplicate, sync, and consumer regression coverage.