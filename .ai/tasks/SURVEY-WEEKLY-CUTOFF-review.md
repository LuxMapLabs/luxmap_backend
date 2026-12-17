---
ticket: SURVEY-WEEKLY-CUTOFF
reviewer: Claude Code
mode: review-only
---

# Review mốc chốt tuần của lịch khảo sát định kỳ

Đọc `CLAUDE.md`/`AGENTS.md` của từng repo, mục SURVEY-WEEKLY-CUTOFF trong `docs/contract-drift.md` của Backend, và phần lịch định kỳ cùng audit trong `docs/agents/traps/faults-workorders.md`. Phạm vi là đúng ba diff trên nhánh `feat/SURVEY-weekly-cutoff`. Dùng SHA cố định để các commit khác về sau không lọt vào review.

| Repo | Worktree | Diff |
|---|---|---|
| Backend | `/Users/nhm809/.codex/worktrees/survey-recurring-live/luxmap_backend` | `git diff 4e966d6...aa38caf` |
| Web | `/Users/nhm809/.codex/worktrees/survey-recurring-live/luxmap-web` | `git diff 0be359b...b6c090c` |
| Android | `/Users/nhm809/.codex/worktrees/survey-recurring-live/mobile` | `git diff aba8500f...9bb31702` |

## Yêu cầu nghiệp vụ

- Kế hoạch theo tuần thứ Hai–Chủ Nhật, chốt lúc 17:00 thứ Năm theo giờ Việt Nam.
- Ví dụ ca 21/12/2026 đã chốt cho An. Quản lý đổi cấu hình sang Bình lúc 17:05 ngày 17/12 và job đến 17:10 mới chạy. Ca 21/12 vẫn giao An. Cấu hình của Bình áp dụng từ tuần 28/12. Quy tắc chốt áp dụng khi sửa kỹ sư, ghi chú, tạm dừng hoặc xóa lịch.
- Nếu cần thay người cho ca đã giao, quản lý đổi trên phiếu đó. Hệ thống dùng thông báo giao và thu hồi hiện có. Chạy lại job phải giữ đúng một phiếu và một lần thông báo giao cho mỗi ca.
- Web phân biệt tuần đã chốt và tuần còn sửa. Dự kiến lấy từ cấu hình chỉ xuất hiện ở kỳ còn mở. Android dùng Lịch và thông báo giao phiếu hiện có, tự tải lại Lịch khi có thêm thông báo chưa đọc.
- Giữ schema DB, hình dạng API và quy tắc nút Bắt đầu. Push khi app đóng nằm ngoài phạm vi.

## Trọng tâm review

- **Spec**. So sánh hành vi đúng tại 17:00:00, khi job trễ hoặc chạy đồng thời với PATCH/DELETE, khi lịch đã có phiếu cùng tuyến/ngày và khi có dữ liệu lịch cũ. Xem Web cập nhật tuần đã chốt khi màn hình mở qua mốc và Android làm mới theo sự kiện thực tế.
- **Standards**. Xem khóa hàng, phạm vi xã, audit, rollback, biên nhận và việc ghi thông báo. Kiểm tra query filter cùng phong cách từng repo. Tách vi phạm có quy định khỏi nhận xét về thiết kế.

Trả hai nhóm findings độc lập, ưu tiên P1/P2/P3, kèm repo, file:dòng, kịch bản tái hiện và test còn thiếu. Nếu một nhóm sạch, ghi rõ. Review chỉ đọc. Không sửa source, không chạy trên cơ sở dữ liệu chia sẻ, không commit hoặc push. Nếu cần lưu kết quả, dùng `.ai/reviews/SURVEY-WEEKLY-CUTOFF-by-claude.md` trong worktree Backend.

## Bằng chứng đã có

- Backend 40 test Recurring và Notification đạt trên PostGIS riêng. Bỏ bước sinh ca chốt trước PATCH/DELETE làm ba test sau cutoff thất bại. Khôi phục thì cả năm ca kiểm tra ranh giới đạt.
- Web 22 test, build và ESLint đạt. Test lịch chạy với `TZ=America/Los_Angeles`.
- Android 49 unit test, build debug và ktlint đạt. Chưa kiểm thử liên thông trên môi trường triển khai.
