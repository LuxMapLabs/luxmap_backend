**I revise my recommendation: ship autonomous inference first, reuse the scheduler, retain lazy hinting, and defer retry persistence.** At four reports in thirty nights, my round-1 proposal carried too much infrastructure and queue work.

1. **Phase order — CONCEDE.** Inference directly addresses the owner’s complaint using existing photo hints, artifact versions, audit events, and ST-14 responses. No API or schema change is necessary. Queue improvements can follow independently; CV-based ordering needs persisted hints. One qualification: the dashboard refreshes screening on entry/filter changes, so inference alone will not update an already-open dashboard.

2. **Retry migration — CONCEDE.** Existing null hints already preserve the backlog, and `CitizenHintBackoff` skips failures for ten minutes. Combined with capped attempts and fair candidate selection, that is proportionate. Restart or another instance can retry sooner; a persistently broken photo can retry indefinitely. Those costs do not justify a migration at this volume. Keep failure as null, distinct from a successful `inconclusive` result. Revisit persistence if failures or deployment frequency make retries operationally significant.

3. **Dedicated worker — CONCEDE, with a time-bound qualification.** Use `IScheduledJob`. Six photos cap count, **not duration**: current processing awaits two object reads plus inference per photo. The [runner awaits each job serially](/Users/nhm809/Documents/LuxMap/wt-codex-citizen-cv/src/LuxMap.Persistence/Jobs/ScheduledJobRunner.cs:119).

   For six sequential photos, added blocking is approximately `6 × end-to-end photo time + persistence/discovery overhead`. The recorded 126 ms Colab inference median gives **0.76 seconds of inference alone**; it establishes no VPS bound. At one second per photo, blocking becomes approximately six seconds; at five seconds, thirty seconds. A diagnostics job becoming due during that run waits the remaining runtime, plus other scheduler contention. This is delay, not inevitable indefinite starvation.

   Add a run budget and cancellation through storage, inference, and persistence; verify cold initialization and cancellation latency. The default 300-second lease is not an execution timeout. Newest-first selection also needs rotation so repeated new sends cannot monopolize six slots.

   A dedicated worker costs separate health/monitoring integration, shutdown/recovery handling, and multi-instance ownership or duplicate-computation management. The scheduler already supplies these foundations.

4. **Remove lazy detail hinting — CONCEDE.** Keep it through the same extracted processing service. The [conditional photo writes](/Users/nhm809/Documents/LuxMap/wt-codex-citizen-cv/src/LuxMap.Modules.Citizen/CitizenReviewService.cs:337) already prevent duplicate persisted hints/audits for overlapping work. The real costs are duplicate computation and detail latency; neither presently warrants removal.

   Existing `CitizenReviewTests` explicitly depend on it: `The_hint_runs_once_per_photo_for_the_Manager_and_is_kept_with_its_model_version`, `The_real_model_gives_a_hint_with_the_detector_and_rules_version`, `The_hint_is_an_audited_automated_finding_written_once`, `One_opening_runs_the_model_on_at_most_HintsPerRequest_photos`, and `A_photo_that_could_not_be_hinted_does_not_starve_the_photos_after_it`. Preserve missing-model and unauthorized-reader behavior too.

5. **CV affecting order — CONCEDE, as advisory promotion.** Your tiers are defensible for this pilot, but promotion still pushes other outages farther down the queue.

   The attack is straightforward: upload an old or unrelated genuine OFF photo alongside an outage claim. The hinter checks detected lamps and brightness; it cannot establish pole identity, capture time, or honesty. “Any OFF” also gives repeated uploads more opportunities to obtain promotion, and contradictory ON evidence cannot cancel it.

   Precision 0.83 means 20 true versus four false `out` detections in that evaluation—not a 17% per-upload false-positive probability. Citizen-phone performance remains unmeasured. Show “OFF hint on an outage submission,” never “confirmed outage”; retain conflicting evidence and original report age. Safety claims remain first, including when their photos disagree. Hazardous free text under “other” remains a known blind spot.

6. **Second signal — CONCEDE.** Name it explicitly, for example `has_outage_off_evidence`: an OFF photo attached to a submission claiming out/dim. It answers a different question from ST-14’s report-wide verdict. Mixed ON/OFF can therefore be ST-14 `inconclusive` while this signal is true.

   The one-definition rule requires one implementation **per meaning**, not one meaning for every use. Preserve [ST-14’s existing verdict](/Users/nhm809/Documents/LuxMap/wt-codex-citizen-cv/src/LuxMap.Modules.Statistics/StatisticsService.cs:326); do not relabel this signal `cv_off`.

7. **Smallest slices**

   **A. Autonomous hints — ship first, roughly 1–2 days.** Extract processing from `CitizenReviewService`; add a Citizen job; update `CitizenModule`, tests, development documentation, and `tracking.html`. Retain lazy fallback. No API/schema change; document the changed execution timing. Three tests: unopened report gains versioned/audited hints; worker/detail overlap persists once; capped, cancellable processing skips failed photos and progresses across reports/communes. Smoke-check IoT delay on the VPS.

   **B. Visible freshness — ship next, roughly half–one day.** Touch `ManagerDashboardPage.tsx`, `CitizenScreeningCard.tsx`, and web tests/tracking. Refresh screening periodically while visible and correct the lazy-only/“confirmation” wording. No API/schema change. Three tests: background hints appear without navigation; polling stops on unmount; unavailable inference still permits review through existing actions.

   **C. Ranked queue — optional, roughly 2–3 days.** Touch Citizen query/contracts, one named triage policy, web API/saga/slice/types/review page, contract/OpenAPI, tests/tracking. Add the signal/reason, rank before pagination, use `created_at` within tiers, and wire server pagination. No migration; API behavior changes require agreement. Three tests: cross-page ordering; same-send relevance with mixed evidence; new sends preserve age and ON never removes OFF promotion.

   **C is not worth delaying A/B at this volume.** Retry persistence and a dedicated worker are not worth building now.

✅ Verified by source inspection; no files edited. ⚠️ Runtime latency and citizen-photo accuracy remain unverified.