---
ticket: CITIZEN-ACCEPT-DETECTED
title: Duyệt báo cáo QR tạo sự cố `detected` để kỹ sư kiểm tra, xác nhận sau
status: ready
phase: 2
owner: claude
branch: feat/CITIZEN-ACCEPT-DETECTED
contract_refs:
  - "Chưa lên Contract — họ CITIZEN-QR: PC-6 / CQ-3 / D-18 trong docs/contract-drift.md (SELF-SIGNED). Mã đề xuất: CAD-1…"
depends_on: [CITIZEN-CV-AUTO]
---

## Quyết định (Mỹ, 02/12/2026)

Hiện `POST /citizen-reports/{id}/accept` tạo sự cố `field_report` **đã `confirmed`** (D-18, 12/10/2026): Quản lý duyệt = xác nhận.
Mỹ đổi: ảnh người dân chưa đủ tin, nên **duyệt chỉ tạo sự cố `detected`**; kỹ sư ra kiểm tra; kiểm tra ổn mới thành `confirmed`.
**D-18 bị thay** (ghi vào drift: D-18 → CAD-1, người quyết = Mỹ).

## Phát hiện khi đọc code (kiểm lại, đừng tin)

- `FaultReportService.StageReviewedReportAsync` (`src/LuxMap.Modules.Faults/FaultReportService.cs` ~dòng 188–226) dựng `Fault` ở
  `Detected` rồi `transitions.Apply(fault, Confirmed, …)` ngay — **đây là dòng làm D-18**. Chỉ `CitizenReviewService.AcceptAsync` gọi nó.
- Đường xác nhận **đã có**, không cần viết mới: phiếu **inspection** nhận mọi sự cố mở, còn **đề xuất** lịch / auto-dispatch chỉ đề xuất
  inspection cho sự cố `detected` (`WorkOrderRules.Eligible/Proposes`, không đòi nguồn CV); khi Quản lý **verify** phiếu, sự cố có `inspection_outcome = fault_present` được
  `Detected → Confirmed` (`WorkOrderService` ~dòng 686–699, drift FR-2a (C)). Quản lý cũng `PATCH /faults/{id}` confirm/reject
  trực tiếp (`FaultReviewRules`, capability `ReviewFaults`).
- `fault_absent` với kênh **không phải IoT** hiện `continue` (không tự reject) — sự cố giữ `detected`, Quản lý reject tay.
  Hành vi này phải được giữ và **nêu rõ** trong drift cho luồng QR.
- `confirmed_by` / `confirmed_at` sẽ null cho tới lúc xác nhận; `reported_by` vẫn là Quản lý duyệt.
- Test đang khoá hành vi cũ: `CitizenReviewTests` (Accepting_makes_a_confirmed_field_report_fault…, dòng ~42–67, ~103).

## Phạm vi

1. Backend: bỏ bước `Confirmed` ở đường duyệt báo cáo QR (sự cố ra `detected`) **và** bỏ `ConfirmedBy` khỏi payload audit `created`
   (nếu không audit vẫn ghi `"confirmed_by": null`); bỏ phụ thuộc `FaultTransitions` ở `FaultReportService` nếu hết dùng (kiểm trước,
   đừng xoá nếu đường khác còn dùng); sửa XML comment lỗi thời (`FaultReportService.cs` ~190, `CitizenReportsController.cs` ~70,
   `CitizenReviewService.cs` ~117) và mô tả trong `docs/openapi/tools/gen_consolidated_spec.py` ~456. Giữ mọi thứ khác của `accept`
   (khoá, trùng → 409 `OPEN_FAULT_EXISTS`, audit đúng một sự kiện, `report_id` trỏ `fault_id`).
2. Kiểm: sự cố `detected` từ QR đi đủ vòng — tạo phiếu inspection, kỹ sư làm, Quản lý verify → `confirmed`; reject tay;
   `GET /faults`, `allowed_actions`, bản đồ, thống kê, thông báo, gộp (`merge`) vào sự cố đang mở **không vỡ** khi sự cố là `detected` + `field_report`.
3. Test: sửa hai test khoá hành vi cũ (`CitizenReviewTests` `Accepting_makes_a_confirmed_field_report_fault_from_the_poles_data_and_the_report_points_at_it`
   dòng ~42 và `Citizen_accept_on_unassigned_pole_keeps_location_commune_source_and_audits` dòng ~83) thành `detected`. Thêm test tích hợp:
   accept → `detected`, `confirmed_by`/`confirmed_at` null, audit `created` không có `confirmed_by`, `allowed_actions` có confirm/reject;
   tạo phiếu inspection + giao kỹ sư → bundle của kỹ sư có sự cố + phiếu → start / complete `fault_present` → Manager verify → `confirmed`
   với `confirmed_by` = Quản lý verify; nhánh `fault_absent`: verify nhả liên kết, sự cố giữ `detected`, Quản lý PATCH `rejected`;
   báo cáo QR thứ hai cùng cột + loại → 409 `OPEN_FAULT_EXISTS`, `merge` vào sự cố `detected` được và không đổi nó.
4. Docs: `docs/contract-drift.md` mục mới CAD-* (thay D-18/PC-6/CQ-3 ở đoạn nào còn nói `confirmed` ngay, ghi chỗ cũ bị thay),
   `docs/agents/traps/citizen.md`, `docs/agents/traps/faults-workorders.md` nếu chạm, spec sinh lại nếu schema/mô tả đổi, `tracking.html`.

## KHÔNG ĐƯỢC làm

- Không thêm trạng thái, không đổi tên enum, không thêm giá trị `source_channel`, không đổi FSM của `FaultTransitions`.
- Không thêm tuỳ chọn `confirm_now` trong request `accept` (Quản lý đã có PATCH confirm). Nếu Codex đề xuất, nêu ra, đừng làm.
- Không tự rộng `inspection` sang kỹ sư tự confirm; capability không đổi (`ReviewFaults` vẫn chỉ Quản lý).
- Không sửa dữ liệu cũ: sự cố QR đã `confirmed` giữ nguyên. Không migration.
- Không đụng web / mobile trong PR này (chỉ ghi vào drift để báo WP5 / WP6).
- Không gộp slice C (CITIZEN-CV-AUTO) vào đây.

## Tiêu chí xong

- Accept → sự cố `detected`, `field_report`, `confirmed_by`/`confirmed_at` null; audit `created` không mang `confirmed_by`.
- Vòng accept → inspection → verify → `confirmed` có test; reject tay có test.
- Toàn bộ `LuxMap.Api.Tests` xanh (đọc mã thoát); phá thử: đưa lại dòng `Apply(Confirmed)` → các assert trước-kiểm-tra của test mới đỏ.
- Drift + trap + tracking cập nhật; commit theo Conventional Commits, stage đường dẫn tường minh; **không push**.
