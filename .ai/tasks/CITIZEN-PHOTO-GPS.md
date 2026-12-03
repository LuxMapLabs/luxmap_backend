---
ticket: CITIZEN-PHOTO-GPS
title: Đối chiếu GPS lúc chụp ảnh phản ánh với cột gắn mã QR
status: proposed
phase: 1
---

WP5 đọc metadata từ file gốc trước khi chuyển ảnh sang JPEG. Quản lý cần biết vị trí máy ảnh lúc chụp cách cột gắn mã QR bao xa.
Đề xuất hợp đồng ở [drift CPG-1…CPG-4](../../docs/contract-drift.md#citizen-photo-gps--đối-chiếu-vị-trí-lúc-chụp-ảnh-phản-ánh-03122026).
Đối chiếu hiện trạng và tiêu chí kiểm chứng ở [Phase 1](../results/CITIZEN-PHOTO-GPS-p1.md).

Phase 2 bắt đầu khi Mỹ duyệt thay đổi API và migration. Phạm vi gồm form công khai, lớp Citizen, migration, OpenAPI và test tích hợp.
Không mở rộng quyền xem ảnh, không lưu tọa độ thô từ ảnh và không dùng khoảng cách để tự động quyết định báo cáo.
