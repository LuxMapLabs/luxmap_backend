#!/usr/bin/env python3
"""Builds docs/openapi/luxmap-v1.5.json — the CONSOLIDATED spec that matches api-contract-v1.1.md 1-1.

Run from the repository root after regenerating luxmap-v1.json from code (docs/development.md):

    python3 docs/openapi/tools/gen_consolidated_spec.py
    npx @redocly/cli lint docs/openapi/luxmap-v1.5.json

Source of truth for IMPLEMENTED operations is docs/openapi/luxmap-v1.json, which is exported from
the code and never edited by hand (decision E). This script only ADDS: the endpoints the Contract
specifies but the code does not serve yet (x-luxmap-status = not_implemented), summaries and
operationIds, tag descriptions, the prefixed-id patterns of Contract section 1.2, and the schemas
those endpoints need. Introduced at BE-REVIEW-02 (18/09/2026); the Contract section numbers below
are those of v1.5. GET /auth/me added 19/09/2026 (Contract v1.5). Roles and the capability matrix of
Contract v1.7 (25/09/2026) come from the code as x-luxmap-capability / x-luxmap-roles.
"""
import json, copy, sys, re
from collections import OrderedDict

SRC = "docs/openapi/luxmap-v1.json"
DST = "docs/openapi/luxmap-v1.5.json"

d = json.load(open(SRC), object_pairs_hook=OrderedDict)

# ── info / servers ──────────────────────────────────────────────────────────────
d["info"]["version"] = "1.26"
d["info"]["title"] = "LuxMap API"
# ĐẾM, không gõ tay. Con số này từng là hằng số và nó lệch ngay lần thêm endpoint kế tiếp — cùng lớp
# lỗi với cái tên file `luxmap-v1.4.json` đã trỏ vào hư không. Nguồn chỉ chứa operation đã hiện thực.
HTTP_METHODS = ("get", "post", "put", "patch", "delete")
n_from_code = sum(1 for item in d["paths"].values() for m in item if m in HTTP_METHODS)

d["info"]["description"] = (
    "Contract v1.8 cộng các drift đã hiện thực (BE-23: WO-1…WO-11, FR-2, FR-2a, FR-3; BE-40: F-1…F-6; BE-19: R-1…R-9, P-2, P-3 — nền tạm tới FW). "
    "v1.8 (BE-33a): Quản trị hệ thống tạo tài khoản và mời qua email; POST /auth/register đã gỡ. "
    "v1.9 (POLE-NOTE): ghi chú của kỹ sư trên cột, PUT /assets/poles/{poleId}/note. "
    "v1.10 (BE-27): thông báo trong ứng dụng, đọc bằng polling — /notifications. "
    "v1.11 (N-6): GET /faults/{id} — một sự cố, cùng hình dạng item danh sách. "
    "v1.12 (POLE-NOTE N-4, BREAKING): note thành chuỗi; updated_by/updated_by_name trên tài sản kiểm kê; import nạp ghi chú, kết quả thêm unchanged + warnings[]. "
    "v1.13 (BE-43): GET /sync/bundle + POST /sync/push (offline cho Kỹ sư hiện trường, capability SyncOffline); performed_at? cho bắt đầu / báo xong phiếu. "
    "v1.14 (BE-25): GET /work-orders/agenda — việc đêm nay của một kỹ sư, gom theo tuyến, gần nhất trước khi có near. "
    "BE-28 (SELF-SIGNED, chưa lên Contract — drift ST-1…ST-10): GET /statistics/fixture-status và /statistics/repair-timeliness, capability ReadStatistics. "
    "BE-31 (SELF-SIGNED — drift W-1…W-8): warranty_status tính lúc đọc trên bản đồ và kiểm kê, GET /statistics/warranty, format=csv cho mọi báo cáo thống kê. "
    "CITIZEN-QR P2a (SELF-SIGNED — drift CITIZEN-QR): /qr-codes — Quản lý tạo / thu hồi / liệt kê mã QR trên cột, capability ManageQrCodes. "
    "CITIZEN-QR P2b (SELF-SIGNED): /public/qr/lookup và /public/reports — công dân KHÔNG tài khoản báo sự cố qua mã QR; vào hàng chờ, không thành fault. "
    "CITIZEN-QR P2c (SELF-SIGNED — drift PC-1…PC-10): /citizen-reports — hàng chờ, ảnh, gợi ý AI; accept / merge / reject (Quản lý). "
    "CITIZEN-PHOTO-GPS (SELF-SIGNED — drift CPG-1…CPG-4): metadata lúc chụp theo từng ảnh phản ánh, khoảng cách đến cột và giờ chụp cho Quản lý. "
    "BE-17 (SELF-SIGNED — drift BE-17 SC-1…SC-6): latest_run trên GET /sweeps/{id}, GET /sweeps/{id}/coverage; processing_status chốt 5 giá trị (O-4). "
    "COMMUNE-BBOX (SELF-SIGNED — drift CB-1…CB-6): /admin/communes — Quản trị tạo / sửa xã kèm khung bản đồ; GET /auth/me thêm communes[] và map_bounds. "
    "COMMUNE-BOUNDARY (SELF-SIGNED — drift CBD-1…CBD-6, COMMUNE-BOUNDARY-GUARD CBG-1…CBG-11): PUT /admin/communes/{id}/boundary đặt ranh giới xã; GET /map/communes trả ranh giới các xã trong phạm vi người gọi; has_boundary trên item xã. Từ COMMUNE-BOUNDARY-GUARD ranh giới là LUẬT GHI cho tài sản dạng điểm (pole, electrical_cabinet): ngoài ranh giới → 400 OUTSIDE_COMMUNE_BOUNDARY, xã chưa có ranh giới → 400 COMMUNE_BOUNDARY_MISSING; không lọc, không ẩn tài sản và không suy commune_id. "
    "POLE-LOCATION (SELF-SIGNED — drift PL-1…PL-5, D-3 của COMMUNE-BOUNDARY-GUARD): PUT /assets/poles/{poleId}/location — Kỹ sư hiện trường / Quản lý dời cột trong hành lang khảo sát 25 m của tuyến, capability EditPoleLocation, có audit; ngoài hành lang → 409 POLE_OFF_SEGMENT trước, rồi mới kiểm ranh giới xã → 400. "
    "v1.15 (BE-35, SELF-SIGNED — drift SM-1…SM-8): GET /admin/system/status — job nền, xử lý sweep, đĩa, database, dung lượng theo bucket, capability MonitorSystem (chỉ Quản trị). "
    "v1.16 (BE-33, SELF-SIGNED — drift SET-1…SET-7): GET /admin/settings, PUT /admin/settings/{key} — ngưỡng dim và ngưỡng offline do Quản trị sửa, capability ManageSettings; luminance_history[].dim_threshold_ratio trên chi tiết cột. "
    "v1.17 (ASSET-COMMUNE-NAME, SELF-SIGNED — drift ACN-1): commune_name trên dòng kiểm kê cột / tuyến / mạch / tủ điện của /assets. "
    "v1.18 (BE-34, SELF-SIGNED — drift VR-1…VR-9): /admin/artifact-versions — registry phiên bản (model, thuật toán, firmware), đăng ký firmware, đếm kết quả theo phiên bản; capability ManageSettings. "
    "v1.19 (WO-CANCEL-REQUEST, SELF-SIGNED — CR-1…CR-6): xin/bác hủy lịch assigned, năm trường trạng thái phụ, online-only; polling 30–60 s. "
    "v1.20 (WO-REASSIGN-DATE, SELF-SIGNED — CR-7): giao lại kèm ngày khác. "
    "v1.21 (ASSET-PHOTOS A+B, SELF-SIGNED — FPS-1 / APH-1): control/power_state trên feeders, feeders[] trên map cabinets giữ feeder_ids[]; power luôn unknown. Phần A: gallery cột/tủ PAP/CAP, 10 endpoint, summary/bìa, ẩn giữ bytes; online-only. "
    "v1.22 (ACCOUNT-ONE-COMMUNE — ACCT-1): mỗi tài khoản thường đúng một xã; admin không gán xã, claim [*]; giữ commune_ids dạng mảng. "
    "v1.24 (LUX-BASELINE, SELF-SIGNED — LUX-BASELINE-1…6): protocol tuỳ chọn trên số đo lux (đo đứng yên dưới đèn), evaluation do backend chấm khi Quản lý xác nhận ảnh cột, lux_classified_as/lux_baseline_ratio/lux_reason_codes trên PolePhotoItem, stationary_luminance_* ở chi tiết cột; lux vào ảnh đã quyết → 409. "
    "v1.23 (LUX-PHOTO, SELF-SIGNED — LUX-PHOTO-1…5): photo_id tuỳ chọn trên số đo lux (mỗi ảnh tối đa một số đo); lux_id/lux_value/lux_measured_at trên PolePhotoItem; lux từ điện thoại hoặc máy đo cầm tay, chỉ so cùng meter_model. "
    "v1.26 (DEVICE-WARRANTY, SELF-SIGNED): bảo hành tủ và node, GET /statistics/asset-warranty với counts tách nguồn; PUT vắng giữ/null xoá, Excel ngày tuỳ chọn; endpoint warranty cũ không đổi. "
    "v1.25 (WO-POLE-REF, SELF-SIGNED — WPR-1…WPR-4): external_ref / segment_external_ref / segment_name trên GET /work-orders/{id}/poles; mã chỉ duy nhất trong một xã. "
    "WO-POLE-GPS (SELF-SIGNED — drift PG-1…PG-13, D-3 của COMMUNE-BOUNDARY-GUARD): task_kind pole_gps_update (lệnh đơn lẻ) với segment_id + pole_ids; PDF đính kèm "
    "/work-orders/{id}/attachments; complete nhận pole_locations, chỉ verify mới ghi vào pole.geom (tất cả hoặc không); verify kiểm hành lang trước (409 POLE_OFF_SEGMENT), ranh giới xã sau (400). "
    "ASSET-MAINTENANCE B (SELF-SIGNED, AM-B): BREAKING — task_kind có giá trị thứ năm maintenance; chỉ mục tiêu tủ/node, log ở done, default sync bundle thêm maintenance_assets. "
    "POLE-STATUS-SOURCE (SELF-SIGNED, PSS-1…PSS-4): current_status trên chi tiết cột trả nguồn đã xác lập phân loại, thêm repair và work_order_id của phiếu nghiệm thu nếu được phép đọc. "
    "v1.28 (PG-25-FLAG, SELF-SIGNED): captured_before_order trên pole_locations[] / pole_lamp_reports[]; complete của pole_gps_update nhận ảnh trước ngày tạo phiếu và gắn cờ, không còn 400. "
    "v1.27 (REPORT-PERIOD, SELF-SIGNED — drift RP-1…RP-9): báo cáo dashboard theo kỳ — as_of trên fixture-status, warranty và maintenance-due; GET /statistics/faults, /statistics/overdue-repairs, /statistics/iot-alerts; from/to trên GET /faults và report-email; open_overdue tính tại cuối đêm to. "
    "Sinh bằng docs/openapi/tools/gen_consolidated_spec.py từ docs/openapi/luxmap-v1.json (spec xuất từ "
    f"code, {n_from_code} operation implemented) cộng các endpoint Contract chưa có code (x-luxmap-status = "
    "not_implemented). Quy ước: JSON snake_case, enum chuỗi thường, ISO 8601 UTC hậu tố Z, EPSG:4326, "
    "base path /api/v1. "
    "Endpoint không ghi [Mobile]/[Web] là dùng chung, xác thực bằng Bearer access token."
)
d["servers"] = [
    {"url": "http://localhost:5141", "description": "Development — launchSettings.json profile 'http'"},
    {"url": "https://localhost:7252", "description": "Development — launchSettings.json profile 'https'"},
]

# ── lint fix that is NOT a code change: ApiError.details additionalProperties needs a type ─────
d["components"]["schemas"]["ApiError"]["properties"]["details"]["additionalProperties"] = {}
d["components"]["schemas"]["ApiError"]["properties"]["details"]["description"] = (
    "Túi ngữ cảnh tự do. Luôn có mặt và luôn chứa correlation_id (Contract §1.4)."
)
# FIXTURE-RUNTIME-1: code-generated fields, with explicit consumer-facing semantics.
for schema in ("CreateFixtureRequest", "UpdateFixtureRequest"):
    d["components"]["schemas"][schema]["properties"]["rated_lifetime_hours"]["description"] = (
        "Tuổi thọ danh định của nhà sản xuất, giờ; null = chưa biết. PUT bỏ trường giữ cũ, gửi null xóa. "
        "Không phải thời hạn bảo hành. >0, tối đa 10000000."
    )
for schema in ("ActiveFixture", "PoleMapFixture"):
    props = d["components"]["schemas"][schema]["properties"]
    props["total_on_hours"]["description"] = (
        "Giờ feeder được IoT báo ON kể từ runtime_tracked_from; null = chưa theo dõi. "
        "Tính theo measured_at, dedup và gửi bù; không tự cộng qua khoảng mất mẫu >30 giây."
    )
    props["remaining_lifetime_hours"]["description"] = (
        "rated_lifetime_hours - total_on_hours; giữ giá trị âm khi vượt tuổi thọ; null khi thiếu một vế."
    )
    props["runtime_tracked_from"]["description"] = "Mốc bắt đầu theo dõi Fixture, UTC; không suy giờ đã bật trước mốc này."
    props["runtime_updated_at"]["description"] = "Lần tính bộ đếm gần nhất, UTC; job chạy mỗi 30 giây."
# FEEDER-GEOM-1: the feeder route is stored only. Nothing draws it, and the asset workbook does not carry it (WB-21).
for schema, field in [("CreateFeederRequest", "geom_wkt"), ("UpdateFeederRequest", "geom_wkt"),
                      ("FeederDetail", "geom_wkt"), ("FeederListItem", "has_geometry")]:
    d["components"]["schemas"][schema]["properties"][field]["description"] = (
        "Lộ trình cáp (WKT LINESTRING) CHỈ LƯU: không lớp bản đồ hay sơ đồ tủ nào vẽ nó; workbook không mang (FEEDER-GEOM-1, WB-21)."
    )
# Same lint fix for BE-43's two free-form fields: an untyped `object?` in C# exports `nullable` without `type`.
d["components"]["schemas"]["SyncConflict"]["properties"]["server_state"] = {
    "type": "object", "additionalProperties": True, "nullable": True,
    "description": "Thực thể như hiện tại: WorkOrderDetail (work_order_*) hoặc dòng cột kiểm kê (pole_note); null khi người gọi không còn thấy nó.",
}
d["components"]["schemas"]["SyncError"]["properties"]["details"]["additionalProperties"] = {}
# REPAIR-FIXTURE-CHANGES RFC-10: a conflict keeps the error's details (pole_ids) — same untyped-object lint fix.
d["components"]["schemas"]["SyncConflict"]["properties"]["details"]["additionalProperties"] = {}

# ── tags ───────────────────────────────────────────────────────────────────────
TAGS = OrderedDict([
    ("Auth", "MOBILE (Android) — refresh token trong body. Riêng GET /auth/me dùng chung cho web và mobile."),
    ("WebAuth", "WEB (trình duyệt) — refresh token chỉ trong cookie HttpOnly, kiểm Origin."),
    ("AssetMaintenance", "ASSET-MAINTENANCE C (SELF-SIGNED): immutable cabinet/node/pole history; ReadNetwork reads, ManageAssets records and reads the due calendar."),
    ("Assets", "Quản lý kiểm kê tài sản — Contract §5.3. Không phải endpoint bản đồ §5.1. Ghi = Quản lý (cap:manage_assets); đọc = cap:read_network."),
    ("PoleAssetPhotos", "Gallery cột online-only — APH-1; upload manager/field_engineer, đọc ReadNetwork, ẩn ManageAssets."),
    ("CabinetAssetPhotos", "Gallery tủ online-only — APH-1; Evidence, giữ bytes khi ẩn."),
    ("AssetImport", "Nhập tài sản CSV/GeoJSON theo từng loại file — Contract §5.3."),
    ("LuxReadings", "Số đo sáng TƯƠNG ĐỐI bằng điện thoại hoặc máy đo cầm tay; chỉ so cùng meter_model — Contract §5.7. Ghi = Kỹ sư hiện trường (cap:record_lux_reading)."),
    ("Poles", "Cột đèn trên bản đồ — Contract §5.1. CHƯA HIỆN THỰC (BE-14, BE-20)."),
    ("Segments", "Đoạn đường — Contract §5.2. CHƯA HIỆN THỰC (BE-14)."),
    ("Faults", "Sự cố — Contract §5.4. GET (BE-40, F-1…F-6) và PATCH (BE-19, R-1…R-9) đã hiện thực; POST (BE-41) CHƯA."),
    ("WorkOrders", "Phiếu công việc — BE-23 đã hiện thực, drift WO-1…WO-11 (nền tạm tới FW). Evidence còn BE-24."),
    ("Sweeps", "Phiên khảo sát video — BE-15 P2a đã hiện thực nhận/nộp phiên và đọc (SELF-SIGNED, nền tạm tới FW). Xử lý ở P2b, duyệt ở P2c."),
    ("IotSweeps", "Thumbnail khung hình — Contract §5.6. CHƯA HIỆN THỰC (BE-15 P2b)."),
    ("Sync", "Đồng bộ offline cho Kỹ sư hiện trường — Contract §5.8 (BE-43): gói dữ liệu đầy đủ theo tuyến + hàng chờ thao tác."),
    ("Statistics", "Thống kê dashboard — BE-28 (drift ST-1…ST-10) và bảo hành BE-31 (drift W-1…W-8), SELF-SIGNED, nền tạm tới FW. Đọc = cap:read_statistics (Cấp giám sát, Quản lý, Quản trị). format=csv xuất UTF-8 có BOM, tối đa 10 000 dòng (413 EXPORT_TOO_LARGE)."),
    ("QrCodes", "Mã QR trên cột cho công dân báo sự cố — CITIZEN-QR P2a (drift CITIZEN-QR, SELF-SIGNED, nền tạm tới FW). Chỉ Quản lý (cap:manage_qr_codes). Mã in trên cột chỉ có trong response, không bao giờ trong đường dẫn hay audit; phía công khai là P2b."),
    ("CitizenReports", "Hàng chờ báo cáo của công dân — CITIZEN-QR P2c (drift PC-1…PC-10, SELF-SIGNED, nền tạm tới FW). Đọc = cap:read_citizen_reports (Cấp giám sát, Quản lý, Quản trị — chỉ metadata); quyết định và mở ảnh = cap:review_citizen_reports (Quản lý). Mỗi quyết định gửi kèm submission_count đã xem; báo cáo được quyết một lần. Gợi ý AI chỉ là gợi ý."),
    ("Public", "Công dân báo sự cố qua mã QR trên cột — CITIZEN-QR P2b (SELF-SIGNED, nền tạm tới FW). KHÔNG cần token (D-R1); giới hạn tần suất theo địa chỉ client; mã gửi trong body, không bao giờ trong đường dẫn. Báo cáo vào hàng chờ của Quản lý, không thành fault."),
])
d["tags"] = [{"name": k, "description": v} for k, v in TAGS.items()]

# ── helpers ────────────────────────────────────────────────────────────────────
S = d["components"]["schemas"]

# The bridge DTOs use strings on the wire. Publish their accepted values for client generation.
iot_values = {
    ("IotServerNode", "status"): ["online", "offline", "no_data", "unconfigured", "source_unavailable"],
    ("IotServerNode", "electrical_status"): ["fresh", "stale", "no_data", "unconfigured", "source_unavailable"],
    ("IotNodeStatus", "electrical_status"): ["fresh", "stale", "no_data", "unconfigured", "source_unavailable"],
    ("IotElectricalResult", "electrical_status"): ["fresh", "stale", "no_data"],
    ("IotDiagnosticResult", "electrical_status"): ["fresh", "stale", "no_data", "repairing"],
    ("IotDiagnosticResult", "connection_status"): ["online", "offline", "no_data"],
    ("IotDiagnosticSummaryItem", "electrical_status"): ["fresh", "stale", "no_data", "unconfigured", "source_unavailable", "repairing"],
    ("IotDiagnosticSummaryItem", "connection_status"): ["online", "offline", "no_data", "unconfigured", "source_unavailable"],
    ("IotFeederHistoryResult", "sort_by"): ["measured_at", "received_at"],
    ("IotFeederHistorySample", "reception_type"): ["live", "backfill", None],
    ("IotServerStatus", "status"): ["online", "offline", "unconfigured", "broker_down", "unreachable"],
    ("IotNodeStatus", "status"): ["online", "offline", "no_data", "unconfigured", "source_unavailable"],
    ("IotElectricalResult", "status"): ["online", "offline", "no_data"],
    ("IotFeederElectricalResult", "status"): ["online", "offline", "no_data", "unconfigured", "repairing"],
    ("IotDiagnosticResult", "status"): ["normal", "anomaly", "stale", "no_data", "insufficient_samples", "repairing"],
    ("IotDiagnosticSummaryItem", "diagnostic_status"): ["normal", "anomaly", "stale", "no_data", "insufficient_samples", "unconfigured", "source_unavailable", "repairing"],
    ("IotAnomaly", "code"): [
        "telemetry_stale", "voltage_loss", "voltage_deviation", "current_drop", "current_when_off",
        "ds3231_unavailable", "ds3231_read_failed", "ds3231_time_invalid",
        "ina226_unavailable", "ina226_read_failed", "ina226_shunt_out_of_range",
        "bh1750_unavailable", "bh1750_read_failed",
        "microsd_unavailable", "microsd_read_failed", "microsd_write_failed",
        "lora_tx_blocked", "lora_rx_frame_error",
    ],
    ("FaultOutcomeRequest", "diagnosis"): ["circuit_fault", "iot_measurement_fault"],
    ("IotInspectionReportItem", "diagnosis"): ["circuit_fault", "iot_measurement_fault"],
    ("InspectionReportReference", "status"): ["pending_review", "reported", "completed", "superseded"],
    ("IotInspectionReportItem", "status"): ["pending_review", "reported", "completed", "superseded"],
    ("FaultAdminReportResult", "email_status"): ["queued", "sent", "partial_failed", "failed"],
    ("IotAnomaly", "type"): ["electrical", "hardware"],
    ("FaultAdminReportState", "status"): ["not_reported", "reported", "completed"],
    ("IotAnomaly", "metric"): ["current_ma", "voltage", None],
    ("IotAnomaly", "unit"): ["mA", "V", None],
    ("IotSensorHealth", "status"): ["fresh", "stale", "unknown"],
    ("ElectricalWindowAssessment", "status"): ["insufficient_samples", "evaluated"],
}
def iot_property(schema, field):
    properties = S.get(schema, {}).get("properties", {})
    if field not in properties:
        raise ValueError(f"IoT OpenAPI override requires {schema}.{field}; check the Swagger export")
    return properties[field]


for (schema, field), values in iot_values.items():
    iot_property(schema, field)["enum"] = values

iot_property("IotDiagnosticHistoryItem", "status")["enum"] = ["active", "resolved", "interrupted"]
iot_property("IotDiagnosticHistoryItem", "code")["enum"] = iot_values[("IotAnomaly", "code")]

iot_property("IotDiagnosticSummaryItem", "anomaly_codes")["items"]["enum"] = iot_values[("IotAnomaly", "code")]

iot_property("ElectricalWindowAssessment", "required_samples")["enum"] = [4, 5]
iot_property("ElectricalWindowAssessment", "required_samples")["description"] = "OFF: trung bình 4 mẫu OFF hợp lệ mới nhất. ON: required_samples=5 cho áp và công suất; current_ma_avg và current_drop dùng 4 mẫu ON hợp lệ mới nhất."

repair_request = S["FeederRepairRequest"]
repair_request["required"] = ["action"]
repair_request["properties"]["action"] = {"type": "string", "enum": ["start", "finish"]}
repair_request["properties"]["feeder_id"]["description"] = "Chọn một feeder khi phiếu có nhiều feeder hợp lệ."
S["FeederRepairResult"]["properties"]["status"]["enum"] = ["repairing", "finished"]

S["IotCommandHistoryStatus"]["enum"] = ["success", "pending", "expired"]
iot_property("IotNodeImportItem", "status")["enum"] = ["created", "existing", "failed"]
iot_property("IotNodeImportItem", "row")["description"] = "Số dòng trong Excel, header ở dòng 1."
iot_property("IotCommandStatus", "status")["enum"] = ["pending", "success", "no_data"]
iot_property("IotCommandStatus", "status")["description"] = "POST: pending. GET: success của lệnh được node xác nhận gần nhất, hoặc no_data."
iot_property("IotCommandHistoryItem", "requested_by")["description"] = (
    "Tên người gửi (fallback user ID); sensor cho lần AUTO đổi ON/OFF đã được telemetry xác nhận."
)
iot_property("IotCommandHistoryItem", "command")["description"] = (
    "ON/OFF cho MANUAL hoặc sự kiện sensor trong AUTO; null cho yêu cầu chuyển sang AUTO."
)

S["IotAnomaly"]["required"] = ["code", "observed", "reference", "deviation_percent", "limit"]

for schema in ("IotCommandRequest", "IotCommandStatus", "IotCommandHistoryItem"):
    iot_property(schema, "mode")["enum"] = ["AUTO", "MANUAL"] + ([None] if schema == "IotCommandStatus" else [])
    iot_property(schema, "command")["enum"] = ["ON", "OFF", None]
    iot_property(schema, "auto_schedule")
    auto_type = iot_property(schema, "auto_type")
    auto_type["enum"] = ["full_time", "scheduled", None]
    auto_type["nullable"] = True
    auto_type["description"] = (
        "AUTO full_time: cảm biến cả ngày; scheduled: cảm biến trong khoảng giờ, ngoài khoảng luôn bật. "
        "Bỏ qua trường trong request AUTO cũ mặc định scheduled; MANUAL dùng null/không truyền. "
        "Cảm biến đổi đầu ra sau 5 mẫu hợp lệ liên tiếp; lux đúng 50 hoặc lỗi đọc đặt lại bộ đếm."
    )


iot_command_path = "/api/v1/iot/nodes/{nodeId}/command"
d["paths"][iot_command_path]["post"]["requestBody"]["content"]["application/json"]["examples"] = {
    "ON": {"value": {"mode": "MANUAL", "command": "ON"}},
    "OFF": {"value": {"mode": "MANUAL", "command": "OFF"}},
    "AUTO full_time": {"value": {"mode": "AUTO", "auto_type": "full_time"}},
    "AUTO scheduled": {"value": {"mode": "AUTO", "auto_type": "scheduled",
        "auto_schedule": {"day_start": "06:00", "night_start": "18:00"}}},
}

if "IotAutoSchedule" not in S:
    raise ValueError("IoT OpenAPI override requires schema IotAutoSchedule; check the Swagger export")
S["IotAutoSchedule"]["nullable"] = True

def err_content():
    return {"application/json": {"schema": {"$ref": "#/components/schemas/ApiErrorResponse"}}}

def err(desc):
    return {"description": desc, "content": err_content()}

def json_content(ref):
    return {"application/json": {"schema": {"$ref": f"#/components/schemas/{ref}"}}}

def opid(method, path):
    parts = [p for p in path.replace("/api/v1", "").split("/") if p]
    name = "".join(re.sub(r"[{}]", "", p).title().replace("-", "").replace("_", "") for p in parts)
    return f"{method.lower()}{name}"

# Summaries for the implemented operations (from the controllers' XML docs / behaviour)
SUMMARY = {
    ("get", "/api/v1/iot/nodes/export"): "Xuất node hiện có ra .xlsx, ReadNetwork theo xã; sheet Nodes tương thích cột import, Details gồm node chưa cấu hình, không gọi Bridge; tối đa 5000 node, lọc commune_id",
    ("get", "/api/v1/work-orders/{id}/assets"): "[AM-B] Mục tiêu bảo trì tủ/node theo thứ tự yêu cầu, phân trang; scope qua phiếu + người được giao; loại khác trả items=[]; giữ identity node đã xoá",
    ("get", "/api/v1/work-orders/{id}"): "[RFW-2/3] Chi tiết phiếu kèm thông tin bộ cũ trong fixture_changes và last_returned_at để đối chiếu uploaded_at của ảnh",
    ("get", "/api/v1/assets/export/workbook"): "Xuất mọi loại tài sản theo sheet Excel, ReadNetwork, tối đa 5000 mỗi loại; mẫu nhập tiếng Việt, WKT, bộ đã tháo và sheet Không xuất (WB-19)",
    ("post", "/api/v1/assets/import/{kind}"): "Nạp MỘT loại file kiểm kê (segments|cabinets|feeders|poles|fixtures); 200 kèm kết quả theo dòng. Từ COMMUNE-BOUNDARY-GUARD: dòng pole/electrical_cabinet ngoài ranh giới xã là lỗi dòng geom_wkt, xã chưa có ranh giới là lỗi dòng commune_id (reason trong message); các dòng hợp lệ khác vẫn vào",
    ("post", "/api/v1/assets/import/workbook/preview"): "Đối chiếu workbook tài sản, trả phiên xem trước và các xung đột cần quyết định",
    ("post", "/api/v1/assets/import/workbook/commit"): "Lưu các thay đổi được xác nhận trong phiên nhập workbook",
    ("post", "/api/v1/assets/import/workbook"): "Nạp 5 sheet tài sản .xlsx, xã và data_source qua multipart, all-or-nothing (WB-12…WB-20); 200 kèm committed + lỗi theo sheet/dòng Excel. Từ COMMUNE-BOUNDARY-GUARD: workbook dùng lại cùng planner nên dòng ngoài ranh giới / xã thiếu ranh giới là lỗi dòng như import một loại",
    ("get", "/api/v1/assets/segments"): "Danh sách tuyến — dòng kiểm kê đầy đủ (BE-12b, §5.3.1)",
    ("get", "/api/v1/assets/segments/{segmentId}"): "Một tuyến + geom_wkt + created_at; ngoài phạm vi xã → 404",
    ("post", "/api/v1/assets/segments"): "Tạo tuyến đường; 201 + Location, không body",
    ("get", "/api/v1/assets/feeders"): "Danh sách mạch điện — has_geometry (lộ trình chỉ lưu, FEEDER-GEOM-1) + pole_count + cabinet{cabinet_id, cabinet_name, location} | null (CAB-6); KHÔNG có data_source (§1.6)",
    ("get", "/api/v1/assets/feeders/{feederId}"): "Một mạch điện; geom_wkt null khi chưa khảo sát tuyến cáp, và chỉ lưu — bản đồ không vẽ (FEEDER-GEOM-1)",
    ("post", "/api/v1/assets/feeders"): "Tạo mạch điện; 201 + Location, không body",
    ("get", "/api/v1/assets/poles"): "Danh sách cột kiểm kê — có external_ref, data_source, feeder_id, active_fixture (§5.3.1); unassigned_segment=true chỉ lấy cột CHƯA TUYẾN, lọc trước tổng và phân trang [POLE-SEGMENT-NULL]",
    ("get", "/api/v1/assets/poles/{poleId}"): "Một cột + geom_wkt + segment_name + created_at; ngoài phạm vi xã → 404",
    ("post", "/api/v1/assets/poles"): "Tạo cột; 201 + Location, không body. segment_id vắng hoặc null = cột chưa tuyến [POLE-SEGMENT-NULL]. Có geom_wkt thì điểm phải nằm trong ranh giới xã của cột (trên biên tính là trong), ngoài → 400 VALIDATION_FAILED details.reason=OUTSIDE_COMMUNE_BOUNDARY, xã chưa có ranh giới → COMMUNE_BOUNDARY_MISSING; cột geom_wkt null tạo được ở xã chưa có ranh giới [COMMUNE-BOUNDARY-GUARD D-1/D-2]",
    ("post", "/api/v1/assets/fixtures"): "Ghi một lần lắp bóng; commune_id chép từ cột",
    ("put", "/api/v1/assets/segments/{segmentId}"): "Thay thế TOÀN PHẦN một tuyến; commune_id không sửa được",
    ("delete", "/api/v1/assets/segments/{segmentId}"): "Xoá tuyến; khoá ngoại quyết định (409 ASSET_IN_USE)",
    ("put", "/api/v1/assets/feeders/{feederId}"): "Thay thế TOÀN PHẦN một mạch điện; commune_id không sửa được; cabinet_id VẮNG = GIỮ, null = tháo (CAB-6)",
    ("delete", "/api/v1/assets/feeders/{feederId}"): "Xoá mạch điện; còn cột đang đấu vào thì 409 ASSET_IN_USE",
    ("put", "/api/v1/assets/poles/{poleId}"): "Thay thế TOÀN PHẦN một cột; THIẾU feeder_id là XOÁ mạch của cột. Khoá segment_id BẮT BUỘC (thiếu = 400); null = tháo cột khỏi tuyến [POLE-SEGMENT-NULL]. Từ COMMUNE-BOUNDARY-GUARD chỉ kiểm ranh giới khi X hoặc Y thật sự đổi: gửi lại toạ độ cũ của cột đang lệch vẫn sửa được field khác; đổi tới điểm ngoài → 400 như POST",
    ("delete", "/api/v1/assets/poles/{poleId}"): "Xoá cột; khoá ngoại quyết định (409 ASSET_IN_USE)",
    ("put", "/api/v1/assets/poles/{poleId}/feeder"): "Gán hoặc xoá mạch điện của cột (feeder_id null = không mạch)",
    ("get", "/api/v1/sync/bundle"): "[BE-43] Gói offline đầy đủ cho các tuyến (segment_id lặp, ≤ 20; vắng = tuyến của phiếu mở của tôi): tuyến, cột (+note), sự cố mở, phiếu mở của tôi. Gói mặc định (vắng segment_id) còn kèm cột CHƯA TUYẾN (segment_id null) mà phiếu mở của tôi giữ sự cố, cùng sự cố và phiếu đó; segment_ids không bao giờ chứa null; gói nêu tuyến thì chỉ đúng các tuyến ấy [POLE-SEGMENT-NULL D-4]. Không có since AM-B: gói mặc định thêm maintenance assigned/in_progress và maintenance_assets (đủ mọi mục tiêu); gói đặt segment_id giữ nguyên phạm vi.",
    ("post", "/api/v1/sync/push"): "[BE-43] Áp hàng chờ offline theo thứ tự: applied[] / conflicts[] (server thắng, kèm trạng thái hiện tại) / rejected[]; khử trùng lặp theo client_op_id. Từ COMMUNE-BOUNDARY-GUARD thao tác ghi vị trí cột ngoài ranh giới xã là 400 nên vào rejected[], không phải conflicts[] (D-4) AM-B: work_order_start/complete thực thi maintenance qua cùng service, UUID mỗi bước, replay không nhân log; không có create/manual-history op.",
    ("put", "/api/v1/assets/poles/{poleId}/note"): "[POLE-NOTE] Kỹ sư hiện trường / Quản lý ghi hoặc xoá ghi chú của cột (≤ 1000 ký tự; null hay rỗng = xoá)",
    ("put", "/api/v1/assets/poles/{poleId}/location"): "[POLE-LOCATION] Kỹ sư hiện trường / Quản lý dời cột tới vị trí thật ({lat, lng}); quá 25 m khỏi tuyến của cột → 409 POLE_OFF_SEGMENT (kiểm trước); điểm còn trên tuyến nhưng ngoài ranh giới xã → 400 VALIDATION_FAILED như POST/PUT cột [COMMUNE-BOUNDARY-GUARD D-3]; mỗi lần dời ghi audit",
    ("get", "/api/v1/notifications"): "[BE-27] Thông báo của chính người gọi, mới nhất trước, kèm số chưa đọc (polling)",
    ("get", "/api/v1/notifications/unread-count"): "[BE-27] Số thông báo chưa đọc — gọi định kỳ 30–60 giây cho huy hiệu chuông",
    ("post", "/api/v1/notifications/{notificationId}/read"): "[BE-27] Đánh dấu một thông báo đã đọc (lặp lại không đổi gì; của người khác → 404)",
    ("post", "/api/v1/notifications/read-all"): "[BE-27] Đánh dấu mọi thông báo chưa đọc của người gọi là đã đọc",
    ("post", "/api/v1/work-orders/{id}/request-cancellation"): "[SELF-SIGNED — CR-1…CR-6] Kỹ sư được giao xin hủy lịch assigned, lý do trim 1…500; chỉ online",
    ("post", "/api/v1/work-orders/{id}/reject-cancellation"): "[SELF-SIGNED — CR-1…CR-6] Quản lý bác yêu cầu pending, lý do trim 1…500; quyết định trên yêu cầu hiện tại",
    ("post", "/api/v1/work-orders/batch"): "[SELF-SIGNED — WO-BATCH-1] Tạo 1–50 phiếu trong MỘT transaction; lỗi ở phần tử nào thì rollback cả lô, lỗi kèm details.index. 201 {count, created_items}; không kiểm quota AM-B: hỗ trợ maintenance; cả mẻ nguyên tử, lỗi giữ details.index, khoá toàn bộ node rồi tủ theo ID ordinal.",
    ("post", "/api/v1/work-orders/auto-dispatch/preview"): "[SELF-SIGNED — WO-AUTODISPATCH-1…3] Đề xuất ca theo task_kinds (vắng = inspection): inspection cho sự cố detected, repair cho confirmed / in_progress (gom theo tuyến hoặc tủ, ≤8 cột), pole_gps_update cho cột chưa có toạ độ (gom theo tuyến, ≤20 cột). Ngày +2 cả 7 ngày, quota 2 ca/ngày/kỹ sư chung mọi loại. Chỉ đọc; gửi batch phải chọn trường theo loại, không gửi nguyên proposal",
    ("get", "/api/v1/work-orders/suggestions"): "[SELF-SIGNED — SS-1…SS-5] Quản lý: tổng hợp 5 nhóm cảnh báo để phân lịch, đếm riêng cột/sự cố; mặc định field, không giới hạn theo tháng",
    ("get", "/api/v1/work-orders/suggestions/items"): "[SELF-SIGNED — SS-1…SS-5] Cảnh báo phân trang: ready / in_work_order / blocked, phiếu hiện có và loại việc gợi ý; GET không tạo phiếu",
    ("get", "/api/v1/survey-schedules/recurring"): "[SELF-SIGNED — SURVEY-SCHED-1] Danh sách lịch khảo sát định kỳ theo tuần (lọc commune_id, phân trang); mỗi dòng có starts_on_week và first_occurrence_date",
    ("post", "/api/v1/survey-schedules/recurring"): "[SELF-SIGNED — SURVEY-SCHED-1] Tạo lịch lặp theo tuần cho một tuyến + thứ (1=T2…7=CN); mốc chốt 17:00 Thứ Năm quyết định starts_on_week; 201 kèm first_occurrence_date",
    ("patch", "/api/v1/survey-schedules/recurring/{id}"): "[SELF-SIGNED — SURVEY-SCHED-1] Đổi is_active, assigned_to hoặc note; áp dụng từ kỳ đang mở. Nếu job chưa sinh các ca đã chốt, phát hành ca từ lịch cũ trước khi lưu",
    ("delete", "/api/v1/survey-schedules/recurring/{id}"): "[SELF-SIGNED — SURVEY-SCHED-1] Phát hành các ca đã chốt còn chờ, rồi xoá lịch và biên nhận. Giữ phiếu đã sinh. 204",
    # POLE-PHOTO-AI, PP-1…PP-10 — Mỹ SELF-SIGNED 15/10/2026, nền tạm; WP5/WP6 chưa báo.
    ("post", "/api/v1/work-orders/{id}/pole-photos"): "[TẠM — POLE-PHOTO] Người được giao tải JPEG một cột: AI on/off/inconclusive; 201 mới / 200 replay. Chỉ đổi trạng thái khi Quản lý xác nhận",
    ("get", "/api/v1/work-orders/{id}/pole-photos"): "[TẠM — POLE-PHOTO] Ảnh đã lưu theo phiếu, lọc pole_id, phân trang; không suy luận lại",
    ("get", "/api/v1/work-orders/{id}/pole-photos/{photo_id}"): "[TẠM — POLE-PHOTO] Kết quả AI và quyết định đã lưu; quyền qua phiếu và xã của ảnh. lux_id / lux_value / lux_measured_at: số đo gắn bằng photo_id (LUX-PHOTO), null khi chưa có",
    ("delete", "/api/v1/work-orders/{id}/pole-photos/{photo_id}"): "[TẠM — POLE-PHOTO-WITHDRAW PP-16…PP-19] Người được giao hủy mềm ảnh/clip chưa quyết, phiếu in_progress; 204 idempotent kể cả retry sau done. Giữ bytes/audit; ảnh đã hủy không còn đọc/duyệt được, replay upload trả 409 POLE_PHOTO_WITHDRAWN (details.photo_id), cần client_op_id mới",
    ("get", "/api/v1/work-orders/{id}/pole-photos/{photo_id}/thumbnail"): "[TẠM — POLE-PHOTO] JPEG thumbnail bỏ metadata, proxy có kiểm quyền, no-store",
    ("get", "/api/v1/work-orders/{id}/pole-photos/{photo_id}/original"): "[TẠM — POLE-PHOTO] JPEG gốc nguyên byte, proxy có kiểm quyền, no-store",
    ("get", "/api/v1/work-orders/{id}/pole-photos/{photo_id}/video"): "[TẠM — POLE-VIDEO PV-c1] Clip MP4 của ảnh cột, proxy có kiểm quyền, no-store; hỗ trợ Range (206, 416 kèm Content-Range). Quản lý mở clip chưa quyết được ghi nhận một lần (audit viewed)",
    ("put", "/api/v1/work-orders/{id}/pole-videos/{client_op_id}"): "[TẠM — POLE-VIDEO PV-c2] Người được giao tải MP4 một đèn (thân thô, stream; metadata ở query, SHA-256 ở header): giữ clip, lấy mẫu frame, AI chấm từng frame, gộp nhãn; kết quả là MỘT ảnh cột (frame đại diện) mang khối video. 201 mới / 200 replay theo client_op_id",
    ("patch", "/api/v1/work-orders/{id}/pole-photos/{photo_id}/review"): "[TẠM — PHOTO-REVIEW PP-11…PP-15] Người được giao sửa nhãn on/off trước quyết định, phiếu in_progress; khác AI phải có note; không công bố",
    ("post", "/api/v1/work-orders/{id}/pole-photos/{photo_id}/decision"): "[TẠM — POLE-PHOTO] Quản lý xác nhận/bác một lần, công bố nhãn review mới nhất sau khóa (không If-Match): off→out, on không bác dim; ảnh cũ không ghi đè; không ghi luminance_history. Ảnh có clip: xác nhận (on lẫn off) chỉ sau khi CHÍNH Quản lý đó đã mở clip — chưa thì 409 POLE_VIDEO_NOT_VIEWED (PV-10); bác không cần xem",
    # AI-1 — model YOLO ON / OFF (PR #118 làm lại sau review), SELF-SIGNED.
    ("post", "/api/v1/ai/detect"): "[TẠM — AI-1] Gate ngày/đêm cho API thử tay: union day/unknown/night có confidence_percent và daynight_model_version; chỉ night kèm YOLO; không ghi DB",
    # LIGHT-CTRL 2b — kênh thiết bị (poll HTTPS), drift LC-1…LC-11 (SELF-SIGNED, nền tạm tới FW); route /lighting/* bỏ ở LC-13.
    ("get", "/api/v1/device/commands"): "[TẠM — LIGHT-CTRL] [Thiết bị] Lệnh đang mở của chính thiết bị, mới nhất mỗi rơ-le; giao lại tới khi ACK",
    ("post", "/api/v1/device/commands/{commandId}/ack"): "[TẠM — LIGHT-CTRL] [Thiết bị] Báo kết quả SAU khi thực thi; lệnh đã đóng → 409 COMMAND_CLOSED nhưng vẫn lưu",
    # LIGHT-CTRL 2a — đăng ký thiết bị IoT + rơ-le + bí mật, drift LC-1…LC-10 (SELF-SIGNED, nền tạm tới FW).
    ("get", "/api/v1/assets/iot-nodes"): "[TẠM — LIGHT-CTRL] Danh sách thiết bị IoT kèm rơ-le đang nối; không bao giờ trả bí mật",
    ("get", "/api/v1/assets/iot-nodes/{nodeId}"): "[TẠM — LIGHT-CTRL] Một thiết bị IoT; ngoài phạm vi xã → 404",
    ("post", "/api/v1/assets/iot-nodes"): "[TẠM — LIGHT-CTRL] Đăng ký thiết bị vào một trụ (nhiều thiết bị / trụ, CAB-MN-1); xã lấy từ trụ; data_source chỉ calibration_rig | simulated",
    ("put", "/api/v1/assets/iot-nodes/{nodeId}"): "[TẠM — LIGHT-CTRL] Thay thế data_source + supports_remote_control; trụ và xã không sửa được",
    ("delete", "/api/v1/assets/iot-nodes/{nodeId}"): "[TẠM — LIGHT-CTRL] Xoá thiết bị; còn rơ-le nối thì 409 ASSET_IN_USE AM-B: ASSET_IN_USE khi còn mục tiêu bảo trì chưa release, kể cả done/return.",
    ("put", "/api/v1/assets/iot-nodes/{nodeId}/relays/{relayNo}"): "[TẠM — LIGHT-CTRL] Nối rơ-le với một mạch CÙNG trụ (409 FEEDER_NOT_IN_CABINET) hoặc tháo (feeder_id null); khoá feeder_id bắt buộc",
    ("post", "/api/v1/assets/iot-nodes/{nodeId}/credential"): "[TẠM — LIGHT-CTRL] Cấp / xoay bí mật thiết bị — trả ĐÚNG MỘT LẦN; bí mật cũ hết hiệu lực ngay",
    # CABINET — trụ / tủ điện tổng, drift CAB-1…CAB-8 + CAB-MN-1…CAB-MN-5 (SELF-SIGNED, nền tạm tới FW).
    ("get", "/api/v1/assets/cabinets"): "[TẠM — CABINET] Danh sách trụ điện tổng — location, feeder_ids[], iot_node_ids[]; iot_node_id | null giữ tương thích (CAB-MN-2)",
    ("put", "/api/v1/assets/poles/{poleId}/retirement"): "[TẠM — POLE-RETIRE] Ngừng sử dụng cột, giữ lịch sử; sự cố mở/phiếu chưa kết thúc/báo cáo công dân pending → 409 POLE_IN_USE; 204 idempotent, không khôi phục (drift PR-1…PR-7)",
    ("put", "/api/v1/assets/cabinets/{cabinetId}/retirement"): "[TẠM — CABINET-RETIRE] Ngừng sử dụng tủ; còn mạch, thiết bị hoặc phiếu bảo dưỡng chưa nhả → 409 CABINET_IN_USE; lặp lại không đổi; 204 (drift CR-1/CR-2)",
    ("delete", "/api/v1/assets/cabinets/{cabinetId}/retirement"): "[TẠM — CABINET-RETIRE] Khôi phục tủ đã ngừng; 204, lặp lại không đổi; mã đã có tủ khác dùng → 409 EXTERNAL_REF_TAKEN (drift CR-1/CR-7)",
    ("get", "/api/v1/assets/cabinets/{cabinetId}"): "[TẠM — CABINET] Một trụ + geom_wkt + created_at; ngoài phạm vi xã → 404",
    ("post", "/api/v1/assets/cabinets"): "[TẠM — CABINET] Tạo trụ điện tổng; geom_wkt POINT bắt buộc; 201 + Location, không body. Điểm phải nằm trong ranh giới xã (trên biên tính là trong); ngoài → 400 OUTSIDE_COMMUNE_BOUNDARY, xã chưa có ranh giới → COMMUNE_BOUNDARY_MISSING [COMMUNE-BOUNDARY-GUARD D-1/D-2]",
    ("put", "/api/v1/assets/cabinets/{cabinetId}"): "[TẠM — CABINET] Thay thế TOÀN PHẦN một trụ; commune_id không sửa được. Từ COMMUNE-BOUNDARY-GUARD chỉ kiểm ranh giới khi X hoặc Y thật sự đổi; gửi lại toạ độ cũ vẫn sửa được field khác",
    ("delete", "/api/v1/assets/cabinets/{cabinetId}"): "[TẠM — CABINET] Xoá trụ; còn mạch hay thiết bị trỏ vào thì 409 ASSET_IN_USE",
    ("get", "/api/v1/map/cabinets/{cabinetId}/topology"): "[TẠM — TOPO-INFER] Sơ đồ nhánh của một trụ: FeatureCollection các cạnh LineString trụ → cột → cột theo thứ tự dọc đường; feeder_source hiện ở tooltip của cạnh (TI-7). Sơ đồ logic, không phải tuyến cáp; cột chưa tuyến → 409 POLE_SEGMENT_REQUIRED (operation=cabinet_topology, pole_ids tối đa 100, pole_count)",
    ("get", "/api/v1/map/communes"): "[TẠM — COMMUNE-BOUNDARY] Ranh giới các xã trong phạm vi người gọi: FeatureCollection MultiPolygon, properties {commune_id, name}; không bbox; xã chưa có ranh giới bị bỏ qua",
    ("get", "/api/v1/map/cabinets"): "[TẠM — CABINET] Bản đồ trụ điện tổng theo bbox, kể cả trụ không có IoT; feeder_ids[], iot_node_ids[] tính lúc đọc; iot_node_id | null giữ tương thích (CAB-MN-2)",
    # BE-14 — endpoint bản đồ, đặc tả đầy đủ ở Contract mục 5.1–5.2.
    ("get", "/api/v1/map/poles"): "Bản đồ cột theo bbox; FeatureCollection, properties phẳng; quá 2000 cột → 413 BBOX_TOO_LARGE",
    ("get", "/api/v1/map/poles/{pole_id}"): "[TẠM — BE-20, RFW-1] Chi tiết cột gồm bóng đang dùng và thông tin tem, trạng thái, baseline theo chiều, 30 điểm lịch sử, sự cố mở và frame gần đây; ngoài phạm vi xã → 404",
    ("get", "/api/v1/map/segments"): "Bản đồ tuyến theo bbox; FeatureCollection của LineString; controller_node_ids[] tính lúc đọc (I-7b)",
    # BE-14b — thiết bị ở tủ điện tổng, drift "BE-14 / IoT".
    ("get", "/api/v1/map/iot-nodes"): "[TẠM — BE-14 / IoT] Thiết bị IoT theo bbox, toạ độ = toạ độ trụ nó gắn (CAB-3); không battery_pct, segment_ids/feeder_ids tính lúc đọc",
    # BE-40 — §5.4; lọc CSV, sort, commune_id và mặc định ẩn calibration_rig là drift F-1…F-6.
    ("get", "/api/v1/faults"): "Danh sách sự cố — phân trang JSON, KHÔNG GeoJSON; mặc định -severity rồi cũ trước (P-3)",
    ("post", "/api/v1/faults"): "[TẠM — BE-41] Kỹ sư hiện trường báo sự cố tại chỗ: detected, field_report; cột cho xã/tuyến/data_source; client_op_id gửi lại → 200 cùng sự cố",
    ("post", "/api/v1/faults/{id}/photos"): "[TẠM — BE-41, EV-2] Người báo gắn ảnh observation khi sự cố còn mở; JPEG theo magic bytes; client_op_id cho lần gửi lại",
    ("get", "/api/v1/faults/{id}/photos"): "[TẠM — BE-41] Ảnh của sự cố theo thời điểm chụp, kèm đường dẫn ảnh qua API",
    ("get", "/api/v1/faults/{id}"): "[N-6] Một sự cố, đúng hình dạng item của GET /faults; ngoài phạm vi xã = không tồn tại = 404",
    ("get", "/api/v1/iot/inspection-reports"): "Danh sách báo cáo kiểm tra lỗi mạch và IoT đo sai",
    ("get", "/api/v1/iot/inspection-reports/{id}"): "Chi tiết báo cáo kiểm tra IoT",
    ("post", "/api/v1/iot/inspection-reports/{id}/report-to-admin"): "Manager chuyển kết luận IoT đo sai đã duyệt cho Admin",
    ("post", "/api/v1/iot/inspection-reports/{id}/complete"): "Admin hoàn thành kiểm tra IoT đo sai",
    ("post", "/api/v1/faults/{id}/complete-admin-report"): "Admin hoàn thành kiểm tra và thông báo cho Manager, giữ trạng thái rejected của sự cố cũ do IoT tự đóng",
    ("post", "/api/v1/faults/{id}/report-to-admin"): "Manager báo sự cố phần cứng IoT cho Admin một lần, kể cả sự cố đã tự phục hồi đủ điều kiện",
    ("patch", "/api/v1/faults/{id}"): "[TẠM — BE-19] Quản lý duyệt: detected → confirmed|rejected, phân loại lại lamp_out↔lamp_dim, severity, review_note",
    # BE-13 topology — ⚠️ PROVISIONAL, ngoài Contract, drift 46.
    ("get", "/api/v1/assets/feeders/{feederId}/poles"): "[TẠM — drift 46] Cột trên một mạch điện; đầu vào CV-15. Mạch ngoài phạm vi xã → 404",
    ("get", "/api/v1/assets/segments/{segmentId}/poles"): "[TẠM — drift 46] Cột trên một tuyến; có thể gồm cột của xã khác (inter_commune)",
    ("get", "/api/v1/assets/feeders/poles"): "[TẠM — drift 46] Cột CHƯA có mạch; bắt buộc unassigned=true; chỉ listing này trả power_source",
    ("put", "/api/v1/assets/fixtures/{fixtureId}"): "Sửa bộ đèn đang dùng khi nhập sai (FIXTURE-EDIT); thay thật = ngừng dùng + gắn mới",
    ("put", "/api/v1/assets/fixtures/{fixtureId}/removal"): "Ngừng dùng bóng bằng removed_date; không có DELETE",
    ("get", "/api/v1/auth/me"): "Người đang đăng nhập, đọc từ DB nên role và commune_ids luôn tươi",
    ("post", "/api/v1/auth/login"): "Đăng nhập mobile; trả đúng bốn trường",
    # BE-33a — Contract v1.8 §4.8 / §4.9, SELF-SIGNED tới FW.
    ("post", "/api/v1/auth/password/set"): "[BE-33a] Đặt mật khẩu bằng link mời / đặt lại trong email; dùng một lần, kết thúc mọi phiên cũ",
    ("post", "/api/v1/auth/password/change"): "[ACCT-PASSWORD-CHANGE] Người đăng nhập đổi mật khẩu của chính mình, yêu cầu mật khẩu cũ đúng",
    ("post", "/api/v1/auth/password/forgot"): "[BE-33a] Gửi link đặt lại mật khẩu; LUÔN 202 cùng một body; giới hạn 5 lần / 15 phút / địa chỉ",
    ("post", "/api/v1/admin/users"): "[BE-33a] Quản trị tạo tài khoản không mật khẩu và gửi email mời (72 giờ)",
    ("get", "/api/v1/admin/users"): "[BE-33a] Danh sách tài khoản; lọc role, status (invited/active/locked)",
    ("get", "/api/v1/admin/users/{id}"): "[BE-33a] Chi tiết một tài khoản",
    ("patch", "/api/v1/admin/users/{id}"): "[BE-33a] Sửa hồ sơ, vai trò, xã; email dùng API riêng; username không đổi",
    ("patch", "/api/v1/admin/users/{id}/email"): "[ACCT-EMAIL] Admin đổi email và gửi thông báo đến email mới; giữ mật khẩu cũ",
    ("post", "/api/v1/admin/users/{id}/lock"): "[BE-33a] Khoá và thu hồi mọi phiên; không tự khoá, không khoá Quản trị cuối",
    ("post", "/api/v1/admin/users/{id}/unlock"): "[BE-33a] Mở khoá",
    ("post", "/api/v1/admin/users/{id}/invite"): "[BE-33a] Gửi lại email mời; link cũ hết hiệu lực",
    ("get", "/api/v1/admin/communes"): "[COMMUNE-BBOX] Quản trị: danh sách xã kèm khung bản đồ (bbox) và tâm",
    ("post", "/api/v1/admin/communes"): "[COMMUNE-DUPLICATE] Quản trị tạo xã cùng bbox và boundary tuỳ chọn trong một lần ghi; tên hoặc hình ranh giới trùng trả 409 kèm mã và tên xã đang dùng",
    ("get", "/api/v1/admin/communes/{id}"): "[COMMUNE-BBOX] Chi tiết một xã",
    ("put", "/api/v1/admin/communes/{id}"): "[COMMUNE-DUPLICATE] Thay tên và bbox bắt buộc; boundary tuỳ chọn, gửi null để xoá. Tên hoặc hình ranh giới trùng trả 409 kèm mã và tên xã đang dùng",
    ("put", "/api/v1/admin/communes/{id}/status"): "[COMMUNE-INACTIVE] Quản trị bật/tắt địa bàn bằng is_active. Kỹ sư được gán địa bàn đã ngừng hoạt động nhận 403 COMMUNE_INACTIVE khi đăng nhập hoặc làm mới phiên",
    ("put", "/api/v1/admin/communes/{id}/boundary"): "[COMMUNE-BOUNDARY] Đặt ranh giới xã (GeoJSON Polygon | MultiPolygon, EPSG:4326); khoá bắt buộc, null = xoá. Hình đã thuộc xã khác trả 409 COMMUNE_BOUNDARY_TAKEN; ghi ranh giới chờ import / dời cột đang giữ FOR SHARE trên hàng xã",
    ("get", "/api/v1/admin/system/status"): "[BE-35] Quản trị: job nền, xử lý sweep, đĩa trống, database và dung lượng theo bucket",
    ("get", "/api/v1/admin/settings"): "[BE-33] Quản trị: cấu hình hệ thống — giá trị, mặc định, miền nhận",
    ("put", "/api/v1/admin/settings/{key}"): "[BE-33] Quản trị đổi một cấu hình; có hiệu lực ngay, lưu lịch sử kèm note",
    ("get", "/api/v1/admin/artifact-versions"): "[BE-34] Quản trị: registry phiên bản (model, thuật toán, firmware), mới nhất trước",
    ("post", "/api/v1/admin/artifact-versions"): "[BE-34] Quản trị đăng ký trước một firmware (node / module đo sáng), kèm hash nếu có",
    ("get", "/api/v1/admin/artifact-versions/{id}/usage"): "[BE-34] Kết quả nào do phiên bản này sinh ra: đếm theo loại, theo data_source",
    ("post", "/api/v1/auth/refresh"): "Xoay vòng refresh token (mobile)",
    ("post", "/api/v1/auth/logout"): "Thu hồi refresh token (mobile); luôn 204",
    ("post", "/api/v1/lux-readings"): "Ghi số đo lux; trùng client_op_id trả 200 kèm bản ghi cũ. photo_id tuỳ chọn (LUX-PHOTO): ảnh/clip còn hiệu lực của cùng cột, mỗi ảnh tối đa một số đo — không thấy 404 POLE_PHOTO_NOT_FOUND, khác cột 400 PHOTO_POLE_MISMATCH, đã gắn 409 PHOTO_LUX_ALREADY_LINKED",
    ("get", "/api/v1/lux-readings"): "Kéo số đo lux hàng loạt kèm nearest_luminance (hiện luôn null)",
    ("get", "/api/v1/lux-readings/poles/{poleId}"): "Chuỗi số đo của một cột, sắp theo measured_at, có phân trang",
    ("post", "/api/v1/auth/web/login"): "Đăng nhập web; refresh token vào cookie",
    ("patch", "/api/v1/auth/me"): "[ACCT-6] Sửa hồ sơ của chính mình (chỉ full_name; trả cùng thân với GET /auth/me)",
    ("post", "/api/v1/auth/me/avatar"): "[ACCT-5] Tải ảnh đại diện của chính mình (multipart, field file; chỉ JPEG, tối đa 1 MiB, làm sạch EXIF, cạnh dài 512 px)",
    ("get", "/api/v1/auth/me/avatar"): "[ACCT-5] Ảnh đại diện của chính mình (thumbnail JPEG, cần Bearer; 404 AVATAR_NOT_FOUND khi chưa có)",
    ("delete", "/api/v1/auth/me/avatar"): "[ACCT-5] Gỡ ảnh đại diện (chỉ gỡ liên kết, chưa xoá byte trong kho)",
    ("get", "/api/v1/admin/users/{id}/avatar"): "[ACCT-5] Quản trị xem ảnh đại diện của một tài khoản",
    ("post", "/api/v1/auth/google"): "[ACCT-4] Đăng nhập mobile bằng Google ID token; chỉ vào tài khoản đã có, khớp theo email đã xác minh",
    ("post", "/api/v1/auth/web/google"): "[ACCT-4] Đăng nhập web bằng Google ID token; refresh token vào cookie; không tự tạo tài khoản",
    ("post", "/api/v1/auth/web/refresh"): "Xoay vòng refresh token từ cookie; không body",
    ("post", "/api/v1/auth/web/logout"): "Thu hồi token trong cookie, luôn xoá cookie, luôn 204",
}
# BE-23 provisional operations, exported from controllers (WO-1…WO-11).
for method, suffix, summary in [
    ("get", "", "Danh sách việc trong phạm vi xã và người được giao; asset_targets theo thứ tự, [] cho loại khác (AM-B)"),
    ("get", "/{id}", "Chi tiết việc và các hành động được phép; asset_targets và maintenance_ids lần done đầu (AM-B)"),
    ("get", "/assignees", "Kỹ sư hiện trường đủ điều kiện trong xã"),
    ("post", "/{id}/evidence", "[BE-24] Kỹ sư được giao tải ảnh khi phiếu đang làm: before/after (sửa chữa), observation (kiểm tra, khảo sát, cập nhật GPS cột, bảo trì); maintenance: ảnh tuỳ chọn, mỗi ảnh bắt buộc asset_kind và asset_id thuộc asset_targets; cấm pole_id (AM-B6a/b); JPEG theo magic bytes; pole_id tuỳ chọn ở loại phiếu khác, cột thuộc phiếu và cùng xã; client_op_id so cả cột và cặp tài sản khi gửi lại"),
    ("get", "/{id}/evidence", "[BE-24 / EV-4] Ảnh của phiếu theo thời điểm chụp, kèm pole_id, asset_kind, asset_id nullable và đường dẫn qua API; pole_id? / asset_id? lọc trước count/phân trang, không khớp trả trang rỗng"),
    ("get", "/{id}/poles", "[WO-12] Cột trên đoạn được giao + trạng thái đèn lần khảo sát đã duyệt gần nhất, theo thứ tự dọc đường — biết TRƯỚC khi đi. Maintenance trả items=[]; xem /assets cho tủ/node (AM-B). v1.25: external_ref (duy nhất theo commune_id + external_ref, không toàn hệ thống), segment_external_ref, segment_name; hai khoá tuyến null khi tuyến ngoài phạm vi xã"),
    ("get", "/agenda", "[BE-25] Việc đêm nay của một kỹ sư, gom theo tuyến, tuyến gần nhất trước khi có near=lat,lng; maintenance gom theo xã không tuyến, asset_targets có thứ tự và location của mục tiêu đầu (nullable, AM-B); kỹ sư xem của mình, vai trò khác phải truyền assigned_to"),
    ("post", "", "Tạo inspection/repair/survey/pole_gps_update/maintenance; maintenance: 1..200 asset_targets tủ/node, không cột/bóng, một xã, Manager tạo/assign; task_kind bắt buộc. survey: commune_id làm xã neo + segment_ids có thứ tự (BE-15); pole_gps_update: segment_id + pole_ids (PG-2); repair cho sự cố sinh từ QR cần kiểm tra đã nghiệm thu có fault_present, thiếu → 409 INSPECTION_REQUIRED (WSR-2)"),
    ("post", "/{id}/attachments", "[PG-6] Quản lý đính kèm một PDF (tem QR) vào lệnh pole_gps_update còn sửa được; PDF theo magic bytes, ≤ 20 MiB, tối đa 10 file"),
    ("get", "/{id}/attachments/{attachmentId}", "[PG-7] Tải PDF qua API, thấy được khi thấy được lệnh"),
    ("delete", "/{id}/attachments/{attachmentId}", "[PG-8] Gỡ mềm một PDF khi lệnh còn sửa được"),
    ("patch", "/{id}", "Sửa title, due_date, scheduled_date; thiếu giữ nguyên, null xoá ngày"),
    ("put", "/{id}/assignee", "Giao, giao lại hoặc gỡ người được giao"),
    ("post", "/{id}/start", "Người được giao bắt đầu việc"),
    ("post", "/{id}/complete", "Người được giao nộp báo cáo và kết quả kiểm tra; maintenance ghi log cho mọi mục tiêu ở done đầu, cùng save/transaction + một audit, report_note 10..2000; return/recomplete chỉ sửa báo cáo (AM-B); pole_gps_update: pole_locations (PG-10; accuracy_m tuỳ chọn, PG-14; captured_at trước ngày tạo phiếu được nhận và gắn cờ captured_before_order, PG-25), chưa vào GIS"),
    ("post", "/{id}/verify", "Quản lý nghiệm thu và giải phóng liên kết fault / maintenance asset_targets (AM-B); survey: còn ảnh/clip chưa hủy, chưa quyết → 409 POLE_PHOTOS_UNDECIDED (details.photo_ids, SVP-1); pole_gps_update: ghi pole_locations vào pole.geom, tất cả hoặc không (PG-12); vị trí ngoài hành lang → 409 POLE_OFF_SEGMENT trước, ngoài ranh giới xã → 400 VALIDATION_FAILED [COMMUNE-BOUNDARY-GUARD D-3]"),
    ("post", "/{id}/return", "Quản lý trả việc để làm tiếp; maintenance giữ log done đầu và giữ mục tiêu chưa release (AM-B)"),
    ("post", "/{id}/cancel", "Quản lý huỷ và giải phóng liên kết fault / maintenance asset_targets, giữ lịch sử done đầu nếu có (AM-B)"),
    ("post", "/{id}/follow-up", "[FR-2, WSC] Quản lý tạo bước tiếp từ phiếu đã nghiệm thu, chung case_id: maintenance là case đơn lẻ không có follow-up (409 AM-B); kiểm tra → sửa chữa mang sự cố fault_present; khảo sát → kiểm tra hoặc sửa chữa mang sự cố mở khớp kết quả out/dim đã duyệt trong xã neo; sửa chữa yêu cầu nghiệm thu kiểm tra nếu sự cố sinh từ QR"),
]:
    SUMMARY[(method, "/api/v1/work-orders" + suffix)] = "[TẠM — WO-1…WO-12] " + summary

# BE-15 P2a provisional operations, exported from SweepsController (SELF-SIGNED, temporary until FW).
for method, suffix, summary in [
    ("post", "", "Tạo phiên khảo sát cho phiếu survey đang làm; idempotent theo client_op_id (201 mới, 200 lặp lại)"),
    ("get", "", "Danh sách phiên; lọc work_order_id, segment_id, processing_status, data_source"),
    ("get", "/{id}", "Chi tiết phiên kèm clip và file thô đã nhận; latest_run (BE-17) — lần xử lý xong gần nhất, mã lỗi nếu hỏng"),
    ("put", "/{id}/clips/{clipNo}", "Tải một clip MP4 (stream, tối đa 300 MiB, X-Content-SHA256 bắt buộc)"),
    ("put", "/{id}/raw/{kind}", "Tải file thô gps_track | lux_log (JSONL) hoặc capture_config (JSON); kiểm toàn file trước khi ghi"),
    ("post", "/{id}/submit", "Nộp phiên khi đủ clip + 3 file thô và manifest khớp hash; 202 vào hàng chờ xử lý"),
]:
    SUMMARY[(method, "/api/v1/sweeps" + suffix)] = "[TẠM — BE-15 P2a] " + summary

# BE-15 P2c provisional review operations (SELF-SIGNED, temporary until FW).
for method, path, summary in [
    ("get", "/api/v1/sweeps/{id}/results", "Kết quả từng lượt quét theo cột của run (mặc định run thành công mới nhất), kèm published_as xem trước"),
    ("post", "/api/v1/sweeps/{id}/review", "Quản lý chấp nhận (công bố trạng thái cột, chuỗi độ sáng, baseline, sự cố CV) hoặc trả lại; idempotent theo client_op_id"),
    ("get", "/api/v1/frames/{frame_id}/thumbnail", "Thumbnail JPEG của khung hình khảo sát — proxy qua API, không presigned; 503 khi object thiếu"),
]:
    SUMMARY[(method, path)] = "[TẠM — BE-15 P2c] " + summary

# BE-17 provisional coverage (SELF-SIGNED, temporary until FW).
SUMMARY[("get", "/api/v1/sweeps/{id}/coverage")] = (
    "[TẠM — BE-17] Độ phủ của run theo từng tuyến: lượt đi qua, khoảng chưa đi qua (mét dọc tuyến + LineString 4326), cột chưa quan sát")

for suffix, summary in [("thumbnail", "Thumbnail JPEG của ảnh phiếu — proxy qua API; quyền theo phiếu cha"),
                        ("original", "Ảnh gốc nguyên byte của phiếu — proxy qua API; quyền theo phiếu cha")]:
    SUMMARY[("get", "/api/v1/evidence/{evidence_id}/" + suffix)] = "[TẠM — BE-24] " + summary

SUMMARY[("get", "/api/v1/statistics/citizen-feedback")] = (
    "[TẠM — STAT-CITIZEN ST-13] Hạng mục CitizenReport theo trạng thái và night_of; data_source luôn nhóm đầu, cột chưa tuyến vẫn đếm, resolution_rate gồm rejected; format=csv")
SUMMARY[("post", "/api/v1/statistics/report-email")] = (
    "[DASHBOARD-REPORT-PDF] Quản lý gửi PDF dashboard cho cấp trên cùng xã hoặc cho chính mình")
SUMMARY[("get", "/api/v1/statistics/report-email/{dispatchId}")] = (
    "[TẠM — REPORT-SCHEDULE] Một lượt gửi báo cáo đã tới ai: sent / pending / failed")
SUMMARY[("get", "/api/v1/statistics/report-schedule")] = (
    "[TẠM — REPORT-SCHEDULE] Lịch gửi báo cáo định kỳ của xã, người nhận, 6 lượt gửi gần nhất")
SUMMARY[("put", "/api/v1/statistics/report-schedule")] = (
    "[TẠM — REPORT-SCHEDULE] Bật hoặc tắt báo cáo hằng tuần (07:00 thứ Hai) và hằng tháng (07:00 ngày 1)")
SUMMARY[("get", "/api/v1/statistics/citizen-screening")] = (
    "[TẠM — STAT-CITIZEN-CV ST-14] CV ON/OFF sàng lọc báo cáo QR: kết luận CV từng báo cáo, nghi báo nhầm, mức khớp với Quản lý, theo đêm, cột bị báo nhiều, kết quả sự cố của báo cáo đã nhận (ST-15), trạng thái từng cột (ST-16); mỗi data_source một khối; chỉ JSON")
SUMMARY[("get", "/api/v1/statistics/fixture-status")] = (
    "[TẠM — BE-28] Số cột theo fixture_status, mỗi nhóm một dòng; data_source luôn là một chiều nhóm, never_surveyed là tập con của unknown")
SUMMARY[("get", "/api/v1/statistics/work-orders")] = (
    "[TẠM — STAT-WO ST-12] Đếm phiếu theo wo_status và task_kind; lọc scheduled_date không cửa sổ mặc định, tuyến gồm target survey; nhóm maintenance sau pole_gps_update, lọc tuyến loại maintenance không tuyến (AM-B); format=csv")
SUMMARY[("get", "/api/v1/statistics/repair-timeliness")] = (
    "[TẠM — BE-28] Phiếu sửa chữa xong trong các đêm from..to: đúng hạn / trễ / không hạn, on_time_rate; open_overdue tính tại cuối đêm to (RP-5)")
SUMMARY[("get", "/api/v1/statistics/faults")] = (
    "[TẠM — REPORT-PERIOD] Sự cố phát hiện / xử lý xong trong kỳ và còn mở tại cuối kỳ, theo fault_type và data_source; format=csv")
SUMMARY[("get", "/api/v1/statistics/overdue-repairs")] = (
    "[TẠM — REPORT-PERIOD] Danh sách phiếu sửa chữa quá hạn tại cuối đêm to, khớp open_overdue; format=csv")
SUMMARY[("get", "/api/v1/statistics/iot-alerts")] = (
    "[TẠM — REPORT-PERIOD] Đợt cảnh báo IoT trong kỳ theo anomaly_code, kèm số node và mốc recorded_since; format=csv")
SUMMARY[("post", "/api/v1/qr-codes")] = (
    "[TẠM — CITIZEN-QR] Cấp mã QR cho cột (thu hồi mã đang dùng nếu có); url là trang công khai web vẽ thành ảnh QR")
SUMMARY[("post", "/api/v1/qr-codes/{qrId}/revoke")] = "[TẠM — CITIZEN-QR] Thu hồi mã QR; mã đã thu hồi không dùng lại được (409)"
SUMMARY[("get", "/api/v1/qr-codes")] = "[TẠM — CITIZEN-QR] Danh sách mã QR trong xã của người gọi; lọc pole_id, active, commune_id"
SUMMARY[("post", "/api/v1/public/qr/lookup")] = (
    "[TẠM — CITIZEN-QR] (ẩn danh) Mã QR trỏ tới đâu: tên tuyến + tên xã + external_ref + note của cột (công khai); mã sai / không tồn tại / đã thu hồi cùng một 404")
SUMMARY[("post", "/api/v1/public/reports")] = (
    "[TẠM — CITIZEN-QR, CPG-1] (ẩn danh) Gửi phản ánh về cột của mã với 0–3 ảnh JPEG và metadata lúc chụp tùy chọn; vào hàng chờ Quản lý duyệt")
SUMMARY[("get", "/api/v1/citizen-reports")] = (
    "[TẠM — CITIZEN-QR] Hàng chờ báo cáo của công dân, lượt gửi mới nhất trước; status (CSV, vắng = pending), pole_id, commune_id")
SUMMARY[("get", "/api/v1/citizen-reports/{reportId}")] = (
    "[TẠM — CITIZEN-QR, CPG-3…4] Một báo cáo: cột, sự cố mở, mọi lượt gửi và ngưỡng ảnh; khoảng cách, giờ chụp và AI theo ảnh chỉ cho người mở được ảnh")
SUMMARY[("get", "/api/v1/citizen-reports/{reportId}/photos/{photoId}/thumbnail")] = "[TẠM — CITIZEN-QR] Thumbnail ảnh của báo cáo (JPEG, chỉ Quản lý)"
SUMMARY[("get", "/api/v1/citizen-reports/{reportId}/photos/{photoId}/original")] = (
    "[TẠM — CITIZEN-QR] Ảnh của báo cáo (JPEG đã bỏ EXIF/GPS lúc nhận, chỉ Quản lý)")
SUMMARY[("post", "/api/v1/citizen-reports/{reportId}/accept")] = (
    "[TẠM — CITIZEN-QR, CAD-1] Thành sự cố field_report mới ở detected; cần nghiệm thu kiểm tra với fault_present trước khi sửa chữa; loại phải khớp loại dân báo; 409 nếu cột đã có sự cố mở cùng loại")
SUMMARY[("post", "/api/v1/citizen-reports/{reportId}/merge")] = "[TẠM — CITIZEN-QR] Gắn vào sự cố đang mở của cùng cột; sự cố không đổi"
SUMMARY[("post", "/api/v1/citizen-reports/{reportId}/reject")] = "[TẠM — CITIZEN-QR] Bác bỏ, bắt buộc lý do"
SUMMARY[("get", "/api/v1/statistics/asset-warranty")] = (
    "Bảo hành gộp bộ đèn đang dùng, tủ điện và node IoT; counts tách nguồn. "
    "Bộ đèn có hạn bảo hành bằng ngày lắp dùng nhóm no_warranty trong counts, filter status và CSV (RFW-4)")
SUMMARY[("get", "/api/v1/statistics/warranty")] = (
    "[TẠM — BE-31] Cột kèm bảo hành của bóng đang dùng, hết hạn sớm nhất trước, unknown cuối; lọc status/xã/tuyến/data_source, within_days; format=csv")

SECTION = {
    "/api/v1/statistics/report-email": "drift DASHBOARD-REPORT-PDF (05/12/2026) + REPORT-SCHEDULE (20/12/2026, SELF-SIGNED)",
    "/api/v1/statistics/report-schedule": "drift REPORT-SCHEDULE (20/12/2026, SELF-SIGNED)",
    "/api/v1/work-orders/{id}/repair": "drift IOT-FEEDER-REPAIR-1 (27/11/2026, SELF-SIGNED)",
    "/api/v1/assets/feeders": "§5.3 + drift FEEDER-HEALTH-1 + IOT-FEEDER-COMMAND-HISTORY-1 (29/11/2026, SELF-SIGNED)",
    "/api/v1/iot/feeders/{feederId}/command/history": "drift IOT-FEEDER-COMMAND-HISTORY-1 (29/11/2026, SELF-SIGNED)",
    "/api/v1/iot/feeders/{feederId}/electrical/history": "drift IOT-HISTORY-RAW-1 (25/11/2026, SELF-SIGNED)",
    "/api/v1/auth/password/change": "drift ACCT-PASSWORD-CHANGE (24/11/2026, SELF-SIGNED)",
    "/api/v1/admin/users/{id}/email": "drift ACCT-EMAIL (24/11/2026, SELF-SIGNED)",
    "/api/v1/iot/nodes/import": "drift IOT-NODE-EXCEL-IMPORT (24/11/2026, SELF-SIGNED)",
    "/api/v1/iot/nodes": "drift IOT-DIAGNOSTICS + IOT-CONTACT-1 + IOT-SERVER-IDENTITY-1 + IOT-NODE-REGISTER-COMPACT-1 + IOT-NODE-FEEDER-DETACH-1 + IOT-COVERAGE-RADIUS-1 (23/11/2026)",
    "/api/v1/iot/feeders/": "drift IOT-HISTORY-30S + IOT-CURRENT-DROP-HISTORY-1 (19/11/2026)",
    "/api/v1/iot/servers": "drift IOT-DIAGNOSTICS + IOT-GATEWAY-KEY-2 + IOT-SERVER-DEFAULT-BRIDGE-1 + IOT-SERVER-IDENTITY-1 + IOT-COVERAGE-RADIUS-1 (23/11/2026)",
    "/api/v1/iot/diagnostics/summary": "drift IOT-FAULTS-1 + IOT-CONTACT-1 (18/11/2026)",
    "/api/v1/iot/": "drift IOT-DIAGNOSTICS (đề xuất, chờ duyệt)",
    "/api/v1/statistics/work-orders": "drift STAT-WO ST-12 (SELF-SIGNED, nền tạm tới FW)",
    "/api/v1/statistics/citizen-feedback": "drift ST-13 (SELF-SIGNED, nền tạm tới FW)",
    "/api/v1/statistics/citizen-screening": "drift STAT-CITIZEN-CV ST-14 (SELF-SIGNED, nền tạm tới FW)",
    "/api/v1/statistics": "drift BE-28 ST-1…ST-10 + BE-31 W-1…W-8 (SELF-SIGNED, nền tạm tới FW)",
    "/api/v1/qr-codes": "drift CITIZEN-QR CQ-1, CQ-10 (SELF-SIGNED, nền tạm tới FW)",
    "/api/v1/public": "drift CITIZEN-QR P2b PB-1…PB-8 (SELF-SIGNED, nền tạm tới FW)",
    "/api/v1/citizen-reports": "drift CITIZEN-QR P2c PC-1…PC-10 (SELF-SIGNED, nền tạm tới FW)",
    "/api/v1/work-orders/suggestions": "drift SS-1…SS-5 (SELF-SIGNED, 19/11/2026)",
    "/api/v1/work-orders": "§5.5 + drift WO-1…WO-11",
    "/api/v1/faults": "§5.4 + drift F-1…F-6",
    "/api/v1/auth/me": "§4.7",
    "/api/v1/assets/cabinets": "drift CAB-1…CAB-8 + CAB-MN-1…CAB-MN-5 (SELF-SIGNED, nền tạm tới FW)",
    "/api/v1/assets/iot-nodes": "drift LC-1…LC-10 (SELF-SIGNED, nền tạm tới FW)",
    "/api/v1/ai": "drift AI-1 (SELF-SIGNED, nền tạm tới FW)",
    "/api/v1/device": "drift LC-1…LC-11 (SELF-SIGNED, nền tạm tới FW)",
    "/api/v1/assets": "§5.3",
    "/api/v1/auth/web": "§4.2",
    "/api/v1/auth": "§4.1",
    "/api/v1/lux-readings": "§5.7",
    "/api/v1/sweeps": "§5.6 + BE-15 P2a (SELF-SIGNED, nền tạm tới FW)",
    "/api/v1/frames": "§2.7 + BE-15 P2c",
    "/api/v1/evidence": "§5.5 + BE-24",
}

SUMMARY.update({
    ("post", "/api/v1/work-orders/{id}/repair"): "Kỹ sư được giao phiếu sửa chữa đang in_progress bắt đầu hoặc kết thúc sửa feeder",
    ("post", "/api/v1/iot/nodes/import"): "Admin thêm nhiều node từ Excel .xlsx; kết quả theo dòng, gửi lại cùng cấu hình không tạo trùng",
    ("post", "/api/v1/iot/servers/{serverId}/credential"): "Admin cấp MQTT key; Client ID và username bằng server_id",
    ("get", "/api/v1/iot/servers/{serverId}/credential"): "Admin xem lại key của đúng server_id; no-store",
    ("delete", "/api/v1/iot/servers/{serverId}/credential"): "Admin thu hồi key và ngắt kết nối server",
    ("get", "/api/v1/iot/servers/{serverId}/devices/{deviceId}/route"): "Admin tra gateway đang giữ Device ID trên cùng Bridge và các node đang sử dụng thiết bị",
    ("delete", "/api/v1/iot/servers/{serverId}/devices/{deviceId}/route"): "Admin gỡ tuyến MQTT còn sót khi đúng expected_gateway_id và không còn node sử dụng; giữ lịch sử",
    ("get", "/api/v1/iot/servers/{serverId}/nodes"): "Danh sách node thuộc đúng server trong phạm vi xã, phân trang",
    ("get", "/api/v1/iot/feeders/{feederId}/electrical"): "Đọc mẫu điện mới nhất của mạch",
    ("get", "/api/v1/iot/feeders/{feederId}/electrical/history"): "Lịch sử từng mẫu điện; sort_by measured_at/received_at, loại nhận live/backfill, lọc thời gian và phân trang",
    ("post", "/api/v1/iot/nodes"): "Admin đăng ký node với feeder_id và radius_km; backend suy ra cabinet_id",
    ("put", "/api/v1/iot/servers/{serverId}/location"): "Cập nhật xã/phường, GPS và radius_km của gateway",
    ("get", "/api/v1/iot/poles/{poleId}/control"): "Tìm feeder, node và relay điều khiển mạch của trụ đèn",
    ("put", "/api/v1/iot/servers/{serverId}/gateways/{gatewayId}/route"): "Đăng ký tuyến MQTT cho gateway và node",
    ("get", "/api/v1/iot/servers/{serverId}/gateways/{gatewayId}/credential"): "Admin xem lại MQTT secret của gateway",
    ("delete", "/api/v1/iot/servers/{serverId}/gateways/{gatewayId}/credential"): "Thu hồi MQTT secret và ngắt gateway",
    ("post", "/api/v1/iot/servers/{serverId}/gateways/{gatewayId}/credential"): "Cấp MQTT key mới cho gateway",
    ("get", "/api/v1/iot/servers/{serverId}/gateways/routes"): "Liệt kê tuyến và trạng thái cấp secret trên bridge",
    ("put", "/api/v1/iot/nodes/{nodeId}"): "Admin hệ thống cập nhật nguồn đo và radius_km, kiểm tra liên kết cùng xã",
    ("delete", "/api/v1/iot/nodes/{nodeId}/feeder"): "Gỡ node khỏi feeder, giữ node trong tủ và giữ lịch sử",
    ("delete", "/api/v1/iot/nodes/{nodeId}"): "Admin hệ thống xóa hẳn hồ sơ node, thu hồi MQTT, giữ lịch sử điện, lệnh và lỗi AM-B: kiểm ASSET_IN_USE dưới khoá node trước thu hồi nguồn/MQTT khi mục tiêu bảo trì chưa release.",
    ("delete", "/api/v1/iot/servers/{serverId}"): "Admin xóa server và thu hồi key; 409 ASSET_IN_USE nếu còn node sử dụng; giữ lịch sử",
    ("post", "/api/v1/iot/servers"): "Admin đăng ký IoT server và vị trí, tự dùng Bridge cấu hình sẵn (không nhận base_url)",
    ("get", "/api/v1/iot/servers"): "Xem trạng thái các server IoT trong phạm vi truy cập",
    ("get", "/api/v1/iot/nodes/{nodeId}"): "Đọc cấu hình nguồn node, cabinet_id và ba chỉ số danh định đã lưu, không gọi Bridge",
    ("get", "/api/v1/iot/nodes"): "Manager xem node đã gắn mạch thuộc tủ trong xã được giao. Admin xem toàn bộ node. Có phân trang.",
    ("post", "/api/v1/iot/nodes/{nodeId}/command"): "Gửi lệnh ON, OFF hoặc AUTO đến node IoT",
    ("get", "/api/v1/iot/nodes/{nodeId}/command"): "Đọc lệnh thành công gần nhất; no_data nếu chưa có ACK hợp lệ",
    ("get", "/api/v1/iot/feeders/{feederId}/command/history"): "Lịch sử ON/OFF/AUTO theo feeder qua các lần thay node, phân trang, giữ lịch sử khi xóa node",
    ("get", "/api/v1/iot/nodes/{nodeId}/electrical"): "Đọc mẫu điện gần nhất của node IoT",
    ("get", "/api/v1/iot/diagnostics/summary"): "Chẩn đoán tổng hợp theo trang, job lưu DB và phạm vi xã",
    ("get", "/api/v1/iot/nodes/{nodeId}/diagnostics"): "Chẩn đoán điện theo node: dòng trung bình bốn mẫu, áp trung bình năm mẫu",
    ("get", "/api/v1/iot/feeders/{feederId}/diagnostics"): "Lỗi hiện tại theo feeder: dòng giảm >5% theo bốn mẫu, điện áp trung bình năm mẫu",
    ("get", "/api/v1/iot/feeders/{feederId}/diagnostics/history"): "Lịch sử đợt lỗi feeder mỗi 5 giây; fault_id liên kết lưu bền và fault_status hiện tại nullable; lọc thời gian, phân trang",
})

# ASSET-MAINTENANCE C (SELF-SIGNED 09/12/2026): immutable cabinet / IoT-node / pole maintenance history; cabinet/node due calendar.
SUMMARY[("post", "/api/v1/assets/maintenance")] = "[TẠM — ASSET-MAINTENANCE] Quản lý ghi tay một lần bảo dưỡng tủ / IoT node / cột; client_op_id bắt buộc, 201 / replay 200; nguồn và xã lấy từ tài sản"
SUMMARY[("get", "/api/v1/assets/maintenance")] = "[TẠM — ASSET-MAINTENANCE] Lịch sử bảo dưỡng phân trang; lọc tài sản, xã, nguồn, người làm, thời gian; không sửa / xoá"
SUMMARY[("get", "/api/v1/assets/maintenance/{maintenanceId}")] = "[TẠM — ASSET-MAINTENANCE] Một lần bảo dưỡng; ngoài phạm vi xã → 404"
SUMMARY[("get", "/api/v1/assets/maintenance-due")] = "[TẠM — ASSET-MAINTENANCE] Tủ / node theo hạn bảo dưỡng: last_maintained_at, next_maintenance_due, maintenance_status (Quản lý)"

for kind, parent in [("poles", "pole_id"), ("cabinets", "cabinet_id")]:
    collection = f"/api/v1/assets/{kind}/{{{parent}}}/photos"
    SUMMARY[("post", collection)] = "Ảnh tài sản online-only: một JPEG, 201/replay 200; quota 10, 16 MiB, 40 triệu pixel (APH-1)"
    SUMMARY[("get", collection)] = "Gallery tài sản phân trang; bỏ ảnh ẩn; created_at, length(photo_id), photo_id (APH-1)"
    SUMMARY[("get", collection + "/{photo_id}/original")] = "Ảnh gốc nguyên byte qua API, no-store; ảnh ẩn = 404 (APH-1)"
    SUMMARY[("get", collection + "/{photo_id}/thumbnail")] = "Thumbnail 320/q80 bỏ metadata qua API, no-store (APH-1)"
    SUMMARY[("delete", collection + "/{photo_id}")] = "Ẩn ảnh, giữ row/key/bytes; lặp lại 204, không audit thứ hai (APH-1)"
    SUMMARY[("put", collection + "/{photo_id}/cover")] = "Đặt ảnh chính (Quản lý): tối đa một mỗi cột / tủ, thay lựa chọn cũ; 204, lặp lại không đổi gì; ảnh ẩn / của tài sản khác = 404 (APH-2)"
    SUMMARY[("delete", f"/api/v1/assets/{kind}/{{{parent}}}/cover")] = "Bỏ chọn ảnh chính (Quản lý): cover_photo quay về ảnh mới nhất; 204 kể cả khi chưa chọn (APH-2)"

for path, item in d["paths"].items():
    for method, op in item.items():
        if method not in HTTP_METHODS:
            continue
        op["summary"] = SUMMARY[(method, path)]
        client = op.get("x-luxmap-client", "shared")
        if client == "mobile":
            op["summary"] = "[Mobile] " + op["summary"]
        elif client == "web":
            op["summary"] = "[Web] " + op["summary"]
        elif path == "/api/v1/auth/me" or path.startswith("/api/v1/auth/me/"):
            op["summary"] = "[Dùng chung] " + op["summary"]
        op["operationId"] = opid(method, path)
        op["x-luxmap-status"] = "implemented"
        for prefix, sec in SECTION.items():
            if path.startswith(prefix):
                op["x-luxmap-contract"] = sec
                break
        if method == "delete" and path in ("/api/v1/iot/nodes/{nodeId}", "/api/v1/iot/servers/{serverId}"):
            op["x-luxmap-contract"] += " + IOT-HARD-DELETE-1 (29/11/2026, SELF-SIGNED)"
        # The auth group is anonymous EXCEPT /auth/me and /auth/me/avatar (ACCT-5), which require the bearer token (§4.7).
        # CITIZEN-QR P2b: the citizen's two endpoints are the only anonymous data endpoints (D-R1).
        is_anonymous = (path.startswith("/api/v1/auth") and path != "/api/v1/auth/me" and not path.startswith("/api/v1/auth/me/")) or path.startswith("/api/v1/public/")
        if is_anonymous and "security" not in op:
            op["security"] = []          # AllowAnonymous
        if not is_anonymous:
            op["responses"].setdefault("401", err("UNAUTHENTICATED — thiếu / sai / hết hạn access token"))
        # Contract v1.7 §2: every business operation requires ONE capability, published by the code.
        if "x-luxmap-capability" in op:
            op["responses"].setdefault("403", err(
                "ROLE_FORBIDDEN — vai trò không nằm trong x-luxmap-roles; "
                "COMMUNE_FORBIDDEN — commune_id ngoài phạm vi claim"))

# ── shared new schemas ─────────────────────────────────────────────────────────
def pid(prefix, digits):
    return {"type": "string", "pattern": f"^{prefix}-[0-9]{{{digits},}}$",
            "description": f"Contract §1.2 — số chữ số là SÀN ({digits}), không phải trần. Chuỗi đục, không parse."}

# Preserve the code-generated shapes; only annotate the two new photo-id patterns.
for name, prefix in [("PoleAssetPhotoItem", "PAP"), ("CabinetAssetPhotoItem", "CAP")]:
    S[name]["properties"]["photo_id"].update(pid(prefix, 6))
S["PoleId"] = pid("POLE", 4)
S["FaultId"] = pid("FAULT", 4)
S["SegmentId"] = pid("SEG", 3)
S["CommuneId"] = pid("COM", 3)
# ASSET-MAINTENANCE C: annotate the generated shape, never hand-edit exported JSON.
if "AssetMaintenanceItem" in S:
    S["AssetMaintenanceItem"]["properties"]["maintenance_id"].update(pid("AMT", 6))
# FixtureId, UserId: dùng pattern nội tuyến (nullable) — không khai component để khỏi thừa
S["NodeId"] = pid("NODE", 3)
S["SweepId"] = pid("SWP", 3)
S["FrameId"] = pid("FRM", 6)
S["WorkOrderId"] = pid("WO", 4)

S["LatLng"] = {"type": "object", "required": ["lat", "lng"], "additionalProperties": False,
               "properties": {"lat": {"type": "number", "format": "double", "minimum": -90, "maximum": 90},
                              "lng": {"type": "number", "format": "double", "minimum": -180, "maximum": 180}}}

S["PoleProperties"] = {
    "type": "object", "additionalProperties": False,
    "description": "Contract §5.1 — 15 thuộc tính phẳng + warranty_status (BE-31 drift W-1) + lamp_count (LAMP-COUNT LMC-3) + fixture_count (MULTI-FIXTURE MF-3). Không có data_source / external_ref / feeder_id (không emit).",
    "required": ["pole_id", "segment_id", "fixture_status", "power_source", "fixture_type", "lamp_watt", "lamp_count",
                 "fixture_count", "install_date", "warranty_status", "commune_id", "open_fault_count", "has_iot_node", "near_sensitive_poi"],
    "properties": OrderedDict([
        ("pole_id", {"$ref": "#/components/schemas/PoleId"}),
        ("power_state", {"$ref": "#/components/schemas/FeederPowerState"}),
        ("segment_id", {"type": "string", "nullable": True, "allOf": [{"$ref": "#/components/schemas/SegmentId"}]}),
        ("fixture_status", {"$ref": "#/components/schemas/FixtureStatus"}),
        ("status_confidence", {"type": "number", "format": "double", "minimum": 0, "maximum": 1, "nullable": True,
                               "description": "null khi unknown hoặc kết luận người sửa không có score AI (PHOTO-REVIEW PP-14); trạng thái normal/dim giữ lại có thể giữ score cũ"}),
        ("power_source", {"$ref": "#/components/schemas/PowerSource"}),
        ("fixture_type", {"$ref": "#/components/schemas/FixtureType"}),
        ("lamp_watt", {"type": "integer", "format": "int32"}),
        ("lamp_count", {"type": "integer", "format": "int32", "minimum": 1, "maximum": 4, "nullable": True,
                        "description": "LAMP-COUNT LMC-1: số bóng giống nhau của bộ đèn đang dùng (cột cần đôi = 2); lamp_watt là công suất MỘT bóng; null khi cột không có bóng đang dùng"}),
        ("fixture_count", {"type": "integer", "format": "int32", "minimum": 0, "maximum": 2,
                           "description": "MULTI-FIXTURE MF-3, ONE-FIXTURE OF-3: số bộ đèn đang dùng trên cột, 0 hoặc 1 (một cột một bộ); lamp_watt / lamp_count / install_date / warranty_* mô tả bộ đó"}),
        ("install_date", {"type": "string", "format": "date"}),
        ("warranty_expiry", {"type": "string", "format": "date", "nullable": True}),
        ("warranty_status", {"$ref": "#/components/schemas/WarrantyStatus",
                             "description": "BE-31 W-1: tính lúc đọc từ warranty_expiry của bóng đang dùng so với hôm nay (Asia/Ho_Chi_Minh); unknown khi không có hạn hoặc không có bóng"}),
        ("commune_id", {"$ref": "#/components/schemas/CommuneId"}),
        ("last_seen_at", {"type": "string", "format": "date-time", "nullable": True}),
        ("last_sweep_id", {"type": "string", "nullable": True, "pattern": "^SWP-[0-9]{3,}$"}),
        ("open_fault_count", {"type": "integer", "format": "int32", "minimum": 0,
                              "description": "Đếm theo tập fault MỞ = detected|confirmed|in_progress (Contract §3.2)"}),
        ("has_iot_node", {"type": "boolean"}),
        ("near_sensitive_poi", {"type": "boolean"}),
    ])}

S["SegmentProperties"] = {
    "type": "object", "additionalProperties": False,
    "description": "Contract §5.2 — 7 thuộc tính. commune_id / data_source / external_ref KHÔNG emit.",
    "required": ["segment_id", "segment_name", "road_class", "length_m", "pole_count", "controller_node_ids", "has_active_segment_fault"],
    "properties": OrderedDict([
        ("segment_id", {"$ref": "#/components/schemas/SegmentId"}),
        ("segment_name", {"type": "string"}),
        ("road_class", {"$ref": "#/components/schemas/RoadClass"}),
        ("length_m", {"type": "integer", "format": "int32", "nullable": True,
                      "description": "Giá trị KHAI BÁO, không dẫn xuất từ ST_Length. null khi tuyến chưa có hình (ASSET-SEGMENT-LENGTH-NULL) — chỉ bundle offline gặp"}),
        ("pole_count", {"type": "integer", "format": "int32", "minimum": 0}),
        ("controller_node_ids", {"type": "array", "items": {"$ref": "#/components/schemas/NodeId"},
                                 "description": "I-7b: thiết bị điều khiển feeder của cột trên tuyến, tính lúc đọc; [] khi không có — không bao giờ null"}),
        ("has_active_segment_fault", {"type": "boolean", "description": "true → FE highlight cả tuyến (đầu ra CV-15)"}),
    ])}
# BE-43: PointGeometry / LineStringGeometry / PoleFeature(Collection) / SegmentFeature(Collection) were only
# referenced by the hand-written SyncBundle stub; with it gone they were orphans. The map layers are exported
# from the code; PoleProperties / SegmentProperties above still override those exported schemas.

# BE-20: PoleDetail and its parts (PoleDetailFixture/Status/Baseline/HistoryPoint/OpenFault/Frame) now come
# from the live code. The hand-written copies stood here and would OVERWRITE the exported schemas
# (docs/agents/traps/iot-lighting.md, BE-14b) — they described the Contract's per-pole iot_node and runtime_history, which drift I-1 and
# I-9 removed.

# BE-40: FaultItem and its page now come from the live code (FaultItem / FaultItemPagedResult).
# The hand-written copies stood here and would OVERWRITE the exported schema (docs/agents/traps/iot-lighting.md, BE-14b).
# BE-19: PatchFaultRequest now comes from the live code; the hand-written copy would overwrite it.
# BE-41: ReportFaultRequest / ReportedFault come from the live code; the hand-written CreateFaultRequest
# (with photo_frame_id, removed by EV-2) and CreatedFaultResponse would describe the old shape.

# BE-23: work-order schemas now come from the live code. Do not replace their
# task_kind, partial-PATCH semantics or detail shape with the old §5.5 placeholders.
# BE-43: SyncBundle / SyncPushRequest / SyncPushResult come from the live code. The hand-written §5.8
# proposals stood here and would OVERWRITE them (SyncPushRequest has the same name).

# ── NOT IMPLEMENTED operations ─────────────────────────────────────────────────
def p(name, schema, required=False, desc=None, where="query"):
    o = {"name": name, "in": where, "required": required, "schema": schema}
    if desc:
        o["description"] = desc
    return o

BBOX = p("bbox", {"type": "string", "pattern": r"^-?\d+(\.\d+)?,-?\d+(\.\d+)?,-?\d+(\.\d+)?,-?\d+(\.\d+)?$"}, True,
         "minLng,minLat,maxLng,maxLat — EPSG:4326. BẮT BUỘC, không có endpoint lấy tất cả.")

def ni(method, path, tag, summary, section, ticket, responses, parameters=None, body=None, body_ct="application/json", extra=None):
    op = OrderedDict()
    op["tags"] = [tag]
    op["summary"] = f"[NOT IMPLEMENTED] {summary}"
    op["description"] = f"Contract {section}. Chưa có code — ticket {ticket}. Giữ trong Contract, không xoá."
    op["operationId"] = opid(method, path)
    op["x-luxmap-status"] = "not_implemented"
    op["x-luxmap-client"] = "shared"   # no client-specific endpoint is still unimplemented
    op["x-luxmap-contract"] = section
    op["x-luxmap-ticket"] = ticket
    if parameters:
        op["parameters"] = parameters
    if body:
        op["requestBody"] = {"required": True, "content": {body_ct: {"schema": body}}}
    op["responses"] = OrderedDict(responses)
    op["responses"].setdefault("401", err("UNAUTHENTICATED"))
    if extra:
        op.update(extra)
    d["paths"].setdefault(path, OrderedDict())[method] = op

ENUM_CSV = lambda ref: {"type": "string", "description": f"CSV của {ref}"}

# ⚠️ /api/v1/poles and /api/v1/segments USED TO BE DECLARED HERE as not_implemented. BE-14 serves
# them, so the hand-written versions are gone and the ones EXPORTED FROM THE CODE stand. Leaving
# them would have been worse than untidy: ni() writes the same path key, so the stub OVERWROTE the
# real operation — the consolidated spec kept calling a shipped endpoint unimplemented, and the
# response schemas the exporter had just emitted became orphans. Redocly caught exactly that as two
# no-unused-components warnings.
#
# The lesson for the next ticket that implements a stub: DELETE ITS ni() CALL in the same commit, and
# read the operation counter in the output line.

# BE-41 implements POST /faults; the stub is gone.
# BE-24 implements the evidence upload; the stub and its hand-written EvidenceUpload schema are gone.
# BE-15 P2c implements the authenticated JPEG thumbnail endpoint.
# BE-43 implements GET /sync/bundle and POST /sync/push; the stubs and their hand-written schemas are gone.

# WO-CANCEL-REQUEST CR-1…CR-6: service validation trims BEFORE checking length.
S["WorkOrderDetail"]["properties"]["allowed_actions"]["description"] = (
    "Theo vai trò và trạng thái: kỹ sư được giao ở assigned, chưa pending có request_cancellation; "
    "Quản lý có reject_cancellation khi pending. Pending vẫn cho start; không có approve action mới."
)
for schema_name, field in (("RequestCancellationRequest", "reason"), ("RejectCancellationRequest", "reject_reason")):
    S[schema_name]["required"] = [field]
    S[schema_name]["properties"][field]["nullable"] = False
    S[schema_name]["properties"][field]["description"] = "Bắt buộc, trim rồi dài 1…500 UTF-16 code units; kiểm trong service."
for action in ("request-cancellation", "reject-cancellation"):
    operation = d["paths"][f"/api/v1/work-orders/{{id}}/{action}"]["post"]
    operation["description"] = (
        "Contract v1.19 §5.5, SELF-SIGNED CR-1…CR-6. Chỉ online, không sync op. "
        "Xin chỉ ở assigned, none/rejected → pending; bác chỉ pending → rejected. "
        "Màn hình cũ tác động lên yêu cầu hiện tại; xmin chỉ canh race đang chạy."
    )
    operation["responses"].update({"400": err("VALIDATION_FAILED — lý do trim 1…500"),
                                   "404": err("WORK_ORDER_NOT_FOUND — không tồn tại / ngoài xã / không được giao"),
                                   "409": err("INVALID_STATE_TRANSITION hoặc CONCURRENT_MODIFICATION")})
for parameter in d["paths"]["/api/v1/work-orders"]["get"].get("parameters", []):
    if parameter["name"] == "cancellation_request_status":
        parameter["schema"] = {"$ref": "#/components/schemas/CancellationRequestStatus"}
        parameter["description"] = "Một trạng thái phụ none/pending/rejected; AND với filter khác. Badge dùng total pending."

repair = d["paths"]["/api/v1/work-orders/{id}/repair"]["post"]
repair["requestBody"]["required"] = True
repair["responses"]["409"] = err(
    "INVALID_STATE_TRANSITION / WORK_ORDER_FEEDER_NOT_FOUND / WORK_ORDER_FEEDER_SELECTION_REQUIRED / "
    "FEEDER_ALREADY_REPAIRING / FEEDER_REPAIR_NOT_STARTED / CONCURRENT_MODIFICATION. "
    "Khi cần chọn feeder, details.feeder_ids liệt kê các mã được phép."
)

# SURVEY-VERIFY-PHOTOS: Mỹ + WP5 chốt 17/11/2026, SELF-SIGNED, nền tạm.
verify = d["paths"]["/api/v1/work-orders/{id}/verify"]["post"]
verify["responses"]["409"] = err(
    "INVALID_STATE_TRANSITION / CONCURRENT_MODIFICATION; survey: POLE_PHOTOS_UNDECIDED, "
    "details.photo_ids là mảng ID ảnh/clip chưa hủy và decision=null, theo captured_at, uploaded_at, length(photo_id), photo_id. "
    "Không đổi allowed_actions; inspection/repair giữ nguyên. pole_gps_update: POLE_OFF_SEGMENT của PG-12 vẫn kiểm TRƯỚC; "
    "sau đó ranh giới xã là 400 VALIDATION_FAILED (COMMUNE-BOUNDARY-GUARD D-3)."
)

# ACCT-1: arrays remain on the wire; cardinality depends on the resulting role.
for name in ("CreateUserRequest", "UpdateUserRequest"):
    S[name]["properties"]["commune_ids"]["description"] = (
        "ACCT-1, v1.22: superior/manager/field_engineer phải có đúng một phần tử là xã tồn tại; "
        "0 hoặc >=2 (kể cả trùng) trả 400 VALIDATION_FAILED, details.field=commune_ids. "
        "system_admin không gửi trường này, kể cả mảng rỗng. PATCH vắng trường giữ xã hiện tại "
        "giữa vai trò thường; lên admin bỏ xã, rời admin bắt buộc gửi xã."
    )
S["UserAccountItem"]["properties"]["commune_ids"]["description"] = (
    'Mảng đúng một xã; system_admin trả ["*"], không có dòng gán xã.'
)

# Order paths: implemented first in original order, then the rest as inserted.
json.dump(d, open(DST, "w"), ensure_ascii=False, indent=2)
n_impl = sum(1 for _, i in d["paths"].items() for m, o in i.items() if isinstance(o, dict) and o.get("x-luxmap-status") == "implemented")
n_ni = sum(1 for _, i in d["paths"].items() for m, o in i.items() if isinstance(o, dict) and o.get("x-luxmap-status") == "not_implemented")
print(f"wrote {DST}: paths={len(d['paths'])} implemented_ops={n_impl} not_implemented_ops={n_ni} schemas={len(S)}")
