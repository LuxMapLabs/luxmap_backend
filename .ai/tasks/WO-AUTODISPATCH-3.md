---
ticket: WO-AUTODISPATCH-3
title: Phân lịch tự động cho Sửa chữa và Cập nhật vị trí cột — mở rộng preview bằng task_kinds
status: ready
phase: 2
owner: claude
branch: feat/WO-AUTODISPATCH-3-task-kinds
contract_refs:
  - "Chưa lên Contract — SELF-SIGNED. Mã drift: WO-AUTODISPATCH-3"
depends_on: [WO-AUTODISPATCH, WO-BATCH, WO-POLE-GPS, WO-SCHEDULING-SUGGESTIONS]
---

## Bối cảnh

WP5 gửi yêu cầu 01/12/2026: popup phân lịch tự động đề xuất thêm phiếu `repair` và `pole_gps_update`, không chỉ `inspection`.
Mỹ chốt 01/12/2026 sau khi đối chiếu yêu cầu với `origin/dev` 321b130. Hình dạng API đầy đủ: drift WO-AUTODISPATCH-3.

## Phạm vi

- `POST /work-orders/auto-dispatch/preview` nhận `task_kinds?: ("inspection" | "repair" | "pole_gps_update")[]`.
  Vắng / `null` = `["inspection"]`. `survey`, mảng rỗng, trùng → 400 `VALIDATION_FAILED`, `details.field = "task_kinds"`, kiểm ở service.
  Giá trị lạ: 400 ở JSON binding như mọi enum trong body. **Không dùng `WireEnum`** (chỉ dành cho query string).
- Sự cố thuộc **đúng một** loại theo `WorkOrderRules.Proposes`; đọc mọi loại trong **một** truy vấn để sự cố đổi trạng thái giữa chừng
  không vào hai đề xuất. Cột chưa GPS và lý do bị chặn lấy từ **cùng truy vấn** với `/work-orders/suggestions`.
- Giới hạn 2000 áp riêng từng loại. Cột bị chặn vào `skipped` bằng mã của nó **trước** khi áp giới hạn.
- Ca GPS: gom theo tuyến, tối đa `MaxPolesPerGpsOrder` (mặc định 20, 1…200), thứ tự `created_at, length(pole_id), pole_id`.
- Một `EngineerLoadBoard` cho mọi loại. Thứ tự: severity → `repair` trước `inspection` → như cũ; mọi ca GPS sau cùng.
- Response: xem drift. Phiếu `repair` tạo từ đề xuất là **gốc chuỗi mới** (phương án A).

## Tiêu chí xong

- Vắng `task_kinds`: cùng đề xuất như trước (test cũ chỉ đổi theo hình dạng `DispatchSkipped`).
- Test planner: gom `repair` theo tuyến và tủ; gom GPS, tách ca, thứ tự ID hai bên ngưỡng 9999/10000; quota chung; thứ tự ưu tiên; giới hạn riêng từng loại.
- Test tích hợp: 400; mã `skipped` của cột GPS khớp `/suggestions/items`; vòng preview → batch cho cả ba loại, gửi trường theo loại.
- Phá thử từng chốt chặn mới. Toàn bộ test xanh, OpenAPI xuất lại và lint sạch.

## KHÔNG ĐƯỢC làm

- Không migration, không capability mới, không ghi / khoá / audit trong preview.
- Không đổi `POST /work-orders` hay `POST /work-orders/batch` (kể cả không thêm `parent_work_order_id`).
- Không lọc theo `data_source`, không loại sự cố IoT đã tự phục hồi: preview giữ nguyên luật hiện hành, FE cảnh báo bằng `recovered_at`.
