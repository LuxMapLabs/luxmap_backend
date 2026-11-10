---
ticket: SURVEY-SEGMENT-OUTAGE
title: Sinh sự cố cấp đoạn (`segment_outage`) khi duyệt sweep — SF-3
status: ready
phase: 1
owner: claude (viết) · codex `-p river` (khảo sát độc lập + review)
branch: docs/SURVEY-SEGMENT-OUTAGE-p1
contract_refs:
  - "docs/contract-drift.md mục SRS-FLOW, dòng SF-3 (chốt 25/10/2026)"
  - "Contract §2.3 `has_active_segment_fault`, §2.4 lọc `cluster_id`"
  - "CLAUDE.md: 'Sự cố cấp đoạn là một nguyên nhân, không phải N sự cố bóng' (CV-15)"
depends_on: []
---

## Bối cảnh

SF-3 đã chốt: `segment_outage` do **backend sinh khi duyệt sweep**: ≥ **N = 3** cột `out` / `dim` **liền nhau dọc tuyến**
(thứ tự `position`) → **một** sự cố cấp đoạn (CV-15, `cluster_id`). N là `system_setting`, cấu hình được. Ghi phiên bản lúc sinh
(BE-34, VR-8).

Hiện trạng (đọc trên `origin/dev` d128e97):

- `SurveyReviewService.Publish` (`src/LuxMap.Modules.Survey/Review/SurveyReviewService.cs`) sinh **một `Fault` cho mỗi cột** `out` / `dim`
  khi accept sweep; không gom gì.
- `FaultCluster` (`src/LuxMap.Modules.Faults/Entities/FaultCluster.cs`) và `fault.cluster_id`, `work_order.cluster_id` đã có bảng / cột,
  **chưa gì ghi**. `FaultType.SegmentOutage` có trong enum, chưa gì sinh.
- `GET /map/segments` đã đọc `has_active_segment_fault` từ sự cố `segment_outage` đang mở (`MapQueryService`).
- `system_setting` đọc qua `SystemSettingValues` (`src/LuxMap.Persistence/Settings/SystemSetting.cs`), hiện có `DimThresholdRatio`, `IotOfflineAfter`.
- Thứ tự dọc tuyến: `SurveyChainageQuery` (khảo sát) và `GET /work-orders/{id}/poles` (`position`).

## Phase 1 — khảo sát, KHÔNG sửa `src/`, dừng cứng

Trả lời bằng **bằng chứng từ code** (file:dòng), rồi đề xuất phương án cho từng D-item dưới đây. Không tự chọn thay Mỹ.

1. **Hình dạng dữ liệu.** Sự cố cấp đoạn là một dòng `fault` (`fault_type = segment_outage`, `pole_id` null, `segment_id`, `cluster_id`)?
   CHECK nào của `fault` chặn / đòi gì (`ck_fault_pole_or_location`, `ck_fault_override_is_lamp_class`)? `location` lấy từ đâu?
2. **Sự cố bóng của các cột thành viên.** Vẫn sinh N `lamp_out` / `lamp_dim` và gắn `cluster_id`, hay chỉ sinh một `segment_outage`?
   Hệ quả với: trạng thái cột đã công bố, thống kê (đếm sự cố), phiếu công việc (`follow-up` tự mang sự cố), precision / recall theo lớp.
3. **"Liền nhau" nghĩa là gì.** Thứ tự lấy từ đâu (ảnh chụp GIS của run, chainage lúc xử lý, hay hình học hiện tại)? Cột `unknown` /
   không quan sát được nằm giữa có cắt chuỗi không? `normal` cắt. Cột hai bên đường, hai chiều chạy (pass), tuyến liên xã (chuỗi vắt hai xã).
4. **`out` và `dim` chung một chuỗi hay riêng?** SF-3 viết "`out` / `dim`".
5. **Tuyến hay mạch.** CLAUDE.md: báo tỉ lệ cột có mạch xác nhận (`feeder_source = verified`); cột không gán được mạch thì gom theo hình học
   và ghi độ tin cậy giảm. SF-3 chốt theo tuyến + `position`. Có cần cắt chuỗi tại ranh giới feeder không, và ghi độ tin cậy thế nào?
6. **Trùng lặp và idempotency.** Tuyến đã có `segment_outage` đang mở (`FaultStatusSets.Open`) → bỏ qua, gộp, hay sinh mới? Cột thành viên đã có
   sự cố bóng mở từ sweep trước → có gắn `cluster_id` vào sự cố cũ không (đổi dòng `fault` đã tồn tại)?
7. **Severity, `status_confidence`, `detected_at`, `origin_observation_id`** của sự cố cấp đoạn.
8. **Phiên bản (BE-34 / VR-8).** `fault_cluster.clustering_model_version` đang là `text` nullable. Thuật toán gom cụm có cần một dòng
   `artifact_version` không; `VersionedResultColumn` phải khai gì để `VersionedResultColumnTests` xanh?
9. **`system_setting`.** Tên khoá, mặc định 3, cận dưới / trên, ai sửa, có cần endpoint / migration seed không (xem cách BE-33 làm).
10. **Audit, thông báo, khoá hàng, phạm vi xã** (`FaultCluster` là `ICommuneScoped`; guard ghi; thứ tự khoá trong `Publish`).
11. **Bề mặt API.** Có field mới nào ở `GET /faults`, `GET /map/segments`, chi tiết cột không? Hay chỉ đổi ngữ nghĩa (giá trị trước đây không bao giờ xuất hiện nay xuất hiện)?
12. **Ngoài phạm vi cần nêu tên:** ảnh cột được Quản lý xác nhận (`ReviewedPolePhotoPublisher`) có gom không; sự cố cấp đoạn đóng thế nào khi sweep sau thấy đèn sáng lại.

Kết quả: `.ai/results/SURVEY-SEGMENT-OUTAGE-p1.md` gồm hiện trạng có trích dẫn, phương án cho từng mục, danh sách **D-item** để Mỹ chốt,
ước lượng phạm vi Phase 2 (file chạm, migration, test, phá thử).

## KHÔNG ĐƯỢC làm

- Không sửa `src/`, `tests/`, migration, Contract, OpenAPI trong Phase 1.
- Không thêm / đổi tên giá trị enum; không thêm `source_channel`.
- Không đổi `fault_type` của sự cố đã tồn tại (phân loại lại đi `override_fault_type`; và `ck_fault_override_is_lamp_class` giới hạn nó).
- Không gộp `unknown` vào `out` ở bất kỳ bước đếm nào.
- Không suy phiên bản từ "bản hiện tại" lúc đọc — ghi lúc sinh.
- Không tự chọn D-item; không mở PR code.
