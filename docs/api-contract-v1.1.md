# LuxMap — API Contract v1.28 (BẢN HỢP NHẤT, SELF-SIGNED)

**Trạng thái:** Bản hợp nhất, **thay thế** v1.0 → v1.3 và toàn bộ `docs/contract-drift.md` cũ (nay ở
`docs/archive/contract-drift-v1.md`). Đây là tài liệu duy nhất cần đọc. **Tên file giữ
`api-contract-v1.1.md`** để mọi liên kết cũ vẫn đúng (quyết định D-1, Dylan, 18/09/2026).
**Ngày chốt v1.0:** 23/08/2026 · **v1.1:** 24/08/2026 · **v1.2:** 11/09/2026 (mục 4 Auth) ·
**v1.3:** 15/09/2026 (đổi đường dẫn lux) · **v1.4:** 18/09/2026 (hợp nhất — BE-REVIEW-02) ·
**v1.5:** 19/09/2026 (`GET /auth/me`) · **v1.6:** 22/09/2026 (bỏ đèn solar khỏi enum) ·
**v1.7:** 25/09/2026 (hợp nhất BE-12b ngày 22/09 và vai trò theo Phiếu đăng ký FA26SE222 v1.2 + ma trận capability ngày 25/09) ·
**v1.8:** 05/10/2026 (BE-33a — Quản trị hệ thống tạo tài khoản và mời qua email; gỡ `POST /auth/register`) ·
**v1.9:** 05/10/2026 (POLE-NOTE — ghi chú của kỹ sư trên cột) ·
**v1.10:** 05/10/2026 (BE-27 — thông báo trong ứng dụng, đọc bằng polling) ·
**v1.11:** 06/10/2026 (`GET /faults/{fault_id}` — chi tiết một sự cố, drift N-6) ·
**v1.12:** 06/10/2026 (người sửa cuối `updated_by` trên tài sản, `note` thành chuỗi, import nạp ghi chú; BREAKING) ·
**v1.13:** 06/10/2026 (BE-43 — đồng bộ offline `/sync/bundle` + `/sync/push`; `performed_at?` cho bước của phiếu) ·
**v1.14:** 06/10/2026 (BE-25 — `GET /work-orders/agenda`, việc đêm nay của kỹ sư gom theo tuyến) ·
**v1.15:** 22/10/2026 (BE-35 — `GET /admin/system/status`, giám sát job nền và dung lượng lưu trữ; capability `MonitorSystem`) ·
**v1.16:** 22/10/2026 (BE-33 — `/admin/settings`, ngưỡng `dim` và ngưỡng offline do Quản trị sửa; capability `ManageSettings`) ·
**v1.17:** 23/10/2026 (ASSET-COMMUNE-NAME — `commune_name` trên dòng kiểm kê `/assets`) ·
**v1.18:** 23/10/2026 (BE-34 — `/admin/artifact-versions`, registry phiên bản + "kết quả nào do phiên bản nào"; firmware thiết bị qua heartbeat) ·
**v1.19:** 26/10/2026 (WO-CANCEL-REQUEST — xin hủy / từ chối lịch, SELF-SIGNED) ·
**v1.20:** 26/10/2026 (WO-REASSIGN-DATE — giao lại kèm ngày khác, SELF-SIGNED) ·
**v1.21:** 28/10/2026 (ASSET-PHOTOS — trạng thái mạch và ảnh tài sản, SELF-SIGNED; phần A hiện thực 12/11/2026) ·
**v1.22:** 29/10/2026 (ACCOUNT-ONE-COMMUNE — mỗi tài khoản đúng một xã, trừ Quản trị hệ thống; ACCT-1) ·
**v1.23:** 24/11/2026 (LUX-PHOTO — số đo lux gắn với ảnh cột qua `photo_id`, máy đo cầm tay, SELF-SIGNED) ·
**v1.24:** 26/11/2026 (LUX-BASELINE — số lux đo đứng yên theo quy trình được chấm so với baseline của chính cột, SELF-SIGNED) ·
**v1.25:** 01/12/2026 (WO-POLE-REF — mã cột, mã và tên tuyến trên `GET /work-orders/{id}/poles`, SELF-SIGNED) ·
**v1.28:** 21/12/2026 (PG-25-FLAG — ảnh cũ ở phiếu cập nhật vị trí được nhận và gắn cờ `captured_before_order`, SELF-SIGNED).
**Nguyên tắc:** Bản này là **hợp đồng**. Muốn đổi field/enum → mở issue, cả BE và FE cùng duyệt, tăng
version. Không đổi ngầm. Chỗ lệch mới ghi vào `docs/contract-drift.md` (log mới, mở từ 18/09/2026).

⚠️ **Tên file spec `luxmap-v1.5.json` GIỮ NGUYÊN ở v1.6 – v1.22, cố ý** — cùng lý lẽ D-1 đã áp cho chính
tài liệu này: đổi tên làm chết mọi liên kết và mọi lệnh đã viết sẵn. Lần đổi `luxmap-v1.4.json` →
`luxmap-v1.5.json` đã làm hỏng lệnh lint trong `README.md` và để `CLAUDE.md` trỏ vào file không còn
tồn tại. Số trong tên là **phiên bản nó ra đời**, không phải phiên bản Contract hiện hành.

**Bản máy đọc:** `docs/openapi/luxmap-v1.5.json` — khớp 1-1 với tài liệu này (179 operation, cả 179
`implemented` — đếm lại 13/11/2026 sau ASSET-PHOTOS phần A và merge `dev` (IoT electrical history, vị trí gateway, điều khiển theo trụ); mỗi operation nghiệp vụ mang `x-luxmap-capability` và
`x-luxmap-roles` sinh từ code), sinh bằng `docs/openapi/tools/gen_consolidated_spec.py` từ
`docs/openapi/luxmap-v1.json` (spec xuất từ code, **không sửa tay**) cộng các endpoint chưa có code.

**Ký hiệu**

| Ký hiệu | Nghĩa |
|---|---|
| `implemented` | Code trên `dev` đang phục vụ đúng như mô tả |
| `[NOT IMPLEMENTED]` | Contract đã đặc tả, code chưa có. **Không xoá.** Ticket ghi kèm |
| `[OPEN → O-n]` | Chưa chốt; nội dung ở **mục 9** |

> **Về cách đánh số.** Task list v2.1 trỏ tới số mục của v1.0 (mục 1, 2.1–2.5, 3). Bảng ánh xạ cũ → mới:
> §0 → 1 · §1 → 3.1 · §2.1 → 5.1 · §2.2 → 5.1 · §2.3 → 5.2 · §2.4/2.5/2.8 → 5.4 · §2.6 → 5.5 ·
> §2.7 → 5.6 · §2.9 → 5.7 · §2.10 → 4 · §3 → 5.8 · §5 → 6 · §6 → 7 · §7 → 2.

---

## 1. Tổng quan và quy ước toàn cục (khoá cứng)

### 1.1 Bảng quy ước

| Hạng mục | Quyết định | Ghi chú |
|---|---|---|
| Base URL | `/api/v1` | Version nằm trong URL, không header |
| JSON | **snake_case** | `JsonNamingPolicy.SnakeCaseLower` |
| Enum | **chuỗi thường** | Không bao giờ int |
| Hệ toạ độ API | **EPSG:4326**, GeoJSON `[lng, lat]` | EPSG:3405 chỉ nội bộ DB / báo cáo, **không bao giờ ra API** |
| Thời gian | ISO 8601 UTC hậu tố `Z` | DB `TIMESTAMPTZ`. Giá trị **không có** hậu tố (kể cả trên query string) được đọc là UTC, không bao giờ là giờ máy chủ |
| Ngày không giờ | `YYYY-MM-DD` | `install_date`, `removed_date`, `warranty_expiry`, `night_of`, `due_date` |
| Ngày / giờ trên query string | **Chỉ ISO 8601** (v1.14) | Ngày: đúng `YYYY-MM-DD`; giờ: `YYYY-MM-DD[THH:MM[:SS[.f…]]][Z\|±HH:MM]`. Định dạng khác (`06/10/2026`, `2026-6-1`, có dấu cách) → `400 VALIDATION_FAILED` nêu tên tham số — trước v1.14 server đoán theo kiểu Mỹ tháng/ngày và **lặng lẽ** đọc `06/10/2026` thành 10/06 |
| ID | Chuỗi có prefix — mục 1.2 | Chuỗi đục |
| Phân trang | `?page=1&page_size=50` → `{page, page_size, total, items[]}` | mục 1.3 |
| Lỗi | `{ "error": { "code", "message", "details" } }` | mục 1.4 |
| Correlation id | Header `X-Correlation-Id` trên **mọi** response; trên response lỗi thêm `error.details.correlation_id` | Client gửi lên (≤128 ký tự `[A-Za-z0-9-_.:]`) thì server dùng lại, ngoài khuôn hoặc thiếu thì server sinh |
| Auth | `Authorization: Bearer <jwt>` | mục 4 |

### 1.2 ID — dạng, bảng prefix, cách sinh

```
<PREFIX>-<số thứ tự đã pad 0>
```

| Entity | Prefix | Ví dụ | Khuôn (SÀN, không phải trần) |
|---|---|---|---|
| `Pole` | `POLE` | `POLE-0001` | `^POLE-[0-9]{4,}$` |
| `Fault` | `FAULT` | `FAULT-0001` | `^FAULT-[0-9]{4,}$` |
| `RoadSegment` | `SEG` | `SEG-001` | `^SEG-[0-9]{3,}$` |
| `AdministrativeUnit` | `COM` | `COM-001` | `^COM-[0-9]{3,}$` |
| `Fixture` | `FIX` | `FIX-0001` | `^FIX-[0-9]{4,}$` |
| `Feeder` | `FDR` | `FDR-001` | `^FDR-[0-9]{3,}$` |
| `IotNode` | `NODE` | `NODE-001` | `^NODE-[0-9]{3,}$` |
| `SurveySweep` | `SWP` | `SWP-001` | `^SWP-[0-9]{3,}$` |
| `SurveyFrame` | `FRM` | `FRM-000001` | `^FRM-[0-9]{6,}$` |
| `Detection` | `DET` | `DET-000001` | `^DET-[0-9]{6,}$` |
| `LuxReading` | `LUX` | `LUX-0001` | `^LUX-[0-9]{4,}$` |
| `WorkOrder` | `WO` | `WO-0001` | `^WO-[0-9]{4,}$` |
| `RepairEvidence` | `EVD` | `EVD-0001` | `^EVD-[0-9]{4,}$` |
| `ExternalUnit` | `EXT` | `EXT-001` | `^EXT-[0-9]{3,}$` |
| `AppUser` | `USR` | `USR-001` | `^USR-[0-9]{3,}$` |
| Cụm sự cố (`cluster_id`) | `CLS` | `CLS-001` | `^CLS-[0-9]{3,}$` |
| `PoleAssetPhoto` (v1.21) | `PAP` | `PAP-000001` | `^PAP-[0-9]{6,}$` |
| `CabinetAssetPhoto` (v1.21) | `CAP` | `CAP-000001` | `^CAP-[0-9]{6,}$` |
| `Notification` (v1.10) | `NTF` | `NTF-000001` | `^NTF-[0-9]{6,}$` |

- **Số chữ số là TỐI THIỂU, không cố định.** `POLE-9999` kế tiếp là `POLE-10000`. Client **không** parse,
  **không** so sánh thứ tự, **không** giả định độ dài. Khuôn dùng `[0-9]` chứ không `\d` (`\d` khớp cả
  chữ số Unicode). Xác nhận 18/09/2026 (trước là `SELF-SIGNED` 07/09).
- **Sinh ở server** bằng sequence PostgreSQL và hàm:

```sql
CREATE FUNCTION luxmap_format_id(prefix text, value bigint, digits integer) RETURNS text
LANGUAGE sql IMMUTABLE STRICT AS $$
    SELECT prefix || '-' || lpad(value::text, greatest(digits, length(value::text)), '0')
$$;
ALTER TABLE pole ALTER COLUMN pole_id SET DEFAULT luxmap_format_id('POLE', nextval('pole_id_seq'), 4);
```

  🔴 **Không dùng `LPAD(nextval(...)::text, 4, '0')` trần** — nó **cắt bớt** khi vượt độ rộng (cột thứ
  10000 thành `POLE-1000`, đụng cột thứ 1000). Phải là **hàm** để `nextval` chỉ gọi một lần mỗi hàng.
- `LuminanceBaseline`, `TelemetryReading`, `RefreshToken` không có ID hiển thị.
- **Client không sinh ID hiển thị.** Thao tác offline mang `client_op_id` (UUID); server trả ánh xạ.
  Ngoại lệ **duy nhất**: bộ seed demo BE-39 được INSERT ID tường minh rồi `setval` sequence (D-6), vì
  FE đã hardcode `POLE-0047`; đó là hành động của hệ thống, không phải của client.

### 1.3 Phân trang

`{page, page_size, total, items[]}`. `total` là tổng dòng khớp bộ lọc. `page_size` tối đa **200**;
vượt thì **kẹp im lặng** về 200 và response ghi `page_size: 200` — client phải đọc `page_size` trong
response. `page`/`page_size` không phải số → dùng mặc định (1 / 50), không lỗi.

### 1.4 Mô hình lỗi và mã lỗi

```json
{ "error": { "code": "BBOX_TOO_LARGE", "message": "...", "details": { "correlation_id": "..." } } }
```

`details` là túi ngữ cảnh tự do, **luôn có mặt**, luôn chứa `correlation_id`. `message` để người đọc,
client **không** parse.

| Mã | HTTP | Khi nào |
|---|---|---|
| `VALIDATION_FAILED` | 400 | Body/query sai định dạng hoặc thiếu trường; chi tiết từng field trong `details` |
| `LOCATION_REQUIRED` | 400 | `POST /faults` không `pole_id` và không `location` |
| `FAULT_TYPE_NOT_REPORTABLE` | 400 | `POST /faults` với `fault_type` chỉ engine sinh |
| `SERVER_OWNED_FIELD` | 400 | Body mang trường server sở hữu (`lux_id`, `commune_id` ở `POST /lux-readings`) |
| `PHOTO_POLE_MISMATCH` | 400 | `POST /lux-readings`: `photo_id` là ảnh của cột khác `pole_id` (v1.23) |
| `UNAUTHENTICATED` | 401 | Access token thiếu / sai chữ ký / hết hạn / sai `iss` / sai `aud` — một mã. **Route không tồn tại khi chưa đăng nhập cũng trả 401** (không dò được route) |
| `INVALID_CREDENTIALS` | 401 | Sai tài khoản **hoặc** mật khẩu — một mã |
| `INVALID_REFRESH_TOKEN` | 401 | Refresh token thiếu/sai/hết hạn/thu hồi/dùng lại/sai nhóm — một mã |
| `ACCOUNT_LOCKED` | 403 | Đúng mật khẩu, tài khoản khoá (cả login lẫn refresh) |
| `COMMUNE_FORBIDDEN` | 403 | `commune_id` ngoài phạm vi claim (mục 2), hoặc claim `["*"]` lệch vai trò |
| `ROLE_FORBIDDEN` | 403 | Đã đăng nhập nhưng **vai trò** không nằm trong danh sách của capability mà endpoint yêu cầu (mục 2; v1.4, D-4) |
| `ORIGIN_NOT_ALLOWED` | 403 | `Origin` thiếu / lạ / `null` — chỉ nhóm `/auth/web/*` |
| `POLE_NOT_FOUND` | 404 | `pole_id` không tồn tại **hoặc ngoài phạm vi** — cùng một câu trả lời |
| `POLE_PHOTO_NOT_FOUND` | 404 | Ảnh / clip cột không tồn tại, đã rút, **hoặc ngoài phạm vi** — cùng một câu trả lời |
| `ASSET_NOT_FOUND` | 404 | Tài sản (`/assets/…`) không tồn tại **hoặc ngoài phạm vi** |
| `ASSET_PHOTO_NOT_FOUND` | 404 | Ảnh tài sản sai cha, ngoài xã hoặc đã ẩn (v1.21, APH-1) |
| `NOT_FOUND` | 404 | Route không tồn tại (đã đăng nhập) |
| `METHOD_NOT_ALLOWED` | 405 | Sai method trên route có thật |
| `INVALID_ACCOUNT_TOKEN` | 400 | Link mời / đặt lại mật khẩu không tồn tại, hết hạn hoặc đã dùng — một mã (v1.8, mục 4.8) |
| `SETTING_NOT_FOUND` | 404 | `PUT /admin/settings/{key}` với khoá không có (v1.16, mục 4.11) |
| `ARTIFACT_VERSION_NOT_FOUND` | 404 | `GET /admin/artifact-versions/{id}/usage` với id không có (v1.18, mục 4.12) |
| `ARTIFACT_VERSION_EXISTS` | 409 | `POST /admin/artifact-versions` — thành phần đã có phiên bản này (đã đăng ký, hoặc thiết bị báo trước) (v1.18) |
| `USER_NOT_FOUND` | 404 | `/admin/users/{id}` không tồn tại (v1.8, mục 4.9); `GET /work-orders/agenda`: `assigned_to` không phải kỹ sư hiện trường thuộc xã của người gọi, hoặc kỹ sư hỏi lịch của người khác (v1.14, mục 5.5) |
| `IDENTIFIER_TAKEN` | 409 | Username hoặc email đã có tài khoản khác dùng, không phân biệt hoa thường (`POST`/`PATCH /admin/users`; v1.8) |
| `LAST_SYSTEM_ADMIN` | 409 | Thao tác sẽ không còn Quản trị hệ thống nào đăng nhập được (hạ vai trò, khoá; v1.8) |
| `CANNOT_LOCK_SELF` | 409 | Quản trị tự khoá tài khoản của chính mình (v1.8) |
| `PHOTO_LUX_ALREADY_LINKED` | 409 | `POST /lux-readings`: ảnh đã có một số đo lux khác (mỗi ảnh tối đa một; gửi lại cùng `client_op_id` vẫn `200`) (v1.23) |
| `POLE_PHOTO_ALREADY_DECIDED` | 409 | Ảnh cột đã được Quản lý quyết định: không review / quyết định lại được, và (v1.24) `POST /lux-readings` không gắn số đo vào nó được nữa |
| `LUX_PROTOCOL_MISMATCH` | 400 | `POST /lux-readings` có `protocol`: độ cao cảm biến lệch cấu hình quá dung sai — đo lại (v1.24) |
| `LUX_WINDOW_UNSTABLE` | 400 | `POST /lux-readings` có `protocol`: cửa sổ đo thiếu mẫu hoặc dao động quá ngưỡng — đo lại tại cột (v1.24) |
| `LUX_SAMPLES_MISMATCH` | 400 | `POST /lux-readings` có `protocol`: `lux_value` không phải trung vị của `protocol.samples` (v1.24) |
| `ACCOUNT_ALREADY_ACTIVE` | 409 | Gửi lại lời mời cho tài khoản đã đặt mật khẩu (v1.8) |
| `RATE_LIMITED` | 429 | Quá số lần cho phép từ một địa chỉ (`POST /auth/password/forgot`); header `Retry-After` (v1.8) |
| `EXTERNAL_REF_TAKEN` | 409 | `(commune_id, external_ref)` đã có |
| `ASSET_PHOTO_LIMIT_REACHED` | 409 | Tài sản đã có 10 ảnh chưa ẩn (v1.21, APH-1) |
| `ASSET_IN_USE` | 409 | `DELETE` bị khoá ngoại từ chối; `details.constraint`, `details.table` |
| `CROSS_COMMUNE_REFERENCE` | 409 | Gắn cột vào mạch điện **khác xã** với cột (v1.4, D-5) |
| `POLE_HAS_ACTIVE_FIXTURE` | 409 | Cột đã có bóng đang dùng; ngừng dùng trước (v1.4, D-11) |
| `NOTE_CHANGED` | 409 | Ghi chú cột đã đổi so với `base_note` client gửi — không ghi đè (v1.13, mục 5.8; trong push là `conflicts[]`) |
| `BLOCKED_BY_EARLIER_OP` | — | Chỉ trong `rejected[]` của `POST /sync/push`: thao tác trước trên cùng phiếu / cột đã thất bại (v1.13, mục 5.8) |
| `BBOX_TOO_LARGE` | 413 | bbox quá 2000 cột |
| `UNSUPPORTED_MEDIA_TYPE` | 415 | Upload không phải `.csv`/`.geojson`, hoặc `Content-Type` sai |
| `UNSUPPORTED_IMAGE_FORMAT` | 415 | Ảnh không phải JPEG theo magic bytes `FF D8 FF` |
| `DUPLICATE_OP` | **200** | `client_op_id` đã xử lý — trả bản ghi đã có, **không phải lỗi** |
| `INTERNAL_ERROR` | 500 | Lỗi chưa xử lý; thông điệp chung, tra log bằng `correlation_id` |
| `REQUEST_FAILED` | khác | Mọi status khác không có mã riêng |

### 1.5 GeoJSON và toạ độ

- Endpoint bản đồ trả **`FeatureCollection`** chuẩn; dữ liệu nghiệp vụ **phẳng** trong
  `feature.properties`; **không dùng `feature.id`**, dùng `properties.<x>_id`.
- API luôn EPSG:4326. FE không reproject. Không tính khoảng cách bằng trừ toạ độ.

### 1.6 Hai chiều dữ liệu: `source_channel` và `data_source`

`source_channel` = kênh phát hiện (`cv | iot | field_report`). `data_source` = dữ liệu đến từ đâu
(`field | public_imagery | calibration_rig | simulated`). Một bản ghi mang cả hai.

`data_source` gắn trên **tám** entity: `Pole`, `Fixture`, `RoadSegment` (lưu, lọc được, **không emit**
ra `properties`), `SurveySweep`, `SurveyFrame`, `Fault`, `TelemetryReading`, `LuxReading` (emit).
`Feeder` không có. **Mọi endpoint thống kê phải lọc và nhóm được theo trường này**, và **không bao giờ
trả một con số gộp ba nguồn**. `GET /poles` và `GET /segments` **mặc định loại `calibration_rig`**;
muốn thấy bộ hiệu chuẩn thì truyền `data_source=calibration_rig` tường minh (v1.4, D-13).

Nguồn của từng giá trị (v1.7, D-R10 — phạm vi theo Phiếu đăng ký v1.2):

| Giá trị | Dữ liệu |
|---|---|
| `field` | Thu **ngoài thực địa ở xã đối tác**: video đêm của đèn thật, số đo sáng **tương đối** bằng điện thoại, kiểm tra trạng thái đèn bằng mắt ban đêm |
| `public_imagery` | Ảnh đêm công khai — nguồn khởi động AI trong lúc chờ quay thực địa |
| `calibration_rig` | Controlled Reference Capture Set trên **mô hình testbed tự dựng** (đèn LED, mức sáng biết trước) |
| `simulated` | Telemetry mô phỏng |

🔴 Dữ liệu từ testbed (ảnh **và** telemetry) **không bao giờ** mang `field` — gộp nó vào `field` là
trộn thí nghiệm có kiểm soát với hiện trường. Telemetry thật từ thiết bị IoT trên testbed mang giá trị
nào (`calibration_rig` hay giá trị mới) còn mở: `[OPEN → O-9]`.

---

Ảnh tài sản lưu snapshot `commune_id` / `data_source` từ cột hoặc tủ **lúc upload**. Đổi nguồn cha sau đó
không viết lại nguồn ảnh đã nhận; nguồn ảnh không nhận từ client và không emit vào properties bản đồ.

## 2. Phân quyền — theo địa bàn và theo vai trò

Bốn vai trò đăng nhập theo **Phiếu đăng ký FA26SE222 v1.2**, mục 3.2.c (v1.7, D-R6). JWT mang claim
`commune_ids` (mảng). Quản trị hệ thống mang `["*"]`.

| Vai trò | Giá trị enum `user_role` | Thay cho (≤ v1.6) | Phạm vi địa bàn |
|---|---|---|---|
| Cấp giám sát (Superior) | `superior` | `management_agency` | Mỗi tài khoản **đúng một xã**. **Chỉ đọc** |
| Quản lý (Manager) | `manager` | `maintenance_engineer` | Mỗi tài khoản **đúng một xã** |
| Kỹ sư hiện trường (Field Engineer) | `field_engineer` | `field_crew` | Mỗi tài khoản **đúng một xã** |
| Quản trị hệ thống (System Admin) | `system_admin` | `administrator` | Toàn hệ thống, `*` |

- **Không có role Tổ khảo sát riêng** — khảo sát đêm, kiểm tra và sửa chữa đều là Kỹ sư hiện trường.
- **Công dân (Citizen) không có tài khoản và không có role.** Công dân báo sự cố qua **mã QR trên cột**;
  báo cáo đó vào một hàng chờ riêng, Quản lý duyệt rồi mới thành `fault` — **không** thêm giá trị mới
  vào `source_channel` (v1.7, D-R1). Chưa có endpoint.
- **Không có tự đăng ký.** Tài khoản do **Quản trị hệ thống** tạo, gán vai trò và gán xã (v1.7, D-R11);
  người dùng nhận **email mời** và tự đặt mật khẩu (v1.8, mục 4.8 – 4.9). `POST /auth/register` **đã gỡ** ở v1.8.
- Cấp giám sát không có cấp "huyện" riêng: mỗi tài khoản chỉ giữ một xã (v1.22, ACCT-1 thay D-R3). Muốn xem nhiều xã phải dùng nhiều tài khoản.

**Quy tắc địa bàn**

- **Lọc ở server, luôn luôn.** Query param `commune_id` chỉ **thu hẹp**; ngoài phạm vi → **403
  `COMMUNE_FORBIDDEN`** (kể cả khi chỉ một trong nhiều giá trị sai). Truy cập trực tiếp tài nguyên
  ngoài phạm vi → **404**, không 403 (403 sẽ lộ rằng nó tồn tại). `GET /sync/bundle` chỉ đóng gói
  dữ liệu trong phạm vi claim.
- `superior`, `manager`, `field_engineer` bắt buộc đúng một xã; `system_admin` không có dòng gán xã, claim `["*"]`. Mảng rỗng chỉ còn là trạng thái dữ liệu cũ/lỗi, đọc vẫn đóng phạm vi và không thấy dữ liệu.

**Quy tắc vai trò (v1.7, D-R5 — thay D-14 của v1.4)**

- Mỗi endpoint nghiệp vụ yêu cầu **một capability**; mỗi capability liệt kê **tường minh danh sách vai
  trò chính xác** được vào. **Không có thứ bậc**: không có "từ Quản lý trở lên" — vai trò được vào vì
  được **nêu tên**, vai trò không được nêu tên thì bị từ chối. (v1.4 D-14 ghi "*một* vai trò chính xác";
  v1.7 nới thành *danh sách*, vì phiếu có vai trò chỉ-đọc và có việc chia giữa Quản lý và Kỹ sư hiện
  trường — một-vai-trò chỉ diễn đạt được điều đó bằng cách để endpoint trần, tức mở cho cả bốn.)
- **Không endpoint nghiệp vụ nào chỉ dựa vào "đã đăng nhập"**. Ngoại lệ duy nhất: `GET /auth/me`
  (nói về chính người gọi, không về mạng lưới).
- Ma trận hiện hành:

| Capability | Vai trò được vào | Endpoint |
|---|---|---|
| `ReadNetwork` | superior, manager, field_engineer, system_admin | mọi `GET /assets/*`, `GET /poles`, `GET /segments` |
| `ReadLuxReadings` | superior, manager, field_engineer, system_admin | `GET /lux-readings`, `GET /lux-readings/poles/{id}` |
| `ManageAssets` | **manager** | mọi `POST`/`PUT`/`DELETE` `/assets/*` và `POST /assets/import/{kind}`, **trừ** ghi chú cột và upload ảnh tài sản |
| `UploadAssetPhotos` | **manager, field_engineer** | `POST /assets/poles/{pole_id}/photos`, `POST /assets/cabinets/{cabinet_id}/photos` (v1.21, APH-1) |
| `EditPoleNotes` | **manager, field_engineer** | `PUT /assets/poles/{poleId}/note` — ghi chú của kỹ sư trên cột (v1.9, mục 5.3) |
| `RecordLuxReading` | **field_engineer** | `POST /lux-readings` |
| `ControlLighting` | **manager** | chưa có endpoint — điều khiển ON/OFF/AUTO thiết bị được hỗ trợ (testbed demo), mục 5.6 |
| `ManageUsers` | **system_admin** | mọi `/admin/users*` — tạo tài khoản, gán vai trò và xã, khoá, gửi lại lời mời (v1.8, mục 4.9) |
| `ReadNotifications` | superior, manager, field_engineer, system_admin | mọi `/notifications*` — chỉ thông báo **của chính người gọi** (v1.10, mục 5.9) |
| `SyncOffline` | **field_engineer** | `GET /sync/bundle`, `POST /sync/push` (v1.13, mục 5.8) — mỗi thao tác trong hàng chờ **còn** kiểm capability của chính nó |
| `MonitorSystem` | **system_admin** | `GET /admin/system/status` (v1.15, mục 4.10) — số liệu toàn hệ thống, không chia theo xã |
| `ManageSettings` | **system_admin** | `GET /admin/settings`, `PUT /admin/settings/{key}` (v1.16, mục 4.11) — cấu hình toàn hệ thống, đổi kết quả nghiên cứu; `/admin/artifact-versions` (v1.18, mục 4.12) — registry phiên bản |

- `/auth/*` cấp token không cần token.
- Quản trị hệ thống **đọc** dữ liệu nghiệp vụ qua `*` để vận hành và hỗ trợ, nhưng **không ghi** nghiệp
  vụ nào; nạp dữ liệu đầu kỳ dùng seeder, không qua API (v1.7, D-R12).
- Capability cho sweep/session review, fault, work order… được thêm **cùng ticket** của chúng, theo
  đúng luật này: `[OPEN → O-2]`.
- Sai vai trò → **403 `ROLE_FORBIDDEN`**. Đây là mã khác `COMMUNE_FORBIDDEN`.
- ⚠️ Access token phát trước khi đổi vai trò (≤ v1.6) còn mang giá trị cũ tới **60 phút**; không
  capability nào nhận giá trị cũ, nên token đó bị 403 cho tới lần refresh kế tiếp (refresh đọc vai trò
  từ DB).

---

**Ngoại lệ ảnh dưới `/assets` (v1.21, SELF-SIGNED):** `UploadAssetPhotos` (`cap:upload_asset_photos`)
chỉ `[manager, field_engineer]`; kỹ sư được POST ảnh cột/tủ mà không được quyền `ManageAssets`.
Đọc list/original/thumbnail dùng `ReadNetwork` (bốn vai trò); ẩn ảnh dùng `ManageAssets` (chỉ manager).
Mọi lookup vẫn scope theo xã; system_admin chỉ đọc.

## 3. Mô hình miền, enum, máy trạng thái

### 3.1 Enum — KHOÁ CỨNG (FE hardcode được)

```
fixture_status : normal | dim | out | unknown
power_source   : grid
fixture_type   : led_road_lamp
fault_type     : lamp_out | lamp_dim | segment_outage | node_offline | runtime_decline
fault_status   : detected | confirmed | rejected | in_progress | resolved | verified
severity       : low | medium | high | critical
source_channel : cv | iot | field_report
data_source    : field | public_imagery | calibration_rig | simulated
wo_status      : open | assigned | in_progress | done | verified | cancelled
node_role      : segment_controller | sampled_fixture
node_status    : online | offline | never_reported
road_class     : inter_commune | inter_village
user_role      : superior | manager | field_engineer | system_admin
```

- 🔴 **`power_source` và `fixture_type` còn MỘT giá trị kể từ v1.6 (22/09/2026).** Đèn năng lượng
  mặt trời ra khỏi phạm vi đồ án, nên `solar` và `solar_all_in_one` bị **xoá khỏi enum**, không phải
  để lại không dùng: một giá trị enum mà không gì sinh ra được là giá trị mà ticket sau sẽ tưởng
  mình được phép ghi. CHECK ở DB đã siết theo (migration `DropSolarFixtures`), và bộ mock FO-26 đổi
  45 cột solar sang `grid`.
  **Phần PIN thì không đi theo:** IoT vẫn đo runtime và `runtime_decline` **vẫn là `fault_type` hợp
  lệ** — giờ sáng của đèn lưới cũng suy giảm được. Chỉ cái ĐÈN solar là hết.
- `unknown` ≠ lỗi (sweep gần nhất không phủ được cột). Ký hiệu riêng, **không gộp vào `out`**.
- `dim` là giá trị cốt lõi của đề tài → màu phải phân biệt rõ ở cả zoom xa.
- `runtime_decline` chỉ từ IoT; `lamp_dim`/`lamp_out` chỉ từ CV; một cột có thể mang cả hai.

### 3.2 Máy trạng thái `fault_status`

```
detected → confirmed | rejected
confirmed → in_progress → resolved → verified
```

Chuyển sai luồng → **409**.

**Fault MỞ** = `fault_status ∈ { detected, confirmed, in_progress }` (v1.4, O-7). Đây là tập dùng cho
`open_fault_count`, `has_open_fault`, `open_faults[]`, BE-28 và BE-40. `rejected` = chưa từng là sự
cố; `resolved` = đã sửa; `verified` = đã nghiệm thu.

`wo_status` chưa có luồng đặc tả → `[OPEN → O-3]`.

### 3.3 Thực thể và quy tắc dữ liệu

**Ảnh tài sản (v1.21, APH-1, SELF-SIGNED).** `pole_asset_photo` / `cabinet_asset_photo` là gallery nhận dạng
cột/tủ; khác `work_order_pole_photo` (ảnh nghiệp vụ), survey frame, ảnh fault và repair evidence.
`DELETE` ảnh chỉ **ẩn**: giữ row, key và bytes; chưa có purge/restore. Ảnh ẩn không được list/mở qua API,
không tính quota/bìa, nhưng vẫn tính storage monitoring. Cột/tủ đã từng có ảnh **không xoá được nữa**, kể cả
mọi ảnh đã ẩn: `409 ASSET_IN_USE` (FK Restrict). WP5 phải giải thích trước upload đầu tiên.
Dời cột, đổi external_ref, import upsert hay thay bóng không chuyển/xoá ảnh. Ảnh không tạo fault,
không gọi AI và không thay trạng thái đèn. Upload/ẩn mỗi thao tác ghi một audit cùng transaction.

`Pole` · `Fixture` · `RoadSegment` · `Feeder` · `IotNode` · `TelemetryReading` · `SurveySweep` ·
`SurveyFrame` · `Detection` · `LuminanceBaseline` · `LuxReading` · `Fault` · `FaultCluster` ·
`WorkOrder` · `ExternalUnit` · `RepairEvidence` · `AdministrativeUnit` · `AppUser` · `RefreshToken` ·
`PoleAssetPhoto` · `CabinetAssetPhoto`.

- `Pole` và `Fixture` tách riêng; trạng thái thuộc **vị trí cột** (`pole_current_status`), bóng không có
  trạng thái. **Một cột có tối đa MỘT bóng đang dùng** (`removed_date IS NULL`); thay bóng = ngừng dùng
  bóng cũ (`removed_date`) rồi ghi bóng mới; bóng đã ngừng dùng là lịch sử (v1.4, D-11).
  `removed_date >= install_date`, và ngừng dùng **đúng một lần** (v1.4, Q-4).
- Mạch điện (`feeder`) của một cột phải **cùng xã** với cột; tuyến (`segment`) thì **không** bắt buộc
  — `road_class = inter_commune` là đường chạy giữa các xã (v1.4, D-5/F-01).
- `status_confidence` (cả `pole_current_status` lẫn `fault`) là số **hữu hạn trong `0..1`**, `null` khi
  và chỉ khi `fixture_status = unknown` (ràng buộc DB).
- Bộ hiệu chuẩn FO-07 được đăng ký như `RoadSegment`/`Pole`/`Fixture` thật với
  `data_source = calibration_rig` — pipeline chạy đúng một đường.
- `LuxReading` (người đo bằng điện thoại, số đọc **tương đối**) **không phải** `luminance_history` (CV,
  tỉ lệ so với baseline của chính cột). Chúng chỉ gặp nhau ở `nearest_luminance` (mục 5.7).
- **Lưu trữ (v1.7, D-R16).** Ảnh, telemetry và hồ sơ sự cố được giữ **tối thiểu hết thời hạn bảo hành**
  của tài sản. Hết bảo hành **không** kích hoạt xoá hay archive gì. Tài sản hết bảo hành vẫn quản lý
  bình thường, chỉ mang **cảnh báo "hết bảo hành"** — tính từ `warranty_expiry` của bóng đang dùng so
  với hôm nay, **không lưu thành cột trạng thái** — hiện ở bản đồ, danh sách tài sản, và fault / work
  order của tài sản đó, để Quản lý biết lần sửa này phải tự chi trả. Chưa hiện thực (BE-31, BE-35).
- **Audit trail bắt buộc (v1.7, D-R13).** Mọi phát hiện tự động và mọi quyết định của người (fault,
  lệnh điều khiển, review survey session) ghi vào một bảng audit **append-only dùng chung**. Thiết kế ở
  BE-19; tới lúc đó `fault` chỉ giữ quyết định mới nhất trên chính dòng.

---

## 4. Xác thực — `/api/v1/auth` — `implemented`

Hai nhóm, client chọn bằng đường dẫn. **8 endpoint không cần access token**: 6 cấp / thu hồi token
(mục 4.1, 4.2) và 2 làm việc với link mật khẩu trong email (mục 4.8). `GET /auth/me` (mục 4.7) thì
**cần**. Access token sống 60 phút, luôn ở body, không bao giờ trong cookie.

### 4.1 Nhóm mobile

**`POST /api/v1/auth/login`** — body `{ "username", "password" }` → `200` đúng bốn trường:

```json
{ "access_token": "<jwt>", "refresh_token": "<chuỗi mờ>", "token_type": "Bearer", "expires_in": 3600 }
```

**`POST /api/v1/auth/refresh`** — body `{ "refresh_token" }` → `200` cùng bốn trường; token cũ thu
hồi ngay; client **phải lưu token mới**.

**`POST /api/v1/auth/logout`** — body `{ "refresh_token" }` → **`204`** với mọi giá trị; thiếu trường
→ `400 VALIDATION_FAILED`.

**`POST /api/v1/auth/register`** — **đã gỡ ở v1.8 (BE-33a, D-R11).** Gọi vào là `401` như mọi route
không tồn tại khi chưa đăng nhập. Tài khoản do Quản trị hệ thống tạo ở mục 4.9. **WP6: bỏ màn đăng ký.**

### 4.2 Nhóm web

**`POST /api/v1/auth/web/login`** — body `{ "username", "password", "remember_me"? }` (`remember_me`
thiếu = `false`) → `200` đúng ba trường `{ access_token, token_type, expires_in }` + `Set-Cookie`.
Cookie web còn hiệu lực trong request bị thu hồi trước khi mở phiên mới (cách duy nhất để đổi
"ghi nhớ"/"không ghi nhớ"). Đăng nhập thất bại không thu hồi gì.

**`POST /api/v1/auth/web/refresh`** — không body; đọc cookie → `200` ba trường + `Set-Cookie` mới.
Cookie thiếu/sai → `401 INVALID_REFRESH_TOKEN`, **không đụng cookie**. Body gửi kèm bị bỏ qua.

**`POST /api/v1/auth/web/logout`** — không body; luôn `204`, luôn `Set-Cookie` xoá.

**Chặn `Origin`** cho cả ba, xét trước mọi thứ khác: thiếu / lạ / `null` → `403 ORIGIN_NOT_ALLOWED`.
Tách biệt với CORS. **CORS:** `Access-Control-Allow-Origin` = đúng origin (không `*`),
`Allow-Credentials: true`, expose `X-Correlation-Id`.

### 4.3 Cookie refresh token

| Thuộc tính | Giá trị |
|---|---|
| Tên | `__Secure-luxmap_rt` |
| `HttpOnly` / `Secure` | có / có |
| `SameSite` | `Lax` |
| `Path` | `/api/v1/auth/web` |
| `Domain` | không set (host-only) |
| `Expires` | `remember_me = true`: hạn refresh token; ngược lại **không set** (cookie phiên) |

Hằng số của API, không đổi theo môi trường. Giá trị là chuỗi mờ.

### 4.4 Loại phiên và thời hạn

| Loại | Tạo bởi | Refresh token | Trần |
|---|---|---|---|
| `mobile` | `/auth/login` | 30 ngày, trượt | 90 ngày |
| `web_persistent` | `/auth/web/login`, `remember_me=true` | 14 ngày, trượt | 90 ngày |
| `web_session` | `/auth/web/login`, `remember_me` false/thiếu | **12 giờ tuyệt đối** | 12 giờ |

- Refresh giữ nguyên loại phiên. Token nhóm này không dùng được ở nhóm kia (`401`, không thu hồi);
  logout sai nhóm → `204`, không thu hồi gì.
- Dùng lại token đã thay: trong 30 s → `401`, phiên vẫn sống; sau 30 s → `401` **và thu hồi cả chuỗi
  đăng nhập đó**. Phiên khác của cùng user không bị ảnh hưởng.
- Hai refresh cùng lúc bằng một token: đúng **một** thắng. Web nên gom refresh xuyên tab.

### 4.5 Claim trong access token

| Claim | Kiểu | Ví dụ |
|---|---|---|
| `sub` | chuỗi | `USR-001` |
| `role` | chuỗi đơn (mục 3.1 `user_role`) | `manager` |
| `commune_ids` | luôn là mảng, đúng một phần tử | `["COM-001"]` · Quản trị hệ thống `["*"]` |
| `iss` / `aud` | chuỗi | `luxmap-api` / `luxmap-clients` |

### 4.6 Ràng buộc triển khai web

FE và API **cùng site** (cùng `https`, cùng eTLD+1; domain trong Public Suffix List thì mỗi subdomain
là một site). Gọi `/auth/web/*` **từ browser** với `credentials: 'include'`; không gọi từ server của
FE (không có `Origin` → 403, cookie không tới browser).

### 4.7 `GET /api/v1/auth/me` — người đang đăng nhập — `implemented` (v1.5)

**Cần access token.** Phục vụ **cả hai nhóm**: mobile và web nhận cùng một access token và gửi cùng
một cách, chỉ refresh token là khác nhau, nên **không có** `/auth/web/me`.

`200`:

```json
{ "user_id": "USR-003", "username": "engineer", "email": "engineer@luxmap.local",
  "full_name": "Quản lý", "role": "manager", "commune_ids": ["COM-001"] }
```

Đúng sáu trường.

| Trường | Ghi chú |
|---|---|
| `role` | Giá trị `user_role` mục 3.1 |
| `commune_ids` | Mảng **đúng một xã**. Quản trị hệ thống: `["*"]`; dữ liệu cũ thiếu xã vẫn đọc được mảng rỗng, không có quyền địa bàn |

🔴 **Đọc từ DATABASE, không phải từ claim trong token.** Đây là lý do endpoint tồn tại thay vì để FE
tự giải mã JWT:

- Access token sống **60 phút**, nên xã vừa được quản trị gán **không** xuất hiện trong claim cho tới
  lần đăng nhập sau. `/auth/me` trả giá trị đúng ngay lập tức.
- `full_name` và `email` **không có trong token**, mà tên hiển thị là thứ FE cần đầu tiên.

Không bao giờ phát `password_hash`, `is_locked`, `has_system_wide_scope`.

| Mã | HTTP | Khi nào |
|---|---|---|
| `UNAUTHENTICATED` | 401 | Thiếu / sai / hết hạn token, **hoặc** token còn hạn nhưng tài khoản đã bị xoá |

Tài khoản bị **khoá** không bị từ chối ở đây: access token của nó vẫn chạy trên mọi endpoint khác cho
tới khi hết hạn, và trả 403 riêng ở endpoint này là một luật không tồn tại ở đâu khác.

> ⚠️ **FE không nên tự giải mã JWT để lấy `role` hay `commune_ids`.** Làm vậy được, vì payload chỉ là
> base64, nhưng giá trị sẽ cũ tới 60 phút. Dùng `/auth/me` khi vào app và sau khi quản trị đổi quyền.

### 4.8 Link mật khẩu trong email — `implemented` (v1.8, BE-33a)

**Không cần access token** — người cầm link chưa có mật khẩu. Link có dạng
`{WEB_APP_BASE_URL}/set-password?token=<chuỗi mờ>`: trang web của WP5 đọc `token` rồi gọi endpoint dưới.
Trang đó nên gửi `Referrer-Policy: no-referrer` để token không rò qua header `Referer`.

| Loại link | Ai gửi | Hạn |
|---|---|---|
| Mời (`invite`) | Quản trị tạo tài khoản hoặc bấm gửi lại (mục 4.9); "quên mật khẩu" với tài khoản **chưa** đặt mật khẩu | **72 giờ** |
| Đặt lại (`reset`) | "Quên mật khẩu" với tài khoản đã có mật khẩu | **1 giờ** |

Mỗi link **dùng một lần**. Link mới cùng loại làm link cũ **hết hiệu lực**.

**`POST /api/v1/auth/password/set`** — body `{ "token", "new_password" }` → **`204`**. Mật khẩu tối thiểu
**12 ký tự**, không ràng buộc thành phần. Thành công thì: mọi link khác của tài khoản hết hiệu lực, **mọi
phiên đăng nhập cũ bị thu hồi**, rồi người dùng đăng nhập bình thường (mục 4.1 / 4.2). Link không tồn
tại / hết hạn / đã dùng → `400 INVALID_ACCOUNT_TOKEN` (một mã). Mật khẩu quá ngắn → `400 VALIDATION_FAILED`,
link **vẫn dùng được**.

**`POST /api/v1/auth/password/forgot`** — body `{ "email" }` → **luôn `202`** cùng một body, dù email có
tài khoản hay không:

```json
{ "message": "If an account uses this address, a link to set a new password has been sent to it." }
```

Tài khoản bị khoá **không** nhận thư. Giới hạn **5 yêu cầu / 15 phút / địa chỉ IP** → `429 RATE_LIMITED`
kèm `Retry-After` (giây).

Tài khoản **chưa đặt mật khẩu** đăng nhập → `401 INVALID_CREDENTIALS`, giống hệt sai mật khẩu.

### 4.9 Quản trị tài khoản — `/api/v1/admin/users` — `implemented` (v1.8, BE-33a)

Capability **`ManageUsers`** (chỉ `system_admin`, mục 2). Endpoint của **web**.

**Một tài khoản** (`GET` / `PATCH` / `lock` / `unlock` trả đúng hình dạng này):

```json
{ "user_id": "USR-012", "username": "ky.su.a", "email": "a@example.vn", "full_name": "Nguyễn Văn A",
  "role": "field_engineer", "commune_ids": ["COM-001"], "status": "invited",
  "created_at": "2026-10-05T07:09:53.165237Z", "password_set_at": null }
```

| Trường | Ghi chú |
|---|---|
| `commune_ids` | Như `/auth/me`: Quản trị hệ thống là `["*"]` |
| `status` | `invited` (chưa đặt mật khẩu) · `active` · `locked` — **tính lúc đọc**, không lưu |
| `password_set_at` | Lần đặt mật khẩu gần nhất; `null` khi `invited` |

| Endpoint | Body | Trả |
|---|---|---|
| `POST /admin/users` | `{ username, email, full_name, role, commune_ids? }` — **không có mật khẩu** | `201 { "user": {…}, "invitation_sent": true }` |
| `GET /admin/users` | `?role=` (CSV) `&status=` `&page=&page_size=` | phân trang, cũ trước |
| `GET /admin/users/{id}` | — | một tài khoản |
| `PATCH /admin/users/{id}` | `{ email?, full_name?, role?, commune_ids? }` — trường vắng giữ nguyên | một tài khoản |
| `POST /admin/users/{id}/lock` | — | một tài khoản (`locked`) |
| `POST /admin/users/{id}/unlock` | — | một tài khoản |
| `POST /admin/users/{id}/invite` | — | `{ "invitation_sent": true, "expires_at": "…Z" }` |

Luật:

- **Xã:** `superior` / `manager` / `field_engineer` cần **đúng một phần tử** trong `commune_ids`, là xã tồn tại; 0 hoặc ≥ 2 phần tử (kể cả trùng) → `400 VALIDATION_FAILED`, `details.field = "commune_ids"`;
  `system_admin` **không** nhận `commune_ids` (kể cả `[]`, gửi → `400 VALIDATION_FAILED`) và tự có phạm vi `["*"]`.
- `PATCH` không có `commune_ids`: lên `system_admin` thì bỏ hết xã; chuyển giữa ba vai trò kia thì giữ xã;
  **rời `system_admin` thì bắt buộc gửi `commune_ids`**. Gửi `commune_ids` là **thay xã duy nhất**; gửi lại xã hiện tại là no-op. `username` **không bao giờ đổi**.
- Đổi vai trò / xã **không** đá phiên đang mở: có hiệu lực ở lần refresh kế tiếp, chậm tối đa 60 phút.
- **Khoá** thu hồi **mọi** refresh token; access token đã cấp còn chạy tới hết hạn (≤ 60 phút).
  Không tự khoá chính mình (`409 CANNOT_LOCK_SELF`); không khoá hay hạ vai trò Quản trị cuối cùng còn
  đăng nhập được (`409 LAST_SYSTEM_ADMIN`). Khoá / mở khoá lần hai là no-op, vẫn `200`.
- **Gửi mail lỗi không làm hỏng thao tác:** tài khoản vẫn được tạo, `invitation_sent: false`, Quản trị
  bấm gửi lại. Gửi lại cho tài khoản đã đặt mật khẩu → `409 ACCOUNT_ALREADY_ACTIVE`.
- Không xoá tài khoản — khoá thay xoá (lịch sử sự cố, phiếu việc trỏ vào tài khoản).

### 4.10 Giám sát hệ thống — `GET /api/v1/admin/system/status` — `implemented` (v1.15, BE-35)

Capability **`MonitorSystem`** (chỉ `system_admin`, mục 2). Endpoint của **web**, chỉ đọc, **toàn hệ thống** — không lọc,
không chia theo xã. Một request cho cả màn Quản trị hệ thống:

```json
{
  "generated_at": "2026-10-22T03:00:00.000000Z",
  "jobs": [
    { "name": "node_offline", "state": "ok", "next_run_at": "…Z", "last_started_at": "…Z", "last_finished_at": "…Z",
      "last_error": null, "last_failed_at": null, "consecutive_failures": 0, "run_count": 1440 }
  ],
  "survey_processing": {
    "by_status": { "not_started": 0, "queued": 1, "processing": 0, "succeeded": 12, "failed": 2 },
    "stuck": 0,
    "recent_failures": [ { "sweep_id": "SWP-004", "attempt": 3, "error_code": "VIDEO_TIMEOUT", "stage": "frames", "finished_at": "…Z" } ]
  },
  "storage": {
    "disk": { "total_bytes": 42949672960, "free_bytes": 6442450944, "free_ratio": 0.15, "low": false },
    "database_bytes": 58720256,
    "buckets": [
      { "bucket": "evidence", "object_count": 30, "bytes": 13668649,
        "reconciliation": { "checked_at": "…Z", "store_object_count": 30, "store_bytes": 13668649, "orphan_count": 0,
          "orphan_bytes": 0, "missing_count": 0, "orphan_sample": [], "missing_sample": [] } }
    ]
  }
}
```

| Trường | Ghi chú |
|---|---|
| `jobs[]` | Mọi job nền **bản build này đăng ký**, sắp theo tên. `next_run_at` … `last_finished_at` null khi job chưa có dòng (runner chưa khởi động) |
| `jobs[].state` | `running` (đang giữ lease còn hạn) · `stalled` (đến hạn quá một lượt quét + một lease mà không ai chạy — worker chết hoặc tắt) · `failing` (lần chạy cuối lỗi) · `ok`. Giờ so là **giờ của DB** |
| `jobs[].last_error` | Lỗi của lần cuối, **xoá** khi lần sau thành công; `last_failed_at` thì **giữ**, `consecutive_failures` về 0 |
| `survey_processing.by_status` | Số sweep theo `processing_status`; đủ 5 khoá, 0 khi không có |
| `survey_processing.stuck` | `processing` với lease đã hết hạn |
| `survey_processing.recent_failures` | ≤ 20 lần chạy lỗi mới nhất, mới trước; `error_code` là mã của worker (`VIDEO_TIMEOUT`, `RETRY_EXHAUSTED`…) |
| `storage.disk` | Đĩa chứa dữ liệu (cấu hình `Monitoring:DiskPath`); **null** khi không đo được. `low` = `free_ratio` dưới `Monitoring:LowDiskRatio` (mặc định 0,15) |
| `storage.database_bytes` | `pg_database_size` |
| `storage.buckets[]` | Đủ 5 bucket `survey` / `evidence` / `video` / `citizen` / `avatar` (ACCT-5; sửa chữ cho khớp runtime). Ảnh PAP/CAP dùng lại Evidence, không thêm bucket. `object_count` / `bytes` **theo dòng trong DB** (ảnh gốc + thumbnail) |
| `storage.buckets[].reconciliation` | Lần đối chiếu gần nhất với object store (job ngày một lần); **null** trước lần đầu. Mồ côi = object không dòng nào trỏ tới, **cũ hơn 24 giờ**; thiếu = dòng trỏ tới object không còn. Mẫu ≤ 20 key. **Chỉ báo cáo — không gì bị xoá** |

Đĩa trống dưới ngưỡng thì server **gửi email** (không phải thông báo trong app — thông báo luôn thuộc một xã) cho mọi
`system_admin` đang hoạt động, **một lần mỗi đợt**; đợt đóng khi dung lượng trống lên lại trên ngưỡng.


### 4.11 Cấu hình hệ thống — `/api/v1/admin/settings` — `implemented` (v1.16, BE-33)

Capability **`ManageSettings`** (chỉ `system_admin`, mục 2). Endpoint của **web**, **toàn hệ thống**. Hai khoá; bảng
`system_setting` là **nguồn duy nhất** (không còn trong appsettings), đổi có hiệu lực ở lượt đọc kế tiếp — không deploy, không
restart, không cache.

| Khoá | Đơn vị | Mặc định | Miền nhận | Áp ở |
|---|---|---|---|---|
| `dim_threshold_ratio` | `ratio` | 0.80 | 0.50 – 0.95 | Lần xử lý sweep được nhận **sau** lúc đổi (chụp vào run); đường ngưỡng ở `GET /map/poles/{pole_id}` |
| `iot_offline_after_minutes` | `minutes` | 60 | 5 – 1440, số nguyên | `node_status` ở `GET /map/iot-nodes`; job sinh `node_offline` |

**`GET /admin/settings`** → `200`, không phân trang:

```json
{ "items": [
  { "key": "dim_threshold_ratio", "value": 0.8, "default_value": 0.8, "min": 0.5, "max": 0.95, "unit": "ratio",
    "updated_at": null, "updated_by": null },
  { "key": "iot_offline_after_minutes", "value": 60, "default_value": 60, "min": 5, "max": 1440, "unit": "minutes",
    "updated_at": "2026-10-22T08:00:00.000000Z", "updated_by": "USR-001" }
] }
```

`updated_at` / `updated_by` **null** khi giá trị mặc định chưa từng bị đổi.

**`PUT /admin/settings/{key}`** body `{ "value": 0.75, "note": "…" }` → `200` trả **một item** như trên.

| Trường | Ghi chú |
|---|---|
| `value` | Bắt buộc, trong miền của khoá; ngoài miền / thiếu / phút lẻ → `400 VALIDATION_FAILED` (`details.field = "value"`) |
| `note` | Tuỳ chọn, ≤ 500 ký tự (cắt khoảng trắng hai đầu) — lý do, lưu kèm thay đổi |

- Khoá không có → `404 SETTING_NOT_FOUND`.
- Gửi đúng giá trị đang có → `200`, **không** ghi gì.
- Mỗi lần đổi ghi một dòng lịch sử **append-only** (giá trị cũ, mới, ai, lúc nào, `note`, correlation id). Hai Quản trị lưu cùng
  lúc thì lần sau chờ lần trước rồi lấy giá trị của lần trước làm giá trị cũ.
- **Không phân loại lại** dữ liệu đã có: sweep đã xử lý / đã công bố giữ ngưỡng của lần xử lý (`luminance_history[].dim_threshold_ratio`,
  mục 5.1); sự cố `node_offline` đã sinh giữ nguyên. Một lần im lặng của thiết bị chỉ sinh **một** `node_offline`, kể cả khi ngưỡng
  đổi giữa chừng.

### 4.12 Registry phiên bản — `/api/v1/admin/artifact-versions` — `implemented` (v1.18, BE-34)

Capability **`ManageSettings`** (chỉ `system_admin`). Endpoint của **web**, **toàn hệ thống**. Một registry chung (ERD Q8) cho mọi thứ
sinh ra kết quả: thuật toán khảo sát, model CV, bộ cắt frame, **firmware** thiết bị ở tủ điện (`node_firmware`) và module đo sáng trên xe
(`lux_module_firmware`). Dòng **bất biến** — một kết quả trích dẫn nó.

| `component` | Ai ghi | `artifact_hash` |
|---|---|---|
| `clock_algorithm`, `association_algorithm`, `classification_algorithm`, `cv_model`, `frame_extractor` | Server, lúc xử lý sweep | Luôn có (SHA-256) |
| `node_firmware` | Server, từ heartbeat MQTT (`firmware_version`); hoặc Quản trị đăng ký trước | `null` khi thiết bị tự khai |
| `lux_module_firmware` | Quản trị đăng ký trước | Tuỳ chọn |

**`GET /admin/artifact-versions?component=&page=&page_size=`** → `200` phân trang, mới nhất trước. Item:
`{version_id, component, version, artifact_hash|null, metadata{}, created_at, created_by|null}`. `component` lạ → `400`.

**`POST /admin/artifact-versions`** body `{component, version, artifact_hash?, metadata?}` → `201` item.

| Trường | Ghi chú |
|---|---|
| `component` | Chỉ `node_firmware` / `lux_module_firmware`; khác → `400 VALIDATION_FAILED` |
| `version` | 1–100 ký tự sau khi cắt khoảng trắng, không ký tự điều khiển |
| `artifact_hash` | SHA-256 của binary, hex **chữ thường** 64 ký tự; tuỳ chọn |
| `metadata` | Object JSON ≤ 4 KB; tuỳ chọn |

Đã có `(component, version)` → `409 ARTIFACT_VERSION_EXISTS` — kể cả khi thiết bị đã báo phiên bản đó trước (dòng đó không có hash và
không thêm được, vì bất biến). Muốn có hash: đăng ký **trước** khi thiết bị chạy phiên bản đó.

**`GET /admin/artifact-versions/{id}/usage`** → `200`:

```json
{ "version": { "version_id": 7, "component": "cv_model", "version": "…", "artifact_hash": "…", "metadata": {}, "created_at": "…Z",
               "created_by": null },
  "results": [
    { "result": "survey_run", "count": 12, "by_data_source": null },
    { "result": "survey_frame", "count": 3400, "by_data_source": { "simulated": 3400 } },
    { "result": "fault", "count": 5, "by_data_source": { "field": 4, "simulated": 1 } },
    { "result": "iot_node", "count": 0, "by_data_source": {} }
  ] }
```

- `results[]` liệt kê **mọi** loại kết quả hệ thống ghi phiên bản: `survey_run`, `survey_frame`, `detection`, `luminance_baseline`,
  `survey_pass`, `pole_observation`, `luminance_history`, `fault`, `fault_cluster`, `pole_photo`, `citizen_photo`, `iot_node`,
  `iot_node_firmware_change`. `0` nghĩa là "không có", không phải "không đếm".
- `by_data_source` có mặt (object, có thể rỗng) cho loại mang `data_source`; `null` cho loại không mang.
- `survey_pass`, `pole_observation`, `luminance_history` đếm **qua lần xử lý** (`run_id`) của chúng.
- Sự cố / ảnh từ model ghi chuỗi `"{model}+{rules}"`: được tính cho model khi chuỗi **bằng** phiên bản hoặc **bắt đầu bằng phiên bản +
  `+`** — một model khác chỉ trùng phần đầu chuỗi không được tính.
- `iot_node` = số thiết bị **đang** chạy firmware đó; `iot_node_firmware_change` = số lần một thiết bị chuyển sang nó. "Lúc T thiết bị
  chạy gì" = dòng lịch sử mới nhất có `first_seen_at ≤ T`.
- Id không có → `404 ARTIFACT_VERSION_NOT_FOUND`.

**Nguồn gốc phiên khảo sát (D-7).** `module_firmware_version_id`, `profile_id`, `app_version`, `phone_model`, `camera_id` của
`capture_config` (và `module_firmware_version_id` của header `lux_log`) nay được **lưu nguyên** — không kiểm với registry, không từ chối
phiên; ý nghĩa của hai id số chốt cùng WP6. Ba trường chữ tối đa **200 ký tự** (đếm như `char_length`, một emoji là một ký tự), không ký
tự điều khiển (kể cả `\u0000`) — sai → `400` (file bị từ chối, không lưu gì).
---

## 5. Endpoint theo resource

### 5.1 Cột đèn — `[NOT IMPLEMENTED]` (BE-14, BE-20)

**`GET /api/v1/poles`** — Query: `bbox` **bắt buộc** (`minLng,minLat,maxLng,maxLat`), `status` (CSV
enum), `power_source`, `segment_id`, `commune_id`, `has_open_fault`, `data_source` (mặc định loại
`calibration_rig`, mục 1.6). Quá 2000 cột → `413 BBOX_TOO_LARGE`, FE hiển thị "Phóng to để xem chi
tiết". Response `FeatureCollection` (xem `mock-poles.geojson`), `properties`:

```
pole_id, segment_id, fixture_status, status_confidence (0..1|null), power_source, fixture_type,
lamp_watt, install_date, warranty_expiry, commune_id, last_seen_at, last_sweep_id,
open_fault_count, has_iot_node, near_sensitive_poi
```

`status_confidence` là `null` **khi và chỉ khi** `fixture_status = unknown`. Các trường lắp đặt lấy từ
bóng **đang dùng** (duy nhất, mục 3.3). `data_source`, `external_ref`, `feeder_id` **không** emit.
`near_sensitive_poi` = gần trường học/chợ/cầu/ngã ba, do người vận hành đặt.

**`GET /api/v1/poles/{pole_id}`** — Đủ trong **một** request, hình dạng theo `mock-pole-detail.json`:
`pole_id, segment_id, segment_name, commune_id, location{lat,lng}, fixture{fixture_type, power_source,
lamp_watt, install_date, warranty_expiry}, current_status{fixture_status, status_confidence,
determined_at, source_channel}, iot_node{node_id, node_status, last_report_at}|null,
luminance_baseline{baseline_value, baseline_window_nights, dim_threshold_ratio, out_threshold_ratio,
computed_at}, luminance_history[]{observed_at, sweep_id, normalized_luminance, baseline_ratio,
classified_as, dim_threshold_ratio}, runtime_history[]{night_of, runtime_hours, on_at, off_at, source} (chỉ khi có node),
open_faults[]{fault_id, fault_type, severity, fault_status, priority_score}, recent_frames[]{frame_id,
sweep_id, captured_at, thumbnail_url, distance_m, heading_deg}`.

`baseline_ratio` và `classified_as` **tính ở backend**; FE vẽ `baseline_ratio` kèm đường ngưỡng
`luminance_baseline.dim_threshold_ratio` = ngưỡng **đang áp** (Quản trị sửa qua mục 4.11, mặc định 0.80), không hard-code.
Mỗi điểm `luminance_history[]` mang **`dim_threshold_ratio` của lần xử lý đã phân loại nó** (v1.16, chỉ thêm; `null` khi lần
xử lý không ghi) — đổi ngưỡng không phân loại lại điểm cũ, nên điểm cũ có thể nằm khác phía đường ngưỡng hiện tại.
`out_threshold_ratio` luôn `null` (D-R22: `out` do CV quyết). `thumbnail_url`
là đường dẫn **tương đối qua API**, không presigned. Ngoài phạm vi → `404`.

**Ảnh tài sản trên chi tiết cột (v1.21, APH-1):** `GET /api/v1/map/poles/{pole_id}` thêm
`asset_photos[]` (0..10, cùng item gallery ở §5.3.2), giữ nguyên `recent_frames[]` là ảnh khảo sát;
không trộn hai luồng. `/map/poles` bbox và `/map/segments` không nhận trường ảnh nào.

### 5.2 Đoạn đường — `[NOT IMPLEMENTED]` (BE-14)

**`GET /api/v1/segments`** — Query `bbox` bắt buộc, `commune_id`, `data_source` (mặc định loại
`calibration_rig`). `FeatureCollection` của `LineString`; `properties`: `segment_id, segment_name,
road_class, length_m, pole_count, controller_node_id, has_active_segment_fault`. `length_m` là giá trị
**khai báo**. `has_active_segment_fault = true` → FE highlight cả tuyến (đầu ra CV-15).

### 5.3 Quản lý kiểm kê tài sản — `/api/v1/assets/…` — `implemented`

Tách khỏi `/poles` (endpoint bản đồ, mục 5.1). Ghi = **Quản lý** (`ManageAssets`); đọc = `ReadNetwork`
(cả bốn vai trò). Quản trị hệ thống ghi được tới v1.6, **từ v1.7 thì không** (mục 2). Riêng **ghi chú cột**
do Quản lý **và** Kỹ sư hiện trường ghi (`EditPoleNotes`, v1.9).

| Endpoint | Body / Query | Trả về |
|---|---|---|
| **`GET /api/v1/assets/segments`** | `commune_id[]`, `page`, `page_size` | `PagedResult<SegmentListItem>` — xem 5.3.1 |
| **`GET /api/v1/assets/segments/{segmentId}`** | — | `SegmentDetail`; `404 ASSET_NOT_FOUND` (kể cả khi ngoài phạm vi xã) |
| **`GET /api/v1/assets/feeders`** | như trên | `PagedResult<FeederListItem>` |
| **`GET /api/v1/assets/feeders/{feederId}`** | — | `FeederDetail`; `404` |
| **`GET /api/v1/assets/poles`** | như trên | `PagedResult<PoleListItem>` |
| **`GET /api/v1/assets/poles/{poleId}`** | — | `PoleDetail`; `404` |
| **`POST /api/v1/assets/segments`** | `{external_ref?, segment_name, road_class, length_m, geom_wkt, commune_id, data_source}` | `201` + `Location`, không body; `400` xã không tồn tại; `403` xã ngoài phạm vi; `409 EXTERNAL_REF_TAKEN` |
| **`POST /api/v1/assets/feeders`** | `{external_ref?, feeder_name, commune_id, geom_wkt?}` | `201` + `Location` |
| **`POST /api/v1/assets/poles`** | `{external_ref?, segment_id, feeder_id?, commune_id, geom_wkt, near_sensitive_poi?, data_source, note?}` — `note` từ v1.9, ≤ 1000 ký tự | `201` + `Location`; `404 ASSET_NOT_FOUND` tuyến/mạch; `409 CROSS_COMMUNE_REFERENCE` mạch khác xã |
| **`PUT /api/v1/assets/poles/{poleId}`** | `{external_ref?, segment_id, feeder_id?, geom_wkt, near_sensitive_poi?, data_source, note?}` — **thay thế toàn phần**: trường vắng bị xoá (vắng `feeder_id` = bỏ mạch), **trừ `note`** (v1.9): vắng = **giữ nguyên**, `null`/rỗng = xoá, chữ = ghi đè | `204`; như `POST` |
| **`POST /api/v1/assets/fixtures`** | `{pole_id, fixture_type, power_source, lamp_watt, install_date, removed_date?, warranty_expiry?, data_source}` — `commune_id` chép từ cột | `201` + `Location`; `409 POLE_HAS_ACTIVE_FIXTURE`; `400` nếu `removed_date < install_date` |
| **`DELETE /api/v1/assets/poles/{poleId}`** | — | `204`; `404 ASSET_NOT_FOUND`; `409 ASSET_IN_USE` (khoá ngoại từ chối — kể cả qua bóng của cột) |
| **`PUT /api/v1/assets/poles/{poleId}/feeder`** | `{"feeder_id": "FDR-001" \| null}` — khoá **bắt buộc**, `null` = không mạch | `204`; thiếu khoá → `400`; `409 CROSS_COMMUNE_REFERENCE` |
| **`PUT /api/v1/assets/poles/{poleId}/note`** (v1.9) | `{"note": "…" \| null}` — khoá **bắt buộc**; `null` hoặc chuỗi rỗng = xoá ghi chú; tối đa **1000** ký tự sau khi bỏ khoảng trắng đầu cuối | **`200`** `{pole_id, note, updated_at, updated_by, updated_by_name}` (v1.12; `note` là chuỗi \| null); gửi lại đúng ghi chú đang có thì không đổi gì; thiếu khoá / quá dài → `400`; cột ngoài phạm vi xã → `404 ASSET_NOT_FOUND`. Ghi chú cũng nhập được ở form tạo / sửa cột (Quản lý, xem hai dòng trên) và qua import cột (v1.12, dòng dưới) |
| **`PUT /api/v1/assets/fixtures/{fixtureId}/removal`** | `{removed_date}` | `204`; `400` nếu trước `install_date` hoặc đã ngừng dùng |
| **`POST /api/v1/assets/import/{kind}`** | multipart `file` ≤ 10 MB, `kind ∈ segments\|feeders\|poles\|fixtures`, `.csv`/`.geojson`/`.json` | **`200`** `{inserted, updated, unchanged, failed, total_errors, truncated, rows[]{row, column, message}, total_warnings, warnings[]{row, column, message}}` — 200 kể cả khi có dòng hỏng; `rows[]` và `warnings[]` cắt ở 100; `400` kind sai; `415` đuôi file sai. **v1.12:** `updated` chỉ đếm dòng **thật sự đổi** ít nhất một giá trị; dòng khớp mà mọi giá trị y hệt vào `unchanged` và **không** đổi `updated_at` / `updated_by`. **Cột `note` tuỳ chọn của `poles`:** ô có chữ **ghi đè** ghi chú; ô trống hay thiếu cột = **giữ nguyên** (import không bao giờ xoá ghi chú); thay một ghi chú **khác nội dung** thì trả một mục `warnings[]` (`column = "note"`) **kèm nguyên văn ghi chú cũ** — không có lịch sử ghi chú nào khác để khôi phục; quá 1000 ký tự = lỗi dòng. Cảnh báo không tính vào `failed` |

Nhập: kiểm **toàn bộ** file trước, ghi tập hợp lệ trong **một** transaction. Upsert theo
`(commune_id, external_ref)` cho tuyến/mạch/cột; bóng **insert-only** (từ chối khi cột đang có bóng
dùng; bóng đã ngừng dùng không chặn). Xã ngoài phạm vi, mạch khác xã, `removed_date < install_date`
là **lỗi theo dòng**. Mỗi request nạp đúng một loại; thứ tự tự thực thi qua `*_external_ref`. Mẫu:
`docs/templates/`.

#### 5.3.1 Hình dạng khi ĐỌC (v1.7, BE-12b)

**Ảnh tài sản (v1.21, APH-1).** Dòng cột/tủ ở `GET /assets/poles`, `/assets/cabinets` và properties
`GET /map/cabinets` thêm `photo_count` (chỉ ảnh chưa ẩn) và `cover_photo {photo_id,thumbnail_url}|null`.
Bìa là ảnh chưa ẩn đầu tiên theo `created_at, length(photo_id), photo_id`; chưa có API đặt bìa.
Chi tiết `/assets/poles/{id}` / `/assets/cabinets/{id}` giữ summary trong wrapper `pole` / `cabinet`
và thêm `asset_photos[]` ngoài wrapper (rỗng = `[]`). Map cabinets chỉ có summary, gallery đọc collection.
`cover_photo` nullable có thể xuất thành `$ref` trần (SPEC-NULLABLE); client phải nhận null.
MapLibre có thể đưa object/array property thành JSON string: popup cần parse như `feeders[]`.

**v1.21 — trạng thái mạch (SELF-SIGNED, drift FPS-1).** `GET /assets/feeders` và
`GET /assets/feeders/{id}` (trong `feeder`) thêm `control` và `power_state` chỉ khi đọc.
`control = {node_id, relay_no, control_mode, mode_reported_at}`; chưa nối rơ-le → `null`;
đã nối nhưng chưa báo → hai trường mode/time đều `null`. Node offline vẫn giữ mode/time lịch sử.
`power_state` là enum chuỗi `on | off | unknown`, **hiện luôn `unknown`**, kể cả mode `on` và node online;
không suy đo điện từ chế độ. Không lưu cột, không thêm vào POST/PUT/import.

`GET /api/v1/map/cabinets` (CAB-8/11) giữ nguyên `feeder_ids[]`, thêm
`feeders[] {feeder_id, relay_no, control_mode, mode_reported_at, power_state}`: mọi mạch của tủ
trong phạm vi xã, cùng thứ tự `created_at, length(id), id` với `feeder_ids[]`, lấy từ cùng tập kết quả.
Không rơ-le → relay/mode/time `null`, power `unknown`; không mạch → cả hai mảng `[]`.
Không thêm vào `/map/poles`, `/map/segments` hay sync bundle. FE hiện **“Chưa có dữ liệu điện”**
cho `unknown`, không gộp vào `off`. Client sinh từ spec phải coi `control` / `mode_reported_at` là nullable
(hạn chế SPEC-NULLABLE: object/enum nullable có thể được sinh thành `$ref` trần).

```jsonc
// GET /assets/poles → items[]
{ "pole_id": "POLE-0047", "external_ref": "TB-2024-047", "segment_id": "SEG-003",
  "feeder_id": null, "commune_id": "COM-001", "commune_name": "Long Phước", "data_source": "public_imagery",
  "near_sensitive_poi": true, "location": { "lat": 10.972447, "lng": 106.502058 },
  "active_fixture": { "fixture_id": "FIX-0047", "fixture_type": "led_road_lamp",
                      "power_source": "grid", "lamp_watt": 60,
                      "install_date": "2024-03-18", "warranty_expiry": "2027-03-18",
                      "data_source": "public_imagery" },
  "note": "Trước cổng trường tiểu học",                       // v1.12: chuỗi; null khi không có
  "updated_at": "2026-10-05T08:00:00Z",
  "updated_by": "USR-002", "updated_by_name": "Quản lý xã" }  // v1.12; null với dữ liệu hệ thống nạp

// GET /assets/segments → items[]
{ "segment_id": "SEG-003", "external_ref": "DX-03", "segment_name": "Đường liên thôn 3",
  "road_class": "inter_village", "length_m": 1420, "commune_id": "COM-001", "commune_name": "Long Phước",
  "data_source": "public_imagery", "pole_count": 31,
  "updated_at": "…", "updated_by": "USR-002", "updated_by_name": "…" }

// GET /assets/feeders → items[]
{ "feeder_id": "FDR-001", "external_ref": "TĐ-01", "feeder_name": "Tủ điện chợ",
  "commune_id": "COM-001", "commune_name": "Long Phước", "has_geometry": false, "pole_count": 12,
  "control": { "node_id": "NODE-001", "relay_no": 1, "control_mode": "on", "mode_reported_at": "2026-10-28T08:00:00Z" },
  "power_state": "unknown",
  "updated_at": "…", "updated_by": "USR-002", "updated_by_name": "…" }

// GET /assets/{kind}/{id} → thêm
{ "pole": { …dòng danh sách… }, "segment_name": "Đường liên thôn 3",
  "geom_wkt": "POINT (106.502058 10.972447)", "created_at": "…" }
```

🔴 **`external_ref`, `data_source` và `feeder_id` ĐƯỢC emit ở đây, dù mục 5.1 cấm trên bản đồ.**
Lệnh cấm đó viết cho **endpoint bản đồ**; nhóm kiểm kê là bề mặt khác, người dùng khác, và cả ba đều
cần thiết ở đây: `external_ref` là mã đơn vị tự gõ lúc nhập và là cách duy nhất khớp dòng trên màn
hình với dòng trong bảng tính; `data_source` ghi được từ BE-12 mà không đọc được là đúng điều kiện
để trộn nhầm dữ liệu hiệu chuẩn; `feeder_id` phải đọc được vì `PUT` là **thay thế toàn phần** —
người sửa không đọc được mạch hiện tại thì sẽ xoá nó khi chỉ định đổi tên.

**KHÔNG lặp lại mục 5.1.** Không `fixture_status`, `status_confidence`, `open_fault_count`,
`last_seen_at`, `last_sweep_id`, `has_iot_node`, `luminance_*`, `runtime_*`. Hai endpoint cùng trả
một trường là hai nguồn sự thật cho một câu hỏi, và không gì phát hiện ngày chúng lệch.

- **`note` (v1.9, chuỗi từ v1.12)** — ghi chú tự do về **vị trí / tài sản** (nơi nhạy cảm gần đó, lối vào,
  nguy hiểm…): một ghi chú mỗi cột, ghi đè; `null` khi chưa có hoặc đã xoá. Cùng giá trị ở ba nơi: danh sách /
  chi tiết kiểm kê, `GET /map/poles/{pole_id}` và `GET /work-orders/{id}/poles`. **Không** có ở lớp bản đồ
  bbox. Gắn vào **cột**, không vào bóng: bóng được thay, vị trí thì còn. Cờ `near_sensitive_poi` giữ
  nguyên vai trò (ưu tiên sửa, biểu tượng phụ); ghi chú nói rõ gần cái gì. Ghi chú **không có tác giả
  riêng** (v1.12): ai sửa cột lần cuối — ghi chú hay bất cứ gì — là `updated_by`.
- **`updated_by`, `updated_by_name` (v1.12)** — người sửa **gần nhất** của cột / tuyến / tủ điện, bằng form,
  endpoint ghi chú hay import, cạnh `updated_at` (lúc đó). Chỉ đổi khi một giá trị **thật sự đổi**: lưu form
  không sửa gì hay nạp lại file y hệt không đụng tới. `null` với dữ liệu hệ thống nạp (seed, bộ mock). Chỉ
  người gần nhất, **không** phải lịch sử. Bóng (`fixture`) cũng lưu `updated_by` nhưng `active_fixture` không
  emit (như `updated_at` của nó).
- **`commune_name` (v1.17)** — tên **hiện tại** của xã, cạnh `commune_id`, trên dòng cột / tuyến / mạch / tủ điện (danh sách
  và chi tiết). Đọc lúc trả từ `administrative_unit`, không lưu trên tài sản: đổi tên xã ở `/admin/communes` là mọi dòng đổi
  theo. Luôn có. **Không** có ở lớp bản đồ `/map/…`.
- **`location{lat,lng}`, không GeoJSON** — danh sách phân trang, không phải lớp bản đồ; dùng lại đúng
  khuôn mục 5.4 đã publish cho `GET /faults`.
- **`active_fixture` có trong CẢ danh sách**, không chỉ chi tiết: bảng kiểm kê hiện loại đèn và công
  suất theo từng dòng, nên một cờ boolean sẽ ép gọi thêm một request mỗi cột. `null` khi cột chưa lắp
  bóng; **đúng một bóng** nhờ `ux_fixture_pole_id_active`.
- **`feeder` KHÔNG có `data_source`** — mục 1.6 gắn trường này lên tám thực thể và `Feeder` không
  nằm trong đó. Bịa ra provenance cho thứ không có là để API trả lời một câu hỏi database không trả
  lời được.
- **`has_geometry` thay vì `geom_wkt` trong danh sách** — Nhánh C không khảo sát tuyến cáp nên đa số
  feeder không có hình học; chi tiết mới mang WKT.
- **`pole_count` đếm trong PHẠM VI của người gọi**, không phải tổng thật của tuyến. Đường
  `inter_commune` mang cột của xã khác và query filter giấu chúng; trả tổng thật sẽ thành kênh đo
  dữ liệu xã khác mà không liệt kê được — đúng thứ mục 7 sinh ra để chặn.

#### 5.3.2 Ảnh tài sản — v1.21 `SELF-SIGNED`, APH-1

Mỗi loại có đúng 5 operation; đường dẫn tương đối dưới `/api/v1`:

| Method | Cột | Tủ | Kết quả |
|---|---|---|---|
| POST | `/assets/poles/{pole_id}/photos` | `/assets/cabinets/{cabinet_id}/photos` | multipart một `photo` + UUID khác zero `client_op_id`; 201, replay 200; Location tới collection |
| GET | `/assets/poles/{pole_id}/photos` | `/assets/cabinets/{cabinet_id}/photos` | `{page,page_size,total,items[]}`, thứ tự cũ trước |
| GET | `/assets/poles/{pole_id}/photos/{photo_id}/original` | `/assets/cabinets/{cabinet_id}/photos/{photo_id}/original` | `image/jpeg`, `Cache-Control: no-store` |
| GET | `/assets/poles/{pole_id}/photos/{photo_id}/thumbnail` | `/assets/cabinets/{cabinet_id}/photos/{photo_id}/thumbnail` | `image/jpeg`, `Cache-Control: no-store` |
| DELETE | `/assets/poles/{pole_id}/photos/{photo_id}` | `/assets/cabinets/{cabinet_id}/photos/{photo_id}` | 204, ẩn; gọi lại trên ảnh đã ẩn đúng cha vẫn 204, không audit thứ hai |

Item có `photo_id`, `pole_id` **hoặc** `cabinet_id`, `created_at` (UTC server nhận, không giả làm giờ chụp),
`uploaded_by`, `client_op_id`, `width`, `height`, `byte_count`, `thumbnail_bytes`, `original_url`,
`thumbnail_url`. URL tương đối qua API; không object key/bucket/hash/EXIF.

Giới hạn trong service: 10 ảnh chưa ẩn/tài sản, một file, original ≤16 MiB, toàn request ≤17 MiB,
≤40 triệu pixel. Chỉ JPEG theo magic `FF D8 FF`, không tin MIME/đuôi; original nguyên byte,
thumbnail cạnh dài 320/q80 bỏ EXIF/XMP/IPTC. Dùng Evidence. Client gửi `commune_id`/`data_source` →
400 `SERVER_OWNED_FIELD`; UUID/form sai →400 `VALIDATION_FAILED`, quá bytes →413 `UPLOAD_TOO_LARGE`,
không JPEG →415 `UNSUPPORTED_IMAGE_FORMAT`; object thiếu →503 `STORAGE_OBJECT_MISSING`.

Replay riêng từng loại ảnh, khoá `(uploaded_by,client_op_id)`, hash gồm cha + SHA256 bytes. Khác cha/nội dung
→409 `IDEMPOTENCY_CONFLICT`. Replay ảnh đã ẩn →404, không hồi sinh. Replay được xét trước quota, kể cả khi đủ 10.
Khoá cha chỉ sau decode/storage; đọc lại scope/nguồn, replay/count và save row+audit trong transaction.
Không xoá object để bù khi DB thất bại; reconciliation áp grace 24h. Online-only; thumbnail 320/q80 và UI
còn chờ WP5/WP6 xác nhận; không đặt thêm yêu cầu capture config của khảo sát cho ảnh nhận dạng tài sản.

### 5.4 Sự cố

**`GET /api/v1/faults`** — `[NOT IMPLEMENTED]` (BE-40). Phân trang JSON, **không** GeoJSON. Query:
`bbox, status, severity, fault_type, source_channel, data_source, pole_id, segment_id, cluster_id,
sort (mặc định -priority_score), page, page_size`. `pole_id` nhận **một** giá trị; cột không tồn tại và
cột ngoài phạm vi trả **giống hệt**: `200` + rỗng (kênh dò sự tồn tại bị đóng). Mỗi item:

```
fault_id, pole_id|null, fixture_id|null, segment_id|null, location{lat,lng},
fault_type, fault_status, severity, source_channel, data_source,
priority_score|null, status_confidence (0..1|null), cluster_id|null, detected_at, updated_at,
work_order_id|null, note, reported_by|null
```

Xem `mock-faults.json`. `priority_score` do CV-16 tính, client không sắp lại. `cluster_id` khác null →
FE gộp hiển thị. `work_order_id` **luôn `null`** cho tới BE-21, khoá vẫn có mặt — không xây UI phụ
thuộc nó.

**`GET /api/v1/faults/{fault_id}`** — `implemented` (v1.11, drift N-6). Một sự cố, **đúng hình dạng một item** của
danh sách trên (cùng khoá, cùng giá trị, `location` lấy điểm của cột khi sự cố không có toạ độ). Capability
`ReadFaults`. Không tồn tại **và** ngoài phạm vi xã trả giống hệt: `404 FAULT_NOT_FOUND`, `details.fault_id`. Đây là
màn mà thông báo `fault_reported` mở (mục 5.9).

**`PATCH /api/v1/faults/{fault_id}`** — `[NOT IMPLEMENTED]` (BE-19). Body
`{ fault_status, override_fault_type?, note? }`; sai luồng (mục 3.2) → `409` để FE disable nút trước.

**`POST /api/v1/faults`** — `[NOT IMPLEMENTED]` (BE-41). Kỹ sư hiện trường báo tại chỗ (FM-19). Body:

| Trường | Bắt buộc | Ghi chú |
|---|---|---|
| `client_op_id` | Có | UUID, khử trùng lặp |
| `pole_id` | Không | null khi cột chưa có trong hồ sơ |
| `fixture_id` | Không | Chỉ khi biết rõ bóng |
| `location` | Có khi `pole_id` null | |
| `commune_id` | Có khi `pole_id` null **và** user có nhiều xã | Có pole thì server tra từ pole, client gửi → `400`; không pole và user đúng một xã → lấy từ claim (v1.4, O-10) |
| `fault_type` | Có | không nhận `segment_outage`, `node_offline`, `runtime_decline` |
| `severity` | Không | mặc định `medium` |
| `note` | Có | ≥ 10 ký tự |
| `photo_frame_id` | Không | Ảnh upload trước qua luồng evidence |

Server áp cứng `source_channel = field_report`, `data_source = field`, `fault_status = detected`
(kể cả cán bộ báo), `reported_by` = JWT. `201` item đầy đủ kèm `client_op_id`; trùng → **`200
DUPLICATE_OP`**; `404 POLE_NOT_FOUND`; `400 LOCATION_REQUIRED` / `FAULT_TYPE_NOT_REPORTABLE`.

### 5.5 Phiếu công việc — `implemented` theo drift BE-23 / WO-1…WO-12 và BE-25 (BE-21..BE-25)

> Ba gạch đầu dòng đầu tiên (`GET` / `POST` / `PATCH`) là đặc tả **v1.0**, giữ làm lịch sử. Hình dạng thật của phiếu, luồng trạng
> thái và các endpoint con nằm ở `docs/contract-drift.md` (BE-23, WO-1…WO-12, FR-2, BE-24) — SELF-SIGNED, chờ FW gộp vào đây.


- **`GET /api/v1/work-orders`** — query `wo_status`, `assigned_to`, `segment_id`, phân trang; item theo
  `mock-work-orders.json`: `work_order_id, title, segment_id, cluster_id, fault_ids[], wo_status,
  assigned_to, priority_score, created_at, due_date`.
- **`POST /api/v1/work-orders`** — `{ title, fault_ids[], assigned_to?, due_date? }` → `201`.
- **`PATCH /api/v1/work-orders/{work_order_id}`** — đổi `wo_status`, gán người; luồng: `[OPEN → O-3]`.
- **`POST /api/v1/work-orders/{work_order_id}/evidence`** — `multipart/form-data`: `file` (JPEG theo
  magic bytes), `kind=before|after`, `captured_at`, `lat`, `lng`; sai định dạng → `415
  UNSUPPORTED_IMAGE_FORMAT`. Video bằng chứng: **planned** (v1.7, D-R14) — tới lúc có ticket video,
  endpoint này vẫn chỉ nhận JPEG.
- **`GET /api/v1/work-orders/agenda`** — `implemented` (v1.14, BE-25, SELF-SIGNED). Việc **đêm nay** của **một** kỹ sư hiện
  trường, gom theo tuyến; không phân trang. Capability `ReadWorkOrders`. Query:
  - `night_of?` `YYYY-MM-DD` — vắng = đêm hiện tại theo giờ `Asia/Ho_Chi_Minh`; **trước 12:00 là đêm hôm trước** (ca đêm cắt qua
    nửa đêm, `scheduled_date` là ngày buổi tối). Mốc 12:00 là **tạm**, cấu hình `WorkOrders:Agenda`.
  - `near?` `lat,lng` EPSG:4326 — sai định dạng / ngoài địa cầu / không hữu hạn → `400 VALIDATION_FAILED`.
  - `assigned_to?` — Kỹ sư: vắng, `me` hoặc chính mình; tên người khác → `404 USER_NOT_FOUND`. Vai trò khác: **bắt buộc**
    (vắng → `400`), phải là kỹ sư hiện trường có ít nhất một xã trong phạm vi người gọi, nếu không → `404 USER_NOT_FOUND`.

  Response `{night_of, assigned_to, upcoming_count, groups[]}`; group `{segment_id, segment_name, commune_id, location{lat,lng},
  distance_m, work_orders[]}`; mỗi phiếu = item của `GET /work-orders` cộng `segment_ids[]`, `flags[]`
  (`in_progress | scheduled_tonight | carried_over | unscheduled | overdue`, theo thứ tự này) và `location`.
  - **Phiếu nào:** `assigned` và `in_progress` của người đó. `in_progress` luôn có; phiếu còn lại có trừ khi lịch **sau** đêm này
    — những phiếu đó chỉ đếm vào `upcoming_count`. `open` (chưa giao) và `done` (chờ nghiệm thu) không có.
  - **Mỗi phiếu xuất hiện đúng một lần**, dưới tuyến đầu của nó: tuyến khảo sát đầu tiên, rồi `segment_id` của phiếu, rồi tuyến
    của cột mang sự cố theo thứ tự ID tuyến (cùng thứ tự `GET /work-orders/{id}/poles`). Phiếu không tuyến nào (sự cố không cột,
    không tuyến) → nhóm `segment_id = null` theo xã. `location` của phiếu: vị trí sự cố đầu tiên (của sự cố, thiếu thì của cột),
    không có sự cố thì điểm đầu tuyến; `null` khi tuyến đó thuộc xã ngoài phạm vi người gọi (không lộ hình học).
  - **Thứ tự nhóm:** có `near` → `distance_m` tăng dần (mét EPSG:3405 tới tuyến, hoặc tới `location` khi nhóm không có tuyến);
    không `near` → tuyến theo thứ tự tạo, `distance_m = null`. `location` của nhóm: điểm trên tuyến gần `near` nhất, không có
    `near` thì điểm đầu tuyến. **Trong nhóm:** đang làm, quá hạn, `due_date` tăng dần (không hạn ở cuối), rồi thứ tự tạo.
  - Tuyến của xã ngoài phạm vi người gọi (đường liên xã): `segment_name = null`, `commune_id` và vị trí lấy từ phiếu.
  - Phạm vi xã vẫn áp: Quản lý chỉ quản **một phần** số xã của một kỹ sư thì chỉ thấy phiếu ở các xã của mình — agenda **không** báo
    là đang thiếu phiếu ở xã khác.
  - `distance_m` đo tới **tuyến**, không tới chỗ cần làm: phiếu ở cuối một tuyến dài vẫn "gần" khi kỹ sư đứng đầu tuyến (D-4).
  - Offline: **không** có trong `/sync/bundle` (mục 5.8) — app gom từ gói theo đúng các luật trên.

#### `GET /api/v1/work-orders/{work_order_id}/poles` — mã cột và tuyến, v1.25, WO-POLE-REF (`SELF-SIGNED`)

Phần này chỉ đặc tả **ba khoá mới** trên mỗi item. Phạm vi cột, thứ tự, phân trang và các khoá còn lại giữ nguyên theo drift
WO-12 (và PG-5, GN-6, RG-8). Capability `ReadWorkOrders`.

| Khoá | Kiểu | Ý nghĩa |
|---|---|---|
| `external_ref` | string \| null | Mã của cột. `null` khi cột chưa có mã |
| `segment_external_ref` | string \| null | Mã của tuyến `segment_id`. `null` khi tuyến chưa có mã, cột chưa có tuyến, **hoặc tuyến ngoài phạm vi xã của người gọi** |
| `segment_name` | string \| null | Tên tuyến `segment_id`, để hiển thị khi tuyến chưa có mã. `null` khi cột chưa có tuyến **hoặc tuyến ngoài phạm vi xã của người gọi** |

- Ba khoá **luôn có mặt** trong item; chỉ giá trị mới có thể `null`. Client cũ bỏ qua khoá lạ thì không phải sửa.
- 🔴 **`external_ref` chỉ duy nhất theo `(commune_id, external_ref)`, KHÔNG duy nhất toàn hệ thống** — áp cho cả mã cột lẫn mã
  tuyến. Hai xã có thể dùng cùng một mã. Chỉ dùng để **hiển thị**; định danh, khoá cache và liên kết vẫn là `pole_id` /
  `segment_id`. Item không mang `commune_id`.
- Đường liên xã: cột của người gọi đứng trên tuyến của xã khác vẫn hiện, có `segment_id`, nhưng `segment_external_ref` và
  `segment_name` là `null` (cùng luật với agenda). Client hiển thị `segment_id` trong trường hợp này.
- `/sync/bundle` **không** mang ba khoá này (gói không lồng danh sách cột của phiếu, mục 5.8).

#### Xin hủy / từ chối nhận lịch — v1.19, WO-CANCEL-REQUEST (`SELF-SIGNED`)

Mỹ ủy quyền chốt D-1…D-14 ngày 26/10/2026; nền tạm tới FW kế tiếp, WP5 / WP6 còn phải xác nhận.
Không đổi enum `wo_status`; trạng thái phụ `cancellation_request_status = none | pending | rejected`.

- `POST /api/v1/work-orders/{id}/request-cancellation` — `ExecuteWorkOrders`, body `{ "reason": "Xe hỏng" }`.
  Chỉ kỹ sư đang được giao, phiếu `assigned` (inspection / repair / survey), `none|rejected → pending`.
- `POST /api/v1/work-orders/{id}/reject-cancellation` — `ManageWorkOrders`, body `{ "reject_reason": "Vui lòng tiếp tục" }`.
  Chỉ khi `pending → rejected`; giữ nguyên trạng thái phiếu, người được giao và ngày.
- Cả hai trả `200 WorkOrderDetail`. Lý do bắt buộc, trim rồi dài **1…500 ký tự UTF-16**; thiếu/null/trắng/quá dài →
  `400 VALIDATION_FAILED`. Sai cạnh, kể cả xin/bác lặp → `409 INVALID_STATE_TRANSITION`;
  race → `409 CONCURRENT_MODIFICATION`, hoặc `404 WORK_ORDER_NOT_FOUND` khi mất quyền thấy phiếu sau giao lại.
  Ngoài xã / kỹ sư không được giao → `404`; sai capability → `403 ROLE_FORBIDDEN`.
- Item, detail, agenda và work order trong bundle đều thêm đủ năm trường: `cancellation_request_status` (mặc định `none`),
  `cancellation_request_note`, `cancellation_requested_at`, `cancellation_reject_note`, `cancellation_rejected_at`.
  Bốn trường sau nullable, thời điểm server ISO UTC `Z`; mọi người đọc được phiếu đọc được lý do. Trường do server quản lý.
  `pending` có note/at, chưa có reject note/at; `rejected` có đủ bốn; `none` có bốn trường null. Audit giữ lịch sử các vòng xin/bác/reset.
- `GET /work-orders?cancellation_request_status=pending` — một giá trị, vắng = tất cả; sai → `400`.
  AND với các filter hiện có, giữ phân trang/sort. Badge lấy `total` pending, không dùng unread count và không giới hạn ngày
  nếu cần đếm cả phiếu tương lai / không ngày. Polling 30–60 s khi app mở (mục 5.9), không realtime.
- `allowed_actions` của detail thêm `request_cancellation` cho người được giao ở `assigned`, chưa pending;
  `reject_cancellation` cho Quản lý khi pending. Pending vẫn có `start`; không có action approve mới.
- Duyệt qua `/assignee` đổi người hoặc `/cancel` hiện có. Bỏ giao, đổi người, cancel, start, complete, verify reset **đủ năm trường**;
  PATCH chỉ reset khi `scheduled_date` hoặc `due_date` thật đổi (kể cả đặt/xóa null). Dời lịch = yêu cầu **hết hiệu lực**,
  không phải duyệt hủy. Assign cùng người, PATCH ngày giống cũ, đổi title/vật tư giữ yêu cầu. Tạo/follow-up mới luôn `none`.
- **Giao lại kèm ngày khác (v1.20, drift CR-7):** `PUT /work-orders/{id}/assignee` nhận thêm `scheduled_date` và `due_date` **tuỳ chọn**
  (`YYYY-MM-DD`; vắng = giữ, `null` = xoá; cùng luật với `PATCH`, `scheduled_date` sau `due_date` → `400`). Đổi người và đổi ngày là **một** thao tác,
  **một** audit `reassigned` (trước / sau mang cả ngày) và mỗi người một thông báo (kỹ sư mới: `work_order_assigned` đã mang hạn mới, không thêm `rescheduled`).
  Ngày sai → `400`, không đổi gì (kể cả người được giao). Kèm `assigned_to: null` (bỏ giao) → `400`. Cùng người + ngày thật đổi = dời lịch như `PATCH`
  (audit `details_changed`, thông báo `rescheduled`, hết hiệu lực yêu cầu hủy). Không đổi gì khi thiếu cả hai trường — client cũ không bị ảnh hưởng.
- Không cooldown; sau bác được xin lại ngay. Thao tác từ màn hình cũ tác động lên **yêu cầu hiện tại**: xmin chỉ xử lý race đang chạy,
  không ngăn vòng xin → bác → xin mới rồi bấm bác từ màn hình cũ. WP5/WP6 nên tải lại trước quyết định; không hứa điều kiện version client.
- **Online-only:** không có sync op mới. WP6 có thể lưu nháp lý do, hiển thị chưa gửi; không đưa vào `/sync/push`.
  Đẩy start đang chờ trước rồi đánh giá xin; server đã `in_progress` sẽ từ chối. Start sau pending làm hết hiệu lực yêu cầu.
  Op lạ không tạo `BLOCKED_BY_EARLIER_OP` cho các thao tác sau. Bundle chỉ là bản chụp tại `generated_at`.

### 5.6 IoT, sweep, ảnh — `[NOT IMPLEMENTED]`

**v1.21 (phần trạng thái mạch đã hiện thực, FPS-1):** `control_mode` (`on | off | auto`) là
chế độ **thiết bị báo lại**, đi cùng `mode_reported_at`, không phải phép đo điện và không phải lệnh mong muốn.
`power_state` hiện luôn `unknown` đến khi ingest telemetry đo điện được kiểm chứng. Có dòng tải khác có điện áp;
nghĩa on/off, sensor từng relay, freshness, ngưỡng và mapping khi nối lại còn chờ firmware/BE2 (FPS-1).


- **`GET /api/v1/iot-nodes`** — `bbox` bắt buộc → `FeatureCollection`; `properties` theo
  `mock-iot-nodes.geojson`: `node_id, node_role, node_status, pole_id, segment_id, battery_pct,
  last_report_at` (BE-14).
- **`GET /api/v1/sweeps`** — `sweep_id, started_at, ended_at, segment_ids[], frame_count, coverage_pct,
  processing_status, data_source` (BE-17). Enum `processing_status`: `[OPEN → O-4]`.
- **`GET /api/v1/frames/{frame_id}/thumbnail`** — JPEG, **proxy qua API, không presigned** (phạm vi
  địa bàn áp cho ảnh như cho hàng); kích thước 320 px cạnh dài / q80 là **tạm**: `[OPEN → O-4]` (BE-15).
- **Video khảo sát đêm — planned** (v1.7, D-R14). Phiếu v1.2 cho Kỹ sư hiện trường quay video liên tục;
  hiện chỉ frame JPEG được nhận. Hướng đề xuất: upload thẳng MinIO bằng presigned URL, sync khi có mạng;
  tách frame ở server hay trên máy chốt ở ticket video (cùng WP6).
- **Điều khiển đèn ON / OFF / AUTO — chưa đặc tả** (v1.7, D-R7). Chỉ trên **thiết bị chiếu sáng được hỗ
  trợ (testbed demo)**: mô hình đèn LED tự dựng, **không** lưới chiếu sáng của xã. Chỉ thiết bị có
  `supports_remote_control = true` nhận lệnh — thiết bị ngoài thực địa luôn `false`. Capability
  `ControlLighting` = Quản lý; mọi lệnh ghi audit. Cột và endpoint thuộc ticket device registry.

### 5.7 Số đo lux — `implemented`

Một trong các nguồn ground truth cho RQ1; CV-12 đối chiếu với phân loại của hệ thống. ⚠️ **Số đọc TƯƠNG
ĐỐI** (v1.7, D-R15; v1.23): `lux_value` là số đọc cảm biến ánh sáng của **điện thoại** hoặc của **máy đo cầm
tay** (module ESP32 của nhóm, qua Bluetooth, `meter_model = "LuxMap_ESP32"`), theo quy trình cố định — cùng
thiết bị, cùng app, cùng tư thế đo. **Chỉ so số đo cùng `meter_model`**: số điện thoại và số máy đo cầm tay
không so với nhau được. Chỉ dùng để so giữa các cột và giữa các đêm; **không** phải giá trị
lux tuyệt đối, **không** dùng để đánh giá đạt/không đạt chuẩn chiếu sáng.

**Hai loại số đo (v1.24, D-R29, LUX-BASELINE).** Số đo **có `protocol`** là số đo **đứng yên, ngay dưới đầu đèn,
trên sào độ cao cố định**: server kiểm quy trình lúc nhận và **chấm** nó khi Quản lý quyết định ảnh cột đi kèm (chỉ
ở phiếu **khảo sát**). Số đo **không có `protocol`** (máy đo cầm tay đối chứng, số đo cũ) là **đối chứng**: lưu như
trước, **không** bao giờ được chấm hay vào baseline.

**`POST /api/v1/lux-readings`**

```json
{ "client_op_id": "uuid", "pole_id": "POLE-0047", "measured_at": "2026-10-02T19:42:00Z",
  "photo_id": "PPH-000123", "lux_value": 12.4, "meter_model": "LuxMap_ESP32", "data_source": "field", "note": "..." }
```

| Trường | Bắt buộc | Ghi chú |
|---|---|---|
| `client_op_id` | Có | UUID, khử trùng lặp |
| `pole_id` | Có | Bộ hiệu chuẩn cũng là cột thật |
| `measured_at` | Có | ISO 8601 UTC `Z` |
| `photo_id` | Không | (v1.23) Ảnh hoặc clip cột (`PPH-…`) mà số đo đi kèm. Phải là ảnh **còn hiệu lực** (chưa rút), **trong phạm vi**, **cùng `pole_id`**, chưa gắn số đo nào: không thấy → `404 POLE_PHOTO_NOT_FOUND`; khác cột → `400 PHOTO_POLE_MISMATCH`; đã gắn → `409 PHOTO_LUX_ALREADY_LINKED`. Mỗi ảnh tối đa **một** số đo. Không gửi → như trước v1.23. Rút ảnh sau đó **không** xoá số đo và giữ nguyên liên kết |
| `lux_value` | Có | Số đọc tương đối, số thực, không âm, **hữu hạn** (NaN/Infinity → `400`); không có trần. Trên 200 server chỉ log cảnh báo và vẫn lưu — đó là **kiểm tra hợp lệ dữ liệu thô**, không mang nghĩa trắc quang |
| `data_source` | Có | Đo ngoài thực địa → `field`; đo trên testbed → `calibration_rig` (mục 1.6) |
| `meter_model` | Không | Model **thiết bị đo** như app đọc được từ thiết bị (điện thoại, hoặc module ESP32 của nhóm — dữ liệu thật mang `ESP32C3_LUX`; v1.24 bỏ giá trị cố định `LuxMap_ESP32`, drift LUX-BASELINE-5). Không bắt buộc nhưng client **nên luôn gửi** — thiếu nó thì không tách được số đo theo thiết bị |
| `protocol` | Không | (v1.24) Quy trình đo đứng yên: `samples[]` (mẫu thô của cửa sổ đo, theo thứ tự đo), `sensor_height_m`, `module_id` (nhãn dán trên module), `module_firmware_version_id` (tuỳ chọn, id registry BE-34, không kiểm), `optical_filter_transmittance` (tuỳ chọn, chỉ khi thử tấm lọc ND, 0 < x ≤ 1). Server tính trung vị và độ dao động `(max − min) / trung vị`. Kiểm theo cấu hình `LuxProtocol` (mặc định: cao 1,0 m ± 0,05 m; ≥ 5 mẫu; dao động ≤ 0,05; `lux_value` = trung vị ± 1%): lệch độ cao → `400 LUX_PROTOCOL_MISMATCH`; thiếu mẫu / dao động quá → `400 LUX_WINDOW_UNSTABLE`; `lux_value` ≠ trung vị → `400 LUX_SAMPLES_MISMATCH`. App báo kỹ sư **đo lại tại cột** |
| `note` | Không | |
| `lux_id`, `commune_id` | **Cấm** | Server sở hữu → `400 SERVER_OWNED_FIELD`; `commune_id` tra từ cột |

`measured_by` = user trong JWT, lưu FK, **không emit**. `201` kèm `lux_id`; trùng `client_op_id` →
**`200`** bản ghi đã có; `404 POLE_NOT_FOUND` (cả khi ngoài phạm vi). Thứ tự kiểm: `client_op_id` trùng → cột →
`protocol` → ảnh. Ảnh **đã được Quản lý quyết định** → `409 POLE_PHOTO_ALREADY_DECIDED` (v1.24): gửi lux **ngay khi
upload ảnh xong**, trước khi Quản lý duyệt. Response: `lux_id, client_op_id, pole_id, photo_id, measured_at, lux_value,
meter_model, data_source, note, protocol, evaluation` (`photo_id`, `protocol`, `evaluation` luôn có mặt, `null` khi
không có); hai `GET` bên dưới trả cùng các khoá. `POST /sync/push` loại `lux_reading` kiểm y hệt.

- `protocol` (response) = `{sensor_height_m, module_id, module_firmware_version_id, optical_filter_transmittance,
  window_spread, sample_count}`; mẫu thô giữ ở server.
- `evaluation` = `{classified_as, baseline_ratio, baseline_value, baseline_member_count, dim_threshold_ratio,
  dim_evaluation_eligible, expected_ratio, reason_codes[], evaluated_at}` — **tính ở backend**, client không tự tính.
  `null` cho tới khi Quản lý quyết định ảnh, và luôn `null` với số đo đối chứng.

**Chấm số đo đứng yên (v1.24).** Lúc Quản lý **xác nhận** ảnh cột ở phiếu khảo sát mà ảnh có số đo `protocol`:

| Nhãn ảnh | Baseline của cột (chỉ gồm các **đêm trước**) | `classified_as` | `reason_codes` |
|---|---|---|---|
| OFF | — | `out` | `cv_off` |
| ON | chưa có | `normal` | `baseline_missing` — **không** phản bác được `dim` đang có |
| ON | có nhưng không ổn định (CV thành viên > 0,10) | `normal` | `baseline_unstable` |
| ON | có, ổn định | `dim` nếu tỉ lệ < `dim_threshold_ratio`, ngược lại `normal` | `brightness_evaluated` |

Thêm `optical_filter` khi thử tấm lọc ND: có `expected_ratio` = độ truyền, nhưng **không** đổi trạng thái cột,
**không** sinh sự cố, **không** vào baseline. Kết luận `brightness_evaluated` **đổi trạng thái cột** (kể cả `dim` →
`normal`) theo luật "chỉ quan sát mới hơn mới áp"; `dim` sinh sự cố `lamp_dim` **`confirmed`** (`cv`, hoặc
`field_report` khi kỹ sư đổi nhãn AI), không trùng sự cố `lamp_dim` đang mở; sự cố **không** tự đóng khi đèn sáng lại.

**Baseline đứng yên.** Trung vị **cộng dồn** các số đo `normal`, không tấm lọc, cùng `data_source` với cột, đo sau
ngày lắp bóng hiện tại; **mỗi cột mỗi đêm khảo sát tối đa một** (đêm = ngày giờ VN của thời điểm lùi 12 giờ; lấy số đo
được quyết định trước). Đủ 3 đêm mới có baseline; nên từ đêm thứ 4 mới chấm được `dim`. Làm lại từ đầu khi thay bóng
hoặc đổi `module_id` / độ cao cấu hình. Baseline đứng yên **tách hẳn** khỏi baseline của sweep (§5.2).

**Ảnh cột hiện số đo (v1.23).** Mọi response `PolePhotoItem` (`/work-orders/{id}/pole-photos…`, kể cả clip) có
thêm `lux_id`, `lux_value`, `lux_measured_at` — số đo gắn **bằng `photo_id`**, đọc lúc trả (không phải bản chụp
lúc upload); `null` khi chưa gắn. Server **không** ghép theo thời gian. **v1.24** thêm `lux_classified_as`,
`lux_baseline_ratio`, `lux_reason_codes` — kết luận ở trên, `null` khi chưa chấm.

**Chi tiết cột (v1.24).** `GET /map/poles/{id}` thêm `stationary_luminance_baseline{value, member_count, member_cv,
stable, computed_at}|null` (baseline đứng yên mới nhất của bóng hiện tại) và `stationary_luminance_history[]` (30 kết
luận gần nhất, cũ trước: `lux_id, photo_id, measured_at, lux_value, baseline_ratio, classified_as, dim_threshold_ratio,
expected_ratio, reason_codes`). `luminance_history` / `luminance_baselines` của sweep **không đổi**.

**`GET /api/v1/lux-readings/poles/{poleId}`** — chuỗi của một cột, sắp `measured_at` tăng dần, **có phân
trang** (một cột rig tích hàng trăm điểm). **Đổi đường dẫn ở v1.3 (BREAKING)** — đường cũ
`/poles/{id}/lux-readings` trả 404.

**`GET /api/v1/lux-readings`** — query `pole_id, from, to, data_source, page, page_size`. `from`/`to`
là biên **đóng** hai đầu; thiếu hậu tố `Z` được đọc là UTC. Mỗi item kèm
`nearest_luminance{baseline_ratio, classified_as, observed_at}|null` — điểm `luminance_history` gần
nhất theo **thời gian** ±48 giờ của cùng cột, ghép ở server. ⚠️ **Hiện luôn `null`** cho tới khi BE-17
tạo `luminance_history` — khác với "không có điểm trong ±48 giờ"; CV-12 không phân biệt được hai ca
qua API. Nợ có chủ: BE-15/BE-17.

### 5.8 Đồng bộ offline — `/api/v1/sync` — `implemented` (v1.13, BE-43)

Ảnh tài sản APH-1 là **online-only**: chưa có gallery/bytes trong bundle và không có sync op ảnh.
Upload lỗi hoặc chưa gửi không chặn `work_order_complete`; retry HTTP bằng `client_op_id` không cam kết
queue/capture offline của mobile. WP6 cần offline gallery phải đặc tả ticket riêng.


Cho **Kỹ sư hiện trường** làm việc ở chỗ không có sóng: tải **gói dữ liệu** trước khi đi, xếp các thao tác
vào **hàng chờ** trên máy, đẩy lên khi có mạng. Capability **`SyncOffline`** = chỉ `field_engineer` (mục 2).
Ảnh và clip **không** đi qua đây — dùng endpoint riêng (đã khử trùng lặp theo `client_op_id`); **tải ảnh lên
trước rồi mới đẩy hàng chờ** (báo xong phiếu sửa chữa cần ảnh `after`, mục 5.5).

**`GET /api/v1/sync/bundle`** — `?segment_id=…&segment_id=…` (lặp được, tối đa **20**). Vắng `segment_id` =
mọi tuyến của các phiếu **đang mở giao cho người gọi** (`assigned`, `in_progress`): tuyến của phiếu, tuyến khảo
sát, tuyến của sự cố trong phiếu và của cột mang chúng. Tuyến không tồn tại / ngoài phạm vi → `404
ASSET_NOT_FOUND`. **Luôn là bản chụp ĐẦY ĐỦ**, không có delta: gửi `since` → `400 VALIDATION_FAILED`; client
**thay** cache của các tuyến đó (cột bị xoá, phiếu giao cho người khác, xã bị gỡ tự biến mất). Đọc trong một
giao dịch `REPEATABLE READ`.

```jsonc
{ "generated_at": "2026-10-06T12:00:00Z",
  "segment_ids": ["SEG-003"],                 // phạm vi thật đã đóng gói
  "segments": { "type": "FeatureCollection", "features": [ … ] },   // properties như GET /map/segments
  "poles":    { "type": "FeatureCollection", "features": [ … ] },   // properties như GET /map/poles + "note"
  "open_faults": [ … ],                       // item như GET /faults, chỉ sự cố mở, thứ tự mặc định
  "work_orders": [ … ] }                      // phiếu mở CỦA NGƯỜI GỌI chạm các tuyến này, dạng CHI TIẾT
```

Phiếu dạng **chi tiết** (có `faults[]`, `allowed_actions[]`) vì offline cần chúng. Thứ tự cột dọc đường của một
phiếu vẫn lấy ở `GET /work-orders/{id}/poles` lúc có mạng — gói không lồng lại.

**`POST /api/v1/sync/push`** — `{ "operations": [ { "client_op_id": "uuid", "op_type": "…", "payload": { … } } ] }`,
**1–100** thao tác. Áp **theo thứ tự gửi**, mỗi thao tác một đơn vị ghi riêng, **qua đúng service của endpoint
gốc** (cùng kiểm tra, cùng audit, cùng thông báo). Mỗi thao tác **còn được kiểm capability của chính nó**
ngoài `SyncOffline`.

| `op_type` | `payload` | Capability | Khử trùng lặp |
|---|---|---|---|
| `fault_report` | body của `POST /faults` (mục 5.4); `client_op_id` lấy từ thao tác — gửi kèm khác giá trị → rejected | `ReportFaults` | cột `fault.client_op_id` — **chung khoá** với `POST /faults` |
| `lux_reading` | body của `POST /lux-readings` (mục 5.7), cùng luật | `RecordLuxReading` | cột `lux_reading.client_op_id` |
| `pole_note` | `{pole_id, note, base_note?}` — `note` như `PUT /assets/poles/{id}/note`; `base_note` = ghi chú client **đã thấy** (`null` = chưa có) | `EditPoleNotes` | bảng `sync_operation` |
| `work_order_start` | `{work_order_id, performed_at?}` | `ExecuteWorkOrders` | bảng `sync_operation` |
| `work_order_complete` | `{work_order_id, report_note, materials_used?, fault_outcomes?, performed_at?}` — như `POST /work-orders/{id}/complete` | `ExecuteWorkOrders` | bảng `sync_operation` |

- **`performed_at?`** — lúc thật sự bắt đầu / báo xong, cho bước gửi muộn; mặc định giờ server; tương lai quá
  5 phút hoặc sớm hơn lúc được giao (start) / lúc bắt đầu (complete) → `VALIDATION_FAILED`. Ghi vào
  `started_at` / `completed_at`; audit và `updated_at` vẫn là giờ server nhận. Không gửi `performed_at` mà giờ
  server còn sớm hơn mốc trước (mốc đó đặt trước tối đa 5 phút) → ghi bằng mốc trước, không bao giờ
  `completed_at < started_at`. **Cũng nhận ở endpoint gốc**
  `POST /work-orders/{id}/start` (body tuỳ chọn `{performed_at?}`) và `…/complete`.
- **`base_note`** — so theo **nội dung**, không theo giờ: ghi chú hiện tại khác → **conflict `NOTE_CHANGED`**,
  không ghi, `server_state` là dòng cột hiện tại. Không gửi `base_note` = ghi đè như endpoint gốc.

**Response `200`** (cả khi có xung đột / bị từ chối — các thao tác đã áp là đã ghi thật):

```jsonc
{ "applied":   [ { "client_op_id": "…", "op_type": "fault_report", "id": "FAULT-0042", "replayed": false } ],
  "conflicts": [ { "client_op_id": "…", "op_type": "work_order_start", "reason": "INVALID_STATE_TRANSITION",
                   "message": "…", "server_state": { …chi tiết phiếu… } } ],
  "rejected":  [ { "client_op_id": "…", "op_type": "pole_note",
                   "error": { "code": "VALIDATION_FAILED", "message": "…", "details": { "field": "note" } } } ] }
```

- **`applied`** — đã áp; `id` = sự cố / số đo / cột / phiếu. `replayed = true`: `client_op_id` này **đã áp
  trước đó**, không ghi gì mới. Gửi lại cả lô là an toàn.
- **`conflicts`** — trạng thái server khác với thao tác (409 của endpoint gốc), hoặc thứ đó không còn với người
  gọi (404): **server thắng**, không ghi; `reason` = mã lỗi endpoint gốc sẽ trả; `server_state` = phiếu (chi
  tiết) / dòng cột kiểm kê như hiện tại, `null` khi người gọi không còn thấy.
- **`rejected`** — bản thân thao tác sai, cần người xem: `VALIDATION_FAILED` (gồm `op_type` lạ),
  `ROLE_FORBIDDEN`, `IDEMPOTENCY_CONFLICT` (`client_op_id` đã dùng cho thao tác **khác** — kể cả khác loại; hai
  yêu cầu **đồng thời** dùng chung khoá cho hai loại khác nhau có thể cùng được áp, mỗi loại vẫn chỉ một lần), và
  **`BLOCKED_BY_EARLIER_OP`** — thao tác sau trên **cùng** phiếu / cột của một thao tác đã conflict hay bị từ
  chối trong lô này, không được thử (`details.blocked_by`).
- **`400`** chỉ khi **vỏ** sai: thiếu `operations`, quá 100, `client_op_id` thiếu / không phải UUID / trùng
  trong cùng lô.

### 5.9 Thông báo trong ứng dụng — `/api/v1/notifications` — `implemented` (v1.10, BE-27)

**v1.19 (WO-CANCEL-REQUEST):** thêm `work_order_cancellation_requested` (entity `work_order`) tới mọi Quản lý
đang hoạt động, đã đặt mật khẩu và phủ **xã neo** của phiếu; `work_order_cancellation_rejected` tới kỹ sư được giao.
Lý do tiếng Việt trong thông báo; title/body cắt an toàn 200/1000 ký tự. Không có Quản lý phù hợp vẫn lưu pending + audit,
không fallback vai khác. Thông báo và audit lưu cùng giao dịch nghiệp vụ; bên thua race không để lại dòng.
Giao lại/hủy/dời lịch dùng thông báo hiện có. Polling 30–60 s, không cam kết push tức thời.

Mỗi thông báo là **của một người**. Server sinh khi sự kiện xảy ra, **trong cùng giao dịch** với thay đổi
đó: thao tác thất bại hay thua tranh chấp thì không có thông báo. Client **polling**: gọi
`unread-count` mỗi 30–60 giây khi app mở, tải danh sách khi người dùng mở chuông. Một kênh push (Firebase)
thêm sau sẽ đọc cùng dữ liệu — bốn endpoint này giữ nguyên.

| Endpoint | Request | Response |
|---|---|---|
| **`GET /api/v1/notifications`** | `?unread_only=true\|false&page=&page_size=` (≤ 200) | `200 {page, page_size, total, unread_count, items[]}` — mới nhất trước |
| **`GET /api/v1/notifications/unread-count`** | — | `200 {unread_count}` |
| **`POST /api/v1/notifications/{notification_id}/read`** | — | `204`; gọi lại không đổi `read_at`; của người khác / không tồn tại → `404 NOTIFICATION_NOT_FOUND` |
| **`POST /api/v1/notifications/read-all`** | — | `204` |

```json
{ "notification_id": "NTF-000123", "type": "work_order_assigned",
  "title": "Bạn được giao phiếu sửa chữa WO-0042", "body": "WO-0042 — Thay bóng tuyến Long Phước 2. Hạn 12/10/2026.",
  "entity_type": "work_order", "entity_id": "WO-0042", "created_at": "2026-10-05T08:00:00Z", "read_at": null }
```

- **`title` / `body` do server soạn sẵn bằng tiếng Việt** và là **bản chụp lúc xảy ra**: đổi tên phiếu sau
  đó không sửa thông báo cũ. Client hiển thị nguyên văn; dùng `type` để chọn biểu tượng, `entity_type` +
  `entity_id` để mở màn tương ứng (`work_order` → `GET /work-orders/{id}`, `survey_sweep` → `GET /sweeps/{id}`,
  `fault` → `GET /faults/{id}`, mục 5.4, từ v1.11). Endpoint
  đó tự quyết quyền xem — phiếu đã giao cho người khác có thể là 404.
- **Phạm vi:** mọi vai trò chỉ đọc thông báo của chính mình, trong các xã của claim. Người bị chuyển khỏi
  xã thôi thấy thông báo của xã đó, theo cùng luật 60 phút của token (mục 2).
- **Không báo cho chính người gây ra sự kiện.** "Quản lý của xã" = tài khoản `manager` đang hoạt động
  (không khoá, đã đặt mật khẩu) được gán **đủ mọi xã** của sự kiện.

| `type` | Khi nào | Ai nhận | `entity_type` |
|---|---|---|---|
| `work_order_cancellation_requested` | Kỹ sư xin hủy / từ chối lịch assigned | Quản lý phủ xã neo | `work_order` |
| `work_order_cancellation_rejected` | Quản lý bác yêu cầu pending | Kỹ sư đang được giao | `work_order` |
| `work_order_assigned` | Tạo phiếu có người được giao; giao; giao lại | Kỹ sư **mới** được giao | `work_order` |
| `work_order_unassigned` | Bỏ giao; giao lại cho người khác | Kỹ sư **cũ** | `work_order` |
| `work_order_rescheduled` | Đổi `due_date` / `scheduled_date` (đổi tên phiếu thì không) | Kỹ sư được giao | `work_order` |
| `work_order_returned` | Quản lý trả phiếu (body có lý do) | Kỹ sư được giao | `work_order` |
| `work_order_cancelled` | Huỷ phiếu đang có người giữ (body có lý do) | Kỹ sư được giao | `work_order` |
| `work_order_completed` | Kỹ sư báo xong, chờ nghiệm thu | Quản lý của xã | `work_order` |
| `work_order_verified` | Quản lý nghiệm thu | Kỹ sư được giao | `work_order` |
| `survey_returned` | Duyệt khảo sát: trả về (body có lý do) | Người **đang** giữ phiếu, và kỹ sư đã quay nếu khác người | `survey_sweep` |
| `survey_ready_for_review` | Xử lý khảo sát xong, chờ duyệt | Quản lý có **đủ mọi xã** của lượt khảo sát | `survey_sweep` |
| `survey_processing_failed` | Xử lý thất bại hẳn (thử lại giữa chừng không báo; body có mã lỗi) | Kỹ sư đã quay + Quản lý như trên | `survey_sweep` |
| `fault_reported` | Kỹ sư báo sự cố tại chỗ (mục 5.4, `POST /faults`) | Quản lý của xã | `fault` |

Danh sách `type` sẽ **thêm** giá trị (quá hạn, thiết bị mất kết nối — cùng BE-26); client gặp giá trị lạ thì
vẫn hiển thị `title`/`body` với biểu tượng mặc định, **không** lỗi.

---

## 6. Việc BE phải khớp

1. Bảng/cột `snake_case` thường, không quote. 2. `TIMESTAMPTZ` với `DateTimeKind.Utc`.
3. `geometry(Point|LineString, 4326)` + GIST; bbox dùng `ST_Intersects` với index, không quét bảng.
4. bbox < 500 ms với 2000 cột. 5. Enum chuỗi thường. 6. ID bằng sequence + `luxmap_format_id`.
7. `data_source` trên tám entity (mục 1.6). 8. `client_op_id` khử trùng lặp: `POST /faults`,
`POST /lux-readings`, `POST /sync/push` — trùng trả **200**. 9. Bộ hiệu chuẩn là `RoadSegment` thật.
10. Mọi cột `double precision` đo được có CHECK hữu hạn (`<> 'NaN'`, `<> 'Infinity'`).

## 7. Chưa chốt (chưa chặn FE)

Phạm vi claim `commune_ids` đã chốt ở v1.22 (ACCT-1), xem mục 2 và 4.9: giữ kiểu mảng,
mỗi tài khoản không phải Quản trị đúng một xã; Quản trị `["*"]`, không có dòng gán xã.

Vector tile khi vượt ~5000 cột; realtime khi sweep xong (giai đoạn 1 polling). (Lưu ảnh dài hạn đã
chốt ở v1.7 — mục 3.3.)

## 8. Bộ mock FO-26 và việc FE làm được ngay

`mocks/`: **103 cột** (70 `normal` / 10 `dim` / 16 `out` / 7 `unknown`), cụm lỗi cả đoạn trên `SEG-003`,
**12 IoT node**, `POLE-0047` (`dim`, `NODE-047`, runtime suy giảm 18 đêm — v1.6 đổi cột này sang `grid`, chuỗi runtime giữ nguyên). Mock đã khớp bảng
prefix mục 1.2 từ 18/09/2026 (`NODE-047`, `SWP-001..030`, `FRM-088213`, `USR-004`; bỏ `supplier`) —
**WP5/WP6 phải kéo lại**. Việc FE làm được ngay: map shell MapLibre + 4 file mock; symbology 4 màu + icon `has_iot_node`/`near_sensitive_poi`; cluster ở zoom xa; panel chi tiết với 2 biểu đồ
(`baseline_ratio` + ngưỡng, `runtime_hours`); state map vào URL; bảng lỗi theo `priority_score`;
highlight `SEG-003`.

## 9. Open items

| O | Nội dung | Owner | Hạn |
|---|---|---|---|
| **O-1** | Tên tuyến `segment_name` BE ≠ FE (`SEG-001..003`) — cần người biết địa bàn | Thịnh/Ngọc | FW kế tiếp |
| **O-2** | Capability cho sweep/frame + review session (BE-15/17), fault (BE-19/41), work order + lịch làm việc (BE-21/24) — theo luật danh sách vai trò của mục 2 (v1.7) | Dylan + WP5/WP6 | cùng ticket, trước khi hiện thực |
| **O-3** | Máy trạng thái `wo_status` (BE-22) | Dylan | trước BE-21 |
| **O-4** | Enum `processing_status` của sweep; kích thước thumbnail (320/q80 tạm) | Dylan + WP5 | FW kế tiếp, trước W6 |
| ~~O-5~~ | ~~Hình dạng `sync/bundle` / `sync/push`~~ → **hiện thực ở v1.13** (mục 5.8, BE-43), SELF-SIGNED — WP6 xác nhận ở FW kế tiếp | Dylan + WP6 | FW kế tiếp |
| **O-6** | `feeder_id` cho 103 cột mock: file gán riêng `mocks/mock-pole-feeders.csv` (D-7) — cần người biết mạch điện; chặn RQ2/CV-15 | Dylan + FO | trước BE-13 |
| **O-7** | FK ghép `(feeder_id, commune_id)` (D-10) — ticket riêng trước BE-13; tới lúc đó mọi đường ghi phải gọi kiểm cùng xã | BE1 | trước BE-13 |
| **O-8** | Thư viện Redocly `license` cho spec; server staging/prod trong `servers` | Dylan | khi có |
| **O-9** | `data_source` của telemetry **thật** từ thiết bị IoT trên testbed: `calibration_rig` hay giá trị mới — không được là `field` (v1.7, D-R10) | Dylan | trước IoT ingest |

## 10. Changelog

| Phiên bản | Ngày | Người quyết | Thay đổi |
|---|---|---|---|
| v1.28 | 21/12/2026 | **Mỹ (Dylan)** · `SELF-SIGNED` · đề xuất WP6 | **PG-25-FLAG** (drift PG-25-FLAG-1…4; thay PG-25 ngày 20/12). **Thêm** `captured_before_order` (bool, luôn có) vào mỗi phần tử `pole_locations[]` và `pole_lamp_reports[]` của `WorkOrderDetail`. **Đổi hành vi:** `POST /work-orders/{id}/complete` của phiếu `pole_gps_update` (và op `work_order_complete` của `/sync/push`) không còn trả 400 khi `captured_at` trước 00:00 (Asia/Ho_Chi_Minh) của ngày tạo phiếu — nhận và gắn cờ; `captured_at` tương lai vẫn 400. Cờ không chặn `verify`. Một migration (cột `work_order_pole_target.reported_before_order`). Số v1.26 và v1.27 đã dùng ở `gen_consolidated_spec.py` (DEVICE-WARRANTY, REPORT-PERIOD) nhưng chưa vào bản hợp nhất này. WP5 chưa được báo |
| v1.25 | 01/12/2026 | **Mỹ (Dylan)** · `SELF-SIGNED` · đề xuất WP6 (Thịnh) | **WO-POLE-REF** (mục 5.5; drift WPR-1…WPR-4). **Thêm** `external_ref`, `segment_external_ref`, `segment_name` (đều string \| null) vào mỗi item của `GET /work-orders/{id}/poles`. `external_ref` chỉ duy nhất theo `(commune_id, external_ref)`. Tuyến ngoài phạm vi xã → mã và tên `null`. Chỉ thêm, không migration, không đổi capability / số operation. WP5 chưa được báo; nền tạm tới FW |
| v1.24 | 26/11/2026 | **Mỹ (Dylan)** · `SELF-SIGNED` | **LUX-BASELINE** (D-R29; drift LUX-BASELINE-1…6). **Thêm** `protocol` tuỳ chọn ở `POST /lux-readings`, `protocol` + `evaluation` ở response của ba endpoint lux; `lux_classified_as` / `lux_baseline_ratio` / `lux_reason_codes` trên `PolePhotoItem`; `stationary_luminance_baseline` / `stationary_luminance_history` ở `GET /map/poles/{id}`; mã `LUX_PROTOCOL_MISMATCH`, `LUX_WINDOW_UNSTABLE`, `LUX_SAMPLES_MISMATCH` (400), ghi `POLE_PHOTO_ALREADY_DECIDED` (409) vào bảng. **Đổi hành vi:** gắn lux vào ảnh đã quyết → 409; quyết định ảnh ON có số đo `protocol` chấm được `normal`/`dim` và sinh `lamp_dim`. **Diễn đạt lại** `meter_model` (bỏ giá trị cố định `LuxMap_ESP32`). Một migration (4 bảng mới bất biến, 5 cột mới ở `lux_reading`, nới CHECK `fault`). Chỉ thêm khoá — client cũ không đổi. Chạm bề mặt API, ký một mình → **chưa ổn định cho tới FW kế tiếp xác nhận** |
| v1.23 | 24/11/2026 | **Mỹ (Dylan)** · `SELF-SIGNED` | **LUX-PHOTO** (drift LUX-PHOTO-1…5; yêu cầu WP6 24/11). **Thêm** `photo_id` tuỳ chọn ở `POST /lux-readings` và trong response của cả ba endpoint lux; `lux_id` / `lux_value` / `lux_measured_at` trên `PolePhotoItem`; mã `PHOTO_POLE_MISMATCH` (400), `PHOTO_LUX_ALREADY_LINKED` (409), ghi `POLE_PHOTO_NOT_FOUND` (404, đã dùng ở ảnh cột) vào bảng. **Diễn đạt lại** §5.7: `lux_value` từ điện thoại **hoặc máy đo cầm tay** (`LuxMap_ESP32`), chỉ so cùng `meter_model`; server không dùng lux thủ công để phân loại `dim`. Một migration (cột `lux_reading.photo_id`, FK ghép, unique). Chỉ thêm — client cũ không đổi. Chạm bề mặt API và ký một mình → **chưa ổn định cho tới FW kế tiếp xác nhận** |
| v1.22 | 29/10/2026 | **Mỹ (Dylan), quyết định 29/10** | **ACCOUNT-ONE-COMMUNE (ACCT-1)**: mỗi tài khoản superior/manager/field_engineer đúng một xã; system_admin không gán xã. Giữ commune_ids[] trên request/response/JWT; siết số phần tử. UNIQUE user_id, migration giữ xã gán sớm nhất (hòa → ordinal commune_id), Down không khôi phục dòng bị xóa. Thay D-R3 nhiều xã; không đổi capability/endpoint |
| v1.21 | 28/10/2026 | **Mỹ (Dylan), ủy quyền Claude** · `SELF-SIGNED` | **ASSET-PHOTOS A + B** (APH-1, FPS-1): `control` + `power_state` trên feeder inventory, `feeders[]` trên map cabinets giữ `feeder_ids[]`; power luôn unknown đến khi có telemetry đo điện. Phần A hiện thực 12/11/2026: gallery cột/tủ PAP/CAP, 10 endpoint, summary/bìa/gallery, ẩn giữ bytes, UploadAssetPhotos; một migration. Additive, không đổi sync. Baseline hiện tại 169 →179 operation (dev thêm 3 operation IoT: electrical history, vị trí gateway, điều khiển theo trụ); giữ v1.22 (D-14). Evidence không thêm bucket; §4.10 sửa thành năm bucket theo ACCT-5 (D-13). Đồng bộ heading/info.version đang sót v1.19 dù đã có changelog v1.20 (#190). Nền tạm tới FW; WP5/WP6/BE2 chưa xác nhận |
| v1.20 | 26/10/2026 | **Mỹ (Dylan)** · `SELF-SIGNED` | **WO-REASSIGN-DATE — giao lại kèm ngày khác** (mục 5.5, drift CR-7). **Thêm** hai trường tuỳ chọn `scheduled_date`, `due_date` vào body `PUT /work-orders/{id}/assignee`; đổi người + ngày là một thao tác, một audit. Chỉ thêm, client cũ không đổi, không migration, spec vẫn 141 op. Nền tạm tới FW |
| v1.19 | 26/10/2026 | **Mỹ (Dylan), ủy quyền Claude** · `SELF-SIGNED` | **WO-CANCEL-REQUEST** — hai POST xin/bác, năm trường trạng thái phụ, filter pending, hai allowed_actions, hai notification type (mục 5.5, 5.9; drift CR-1…CR-6). Chỉ assigned, online-only; dời lịch thật đổi làm hết hiệu lực; chấp nhận quyết định từ màn hình cũ tác động lên yêu cầu hiện tại. Không đổi wo_status/capability/sync op. 141 operation; nền tạm tới FW, WP5/WP6 chưa xác nhận |
| v1.18 | 23/10/2026 | **Mỹ (Dylan)** · `SELF-SIGNED` | **BE-34 — registry phiên bản, firmware** (mục 4.12, drift VR-1…VR-9; D-1…D-9 chốt 23/10 sau review Codex). **Thêm** `GET` / `POST /admin/artifact-versions`, `GET /admin/artifact-versions/{id}/usage` (capability `ManageSettings`), mã lỗi `ARTIFACT_VERSION_NOT_FOUND`, `ARTIFACT_VERSION_EXISTS`. Heartbeat MQTT nay **lưu** `firmware_version` (trước đây bị bỏ). File phiên khảo sát: 5 trường nguồn gốc được lưu; ba trường chữ giới hạn 200 ký tự (mới — trước không giới hạn). Chỉ thêm. Nền tạm tới FW |
| v1.17 | 23/10/2026 | **Mỹ (Dylan)** · `SELF-SIGNED` | **ASSET-COMMUNE-NAME — tên xã trên dòng kiểm kê** (mục 5.3.1, drift ACN-1; PR #177). **Thêm** `commune_name` cạnh `commune_id` trên dòng cột / tuyến / mạch / tủ điện của `/assets/…`, cả danh sách lẫn chi tiết. Chỉ thêm, không migration. Nền tạm tới FW |
| v1.16 | 22/10/2026 | **Mỹ (Dylan)** · `SELF-SIGNED` | **BE-33 — cấu hình hệ thống** (mục 4.11, drift SET-1…SET-7; D-1…D-8 chốt 22/10). **Thêm** `GET /admin/settings`, `PUT /admin/settings/{key}`, capability `ManageSettings` (chỉ `system_admin`), mã lỗi `SETTING_NOT_FOUND`, trường `dim_threshold_ratio` trên từng điểm `luminance_history[]` của `GET /map/poles/{pole_id}`. `luminance_baseline.dim_threshold_ratio` giữ nghĩa ngưỡng đang áp, nay đọc từ cấu hình. Chỉ thêm, không đổi gì đã có. "Danh mục loại đèn / loại sự cố / trọng số" của task list **không** làm (enum khoá cứng; P-1). Nền tạm tới FW |
| v1.15 | 22/10/2026 | **Mỹ (Dylan)** · `SELF-SIGNED` | **BE-35 — giám sát hệ thống** (mục 4.10, drift SM-1…SM-8; D-1…D-10 chốt 22/10, D-8 bỏ qua). **Thêm** `GET /admin/system/status` và capability `MonitorSystem` (chỉ `system_admin`). Chỉ thêm, không đổi gì đã có. Cảnh báo đĩa gửi **email**, không qua `/notifications`. Nền tạm tới FW |
| v1.14 | 06/10/2026 | **Mỹ (Dylan)** · `SELF-SIGNED` | **BE-25 — việc đêm nay của kỹ sư, gom theo tuyến** (mục 5.5, drift BE-25; D-1…D-8 chốt theo đề xuất A). **Thêm** `GET /work-orders/agenda` (`night_of?`, `near?`, `assigned_to?`; capability `ReadWorkOrders`, không capability mới); `USER_NOT_FOUND` dùng thêm cho `assigned_to` không hợp lệ. **Siết** ngày/giờ trên query string thành chỉ ISO 8601 (mục 0) cho mọi endpoint — `scheduled_from` / `scheduled_to` của `GET /work-orders` và `from` / `to` của `GET /lux-readings` trước đây nhận cả `06/10/2026` và đọc sai thành 10/06; nay `400`. Client đã gửi ISO không bị ảnh hưởng. Không đổi trường nào có sẵn, không migration. Chiều đi của tuyến khảo sát (D-7) **tách ticket riêng**. Chạm bề mặt API và ký một mình → **chưa ổn định cho tới FW kế tiếp xác nhận** |
| v1.13 | 06/10/2026 | **Mỹ (Dylan)** · `SELF-SIGNED` | **BE-43 — đồng bộ offline** (mục 5.8, drift BE-43; đóng O-5). `GET /sync/bundle`: bản chụp đầy đủ theo tuyến (`segment_id` lặp ≤ 20; vắng = tuyến của phiếu mở của tôi), **không** `since`; cột kèm `note`, phiếu dạng chi tiết. `POST /sync/push`: 5 `op_type` qua service của endpoint gốc, kiểm capability từng thao tác, kết quả `applied` / `conflicts` / `rejected`, `BLOCKED_BY_EARLIER_OP`; khử trùng lặp bằng cột sẵn có hoặc bảng mới `sync_operation`. Capability mới **`SyncOffline`** = `field_engineer`. Mã lỗi mới `NOTE_CHANGED`, `BLOCKED_BY_EARLIER_OP`. **Thêm** `performed_at?` cho `POST /work-orders/{id}/start` (body tuỳ chọn) và `…/complete`. Chỉ thêm. Chạm bề mặt API và ký một mình → **chưa ổn định cho tới FW kế tiếp xác nhận** |
| v1.12 | 06/10/2026 | **Mỹ (Dylan)** · `SELF-SIGNED` | **Người sửa cuối trên tài sản + ghi chú qua import** (mục 5.3, 5.3.1; drift POLE-NOTE N-4). **BREAKING:** `note` ở danh sách / chi tiết kiểm kê, `GET /map/poles/{pole_id}`, `GET /work-orders/{id}/poles` đổi từ object `{text, updated_at, updated_by, updated_by_name}` thành **chuỗi \| null**; response của `PUT /assets/poles/{poleId}/note` thành `{pole_id, note, updated_at, updated_by, updated_by_name}`. **Thêm:** `updated_by` + `updated_by_name` trên dòng cột / tuyến / tủ điện của kiểm kê (người sửa gần nhất, chỉ đổi khi giá trị thật sự đổi); kết quả import thêm `unchanged`, `total_warnings`, `warnings[]`; cột `note` tuỳ chọn trong file `poles` (ô có chữ ghi đè, ô trống giữ, thay ghi chú khác thì cảnh báo kèm nguyên văn cũ). `updated` của import nay chỉ đếm dòng thật sự đổi. WP5/WP6 chưa được báo hình dạng v1.9 nên đổi lúc này; chạm bề mặt API và ký một mình → **chưa ổn định cho tới FW kế tiếp xác nhận** |
| v1.11 | 06/10/2026 | **Mỹ (Dylan)** · `SELF-SIGNED` | Thêm `GET /faults/{fault_id}` (mục 5.4): một sự cố đúng hình dạng item danh sách; ngoài phạm vi = không tồn tại = `404 FAULT_NOT_FOUND`. Thông báo `fault_reported` mở thẳng được sự cố. Chỉ thêm. Đóng drift N-6 |
| v1.10 | 05/10/2026 | **Mỹ (Dylan)** · `SELF-SIGNED` | **BE-27 — thông báo trong ứng dụng.** Thêm mục 5.9 (4 endpoint `/notifications`, 11 `type`), capability `ReadNotifications` (cả bốn vai trò), prefix `NTF` (6 chữ số). Chỉ thêm, không đổi gì đã có. Drift BE-27 (N-1…N-6). Nền tạm tới FW |
| v1.9 | 05/10/2026 | **Mỹ (Dylan)** · `SELF-SIGNED` | **POLE-NOTE — ghi chú của kỹ sư trên cột.** Thêm `note?` vào `POST /assets/poles` và `PUT /assets/poles/{poleId}` (ở `PUT`: vắng = giữ nguyên), thêm `PUT /assets/poles/{poleId}/note` (capability mới **`EditPoleNotes`** = Quản lý + Kỹ sư hiện trường, mục 2) và trường `note: {text, updated_at, updated_by, updated_by_name} \| null` ở danh sách/chi tiết kiểm kê (5.3.1), `GET /map/poles/{pole_id}` và `GET /work-orders/{id}/poles`. Một ghi chú mỗi cột, ghi đè, ≤ 1000 ký tự. Không đổi trường nào có sẵn — chỉ **thêm**. Chạm bề mặt API và ký một mình → **chưa ổn định cho tới FW kế tiếp xác nhận** |
| v1.8 | 05/10/2026 | **Mỹ (Dylan)** · `SELF-SIGNED` | **BE-33a — tài khoản do Quản trị tạo, mời qua email (D-R11).** Thêm mục 4.8 (`POST /auth/password/set`, `POST /auth/password/forgot` — ẩn danh, link 72 giờ / 1 giờ, dùng một lần, giới hạn 5/15 phút) và 4.9 (`/admin/users` — tạo, liệt kê, xem, sửa, khoá, mở khoá, gửi lại lời mời; capability `ManageUsers`). Mã lỗi mới: `INVALID_ACCOUNT_TOKEN`, `USER_NOT_FOUND`, `LAST_SYSTEM_ADMIN`, `CANNOT_LOCK_SELF`, `ACCOUNT_ALREADY_ACTIVE`, `RATE_LIMITED`. ⚠️ **BREAKING:** `POST /auth/register` **gỡ** (đã báo DEPRECATED từ v1.7). Quyết định D-1…D-14 ở `.ai/results/BE-33a-p1.md`, đăng ký ở `docs/contract-drift.md`. Chạm bề mặt API và ký một mình → **chưa ổn định cho tới FW kế tiếp xác nhận**; WP5 cần trang `/set-password` + màn quản trị tài khoản, WP6 bỏ màn đăng ký |
| v1.7 | 22/09/2026 | **Dylan** · `SELF-SIGNED` | **BE-12b — hình dạng ĐỌC tài sản, mục 5.3.1.** Thay `PagedResult<string>` (chỗ giữ chỗ từ BE-12a) bằng dòng kiểm kê đầy đủ, thêm `GET /assets/{kind}/{id}`. Ba câu treo từ 17/09 trả lời **CÓ** cả ba: emit `external_ref`, `data_source`, `feeder_id` ở nhóm kiểm kê — lệnh cấm ở mục 5.1 viết cho endpoint bản đồ, không ràng buộc bề mặt này. `active_fixture` có trong cả danh sách (bảng kiểm kê hiện công suất theo dòng); `feeder` không có `data_source` (mục 1.6 không gắn); `pole_count` đếm trong phạm vi người gọi. Quyết sau khi review độc lập đối chiếu repo WP5. ⚠️ **BREAKING** so với chỗ giữ chỗ, nhưng WP5 chưa đọc endpoint này — màn kiểm kê của họ đang dùng mock local. Chạm bề mặt API và ký một mình → **chưa ổn định tới FW kế tiếp** |
| v1.7 | 25/09/2026 | **Mỹ (Dylan)** · `SELF-SIGNED` | **BREAKING, đổi giá trị claim `role`.** Vai trò theo Phiếu đăng ký FA26SE222 v1.2: `management_agency`→`superior`, `maintenance_engineer`→`manager`, `field_crew`→`field_engineer`, `administrator`→`system_admin` (song ánh; migration `RenameUserRolesToRegistrationV12`, `Down()` không mất dữ liệu). D-14 "một vai trò chính xác" → **danh sách vai trò chính xác cho mỗi capability**, vẫn cấm thứ bậc; ma trận ở mục 2. **Hai đổi hành vi:** ghi `/assets/*` + import chuyển từ Quản trị sang **Quản lý**; `POST /lux-readings` chỉ **Kỹ sư hiện trường** (trước: mọi vai trò). `POST /auth/register` **DEPRECATED**, gỡ ở BE-33a. Citizen không có account (QR, chưa có endpoint). Kèm: nguồn `data_source` theo phạm vi mới (mục 1.6, O-9); lux là số đọc tương đối (5.7); lưu trữ + cảnh báo hết bảo hành (3.3); audit trail bắt buộc (3.3); video và điều khiển ON/OFF/AUTO là planned (5.5, 5.6). Quyết định D-R1…D-R18 ở `docs/contract-drift.md`. ⚠️ Chạm bề mặt API và ký một mình → **chưa ổn định cho tới FW kế tiếp xác nhận** |
| v1.6 | 22/09/2026 | **Dylan** · `SELF-SIGNED` | **BREAKING, thu hẹp enum.** `power_source` còn `grid`; `fixture_type` còn `led_road_lamp`. Đèn solar ra khỏi phạm vi đồ án. Xoá giá trị thay vì để lại không dùng — giá trị enum không ai sinh ra được là giá trị ticket sau tưởng mình được ghi. Kèm migration `DropSolarFixtures` (đổi 45 hàng RỒI mới siết CHECK — ngược lại là migration gãy), bộ mock FO-26 đổi 45 cột, và bỏ `power_source` khỏi listing cột-chưa-gán của BE-13 (trường đó chỉ sinh ra để tách "solar nên không mạch" khỏi "chưa ai gán"). **`runtime_decline` GIỮ NGUYÊN** — chỉ đèn solar bị bỏ, phần runtime/IoT thì không. ⚠️ Chạm bề mặt API và ký một mình → **chưa ổn định cho tới FW kế tiếp xác nhận** |
| v1.5 | 19/09/2026 | **Dylan** | Thêm mục 4.7 `GET /api/v1/auth/me`. Không đổi hình dạng nào đã publish: 7 endpoint auth cũ giữ nguyên từng byte. Lý do: login chỉ trả token, và access token không mang `full_name`/`email` còn `commune_ids` thì đứng yên 60 phút |
| v1.4 | 18/09/2026 | **Dylan** (BE-REVIEW-02) | Hợp nhất ba nguồn. Gộp và đóng drift 2, 3, 4, 6, 7, 8, 10, 12, 14, 15, 17–21, 27–31, 33–39, 43 và quyết định A–E; mã lỗi mới `ROLE_FORBIDDEN` (D-4), `CROSS_COMMUNE_REFERENCE` (D-5), `POLE_HAS_ACTIVE_FIXTURE` (D-11); một bóng đang dùng/cột (D-11) và `removed_date >= install_date` (Q-4); `data_source` tám entity + mặc định loại `calibration_rig` (D-13); `user_role` + EXACT-ROLE + bảng ghi (D-14); fault MỞ (O-7 cũ); `commune_id` trong `POST /faults` (O-10 cũ); `from`/`to` không `Z` = UTC (D-12); `status_confidence` hữu hạn 0..1; mock đổi ID (D-9); §4 số liệu mock cập nhật. Đánh số mục lại, bảng ánh xạ ở đầu file |
| v1.3 | 15/09/2026 | Dylan | **BREAKING** `GET /poles/{id}/lux-readings` → `GET /lux-readings/poles/{id}` |
| v1.2 | 11/09/2026 | Dylan | Nhóm Auth (mobile + web cookie) |
| v1.1 | 24/08/2026 | cả nhóm, FW-00 | `manual` → `field_report`; `data_source`; quy ước ID; hình dạng item `GET /faults`; `POST /faults`; lux; phân quyền địa bàn |
| v1.0 | 23/08/2026 | cả nhóm, FW-00 | Bản đầu |
