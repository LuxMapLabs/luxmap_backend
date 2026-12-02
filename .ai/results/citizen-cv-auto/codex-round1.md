**Recommendation:** keep review status unchanged, deliver an actionable queue first, then use a dedicated polling `BackgroundService` for inference. CV should provide supporting evidence; it should never demote a reported outage.

**1. Findings**

All **VERIFIED** findings below come from code read at backend `fa019e4` and web `origin/dev` `83744e1`. No files were changed.

- **VERIFIED — Current behavior matches the problem.** Queue ordering is `last_submitted_at DESC`; pagination happens before submission/photo enrichment. Only detail reads invoke hinting. See [CitizenReviewService.cs:67](/Users/nhm809/Documents/LuxMap/wt-codex-citizen-cv/src/LuxMap.Modules.Citizen/CitizenReviewService.cs:67) and [CitizenReviewService.cs:97](/Users/nhm809/Documents/LuxMap/wt-codex-citizen-cv/src/LuxMap.Modules.Citizen/CitizenReviewService.cs:97).

- **VERIFIED — Scheduled inference can delay unrelated jobs.** The worker claims one job and awaits its completion before claiming another. The next interval starts after completion; it is not a fixed minute schedule. The default lease is 300 seconds, with no renewal or execution deadline in this runner. Lease fencing protects scheduler completion bookkeeping, not business writes. Meanwhile, IoT diagnostics requests a five-second interval. See [ScheduledJobRunner.cs:119](/Users/nhm809/Documents/LuxMap/wt-codex-citizen-cv/src/LuxMap.Persistence/Jobs/ScheduledJobRunner.cs:119), lines 75–88, and [IotDiagnosticJob.cs:28](/Users/nhm809/Documents/LuxMap/wt-codex-citizen-cv/src/LuxMap.Modules.IOT/Jobs/IotDiagnosticJob.cs:28).

- **VERIFIED — Model sharing is already supported.** `YoloModel` is a lazy singleton. Its semaphore covers decoding through inference, defaults to two concurrent calls, and each call owns its tensor and `RunOptions`; cancellation terminates that run. See [AIModule.cs:28](/Users/nhm809/Documents/LuxMap/wt-codex-citizen-cv/src/LuxMap.Modules.AI/AIModule.cs:28), [YoloModel.cs:89](/Users/nhm809/Documents/LuxMap/wt-codex-citizen-cv/src/LuxMap.Modules.AI/Detection/YoloModel.cs:89). ONNX Runtime 1.20.1 explicitly supports concurrent session runs. However, two calls do **not** mean two CPU threads: default inference uses internal parallelism. [Runtime source](https://raw.githubusercontent.com/microsoft/onnxruntime/v1.20.1/onnxruntime/core/session/inference_session.h), [threading documentation](https://onnxruntime.ai/docs/performance/tune-performance/threading.html).

- **VERIFIED — Capacity evidence is limited.** Deployment puts API, inference, Postgres and MinIO on one VPS; 4 vCPU/8 GB is a recommendation, not verified live capacity. The model report records a 10.6 MB artifact and 126 ms median Colab CPU inference—not VPS latency or resident memory. Decoded images, tensors and native allocations add memory. See [vps.md:18](/Users/nhm809/Documents/LuxMap/wt-codex-citizen-cv/docs/deploy/vps.md:18), [report.json:26](/Users/nhm809/Documents/LuxMap/wt-codex-citizen-cv/docs/ai/model-v4/report.json:26). **ASSUMPTION:** production has enough spare capacity; benchmark it.

- **VERIFIED — OFF requires positive detection.** Exactly one postprocessed detection, acceptable luma and class `out` produce OFF. `normal` means ON, not adequate brightness. Zero detections, multiple detections or excessive mean luma produce inconclusive. This counts **detected** lamps, not actual lamps in the scene. The hinter receives no target-pole identity. See [YoloSingleLampPhotoHinter.cs:19](/Users/nhm809/Documents/LuxMap/wt-codex-citizen-cv/src/LuxMap.Modules.AI/Detection/YoloSingleLampPhotoHinter.cs:19). Citizen-phone accuracy is unproven: validation/test contain field-video frames; phone-like standalone images are training-only. Test `out` precision/recall are 0.83/0.91 on only 22 out boxes. [Model README:15](/Users/nhm809/Documents/LuxMap/wt-codex-citizen-cv/docs/ai/model-v4/README.md:15).

- **VERIFIED — Existing verdicts hide incomplete analysis.** One ON photo plus unhinted/inconclusive photos can yield `cv_on`; ON+OFF yields inconclusive. Claims collapse to out before dim, otherwise other, losing pole-damage specificity. This is descriptive screening, not an urgency policy. [StatisticsService.cs:319](/Users/nhm809/Documents/LuxMap/wt-codex-citizen-cv/src/LuxMap.Modules.Statistics/StatisticsService.cs:319).

- **VERIFIED — Persistence safety exists, duplicate computation remains.** Inference runs outside transactions. Photo locks and a null-hint recheck ensure only the winner saves hints and one `analyzed` event. Failures remain null; the ten-minute backoff is instance-local and disappears on restart. [CitizenReviewService.cs:298](/Users/nhm809/Documents/LuxMap/wt-codex-citizen-cv/src/LuxMap.Modules.Citizen/CitizenReviewService.cs:298), [CitizenHintBackoff.cs:13](/Users/nhm809/Documents/LuxMap/wt-codex-citizen-cv/src/LuxMap.Modules.Citizen/CitizenHintBackoff.cs:13).

- **VERIFIED — Scope requires deliberate handling.** `JobContextFactory` provides unfiltered candidate discovery and one-commune contexts for writes; `CitizenScopeFactory` serves public lookup/submission. `CitizenPhoto` itself has no commune scope: always establish ownership through its scoped submission/report. Audited changes require exactly one event per `SaveChanges`. [JobContextFactory.cs:10](/Users/nhm809/Documents/LuxMap/wt-codex-citizen-cv/src/LuxMap.Persistence/Jobs/JobContextFactory.cs:10), [CitizenReport.cs:138](/Users/nhm809/Documents/LuxMap/wt-codex-citizen-cv/src/LuxMap.Modules.Citizen/Entities/CitizenReport.cs:138), [AuditWriteGuard.cs:16](/Users/nhm809/Documents/LuxMap/wt-codex-citizen-cv/src/LuxMap.Persistence/Audit/AuditWriteGuard.cs:16).

- **VERIFIED — Web changes are essential.** `web@origin/dev:src/feature/citizen-reports/citizenReportsSaga.ts:31` fetches only page 1, size 200, across all statuses. `CitizenReviewPage.tsx:166` filters/paginates that subset locally. `ManagerDashboardPage.tsx:147` refreshes screening on entry/segment change; its timer refreshes IoT only. `CitizenScreeningCard.tsx:28` also overstates hints as confirmation.

**2. Where the draft is weakest, most severe first**

1. **“Suspected false alarm” creates an unsafe demotion.** A neighbouring lit lamp, old image, intermittent failure or malicious upload can contradict a genuine outage. Mean luma is only a daylight heuristic. Keep contradiction visible as “conflicting evidence,” without reducing urgency.

2. **Safety importance has no complete action path.** `pole_damaged` cannot currently create a fault: acceptance permits only backed `lamp_out`/`lamp_dim` claims. An urgent badge alone leaves the Manager stuck. [CitizenReviewService.cs:128](/Users/nhm809/Documents/LuxMap/wt-codex-citizen-cv/src/LuxMap.Modules.Citizen/CitizenReviewService.cs:128). “Other” may also contain danger; CV cannot assess it.

3. **Aggregation must respect submissions and freshness.** Photos from another send must not validate a particular claim. New sends must immediately affect triage and analysis completeness. Additional ON evidence must not erase an OFF/safety signal. `far_from_pole` is a location caveat, not proof of fraud; missing GPS proves nothing.

4. **Background execution transfers abuse costs.** Existing IP limits, 20 photos/code/night and storage budgets constrain uploads, not inference CPU. See [RateLimitSetup.cs:35](/Users/nhm809/Documents/LuxMap/wt-codex-citizen-cv/src/LuxMap.Api/Http/RateLimitSetup.cs:35), [CitizenOptions.cs:18](/Users/nhm809/Documents/LuxMap/wt-codex-citizen-cv/src/LuxMap.Modules.Citizen/CitizenOptions.cs:18). Unbounded draining is unsuitable.

**3. Recommended phases**

**First: useful triage without waiting for AI.** Keep status unchanged. Add derived priority/reasons, age, analysis coverage and an open-fault indicator to list/detail responses. Proposed ordering: reported safety concern, reported outage, other review; oldest first within each. CV badges remain separate. Suggest merge for relevant same-pole faults, never automatically.

Compute in SQL **before pagination**, using one Citizen-owned aggregation/policy definition shared with Statistics. Preserve published screening meanings; expose completeness separately. Do not store priority initially. Existing indexes do not index a cross-table derived rank; inspect query plans before adding indexes. Materialize only after measured need, with explicit invalidation on new sends, hints and fault changes.

This requires additive API changes, contract/OpenAPI updates, genuine server pagination, and modest visible-page polling. No initial schema migration is necessary.

**Second: autonomous inference.** Choose **(iii), a dedicated in-process polling worker**, initially one consumer. Existing null hints provide durable backlog discovery. Extract the inference/persistence module from detail orchestration; use `JobContextFactory`, fresh scoped contexts, bounded batches, per-photo deadlines and fair scheduling across communes/reports.

Reject synchronous submit and fire-and-forget tasks. A tightly bounded scheduled job is possible, but unnecessarily couples inference to operational jobs. A post-commit channel adds little at minute latency; add it only if measured latency warrants it, retaining database sweeps.

Remove direct detail inference once the worker owns processing, avoiding Manager/worker duplication. Retain conditional writes, artifact versions and one report’s audit per save. Recheck pending eligibility before persistence.

For restart-safe bounded retries, add minimal private retry metadata: attempts, next attempt and failure reason. That needs a small migration; keep failure distinct from inconclusive. Add global cooldown during model/storage outages. A migration-free pilot can retain memory backoff only with that limitation explicit.

**Notifications:** initial notices occur only when a report opens, not on repeat sends. [PublicReportService.cs:216](/Users/nhm809/Documents/LuxMap/wt-codex-citizen-cv/src/LuxMap.Modules.Citizen/PublicReportService.cs:216). Initially retain them and surface live urgency in the queue. Later escalation needs durable deduplication, same-transaction staging and agreed notification semantics; do not rewrite historical notices or invent an urgent enum casually.

**Required tests:** global ordering across pages; shared verdict parity; conflicting/new sends; no-photo/daylight/multiple-lamp cases; scope isolation; worker/Manager races and single audit; restart/retry fairness; notification deduplication; web access beyond 200 reports; mixed-load VPS latency/memory.

Explicitly defer brokers, separate deployments, stored priority, automatic decisions, model retraining and automatic dispatch.

**4. Owner-only decisions**

- What constitutes urgent, and what response time is promised?
- How should Managers resolve structural danger and hazardous “other” reports?
- Should later safety claims generate another notice?
- What inference budget and delay are acceptable?
- What citizen-photo validation is required before CV influences ordering?

✅ Verified by source inspection. ⚠️ No runtime/load tests; live capacity and citizen-photo accuracy remain unverified.