---
ticket: REPAIR-FIXTURE-PENDING
title: Ảnh sau theo từng cột và không chấm đèn mờ khi thay bóng đang chờ duyệt
status: review
owner: claude
branch: feat/REPAIR-FIXTURE-PENDING
contract_refs:
  - "POST /work-orders/{id}/complete, POST /sync/push (op complete) — AFTER_EVIDENCE_REQUIRED details.pole_ids"
  - "luxEvaluation.reason_codes[] — thêm replacement_pending"
depends_on: [REPAIR-FIXTURE-CHANGES]
---

## Phạm vi

Hai việc còn lại sau PR #357, Mỹ duyệt 11/12/2026. Luật ở `docs/contract-drift.md`, RFC-14 và RFC-15.

## Tiêu chí xong

- [x] Cột đã sửa / thay / lắp thiếu ảnh `after` → 409 kèm `pole_ids`; `not_fixed` không đòi; app cũ không đổi.
- [x] Đêm từ `replaced_on` của phiếu chưa duyệt không chấm `dim`, không vào baseline; đêm trước đó vẫn chấm.
- [x] Phá thử từng chốt.

## KHÔNG ĐƯỢC làm

Migration; cờ "Cần đổi bảo hành" và API bộ đèn đã tháo (RFC-13); đổi đường sweep video.
