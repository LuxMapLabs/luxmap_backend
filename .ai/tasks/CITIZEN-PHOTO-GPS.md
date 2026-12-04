---
ticket: CITIZEN-PHOTO-GPS
title: Đối chiếu GPS lúc chụp ảnh phản ánh với cột gắn mã QR
status: in_review
phase: 2
---

WP5 đọc metadata từ file gốc trước khi chuyển ảnh sang JPEG. Quản lý cần biết vị trí máy ảnh lúc chụp cách cột gắn mã QR bao xa.
Hợp đồng ở [drift CPG-1…CPG-4](../../docs/contract-drift.md#citizen-photo-gps--đối-chiếu-vị-trí-lúc-chụp-ảnh-phản-ánh-03122026).
Xem [Phase 1](../results/CITIZEN-PHOTO-GPS-p1.md) và [kết quả Phase 2](../results/CITIZEN-PHOTO-GPS-p2.md).

Mỹ duyệt Phase 2 ngày 03/12/2026. Phạm vi gồm form công khai, lớp Citizen, migration, OpenAPI và test tích hợp.
Không mở rộng quyền xem ảnh, không lưu tọa độ thô từ ảnh và không dùng khoảng cách để tự động quyết định báo cáo.
