---
ticket: CITIZEN-CV-AUTO
title: CV tự gắn vào báo cáo QR của người dân, dashboard tự cập nhật, hàng chờ xếp ưu tiên
status: ready
phase: 2
owner: claude
branch: feat/CITIZEN-CV-AUTO-a (A, backend) · feat/CITIZEN-CV-AUTO-b (B, web) · C sau khi A merge
contract_refs:
  - "Chưa lên Contract — họ CITIZEN-QR (PC-*) và ST-14 trong docs/contract-drift.md (SELF-SIGNED). Mã đề xuất: CCA-1…"
depends_on: [STAT-CITIZEN-CV]
---

## Bối cảnh

Người dân quét QR trên cột, gửi chữ + tối đa 3 ảnh. Gợi ý CV ON/OFF (PC-8) **không được gắn lúc nhận**: nó chỉ chạy khi một
người có quyền duyệt **mở chi tiết** báo cáo (`CitizenReviewService.HintPhotosAsync`). Hậu quả đã thấy trên dashboard
(30 đêm, 4 báo cáo, 3 báo cáo chờ duyệt đều `not_analyzed`): Quản lý phải mở từng báo cáo mới biết cái nào đáng làm trước;
hàng chờ chỉ xếp theo lần gửi mới nhất (`last_submitted_at DESC`) và không có cột nào nói mức quan trọng.

Mỹ chọn làm **cả ba bước A, B, C** ngày 02/12/2026, sau khi xem đề xuất và hai vòng phản biện của Codex
(`.ai/results/citizen-cv-auto/codex-round1.md`, `codex-round2.md` — đọc cả hai trước khi làm; chúng ghi bằng chứng từng
dòng code). Quyết định đi theo đề xuất đó; chỗ nào ticket nói khác nó thì ticket thắng.

## Phải đọc trước

- `CLAUDE.md`, `docs/agents/traps/citizen.md` (P2b/P2c: không model trên đường request, khoá pole → report, audit),
  `docs/agents/traps/faults-workorders.md` mục **BE-26** (job nền, lease không chống trùng, `JobContextFactory`, đồng hồ 2001),
  `docs/agents/traps/commune-scope.md`, `testing.md`, `media-storage.md`
- `docs/contract-drift.md`: PC-1…PC-10, CQ-5, ST-13, ST-14, PGP-3 (job một phút đọc object, mẫu để theo)
- `src/LuxMap.Modules.Citizen/CitizenReviewService.cs` (`HintPhotosAsync`, `ListAsync`, `ReadDetailAsync`),
  `CitizenHintBackoff.cs`, `CitizenOptions.cs`, `CitizenModule.cs`
- `src/LuxMap.Modules.WorkOrders/Jobs/PolePhotoCopyJob.cs`, `src/LuxMap.Persistence/Jobs/*`, `tests/LuxMap.Api.Tests/ScheduledJobTests.cs`
- `src/LuxMap.Modules.Statistics/StatisticsService.cs` (`ScreenedReport.Verdict`)
- `src/LuxMap.Modules.AI/Detection/YoloSingleLampPhotoHinter.cs`, `YoloModel.cs`, `docs/ai/model-v4/README.md`

## Ba bước, mỗi bước một PR, KHÔNG xếp chồng PR

Thứ tự deploy (merge vào `dev` tự deploy): **A → B → C backend → C web**. B sửa chữ "CV chạy khi mở báo cáo" nên chỉ đúng sau A.

### A. CV tự chạy sau khi nhận (backend, nhánh `feat/CITIZEN-CV-AUTO-a`)

Không migration, không đổi API, không đổi enum.

1. Job nền **`citizen_photo_hint`**, `IScheduledJob` đăng ký trong `CitizenModule`, `Interval` 1 phút. Không `BackgroundService` riêng
   (chốt sau phản biện: dùng lại lease, `JobContextFactory`, màn `GET /admin/system/status`).
2. Ứng viên: ảnh `citizen_photo.ai_hint IS NULL` thuộc báo cáo **`pending`**, mọi xã. Tìm bằng `JobContextFactory.Unscoped()` (chỉ đọc),
   ghi bằng `JobContextFactory.Open(<xã của báo cáo>)` + `JobContextFactory.AuditFor(db, correlation)`. `CitizenPhoto` không có
   `commune_id`: xã đi từ báo cáo. Không backdoor, không `*`.
3. **Tách phần xử lý ra khỏi `CitizenReviewService`** thành một service dùng chung (đặt tên tuỳ Codex), gọi bởi **cả job lẫn
   lần mở chi tiết**. Hai đường dùng chung: luật chọn ảnh, `CitizenHintBackoff`, khoá `citizen_photo FOR UPDATE` + đọc lại `ai_hint IS NULL`,
   đúng một audit `analyzed` (actor `cv`) mỗi lần ghi, `artifact_version`. **Giữ** việc chạy khi mở chi tiết làm dự phòng
   (job tắt / chạy chậm / model vừa lỗi). Không gỡ nó.
4. Giới hạn mỗi lượt, đặt trong `CitizenOptions` + `Validate()`: số ảnh tối đa (`HintJobPhotosPerRun`, mặc định 6) và **ngân sách
   thời gian** (`HintJobBudgetSeconds`, mặc định 20) truyền xuống bằng `CancellationToken` tới đọc object, model và ghi. Chọn ảnh **cũ nhất
   trước** (`received_at`, rồi độ dài id, id), bỏ ảnh đang nguội trong `CitizenHintBackoff`. Lease mặc định 300 s **không** phải
   hạn thực thi — đừng dựa vào nó.
5. Model không chạy được → `ai_hint` vẫn null, **không** thành `inconclusive` (thất bại ≠ không kết luận), job không ném lỗi
   (không làm `consecutive_failures` tăng chỉ vì một ảnh hỏng), log cảnh báo.
6. Test chạy job **không được chạm hàng của class khác** (`LuxMapTestHost` ép `Jobs:Enabled=false`, job quét MỌI xã của DB dùng
   chung): cho job một lối vào lõi nhận danh sách `report_id` cụ thể, `RunAsync` gọi cùng lõi đó không lọc. Đừng gỡ khoá ép tắt job.
7. Tài liệu: bullet mới ở `docs/agents/traps/citizen.md`; drift **CCA-1…** (thời điểm chạy gợi ý đổi; sửa chú thích ở ST-14 và PC-8 rằng
   báo cáo chưa ai mở không còn mặc định `not_analyzed`); `docs/development.md` nếu có liệt kê job; `tracking.html`;
   `.ai/results/CITIZEN-CV-AUTO-a.md` với **output thật** của lệnh test.

Tiêu chí xong A:
- [ ] Báo cáo chưa ai mở có `ai_hint` + `artifact_version` + đúng một audit `analyzed` sau một lượt job (test assert giá trị cụ thể)
- [ ] Job và lần mở chi tiết chạy chồng nhau chỉ ghi một lần, một audit
- [ ] Giới hạn ảnh, ngân sách thời gian, huỷ giữa chừng, ảnh lỗi không chặn ảnh sau, đi qua nhiều báo cáo / nhiều xã
- [ ] Báo cáo đã quyết (`accepted|merged|rejected`) không bị job đụng
- [ ] Năm test hiện có của `CitizenReviewTests` về gợi ý vẫn xanh (kể cả `A_photo_that_could_not_be_hinted_does_not_starve_the_photos_after_it`)
- [ ] ST-14: báo cáo đã có gợi ý do job gắn không còn đếm `not_analyzed`
- [ ] `dotnet build --disable-build-servers` sạch, `dotnet test` (lọc Citizen + ScheduledJob + Statistics + Capability) xanh, **đọc mã thoát**
- [ ] Phá thử có đủ: (a) bỏ điều kiện `pending` của ứng viên → test báo cáo đã quyết đỏ; (b) bỏ lượt đọc lại `ai_hint IS NULL` dưới khoá → test chạy chồng đỏ; (c) bỏ giới hạn số ảnh → test giới hạn đỏ; (d) ghi `inconclusive` khi model lỗi → test thất bại đỏ

### B. Dashboard tự cập nhật (web, nhánh `feat/CITIZEN-CV-AUTO-b`, repo `luxmap-web`)

Không đổi API, không sửa `src/types/`.

1. `ManagerDashboardPage.tsx`: tải lại khối báo cáo QR định kỳ (mặc định **60 giây**, không phải 5 giây) **chỉ khi tab đang hiện**
   (`document.visibilityState`), dừng khi unmount; giữ bộ lọc tuyến đang chọn. Gọi qua action saga có sẵn (`fetchCitizenScreeningRequest`).
2. `CitizenScreeningCard.tsx`: sửa chữ sai sau A. Nhãn "Chưa phân tích" đổi gợi ý thành CV chưa chạy xong hoặc không chạy được
   (không còn "CV chạy khi Quản lý mở báo cáo lần đầu", cả ở `hint` dòng 31 lẫn đoạn chú thích dòng ~209). Bỏ chữ ngụ ý **xác nhận**
   ("CV xác nhận đèn tắt" → "CV thấy đèn tắt"): CV chỉ là gợi ý (CQ-5), độ chính xác trên ảnh người dân chưa đo.
3. Test: gợi ý do nền gắn hiện ra không cần chuyển trang; polling dừng khi unmount; tab ẩn không gọi; chữ mới.
4. Chuẩn xong theo `RULES.md`: `npx tsc --noEmit`, `npm run lint`, `npm run build`, test xanh; `tracking.html`.
5. 🔴 Repo web: **không commit khi Mỹ chưa bảo.** Làm xong, cho Mỹ xem trước, rồi mới commit / PR.

### C. Hàng chờ xếp ưu tiên (backend rồi web)

Chỉ bắt đầu sau khi A đã merge (không xếp chồng PR). Là thay đổi API **thêm**, SELF-SIGNED như ST-13 / ST-14 (drift + spec sinh lại,
không sửa `docs/api-contract-v1.1.md`). Không migration.

Tầng ưu tiên (`triage_tier`, chỉ cho báo cáo `pending`; báo cáo đã quyết là `null`), tính từ **các lượt gửi** của báo cáo:

| Tầng | Điều kiện |
|---|---|
| `safety` | có lượt gửi loại `pole_damaged` |
| `outage_cv_off` | không `safety`; có lượt gửi `lamp_out` hoặc `lamp_dim` **mà ảnh của chính lượt đó** có ≥ 1 gợi ý `lamp_off` |
| `outage` | không hai tầng trên; có lượt gửi `lamp_out` hoặc `lamp_dim` |
| `other` | còn lại |

Luật:
- 🔴 **CV chỉ đẩy lên, không bao giờ đẩy xuống.** Gợi ý `lamp_on` / `inconclusive` / chưa chạy **không** làm tụt tầng. Không có tầng "nghi báo nhầm".
  Ảnh của lượt gửi khác không chứng cho loại báo của lượt này ("cùng lượt gửi"). Lượt gửi mới sau khi đã có gợi ý đổi tầng ngay.
- Trong một tầng: **cũ trước** theo `created_at` của báo cáo (không phải `last_submitted_at`), rồi `length(report_id)`, `report_id`.
  Báo cáo ở tầng thấp vẫn đến lượt vì tầng chỉ xếp thứ tự, không ẩn.
- Chữ trên web: "CV thấy đèn tắt trên ảnh của lượt báo đèn tắt", không "xác nhận". `far_from_pole` chỉ là ghi chú vị trí, **không** đổi tầng.
- Luật gợi ý ON/OFF là của model; đây là **luật sắp thứ tự**, không phải quyết định (CQ-5). Không tự nhận, không tự từ chối.

API (đề xuất; Codex ghi dạng cuối trong drift, chỗ lệch thành D-item):
- `GET /citizen-reports` thêm tham số **`sort=triage`** (opt-in; mặc định giữ nguyên PC-2: `last_submitted_at DESC`). Sắp **trước khi phân trang**,
  trong SQL, một biểu thức hạng tường minh (khuôn `FaultQueryService.SeverityRank`). Báo cáo không `pending` đứng sau, theo `last_submitted_at DESC`.
- Mỗi item thêm: `triage_tier` (nullable), `has_outage_off_evidence` (bool — tín hiệu có tên, **khác** `cv_off` của ST-14 vì ST-14 đòi "không có ảnh sáng"),
  `analyzed_photo_count` (để web hiện độ phủ phân tích), `open_fault_count` của cột (gợi ý "gộp"). Chi tiết `GET /citizen-reports/{id}` mang cùng bộ.
- 🔴 **Một định nghĩa cho mỗi nghĩa:** tầng và `has_outage_off_evidence` có đúng một hiện thực trong Citizen; `StatisticsService` giữ
  `ScreenedReport.Verdict` nguyên nghĩa ST-14 và **không** đổi.
- Kiểm `EXPLAIN` trên SQL EF sinh; chỉ thêm index khi đo thấy cần (khối lượng thật ~4 báo cáo / 30 đêm).

Web (sau khi spec C backend merge và `npm run gen` sinh type):
- `citizenReportsSaga` hiện lấy **trang 1, 200 dòng, mọi trạng thái** rồi lọc / chia trang ở client (`CitizenReviewPage.tsx`). Phải chuyển sang phân trang
  server; bộ lọc chỉ có ở client thì chuyển lên server hoặc nêu rõ vì sao giữ. Không được để báo cáo thứ 201 trở đi biến mất.
- Hiện cột/nhãn tầng + lý do + tuổi báo cáo + độ phủ phân tích + "cột đã có sự cố mở, cân nhắc gộp"; thanh tab chờ duyệt dùng `sort=triage`.
- Làm mới nhẹ trang đang xem khi tab hiện (cùng khuôn polling của B).

Tiêu chí xong C: test thứ tự **xuyên trang** (ID hai bên ngưỡng độ rộng, tuỳ tầng), lượt gửi hỗn hợp (ảnh `lamp_off` ở lượt `pole_damaged` không nâng lượt `other`),
lượt gửi mới giữ tuổi và không làm mất tầng, ON không bỏ tầng `outage_cv_off`, phạm vi xã, `field_engineer` 403, báo cáo thứ 201 trên web; phá thử bỏ "cùng lượt" → test đỏ.

## KHÔNG ĐƯỢC làm

- Không đổi `citizen_report_status`, `citizen_photo_hint`, `source_channel` hay bất kỳ enum đã publish. Tầng mới là chuỗi mới ở **field mới**, không thêm giá trị vào enum cũ.
- Không migration, không bảng mới, không cột mới (kể cả bảng đếm lần thử lại: dùng `CitizenHintBackoff` trong bộ nhớ, đã chốt).
- Không chạy model trên đường request công khai (`PublicReportService.SubmitAsync`); không inject `YoloModel` thẳng vào service request (citizen.md P2c).
- Không `BackgroundService` riêng, không kênh in-process, không broker, không tiến trình tách riêng.
- Không tự nhận, tự từ chối, tự tạo sự cố từ gợi ý CV. Không hạ ưu tiên vì CV thấy đèn sáng.
- Không đổi ST-14 (`by_verdict`, `contradicted`, `agreement`) và không gộp `has_outage_off_evidence` vào `cv_off`.
- Không lưu ưu tiên vào DB; tính khi đọc.
- Không gỡ việc chạy gợi ý khi mở chi tiết. Không đổi `HintsPerRequest`, `DaylightMeanLuma`, luật `Classify` (đổi một trong ba là đổi `artifact_version`).
- Không sửa `docs/api-contract-v1.1.md`. Không gửi thông báo mới (loại / enum thông báo) — thông báo vẫn bắn lúc nhận và chưa mang mức ưu tiên (đã biết, ngoài phạm vi).
- Không sửa `src/types/` ở web. Không đụng `../luxmap_backend` từ việc web.
- Không `git add -A` / `git add .`; không push / mở PR khi Mỹ chưa bảo; không merge (merge vào `dev` tự deploy).

## Việc đã biết, ngoài phạm vi (ghi vào tracking, đừng làm)

- Báo cáo `pole_damaged` vẫn **không thể nhận thành sự cố** (`accept` chỉ nhận `lamp_out` / `lamp_dim`, PC-10): thấy tầng `safety` nhưng chưa có nút giao việc ngay.
  Nội dung nguy hiểm gõ ở loại `other` là điểm mù: không bước nào phát hiện.
- Model `best.onnx` v4 chưa đo trên ảnh người dân chụp: `out` precision 0,83 / recall 0,91 trên 22 hộp, `normal` recall 0,55, test chỉ có khung hình video thực địa.
  Ảnh người gửi ẩn danh có thể nâng báo cáo của chính họ lên tầng `outage_cv_off`.
- Chưa đo độ trễ / bộ nhớ thật của model trên VPS: đo bằng một lượt job sau khi A deploy.
- Thông báo cho Quản lý bắn lúc nhận, trước khi CV chạy.
