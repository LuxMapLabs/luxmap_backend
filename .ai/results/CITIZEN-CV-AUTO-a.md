# CITIZEN-CV-AUTO A — implementation handoff (02/12/2026)

Only section A was implemented. No staging, commit, push, stash, checkout or reset. No changes to the protected files, migrations,
contracts, API, enums, dependencies or project references. The user owns committing this worktree.

## Files

- `src/LuxMap.Modules.Citizen/CitizenPhotoHintService.cs`: shared selection, inference, scope revalidation, conditional persistence and audit.
- `src/LuxMap.Modules.Citizen/CitizenPhotoHintJob.cs`: one-minute scheduled job, photo/time budgets and explicit-report test entry point.
- `src/LuxMap.Modules.Citizen/CitizenModule.cs`: singleton processing service and `IScheduledJob` registration.
- `src/LuxMap.Modules.Citizen/CitizenOptions.cs`: defaults and validation for both job limits.
- `src/LuxMap.Modules.Citizen/CitizenReviewService.cs`: retains lazy detail fallback through the shared service.
- `src/LuxMap.Modules.Citizen/CitizenHintBackoff.cs`: comment now includes job runs.
- `src/LuxMap.Modules.Citizen/Entities/CitizenReport.cs`: removes stale lazy-only comment.
- `tests/LuxMap.Api.Tests/CitizenReviewTests.cs`: partial class and asynchronous extension to its existing fake hinter.
- `tests/LuxMap.Api.Tests/CitizenPhotoHintJobTests.cs`: same partial class/fixture/helpers; job, races, budgets, failures, scope and ST-14 tests.
- `docs/agents/traps/citizen.md`: shared-processing, lock, cancellation and test-isolation traps.
- `docs/contract-drift.md`: CCA-1…CCA-6 above the previous newest section, appended ST-14 / PC-8 notes only.
- `docs/development.md`: runtime job behavior and configuration.
- `tracking.html`: review/verification state and known out-of-scope work.
- `.ai/results/CITIZEN-CV-AUTO-a.md`: this handoff and actual command output.

## Processing service / job design (10 lines)

1. `citizen_photo_hint` is a singleton `IScheduledJob`, with a one-minute interval after successful completion.
2. `RunAsync` and `RunReportsAsync` enter the same core; only the latter restricts candidate report IDs for tests.
3. Discovery uses `JobContextFactory.Unscoped()` read-only; candidates join photo → submission → report, pending and null hint.
4. Both paths share oldest-first ordering (`received_at`, ID length, ID), skipping in-memory cooldowns before the attempt cap.
5. A linked cancellation token covers discovery, object opening/copying, inference, lock waits, save and commit; default 6 photos / 20 seconds.
6. Each job photo gets its report's one-commune context and `AuditFor(db, correlation)`; ownership is re-established through scoped parents.
7. Inference runs without locks/transactions; object/model failures warn, keep null and enter the shared ten-minute cooldown.
8. Each write briefly locks report → photo, rechecks job eligibility and null hint, then saves one photo and exactly one CV `analyzed` event.
9. Budget expiry returns normally, caller cancellation propagates, committed photos remain; failed/cancelled DB transactions dispose before reuse.
10. Detail retains `HintsPerRequest` and existing status eligibility; ST-14 reads the persisted hints with unchanged verdict meanings.

## A acceptance checkboxes (cập nhật sau khi Claude chạy test ngoài sandbox, 02/12/2026)

| # | Tiêu chí | Trạng thái |
|---|---|---|
| 1 | Báo cáo chưa ai mở có hint + version + đúng một audit sau một lượt job | **DONE, test xanh** |
| 2 | Job và lần mở chi tiết chạy chồng chỉ ghi một lần, một audit | **DONE, test xanh** |
| 3 | Giới hạn ảnh, ngân sách thời gian, huỷ, ảnh lỗi không chặn ảnh sau, nhiều báo cáo / xã | **DONE, test xanh** |
| 4 | Báo cáo đã quyết không bị job đụng | **DONE, test xanh** |
| 5 | Năm test hiện có về gợi ý vẫn xanh | **DONE** (nằm trong 280 test lọc và 2176 test toàn bộ) |
| 6 | ST-14 không còn đếm `not_analyzed` cho báo cáo job đã gắn | **DONE, test xanh** |
| 7 | Build sạch, test xanh, đọc mã thoát | **DONE** — xem output bên dưới |
| 8 | Phá thử đủ (a)–(d) và các chốt chặn khác | **DONE** — mười lần đều đỏ, xem bảng |

Phần "Actual verification output" ban đầu của Codex (sandbox không có Docker, `VSTest` không bind được socket) **đã thay** bằng
kết quả chạy ngoài sandbox bên dưới. Codex không chạy được test; mọi con số dưới đây do Claude chạy.

## Output thật (Claude, ngoài sandbox, PostGIS Testcontainers)

Lọc `Citizen | ScheduledJob | StatisticsTests | Capability`:

```text
Passed!  - Failed:     0, Passed:   280, Skipped:     0, Total:   280, Duration: 52 s - LuxMap.Api.Tests.dll (net10.0)
exit=0
```

Toàn bộ `LuxMap.Api.Tests` sau khi khôi phục file phá thử:

```text
Passed!  - Failed:     0, Passed:  2176, Skipped:     7, Total:  2183, Duration: 6 m 35 s - LuxMap.Api.Tests.dll (net10.0)
exit=0
```

Cấu hình `.env` tạo tạm theo bước "Create ephemeral configuration" của `ci.yml` (không vào git). Dự án test khác không đụng tới.

## Phá thử (`CitizenPhotoHintService.cs`, khôi phục bằng `cp` + `touch`, băm SHA-256 trùng bản gốc)

| # | Sửa | Test đỏ |
|---|---|---|
| 1 | Bỏ điều kiện `pending` của `Reports` | `The_job_never_analyzes_a_decided_report`, `A_decision_during_inference_prevents_the_jobs_write` |
| 2 | Bỏ `AiHint == null` ở dòng đọc lại dưới khoá | `Job_and_detail_overlap_runs_both_models_but_writes_only_one_hint_and_audit`, `The_hint_is_an_audited_automated_finding_written_once` |
| 3 | Bỏ `if (selected.Count >= limit) break;` | `Job_caps_attempts_oldest_first_across_reports_and_communes_and_skips_cooling_photos_next_run`, `One_opening_runs_the_model_on_at_most_HintsPerRequest_photos` |
| 4 | Model lỗi ghi `inconclusive` | `A_photo_that_could_not_be_hinted_does_not_starve_the_photos_after_it`, `An_unavailable_photo_stays_null_and_does_not_block_the_next_photo`, `Job_caps_attempts_…`, `Without_a_model_the_report_still_opens_and_the_photo_has_no_hint` |
| 5 | Bỏ `continue` cho ảnh đang nguội | `A_photo_that_could_not_be_hinted_does_not_starve_the_photos_after_it`, `Job_caps_attempts_…` |
| 6 | Bỏ đọc lại qua phạm vi xã (`var photo = candidate;`) | `Shared_processing_cannot_read_a_foreign_photo_through_a_local_write_context` |
| 7 | Hai `OpenAsync` dùng `CancellationToken.None` | `The_time_budget_reaches_object_open_and_copy` |
| 8 | Hai `CopyToAsync` dùng `CancellationToken.None` | `The_time_budget_reaches_object_open_and_copy` |
| 9 | `ThrowIfCancellationRequested` thành `return` | `Caller_cancellation_propagates_without_saving_or_cooling_the_interrupted_photo` |
| 10 | Lệnh khoá ảnh dùng `CancellationToken.None` | `The_time_budget_cancels_a_blocked_photo_write_and_the_next_run_can_retry` |

Chưa làm / chưa đo: độ trễ và RAM của model trên VPS, độ trễ của job IoT 5 giây khi job này chạy (token huỷ không ngắt được bước
khởi tạo model đồng bộ); đo bằng một lượt job sau khi deploy.
