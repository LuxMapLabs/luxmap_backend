# Sự cố, phiếu, audit, thông báo, job, sync

Tra cứu tách từ `CLAUDE.md` (20/10/2026). Đọc trước khi sự cố, phiếu công việc, audit, thông báo, job nền, đồng bộ offline. Luật chung cho mọi ticket nằm ở `CLAUDE.md`.

## ASSET-MAINTENANCE B — locks, logs và mọi kênh (09/12/2026)

- `Maintenance` là fifth TaskKind, chỉ cabinet/node. Khi thêm/sửa kind phải grep toàn `src` (ngoài migration lịch sử):
  create/batch, FollowUpKinds, AllowedKinds, notice label, statistics rank, agenda/poles, preview/suggestions, sync bundle/push.
  Maintenance không dùng fault/pole/survey target; không suy kind lạ thành survey/inspection. Preview vẫn whitelist cũ.
- `work_order_asset_target` scope xã + audit, parent WO có thêm assignee filter. Mọi reader phải lọc parent trước;
  active-target lookup lúc xoá node **không** dùng assignee filter (kỹ sư khác vẫn giữ tài sản).
- Create batch: fault locks ordinal → **toàn bộ** node targets ordinal → toàn bộ cabinet targets ordinal, trước per-item saves;
  không khoá node/cabinet theo thứ tự item. Một WO: scope cả tập trước, node rồi cabinet; lấy metadata lại dưới khoá.
  Lifecycle maintenance: lookup WO có scope → lock WO → Reload → kiểm lại parent scope, owner và status → locks tài sản.
  Reload tự nó **không** áp query filters; không dùng entity track cũ để quyết định sau khi chờ.
- Done đầu stage N AMT + WO + **một** WorkOrder/Completed audit snapshot N log + notices + sync receipt trong một save/transaction.
  Assets staging không save/audit riêng. Unique WO×cabinet/node ở log và unique unreleased targets là backstops có tên.
  Rollback trước query khi bắt conflict. Không bắt nhầm `pk_sync_operation` — để Sync xử lý op type/entity replay.
- D-7 A: return không xoá log, recomplete không ghi lại source/time/performer/note và không tăng số lần bảo trì.
  Verify/cancel mới release, done vẫn chặn tạo trùng/xoá node. WO mới cho chuyến mới. Không tác động fixture/fault/status/feeder repair.
- AM-B6a/b: ảnh observation mới trỏ mục tiêu bằng FK `(work_order_id, asset_target_position)` Restrict; ảnh cũ giữ NULL.
  Mục tiêu giữ nguyên position qua verify/cancel, kể cả node đã xoá ở inventory. Kiểm membership trước ghi object và kiểm lại
  sau khoá WO; replay so cả cặp tài sản. Copy mục tiêu trước ảnh; teardown xoá ảnh trước mục tiêu.
- `/assets` targets và default bundle dùng cùng reader/DbContext; batch metadata/calendar/history queries, kể cả retained nodes,
  không query từng target. Default bundle **không phân trang/cắt** targets; named segment bundle không lôi maintenance vào.
  Push dùng đúng Act và UUID/type/entity receipts cũ; không nới capability create cho engineer.
- Down migration B kiểm WO/target/audit kind maintenance trước DROP, giữ C. Node-target FK raw SQL
  `fk_wo_asset_target_node_same_commune` không có trong snapshot; catalog test phải giữ nó. History→WO FK của C không đổi.

## Năm quy tắc chốt ở BE-18 — sự cố

**1. Cột trên fault chỉ giữ quyết định MỚI NHẤT; audit giữ chuỗi.**

`reported_by`, `confirmed_by/at`, `resolved_by/at` trả lời nhanh ai quyết gần nhất, không thay audit append-only
(BE-23a dưới đây). Chuỗi ví dụ hợp lệ: `detected → confirmed → in_progress → resolved`.
PATCH có cả `severity`; request/response xem `PatchFaultRequest` và Contract §2.5, không dựng `FaultHistory` riêng.

`reported_by` **NULL với fault do CV/IoT sinh**, và đó là câu trả lời đúng chứ không phải dữ liệu
thiếu — `source_channel` đã nói engine nào. **Không dựng user hệ thống giả**: nó làm mọi dòng trông
đồng đều trong khi ghi một việc chưa từng xảy ra, rồi lại hiện ra trong mọi thống kê "ai báo sự cố".

**2. `commune_id` có HAI nguồn, vì `pole_id` nullable.**

| Ca | Nguồn |
|---|---|
| Có `pole_id` | Server tra từ pole. Client gửi → **400** |
| `pole_id` NULL | Lấy từ **scope JWT**. Đúng một commune → lấy luôn. Nhiều hơn một → **400**, client phải chọn (và giá trị chọn phải trong scope) |

Không suy xã từ `lat/lng`: `AdministrativeUnit` chưa có polygon ranh giới; bbox là khung nhìn, không phải ranh giới.
Contract §2.8 đã có `commune_id` cho ca không pole (O-10 đã hợp nhất).

Ảnh báo tại chỗ gửi qua `POST /faults/{id}/photos` (EV-2), không có `photo_frame_id` trong POST fault;
`repair_evidence` có đúng một cha (phiếu **hoặc** sự cố). Xem `docs/contract-drift.md`, BE-24.

**3. `priority_score` là cột LƯU, nullable.**

`priority_score` là cột **lưu**, nullable, dành cho CV-16 (tiến trình ngoài API) ghi vào — sắp theo biểu thức tính lúc query thì không dùng được index và phân trang không ổn định; **sort mặc định là `-severity`** (P-3, `FaultSort.Default`).
Canh thứ tự mức bằng `FaultListTests.Default_order_is_severity_by_rank_not_alphabet_then_oldest_first`;
luật hạng enum ở `CLAUDE.md`, mục Enum. Khi chọn sort priority, fault chưa chấm nằm cuối. Không hard-code trọng số; đổi trọng số phải xét tính lại dữ liệu lưu
(theo P-1 / BE-33 / CV-16, không gán cho job BE-26).

> 🔴 **`ix_fault_priority_score` là `DESC` TRẦN, không phải `DESC NULLS LAST`** (`FaultConfigurations`). Postgres xếp NULL **lên đầu** với `DESC`, nên index
> này không phục vụ thứ tự NULL-cuối. `IsDescending()` của EF không sinh `NULLS LAST`; câu cũ ở đây
> và comment trong `FaultConfigurations` đã nói sai. **Truy vấn phải tự ép NULL xuống cuối**
> (`OrderBy(x => x.PriorityScore == null)` trước) — BE-40 làm vậy, canh bằng sabotage trong
> `FaultListTests`. Muốn index phục vụ được thì cần migration riêng (BE-32), đừng tưởng đã có.

**4. `fault_cluster` là BẢNG, không phải cột text trần.**

Contract mục 2.4 chỉ lọc theo `cluster_id` nên một cột text là đủ cho endpoint — nhưng nó sẽ là **ID
không ràng buộc thứ HAI**, cùng họ với `pole_current_status.last_sweep_id`, và không có gì phát hiện
một giá trị trỏ vào cụm không tồn tại. Bảng cũng cho lần gom cụm chỗ tự ghi lại:
`clustering_model_version` là thứ **BE-34** cần để trả lời *kết quả nào do model phiên bản nào sinh*.

Seed mock đã ghi `fault_cluster` (`scripts/seed_mock_set.py`); không đồng nhất dữ liệu seed với pipeline gom cụm CV-15.
Tiến độ topology/gom cụm xem `tracking.html`.

**5. Toàn bộ FK là `Restrict`. Fault là sự kiện đã xảy ra.**

Xoá cột không làm cho việc "đèn từng hỏng ngày 20/8" chưa từng xảy ra, và cột ghi vết trên chính dòng
đó **là** tiêu chí nghiệm thu của ticket. Cascade còn mở rộng **vùng mù** ở `docs/agents/traps/commune-scope.md`, mục 1c — guard
`SaveChanges` không thấy cascade do DB thực hiện.

**Định nghĩa "fault MỞ" — CHỐT, một chỗ duy nhất: `FaultStatusSets.Open`.**

Tập mở và cách gọi `FaultStatusSets.Open` / `IsOpen`: xem `CLAUDE.md`, mục Enum (Contract §1).

Ba trạng thái bị loại vì **ba lý do khác nhau** — đó là lý do tập này được viết ra tường minh thay vì
diễn đạt kiểu "chưa xong": `rejected` = kỹ sư kết luận nó chưa từng là sự cố (dương tính giả),
`resolved` = đã sửa, `verified` = đã nghiệm thu. Chỉ cái đầu là phán xét về **bản thân sự cố**.

**Hai test canh, và chúng bắt hai thứ KHÁC nhau** (`OpenFaultCountTests`, ở `LuxMap.Shared.Tests` nên
chạy được cả khi không có Docker):

| Test | Canh gì | Đỏ khi |
|---|---|---|
| `The_count_on_every_pole_matches_the_faults_that_are_actually_open` | **DỮ LIỆU** — `open_fault_count` của mọi cột trong `mock-poles.geojson` khớp số đếm thật từ `mock-faults.json` | ai đó thêm/sửa fault mà quên cập nhật count |
| `Only_detected_confirmed_and_in_progress_count_as_open` | **ĐỊNH NGHĨA** — dựng fault trong bộ nhớ phủ cả 6 trạng thái | ai đó đổi tập trong `FaultStatusSets.Open` |

⚠️ **Không gộp hai test làm một.** Mock chỉ có fault mở nên nới định nghĩa vẫn có thể giữ test dữ liệu xanh;
test định nghĩa phải phủ cả trạng thái đóng. Giữ test định nghĩa độc lập với dữ liệu mock.

**Hai test dùng CHUNG một hàm đếm** (`CountByPole`). Nếu tách thành hai đường thì test định nghĩa
không còn bảo vệ test dữ liệu — nó sẽ chỉ khẳng định một ý kiến riêng.

## BE-23a — audit chung, append-only và giới hạn thật (27/09/2026)

`LuxMap.Persistence/Audit/` chứa `AuditEvent`, `IAuditTrail` và `IAudited`.
`Record` chỉ stage event vào **cùng DbContext scoped**; service chụp actor, vai trò, thời điểm,
before/after rồi gọi đúng một `SaveChanges` cùng thay đổi nghiệp vụ. Không save riêng audit.
Guard ở cả sync/async từ chối sửa/xoá audit (kể cả backdoor); khi có thay đổi `IAudited`,
bắt buộc đúng một audit mới. Backdoor chỉ bỏ yêu cầu có event cho seed/fixture.
Guard đếm event, không chứng minh nội dung event khớp thao tác: service và test nghiệp vụ phải kiểm điều đó.
`WorkOrder`, `WorkOrderFault`, `WorkOrderSegment` và `Fault` đã implement `IAudited`; mọi writer phải stage audit.

Trigger DB chặn UPDATE/DELETE/TRUNCATE với SQLSTATE `55000`.
**Append-only chặn lỗi ứng dụng, KHÔNG chặn người có quyền SQL.**
`luxmap.audit_purge` là custom GUC, không phải quyền bảo mật; user có SQL có thể đặt nó,
và tài khoản `luxmap` local hiện là superuser. Không mô tả cơ chế này như chống giả mạo tuyệt đối.
Chỉ teardown test được `SET LOCAL luxmap.audit_purge = 'on'` trong transaction riêng,
rồi DELETE với WHERE theo dữ liệu của test. Không đặt ở mức session/connection pool.
`AuditGuardTests.Production_source_never_enables_the_test_purge_switch` quét `src/` (trừ migration)
để chặn đường bật GUC trong ứng dụng; giữ test này cùng `BannedBulkWriteApiTests`.
FK actor và commune đều RESTRICT: muốn dọn tài khoản/xã test phải dọn audit của test trước.
Rollback migration xoá bảng audit và mất dữ liệu audit; vòng apply/rollback/reapply chỉ chạy
trên DB test, khi bảng audit trống.

## BE-23 — xmin, tên partial index và quyền người được giao (28/09/2026)

`IsRowVersion()` trên uint dùng cột hệ thống xmin. **EF vẫn sinh AddColumn xmin trên fault và
DropColumn trong Down**, dù Npgsql xử lý đặc biệt lúc sinh SQL: đọc migration và bỏ thao tác
cột vật lý, giữ mapping trong model/Designer/snapshot. Không tạo một cột xmin riêng.

`HasIndex(..., "tên")` đặt tên model index, **chưa bảo đảm tên DB** khi convention snake_case
chạy. Đã sinh `ix_work_order_fault_fault_id1` thay vì `ux_work_order_fault_fault_id_active`;
phải thêm `HasDatabaseName` vì service nhận diện 23505 bằng tên constraint thật.

WorkOrder gộp IAssigneeScoped vào cùng lambda commune, tham chiếu DbContext. WorkOrderFault
chỉ scope commune; BE-24/BE-43 phải lookup WO cha trước. Sau concurrency cũng lookup lại có
filter: reassign vừa xảy ra có thể biến WO thành 404 với người được giao cũ.

Fault.CommuneId nay là alternate-key property để FK bảng nối bảo đảm cùng xã; giống Feeder,
EF không cho đổi commune trên entity đã track. Fault không chuyển xã.

**Timestamp app sinh rồi trả thẳng từ entity đang track phải cắt về micro giây trước khi lưu.**
Dùng `UtcMicrosecondClock.UtcNow()` (Shared), giữ cùng một `now` cho entity, fault và audit.
PostgreSQL `timestamptz` chỉ lưu µs; `DateTime.UtcNow` trên Linux có tick 100 ns nên response
có thể khác DB dù local macOS (đồng hồ µs) xanh. PR #54 đã lộ sai lệch completed_at/resolved_at.
Test phải cấp thời gian cố định có tick lẻ dưới µs qua TimeProvider, không chỉ thử đồng hồ thật.

## BE-40 — danh sách sự cố (29/09/2026)

**Faults KHÔNG tham chiếu được WorkOrders** — chiều ngược đã có (WorkOrders gọi `FaultTransitions`).
Câu hỏi "fault nào đang nằm trong phiếu nào" đi qua port **`IActiveWorkOrderLookup`** khai ở Faults,
WorkOrders hiện thực. **BE-19 dùng lại đúng port này** để trả 409 khi fault thuộc phiếu sửa chữa đang
chạy (WO-10) — đừng thêm project reference, và đừng chuyển endpoint fault sang WorkOrders.

`ActiveWorkOrdersAsync` chỉ đọc `WorkOrderFault` (scope xã), nên ID trả về cả với phiếu người gọi không mở được (F-3).
`ActiveRepairsAsync` còn JOIN `WorkOrder.IgnoreQueryFilters` để đọc `TaskKind`; scope vẫn neo từ bảng nối đã lọc xã,
không để assignee filter giấu phiếu sửa chữa của người khác (`ActiveWorkOrderLookup`).

`location` của fault = `lat/lng` của fault, thiếu thì điểm của cột — **cùng luật** với chi tiết WO.
CHECK `ck_fault_pole_or_location` cho phép fault có cột mà không toạ độ, nên chỉ đọc `fault.lat` là
trả `null` ở chỗ Contract bắt buộc có giá trị.

## FR-2 — chuỗi phiếu công việc (29/09/2026)

**`root_work_order_id` NULL ở lịch đầu, KHÔNG trỏ vào chính nó.** API tính `case_id = root ?? work_order_id`.
Trỏ vào chính nó thì mọi chỗ đang ghi phiếu (seed `seed_mock_set.py`, `Plant` trong test, fixture của
BE-40) phải biết cột này, và EF phải chèn một hàng tham chiếu chính nó. Lọc chuỗi bằng
`work_order_id = X OR root_work_order_id = X`. CHECK `ck_work_order_chain_complete` bắt cha và gốc
null **cùng nhau**; FK ghép `(…, commune_id)` giữ cả chuỗi trong một xã. Tính nhất quán
`root = cha.root ?? cha.id` **chỉ canh ở service** — không ràng buộc DB nào so hai hàng.

**Nghiệm thu kiểm tra ĐỔI trạng thái sự cố (FR-2a).** `fault_present` + `detected` → `confirmed`, làm
trong cùng `verify`, cùng audit. Đây là ngoại lệ thứ hai của "chỉ repair lan truyền" (WO-2). BE-19 phải
biết: sự cố `confirmed` có thể có `confirmed_by` là người nghiệm thu một phiếu, không phải người gọi
`PATCH /faults`.

**QR được duyệt vẫn chờ xác nhận** (CAD-1…CAD-4, Mỹ 02/12/2026, SELF-SIGNED, thay D-18): accept tạo `field_report` / `detected`,
không ghi người / giờ xác nhận; repair chưa nhận được. Inspection nhận mọi sự cố mở, nhưng đề xuất inspection chỉ cho detected,
không lọc nguồn CV. Kỹ sư complete `fault_present` chưa đổi fault; Quản lý verify mới xác nhận, `confirmed_by` là người verify.
`fault_absent` chỉ tự reject nguồn IoT: với QR `field_report` giữ detected, nhả liên kết rồi Quản lý PATCH rejected thủ công.
Quản lý có thể PATCH confirmed trực tiếp; giữ nguyên fault confirmed cũ, không thêm đường kỹ sư tự confirm hay tự reject QR.

**Khảo sát → kiểm tra hoặc sửa chữa (WSC-1…WSC-6, WSR-1).** Phiếu khảo sát **không bao giờ** có `work_order_fault`: tập
mang sang tính lúc gọi `follow-up`, qua port **`ISurveyFindingLookup`** (Survey hiện thực — Survey tham chiếu WorkOrders, không
ngược lại). Gộp history sweep đã duyệt và ảnh/clip confirm **của phiếu** theo thời gian quan sát rồi mới xét `out`/`dim`
(WSC-6); ảnh ON giữ dim/normal theo `SurveyPublicationRules.PhotoStatus`, sweep thắng ảnh hoà giờ. Không lọc out/dim trước khi gộp,
không lọc ảnh theo `status_applied` (lịch sử theo phiếu, không theo trạng thái toàn cục).
Nhánh khảo sát truyền `NewWorkOrder.Keep`: `Insert` lọc lại **sau** `FaultLocks` và **bỏ** sự cố vừa bị phiếu khác lấy thay vì 409.
Đừng "sửa" thành tạo sự cố lúc `verify`: duyệt sweep đã sinh sự cố (`SurveyReviewService.Publish`).
Khi tạo phiếu sửa từ khảo sát, xác nhận sự cố `detected` trong cùng giao dịch và ghi `fault_changes` trong audit tạo phiếu.
Đường khảo sát → sửa chữa **không** gọi `AwaitingInspection`: kết quả khảo sát thay phiếu kiểm tra cho sự cố QR khớp nó (WSR-5).
Đừng thêm lại bộ lọc đó ở nhánh khảo sát — sự cố QR đang mở chặn sweep sinh sự cố CV trùng, nên lọc nó là mất luôn cột cần sửa.
Luật QR dùng `WorkOrderFaultEligibility` ở cả đường ghi và gợi ý. Đường ghi kiểm lại sau khoá sự cố.
Faults hỏi cùng luật đó qua port `IFaultInspectionLookup` (`needs_inspection`, quyền reject WSR-7). Truy vấn của port
`IgnoreQueryFilters` vì bộ lọc người được giao của `WorkOrder` sẽ giấu phiếu kiểm tra của kỹ sư khác — chỉ đưa vào ID đã đọc qua scope.

## BE-19 — duyệt sự cố, audit và khoá hàng (29/09/2026)

**`Fault` là `IAudited`.** Mọi đường ghi sự cố (BE-41 báo tại chỗ, ingest CV/IoT, IOT-11) phải thêm
**đúng một** audit trong cùng `SaveChanges` — engine ghi actor `cv`/`iot`. Seeder và fixture đi qua
`EnterUnscopedSystemWriteBackdoor()`. ⚠️ Guard audit chạy **trước** guard xã (`LuxMapDbContext`): test
muốn chứng minh guard xã trên sự cố phải kèm một audit hợp lệ, nếu không nó đỏ vì lý do khác
(`FaultSchemaTests.WriteAsync`).

**Khoá hàng `fault` trước khi kiểm (`FaultLocks`).** Tạo phiếu **đọc** trạng thái sự cố rồi chèn liên
kết mà không ghi vào `fault`, nên `xmin` không thấy race với `PATCH /faults`. Cả hai phía mở transaction,
`SELECT … FOR UPDATE` theo thứ tự `fault_id` (thứ tự khoá, **không** phải thứ tự hiển thị), rồi mới đọc
lại. Hệ quả: hai lần tạo phiếu trên cùng sự cố nay **tuần tự**; unique index
`ux_work_order_fault_fault_id_active` còn là lớp chặn cuối, không còn là lớp trả lời. Trong transaction,
bắt lỗi xong phải **rollback trước** mọi truy vấn khác (`WorkOrderService.Save`).

**`fault_type` là loại kênh báo, không bao giờ sửa.** Phân loại lại đi vào `override_fault_type`; API dùng
`override ?? fault_type` cho cả trả về lẫn lọc. Lọc bằng hai nhánh, danh sách của nhánh override phải kiểu
`FaultType?` — EF không bind được một danh sách không-null vào cột nullable, cũng không dịch được
`Contains(override ?? type)`.

Rollback `AddFaultReview`: xem `docs/agents/traps/migrations.md`, mục Rollback dựng lại CHECK cũ.

**Test chuyển trạng thái phải thử chuyển HỢP LỆ ở §3.2 nhưng cấm ở `PATCH`** (`confirmed → in_progress`).
Chuyển mà máy trạng thái vốn cấm thì 409 dù có luật riêng của `PATCH` hay không — sabotage gỡ luật đó đã
xanh cho tới khi thêm cặp này.

## BE-27 — thông báo (05/10/2026)

**Thông báo được STAGE trên DbContext của người gọi, không bao giờ tự lưu** (`Notifier.Stage`, module
`LuxMap.Modules.Notifications`). Nó đi chung `SaveChanges` với thay đổi nghiệp vụ, nên thao tác thua tranh chấp hay
rollback không để lại thông báo (canh bằng `NotificationTests.The_losing_side_of_a_race_leaves_no_notice`). Đừng gọi
`SaveChanges` riêng cho thông báo, và đừng inject một service scoped giữ context của request: worker khảo sát là
singleton, tự mở context theo job và lưu theo từng xã — nó stage đúng một lần, ở lượt lưu của **xã neo**.

**FK `notification.recipient_user_id → app_user` là `Restrict`.** Mọi teardown xoá tài khoản test phải xoá
`notification` trước (theo `commune_id` của fixture là đủ, vì thông báo luôn mang xã của sự kiện). Quên là teardown
gãy, để lại tài khoản và xã — và `AccountAdminTests` (đọc `page_size=200` tài khoản đang hoạt động) đỏ ở lượt sau
vì DB đã quá 200 tài khoản. Test đổi luật người nhận mà thấy hàng loạt `23503 … fk_notification_app_user…` là đây.

**"Quản lý của xã" = `Notifier.ManagersCoveringAsync`** (đang hoạt động = không khoá **và** đã đặt mật khẩu; có
**đủ** mọi xã truyền vào). Sự kiện mới cần báo Quản lý thì gọi nó, đừng viết lại truy vấn — khảo sát liên xã mà báo
cho Quản lý thiếu một xã là báo cho người không duyệt được.

**Văn bản tự do vào thông báo (lý do trả phiếu, tên phiếu) phải qua `Notifier.Clip`, không cắt `Substring` tay.**
Cắt giữa một cặp surrogate (emoji) để lại nửa ký tự không mã hoá được UTF-8 — lượt ghi đó hỏng, kéo theo **cả thao tác
nghiệp vụ** đi cùng giao dịch (review Codex). **Đánh dấu đã đọc khoá hàng trước rồi mới đọc** (khuôn `FaultLocks`), để
hai thiết bị cùng bấm không ghi đè `read_at` đầu tiên.

**Câu chữ thuộc module sở hữu sự kiện** (`WorkOrderNotices`, `SurveyNotices`, `FaultNotices`) — Notifications không
tham chiếu ngược WorkOrders / Survey / Faults. Thêm `type` mới: thêm enum, câu chữ ở module đó, CHECK sinh lại qua
migration, Contract 5.9.

## BE-43 — đồng bộ offline (06/10/2026)

**Module `LuxMap.Modules.Sync` đứng trên đỉnh đồ thị phụ thuộc** (tham chiếu Map, Faults, WorkOrders, Survey, Assets) và
**không ghi dòng nghiệp vụ nào** — mỗi thao tác của hàng chờ gọi đúng service của endpoint gốc. Thêm `op_type` mới thì gọi service
của nó, đừng chép logic kiểm tra / ghi vào Sync: hai đường ghi sẽ lệch nhau ngày một trong hai đổi. Kiểm tra mà controller gốc làm
ngoài service (DataAnnotations, `RejectServerOwnedFields`) phải chuyển **vào service** hoặc gọi lại tường minh — `LuxReadingService.
RejectServerOwnedFields` đã chuyển vì lý do đó.

🔴 **Kiểm capability TỪNG thao tác**, ngoài `SyncOffline` ở cửa (`SyncPushService.PolicyFor` → `IAuthorizationService`, cùng tên
policy với endpoint gốc, không chép danh sách vai trò). Một endpoint gói năm loại ghi mà chỉ kiểm cửa là mở `ReportFaults` cho mọi vai
trò được sync. Test HTTP không phân biệt được hai lớp khi `SyncOffline` chỉ có `field_engineer`, nên lớp thứ hai được canh bằng một host
**từ chối riêng `ReportFaults`** (`Each_operation_is_checked_against_its_own_capability_not_only_the_door`).

**`sync_operation` được STAGE trước khi gọi service** và ghi bởi chính `SaveChanges` của service (khuôn `Notifier.Stage`): thao tác lỗi
hay thua tranh chấp không để lại dòng. Chỉ thao tác **đã áp** được ghi; conflict / rejected thì lần gửi lại đánh giá lại. Có **hai lớp**
khử trùng lặp, cả hai đều so `op_type` + `entity_id` trước khi báo "replayed": tra sớm (`RecordedAsync`) và bắt trùng
`pk_sync_operation` khi đua. Phá thử cho thấy tắt riêng một lớp vẫn xanh — cố ý; tắt cả hai thì
`A_client_op_id_reused_for_a_different_operation_is_rejected_and_writes_nothing` đỏ. Đừng "đơn giản hoá" đường bắt trùng thành
"luôn replayed": thao tác KHÁC dùng lại khoá sẽ bị báo đã áp dù không ghi gì.

**Tra chéo khoá giữa ba nơi giữ khoá** (`fault`, `lux_reading`, `sync_operation` — `SpentElsewhereAsync`) chỉ là best effort: không
nguyên tử với lượt ghi, nên hai yêu cầu đồng thời dùng chung khoá cho hai *loại* khác nhau có thể cùng qua. Chấp nhận vì mỗi nơi vẫn
áp thao tác của nó tối đa một lần. Đừng mô tả nó như ràng buộc chặt.

**`performed_at` không bao giờ để bước sau sớm hơn bước trước** (`WorkOrderService.Effective`): không gửi giờ mà giờ server còn sớm
hơn mốc trước thì lấy mốc trước. Canh bằng `A_completion_is_never_stored_before_its_start`.

**Giữa hai thao tác phải `ResetAsync`** (rollback giao dịch đang mở + `ChangeTracker.Clear()`): entity mà thao tác lỗi để lại sẽ bị
`SaveChanges` của thao tác sau ghi luôn.

**`SetPoleNoteAsync(…, expected)` khoá hàng `pole` (`SELECT 1 … FOR UPDATE`) rồi mới đọc qua query filter** — chỉ khi có `base_note`;
so theo **nội dung**, không theo `updated_at` (giờ đó đổi khi sửa bất cứ gì của cột).

**`PoleProperties` không còn `sealed`** — chỉ để `SyncPoleProperties` thêm `note` mà vẫn phẳng. Dựng bằng copy constructor của record
(`[SetsRequiredMembers]`); thêm trường vào `PoleProperties` thì gói tự có.

**Test dựng nhiều cột trong MỘT `SaveChanges` không được giả định ID theo thứ tự `AddRange`** — EF không giữ thứ tự khi DB sinh khoá
(cùng bẫy 7b). Kỳ vọng thứ tự phải sắp theo luật ID (`IdOrder` trong `SyncTests`).

**Generator spec:** `object?` C# xuất `nullable` không `type` → lint lỗi; vá tại phần "lint fix" của generator như `ApiError.details`.

## BE-26 — job nền theo lịch trên lease của DB (14/10/2026, drift JB-1…JB-8)

- **Không Hangfire.** `LuxMap.Persistence/Jobs`: bảng `scheduled_job` (một dòng mỗi job, runner tự `INSERT … ON CONFLICT DO NOTHING`
  lúc khởi động), `ScheduledJobRunner` (claim = **một** câu `UPDATE … WHERE job_name = (SELECT … FOR UPDATE SKIP LOCKED)`; mọi so sánh
  giờ dùng **`now()` của DB**), `ScheduledJobWorker` (`Jobs:Enabled`, `Jobs:PollSeconds`, `Jobs:LeaseSeconds`, `Jobs:RetrySeconds`).
  Job mới = một `IScheduledJob` đăng ký singleton trong module sở hữu việc đó; không sửa runner.
- 🔴 **Lease KHÔNG phải thứ chống trùng.** Một lượt có thể chạy quá lease, hai instance có thể cùng chạy: mọi thứ job ghi phải có
  **khoá tự nhiên + unique ở DB** (`pk_work_order_overdue_notice` = (phiếu, hạn); `ux_fault_origin_node_id_detected_at` = (thiết bị,
  lúc vượt ngưỡng)) và bắt đúng tên ràng buộc đó khi đua. Phá thử bỏ lượt bắt ⇒ test đồng thời đỏ. "Kiểm rồi chèn" một mình là sai.
- **Job quét theo TRẠNG THÁI, không theo khe giờ**: một lượt xử lý mọi thứ đang đến hạn, nên server tắt vài giờ thì lượt đầu bù hết.
  Mốc của sự kiện lấy từ **dữ liệu** (`last_report_at + ngưỡng`), không từ lúc job chạy — mọi instance cùng ngưỡng tính ra cùng
  giá trị. Ngưỡng là cấu hình đổi được (BE-33), nên kiểm trùng `node_offline` theo lần im lặng (`detected_at > last_report_at`).
- **Không principal ⇒ `JobContextFactory`**: `Unscoped()` (scope rỗng, chỉ đọc với `IgnoreQueryFilters` để tìm ứng viên — guard
  từ chối mọi lượt ghi ở đó) và `Open(xã)` cho mọi lượt ghi, đọc lại ứng viên **qua filter** trước khi ghi. Không backdoor, không `*`.
  Audit qua `JobContextFactory.AuditFor(db, correlation)`; correlation `job:<tên>:<lease token>`.
- **Một luật, một biểu thức.** Điều kiện của job dùng cho cả lượt quét lẫn lượt đọc lại (`WorkOrderOverdueJob.OverdueOn`). Bản đầu đọc
  lại bằng một bản sao viết tay — phá thử luật quét thì **không test nào đỏ** vì bản sao che đi. Luật im lặng của thiết bị phải viết
  lại trong SQL (EF không dịch `NodeSilence.StatusAt`), nên test đối chiếu thẳng với `StatusAt` ở **hai phía** ngưỡng.
- 🔴 **Test chạy job với đồng hồ năm 2001 và trồng dữ liệu 2000–2001.** Job quét MỌI xã của DB dùng chung: chạy với giờ thật sẽ ghi dấu
  quá hạn cho phiếu của class khác, và teardown của class đó vấp FK `Restrict`. `LuxMapTestHost.CreateHost` **ép** `Jobs:Enabled=false`
  và từ chối host nào vẫn bật — đừng gỡ để "test worker thật"; test worker dựng `ScheduledJobWorker` trực tiếp với job giả.
- `fault.origin_node_id` cấu hình ở **IOT** (`FaultOriginNodeConfiguration`), như `origin_observation_id` ở Survey: Faults không
  tham chiếu IOT; IOT tham chiếu Faults. FK ghép `(origin_node_id, commune_id)` → `iot_node`; index FK khai tường minh
  cạnh unique partial (quy tắc partial index). CHECK `ck_fault_node_source`: có thiết bị ⇒ `iot` và không cột.
- Teardown xoá `fault` (giữ `iot_node`) và `work_order_overdue_notice` (giữ `work_order`) **trước** cha. Rollback `AddScheduledJobs`: xem `docs/agents/traps/migrations.md`, mục Rollback dựng lại CHECK cũ.
- 🔴 **Mọi lời gọi DB của worker nằm TRONG vòng retry, kể cả bước tạo dòng lúc khởi động.** Exception thoát khỏi
  `BackgroundService.ExecuteAsync` với mặc định `StopHost` **dừng cả API** — DB khởi động chậm hơn API là đủ (review Codex F-1). Canh bằng
  `A_database_unavailable_at_startup_does_not_end_the_worker` (khoá bảng + `Command Timeout` 1 s; phá thử → đỏ).
- Test worker đợi **dòng `scheduled_job`** đạt trạng thái cuối rồi mới `StopAsync`: tín hiệu từ job đến TRƯỚC lượt `CompleteAsync`, và dừng
  sớm sẽ hủy chính lượt ghi đó (F-2).
- Job dùng `UtcMicrosecondClock` một lần mỗi lượt; một lượt quá hạn xử lý tối đa `Batch` (500) phiếu mỗi vòng, lặp tới khi hết.
- **BE-35 (drift SM-3, SM-4):** `last_error` xoá khi lần sau thành công, nhưng `last_failed_at` **giữ** và `consecutive_failures` về 0 —
  đọc "job có lỗi gần đây không" ở `last_failed_at`, không ở `last_error`. `GET /admin/system/status` gọi job `stalled` khi đến hạn quá
  `PollSeconds + LeaseSeconds` mà không ai giữ lease; job mới chỉ cần đăng ký `IScheduledJob` là tự hiện trên màn đó.


## WO-CANCEL-REQUEST — reset là một phần của hành động gốc (26/10/2026)

`ResetCancellation` xóa đủ năm trường trong audit event của Assign/Act/PATCH, không stage event thứ hai.
Phải nhận diện no-op trước reset: cùng assignee hoặc ngày không đổi không kết thúc yêu cầu. PATCH title/materials giữ nguyên.
`start` (kể cả sync gọi service) làm hết hiệu lực pending; xin/bác chỉ online, không thêm op giả vào hàng chờ.
Cả ItemsAsync lẫn Detail phải chiếu năm trường; agenda kế thừa item, bundle gọi Detail.
Rollback AddWorkOrderCancellationRequests từ chối khi có trạng thái phụ/lý do hoặc enum audit/notification mới;
rollback ứng dụng có thể giữ schema cộng thêm, không sửa/xóa audit để ép Down.

## POLE-SEGMENT-NULL — target cột của phiếu (PR 2b)

- **`null == null` trong LINQ không có nghĩa "cùng tuyến".** EF bù ngữ nghĩa null: phiếu inspection/repair không tuyến có thể khớp
  mọi cột chưa tuyến trong xã. `WorkOrderPoleService.Targets` chặn `p.SegmentId != null` cho cả hai nhánh theo tuyến; nhánh
  `WorkOrderFault` vẫn giữ cột được giao qua sự cố. Danh sách cột và upload ảnh dùng đúng predicate này, kể cả lượt kiểm lại dưới khoá.
- Cột chưa tuyến của phiếu xếp **nhóm cuối**, theo `created_at, length(pole_id), pole_id`; `segment_id` và `position` đều null.
  Không cho `position = 0` hay nhét null vào dictionary tuyến. Cột có tuyến vẫn đánh số dọc đường trước khi phân trang.
- **Sync bundle (PR 2d, D-4):** cột chưa tuyến chỉ vào gói **mặc định**, và chỉ khi phiếu mở của người gọi còn giữ sự cố trên nó (`work_order_fault.released_at IS NULL`); gói
  nêu `segment_id` thì chỉ đúng các tuyến ấy. Tập cột này tính một chỗ (`SyncBundleService.MyUnassignedPolesAsync`) rồi truyền vào ba nơi đọc (cột, sự cố mở, phiếu) — đừng viết lại điều kiện ở từng nơi.
  `segment_ids[]` không bao giờ chứa `null`; một phiếu chỉ có việc ở cột chưa tuyến vẫn ra gói với `segment_ids: []`. Ba điều kiện cùng cần và mỗi cái có test riêng:
  phiếu còn mở (`done` giữ nguyên liên kết sự cố nên chỉ trạng thái phiếu loại được nó — `A_finished_order_stops_packing…`), liên kết chưa giải phóng (`A_released_fault_link_stops_packing…`
  khi phiếu vẫn mở), và cột phải gắn với việc của CHÍNH người gọi (lấy mọi cột `segment_id IS NULL` của xã làm gói phình và lộ cột của việc người khác —
  `Without_segments_the_bundle_also_packs_the_unassigned_poles_my_open_orders_hold_faults_on`). Sự cố mở trên cột được đóng gói vào gói như với cột trên tuyến, kể cả sự cố do phiếu người khác giữ.
- **Để CV-15:** hiện không có writer gom cụm trong `src/`; seed mock không phải pipeline. Khi viết writer `fault_cluster`,
  phải từ chối cột chưa tuyến theo D-8, giữ schema cụm bắt buộc tuyến; không suy tuyến gần nhất, không viết lại cụm/snapshot cũ khi gán tuyến cột.

## WO-BATCH — transaction và thứ tự khóa (09/11/2026)

Batch khóa hợp mọi fault ID (khử trùng, thứ tự cố định qua `FaultLocks`) trước phần tử đầu tiên;
chỉ khóa lần lượt theo phần tử sẽ cho hai lô đảo thứ tự tự deadlock. `CreateCore` / `InsertCore` /
`CreateSurveyCore` dùng chung luật tạo đơn, không tự mở hay commit transaction. Mỗi phần tử save riêng
để phần tử sau thấy liên kết vừa tạo, audit / thông báo đi cùng save. Khi lỗi, rollback trước khi ném lại
cùng details cộng index; `Save` có thể đã rollback để tra conflict, nên kiểm CurrentTransaction tránh rollback hai lần.
`BatchCreateWorkOrdersRequest.Items` dùng `ValidateNever` để validation nghiệp vụ đi vào service và có index;
lỗi JSON binding (sai kiểu/enum/date) vẫn do MVC trả trước service.
## WO-AUTODISPATCH — preview chỉ đọc (09/11/2026)

Eligibility dùng `WorkOrderAssignees.EligibleUsers` cho cả Create/assignees/preview; vị trí dọc tuyến dùng
`WorkOrderPoleOrdering.Along` chung WO-12. Không chép phép chiếu hoặc điều kiện chọn kỹ sư.
`EngineerLoadBoard` là bảng tải trong một lượt đề xuất (có reserve), không đăng ký singleton.
Tuần Thứ Hai–Chủ Nhật; đếm mọi loại phiếu trừ cancelled, cả đề xuất trong lượt; không bỏ cuối tuần.
Nhóm cột phân biệt trước khi chunk để hai fault của một cột không bị tách. Quota không phải ràng buộc Create/batch.
Preview không SaveChanges/audit/notification/khoá; không bỏ filter xã để lấy tên tuyến ngoài quyền.
Quyền vẫn theo ManageWorkOrders hiện hành; mâu thuẫn system_admin của ticket ghi ở drift WO-AUTODISPATCH-1.

## WO-AUTODISPATCH-2 — sự cố IoT gom theo tủ (18/11/2026)

Khoá gom là `(commune_id, segment_id ?? cabinet_id)`, tuyến thắng tủ. Tủ đọc từ **`fault.cabinet_id`**, không suy từ
`iot_node`: WorkOrders không tham chiếu IOT (ranh giới module), và tủ lúc phát hiện mới đúng khi thiết bị dời tủ.
Vì vậy **mọi writer sinh sự cố IoT phải ghi `CabinetId`** (`IotDiagnosticJob`, `NodeOfflineJob`) — quên thì sự cố lặng lẽ
rơi vào `NO_SEGMENT` (`A_silent_device_raises_one_node_offline_fault…` canh `NodeOfflineJob`).
`WorkOrderFaultDetail` mang năm trường IoT cùng tên `FaultItem`; thêm trường IoT mới thì thêm ở cả hai.

## WO-AUTODISPATCH-3 — preview nhiều loại phiếu (01/12/2026)

- **Loại đề xuất cho một sự cố chỉ qua `WorkOrderRules.Proposes`** (preview và `/suggestions` cùng gọi). Nó **hẹp hơn** `Eligible`: phiếu kiểm tra
  vẫn nhận sự cố `confirmed`, nhưng không được *đề xuất* cho nó. Dùng `Eligible` ở đây thì một sự cố khớp hai loại.
- **Đọc sự cố của mọi loại trong MỘT truy vấn**, rồi chia loại trong bộ nhớ. Tách truy vấn thì sự cố được xác nhận giữa hai lần đọc sẽ vào cả hai
  đề xuất và `batch` trả 409. Không test nào bắt được khe này: giữ nguyên một truy vấn. Giới hạn 2000 phải cắt **sau** khi chia loại.
- **Cột chưa GPS và lý do bị chặn chỉ qua `SchedulingSuggestionService.Poles`** (`sources: null` = mọi nguồn). Không chép điều kiện sang preview;
  điều kiện của nó phải khớp `CreatePoleGpsCore`, nếu không đề xuất gửi vào `batch` sẽ lỗi.
- **Một `EngineerLoadBoard` cho cả lượt**; ưu tiên giữa sự cố và GPS chính là thứ tự `Concat` trước khi lấy chỗ.
  Danh sách xã để đọc kỹ sư phải gồm xã **chỉ có** cột GPS, nếu không ca GPS ra `NO_ELIGIBLE_ENGINEER`.
- `MaxPolesPerGpsOrder` ≤ `WorkOrderRules.MaxPoleTargets` (200), cùng hằng số với giới hạn lúc tạo phiếu.

## SURVEY-RECURRING — lịch địa phương và biên ghi chung (09/11/2026)

Mốc Thứ Năm 17:00, tuần T2–CN và cửa sổ sinh phiếu chỉ qua `SurveyScheduleCalendar`, với giờ địa phương
của `WorkOrderAgendaOptions.TimeZone`; không dùng `NightOf` (ca đêm) để tính ngày lịch của job.
`StageSurvey` chỉ stage: API tự save; job thêm occurrence rồi save **cùng phiếu / segment / audit / notification**.
SURVEY-WEEKLY-CUTOFF: job và PATCH/DELETE phải khóa cùng hàng lịch và đọc lại sau khóa.
PATCH/DELETE sinh các ca đã chốt từ cấu hình cũ trước khi stage thay đổi, kể cả đang chờ lượt job sau 17:00.
Phải lọc cột theo xã của lịch ở cả hai đường sinh phiếu. Scope của request quản lý có thể rộng hơn scope xã duy nhất của job.
Mỗi ca và thay đổi lịch dùng SaveChanges riêng trong cùng transaction để giữ đúng một audit event mỗi lần lưu.
PK occurrence chống đua, bắt đúng tên constraint và rollback transaction trước mọi truy vấn tiếp.
Không xoá occurrence khi huỷ phiếu; nếu xoá thì job sinh lại. Kiểm survey cùng tuyến/**cùng ngày** không thay cho receipt.
Đừng nới lại thành cùng tuần (SURVEY-SCHED-2): lịch nhiều thứ trên một tuyến sẽ lặng lẽ chỉ còn một phiếu mỗi tuần.
SURVEY-SLOT: "tuyến + ngày đã có phiếu khảo sát chưa" chỉ hỏi qua `SurveySlots` (khoá advisory rồi tra, trong transaction).
Đường ghi mới đặt / đổi `scheduled_date` của phiếu khảo sát phải gọi nó — DB không có ràng buộc chặn trùng.
Batch chỉ khoá trước tuyến người gọi đọc được; giữ thứ tự khoá chung cho cả batch. Khi trả 409, tra quyền đọc phiếu giữ chỗ
qua query filter; phiếu ngoài scope hoặc item cùng batch bị rollback trả `work_order_id = null` (item cùng batch có `conflicting_index`).
`WorkOrderAssignees` và `WorkOrderLoads.Read` dùng chung; `SelectOn` giữ ngày, bỏ quota, khác `Select` tìm ngày.
TIE-WAIT-1: `Read` trả thêm một phiếu gần nhất TRƯỚC cửa sổ cho mỗi người — bỏ nó đi thì phá hoà rơi về ID, test tải vẫn xanh.
Job đọc liên xã tường minh (road được lịch tham chiếu, tải và survey đã có); poles vẫn theo scope xã của lịch (Q7),
mọi ghi vẫn `Open(commune)`.
Lịch có audit nội bộ `SurveyRecurringSchedule`, action `Created` / `DetailsChanged` / `Deleted`; phiếu tự sinh có actor System,
`created_by` vẫn là người tạo lịch, correlation do runner truyền `job:survey_recurring_generate:…`.

## POLE-GEOM-NULL PR 2a — sự cố và phiếu trên cột chưa có GPS

- **Một mã, một hình dạng:** `PoleLocationRequired.For(poleId, operation)` (`LuxMap.Shared`) → 409 `POLE_LOCATION_REQUIRED`, `details {pole_id, operation}`.
  Ba chỗ gọi: `FaultReportService.ReportAsync` (cả `/sync/push` đi qua đây), `PublicReportService.SubmitAsync` + `StageReviewedReportAsync`,
  `WorkOrderPolePhotoService.Target` (ảnh **và** clip). Nơi mới sinh sự cố theo cột phải gọi cùng hàm này.
- `location` của sự cố vẫn `fault.lat/lng ?? pole.geom`; nhánh `pole.Geom == null` trong ba truy vấn đó là **lưới đỡ**, không phải đường đi hợp lệ.
- `GET /work-orders/{id}/poles`: cột chưa GPS có `location: null`, `position: null`, đứng cuối tuyến của nó theo `created_at, length(pole_id), pole_id`;
  cột đã có GPS vẫn đánh số 1..n liền nhau (GN-6).

## ROAD-SEGMENT-GEOM-NULL PR 2a — phiếu trên tuyến chưa có hình

- **Không có hình ≠ không làm được việc.** Tạo / giao / lên lịch phiếu khảo sát, lịch tuần và sinh phiếu cho tuyến chưa hình đều chạy (chỉ đọc `commune_id` / tên / sự tồn tại). Chỉ `POST /sweeps` bị chặn (`survey.md`).
- `GET /work-orders/{id}/poles` (RG-8): `lines` (từ điển `LengthIndexedLine`) **bỏ** tuyến chưa hình; "không chỗ dọc đường" = `Unplaced` = cột chưa GPS **hoặc** tuyến chưa hình ⇒ `position: null`, xếp sau các cột đã định vị của tuyến
  theo `created_at, length(pole_id), pole_id`. `WorkOrderPoleOrdering.Along` đã trả 0 khi không có `line`; `AutoDispatchQueries` dùng cùng cách (không bao giờ dựng `LengthIndexedLine(null)`).
- `GET /work-orders/agenda` (RG-9): nhóm giữ `segment_name`; `location` và `distance_m` null; xếp sau nhóm đo được (`OrderBy(DistanceM is null)` sẵn có). `roadDistance` lọc `Geom != null` **trước** `DistanceMeters`
  (NULL vào `double` ném), và `roadDistance[segmentId]` đổi thành `TryGetValue` — tuyến không hình vắng trong từ điển. `Location` của **từng phiếu** vẫn ưu tiên toạ độ sự cố nếu có.

## REPAIR-STATUS — công bố trạng thái khi nghiệm thu sửa chữa (19/11/2026, RS-1…RS-6 SELF-SIGNED)

- `IRepairStatusPublication` chỉ stage; Survey hiện thực qua `PoleStatusPublication`. Phiếu, fault, trạng thái cột và đúng một audit
  `verified` (kèm `pole_status`) save chung trong transaction. `PoleCurrentStatus` không implement `IAudited`.
- Khoá phiếu trước, rồi các cột theo `StringComparer.Ordinal`, trước khi đọc current status. Thời điểm quan sát là `CompletedAt`.
  Chỉ loại khỏi truy vấn fault mở các ID vừa chuyển verified; fault cùng phiếu bị skipped vẫn chặn công bố.
- FK `fault.pole_id` không buộc cùng xã: writer API bình thường suy xã từ cột, nhưng dữ liệu legacy có thể lệch. Lọc cột bằng query
  filter trước khi khoá / công bố; cột ngoài scope không được ghi và không có outcome. Không dùng backdoor hay xã phiếu để ghi trạng thái cột.

## WO-POLE-GPS — lệnh "Cập nhật vị trí cột" (13/11/2026, drift PG-1…PG-13)

- **Mục tiêu nằm ở `work_order_pole_target`, không ở `segment_id`.** Lệnh `pole_gps_update` vẫn lưu `segment_id` (lọc, agenda, gói sync cần), nên
  `WorkOrderPoleService.Targets` phải **bỏ nhánh "cả tuyến"** cho loại này (whitelist `inspection|repair`; maintenance bị loại khỏi toàn bộ coverage) và chỉ nhận cột qua bảng mục tiêu.
  Bỏ điều kiện đó thì `/poles` trả cả tuyến — `A_pole_gps_order_names_its_poles_and_its_pole_list_is_only_those` đỏ.
- **Toạ độ kỹ sư báo KHÔNG chạm `pole.geom` ở `complete`**; chỉ `verify` ghi, qua `PoleRelocation` của Assets (đúng luật `PUT …/location`: hành lang,
  một audit `pole / relocated` mỗi cột thật sự đổi). Không chép phép đo hay kiểm hành lang sang WorkOrders.
- 🔴 **Audit guard đếm theo `SaveChanges`:** có dòng `IAudited` (phiếu, mục tiêu) thay đổi thì đúng **một** audit mới. `verify` cần N audit `relocated` + 1
  audit phiếu, nên `MovePolesAsync` **save các cột trước** (lúc đó chưa có dòng `IAudited` nào đổi), rồi mới đổi phiếu và save lần hai — cả hai trong
  **một transaction** mở ở `Act`. Đổi thứ tự (sửa phiếu / `released_at` trước khi save cột) là guard ném lỗi.
- **Tất cả hoặc không:** đo mọi cột (`MeasureAsync`) và gom cột lệch hành lang **trước** khi stage cột nào. Khoá cột theo `length(pole_id), pole_id`.
- **Báo cáo thay toàn bộ** ở mỗi `complete`; `return` giữ nguyên. `verify` / `cancel` đặt `released_at` cho mục tiêu như với `work_order_fault`;
  unique index một phần `ux_work_order_pole_target_pole_id_active` là chốt chặn đua của PG-3 (`Save` nhận diện theo tên).
- `/sync/push` op `work_order_complete` chuyển `pole_locations` thẳng vào `WorkOrderService.Act` — kiểm tra nằm ở service, không ở controller.
- FK cùng xã từ mục tiêu tới cột chỉ có ở DB (`fk_work_order_pole_target_same_commune`, dùng lại `ak_pole_photo_target`), như ảnh cột.

### Nhãn Sáng/Tắt (29/11/2026, drift PG-17…PG-22)

- **Cờ `was_unlocated` chốt lúc tạo lệnh**, không suy từ `pole.geom` lúc `complete`: cột có thể được đặt toạ độ trong lúc kỹ sư offline, và khi đó
  400 sẽ làm hỏng cả báo cáo mà họ không có cách nào biết trước. CHECK `ck_work_order_pole_target_lamp_state_allowed` giữ cùng luật ở DB.
- `NULL` là **không quan sát**, không phải `off`; báo cáo mới thay luôn nhãn cũ.
- `verify`: `MovePolesAsync` (khoá + save cột) → `ILampStatePublication.PublishAsync` → mới đổi phiếu. Sự cố lấy vị trí từ cột nên phải sau bước đặt cột;
  mỗi sự cố **một save + một audit** nên phải trước khi phiếu / mục tiêu đổi. Port **chỉ stage** trạng thái cột; phiếu save và ghi `pole_status` vào audit.
- Luật trạng thái dùng `SurveyPublicationRules.PhotoStatus` và `PoleStatusPublication`; chống trùng sự cố dùng `LampFaults.HasOpenAsync` (chung với
  sweep và ảnh cột). Không chép lại. BE **không** kiểm giờ (PG-22) — đừng tự thêm khung giờ khi chưa có giờ bật / tắt thật của xã.

## POLE-GPS-PHOTO — ảnh bắt buộc và job chép ảnh (24/11/2026, drift PGP-1…PGP-8)

- `complete` của `pole_gps_update` kiểm ảnh **sau** `Report(...)` (400 hình dạng đi trước 409), một truy vấn cho mọi cột. Không cần khoá:
  ảnh bằng chứng không có đường xoá, nên "đã thấy ảnh rồi ảnh biến mất" không xảy ra. Có thêm đường xoá ảnh bằng chứng thì phải xem lại chỗ này.
- `PolePhotoCopyJob` (chu kỳ 1 phút) chép ảnh **sau** khi `verify` commit — đừng dời vào `verify`: I/O object không được nằm trong
  transaction / dưới khoá, và lỗi kho ảnh không được làm hỏng việc ghi GIS.
- "Cột được báo" là `reported_captured_at IS NOT NULL`, **không** phải `reported_lat`: báo cáo chỉ-trạng-thái (PG-24) không có toạ độ
  mà ảnh vẫn được chép (PGP-9).
- Sổ `work_order_photo_copy` là luật "mỗi ảnh xử lý một lần": **mọi** kết cục (kể cả bỏ qua) đều ghi một dòng, trừ lỗi hạ tầng (để chu kỳ sau thử lại).
  Thêm kết cục mới thì thêm giá trị enum + CHECK, đừng "không ghi gì" — ảnh đó sẽ bị quét lại mãi.
- Thứ tự: đọc + kiểm JPEG + ghi object **trước**, rồi transaction: khoá `pole` (cùng khoá upload / ẩn ảnh tài sản lấy) → **đếm lại** ảnh đang
  hiện → chèn ảnh + audit + dòng sổ trong **một** `SaveChanges`. Ảnh tài sản là `IAudited`: mỗi ảnh một `SaveChanges`, đúng một audit.
- Ảnh chép là **object riêng** (`PAP-…`), không trỏ key của bằng chứng: `ck_pole_asset_photo_keys` bắt key theo `photo_id`, và báo cáo dung
  lượng đếm theo dòng.
- `client_op_id` của ảnh chép = UUIDv5(`PolePhotoCopyJob.ClientOpNamespace`, `evidence_id`). **Không đổi namespace.**
- Test: `PhotoStore.OpenAsync` trả `STORAGE_OBJECT_MISSING` như adapter S3 khi thiếu object; JPEG "quá 40 MP" dựng rẻ bằng cách sửa kích
  thước trong header SOF0 (`WithSize`) — reader dừng ở `IdentifyAsync`, không giải mã.

## WO-PEOPLE — tên người trên phiếu (29/11/2026, drift WOP-1…WOP-3)

- `work_order` **không có cột người duyệt**. `WorkOrderPeople.LoadAsync` đọc audit `work_order / verified`, **lọc theo `AuditAction.Verified`**:
  phiếu đã duyệt vẫn nhận audit khác (quyết định ảnh cột ghi `Applied` trên phiếu), lấy "audit mới nhất" là sai người. Đổi tên hay tách
  action `verified` của phiếu thì sửa chỗ này.
- **Không lấy `created_by` thay người duyệt:** mọi Quản lý của xã đều `verify` được. Thiếu audit (bộ mock nạp thẳng) → `null`.
- List, agenda và detail dùng chung `LoadAsync` (tối đa hai truy vấn cho cả trang) — không tra tên theo từng phiếu. Chỉ truyền phiếu
  **đã đọc qua query filter**: `app_user` không bị lọc theo xã.
