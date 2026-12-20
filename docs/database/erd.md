# LuxMap — lược đồ DB đích (ERD) theo Phiếu v1.4

Chốt 01/10/2026 (OPS-SCHEMA). Khảo sát đầy đủ, bằng chứng từng dòng và các phương án đã cân nhắc:
[`.ai/results/OPS-SCHEMA-p1.md`](../../.ai/results/OPS-SCHEMA-p1.md) (Codex) — tài liệu này là **bản đã quyết**,
gọn hơn đề xuất gốc (32 bảng mới → 22). Nguồn phạm vi: [Phiếu FA26SE222 v1.4](../registration/FA26SE222_v1.4.md).

> ⚠️ Đây là **đích**, không phải lược đồ đang chạy. Mỗi bảng mới vào DB qua migration của **ticket sở hữu nó**,
> có Phase 1 riêng; tên cột dưới đây là hướng, ticket được phép tinh chỉnh nhưng không được đổi quyết định ở
> mục "Đã chốt" mà không ghi lại. Mục nào chạm bề mặt API là **SELF-SIGNED, nền tạm tới FW kế tiếp**.

## Kết luận ngắn

- **Không bỏ bảng nào** trong 17 bảng hiện có. Không có bảng hay cột nào "thừa" cần DROP.
- **Lên Supabase không cần đợi ERD này xong.** Không bảng mới nào phải có trước lần chép dữ liệu; migration
  chạy bình thường trên Supabase sau khi lên. Bản chép giữ nguyên dữ liệu, kể cả 114 bóng mang giá trị tạm —
  FX-1 sửa bằng migration + cập nhật dữ liệu **sau** khi chép cũng được, vì chưa có gì trỏ vào các giá trị đó.
- Phần thiếu lớn nhất là **khảo sát video** (13 bảng). Tiếp theo: IoT testbed, bằng chứng, QR công dân,
  kiểm chứng thực địa, cấu hình, registry phiên bản.

## Đã chốt

| # | Quyết định | Căn cứ / ai quyết |
|---|---|---|
| Q1 | Giữ tên Contract: **`survey_sweep` = một phiên khảo sát** (SWP), `survey_frame` = ảnh trích từ clip (FRM), `detection` (DET), chuỗi **`luminance_history`**. Không đổi sang "session" | Contract §1.2/§5.6 đã công bố `sweep_id`, `last_sweep_id`, `recent_frames`; Codex + Claude |
| Q2 | Raw của phiên vào SQL: **mẫu lux BLE và GPS track đều thành bảng**; video ở MinIO, bảng giữ khoá/hash từng clip | D-R21; GPS 1 Hz là ít, và khâu ghép cột + độ phủ cần truy vấn nó |
| Q3 | Mỗi lần xử lý là một **`survey_processing_run`** bất biến (giữ cả lần chạy cũ); `pole_observation` là ứng viên theo **từng lượt đi**; `luminance_history` là **một kết quả công bố / cột / sweep** | NFR tái lập + "sửa ghép cột" (Phiếu dòng 173); D-R21 |
| Q4 | **Baseline có phiên bản** + bảng thành viên (lượt nào tạo nên nó) — lượt đang đánh giá không được nằm trong baseline của chính nó | Phiếu dòng 59; BE-15 câu hỏi mở 4 |
| Q5 | Kết quả chỉ **công bố** (ghi `luminance_history`, `pole_current_status`, sinh fault) **sau khi Quản lý chấp nhận phiên** | `.ai/tasks/BE-15.md` (flow 30/09); Phiếu dòng 91 |
| Q6 | Phiếu khảo sát = `work_order.task_kind = 'survey'` + **`work_order_segment` có thứ tự**; một phiếu nhiều sweep (khảo sát lại) | FR-1, BE-15 |
| Q7 | **Tuyến liên xã:** phiếu neo vào **một xã**, nhưng được chứa tuyến/cột của các xã khác **trong phạm vi của người tạo**; kết quả theo cột mang **xã của cột**. Cột ngoài phạm vi → không xử lý, báo rõ trong độ phủ. **ACCT-1 (29/10): tài khoản thường chỉ một xã, nên phạm vi cho phép chỉ còn xã của người giao; giữ mô hình/logic Q7 cho dữ liệu cũ. Giới hạn hiện thực: processor có thể từ chối cả job `JOB_SCOPE_INVALID` khi tuyến có cột cùng nguồn xã khác, xem ACCT-1** | Dữ liệu thật 28/09: Nguyễn Xiển & Phước Thiện chạy qua cả Long Phước và Long Bình. Claude quyết (Codex nghiêng "một phiếu một xã" — chia tuyến thực tế sẽ cắt ngang các đoạn đường) |
| Q8 | **Một registry phiên bản chung `artifact_version`** (model CV, thuật toán ghép, gom cụm, firmware module/node, profile) — không hai bảng | BE-34; Codex nghiêng "registry tối thiểu". ✅ **Hiện thực 23/10/2026** (BE-34, migration `AddVersionTraceability`, drift VR-1…VR-9): thêm `node_firmware`, `lux_module_firmware`; code ở `LuxMap.Persistence.Versions`; lịch sử firmware thiết bị ở `iot_node_firmware` |
| Q9 | Cấu hình (ngưỡng dim, ngưỡng offline, …) ở **`system_setting`** key/value có audit; mỗi run **chụp lại** giá trị đã dùng | BE-33, Phiếu dòng 157; đơn giản hơn bảng config có version. ✅ **Hiện thực 22/10/2026** (migration `AddSystemSettings`, drift SET-1…SET-7): hai khoá; "audit" là bảng append-only riêng `system_setting_change` vì `audit_event` bắt buộc `commune_id` |
| Q10 | **Thêm `electrical_cabinet`** (tủ điện): `feeder.cabinet_id` nullable, `iot_node.cabinet_id` **bắt buộc**, `iot_node.geom` **bỏ** — toạ độ thuộc trụ. Hiện thực 07/10/2026 (`AddElectricalCabinet`, CAB-1…CAB-8). **Mỹ sửa 14/11/2026:** trụ ↔ node **0..n** thay cho 0..1 (`AllowMultipleIotNodesPerCabinet`, CAB-MN-1…CAB-MN-4); phase 1 giữ mô hình relay | Phiếu dòng 215/239 liệt kê *electrical cabinets* là tài sản được quản lý; Mỹ chốt 07/10, sửa cardinality 14/11 |
| Q11 | Nguồn của fault tự động: **cột FK nullable trên `fault`** (`origin_observation_id`, `origin_node_id`) — không bảng `fault_origin` | Codex phương án A. ⚠️ **Đính chính 02/10:** bản đầu ghi "một fault mở / cột / loại đã chặn sinh trùng" — **sai**: `fault` chỉ có unique `client_op_id` (`FaultConfigurations.cs:160–162`). Chống trùng phải làm ở khâu công bố (khoá cột + `FaultStatusSets.Open`), xem BE-15 D-12 |
| Q12 | **FX-1 (Mỹ chọn):** `fixture_type`, `lamp_watt`, `install_date` **nullable khi chưa xác minh** (114 bóng thực địa về NULL) + enum thêm giá trị cho **đèn cao áp sodium** | Mỹ 01/10/2026; chạm Contract §1/§5.1 → SELF-SIGNED, đưa ra FW |
| Q13 | **Bỏ `ExternalUnit`/SLA** khỏi domain model; prefix `EXT` để trống | Phiếu v1.4 chỉ giao việc cho Kỹ sư hiện trường; WO-1/5 đã loại ở BE-23 |
| Q14 | Dataset gán nhãn: **manifest có phiên bản ngoài DB** (object store), chưa làm bảng | Deliverable nhưng chưa có UI gán nhãn; Codex + Claude |
| Q15 | Không tạo bảng aggregate (`feeder_runtime_night`, độ phủ theo tuyến) — **tính từ nguồn trước**, materialize khi đo thấy cần | Codex + Claude |
| Q16 | `external_ref` tạm → mã kiểm kê thật: **cập nhật trên cùng ID** theo bảng ánh xạ đã duyệt, không alias | D-R10; Codex phương án A |
| Q17 | `administrative_unit` thêm **ranh giới nullable** (nguồn OSM, đã dùng thật ở khảo sát 28/09) — để suy xã cho sự cố không có cột | BE-18 quy tắc 2 ghi "chưa có nguồn ranh giới" — nay đã có. **13/11: cột `boundary` đã thêm** (drift COMMUNE-BOUNDARY). **26/11:** COMMUNE-BOUNDARY-GUARD dùng ranh giới làm **chốt chặn khi ghi `pole` / `electrical_cabinet`** (CBG-1…CBG-11), nhưng **vẫn KHÔNG suy `commune_id`** từ ranh giới — phần suy xã của Q17 vẫn chưa làm |
| Q18 | `fixture.slot smallint NOT NULL` 1..2 + UNIQUE `(pole_id, slot) WHERE removed_date IS NULL`. MULTI-FIXTURE cho **hai** bộ đang dùng mỗi cột; **ONE-FIXTURE (15/11) khoá về một**: thêm `ck_fixture_active_slot` (bộ đang dùng ở slot 1), slot 2 chỉ còn trên bộ đã ngừng dùng. Trạng thái, baseline theo cột | MULTI-FIXTURE (MF-1) Mỹ 11/11/2026; ONE-FIXTURE (OF-1) Mỹ 15/11/2026; SELF-SIGNED |

**POLE-SEGMENT-NULL (Mỹ, 02/11/2026):** `pole.segment_id` nullable, quan hệ cột → tuyến optional;
null nghĩa là chưa phân tuyến. Giữ FK đơn `Restrict`, index và xã bắt buộc; không thêm `segment_source`,
không nới `fault_cluster` hay target khảo sát. PR 2a chỉ nới schema, chưa có hiệu lực với client tới PR 2e.
Rollback từ chối khi còn cột null, không xoá/gán/default ngầm (D-12).
Quyết định đầy đủ: [POLE-SEGMENT-NULL](../contract-drift.md#pole-segment-null--cột-chưa-phân-tuyến-02112026).

**Chờ người khác, không phải quyết định của backend:** gói telemetry nhiều relay và khoá chống trùng (nhóm IoT —
Đạt, IOT-09/10); giao thức ACK lệnh điều khiển (D-R7); phương pháp ground truth `dim`/`out` (D-R23 — WP4/FO, bảng
`field_verification` dưới đây đủ chung cho mọi phương pháp); thuật toán gộp lượt và tính baseline (WP4, sau thử
nghiệm); ảnh báo sự cố EV-2 (staging hay multipart — FW); tên bảng notification (BE-27 cùng FE2); sync offline
(BE-43 cùng WP6).

## Bổ sung POLE-PHOTO-AI (15/10/2026, Mỹ SELF-SIGNED, nền tạm)

Theo D-1…D-17 và D-5a…e, thêm `work_order_pole_photo` (PPH, metadata ảnh + snapshot AI ON/OFF + quyết định Quản lý),
FK tới work_order, pole + commune, uploaded_by/decided_by; `fault.origin_pole_photo_id` nullable trỏ ghép tới ảnh/pole/xã.
Đây là ảnh vận hành, không pole_observation hay evidence after. Chỉ confirm mới publish qua cùng writer survey;
không ghi luminance_history/baseline. Q5 mở thêm nguồn **ảnh đã duyệt**, Q11 thêm nguồn ảnh cho fault; Q8 giữ registry survey,
ảnh dùng chuỗi model/artifact như Citizen theo D-10 đợt đầu. Chi tiết drift PP-1…PP-10; migration AddWorkOrderPolePhotos.

## Bổ sung POLE-VIDEO PV-a (04/11/2026, Mỹ SELF-SIGNED, nền tạm)

D-1 phương án C: clip một đèn nằm **trong chính dòng `work_order_pole_photo`** — 17 cột `video_*` nullable, tất cả-hoặc-không
(`ck_pole_photo_video_complete`): clip gốc (`video_object_key` / `video_sha256` / `video_bytes` / `video_duration_ms`, bucket `luxmap-video`),
đếm frame (`video_sampled_frames`, `video_on_frames`, `video_off_frames`, `video_daylight_frames`), trải confidence
(`video_confidence_min/median/max`, vắng khi không frame nào bỏ phiếu), `video_median_luma`, cờ `video_hdr` (D-14),
`video_extractor_version_id` (FK `artifact_version`, BE-34), `video_reason_code`, và lượt mở clip của người quyết định
(`video_viewed_by/at`, D-13). **`byte_count` / `width` / `height` của dòng vẫn mô tả FRAME đại diện** (cap 16 MiB của
`ck_pole_photo_sizes`); dung lượng clip là `video_bytes` — thống kê dung lượng phải cộng cả hai (đã khai `StoredObjectColumn` cho
`video_object_key`). Trần thời lượng / số frame là cấu hình dịch vụ, không ở CHECK. Thêm `audit_event.action = 'viewed'`.
Migration `AddPoleVideoColumns` (chỉ thêm; `Down()` từ chối khi đã có clip hoặc audit `viewed`). Chưa có endpoint — PV-b/PV-c.


## Bổ sung ASSET-MAINTENANCE C (09/12/2026, Mỹ duyệt Phase 1)

Thêm tám cột register nullable và `asset_maintenance` ở Assets (AM-C1…AM-C10 SELF-SIGNED);
[đặc tả C](../asset-maintenance.md). Maintenance là sự kiện con người, append-only, không version thuật toán.
C3 (Mỹ ký addendum 09/12) thêm `pole_id`, mở CHECK thành typed XOR cabinet/node/pole, FK ghép cùng xã Restrict; node trỏ retained identity, không giữ active node khỏi bị xoá.
FK WO optional chỉ ở DB trong C; Run B bên dưới thêm writer done, không đổi các migration C.
Last/due/status/feeder count tính lúc đọc, không có cột aggregate. Cột lấy thời điểm muộn hơn giữa repair của #348 và MAX log,
nguồn `repair|maintenance|null`, WO ID chỉ khi repair thắng; không sao repair vào log. Cột không có interval/due.
Migration mới `AddPoleAssetMaintenance`: FK DB-only `(pole_id, commune_id)` → pole Restrict dùng lại `ak_pole_photo_target`,
index dẫn đầu xã, Down từ chối khi còn log cột, không xoá unique đích dùng chung. Rollback không xoá dữ liệu để ép Down.

## Bổ sung ASSET-MAINTENANCE B (09/12/2026, Mỹ duyệt D-items và addendum chỉ tủ/node)

`task_kind` có giá trị thứ năm `maintenance` (**BREAKING enum**, AM-B1…10 SELF-SIGNED).
`work_order_asset_target` ở WorkOrders: PK `(work_order_id,position)`, `position >= 0`, `commune_id`,
`asset_kind=cabinet|iot_node`, nullable `cabinet_id`/`node_id` typed XOR, nullable `released_at`.
Implement ICommuneScoped + IAudited; release thay đổi nên không immutable. FKs Restrict `(work_order_id,commune_id)` → WO,
`(cabinet_id,commune_id)` → cabinet, `(node_id,commune_id)` → retained identity (FK node chỉ ở DB), và HasCommuneReference.
Giữ index xã đầy đủ; index ghép WO/xã, cabinet/xã, node/xã; unique mỗi WO×target và partial unique mỗi asset chưa release.
CHECK WO maintenance không segment/cluster/parent/root. Cross-row maintenance-only, ≥1 target, không fault/pole/segment links
được canh ở service (không thêm cross-table trigger). Tủ và node là hai tài sản độc lập; cột/bóng không là mục tiêu.
Done đầu ghi N immutable log + WO + một audit snapshot N log + notice/receipt trong cùng SaveChanges/transaction;
unique `(work_order_id,cabinet_id)` / `(work_order_id,node_id)` trên log có filter cả hai NOT NULL.
Return/recomplete giữ log đầu; verify/cancel mới release. Xoá node kiểm target chưa release ở cả hai đường dưới khoá node;
identity sống lâu hơn active node. Migration mới `AddMaintenanceWorkOrders`, Down từ chối data/audit B trước mọi DROP, giữ C.

AM-B6a/b thêm `repair_evidence.asset_target_position int NULL`. FK Restrict `(work_order_id, asset_target_position)`
trỏ PK của `work_order_asset_target`; ảnh và mục tiêu cùng tham chiếu phiếu trong xã. CHECK chỉ nhận liên kết trên ảnh
`observation` thuộc phiếu và không gắn cột. Migration giữ ảnh cũ ở NULL và từ chối Down khi còn liên kết.

## ERD

Ký hiệu trong ngoặc của khoá: `HIỆN CÓ`, `SỬA` (bảng có, thêm/đổi cột), `MỚI`. Chỉ vẽ cột chính và quan hệ miền;
FK tới `administrative_unit` (mọi bảng có `commune_id`) và tới `app_user` (người tạo/duyệt) lược bớt cho dễ đọc.

```mermaid
erDiagram
    administrative_unit {
        text commune_id PK "SỬA: + boundary nullable (Q17)"
        text name
    }
    app_user {
        text user_id PK "HIỆN CÓ"
    }
    app_user_commune {
        text user_id PK,UK "ACCT-1: mỗi tài khoản tối đa một dòng"
        text commune_id PK,FK "xã duy nhất của tài khoản thường"
        timestamptz assigned_at "migration giữ lần gán sớm nhất"
    }

    electrical_cabinet {
        date warranty_expiry "nullable — DEVICE-WARRANTY"
        text cabinet_id PK "MỚI (Q10) — CAB-001"
        text cabinet_name
        text commune_id FK
        text external_ref
        text segment_id FK "nullable — tủ đặt cạnh tuyến nào (CABINET-SEGMENT)"
        point geom "BẮT BUỘC (CAB-1)"
        text data_source
        date install_date "nullable — AM-C1"
        text managing_unit "nullable"
        double rated_capacity_kva "nullable, hữu hạn >0"
        int maintenance_interval_months "nullable, 1..120"
    }
    road_segment {
        text segment_id PK "HIỆN CÓ"
    }
    feeder {
        text feeder_id PK "SỬA: + cabinet_id"
        text cabinet_id FK
    }
    pole {
        text pole_id PK "HIỆN CÓ"
        text segment_id FK "nullable — POLE-SEGMENT-NULL"
        text feeder_id FK
        date install_date "nullable — ngày cấu trúc, AM-C1"
        text managing_unit "nullable"
    }
    fixture {
        text fixture_id PK "SỬA FX-1 (Q12)"
        text pole_id FK
        text fixture_type "nullable + giá trị cao áp"
        int lamp_watt "nullable"
        date install_date "nullable"
        smallint slot "1 khi đang dùng, 2 chỉ ở lịch sử (Q18)"
    }
    pole_current_status {
        text pole_id PK "SỬA: FK last_sweep_id"
        text last_sweep_id FK
        text status_source_channel "nullable — PSS-1"
        text status_work_order_id "mã phiếu nghiệm thu được lưu cùng nguồn repair — PSS-2"
        timestamptz status_source_recorded_at "khớp updated_at khi nguồn còn hiệu lực — PSS-4"
    }
    iot_node {
        date warranty_expiry "nullable — DEVICE-WARRANTY"
        text node_id PK "SỬA: + cabinet_id, - geom"
        text cabinet_id FK "BẮT BUỘC, nhiều node / tủ (CAB-MN-1)"
        text credential_hash "nullable — SHA-256 hex của bí mật thiết bị (LIGHT-CTRL 2a)"
        timestamptz credential_set_at "nullable — NULL cùng credential_hash (CHECK)"
        date install_date "nullable — AM-C1"
        int maintenance_interval_months "nullable, 1..120"
    }
    iot_node_identity {
        text node_id PK "HIỆN CÓ — giữ khi xoá thiết bị"
        text commune_id FK
        timestamptz deleted_at "nullable"
    }
    asset_maintenance {
        text maintenance_id PK "MỚI — AMT, tối thiểu 6 chữ số"
        text asset_kind "cabinet / iot_node / pole (C3)"
        text cabinet_id FK "XOR node_id / pole_id, cùng xã"
        text node_id FK "retained identity, cùng xã"
        text pole_id FK "C3: nullable, XOR, cùng xã Restrict"
        text commune_id FK
        timestamptz performed_at
        text performed_by FK
        text note
        text work_order_id FK "nullable, server-owned"
        text data_source "snapshot"
        uuid client_op_id "unique nếu non-null"
        timestamptz created_at
    }
    feeder_control {
        text feeder_id PK "HIỆN CÓ"
        bigint mode_seq "nullable — seq của lệnh đã đặt control_mode lần cuối (LIGHT-CTRL D-10)"
    }

    capture_profile {
        bigint profile_id PK "MỚI"
        text name
        int version
        jsonb settings "ISO, shutter, fps, EIS/HDR tắt..."
    }
    work_order {
        text work_order_id PK "SỬA: task_kind + maintenance"
        text task_kind
        bigint capture_profile_id FK "survey"
    }
    work_order_asset_target {
        text work_order_id PK,FK "Run B: maintenance only"
        int position PK "0-based request order"
        text commune_id FK
        text asset_kind "cabinet | iot_node"
        text cabinet_id FK "nullable XOR node_id"
        text node_id FK "nullable, retained identity"
        timestamptz released_at "nullable; verify/cancel only"
    }
    work_order_segment {
        text work_order_id PK "MỚI (Q6)"
        int position PK
        text segment_id FK
    }
    survey_sweep {
        text sweep_id PK "MỚI SWP"
        text work_order_id FK
        text commune_id FK
        text status "nộp / xử lý / chờ duyệt / chấp nhận / trả về"
        bigint elapsed_anchor_ns "đồng hồ chung -> UTC"
        jsonb actual_capture_config
        text data_source
    }
    survey_video_clip {
        bigint clip_id PK "MỚI"
        text sweep_id FK
        int clip_no
        text object_key
        bigint start_elapsed_ns
    }
    survey_gps_sample {
        text sweep_id PK "MỚI"
        int sample_no PK
        bigint phone_elapsed_ns
        point geom
        double accuracy_m
    }
    survey_lux_sample {
        text sweep_id PK "MỚI"
        int sample_no PK
        int seq
        bigint module_ms
        bigint phone_elapsed_ns
        double lux
    }
    survey_processing_run {
        bigint run_id PK "MỚI (Q3)"
        text sweep_id FK
        int attempt
        jsonb settings_snapshot "Q9"
        bigint algorithm_version_id FK
    }
    survey_pass {
        bigint pass_id PK "MỚI"
        bigint run_id FK
        text segment_id FK
        text direction
        double from_fraction
        double to_fraction
    }
    survey_frame {
        text frame_id PK "MỚI FRM"
        text sweep_id FK
        bigint clip_id FK
        bigint pts_ns
        text object_key
    }
    detection {
        text detection_id PK "MỚI DET"
        text frame_id FK
        bigint run_id FK
        text cv_state "on / off"
        double confidence
    }
    pole_observation {
        bigint observation_id PK "MỚI (Q3)"
        bigint pass_id FK
        text pole_id FK "nullable khi chưa ghép"
        text commune_id FK "xã của cột (Q7)"
        double peak_lux
        text cv_state
        double association_confidence
    }
    luminance_history {
        text sweep_id PK "MỚI — công bố (Q5)"
        text pole_id PK
        bigint observation_id FK
        double baseline_ratio
        text classified_as
    }
    luminance_baseline {
        bigint baseline_id PK "MỚI (Q4)"
        text pole_id FK
        int version
        double value
    }
    baseline_member {
        bigint baseline_id PK "MỚI"
        bigint observation_id PK
    }
    artifact_version {
        bigint version_id PK "MỚI (Q8)"
        text component "cv_model / algorithm / firmware..."
        text version
        text artifact_hash
    }
    system_setting {
        text key PK "MỚI (Q9)"
        jsonb value
    }
    telemetry_reading {
        text node_id PK "MỚI — chờ gói IoT"
        timestamptz reading_time PK
        jsonb relays
        text data_source
    }
    lighting_request {
        uuid request_id PK "LIGHT-CTRL 2b — một lần bấm của Quản lý"
        uuid client_op_id "UNIQUE"
        text commune_id FK
        text target_kind "feeder / segment"
        text target_id "ảnh chụp, không FK"
        text requested_mode "on / off / auto"
        text requested_by FK "app_user, RESTRICT"
        text_arr affected_segment_ids "ảnh chụp (I-14)"
        jsonb excluded "ảnh chụp (D-8)"
    }
    lighting_command {
        text command_id PK "CMD-000001 (LC-3)"
        uuid request_id FK
        text node_id FK "ghép (node_id, commune_id)"
        text feeder_id FK "ghép (feeder_id, commune_id) — KHÔNG FK tới feeder_control"
        smallint relay_no "ảnh chụp"
        text cabinet_id "ảnh chụp"
        bigint seq "identity, UNIQUE — thứ tự thực thi (D-10)"
        text status "pending / delivered / applied / failed / expired / superseded"
        timestamptz expires_at
        text reported_mode "nullable — thiết bị báo"
    }
    fault {
        text fault_id PK "SỬA: + nguồn (Q11)"
        text pole_id FK
        bigint origin_observation_id FK
        text origin_node_id FK
    }
    fault_cluster {
        text cluster_id PK "HIỆN CÓ"
    }
    work_order_fault {
        text work_order_id PK "HIỆN CÓ"
    }
    repair_evidence {
        text evidence_id PK "MỚI EVD (BE-24)"
        text work_order_id FK "nullable, đúng một cha WO hoặc fault"
        text fault_id FK "nullable, ảnh sự cố"
        text pole_id FK "nullable, chỉ ảnh phiếu; cùng xã (EV-4)"
        int asset_target_position FK "nullable, ghép work_order_id (AM-B6a/b)"
        text commune_id FK "theo cha, không theo GPS"
        text kind "before / after / observation (EV-1)"
        text object_key
    }
    citizen_report {
        bigint report_id PK "MỚI (D-R1)"
        text pole_id FK
        text status "chờ / nhận / bác"
        text fault_id FK "khi được nhận"
    }
    field_verification {
        bigint verification_id PK "MỚI (D-R23)"
        text pole_id FK
        text condition "normal / dim / out / inconclusive"
        text method
        text lux_id FK "đo thủ công, nếu có"
    }
    lux_reading {
        text lux_id PK "HIỆN CÓ — đo thủ công"
    }
    audit_event {
        bigint audit_id PK "SỬA: mở rộng entity/action"
    }

    road_segment |o--o{ electrical_cabinet : "đặt cạnh, Restrict"
    electrical_cabinet ||--o{ feeder : "cấp"
    electrical_cabinet ||--o{ iot_node : "chứa"
    electrical_cabinet |o--o{ asset_maintenance : "XOR node / pole, Restrict"
    iot_node_identity |o--o{ asset_maintenance : "lịch sử thiết bị, Restrict"
    pole |o--o{ asset_maintenance : "C3: lịch sử cột, Restrict"
    work_order |o--o{ asset_maintenance : "B: first done, một WO x target"
    road_segment |o--o{ pole : "chưa phân tuyến khi null"
    feeder ||--o{ pole : ""
    pole ||--o{ fixture : ""
    pole ||--|| pole_current_status : ""
    iot_node ||--o{ feeder_control : ""
    feeder ||--o| feeder_control : ""
    capture_profile ||--o{ work_order : ""
    work_order ||--o{ work_order_asset_target : "maintenance, cùng xã Restrict"
    electrical_cabinet |o--o{ work_order_asset_target : "XOR node, Restrict"
    iot_node_identity |o--o{ work_order_asset_target : "DB-only FK, Restrict"
    work_order ||--o{ work_order_segment : ""
    road_segment ||--o{ work_order_segment : ""
    work_order ||--o{ survey_sweep : "khảo sát lại"
    survey_sweep ||--o{ survey_video_clip : ""
    survey_sweep ||--o{ survey_gps_sample : ""
    survey_sweep ||--o{ survey_lux_sample : ""
    survey_sweep ||--o{ survey_processing_run : ""
    survey_video_clip ||--o{ survey_frame : ""
    survey_processing_run ||--o{ survey_pass : ""
    survey_frame ||--o{ detection : ""
    survey_pass ||--o{ pole_observation : ""
    pole ||--o{ pole_observation : ""
    pole_observation ||--o| luminance_history : "được chọn"
    survey_sweep ||--o{ luminance_history : ""
    pole ||--o{ luminance_baseline : ""
    luminance_baseline ||--o{ baseline_member : ""
    pole_observation ||--o{ baseline_member : ""
    artifact_version ||--o{ survey_processing_run : ""
    iot_node ||--o{ telemetry_reading : ""
    iot_node ||--o{ lighting_command : ""
    lighting_request ||--o{ lighting_command : ""
    feeder ||--o{ lighting_command : ""
    pole ||--o{ fault : ""
    pole_observation ||--o{ fault : "nguồn CV"
    iot_node ||--o{ fault : "nguồn IoT"
    fault_cluster ||--o{ fault : ""
    work_order ||--o{ work_order_fault : ""
    fault ||--o{ work_order_fault : ""
    work_order |o--o{ repair_evidence : "một trong hai cha"
    fault |o--o{ repair_evidence : "một trong hai cha"
    pole |o--o{ repair_evidence : "EV-4 cùng xã, Restrict"
    work_order_asset_target |o--o{ repair_evidence : "AM-B6a/b cùng phiếu, Restrict"
    pole ||--o{ citizen_report : ""
    fault ||--o{ citizen_report : ""
    pole ||--o{ field_verification : ""
    lux_reading ||--o{ field_verification : ""
    pole ||--o{ lux_reading : ""
    survey_sweep ||--o{ pole_current_status : "last_sweep_id"
```

## Quy tắc áp cho mọi bảng mới

Không phải đề xuất — là luật đã có trong `CLAUDE.md`, nhắc lại để ticket nào cũng thấy:

- **`commune_id` + `ICommuneScoped`** cho bảng có thể là gốc truy vấn (`survey_sweep`, `pole_observation`,
  `luminance_history`, `luminance_baseline`, `electrical_cabinet`, `lighting_command`, `repair_evidence`,
  `citizen_report`, `field_verification`, `survey_processing_run`). Bảng chi tiết luôn đi qua cha (mẫu GPS/lux,
  clip, frame, detection, pass, baseline_member) thì **không** — và mọi đường đọc/ghi phải lookup cha đã scope trước.
- **`data_source`** trên `survey_sweep`, `survey_frame`, `pole_observation`, `luminance_history`, `luminance_baseline`,
  `telemetry_reading`, `field_verification`, `electrical_cabinet`, `citizen_report` — không gộp nguồn khi thống kê.
- **Mọi FK mới là `Restrict`.** Dữ liệu đo, nhãn, bằng chứng, quyết định là sự kiện đã xảy ra.
- **Mọi cột `double precision` đo được có CHECK loại NaN/±Infinity** (lux, ratio, baseline, confidence, accuracy, …).
- **Đồng hồ thiết bị giữ `bigint`** (ns / ms) — không đổi sang `double` hay UTC rồi mất độ phân giải.
- **`IAudited`** cho thao tác quyết định (nộp / duyệt / công bố phiên, sửa ghép cột, lệnh điều khiển, duyệt báo cáo
  QR, xác nhận kiểm chứng) — **không** cho từng mẫu thô.
- Thêm index dẫn đầu bằng `commune_id` thì khai lại `HasIndex("CommuneId")` (bẫy partial index).

## Thứ tự làm

1. **FX-1** (Q12) — follow-up BE-12: migration nullable + enum cao áp, Contract lên version, đưa 114 bóng về NULL.
2. **Khảo sát video** — BE-15/16/17: `capture_profile` → `work_order_segment` + survey → `survey_sweep` + raw →
   run/pass/frame/detection/observation → `luminance_history` + baseline. Cần trước: D-R28 (upload video),
   `artifact_version` + `system_setting` (BE-34/BE-33, tối thiểu).
3. **IoT testbed** — `telemetry_reading` (IOT-09 cùng Đạt), `lighting_command` (D-R7).
4. **Bằng chứng & báo cáo** — `repair_evidence` (BE-24, EV-1), ảnh báo sự cố (BE-41, EV-2), `citizen_report` (ticket
   D-R1), `field_verification` (D-R23 cùng WP4).
5. **Tài sản bổ sung** — `electrical_cabinet`, ranh giới xã (follow-up BE-12).
6. **Notification** (BE-27, chốt tên cùng FE2) và **sync offline** (BE-43, cùng WP6) — chưa có trong ERD vì tên và
   hình dạng phải chốt cùng consumer.

### EVIDENCE-POLE — liên kết cột của ảnh bằng chứng (EV-4, Mỹ 14/11/2026)

`repair_evidence.pole_id text NULL`, không backfill. Ảnh phiếu có thể là tổng quan (NULL), hoặc gắn cột thuộc WO-12 **cùng xã
phiếu** (D-3 A: ngoại lệ hẹp hơn Q7; xã ảnh vẫn từ phiếu). Nhận cột chưa định vị; không suy từ GPS. Ảnh fault giữ pole_id NULL,
CHECK `ck_repair_evidence_fault_no_pole` (`fault_id IS NULL OR pole_id IS NULL`). FK ghép DB-only
`fk_repair_evidence_pole_same_commune` `(pole_id, commune_id) → pole(pole_id, commune_id)` ON DELETE RESTRICT tái dùng
`ak_pole_photo_target`, không thêm alternate key EF cho Pole.CommuneId. Index đầy đủ `ix_repair_evidence_pole_id`.
`Down()` từ chối nếu còn liên kết cột, giữ dữ liệu để rollback ứng dụng với schema cộng thêm. SELF-SIGNED, nền tạm tới FW.

### DEVICE-WARRANTY (10/12/2026, SELF-SIGNED)

`electrical_cabinet.warranty_expiry` và `iot_node.warranty_expiry`: `date NULL`, không default / backfill / index.
`NULL` là chưa biết. Trạng thái tính lúc đọc bằng `WarrantyWindow`, không lưu, không job/xoá khi hết hạn (D-R16).
Migration `AddDeviceWarrantyExpiry`; Down từ chối khi một trong hai bảng còn ngày. Không đổi quan hệ / bảng / PLAN chép DB.
