# Review lần hai — SURVEY-WEEKLY-CUTOFF

Claude Code review chỉ đọc các bản sửa sau báo cáo lần đầu. Claude không chạy test. Codex chạy test hồi quy và xử lý các phát hiện bên dưới.

## Spec

Tôi đã đọc xong code nên đây là kết quả review. Tôi chỉ đọc, không chạy test.

**Backend**

1. **Trung bình: PATCH và job vẫn khác phạm vi xã ở bước kiểm tra kỹ sư.**
   - `SurveyRecurringService.cs:71-72` gọi `RequireSurveyAssignee`, rồi gọi `AutoDispatchQueries.cs:30`. Đường này gọi `SurveyCommunes` mà không truyền `publicationCommune`.
   - Kịch bản: quản lý đa xã `[home, foreign]`, tuyến `InterCommune` có trụ ở `foreign`, kỹ sư `a` chỉ thuộc `home`. PATCH `assigned_to=a` sẽ trả 409 `ASSIGNEE_NOT_ELIGIBLE`, vì trụ `foreign` đang hiển thị với quản lý. Job (`SurveyRecurringGenerateJob.cs:96`) chỉ xét trụ `home` nên chấp nhận `a`.
   - Phần sinh phiếu (`Publish`) dùng chung code nên đã nhất quán. Chỗ lệch là bước kiểm tra khi PATCH và Create. Test mới ở `SurveyRecurringJobTests.cs:~243` chỉ PATCH `note`, nên không bắt được lỗi này.

2. **Trung bình: thiếu coverage rollback cho job.**
   - `RejectSavedRecurringOrder` được gắn vào host API, nên chỉ phủ PATCH và DELETE.
   - Đường job (`Generate`, dòng 43-64) mở context qua `JobContextFactory`. Tôi chưa xác minh `JobContextFactory` có nhận interceptor hay không. Test hiện không chứng minh job rollback khi `SaveChanges` lỗi giữa chừng.
   - Test tên có "audit" nhưng không assert audit nào bị rollback. Nó chỉ kiểm tra receipt, notification và `is_active`.

**Web**

3. **Nhẹ: gọi tải trùng.** `CalendarGrid.tsx` gọi `checkCutoff()` ngay khi mount và khi đổi tháng, với `lastRefresh = -Infinity`. Sau cutoff, việc này gửi thêm một request song song với fetch của `WorkSchedulePage`. Ngoài ra nó poll mỗi 60 giây từ 17:00 thứ Năm đến Chủ nhật và không dừng khi phiếu đã xuất hiện. Cả hai chỉ tốn request, không sai dữ liệu.

**Android**

4. Không có finding. `NotificationService.cs:30` sắp xếp mới nhất trước, nên `pageSize=1` lấy đúng thông báo mới nhất và cách so sánh theo ID hợp lệ. Lần nạp đầu đi từ `null` sang một ID sẽ gây thêm một lần reload, nhưng vô hại.

**Đã kiểm tra, không có lỗi**
- Test đa xã có tính phân biệt, vì `a` chỉ thuộc `home`, nên hành vi cũ sẽ bỏ `a` ra.
- Quy tắc không bù ngày đã qua không bị đụng tới: `Dates(local, StartsOnWeek, …)` giữ nguyên.
- Lock cho cả job và PATCH vẫn dùng chung `LockSchedule`.

## Standards

**Review (chỉ đọc, chưa chạy test)**

**Lỗi**
1. **Backend, phạm vi xã không đồng nhất giữa kiểm tra assignee và sinh phiếu.** Sinh phiếu đã dùng chung `Publish` cho job và PATCH/DELETE (`SurveyRecurringService.cs:138,162`), nên phần đó đúng. Nhưng `Assignee()` (`SurveyRecurringService.cs:72`) gọi `RequireSurveyAssignee`, rồi gọi `SurveyCommunes(db, ids, ct)` mà không truyền `publicationCommune` (`AutoDispatchQueries.cs:30`). Pole khi đó chỉ bị lọc theo phạm vi của manager, không bị giới hạn ở xã của lịch.
   - Tái hiện: manager có `[home, foreign]`, đường liên xã có pole ở `foreign`, kỹ sư `b` chỉ đủ điều kiện ở `home`.
   - PATCH `assigned_to=b` trả 409 `ASSIGNEE_NOT_ELIGIBLE`. Job với cùng cấu hình sẽ chỉ xét `home`, nên chấp nhận `b`.
   - Test mới (`SurveyRecurringJobTests.cs`, test multi-commune) chỉ PATCH `note` với `a`, nên không bắt được lỗi này.

**Thiếu test**
2. **Rollback của job chưa được test.** Test rollback chỉ chạy qua PATCH/DELETE. Job nuốt exception và log (`SurveyRecurringGenerateJob.cs:35-38`). Chưa có test xác nhận job không để lại order, receipt, notice hay audit khi `SavedChanges` lỗi.
3. **Test khóa hàng đáp ứng yêu cầu.** Nó giữ `FOR NO KEY UPDATE`, đợi đủ 2 waiter trên `pg_stat_activity`, rồi mới nhả khóa. Kết quả bất kể bên nào vào trước vẫn là `a` và một phiếu, nên không bị phụ thuộc thứ tự.

**Smell, chưa phải lỗi**
4. **Web polling không có điểm dừng.** Khi `nextWeekIsLocked` (từ thứ Năm 17:00 đến hết tuần), `CalendarGrid.tsx` gọi `onRefreshPublishedOrders` mỗi 60 giây, kể cả sau khi phiếu đã về.
   - Mỗi lần gọi đặt `isLoading=true` (`workScheduleSlice.ts:468`) và tải lại danh sách segment (`workScheduleSaga.ts:372-375`).
   - Khi mở trang sau cutoff, lần refresh đầu trùng với lần tải lúc mount.
   - Nên dừng khi đã thấy phiếu khảo sát của tuần khóa, hoặc giới hạn số lần thử.
5. **Android.** `previousNotificationId` khởi tạo là `null`, nên lần poll đầu sau đăng nhập (`null` → id) gọi `onNotificationsChanged()` thêm một lần. Ngoài diff tôi chưa đọc code mobile, nên chưa xác nhận API trả bản ghi mới nhất ở đầu danh sách khi `pageSize=1`.

**Không có finding** về quy tắc không bù ngày đã qua. Phần atomic rollback của PATCH/DELETE nhìn đúng: `Publish` chạy trong cùng transaction với khóa.

## Xử lý sau review

- Backend dùng cùng xã của lịch khi kiểm tra người được gán và khi job sinh phiếu. Test cả tạo lịch, PATCH và phát hành từ request của quản lý nhiều xã trên tuyến liên xã.
- Test rollback qua API chứng minh audit theo correlation ID cũng bị hoàn tác. Bổ sung test job trên PostGIS: ép lần sinh thứ hai lỗi sau khi lần đầu ghi phiếu, biên nhận, audit và thông báo. Sau rollback không còn các bản ghi đó. Lượt chạy tiếp theo sinh cả hai phiếu.
- Web không gửi thêm lần tải ở lúc mở lịch hoặc đổi tháng sau cutoff. Khi trang đang hiển thị và tháng đang xem chứa tuần vừa chốt, vẫn tải lại mỗi phút để nhận phiếu nếu job phát hành muộn.
- Android lấy số chưa đọc và ID thông báo cuối từ cùng một response và làm mới Lịch theo ID. Claude không phát hiện lỗi chức năng ở thay đổi này.

Test mục tiêu: Backend/PostGIS 46, Web 22, Android 40. Môi trường triển khai chưa được kiểm thử liên thông.
