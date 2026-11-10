# SURVEY-SEGMENT-OUTAGE — Phase 2, review của Codex và cách xử lý

Agent review: Codex CLI `-p river` (DeepSeek-V4.1-Flash, effort high), sandbox chỉ đọc, 10/11/2026, **1.065.639 token**. Đọc thay đổi chưa commit
trên `feat/SURVEY-segment-outage`; không chạy build / test. Claude (người viết) kiểm từng phát hiện trong code rồi xử lý.

## Xử lý từng phát hiện

| # | Mức Codex | Phát hiện | Kiểm lại | Xử lý |
|---|---|---|---|---|
| 1 | P1 | Tuyến ngoài phạm vi bị `continue` im lặng: sinh sự cố bóng mà mất dòng cấp đoạn | **Đúng một phần.** `VisibleSweeps` đã ẩn sweep khi một tuyến **còn trên phiếu** ngoài phạm vi (test đầu tiên của Claude ra `SWEEP_NOT_FOUND`), nên chỉ tới được khi tuyến bị gỡ khỏi phiếu sau khi xử lý | **Sửa:** tuyến tồn tại mà không thấy → 403 `COMMUNE_FORBIDDEN`; đã xoá → bỏ qua. Test `A_reviewer_who_cannot_see_the_segments_commune_is_refused…`. Không mở rộng `CoversWholeRun` (đổi cả đường đọc kết quả / thumbnail) |
| 2 | P1 | Đọc `segment_outage` đang mở mà không khoá dòng `fault`; duyệt sự cố có thể đóng nó cùng lúc | **Đúng** (`FaultReviewService` khoá rồi đổi trạng thái) | **Sửa:** một lần `FaultLocks.LockAsync` trên mọi sự cố mở sẽ đọc / đổi, trước khi quyết định gộp. **Chưa có test cho cuộc đua** (ghi ở traps) |
| 3 | P2 | Chỉ gộp khi chung cột, trong khi D-7 chốt "chồng hoặc kề" | **Đúng** — Claude đã tự thu hẹp so với điều Mỹ chốt | **Sửa:** chuỗi mang hai cột kề hai đầu (`Neighbours`); gộp khi cột của chuỗi **hoặc** cột kề thuộc cụm. Test thuần + `A_chain_touching_an_open_outage_joins_it…` |
| 4 | P2 | `Min(...)!.Value` có thể ném | Luật bảo đảm có thành viên vừa công bố và `StageAsync` luôn ghi `last_evaluated_at`; nhưng sửa rẻ | **Sửa:** `?? now` |
| 5 | P2 | Không test N / phiên bản được ghi lúc sinh | **Sai một nửa:** `The_threshold_is_read_from_the_setting_and_kept_on_the_cluster` đặt N = 2, trả về 3, rồi assert cụm giữ 2. Phiên bản có assert khớp registry + phá thử L | Không đổi. Chưa assert số đếm sử dụng qua endpoint Admin |
| 6 | P2 | Thiếu test hai accept đồng thời ra một cụm, thiếu test deadlock với sửa tuyến | Test hiện có chứng minh accept **chờ** khoá tuyến (phá thử E đỏ); hai ca còn lại chưa có | Không thêm. Ghi là giới hạn |
| 7 | P2 | Không test "hình học hiện tại" | **Đúng** | **Thêm** `The_order_is_the_runs_snapshot_even_after_a_pole_is_moved` |
| 8 | P2 | `FailFaultSave` trong `SurveyPublicationTests` có thể không còn bắn đúng chỗ | **Sai:** snapshot của class đó không có `segment_id` nên không có chuỗi; interceptor vẫn bắn ở sự cố bóng đầu tiên, test xanh trong lượt chạy toàn bộ | Không đổi |
| 9–12 | P3 | Guard parse snapshot; comparer thứ tự tuyến; `SingleAsync` sau khoá; indexer `poles[id]` | Snapshot do server ghi; thứ tự nhóm không phải thứ tự khoá; `fault` không có đường xoá; accept đã kiểm mọi cột snapshot có trong `poles` | Không đổi |

## Nguyên văn

**P1**

- `src/LuxMap.Modules.Survey/Review/SurveyReviewService.cs:368-369` — `RaiseSegmentOutages` đọc `RoadSegment` qua query filter, nên đoạn thuộc xã ngoài scope bị `continue` im lặng: không sinh `segment_outage`, nhưng fault bóng vẫn được tạo. `CoversWholeRun` (`SurveyMediaAccess.cs:37-44`) chỉ lấy commune từ observation/snapshot/pole hiện tại, **không lấy `road_segment.commune_id`**, nên reviewer vẫn có thể pass. Sửa: đưa commune của segment trong snapshot vào `CoversWholeRun`; nếu segment không đọc được thì trả `SURVEY_SCOPE_CHANGED`, không `continue`.

- `src/LuxMap.Modules.Survey/Review/SurveyReviewService.cs:371-375` — đọc open `segment_outage` mà không khoá fault row. `FaultReviewService.cs:70-71` khoá fault và có thể đóng/reject đồng thời; accept chỉ giữ segment lock, nên có thể gắn member mới vào cluster vừa đóng hoặc bỏ sót outage vừa đóng. Sửa: gom ID ứng viên, gọi `FaultLocks.LockAsync` (sau segment/pole, đúng thứ tự fault-row-last), rồi đọc lại trước khi quyết định join/create.

**P2**

- `src/LuxMap.Modules.Survey/Review/SurveyReviewService.cs:371-375` — chỉ join khi có pole chung. Section 2.6 của `.ai/results/SURVEY-SEGMENT-OUTAGE-p1.md` nói join khi chuỗi mới **chồng hoặc kề** chuỗi cũ; chain kề nhưng không share pole sẽ tạo cluster thứ hai. Nếu owner đã chốt lại “chỉ shared pole” như bullet review, đây là drift tài liệu; nếu không, đây là P1. Sửa: so khoảng chainage của cluster cũ từ snapshot và join khi giao hoặc tiếp giáp.

- `src/LuxMap.Modules.Survey/Review/SurveyReviewService.cs:389` — `Min(... )!.Value` trên `DateTime?`: `Min` rỗng sẽ throw, giá trị null cũng throw. Rule hiện bảo đảm có member published-now, nhưng dữ liệu cũ/hỏng vẫn làm accept 500. Sửa: `TryGetValue`/guard, dùng `?? now`, xử lý rỗng tường minh.

- `tests/LuxMap.Api.Tests/SegmentOutagePublicationTests.cs:175-177` — mới kiểm `clustering_model_version` khớp artifact registry; **không** kiểm usage count của `artifact_version`, cũng không chứng minh version/N được đọc lúc tạo cluster. Đây là silent failure mode 4 chưa có test đỏ nếu tái phát. Sửa: test đổi `segment_outage_min_poles` sau khi tạo cluster, assert `MinMembers` giữ nguyên; thêm assert usage count nếu API có.

- `tests/LuxMap.Api.Tests/SegmentOutagePublicationTests.cs:296-320` — chỉ chứng minh accept chờ segment lock; không có test pole lock đi sau segment lock, không có test hai accept đồng thời cho ra đúng một cluster, và không có test deadlock với `UpdateSegmentAsync`. Silent failure mode 5 chưa được phủ đủ.

- `tests/LuxMap.Api.Tests/SegmentOutageRulesTests.cs:55-71` — chỉ test `chainage_m` lưu trong snapshot; không test dời geometry hiện tại sau snapshot rồi accept, nên nửa “current geometry” của silent failure mode 1 không có test đỏ.

- `tests/LuxMap.Api.Tests/SurveyPublicationTests.cs:347-370` — `FailFaultSave` giả định fault được thêm “sau history batch”. `Publish` giờ chạy `RaiseSegmentOutages` trước lamp fault, nên interceptor có thể bắn ở chỗ khác hoặc không bắn với capture thường. Sửa: cho interceptor fail đúng lamp fault đầu tiên, hoặc assert rollback history/status/fault theo thứ tự mới.

**P3**

- `src/LuxMap.Modules.Survey/Review/SegmentOutageRules.cs:31-40` — `GetProperty("pole_id")`, `GetProperty("coordinates")` và `JsonDocument.Parse` không guard; snapshot hỏng gây 500 thay vì bỏ qua pole. Sửa: `TryGetProperty` + catch `JsonException`, skip pole lỗi.

- `src/LuxMap.Modules.Survey/Review/SegmentOutageRules.cs:56-57` — sort segment theo `Key.Length` rồi ordinal, trong khi `SurveyReviewService.cs:238` lock theo ordinal thuần. Không sai kết quả chain nhưng lệch quy ước prefixed-ID. Sửa: dùng cùng một comparer ở cả hai chỗ.

- `src/LuxMap.Modules.Survey/Review/SurveyReviewService.cs:417` — `SingleAsync` sau `FaultLocks` giả định row còn tồn tại; nếu bị xoá đồng thời sẽ 500. Sửa: `SingleOrDefaultAsync` và `continue`.

- `src/LuxMap.Modules.Survey/Review/SurveyReviewService.cs:396` — `poles[id].FeederSource` là indexer; nếu snapshot/observation lệch tập target sẽ 500. Sửa: `TryGetValue`, bỏ qua pole thiếu.

Không chạy build/test theo yêu cầu.