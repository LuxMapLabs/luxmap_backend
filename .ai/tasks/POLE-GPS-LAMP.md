---
ticket: POLE-GPS-LAMP
title: Nhãn Sáng/Tắt cho cột chưa có toạ độ trong lệnh pole_gps_update
status: done
phase: 2
owner: claude
branch: feat/POLE-GPS-LAMP-label
contract_refs:
  - "drift WO-POLE-GPS PG-10…PG-16 (nền), PG-17…PG-22 (ticket này)"
  - "drift POLE-PHOTO-AI PP-9, PP-10; PHOTO-REVIEW PP-14, PP-15 (luật công bố dùng lại)"
depends_on: ["PR #320 (đã merge 29/11/2026)"]
---

## Bối cảnh

WP6 (Thịnh) muốn gửi kèm đèn Sáng/Tắt khi đo GPS cho cột mới, để duyệt xong cột có trạng thái ban đầu. Khảo sát code làm trong chat
29/11/2026. Mỹ chốt cùng ngày: BE không kiểm giờ, nhãn tuỳ chọn, cột có toạ độ gửi nhãn → 400, làm sau khi #320 merge.

## Phải đọc trước

- `docs/contract-drift.md` PG-10…PG-22, PP-9 / PP-10 / PP-14 / PP-15
- `docs/agents/traps/faults-workorders.md` mục WO-POLE-GPS, `survey.md` mục POLE-PHOTO-AI, `migrations.md`

## Yêu cầu

PG-17…PG-21. Tiêu chí xong:

- [x] `dotnet test` xanh, gồm `WorkOrderPoleGpsLampTests` (API, sync, công bố, hoàn tác, migration)
- [x] Phá thử: bỏ chặn cột có toạ độ, bỏ `not_newer`, bỏ chống trùng sự cố, bỏ giữ confidence, bỏ điền cờ trong migration → đều đỏ
- [x] Hai file OpenAPI sinh lại, lint hợp lệ

## KHÔNG ĐƯỢC làm

- Không thêm kiểm tra khung giờ ở BE (PG-22).
- Không nới luật từ chối ảnh cột khi cột chưa có toạ độ; không đổi luật `/pole-photos`.
- Không áp migration lên `luxmap_dev` / VPS, không push, không tạo PR khi Mỹ chưa đồng ý.
