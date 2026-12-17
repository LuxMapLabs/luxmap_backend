# Review SURVEY-WEEKLY-CUTOFF — Claude Code

17/12/2026 · Backend `aa38caf` · Web `b6c090c` · Android `9bb31702`

Hai lượt Claude Code chỉ đọc. Claude không chạy lại test hay sửa mã. Các phần dưới giữ nội dung trả lời theo từng trục.

## Standards

**Vi phạm có quy định**

**P2 · Backend · `SurveyRecurringJobTests.cs`**
- **Quy định:** CLAUDE.md dòng 305 yêu cầu test "có lấy khóa" giữ `FOR NO KEY UPDATE`.
- **Thực tế:** chỉ có test giữ thứ tự trước/sau cutoff và test hai job đồng thời. Không có test PATCH/DELETE đua với job. Phá thử chỉ bỏ bước phát hành, không bỏ `LockSchedule`.

**P3 · Backend · docs (`contract-drift.md`)**
- **Quy định:** CLAUDE.md mục "Ghi phát hiện vào đúng tầng" cho các thay đổi chạm bề mặt API.
- **Thực tế:** PATCH nay đổi `starts_on_week` khi có thay đổi, mà mục drift không ghi trạng thái ký hay xác nhận với WP5/WP6.

**P3 · Web · `recurringSurveyGrid.test.tsx`**
- **Thực tế:** thêm chuỗi dấu nháy kép (`"2026-12-02T10:00:00+07:00"`) vào file dùng nháy đơn.

**Nhận định thiết kế (smell, không phải vi phạm)**
- **Divergent Change / Middle Man · Backend, `SurveyRecurringService.cs:138,162`:** service gọi `SurveyRecurringGenerateJob.Publish` và `LockSchedule` (hàm `internal static` của job). Nên tách thành một `SurveyRecurringPublisher` trong module.
- **Data Clumps · Backend:** `Publish` nhận 7 tham số (`db, audit, local, now, log`).
- **Duplicated Code · Web:** hai khối `setInterval` 15 giây ở `CalendarGrid.tsx` và `RecurringSurveyModal.tsx` ~101. Nên gom vào hook `useRecurringWeeks`.
- **Middle Man · Android:** `onNotificationsChanged() = load()` chỉ chuyển tiếp. Nên chuyển phát hiện tăng vào ViewModel (`onUnreadCount(count)`) để test được.

## Phạm vi đã phủ
- Đọc CLAUDE.md của Backend và `SurveyScheduleCalendar.cs`.
- Đọc toàn bộ `SurveyRecurringGenerateJob.cs`.
- Đối chiếu ba diff.

**Chưa đọc:** `RULES.md`/`FLOWS.md` của Web, các mục Android sau dòng 106 của CLAUDE.md, `SurveyRecurringService.cs` ngoài các đoạn grep, và `StageSurvey` (nguồn actor audit). Không chạy test và không ghi file kết quả.

## Spec

**P2 – Backend, `SurveyScheduleCalendar.cs:21-27` (qua `SurveyRecurringGenerateJob.cs` `Publish`)**
- `Dates` chỉ duyệt từ ngày hôm nay (`DateOnly.FromDateTime(local)`) trở đi. Khi job trễ qua đầu tuần đã chốt, các ca đã qua sẽ mất.
- Kịch bản: job chết từ 17:00 thứ Năm 17/12 đến thứ Ba 22/12. Ca thứ Hai 21/12 không bao giờ được sinh, kể cả khi PATCH/DELETE gọi `Publish`.
- Vi phạm yêu cầu: "ca đã chốt vẫn giao An" và "mỗi ca một phiếu".
- Test thiếu: chạy job hoặc PATCH vào ngày sau ngày của ca đã chốt.

**P2 – Backend, `SurveyRecurringService.cs` (Patch/Delete) và `SurveyRecurringGenerateJob.cs` (`Publish`)**
- Trước đây mỗi ngày của lịch có transaction riêng. Giờ `Publish` chạy tất cả ngày trong một transaction.
- Nếu `StageSurvey` ném lỗi (ví dụ tuyến bị xóa hoặc không còn hợp lệ), PATCH/DELETE sau mốc chốt trả 500 và quản lý không thể tạm dừng hay xóa lịch lỗi.
- Ở job, một ngày lỗi cũng kéo theo các ngày còn lại của lịch đó.
- Test thiếu: ném lỗi khi sinh rồi gọi DELETE. Hiện chưa rõ hành vi mong muốn.

**P2 – Web, `CalendarGrid.tsx` (`useEffect` kiểm tra mốc chốt, `recurringWeeks`)**
- Qua 17:00, hiệu ứng chỉ đổi `editableStart` và bỏ thẻ dự kiến của tuần vừa chốt. Diff không có bước tải lại phiếu thật.
- Kịch bản: màn hình mở lúc 16:59 ngày 17/12. Lúc 17:00:15 thẻ ca 21/12 biến mất. Phiếu thật chỉ xuất hiện sau khi job chạy (17:10) và người dùng tải lại.
- Vi phạm yêu cầu "tuần đã chốt dùng phiếu thật". Mô-đun cũng không tải lại `baseline`.
- Test thiếu: kiểm tra có refetch khi qua mốc.

**P3 – Android, `HomeScreen.kt` (`LaunchedEffect(unreadNotificationCount)`)**
- Chỉ làm mới khi số chưa đọc tăng. Nếu một thông báo được đọc cùng lúc có thông báo giao phiếu mới đến, số không đổi và Lịch không tải lại.
- Mọi thông báo chưa đọc, kể cả không liên quan phiếu, đều kích hoạt một lần gọi API.
- Test thiếu: số chưa đọc giữ nguyên hoặc giảm, và loại thông báo.

**P3 – Web, `recurringGrid.ts` (`recurringWeeks`)**
- Múi giờ được cố định UTC+7. Backend dùng `agenda.Zone()` cấu hình được, nên hai bên lệch nhau nếu cấu hình đổi.
- Bộ đếm 15 giây cũng làm UI cũ tối đa 15 giây quanh 17:00:00. Máy chủ vẫn là nguồn quyết định, nên mức này chỉ là P3.

**Chưa có test**
- PATCH chạy đồng thời với job qua khóa hàng.
- Lịch đã có phiếu thủ công cùng tuyến/ngày.
- Lịch cũ có `StartsOnWeek` ở quá khứ.

## Đối chiếu của Codex

- Ca đã quá ngày nằm ngoài cửa sổ bù hiện hành theo SURVEY-SCHED-1 trong `docs/contract-drift.md`. Finding này cần quyết định nghiệp vụ nếu muốn nới cửa sổ, thay vì tính thành hồi quy mới.
- Ví dụ xóa tuyến để phát sinh lỗi xuất bản bị FK `Restrict` ngăn trong `SurveyRecurringConfigurations.cs`. Rủi ro chung khi việc sinh phiếu thất bại trong giao dịch PATCH/DELETE vẫn cần được kiểm tra riêng.
