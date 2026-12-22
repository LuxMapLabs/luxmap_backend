# Chỗ lệch giữa code và Contract — log mới từ v1.4 (18/09/2026)

## REPORT-SCHEDULE — gửi báo cáo nền, thư có số liệu, gửi định kỳ (20/12/2026)

**Mỹ duyệt 20/12/2026 · SELF-SIGNED, nền tạm tới FW kế tiếp.** Contract giữ version hiện hành. Có migration (`AddReportMailQueue`).
Thay các câu về phản hồi 200 / 502 của DASHBOARD-REPORT-PDF; phần còn lại của mục đó giữ nguyên.

| Mã | Quyết định |
|---|---|
| RS-1 | **Đổi hành vi:** `POST /statistics/report-email` chỉ xếp hàng rồi trả **202** `{dispatch_id, file_name, sent_count, failed_count, pending_count, recipients[]}`; `status` thêm `pending`. Không còn 502 `MAIL_SEND_FAILED` |
| RS-2 | `GET /statistics/report-email/{dispatch_id}` trả cùng hình dạng để FE hỏi lại. Lượt của xã khác hoặc không có → 404 `REPORT_DISPATCH_NOT_FOUND` |
| RS-3 | Job `report_mail_delivery` gửi nền, tối đa 3 lần mỗi người, mỗi lần chờ 30 giây. PDF lưu trong DB tới khi không còn người chờ rồi xoá |
| RS-4 | Tiêu đề và thân thư mang số liệu do BE tính (cùng luật quá hạn và chưa phân lịch với dashboard), mục "Cần chú ý", ghi chú của Quản lý, nút mở LuxMap |
| RS-5 | `GET/PUT /statistics/report-schedule` (`weekly_enabled`, `monthly_enabled`), cùng capability `cap:send_statistics_report`, theo xã trong JWT |
| RS-6 | Thư tuần gửi 07:00 thứ Hai (7 đêm trước), thư tháng 07:00 ngày 1 (tháng trước), cho cấp trên của xã. **Không đính kèm PDF** (PDF dựng ở trình duyệt). Chỉ kỳ đến hạn sau lúc bật; mỗi kỳ gửi một lần |
| RS-7 | `GET /statistics/repair-timeliness` nhận `task_kind` (CSV). Có tham số: tính các loại đó, phiếu không có `due_date` xét theo `scheduled_date`. Không có: giữ nguyên (chỉ sửa chữa, theo `due_date`). Web gửi cả năm loại |

**Phải báo WP5:** chạy `npm run gen`; web và backend phải deploy cùng đợt.

## IoT measurement review through Manager

Approved workflow: Engineer submits to Manager only; Manager verifies the inspection and explicitly forwards its latest active measurement report using POST /api/v1/iot/inspection-reports/{id}/report-to-admin. Add nullable admin_reported_at, admin_reported_by and admin_report_note on iot_inspection_report (migration authorised by this workflow). Status pending_review precedes reported; Admin reads only forwarded/completed reports. Mail is queued only on Manager forwarding; retries are idempotent. Both pending review and pending Admin handoffs are excluded from scheduling suggestions and auto-dispatch. Verification of a different inspection cannot reject a fault still waiting on a measurement review.

Admin completion also stamps fault.admin_completed_* and resolves open faults, preserving already closed statuses. A scoped, audited, idempotent reconciliation job repairs historical completed reports (including already resolved faults missing completion markers). Migration preserves legacy automatic handoffs proven by a mail row or completion; it does not invent a Manager identity. New fault episodes after confirmed recovery use the normal diagnostic recurrence rule once completion markers are present. No FE source changes.

The `AllowResolvedIotFaultRecurrence` migration changes the unique active-diagnostic index: resolved rows leave the active key only when both Admin completion and recovery are recorded. Open or continuously faulty rows remain protected. Apply both migrations. Downgrade to the former unique index can fail after multiple historical episodes exist; retain data and review rollback rather than deleting history.


## IoT inspection Admin handoff lifecycle

Historical note: the Manager review workflow above supersedes automatic Engineer-to-Admin delivery described in this section.

User-approved change: active `iot_measurement_fault` inspection reports transfer fault resolution to System Administrator.
Manager PATCH rejection returns 409 `FAULT_REPORTED_TO_ADMIN` after handoff. Fault `allowed_actions` omits `reject`.
Manager verification of the inspection preserves the fault status while it awaits Admin.
Admin POST `/api/v1/iot/inspection-reports/{id}/complete` atomically completes the report and sets the fault to `resolved`, with `resolved_at`, `resolved_by` and one audit event containing both snapshots.
Superseded reports do not hold rejection permission. Existing completed reports remain idempotent and are not rewritten automatically.
FE integration and examples: `docs/IOT-ADMIN-HANDOFF-FE.md`.


## REPORT-PERIOD — số liệu dashboard theo kỳ (19/12/2026)

**FE yêu cầu, Mỹ chuyển 19/12/2026 · SELF-SIGNED, nền tạm tới FW kế tiếp.** Contract giữ version hiện hành. Không migration.
`from` / `to` / `as_of` là **đêm** (12:00 → 12:00 giờ Việt Nam) như `repair-timeliness`; "tại cuối kỳ" là 12:00 trưa hôm sau đêm `to`.

| Mã | Quyết định |
|---|---|
| RP-1 | `GET /statistics/fixture-status?as_of=` dựng lại trạng thái tại cuối đêm đó; response thêm `as_of_night`, `as_of` là mốc cuối đêm. Cột tính theo cột tồn tại lúc đó; tuyến / xã / `data_source` là giá trị hiện tại |
| RP-2 | Nguồn dựng lại: `pole_current_status` (nếu chưa đổi từ đó), `luminance_history` và audit của ảnh cột / phiếu GPS / nghiệm thu sửa chữa. **Không trả mốc "đúng từ ngày"**: trạng thái import ban đầu đã bị ghi đè và thao tác ghi thẳng DB thì không khôi phục được (tính là `never_surveyed`) |
| RP-3 | `GET /statistics/faults`: theo `data_source` × `fault_type` — `detected`, `detected_rejected`, `completed`, `open_detected`, `open_confirmed`, `open_in_progress`, `open_unassigned`. Trạng thái tại cuối kỳ suy từ `confirmed_at` / `resolved_at` / phiếu (sự cố bị bác là gần đúng). Mặc định loại `calibration_rig`. Lọc tuyến theo `fault.segment_id`: sự cố node không có tuyến không khớp |
| RP-4 | `GET /faults?from=&to=` lọc `detected_at` theo đêm, hai đầu độc lập |
| RP-5 | **Đổi hành vi:** `open_overdue` của `repair-timeliness` tính tại cuối đêm `to` (chưa qua thì đêm nay), không còn luôn là đêm nay. `due_date` là giá trị hiện tại; phiếu bị trả lại vẫn tính là mở |
| RP-6 | `GET /statistics/overdue-repairs?to=`: danh sách (chỉ sửa chữa) khớp `open_overdue`; `wo_status` là trạng thái hiện tại |
| RP-7 | `GET /statistics/iot-alerts`: **không** có lịch sử bình thường / quá hạn / chưa có dữ liệu, nên trả thống kê đợt cảnh báo giao với kỳ, `node_count`, `nodes_with_alert`, `nodes_with_open_alert`, `recorded_since` |
| RP-8 | `as_of` trên `/statistics/warranty` và `/assets/maintenance-due`: tính như thể hôm đó là hôm nay. `active_maintenance_work_order_id` và chu kỳ là giá trị hiện tại. Số lần bảo dưỡng trong kỳ dùng `GET /assets/maintenance?from&to` (`total`) sẵn có |
| RP-9 | `POST /statistics/report-email` nhận thêm `from`, `to` (đủ cả hai hoặc không); email ghi kỳ báo cáo, audit lưu kèm |

**Phải báo WP5:** chạy `npm run gen`; `open_overdue` đổi nghĩa khi `to` ở quá khứ.

## APH-2 — chọn ảnh chính cho cột / tủ (18/12/2026)

**FE yêu cầu, Mỹ chuyển 18/12/2026 · SELF-SIGNED, nền tạm tới FW kế tiếp.** Contract giữ version hiện hành. Có migration (`AddAssetPhotoCover`).
Thay câu "chưa có API đặt bìa" và luật bìa ở Contract §5.3.1 (APH-1).

| Mã | Quyết định |
|---|---|
| APH-2.1 | `PUT /assets/{poles\|cabinets}/{id}/photos/{photo_id}/cover` và `DELETE /assets/{poles\|cabinets}/{id}/cover`, capability `ManageAssets`, trả 204, lặp lại không đổi gì. Ảnh ẩn / không thuộc tài sản đó → `404 ASSET_PHOTO_NOT_FOUND` |
| APH-2.2 | Item gallery thêm `is_cover` (collection, chi tiết `/assets`, `asset_photos[]` của `/map/poles/{id}`). Chỉ `true` cho ảnh được **chọn**; chưa chọn thì mọi ảnh `false` |
| APH-2.3 | **Đổi hành vi:** `cover_photo` = ảnh được chọn, chưa chọn thì ảnh **mới nhất** (trước đây: cũ nhất). Thứ tự gallery giữ nguyên, cũ trước |
| APH-2.4 | Tối đa một ảnh chính mỗi tài sản (unique index có điều kiện). Gỡ ảnh chính thì bỏ chọn; upload mới không đổi lựa chọn. Mỗi ảnh đổi cờ ghi một audit `details_changed` |

**Phải báo WP5:** chạy `npm run gen`; lấy `cover_photo` / `is_cover` thay vì tự chọn ảnh mới nhất.

## POLE-RETIRE — ngừng sử dụng cột (18/12/2026)

**Mỹ chốt 18/12/2026 · cộng thêm / SELF-SIGNED, nền tạm tới FW kế tiếp.** Migration `AddPoleRetirement`; không đổi capability.

| Mã | Quyết định |
|---|---|
| PR-1 | `PUT /assets/poles/{poleId}/retirement`, `ManageAssets`, 204, idempotent; ngoài xã → 404; không khôi phục |
| PR-2 | Còn sự cố mở, phiếu chưa verified/cancelled (kể cả qua sự cố) hoặc báo cáo công dân pending → 409 `POLE_IN_USE`, details `fault_ids`, `work_order_ids`, `citizen_report_ids` |
| PR-3 | Ghi `retired_at` UTC, tháo mọi bộ đèn bằng ngày UTC; chi tiết assets/map thêm `retired_at`. Hồ sơ bộ đèn có ngày lắp tương lai cần sửa trước (400 `VALIDATION_FAILED`) |
| PR-4 | Hiện trạng ẩn cột đã ngừng, lịch sử vẫn đọc theo ID. Không query filter toàn cục. Batch/job bỏ qua với lý do `pole_retired`; sync từ chối từng thao tác mà không làm hỏng cả mẻ |
| PR-5 | Trigger DB chặn gắn dữ liệu mới → 409 `POLE_RETIRED`; sửa lịch sử giữ nguyên pole_id vẫn được |
| PR-6 | Mã cột chỉ unique giữa cột đang dùng; mã đèn chỉ unique giữa bộ đèn chưa tháo. Tạo/Excel dùng mã cột đã ngừng → cột mới, không thêm cột Excel |
| PR-7 | Cột nhập nhầm vẫn DELETE thật nếu FK cho phép; lời từ chối gợi ý retirement |

Danh sách đầy đủ các chỗ ẩn/giữ và rollback: [pole-retirement.md](pole-retirement.md). Bảo trì đến hạn hiện chỉ có tủ/node;
độ phủ của run cũ giữ GIS snapshot bất biến. **Phải báo WP5/WP6:** dùng PUT retirement cho cột đã có lịch sử, hiển thị nhãn
`POLE_IN_USE`/`POLE_RETIRED`, sinh lại client sau khi spec được xuất trong bước tích hợp. Ticket không sửa JSON OpenAPI sinh.


**Mã bóng (Mỹ chốt 18/12, cách A):** chỉ bộ đèn của **cột đã ngừng** trả `lamp_code` (`fixture.code_released`); bộ thay trên cột đang dùng vẫn giữ mã (RFC-8 không đổi).

## CABINET-RETIRE — ngừng sử dụng tủ điện (18/12/2026)

**Mỹ yêu cầu 18/12/2026 · cộng thêm / SELF-SIGNED, nền tạm tới FW kế tiếp.** Migration `AddCabinetRetirement`; capability sẵn có `ManageAssets`.
Lý do: tủ đã có phiếu hoặc lịch sử bảo dưỡng không xoá được, mà chưa có cách nào gỡ khỏi màn hình.

| Mã | Quyết định |
|---|---|
| CR-1 | `PUT /assets/cabinets/{id}/retirement` ngừng sử dụng, `DELETE` cùng đường dẫn khôi phục; cả hai 204 và lặp lại không đổi gì. Ngoài phạm vi xã → 404 |
| CR-2 | Còn mạch điện, thiết bị IoT hoặc phiếu bảo dưỡng chưa nhả → **409 `CABINET_IN_USE`**, `details{feeder_ids[], iot_node_ids[], work_order_id}` |
| CR-3 | Gắn mạch, thiết bị hoặc phiếu bảo dưỡng mới vào tủ đã ngừng → **409 `CABINET_RETIRED`** ở mọi đường ghi (trigger DB), kể cả commit import |
| CR-4 | `GET /assets/cabinets` mặc định **ẩn** tủ đã ngừng; `include_retired=true` trả cả hai. Item và chi tiết thêm `retired_at` (`string|null`) |
| CR-5 | Tủ đã ngừng không có trên `GET /map/cabinets`, `maintenance-due`, `statistics/asset-warranty` và file xuất kiểm kê. Chi tiết theo ID, ảnh, lịch sử bảo dưỡng và phiếu cũ đọc như trước; vẫn sửa được hồ sơ |

**Bổ sung cùng ngày (Mỹ chốt 18/12):** với người dùng đây là "xoá tủ nhưng giữ phiếu".

| Mã | Quyết định |
|---|---|
| CR-6 | Mã tủ (`external_ref`) chỉ cần không trùng **giữa các tủ đang dùng**. Tạo hoặc nhập Excel cùng mã với tủ đã ngừng → **tủ mới**; tủ cũ giữ mã để đọc lịch sử. Migration `ReuseRetiredCabinetCode` (index một phần) |
| CR-7 | Khôi phục khi mã đã có tủ khác dùng → **409 `EXTERNAL_REF_TAKEN`** |

**Phải báo WP5/WP6:** chạy `npm run gen`; web đặt nút "Xoá" gọi `PUT …/retirement` cho tủ đã có lịch sử, không bắt buộc nút khôi phục; cần nhãn cho `CABINET_IN_USE`, `CABINET_RETIRED`.

## LAMP-CODE — `lamp_code` đi cùng `fixture_id` trong response (18/12/2026)

**FE yêu cầu, Mỹ chuyển 18/12/2026 · cộng thêm / SELF-SIGNED, nền tạm tới FW kế tiếp.** Không migration, không endpoint hay capability mới.
FE hiển thị `lamp_code` (khoá của import Excel); `fixture_id` chỉ dùng cho logic. Mọi trường dưới đây là `string|null`.

| Mã | Chỗ thêm |
|---|---|
| LC-1 | `GET /statistics/warranty` `items[].lamp_code`; bản `format=csv` có thêm cột `lamp_code` ngay sau `fixture_id` |
| LC-2 | Sự cố (`GET /faults`, `GET`/`PATCH /faults/{id}`, `POST /faults`, `open_faults[]` của sync bundle): `lamp_code` của bóng mà `fixture_id` trỏ tới, **kể cả đã tháo** |
| LC-3 | `GET /work-orders/{id}/poles` (và chỗ dùng lại kiểu này): `lamp_code` của bóng đang dùng |
| LC-4 | Kết quả commit import đã duyệt: `items[].lamp_code` đi cùng `fixture_id`, `items[].retired_lamp_code` đi cùng `retired_fixture_id`. Phiên đã commit trước thay đổi này trả null khi đọc lại |

`fixture_changes[].lamp_code` **không đổi**: đó là mã kỹ sư báo cho bộ mới (`new_fixture_id`, null tới khi verify), là bản chụp của phiếu —
sửa mã bóng sau này bằng CRUD tài sản không đổi giá trị trên phiếu. Bộ cũ là `old_lamp_code`.

**Phải báo WP5/WP6:** chạy `npm run gen`; bên đọc CSV bảo hành theo vị trí cột phải sửa.

## Ảnh sau nghiệm thu trên GIS (16/12/2026)

Bản thử local thêm `repair_photos` vào `GET /api/v1/map/poles/{pole_id}`. Danh sách tối đa 50 ảnh, mới nhất theo giờ chụp, lấy ảnh sau sửa mới nhất cho từng sự cố đã nghiệm thu trong phạm vi đọc của phiếu. Mỗi phần tử gồm `fault_id`, `work_order_id`, `evidence_id`, `captured_at`, `thumbnail_url`, `original_url`.

Ảnh cần trùng mã cột. Ảnh cũ chưa gắn cột chỉ hiện khi mọi sự cố của phiếu cùng thuộc một cột. Ảnh tiếp tục dùng endpoint minh chứng và quyền đọc phiếu. Quy tắc thử nghiệm không yêu cầu migration mới.

## STAT-CITIZEN trạng thái theo cột — ST-16 (13/12/2026)

**Mỹ duyệt 13/12/2026 · cộng thêm / SELF-SIGNED, nền tạm tới FW kế tiếp.** Contract giữ version hiện hành. Không migration, không capability mới; một enum **của riêng response này**, không đụng enum Contract.

| Mã | Quyết định |
|---|---|
| ST-16 | `GET /api/v1/statistics/citizen-screening`: mỗi phần tử `top_poles[]` thêm **`state`** = `awaiting_review` \| `no_work_order` \| `has_work_order` \| `in_repair` \| `repaired` \| `no_fault`, **xếp theo độ ưu tiên đó, giá trị đầu tiên khớp thắng**: còn báo cáo `pending`; có sự cố `detected`/`confirmed` không gắn phiếu đang mở; sự cố `detected`/`confirmed` đều đã gắn phiếu; có sự cố `in_progress`; có sự cố `resolved`/`verified`; còn lại (báo cáo bị từ chối hết hoặc sự cố bị bác). "Gắn phiếu đang mở" = `work_order_fault.released_at IS NULL` (đóng phiếu là nhả). Tính trên **đúng các báo cáo mà bộ lọc chọn** (đêm, nguồn, tuyến), trạng thái đọc tại thời điểm gọi. |

**Phải báo WP5:** chạy `npm run gen`; nhãn do FE đặt.

## STAT-CITIZEN outcome — kết quả sự cố của báo cáo QR đã nhận (13/12/2026)

**Mỹ duyệt 13/12/2026 · cộng thêm / SELF-SIGNED, nền tạm tới FW kế tiếp.** Contract giữ version hiện hành. Không migration, không enum, không capability mới.

| Mã | Quyết định |
|---|---|
| ST-15 | `GET /api/v1/statistics/citizen-screening`: mỗi khối `data_source` thêm **`outcome{waiting, in_progress, resolved, fault_rejected}`** — trạng thái **hiện tại** của sự cố mà báo cáo `accepted` / `merged` trỏ tới: `waiting` = `detected` \| `confirmed`; `in_progress`; `resolved` = `resolved` \| `verified`; `fault_rejected` = `rejected` (đã nhận rồi sự cố bị bác). Bốn số cộng = `by_status.accepted + by_status.merged`. Đếm **báo cáo**, không đếm sự cố (hai báo cáo gộp vào một sự cố là hai). `from`/`to` vẫn lọc theo `night_of` của báo cáo, không theo lúc sự cố đổi trạng thái. |

**Phải báo WP5:** chạy `npm run gen`; `outcome` là phần "đã nhận rồi thì sửa chưa", khác `by_status` (quyết định của Quản lý).

## POLE-STATUS-SOURCE — nguồn trạng thái chi tiết cột (12/12/2026)

**Mỹ yêu cầu hiện thực theo báo lỗi của FE ngày 12/12/2026 · SELF-SIGNED, chờ WP5/WP6 xác nhận ở FW.**

| Mã | Hợp đồng bổ sung cho `GET /map/poles/{pole_id}` |
|---|---|
| PSS-1 | `current_status.source_channel` là nguồn đã xác lập phân loại hiện tại: `cv` (sweep đã công bố hoặc ảnh dùng nhãn AI), `field_report` (nhãn ảnh do người đặt hoặc báo cáo ON/OFF hiện trường được duyệt), `repair` (nghiệm thu theo RS-1…RS-5 và RFC-11), `iot` (dành cho quan sát IoT, hiện chưa có đường ghi). Demo import và dữ liệu cũ thiếu bằng chứng trả `null`. Enum `source_channel` của sự cố vẫn theo Contract §1.6. |
| PSS-2 | `current_status.work_order_id` trả mã chính xác của phiếu đã công bố trạng thái `repair` nếu phiếu nằm trong phạm vi xã và phân công của người gọi. Các trường hợp khác trả `null`. Đây là một trường riêng với `last_maintenance_work_order_id`. |
| PSS-3 | Nếu ảnh/báo cáo ON chỉ giữ kết luận normal/dim theo PP-9, giữ cả nguồn, mã phiếu và confidence của kết luận đó. Vẫn tiến mốc quan sát để chặn dữ liệu đến muộn. Khi công bố phân loại khác, ghi nguồn mới cùng trạng thái và xoá mã phiếu cũ nếu nguồn mới khác `repair`. |
| PSS-4 | Migration thêm các cột nullable vào `pole_current_status`. Điền nguồn cũ từ liên kết sweep/run, quyết định ảnh hoặc audit khớp lần công bố. Giữ `null` khi không đủ bằng chứng, kể cả bản ghi cũ từ ON giữ phân loại mà nguồn trước đó chưa được lưu. So `status_source_recorded_at` với `updated_at` để nhận ra nguồn hết hiệu lực khi phiên bản cũ ghi trong lúc triển khai hoặc rollback ứng dụng. Khi lệch, trả nguồn và mã phiếu `null` cho tới lúc có kết luận mới. |

## Ảnh bảo dưỡng theo tài sản (12/12/2026)

**Mỹ duyệt 12/12/2026 · SELF-SIGNED, chờ WP5/WP6 xác nhận ở FW.** Quyết định này thay phần gắn ảnh cấp phiếu của AM-B6 cho upload mới. Contract giữ version hiện hành.

| Mã | Quyết định |
|---|---|
| AM-B6a | POST multipart evidence của phiếu `maintenance` cần `kind=observation` và cặp `asset_kind` (`cabinet\|iot_node`), `asset_id` đúng một mục trong `asset_targets`. Thiếu/sai trường, `pole_id` trên maintenance hoặc trường tài sản trên loại phiếu khác → 400 `VALIDATION_FAILED` + `details.field`; đúng định dạng nhưng không thuộc phiếu → 404 `ASSET_NOT_FOUND`. Giữ quyền, JPEG và trạng thái upload. `complete` vẫn không đòi ảnh. |
| AM-B6b | POST 201/200 và GET evidence trả cặp tài sản; ảnh cũ và ảnh không gắn tài sản trả hai trường null. GET `?asset_id=` lọc trước count/phân trang; ID hợp lệ không khớp → trang rỗng. Retry so cả cặp tài sản; giữ nguyên UUID và form giữa các lần gửi. Đính ảnh vào lịch sử tài sản sau verify là lượt riêng. |

[Hợp đồng chi tiết và thứ tự phát hành](asset-maintenance.md#evidence-theo-tài-sản-am-b6ab).

## ASSET-MAINTENANCE B — phiếu bảo trì tủ và node (09/12/2026)

**Mỹ ký D-1…D-13 và addendum cuối “Chỉ tủ và node”; API SELF-SIGNED, nền tạm tới FW.**
**BREAKING:** `task_kind` thêm giá trị **thứ năm `maintenance`** bên cạnh `inspection|repair|survey|pole_gps_update`.
Đây là thay đổi enum công bố trong OpenAPI; WP5/WP6 phải cập nhật enum/nhánh xử lý/cache trước khi dùng phiếu bảo trì.
Không tăng version hay sửa Contract trong lượt này. Im lặng với thay đổi API vẫn là ESCALATE.

| Mã | Quyết định đã ký, áp dụng cho B |
|---|---|
| AM-B1 | `POST /work-orders` và `/batch` nhận maintenance: 1..200 cặp `asset_targets[{asset_kind,asset_id}]` tủ/node không trùng, giữ thứ tự. Cấm cột/bóng (400), kể cả gửi ID cột/bóng với kind tủ/node. Suy một xã từ tài sản; thiếu/ngoài scope/đã xoá→404, thấy được nhưng khác xã→409 `CROSS_COMMUNE_REFERENCE`. Cấm commune/fault/segment/pole fields kể cả null, ID/status/cluster/priority do server sở hữu. PATCH không sửa targets/kind. Batch nguyên tử, lỗi có `details.index`. |
| AM-B2 | Giữ capability: Manager tạo/assign online, Field Engineer được giao start/complete offline (D-4 A). Lifecycle chung, standalone `case_id=self`, không cha/gốc/follow-up; không tác động fault, pole status, fixture, feeder repair hay lệnh điện. Không thêm capability/op_type/job/category gợi ý. |
| AM-B3 | D-7 A: done **đầu tiên** tạo đúng một `asset_maintenance` mỗi WO×target, `client_op_id=null`, `work_order_id` do server gắn. Giờ thực hiện = completed_at chuẩn hoá, performer = actor kỹ sư, note = report trim 10..2000. Source/xã từ từng tài sản hiện tại dưới khoá, node chỉ calibration_rig/simulated. Phiếu, N log, **một** audit WorkOrder/Completed chứa snapshot N log, notification và sync receipt (nếu có) trong cùng SaveChanges/transaction. Không N audit riêng cho N log. |
| AM-B4 | Return giữ log đầu, giữ reservation; recomplete chỉ sửa báo cáo/completed_at của WO, không sửa/thêm log. Thăm lại thật = WO mới. Verify/cancel nhả targets, không xoá log. Hai partial unique log indexes là chốt một WO×tủ/node. |
| AM-B5 | D-8: một WO maintenance chưa release cho mỗi tài sản; tủ và node gắn trên tủ là hai tài sản riêng. `work_order_asset_target` có typed XOR, thứ tự và release, FKs Restrict cùng xã, index xã đầy đủ và partial uniques cabinet/node chưa release. Conflict→409 `ASSET_ALREADY_IN_MAINTENANCE`; done vẫn giữ reservation. |
| AM-B6 | D-9 ban đầu: ảnh evidence observation tuỳ chọn cấp WO (AM-B6a/b thay cho upload mới), cấm before/after/pole_id. Không bắt ảnh sau, không publish ảnh/trạng thái cột, không PDF attachment bảo trì. JPEG/retry/scope/assignee/in_progress giữ luật evidence hiện có. |
| AM-B7 | D-10: target/log mới cần active node. Cả DELETE inventory và DELETE `/iot/nodes/{nodeId}` kiểm chưa release dưới cùng khoá node **trước** thu hồi MQTT/nguồn/ghi lịch sử. Bị giữ→409 `ASSET_IN_USE`. Đóng phiếu cho phép xoá node active theo luật cũ; target/log giữ FK tới retained identity. Read target node đã xoá giữ id/xã/deleted_at và last visit; metadata hiện tại không còn (source/location/register/cabinet null), không bịa toạ độ/nguồn. |
| AM-B8 | List/detail/agenda thêm `asset_targets` theo request order (`[]` loại khác); detail thêm `maintenance_ids` theo target order, giữ lần done đầu. GET `/work-orders/{id}/assets` ReadWorkOrders, paged theo position, kiểm parent commune+assignee trước; loại khác rỗng, maintenance `/poles` rỗng. Agenda maintenance nhóm xã, location mục tiêu đầu hoặc null. Notification gọi đúng “bảo trì”; status stats JSON/CSV có nhóm maintenance sau GPS, chỉ xuất nhóm có dữ liệu; repair timeliness không đổi. Maintenance vẫn tính tải kỹ sư của dispatch/recurrence; preview không nhận maintenance, năm category suggestions không đổi. |
| AM-B9 | Default sync bundle chứa maintenance assigned/in_progress của caller và đủ `maintenance_assets[]` (scalar GET assets + work_order_id/position), cùng REPEATABLE READ snapshot, không credentials. Maintenance-only bundle có segment_ids rỗng. Named segment bundle giữ phạm vi cũ, maintenance_assets rỗng. Snapshot thay cache: done/đổi người/xã/cancel biến mất, return xuất hiện lại. Push tái dùng start/complete, kiểm capability mỗi op + UUID replay nguyên tử; không create WO/manual-history op. Ảnh vẫn upload ngoài JSON giữa start và complete. |
| AM-B10 | Migration mới `20261209153950_AddMaintenanceWorkOrders`; node-target FK DB-only `fk_wo_asset_target_node_same_commune` tới identity, không thêm project ref ngược. Giữ FK history→WO của C. Down từ chối khi còn WO bảo trì/target/audit có kind maintenance, trước mọi DROP; không relabel/xoá lịch sử để rollback. Copy PLAN thêm target sau WO/assets/identity, giữ closure qua identity. App rollback giữ schema và phải hiểu fifth kind khi đã có dữ liệu. |

[Đặc tả và rollout WP5/WP6](asset-maintenance.md#maintenance-work-orders--run-b).
AM-B1 supersedes dòng ghi chú “Run B có thể nhắm cột” trong AM-C10/addendum cũ; **Run B không nhận cột/bóng**.
Chưa xác nhận consumer rollout; bằng chứng build và giới hạn test ở tracking/result, không coi SELF-SIGNED là Contract đã hợp nhất.

## ASSET-MAINTENANCE — sổ tài sản và lịch sử bảo trì C (09/12/2026)

**Mỹ duyệt toàn bộ đề xuất Phase 1 ngày 09/12/2026; bề mặt API SELF-SIGNED, nền tạm tới FW.**
Không tăng version Contract trong lượt này; im lặng với thay đổi API là ESCALATE, không phải approve.
Đặc tả consumer đầy đủ: [asset-maintenance.md](asset-maintenance.md). Phần C độc lập với luồng phiếu.

| Mã | Quyết định áp dụng cho C |
|---|---|
| AM-C1 | Thêm tám trường nullable, không backfill/default: tủ `install_date`, `managing_unit`, `rated_capacity_kva`, `maintenance_interval_months`; node `install_date`, `maintenance_interval_months`; cột `install_date`, `managing_unit`. Capacity hữu hạn >0; interval 1..120; đơn vị trim, blank→null, tối đa 256 ký tự. Ngày lắp là ngày cấu trúc/thiết bị tương ứng, không thay ngày lắp bóng trên bản đồ. |
| AM-C2 | Chỉ inventory `/assets/*` nhận/trả các trường mới. POST thiếu/null→null; PUT thiếu **giữ**, null **xoá**, riêng tám trường này (D-3). Trường cũ giữ ngữ nghĩa thay toàn phần. Tủ/node thêm thời điểm bảo trì gần nhất, ngày đến hạn và `maintenance_status`; tủ thêm `feeder_count` suy từ mạch. Không thêm các trường này vào `/iot/nodes`, map hoặc bundle. |
| AM-C3 | `POST /assets/maintenance` chỉ `ManageAssets` (Manager), bắt buộc `client_op_id`, đối tượng `cabinet|iot_node`, người thực hiện và ghi chú trim 1..2000. Giờ thực hiện UTC hữu hạn, ≤server now+5 phút, không giới hạn tuổi lịch sử; performer có tài khoản thuộc xã tài sản hoặc chính Manager nhập. Audit giữ người nhập, không lấy performer làm actor. Server suy xã/source, `work_order_id` không nhận từ body. 201 + Location; retry giống dữ kiện chuẩn hoá→200, khác→409 `IDEMPOTENCY_CONFLICT`, không thêm audit. |
| AM-C4 | `asset_maintenance` ở Assets: AMT tối thiểu sáu chữ số, typed XOR cabinet/node, FKs Restrict cùng xã, append-only ở EF và trigger SQL; đúng một audit cùng SaveChanges/transaction. Node FK tới retained identity; log mới cần active node, chỉ `calibration_rig|simulated`. Source chụp từ chính tài sản dưới khoá; đổi source sau này không sửa lịch sử. FK optional WO có ở DB, không đổi nghiệp vụ phiếu. |
| AM-C5 | `GET /assets/maintenance` và `/{maintenanceId}` dùng `ReadNetwork` (bốn vai trò), không cấp quyền xem phiếu được liên kết. Phân trang JSON và lọc/sort theo đặc tả; explicit xã ngoài scope→403, ID ngoài scope→404 `ASSET_NOT_FOUND`. Không có sửa/xoá lịch sử. |
| AM-C6 | **Cập nhật đã chốt ngày 11/12/2026 theo đề nghị WP5.** `last_maintained_at = MAX(performed_at)`; mốc tính hạn là ngày địa phương của lần bảo dưỡng gần nhất theo `WorkOrders:Agenda:TimeZone`, hoặc `install_date` nếu chưa có lịch sử. Cộng chu kỳ theo tháng lịch, chặn ở cuối tháng. Thiếu mốc hoặc chu kỳ → `next_maintenance_due=null`, `maintenance_status=unknown`. Hôm nay → `due`, trước hôm nay → `overdue`, sau hôm nay → `upcoming`. Dùng chung cho `GET /assets/maintenance-due`, danh sách/chi tiết `/assets/cabinets` và `/assets/iot-nodes`, `/work-orders/{id}/assets` và `/sync/bundle` (`maintenance_assets`). Danh sách đến hạn chỉ Manager, mặc định due+overdue; lọc/đếm/sort/page trên hợp tủ và active node trong SQL, null cuối cả hai chiều. Node đã xoá chỉ còn lịch sử. Việc lấy ngày lắp làm mốc không tạo lịch sử bảo dưỡng. |
| AM-C7 | Migration `AddAssetRegisterAndMaintenanceHistory`; rollback từ chối nếu còn trường đăng ký mới có giá trị, log hoặc audit bảo trì. Rollback app giữ schema cộng thêm. Copy PLAN giữ lịch sử node đã xoá qua identity; bỏ dòng có performer/cha không thuộc tập được chép, không đổi attribution. Không job tự tạo phiếu hay import/export Excel. C3 mở rộng pole-last-maintenance theo AM-C9. |
| AM-C8 | **C3 — Mỹ ký addendum “Cách A” 09/12/2026.** Manual POST/history nhận `asset_kind=pole`; `asset_maintenance` thêm nullable `pole_id`, typed XOR tủ/node/cột, FK `(pole_id, commune_id)` → pole Restrict chỉ ở DB, dùng lại `ak_pole_photo_target` (không biến xã của cột thành key EF), index dẫn đầu xã và giữ index xã đầy đủ. Copy source từ cột dưới khoá, giữ các luật Manager, audit, bất biến, idempotency. Migration mới `20261209143231_AddPoleAssetMaintenance`; không sửa migration C1. Down từ chối nếu còn dòng/tham chiếu cột, giữ nguyên log tủ/node khi được rollback. |
| AM-C9 | **Thay nghĩa `last_maintained_at` của PR #348 / PLM:** ở chi tiết map, danh sách/chi tiết inventory cột, lấy thời điểm muộn hơn giữa repair hợp lệ theo `IPoleMaintenanceLookup` và `MAX(performed_at)` lịch sử cột. Thêm `last_maintenance_source=repair|maintenance|null`; `last_maintenance_work_order_id` chỉ có khi repair thắng. Hoà thời điểm giữ repair; không nguồn thì cả ba null. Giữ nguyên phạm vi xã và bộ lọc người được giao của repair; log tay chỉ theo xã. Không sao repair vào log. Giữ nguyên port materialized của #348 và source WorkOrders: một query tập hợp mỗi nguồn cho toàn trang (hai query, không N+1), hợp kết quả ở Assets. |
| AM-C10 | Cột **không** có `maintenance_interval_months`, không nằm trong `/assets/maintenance-due` (`asset_kind=pole` → 400), không thêm vào GeoJSON bbox/sync. Ghi chú Run B có thể nhắm cột đã bị addendum cuối và AM-B1 huỷ; B chỉ tủ/node; không đổi `task_kind`, WorkOrders hay Sync trong C3. |
| AM-C11 | **Cộng thêm, theo yêu cầu WP5 11/12/2026.** `active_maintenance_work_order_id` (string\|null) trên item `GET /assets/maintenance-due`, danh sách/chi tiết `/assets/cabinets` và `/assets/iot-nodes`: phiếu maintenance có target **chưa release** giữ tài sản — đúng điều kiện 409 `ASSET_ALREADY_IN_MAINTENANCE` (AM-B5), gồm cả done chưa verify và bị trả về; null sau verify/cancel. Một định nghĩa (`ActiveAssetMaintenanceLookup.Holding`) cho cả 409 lẫn trường đọc, hỏi qua port `IActiveAssetMaintenanceLookup`. Inventory đọc bằng `ReadNetwork`: chỉ lộ mã phiếu như `work_order_id` của lịch sử (AM-C5), không cấp quyền mở phiếu. Không thêm vào `/iot/nodes`, map, bundle. |

WP5 cần editor trường mới, history/due và UUID retry; WP6 có thể đọc trường cộng thêm ở inventory/history.
Bridge/source POST/PUT `/iot/nodes` từ chối hai trường register node (kể cả null) bằng 400 + `details.field`,
không nhận rồi bỏ qua; dùng `/assets/iot-nodes` để sửa.
Chưa xác nhận hai consumer đã nhận thay đổi. **C giữ nguyên bốn giá trị `task_kind`, quyền và mọi luồng WorkOrders/Sync**;
quyết định kind `maintenance`, log tại done, target/evidence/offline thuộc lượt B, không được coi là đã có trong API này.
Chạy PostGIS/break-tests, xuất raw OpenAPI→generator→lint và kiểm client theo quy trình trước phát hành; trạng thái ở `tracking.html`.

## REPAIR-FIXTURE-CHANGES — khai bộ đèn khi kết thúc phiếu sửa chữa (11/12/2026)

**SELF-SIGNED — Mỹ chốt D-1…D-10 theo đề xuất ngày 11/12/2026**, theo yêu cầu WP6 cùng ngày. Đặc tả đầy đủ:
`.ai/tasks/REPAIR-FIXTURE-CHANGES.md`. Chạm bề mặt API: nền tạm cho tới FW kế tiếp. Phase 2 đã hiện thực; chờ chạy PostGIS/phá thử và tái sinh OpenAPI trước phát hành.

| Mã | Quyết định |
|---|---|
| RFC-1 | `complete` / `/sync/push` phiếu `repair` nhận `fixture_changes[]` (`pole_id`, `action` = `repaired_in_place \| replaced \| installed_new \| not_fixed`, `replaced_on`, `manufacturer`, `lamp_model`, `lamp_code`, `lamp_watt`, `lamp_count`, `warranty_months`, `label_photo_missing_reason`, `note`). Phiếu khác gửi → 400. Server lưu `old_fixture_id`. Nộp lại thay toàn bộ. Bộ đèn chỉ ghi lúc **verify** (D-1). |
| RFC-2 | `not_fixed` bắt buộc `note`. Sau verify, sự cố của cột đó **giữ `in_progress`**, link được release; ghép lại vào phiếu mới được. Không đổi luồng `fault_status`. Phiếu vẫn `verified` được dù không đóng sự cố nào (D-2). |
| RFC-3 | Bắt buộc khai mọi cột có `work_order_fault_ids` (kể cả phiếu sửa mạch); thiếu → 409 `FIXTURE_CHANGES_REQUIRED` (D-3). |
| RFC-4 | Kiểm ở cả complete lẫn verify: `replaced` cần bộ đang lắp (`FIXTURE_NOT_IN_SERVICE`), `installed_new` cần cột trống (`FIXTURE_ALREADY_IN_SERVICE`), `repaired_in_place` không bắt (ghi `fixture_missing` khi cột chưa có bộ, D-4). Verify: bộ đang lắp khác `old_fixture_id` → 409 `FIXTURE_STATE_CHANGED`, không tự gỡ. |
| RFC-5 | `replaced_on` (date) do kỹ sư khai, giữ qua nộp lại; là ngày gỡ, ngày lắp và mốc bảo hành. Không sau hôm nay (giờ địa phương), không trước `assigned_at` (D-6). |
| RFC-6 | `warranty_months` (0..120): `warranty_expiry = replaced_on + tháng`; **0 → `warranty_expiry = replaced_on`** (hết bảo hành ngay), null → `warranty_expiry` null. Không lưu `warranty_months`, không thêm giá trị `warranty_status` (D-7). |
| RFC-7 | Evidence `kind` thêm `fixture_label` (chỉ phiếu `repair`, bắt buộc `pole_id` thuộc phiếu). Bắt buộc với `replaced` / `installed_new` trừ khi có `label_photo_missing_reason` → 409 `FIXTURE_LABEL_REQUIRED` (D-8). |
| RFC-8 | `lamp_code` tuỳ chọn; trùng trong xã (kể cả bộ đã gỡ, giữ index hiện có) → 409 `LAMP_CODE_TAKEN`, áp cả inventory (D-9). |
| RFC-9 | Bảng mới `work_order_fixture_change` (khoá `(work_order_id, pole_id)`, theo xã, FK Restrict, không cascade); cột `fixture.manufacturer` text ≤128 nullable (D-5, D-10). |
| RFC-10 | `GET /work-orders/{id}` trả `fixture_changes[]` kèm `old_fixture_id`, `new_fixture_id`. Lỗi theo cột mang `details.pole_ids` qua HTTP lẫn sync. Cùng Phase 2: `/work-orders/{id}/poles` thêm `fixture_id`, `warranty_expiry`, `manufacturer`, `lamp_model`; inventory bộ đèn thêm `manufacturer`. |
| RFC-11 | Verify công bố `normal` cho mọi cột khai `replaced` / `installed_new` / `repaired_in_place` (mở rộng RS-2), `other_open_fault` vẫn áp; **mốc vẫn `completed_at` theo RS-3**, không dùng giờ verify (D-11). |
| RFC-12 | `WorkOrders:RequireFixtureChanges` (mặc định `false`): tắt thì thiếu `fixture_changes` chạy như cũ; có gửi thì kiểm đầy đủ. Bật khi app WP6 mới phát hành (D-12). |
| RFC-13 | Đợt sau: cờ "Cần đổi bảo hành", API bộ đèn đã gỡ, `installed_by_work_order_id` (D-13). WP5 hiện "Không bảo hành" khi `warranty_expiry = install_date`. |

Ghi chú hiện thực Phase 2 (11/12): `WarrantyWindow` giữ luật ngày hết hạn vẫn được bảo hành hết ngày đó;
0 tháng lưu đúng ngày thay, nên `expiring` trong ngày thay và `expired` từ hôm sau (không đổi enum/định nghĩa).
`note` 2.000 ký tự giữ trên báo cáo, không chép vào `fixture.note` giới hạn 1.000. Ngày gỡ vẫn không được trước
ngày lắp của bộ cũ (CHECK hiện hữu), sai trả 400 theo cột. Inventory trước đây chỉ đọc `lamp_code`/`lamp_model`;
POST/PUT nay nhận hai trường này cùng `manufacturer` để áp kiểm trùng mã; PUT **thiếu thì giữ, null thì xoá** (như AM-C2), để form cũ không xoá mất mã đèn.
`conflicts[]` của sync thêm `details` để giữ `pole_ids`. Nộp lại thay toàn bộ nội dung/tập cột;
key còn lại được cập nhật tại chỗ trong EF, key bỏ đi bị xoá, tất cả chung transaction và audit `Completed`.

### REPAIR-FIXTURE-PENDING — hai luật bổ sung (11/12/2026)

**SELF-SIGNED — Mỹ duyệt 11/12/2026.** Chạm bề mặt API (thêm một ca 409 và một `reason_code`): nền tạm cho tới FW kế tiếp.
Không đổi schema. Ticket `.ai/tasks/REPAIR-FIXTURE-PENDING.md`.

| Mã | Quyết định |
|---|---|
| RFC-14 | Khi `complete` có khai báo (hoặc `RequireFixtureChanges` bật): mỗi cột có sự cố trên phiếu, trừ cột khai `not_fixed`, phải có ảnh `after` gắn `pole_id` → thiếu là 409 `AFTER_EVIDENCE_REQUIRED` kèm `details.pole_ids`. Luật một ảnh `after` cho cả phiếu giữ nguyên. App cũ (không khai, cờ tắt) không đổi. Chỉ kiểm lúc `complete`, phiếu đang chờ duyệt không bị chặn lại ở `verify`. |
| RFC-15 | Ảnh cột có số đo `protocol` được xác nhận ON, ở đêm từ `replaced_on` trở đi, khi cột có khai báo `replaced` / `installed_new` trên phiếu chưa `verified` / `cancelled` (kể cả đang bị trả lại): `classified_as = normal`, `reason_codes = ["replacement_pending"]`, không chấm `dim`, không phản bác `dim` đang có, không vào baseline. OFF vẫn chấm như cũ. Kết quả bất biến: số đo đó không được chấm lại sau khi duyệt. |

Chưa phủ: ảnh quyết định **trước khi** khai báo tới server (kỹ sư còn offline) vẫn chấm theo bộ cũ; số đo của bộ cũ quyết định
**sau khi** đã `verified` được gắn vào bộ mới; đường sweep video không đổi.

### REPAIR-FIXTURE-WEB — các trường đọc phục vụ màn duyệt WP5 (12/12/2026)

Theo yêu cầu WP5. Các thay đổi dùng schema hiện có.

| Mã | Hợp đồng bổ sung |
|---|---|
| RFW-1 | `GET /map/poles/{pole_id}` trả `manufacturer`, `lamp_model` và `lamp_code` trên `fixture` và từng phần tử `fixtures[]`. Giá trị chưa nhập là null. |
| RFW-2 | `GET /work-orders/{id}` đọc lại bộ theo `old_fixture_id` và cùng xã, kể cả sau khi tháo. `fixture_changes[]` thêm `old_manufacturer`, `old_lamp_model`, `old_lamp_code`, `old_lamp_watt`, `old_lamp_count`, `old_install_date`, `old_warranty_expiry`. Các trường phản ánh hồ sơ đang lưu tại thời điểm đọc và là null nếu phiếu chưa từng có bộ cũ. |
| RFW-3 | Chi tiết phiếu thêm `last_returned_at` (UTC từ audit `Returned`, null nếu chưa từng trả). WP5 có thể nhận diện ảnh tải lên sau lần trả bằng `uploaded_at > last_returned_at`. Giữ toàn bộ ảnh và luật kiểm RFC-14. |
| RFW-4 | Riêng `GET /statistics/asset-warranty`, bộ đèn đang lắp có `warranty_expiry = install_date` mang trạng thái `no_warranty` và `days_remaining: null`. `counts[].no_warranty` là nhóm riêng, tính trong `total`. `status=no_warranty` dùng được một mình hoặc cùng các trạng thái cũ, cả JSON và CSV. Inventory và `/statistics/warranty` vẫn dùng `WarrantyWindow` như RFC-6. |

Giữ `WorkOrders:RequireFixtureChanges` mặc định tắt. Chỉ cân nhắc bật sau khi Thịnh xác nhận WP6 gửi `pole_id` cho ảnh trước/sau và phiên bản đã phát hành. Đợt RFC-13 tiếp theo gồm API bộ đèn đã tháo, cờ đổi bảo hành, liên kết phiếu lắp và tóm tắt thay đèn đang chờ duyệt trên inventory.

## DASHBOARD-REPORT-PDF — gửi báo cáo dashboard qua email (05/12/2026)

- **Quyết định WP5 và BE (05/12/2026).** `POST /api/v1/statistics/report-email` dùng capability
  `cap:send_statistics_report` chỉ dành cho Manager. Xã lấy từ JWT và đối chiếu phân công hiện tại trong DB.
  FE tạo PDF và gửi `multipart/form-data` với `file`, `target` và hai trường tùy chọn `segment_id`, `note`.
- `target=superiors` gửi từng thư riêng cho Superior cùng xã, không khóa và đã đặt mật khẩu.
  Nếu danh sách trống, trả 409 `NO_REPORT_RECIPIENT`. `target=self` gửi đến email tài khoản hiện tại.
  Hỗ trợ hai giá trị target này. Trường `recipients` trong request trả 400 với `details.field=recipients`.
  Chỉ đặt Reply-To bằng email Quản lý khi gửi cấp trên. From tiếp tục lấy từ cấu hình SMTP.
- Tuyến có tồn tại nhưng thuộc xã khác trả 403 `SEGMENT_NOT_ACCESSIBLE`. Tuyến không tồn tại trả
  404 `SEGMENT_NOT_FOUND`. Cả hai lỗi có `details.field=segment_id`. Lỗi 400 khi kiểm tra từng trường
  có `details.field`. Lời nhắn tối đa 1.000 ký tự, dạng text và được HTML-encode khi dựng thư.
- Nhận một file có MIME `application/pdf` và tiền tố `%PDF-`. File thiếu hoặc rỗng trả 400.
  MIME hoặc tiền tố sai trả 415 `UNSUPPORTED_MEDIA_TYPE`. File trên 5 MiB hoặc request tới BE
  vượt 6 MiB trả 413 JSON `REPORT_FILE_TOO_LARGE`. Giữ file trong bộ nhớ lúc gửi và đặt tên theo
  `bao-cao-dashboard-{commune_id}-{yyyyMMdd-HHmm}.pdf`, giờ Việt Nam.
- 200 khi có ít nhất một lượt gửi thành công, trả `file_name`, `sent_count`, `failed_count` và
  `recipients: [{ display_name, status }]`. `display_name` là FullName, `status` là `sent` hoặc `failed`.
  `sent` phản ánh kết quả SMTP. Gửi lỗi toàn bộ trả 502 `MAIL_SEND_FAILED`.
- Mỗi request tính một lượt vào cửa sổ theo ID tài khoản. Mặc định 10 lượt/60 phút tại
  `RateLimits:ReportMail`. 429 có `Retry-After` tính bằng giây, header được mở cho trình duyệt qua CORS.
- Một audit `dashboard_report` lưu kết quả mỗi request đã bắt đầu gửi, gồm ID người gửi, xã, target, tuyến,
  cỡ file, SHA-256 và ID Superior đã thử gửi. Audit phân biệt lượt chưa thử và lượt chưa biết kết quả khi người gọi ngắt kết nối.
  Email người nhận, lời nhắn và nội dung PDF nằm ngoài audit và log. Cần áp migration mở rộng loại audit trước khi bật API.
  Mỗi lần gửi lại là một lượt gửi mới.

## CITIZEN-PHOTO-GPS — đối chiếu vị trí lúc chụp ảnh phản ánh (03/12/2026)

| | |
|---|---|
| **Decision** | **SELF-SIGNED**, nền tạm tới FW. WP5 đọc GPS và giờ chụp từ file gốc trước khi chuyển ảnh sang JPEG. BE trả khoảng cách đến cột gắn với mã QR để Quản lý đối chiếu. |
| **Decision maker** | Mỹ (BE1), duyệt triển khai sau review qua provider. |
| **Date** | 03/12/2026. |
| **Scope** | Bổ sung multipart ở `POST /api/v1/public/reports`, chi tiết ở `GET /api/v1/citizen-reports/{report_id}` và hai cột nullable ở `citizen_photo`. |

| Mã | Quyết định |
|---|---|
| CPG-1 | Dùng ba khóa multipart tùy chọn `photo_lat`, `photo_lng`, `photo_taken_at`. Với mỗi khóa được gửi, lặp **đúng một phần theo từng file** `photos`, theo thứ tự file, dùng chuỗi rỗng cho ảnh thiếu giá trị. Bỏ hẳn một khóa tương đương để trống khóa đó ở mọi ảnh. GPS từng ảnh là cặp WGS 84 hữu hạn (`lat` trong [−90, 90], `lng` trong [−180, 180], dấu chấm thập phân); giờ chụp độc lập với GPS, ISO 8601 có `Z` hoặc offset. WP5 để trống nếu EXIF thiếu múi giờ và không xác định được thời điểm chụp. Sai số lượng phần, tọa độ lẻ cặp hoặc giá trị sai định dạng/phạm vi → 400 `VALIDATION_FAILED` theo tên khóa, không nhắc lại tọa độ. |
| CPG-2 | Tính `distance_m` bằng `SpatialFunctions.DistanceMeters` tới vị trí cột từ mã QR tại lúc tiếp nhận. Chỉ ảnh giữ lại theo hạn mức được đo và có bản ghi. Nếu không chiếu được GPS của ảnh sẽ giữ sang EPSG:3405, trả 400 `VALIDATION_FAILED` trước khi ghi bất kỳ object nào. Lưu hai cột nullable `distance_m` (`double precision`, hữu hạn và ≥ 0) và `taken_at` (`timestamptz`, UTC). GPS ảnh chỉ dùng để tính và đối chiếu nội dung gửi lại. Tọa độ thô không đi vào DB, object, audit hay log. Cả JPEG lưu và thumbnail tiếp tục loại EXIF theo PB-5. |
| CPG-3 | Mỗi `CitizenPhotoItem` trong chi tiết có `distance_m: number \| null` và `taken_at: string \| null` (UTC hậu tố `Z`). Thiếu GPS hoặc giờ chụp thì trường tương ứng là `null`. Ảnh cũ có cả hai giá trị `null`. Giữ quy tắc PC-4, chỉ người có quyền duyệt trong phạm vi xã nhận danh sách ảnh và metadata theo ảnh. Giờ chụp và GPS do client cung cấp. |
| CPG-4 | Trả `photo_far_threshold_m: number` trong `CitizenReportDetail`, lấy từ `Citizen:PhotoFarThresholdMeters` (mặc định 50 m, hữu hạn và dương). WP5 đánh dấu ảnh khi `distance_m > photo_far_threshold_m`. Khoảng cách là gợi ý cho Quản lý vì GPS chỉ cho biết nơi máy ảnh đứng và do client cung cấp. `far_from_pole` của lượt gửi tiếp tục dùng `Citizen:FarFromPoleMeters` và `lat`/`lng` lúc gửi. |

`client_op_id` tiếp tục áp PB-3. BE băm metadata đã chuẩn hóa theo thứ tự từng ảnh khi có giá trị. Bỏ hẳn khóa
và gửi toàn giá trị rỗng có cùng nghĩa. Lượt gửi không có metadata giữ nguyên định dạng băm cũ. Migration
`AddCitizenPhotoCaptureMetadata` thêm hai cột nullable, không backfill.

Triển khai migration và BE trước khi WP5 bắt đầu gửi trường mới. WP5 giữ nguyên payload khi thử lại cùng `client_op_id`,
kể cả lượt đã bắt đầu trước khi bật tính năng.
Khi quay lui, tắt gửi metadata ở WP5 và quay lui ứng dụng BE trước, giữ các cột để bảo toàn dữ liệu ảnh đã ghi. Bản BE cũ
có thể trả 409 với lượt gửi lại đã tạo bằng metadata trên bản mới.

## SURVEY-SLOT — một tuyến chỉ một phiếu khảo sát mỗi ngày (18/12/2026)

| | |
|---|---|
| **Nguồn** | Lỗi báo từ web: tuyến A đã có phiếu khảo sát `in_progress` của người B vẫn tạo thêm được phiếu khảo sát cùng ngày, cùng tuyến |
| **Decision maker** | Người dùng (Nguyễn Thành Ngọc) duyệt trong phiên sửa lỗi |
| **Chạm API** | **Mã lỗi mới** 409 `SURVEY_ALREADY_SCHEDULED` `details {segment_id, work_order_id, scheduled_date}` (`work_order_id` nullable) ở `POST /work-orders`, `/work-orders/batch` (kèm `index`, có thể có `conflicting_index`), `PATCH /work-orders/{id}`, `PUT /work-orders/{id}/assignee` (khi đổi ngày) |
| **Nền** | **SELF-SIGNED**, nền tạm tới FW kế tiếp. Không migration |
| **Consumer** | WP5: thêm câu thông báo cho mã này. **Chưa báo** |

- Chặn khi **bất kỳ** tuyến nào đã nằm trong phiếu `survey` chưa `cancelled` cùng `scheduled_date`, không phân biệt người được giao; `verified` vẫn giữ chỗ.
- Phiếu **không có** `scheduled_date` không bị chặn. Phiếu trùng đã có từ trước giữ nguyên; Quản lý huỷ tay.
- Canh ở service bằng advisory lock theo tuyến (`SurveySlots`), dùng chung với job định kỳ. DB không có ràng buộc.
- Slot tính liên xã; nếu phiếu giữ chỗ nằm ngoài quyền đọc, `work_order_id = null`.
- Hai item trong cùng batch trùng lịch: rollback toàn bộ batch, `work_order_id = null`, `conflicting_index` là index (từ 0) của item trước giữ chỗ; `index` vẫn là item lỗi. Xung đột với phiếu đã tồn tại và người gọi có quyền đọc vẫn trả ID phiếu.

## SURVEY-SCHED-2 — lịch định kỳ chống trùng theo NGÀY, không theo tuần (02/12/2026)

| | |
|---|---|
| **Nguồn** | Yêu cầu chọn nhiều ngày khảo sát trong tuần cho một tuyến (web). Luật cũ nhận đủ các lịch (unique `(segment_id, day_of_week)`) nhưng mỗi tuần chỉ **lịch tạo trước** ra phiếu, không báo lỗi |
| **Decision maker** | **Mỹ (Dylan), 02/12/2026**, chọn phương án B (chống trùng theo ngày) thay vì giữ một ngày/tuần hoặc hạn mức theo tuần |
| **Chạm API** | Request / response **không đổi**; đổi **hành vi** job `survey_recurring_generate`. Thay lớp chống trùng thứ hai của SURVEY-SCHED-1 |
| **Nền** | **SELF-SIGNED**, nền tạm tới FW kế tiếp. Không migration |

- Job chỉ bỏ qua ngày `D` của lịch khi đã có phiếu `survey` chưa `cancelled`, chứa tuyến đó trong `work_order_segment`, có
  `scheduled_date = D` (mọi nguồn, kể cả tạo tay). Không ghi receipt; huỷ hoặc dời phiếu đó đi thì lần chạy sau sinh nếu `D` chưa qua.
- Tuyến có lịch ở N thứ trong tuần ra **N phiếu**. Web tạo mỗi thứ một lịch như API hiện có.
- ⚠️ **Đổi so với trước:** phiếu khảo sát tạo tay vào **ngày khác** trong tuần **không còn** thay cho phiếu định kỳ. Dư chuyến thì
  Quản lý huỷ phiếu định kỳ; receipt giữ nên không sinh lại.
- Lớp một (PK `(schedule_id, scheduled_date)`) giữ nguyên. Huỷ phiếu đã sinh không còn khiến lịch khác cùng tuyến sinh bù.
- Khi triển khai: tuyến đã có sẵn nhiều lịch sẽ ra thêm phiếu cho các ngày còn trong cửa sổ sinh.

**Rollback:** revert code — phiếu và receipt đã sinh giữ nguyên.

**Phải báo:** WP5 (chọn nhiều ngày được; phiếu tay khác ngày không còn chặn). Chưa báo.

## TIE-WAIT-1 — bằng tải thì chọn người chờ lâu nhất (18/12/2026)

| | |
|---|---|
| **Nguồn** | Bằng tải tuần và ngày thì luật cũ luôn chọn user ID nhỏ nhất; đầu tuần ai cũng 0 nên một người nhận trước |
| **Decision maker** | Người dùng yêu cầu trong phiên làm việc 18/12/2026, chọn thay cho random và giữ nguyên |
| **Chạm API** | Request / response **không đổi**; đổi **người được gợi ý / được giao** ở `survey_recurring_generate` và auto-dispatch |
| **Nền** | **SELF-SIGNED**, nền tạm tới FW kế tiếp. Không migration |

- Thứ tự mới của `EngineerLoadBoard` (cả `Select` và `SelectOn`): tải tuần → tải ngày → **ngày có phiếu gần nhất TRƯỚC ngày đang xếp**
  (càng cũ càng trước, chưa từng được giao đứng đầu) → user ID length/ordinal. Thay đoạn phá hoà ghi ở SURVEY-SCHED-1 và auto-dispatch.
- "Được giao" tính theo `scheduled_date` của phiếu chưa `cancelled`, mọi loại; không theo lúc bấm giao. Phạm vi xã như cách đếm tải
  sẵn có (định kỳ: mọi xã; auto-dispatch: xã của người gọi).

## CITIZEN-FE-ASKS — số liệu chờ duyệt và kiểu nullable cho FE (02/12/2026)

| | |
|---|---|
| **Nguồn** | Tin nhắn FE sau khi merge PR web #188 (dashboard Quản lý bỏ thẻ "mức khớp", đổi chữ "spam") |
| **Decision maker** | **Mỹ (Dylan), 02/12/2026** |
| **Chạm API** | Cộng thêm một khối vào ST-14; đổi mô tả spec (kiểu sinh) cho vài trường Citizen. Dây JSON không đổi giá trị, không enum mới, không capability mới |
| **Nền** | **SELF-SIGNED**, nền tạm tới FW kế tiếp |

| Mã | Quyết định |
|---|---|
| CCA-7 | `GET /api/v1/statistics/citizen-screening`: mỗi khối `data_source` thêm **`pending{by_verdict{cv_off,cv_on,inconclusive,not_analyzed,no_photo}, contradicted}`** — cùng định nghĩa với `by_verdict` / `contradicted` nhưng **chỉ báo cáo còn `pending`** (cộng = `by_status.pending`). `by_verdict`, `contradicted`, `agreement`, `by_claim`, `by_night`, `top_poles` giữ nguyên, vẫn tính mọi trạng thái. Lý do: báo cáo đã từ chối vẫn nằm trong thẻ CV nên Quản lý tưởng còn việc. Chưa có `by_claim` theo pending: FE chưa cần |
| CCA-8 | Spec đánh dấu nullable cho trường `$ref` có thể null **của module Citizen** bằng `{type, allOf:[$ref], nullable:true}` (`NullableReferenceSchemaFilter`): `CitizenPhotoItem.ai_hint`, `CitizenSubmissionItem.photos_dropped`, `CitizenReportPole.location`, `AcceptCitizenReportRequest.fault_type` / `severity`. `required` giữ nguyên (khoá luôn có, giá trị có thể null). **Giới hạn ở Citizen có chủ ý:** cùng quy tắc sẽ đổi ~100 trường ở mọi module và đổi kiểu FE / mobile sinh ra; mở rộng là quyết định của WP5 / WP6, không phải hệ quả phụ |
| CCA-9 | Field `agreement` của ST-14 **giữ** trong API dù FE đã bỏ khỏi dashboard: Quản lý thấy gợi ý CV trước khi quyết nên quyết định không còn độc lập với CV, **không dùng làm số đo model**. Đo model theo field verification, precision / recall từng lớp (CLAUDE.md). Chưa quyết có chuyển sang trang Admin |

**Phải báo WP5:** dùng `pending` cho khối "việc cần làm"; sau `npm run gen` các trường CCA-8 thành `T | null`, FE bỏ phần tự xử lý null.

## CITIZEN-ACCEPT-DETECTED — duyệt QR tạo sự cố chờ xác nhận (02/12/2026)

| | |
|---|---|
| **Nguồn** | Ticket `CITIZEN-ACCEPT-DETECTED`; ảnh người dân chưa đủ tin để xác nhận sự cố ngay |
| **Decision maker** | **Mỹ (Dylan), 02/12/2026** |
| **Chạm API** | Đổi hành vi `POST /citizen-reports/{id}/accept`: sự cố mới là `detected`; không đổi field, enum hay capability |
| **Nền** | **SELF-SIGNED**, nền tạm tới FW kế tiếp; **D-18 (12/10/2026) → superseded by CAD-1**, thay phần xác nhận ngay của CQ-3 / PC-6 |

| Mã | Quyết định |
|---|---|
| CAD-1 | Quản lý accept chỉ sàng lọc báo cáo QR: tạo `field_report` ở **`detected`**, `reported_by` là Quản lý duyệt; `confirmed_by` / `confirmed_at` **null** tới lúc xác nhận. Giữ dữ liệu cột, thời điểm lượt gửi sớm nhất, liên kết `report_id → fault_id`, khoá và kiểm trùng của PC-6. Mỗi save đúng một audit: fault `created` **không có khoá `confirmed_by`**, report `accepted` ở save kế tiếp, cùng transaction. Không thêm thông báo khi accept |
| CAD-2 | Dùng luồng kiểm tra FR-2a sẵn có: tạo / giao phiếu inspection → kỹ sư start / complete với `fault_present` → **Quản lý verify** mới chuyển `detected → confirmed`; `confirmed_by` là **Quản lý nghiệm thu**, không mặc định người accept. Inspection nhận mọi sự cố mở; đề xuất lịch / auto-dispatch chỉ đề xuất inspection cho `detected`, không đòi nguồn CV. Kỹ sư không tự confirm |
| CAD-3 | `fault_absent` trên sự cố **`field_report`** khi verify inspection **giữ `detected`**, giải phóng liên kết phiếu; Quản lý cần **PATCH `rejected` thủ công** (hoặc tổ chức kiểm tra lại). Không tự reject nguồn không phải IoT. Quản lý vẫn có thể PATCH confirm / reject trực tiếp với `ReviewFaults`; repair phải chờ sự cố được confirmed |
| CAD-4 | Không migration / sửa dữ liệu cũ: sự cố QR đã `confirmed` giữ nguyên. `detected` vẫn là sự cố mở cho danh sách, bản đồ, sync và kiểm trùng; QR thứ hai cùng cột + loại → 409 `OPEN_FAULT_EXISTS`, có thể merge vào sự cố detected mà không đổi nó. Accept / verify inspection không công bố trạng thái đèn; thống kê QR vẫn đếm quyết định sàng lọc, không phải kết quả xác nhận cuối cùng |

**Rollback:** trả ứng dụng về hành vi xác nhận ngay của D-18 cho lượt accept mới; giữ dữ liệu và audit đã ghi, không hồi tố.

**Phải báo WP5 / WP6:** accepted QR fault là **`detected`**; **repair phải chờ inspection verify hoặc Manager PATCH confirm**.
`fault_absent` trên fault `field_report` **vẫn detected, cần reject tay**; **fault confirmed cũ không đổi**.
Chưa báo; ticket này không sửa web / mobile và không gộp CITIZEN-CV-AUTO bước C.

## CITIZEN-CV-AUTO A — gợi ý ảnh QR tự chạy trong nền (02/12/2026)

| | |
|---|---|
| **Nguồn** | Ticket `CITIZEN-CV-AUTO`, chỉ bước A; hai vòng phản biện Codex |
| **Decision maker** | **Mỹ (Dylan), 02/12/2026**: chốt job theo lịch, giới hạn lượt và thời gian, giữ lần mở chi tiết làm dự phòng |
| **Chạm API** | Không đổi request / response / enum; đổi thời điểm gợi ý được lưu (PC-8, ST-14) |
| **Nền** | **SELF-SIGNED**, tiếp nối PC-* / ST-14, nền tạm tới FW kế tiếp. Không migration, bảng / cột hay project reference mới |

| Mã | Quyết định |
|---|---|
| CCA-1 | `citizen_photo_hint` là `IScheduledJob` trong Citizen, chu kỳ **1 phút sau lượt thành công**, dùng runner / lease BE-26 và hiện trên `GET /admin/system/status`; không worker riêng, không model trên request công khai |
| CCA-2 | Job tìm ảnh `ai_hint IS NULL` của báo cáo **pending**, mọi xã, cũ trước theo `received_at, length(photo_id), photo_id`; bỏ ảnh đang cooldown. Tìm bằng `JobContextFactory.Unscoped()` chỉ đọc, đọc lại / ghi qua `Open(xã của báo cáo)` và audit có correlation của job, không backdoor / `*` |
| CCA-3 | `Citizen:HintJobPhotosPerRun` mặc định **6** (1–50), `Citizen:HintJobBudgetSeconds` mặc định **20** (1–300). Ngân sách huỷ đi qua discovery, đọc / copy object, model, khoá và save; lease 300 s không là timeout. Hết ngân sách là lượt bình thường; caller huỷ vẫn truyền ra. Huỷ có tính hợp tác, không hứa chặn được thời gian khởi tạo model đồng bộ |
| CCA-4 | Job và lần mở chi tiết dùng chung `CitizenPhotoHintService`, chọn ảnh, backoff và conditional write. Model ngoài transaction / khoá; ghi từng ảnh với khoá report → photo, đọc lại điều kiện pending (job) và `ai_hint IS NULL` dưới khoá ảnh. Mỗi save đúng một audit `analyzed`, actor `cv`, giữ `artifact_version`; đua có thể chạy model hai lần nhưng chỉ lưu một lần. Chi tiết vẫn là dự phòng với `HintsPerRequest` và phạm vi trạng thái như trước |
| CCA-5 | Object / model lỗi hoặc model không chạy được → log cảnh báo, giữ hint null, cooldown 10 phút trong bộ nhớ và tiếp ảnh sau; không ghi `inconclusive` thay lỗi, không tăng lỗi scheduler chỉ vì một ảnh hỏng. Restart / instance khác có thể thử lại sớm. Không đổi luật model, ngưỡng sáng, phiên bản artifact hay tự quyết báo cáo |
| CCA-6 | ST-14 tiếp tục chỉ đọc hint đã lưu, giữ nguyên `by_verdict`, `contradicted`, `agreement`. Báo cáo **chưa ai mở** có thể đã có hint do job và không còn mặc định `not_analyzed`; job tắt / trễ / lỗi vẫn có thể còn `not_analyzed`. Polling dashboard và ưu tiên hàng chờ thuộc B / C, ngoài bước này |
| CCA-10 | **Mỹ chốt 20/12/2026, thay chu kỳ ở CCA-1:** `citizen_photo_hint` chạy lại **10 giây** sau lượt thành công (trước là 1 phút), để ảnh người dân có gợi ý trong khoảng 20 giây trở xuống khi hàng chờ ngắn, chưa tính thời gian model chạy. Runner hỏi job theo chu kỳ ngắn nhất đã đăng ký, nên cũng hỏi mỗi 10 giây. Giữ nguyên: không worker riêng, không model trên request công khai, 6 ảnh / 20 s mỗi lượt. Không đổi request / response / enum |
| CCA-11 | **Mỹ chốt 21/12/2026, nền tạm (SELF-SIGNED), thay luật "đúng một bóng" ở PC-8 / PP-* và chu kỳ ở CCA-10.** (1) Ảnh đơn (người dân, ảnh cột, frame clip) ra `on` / `off` khi **mọi bóng model thấy cùng một nhãn** và ảnh không sáng như ban ngày; `confidence` = cao nhất trong các bóng. Không thấy bóng nào, bóng khác nhãn nhau (một sáng một tắt), hoặc có điểm không hữu hạn → vẫn `inconclusive` (`multiple_lamps` khi có nhiều bóng). Lý do: cột có hai bóng cùng tắt (cần vươn + chóa giữa cột) bị trả "không kết luận" dù model thấy cả hai `out` (0,83 / 0,46). (2) Chuỗi băm luật đổi `citizen-hint:single-lamp;…` → `citizen-hint:same-label-lamps;…`, nên `artifact_version` (`…+cq-<12 hex>`) của hint **mới** khác hint cũ (BE-34); hàng cũ giữ phiên bản cũ, không tính lại. (3) `citizen_photo_hint` chạy lại **2 giây** sau lượt thành công (trước 10 giây), runner hỏi mỗi 2 giây: hint hiện trong vài giây sau khi người dân gửi, vẫn không chạy model trên request công khai. Không đổi request / response / enum / schema. **Rủi ro:** đèn xa ở nền ảnh cùng nhãn với đèn của cột có thể nâng một ảnh đáng lẽ `inconclusive` thành `off` / `on` — vẫn chỉ là gợi ý, người duyệt quyết. **Rollback:** trả `Classify` về `Count != 1` và chuỗi băm cũ; interval về 10 giây |
| CCA-12 | **Mỹ chốt 21/12/2026, nền tạm (SELF-SIGNED), để demo; nới "không model trên request công khai" ở CCA-1 / CCA-10 theo đúng một cách hẹp.** Sau khi `POST /public/reports` **đã commit** và gửi có ít nhất một ảnh giữ lại, server chạy nền (`CitizenHintKick`, không chờ trong request) đúng `CitizenPhotoHintJob.RunReportsAsync` cho báo cáo đó: hint hiện trong khoảng 1–2 giây thay vì chờ lượt job. Một kick tại một thời điểm (đang có kick thì gửi mới để job 2 giây lo), trần 6 ảnh / 20 s như CCA-3, dùng chung `CitizenPhotoHintService` nên ghi có điều kiện, backoff và audit `analyzed` (actor `cv`, correlation `citizen:hint-kick:<report_id>`) như job. Request không bao giờ chờ model, không bao giờ lỗi vì model; rate limit `public-report` (10 / phút / địa chỉ) vẫn là chốt chặn. Tắt khi `Jobs:Enabled = false` (test host). Không đổi request / response / enum / schema. **Rollback:** xoá `CitizenHintKick` và lời gọi ở `PublicReportService.SubmitAsync` — job 2 giây vẫn chạy |

**Rollback:** gỡ đăng ký job và trả lần mở chi tiết về đường cũ; giữ nguyên các hint / audit đã lưu, không đổi schema.

**Phải báo:** WP5 (chữ mô tả thời điểm chạy CV, bước B), WP6 / FW kế tiếp (CCA-6). Chưa báo.

## ROAD-ILLUMINANCE — ước tính độ rọi trung bình mặt đường, RI-1…RI-12 (01/12/2026)

| | |
|---|---|
| **Decision** | Chốt D-1…D-12 của ticket `ROAD-ILLUMINANCE` theo khuyến nghị sau Phase 1. `RI-n` tương ứng với `D-n` |
| **Decision maker** | **Mỹ (Dylan)**, trực tiếp 01/12/2026 ("Chốt tất cả"). Chạm DB và bề mặt API → `SELF-SIGNED`, là nền tạm cho tới FW kế tiếp |
| **Date** | 01/12/2026 |
| **Scope** | Chỉ ghi quyết định. **Chưa có code, migration hay endpoint**; Contract và OpenAPI chưa đổi |
| **Chưa chốt** | Điều kiện có dữ liệu đoạn thử trước **toàn bộ** Phase 2 vẫn giữ nguyên. Mã lỗi 409 của danh mục mẫu đèn chốt ở Phase 2 |

`Eavg = (Φ × U × K) / (W × d)` **chỉ để tham khảo kỹ thuật**. Không dùng để phân loại cột, tạo sự cố, thay baseline hay kết luận
đạt chuẩn. **Không đổi D-R31.**

| Mã | Quyết định |
|---|---|
| **RI-1** | Trường mới, đều nullable: `pole.mounting_height_m`, `pole.luminaire_offset_m`, `fixture.luminaire_model_id`, `road_segment.road_width_m`, `road_segment.maintenance_factor`, `road_segment.maintenance_factor_basis`. Trả ở danh sách và chi tiết tài sản, không thêm vào properties hay chi tiết cột trên bản đồ. Đổi bộ đèn hoặc cần đèn thì rà lại H và o |
| **RI-2** | `luminaire_model` là danh mục chung, **không thuộc xã**, bất biến ở cả EF và trigger DB. ID có prefix do DB sinh (`LUM-001`). Khoá duy nhất: hãng + mã mẫu + biến thể + công suất + `source_revision`, sau khi bỏ khoảng trắng thừa và không phân biệt hoa thường. `rated_watt` và `luminous_flux_lm` là của **cả bộ đèn**. Sửa mẫu sai bằng dòng mới có `replaces_model_id` (duy nhất, nullable). Không gán mới hay tính bằng mẫu đã bị thay |
| **RI-3** | Đường cong U lưu dạng JSONB trong cùng dòng với mẫu đèn. Service kiểm **toàn bộ** đường cong và giới hạn số điểm trước khi ghi. API dùng hai mảng `street_points`, `house_points`, không thêm enum |
| **RI-4** | Đọc danh mục và kết quả: `ReadNetwork`. Thêm mẫu, kể cả mẫu thay thế: `ManageAssets`. Không ai sửa hay xoá được mẫu đã ghi. Bản web đầu chỉ dành cho Quản lý. **Hệ quả đã chấp nhận:** Quản lý của một xã thay mẫu dùng chung thì xã khác phải trỏ lại bóng mới tính tiếp được |
| **RI-5** | W và K lưu ở tuyến. Kết quả ghi rõ giả định W và K không đổi trong đoạn. Web nhắc rà lại K khi đổi mẫu đèn |
| **RI-6** | Đoạn có ít nhất 3 cột; khoảng cách **đo tại chỗ** lệch so với trung bình `≤ 10%`. H và o mỗi loại chênh tối đa 0,2 m giữa các cột, rồi lấy trung bình. Cả hai ngưỡng là **giả định của nhóm, không lấy từ tiêu chuẩn**, cấu hình trong appsettings và phải xem lại sau đoạn thử |
| **RI-7** | Người dùng nhập đủ `số cột − 1` khoảng cách đo tại chỗ theo thứ tự từ cột đầu tới cột cuối. Server tính d và độ đều từ các số này. Vị trí trong hệ thống dùng để xác định, sắp thứ tự và đếm cột; d theo vị trí **chỉ để đối chiếu**. Bỏ xác nhận "vị trí đã kiểm tra" |
| **RI-8** | Trước khi tính, kiểm **cả tuyến** bằng truy vấn nội bộ chỉ trả có / không. Cột ngoài phạm vi người gọi hoặc thiếu toạ độ dùng chung lý do `segment_not_eligible`. Đó là lý do duy nhất, không kèm chi tiết. Nguồn của tuyến, mọi cột trong đoạn và bộ đèn của chúng phải giống nhau. **Mức lộ đã chấp nhận:** nếu mọi cột nhìn thấy đều có toạ độ, người gọi có thể suy ra tuyến có cột bị ẩn |
| **RI-9** | Không lưu góc lắp. Người dùng phải xác nhận góc lắp khớp với đường cong; kết quả ghi góc của đường cong. Đoạn thử có nhiều góc thì thêm trường trước khi dùng rộng hơn |
| **RI-10** | So `rated_watt` với `lamp_watt × lamp_count`; bản đầu chỉ nhận `lamp_count = 1`. Không khớp thì vẫn cho gán, nhưng không tính. Không tự sửa `lamp_watt` |
| **RI-11** | `GET /api/v1/assets/segments/{segment_id}/illuminance-estimate` nhận `from_pole_id`, `to_pole_id`, `spacing_m=32.1,32.5,…`, `single_sided=true`, `tilt_matches=true`. Đảo hai đầu thì đảo cả danh sách khoảng cách. Sai tham số hoặc thiếu xác nhận → 400; riêng sai số lượng khoảng cách chỉ báo **sau** kiểm tra RI-8. Tuyến, cột đầu hoặc cột cuối không tồn tại hay ngoài phạm vi → 404. Chưa đủ điều kiện → 200, `computable = false`, `eavg_lux = null` và các mã lý do cố định; không trả U hay d |
| **RI-12** | Với trường mới trên `PUT`: không gửi = giữ, `null` = xoá. K và căn cứ được kiểm sau khi ghép với giá trị cũ; chỉ xoá một trong hai → 400. Import cột / tuyến: ô trống giữ giá trị cũ. Import bóng dùng `luminaire_model_id`; workbook so khớp mẫu khi ô có giá trị, không sửa bộ đèn đã có. Export → import chỉ cần giữ nguyên dữ liệu với tài sản cùng xã, cùng nguồn và đủ mã tham chiếu |

**Vì sao cần RI-8:** phép kiểm độ đều có thể bỏ sót cột bị ẩn. Mô phỏng ẩn cột xen kẽ trên năm cột của SEG-004 làm d theo vị trí tăng
từ 32,70 m lên 65,39 m, nhưng độ lệch chỉ là 1,8%. Đây là mô phỏng, vì `luxmap_dev` không có tuyến chứa cột của xã khác. Bằng chứng:
`.ai/results/ROAD-ILLUMINANCE-p1.md`.

**Cần báo:** WP5 (form, danh mục, Excel, màn tính). WP6 chỉ bị ảnh hưởng nếu muốn hiển thị dữ liệu này. **Chưa báo nhóm.**

## WO-POLE-REF — mã cột, mã và tên tuyến trên `GET /work-orders/{id}/poles` (01/12/2026)

| | |
|---|---|
| **Nguồn** | Đề xuất của WP6 (Thịnh) |
| **Decision maker** | **Mỹ (Dylan), 01/12/2026**: chuyển đề xuất và yêu cầu hiện thực, cập nhật Contract + drift |
| **Chạm API** | **Có**, dạng **thêm**: ba khoá response. Đã gộp vào Contract v1.25 mục 5.5 (bổ sung WO-12) |
| **Nền** | **SELF-SIGNED**, nền tạm tới FW kế tiếp. Không migration |

| Mã | Quyết định |
|---|---|
| WPR-1 | Mỗi item thêm `external_ref`, `segment_external_ref`, `segment_name`, đều string \| null, luôn có khoá |
| WPR-2 | Mã và tên tuyến đi qua **query filter theo xã**: một truy vấn cho cả danh sách theo `segment_id`. Truy vấn bỏ filter sẵn có vẫn chỉ dùng cho thứ tự dọc đường (WO-12) |
| WPR-3 | ⚠️ Rộng hơn bảng đề xuất: hai khoá tuyến còn `null` khi **tuyến ngoài phạm vi xã** (cột của người gọi trên đường liên xã), dù `segment_id` có. Bảng đề xuất chỉ nêu "chưa có mã / chưa có tuyến", còn yêu cầu kèm theo là tuyến ngoài phạm vi không được lộ |
| WPR-4 | `external_ref` chỉ duy nhất theo `(commune_id, external_ref)`; client định danh bằng `pole_id` / `segment_id`. `/sync/bundle` không đổi |

**Rollback:** gỡ ba khoá — không dữ liệu nào phụ thuộc.

**Phải báo:** WP6 (WPR-3, WPR-4: không có trong gói offline), WP5 (khoá mới, không cần sửa nếu bỏ qua khoá lạ). Chưa báo.

## IOT-NODE-EXPORT-1 — xuất node hiện có ra Excel (02/12/2026)

Người dùng yêu cầu thêm API xuất node hiện có, SELF-SIGNED, chờ maintainer review.
GET /iot/nodes/export, ReadNetwork, commune_id lặp tùy chọn chỉ thu hẹp scope; vượt scope trả 403 COMMUNE_FORBIDDEN.
Trả file .xlsx gồm Nodes (7 cột theo mẫu import, chỉ nguồn hợp lệ), Details (mọi node còn gắn tủ trong scope), Guide.
Không phân trang/truncate, tối đa 5000 node/file; vượt trả 413 EXPORT_TOO_LARGE, lọc theo xã để thu hẹp.
Không gọi Bridge, không xuất key/hash/password/private URL; source_status mô tả cấu hình, không phải online/offline.
Node xóa hoặc đã gỡ tủ không xuất; chưa có nguồn vẫn ở Details. File rỗng vẫn có header. Import hiện có giữ giới hạn 100 dòng.
Không đổi quyền/API cũ, không sửa FE/firmware, không migration. Hướng dẫn: docs/IOT-NODE-EXPORT.md.

## current_when_off — cửa sổ bốn mẫu (11/12/2026)

Theo yêu cầu ngày 11/12/2026, chẩn đoán hiện tại và tác vụ ghi lỗi dùng trung bình bốn mẫu OFF hợp lệ, còn mới, cùng phiên.
Ngưỡng giữ >10 mA hoặc >1 V. OpenAPI required_samples nhận 4 cho OFF hoặc 5 cho ON.
Chi tiết tại docs/IOT-DIAGNOSTICS.md.

## IOT-OFF-ENERGIZED-1 — OFF một mẫu vẫn có dòng hoặc áp (30/11/2026)

Người dùng chốt 30/11/2026, SELF-SIGNED, chờ maintainer review: thêm lại current_when_off, điều kiện
lamp_command=OFF và dòng >10 mA HOẶC áp >1 V trên một mẫu live hợp lệ, còn mới; không dùng replay/giờ lỗi/sensor lỗi.
Đúng ngưỡng không báo. Các lỗi ON giữ trung bình 5 mẫu. DTO IotAnomaly thêm metric/unit nullable, trường số giữ nguyên;
cả hai vượt thì một cảnh báo ưu tiên dòng. Lịch sử/summary cùng mã, feeder incident, Fault current_anomaly/high,
không debounce phần cứng; recovery theo workflow đang có, phải có mẫu OFF an toàn để chứng minh hết lỗi.
OpenAPI required_samples nhận 1 hoặc 5. Không đổi endpoint/quyền, không sửa FE/firmware, không migration.
Chi tiết và giới hạn vị trí đo trước/sau relay: docs/IOT-DIAGNOSTICS.md.

## FIXTURE-RUNTIME-1 — tuổi thọ và giờ bật từ telemetry (30/11/2026)

Người dùng chốt trong phiên 30/11/2026: tự cộng từ dữ liệu IoT, SELF-SIGNED, chờ maintainer review.
POST/PUT /assets/fixtures thêm rated_lifetime_hours nullable (>0, <=10.000.000); PUT bỏ trường giữ cũ, null xóa.
GET /assets/poles/{id} và /map/poles/{id} thêm rated_lifetime_hours, total_on_hours, remaining_lifetime_hours,
runtime_tracked_from, runtime_updated_at trong DTO bóng. Giờ còn lại có thể âm; thiếu dữ liệu trả null.
Không đổi quyền, không sửa FE. Migration AddFixtureRuntimeAccounting.
Job 30 giây tính thời gian cấp điện feeder theo measured_at, ON/OFF telemetry; sequence liền nhau cùng session/nguồn,
gap <=30 giây. Dedup, nhận gửi bù, không extrapolate mất mạng, không suy quá khứ trước mốc theo dõi.
Thay Fixture không kế thừa giờ cũ; lamp_count không nhân bộ đếm. Đây không phải chứng cứ từng bóng thực sự sáng.
Chi tiết và giới hạn ngày lắp/ngừng dùng, polling liên kết, lưu trữ: [IOT-FIXTURE-RUNTIME.md](IOT-FIXTURE-RUNTIME.md).

## IOT-FEEDER-COMMAND-HISTORY-1 — node_id của feeder và lịch sử lệnh theo mạch (29/11/2026)

Người dùng chốt trong phiên 29/11/2026, SELF-SIGNED, chờ maintainer review. GET /assets/feeders và /assets/feeders/{feederId} bỏ JSON control, thay bằng node_id nullable: ưu tiên nguồn Bridge đang gán, dự phòng liên kết relay cũ khi chỉ có kênh cũ. Không xóa bảng relay; giữ tính power_state/lamp_state nội bộ. Gỡ hoặc xóa node thì nguồn không còn xuất hiện. Node offline vẫn giữ mã gán, không đồng nghĩa điều khiển chắc chắn thành công.

Bỏ GET /iot/nodes/{nodeId}/command/history, thay bằng GET /iot/feeders/{feederId}/command/history (ReadNetwork, scope theo feeder, page/page_size tối đa 200, mới nhất trước). Không đổi POST/GET command theo node. Lệnh thủ công lọc feeder_id đã chụp lúc gửi trong audit, không theo node hiện tại. AUTO lọc theo khoảng thời gian node/device/server gán feeder, gộp nhiều node lịch sử trước khi phân trang. Giữ requested_by, status pending/success/expired và các trường ACK/hạn 20 giây. Không mất lịch sử cũ, không đoán feeder cho bản ghi thiếu feeder_id. Không cần migration; không sửa FE.


## D-R31 — đo lux đứng yên dưới đèn, bản tối giản (29/11/2026)

| | |
|---|---|
| **Decision** | **Huỷ D-R30**, quay lại hướng đứng yên của D-R29 ở **bản tối giản** dưới đây: dừng tại từng cột, chụp ảnh lấy ON/OFF, đứng ngay dưới đèn đo lux bằng module của nhóm, so với **baseline của chính cột**. Chỗ D-R31 khác D-R29 thì theo D-R31. Phân loại giữ D-R20 |
| **Decision maker** | **Mỹ (Dylan)**, trực tiếp ("chốt bản tối giản, ghi D-R31"). Chạm việc của WP6 / IoT / WP4 / FO → xác nhận với nhóm ở FW kế tiếp (FW-00 mục 3) · `SELF-SIGNED` |
| **Date** | 29/11/2026 |
| **Scope** | Chỉ tầng tài liệu: mục này, banner và ghi chú ở các quyết định liên quan, con trỏ ở `CLAUDE.md`, `docs/agents/traps/survey.md`, `docs/field/BE-15-pilot-drive.md`, `tracking.html`. **Không** đổi Contract, `docs/openapi/*`, migration, `src/`, app |

Lý do: Phiếu v1.3 chỉ cần số đọc **tương đối** của từng cột so với baseline của chính nó. Đo đứng yên bỏ được bước khớp đồng hồ, tìm
đỉnh lux và ghép cột bằng GPS track; LUX-BASELINE (Contract v1.24) đã có phần nhận, kiểm và chấm số đo.

**Đã chốt:**

1. **Đo:** đứng ngay dưới đầu đèn, cảm biến nằm ngang, hướng lên, cao **1,0 m**. Lấy **12 mẫu trong khoảng 3 giây**, dùng trung vị;
   dao động quá ngưỡng thì đo lại tại chỗ. ON/OFF lấy từ ảnh cột chụp lúc dừng, không từ video sweep.
2. **Baseline của từng cột:** trung vị của **3 đêm đầu**, khi đèn được xem là bình thường; chấm từ đêm thứ 4.
3. **Chấm:** tắt → `out`; sáng và tỉ lệ < 0,80 → `dim`; sáng và tỉ lệ ≥ 0,80 → `normal`. 0,80 là ngưỡng vận hành của nhóm
   (`dim_threshold_ratio`, cấu hình được), không lấy từ tiêu chuẩn. **Thiếu số đo hoặc baseline → "chưa đủ dữ liệu để chấm Dim", không
   tự coi là Normal.** Quản lý xác nhận kết quả.
4. **App (WP6):** bắt buộc đo lux khi kỹ sư chọn Sáng; có chỗ khai tấm lọc. Luồng "kỹ sư chọn Sáng / Tắt trước khi xem AI" trong bản
   nháp v0.1 của nhóm **chưa chốt**, D-R31 không quyết phần đó.
5. **Đánh giá:** khoảng 10–20 cột (cỡ mẫu của nhóm, Phiếu không quy định; báo cáo ghi rõ số cột). Ba đêm để lập baseline và tính CV%.
   Đêm thứ 4 đo mỗi cột một lần không tấm lọc và một lần với **một** tấm có độ truyền khoảng 0,5–0,6, khai trong app, **mỗi lần một ảnh
   riêng**. Cách này chỉ thử phản ứng với **giảm sáng mô phỏng**: không chứng minh phát hiện được bóng xuống cấp thật, không cho biết
   hệ thống xử lý mức giảm nhẹ ra sao. Báo cáo phải ghi hai giới hạn này.
6. **Mũ cầu:** chọn dùng hoặc không **trước đêm đo đầu tiên**, giữ nguyên tới cuối. Chỉ chỉnh MTreg nếu số đo thử quá thấp.
7. **Bỏ hoặc để hướng phát triển:** đo trên xe, đo lưới, so với đèn cùng loại, làm mờ đèn testbed bằng PWM, nhiều mức tấm lọc.

**Code và app đang khác bản đã chốt** (backend `8211173`, mobile `dev` `acf4fe4b`; chưa sửa gì):

| Mã | Đã chốt | Đang chạy | Hệ quả |
|---|---|---|---|
| D-R31-1 | Baseline từ 3 đêm đầu | `StationaryLuxEvaluator` dựng lại baseline bằng trung vị **cộng dồn**: mỗi đêm một số đo đủ điều kiện, tối thiểu 3 đêm. Chỉ chấm bằng baseline gồm toàn đêm **trước** | Đêm thứ 4 **giống nhau** nếu baseline chỉ có đúng 3 đêm đầu. Các lần sau có thể khác: số đo ≥ 0,80 vẫn được thêm vào, nên bóng mờ dần có thể kéo baseline xuống |
| D-R31-2 | Thiếu dữ liệu thì không coi là Normal | Có số đo `protocol` nhưng thiếu baseline: `classified_as = normal`, `dim_evaluation_eligible = false`, lý do `baseline_missing`. Ảnh ON không có số đo `protocol` thì không có `evaluation`. Cả hai: cột đang `normal` / `dim` giữ nguyên, trạng thái khác (hoặc chưa có) thành **`normal`** nếu ảnh mới hơn lần quan sát gần nhất | Thống kê đánh giá Normal / Dim **chỉ lấy** số đo có `dim_evaluation_eligible = true`, không đọc từ trạng thái cột. Baseline không ổn định (`baseline_unstable`) cũng bị loại |
| D-R31-3 | 12 mẫu | App lấy **5 mẫu** (`LuxSamplingWindow`); server nhận từ 5 mẫu trở lên, không ép 12 | WP6 sửa app. Server vẫn giới hạn dao động 0,05 |
| D-R31-4 | Khai tấm lọc trong app | API có `protocol.optical_filter_transmittance`, nhưng DTO của app **chưa có** trường này | 🔴 **Chưa đo tấm lọc qua app trước khi WP6 thêm trường.** Nếu không khai, số đo bị coi là số đo thường: có thể đổi trạng thái cột, sinh `lamp_dim` đã xác nhận hoặc lọt vào baseline |
| D-R31-5 | Giữ nguyên mũ cầu | Baseline phân biệt thiết bị bằng `module_id` + độ cao cấu hình. App gửi **địa chỉ BLE** làm `module_id`, trong khi Contract §5.7 ghi "nhãn dán trên module" | Lắp hoặc bỏ mũ cầu **không** tự làm mới baseline; số đo có và không có mũ cầu sẽ bị trộn |

**Thứ tự duyệt:** baseline chỉ được tạo khi Quản lý xác nhận ảnh, và mỗi số đo chỉ được chấm **một lần**. Với từng cột, phải xác nhận
xong ảnh của ba đêm đầu **trước** ảnh đêm thứ 4; nếu không, số đo đêm thứ 4 nhận `baseline_missing` và không được chấm lại. Mỗi đêm chỉ
số đo đủ điều kiện được quyết định **đầu tiên** vào baseline. Đêm tính theo `StationaryLuxRules.Night` (cắt lúc 12:00 trưa giờ VN).

**Ảnh hưởng tới quyết định cũ:**

| Quyết định | Sau D-R31 |
|---|---|
| D-R30 | **Bị huỷ.** O-1: bộ chấm ảnh cột **giữ quyền** đổi trạng thái và sinh `lamp_dim`. O-2: app không cần ghi phiên sweep, giữ thẻ đo đứng yên. O-3: không cần ~8 mẫu/giây; firmware có đủ 12 mẫu trong khoảng 3 giây hay không thì **chưa kiểm** |
| D-R21, D-FS-20 | Phần lux của D-R21 và yêu cầu ~8 mẫu/giây, `module_ms` từng mẫu hết hiệu lực |
| D-R23 | B dùng **một** tấm khoảng 0,5–0,6, thay ba mức 0,9 / 0,8 / 0,7. A (lux kế) **chưa bỏ**, xem O-1 |
| D-R27 | Được giải như ở D-R29: backend nhận số đo đứng yên theo cột |
| D-05 | Giữ tối thiểu 3 đêm và trung vị; bỏ chia theo chiều. Cộng dồn hay cố định 3 đêm đầu: xem O-2 |
| D-7 / P2 / D-FS-01; Q3, Q4, Q5, Q7, Q8 của `BE-15-pilot-drive.md` | Không còn áp cho lux |
| LUX-BASELINE, Contract v1.24 | Giữ nguyên. Đây là đường chấm `dim` dùng cho pilot; các số của `LuxProtocol` vẫn là đề xuất cho tới buổi đo thử (LUX-BASELINE-6) |

**Còn mở** (owner: Mỹ; hạn: FW kế tiếp; riêng O-1…O-3 phải xong **trước đêm đo đầu tiên**):

- **O-1** Xin giảng viên xác nhận việc chỉ dùng tấm lọc. NFR của Phiếu v1.3 ghi **cả** lux kế tham chiếu trên một nhóm cột **lẫn** tấm
  lọc; câu dự phòng không nói rõ được bỏ lux kế. Nếu mượn được lux kế thì dùng ngay trong đợt đo. Lux kế chỉ để đối chứng, không tạo baseline.
- **O-2** D-R31-1 và D-R31-2: sửa code hay sửa lời. Khuyến nghị cho pilot: **không sửa code**, dừng đánh giá ở đêm thứ 4 và hiển thị
  "chưa đủ dữ liệu" theo `dim_evaluation_eligible` / `reason_codes`, hoặc khi `evaluation = null` ở ảnh ON đã được quyết định. Cách này
  chỉ sửa phần hiển thị: trạng thái cột vẫn có thể là `normal`. Muốn cố định baseline hoặc đổi luật trạng thái cột thì cần ticket có
  đặc tả và duyệt Contract.
- **O-3** FO / IoT: chọn vật liệu tấm lọc, **đo độ truyền** bằng đúng module (và mũ cầu nếu dùng) trước khi khai; chọn mũ cầu; chốt điểm
  tính độ cao 1,0 m; thống nhất `module_id` (D-R31-5).
- **O-4** Pipeline sweep (BE-15) vẫn chạy và vẫn ghi được `dim`. Pilot không dùng nó; đóng băng hay giữ thì chưa quyết (D-R29 O-5), kèm
  cách đáp ứng "gửi phiên khảo sát" và "khảo sát lại đoạn bị từ chối" của Phiếu khi đi theo ảnh cột.

**Phải báo:** WP6 (D-R31-3, -4, -5, bắt buộc đo khi Sáng), WP5 (hiển thị "chưa đủ dữ liệu"), IoT / Member 2 (tần số mẫu, mũ cầu),
WP4 (ON/OFF từ ảnh cột), FO (quy trình đo, thứ tự duyệt). **Chưa báo.**

## IOT-NODE-READ-LINKS-1 — feeder trong danh sách, tủ trong chi tiết (29/11/2026)

Người dùng chốt trong phiên 29/11/2026, SELF-SIGNED, chờ maintainer review. `GET /api/v1/iot/nodes` thêm `items[].feeder_id` từ nguồn đo đang gán; null khi chưa gán hoặc đã gỡ nguồn. Trả liên kết đã lưu cả khi Bridge không truy cập được, không phát sinh thêm request Bridge. `GET /api/v1/iot/nodes/{nodeId}` thêm `cabinet_id` từ hồ sơ node trong DB. Giữ nguyên phân trang, quyền đọc và phạm vi xã; không đổi request POST/PUT.

## IOT-HARD-DELETE-1 — xóa hồ sơ, giữ lịch sử (29/11/2026)

Người dùng chốt trong phiên 29/11/2026, SELF-SIGNED, chờ maintainer review. Thay hành vi xóa mềm trước đây của `DELETE /api/v1/iot/nodes/{nodeId}` bằng xóa vật lý hồ sơ `iot_node` và nguồn đang gán; giữ lịch sử điện, lệnh, lỗi, firmware và audit. Quyền xóa node dùng ManageSettings, chỉ system_admin (người dùng chốt bổ sung 29/11/2026); Manager nhận 403. Giữ mã node/xã trong `iot_node_identity` riêng để các khóa ngoại lịch sử vẫn kiểm cùng xã; bảng này không phải thiết bị đang hoạt động và không có credential. ID node đã xóa không được tái sử dụng. Lịch sử lệnh của node đã xóa vẫn đọc bằng mã cũ và cùng quyền/phạm vi; điện/lỗi vẫn đọc theo feeder. `DELETE .../nodes/{nodeId}/feeder` giữ nguyên là gỡ feeder, không xóa hồ sơ.

Thêm `DELETE /api/v1/iot/servers/{serverId}` (ManageSettings, chỉ system_admin, body none). Có node còn gắn server (kể cả đã gỡ feeder): 409 ASSET_IN_USE, không thu hồi key hoặc xóa. Không còn node gắn server: thu hồi MQTT key tại Bridge rồi xóa bản ghi server, trả 204. Bridge không xác nhận: 503 và giữ bản ghi server. Lưu origin Bridge trong audit để đọc lịch sử sau khi server bị xóa; không xóa SQLite/telemetry trên Bridge. ID server đã xóa không tái sử dụng. Server khai báo tĩnh trong cấu hình triển khai trả 409 để tránh tự xuất hiện lại; cần chuyển khỏi cấu hình tĩnh trước. Node/server không tồn tại trả 404. Chống đua đăng ký/chuyển nguồn với xóa server bằng khóa transaction chung theo server_id.

## IOT-NODE-FEEDER-UNLINK-ADMIN-1 — quyền gỡ feeder (29/11/2026)

Khi Admin thu hồi nguồn đã lưu, server có thể đã đổi xã sau lần gán ban đầu. Cho phép gỡ và khôi phục bù liên kết cũ theo server_id/device_id đã lưu của node. Vẫn yêu cầu node và server tồn tại, địa chỉ Bridge được allowlist, khóa provisioning và kiểm tra chủ binding tại Bridge. Đăng ký hoặc chuyển nguồn vẫn yêu cầu server và node cùng xã.

Người dùng chốt trong phiên 29/11/2026, SELF-SIGNED, chờ maintainer review. DELETE /api/v1/iot/nodes/{nodeId}/feeder chuyển sang ManageSettings, chỉ system_admin. Trả 204 khi gỡ hoặc gọi lại, giữ node trong tủ và giữ lịch sử. Quyết định này thay phần quyền của IOT-NODE-FEEDER-DETACH-1. DELETE /api/v1/iot/nodes/{nodeId} vẫn dùng ManageAssets.

## IOT-FEEDER-REPAIR-1 — khoảng sửa feeder theo phiếu (27/11/2026)

Người dùng duyệt triển khai luồng trong phiên làm việc ngày 27/11/2026. **SELF-SIGNED**, chờ maintainer review. API `POST /work-orders/{id}/repair` cho kỹ sư được giao phiếu repair đang in_progress. Feeder lấy từ lỗi hoặc trụ liên kết. Thêm `repairing` vào trạng thái sức khỏe feeder và chẩn đoán đang sửa, thêm `repair_periods` vào lịch sử điện. Backend lưu khoảng sửa có audit và tạm dừng chẩn đoán feeder. Hướng dẫn và JSON trong [IOT-FEEDER-REPAIR.md](IOT-FEEDER-REPAIR.md).

## IOT-NODE-UPDATE — quyền sửa cấu hình node (27/11/2026)

Theo yêu cầu người dùng ngày 27/11/2026, `PUT /api/v1/iot/nodes/{nodeId}` chuyển sang `cap:manage_settings`, chỉ dành cho `system_admin`. Manager gọi PUT nhận `403 ROLE_FORBIDDEN`. Node, feeder và server vẫn phải cùng xã, feeder vẫn phải khớp tủ của node nếu node đã được gắn. Quyết định API này là **SELF-SIGNED**, chờ maintainer review.

## D-R30 — đo lux lại gắn trên xe, lấy mẫu khi xe chạy (26/11/2026)

> ⛔ **Bị huỷ bởi D-R31 (29/11/2026)** — lux đo đứng yên dưới đèn, bản tối giản. Giữ mục này làm lịch sử.

| | |
|---|---|
| **Decision** | **Huỷ D-R29.** Cảm biến ánh sáng (BH1750) **gắn trên xe khảo sát, lấy mẫu liên tục khi xe chạy** — quay về phần lux của D-R21: log lux BLE theo phiên, chung đồng hồ `elapsedRealtimeNanos` với video / GPS, server khớp đồng hồ, lấy **đỉnh lux lúc ngang cột**, ghép cột bằng GPS, so với `luminance_baseline` của sweep. Phân loại giữ D-R20 (CV `OFF` → `out`; CV `ON` + `baseline_ratio` < `dim_threshold_ratio` → `dim`) |
| **Decision maker** | **Mỹ (Dylan)**, trực tiếp ("cảm biến ánh sáng đo lux sẽ được gắn trên xe", chọn "đo khi xe chạy"). Chạm việc của WP6 / IoT / WP4 / FO → xác nhận với nhóm ở FW kế tiếp (FW-00 mục 3) · `SELF-SIGNED` |
| **Date** | 26/11/2026 |
| **Scope** | Chỉ tầng tài liệu: mục này, banner, ghi chú ở D-R29 / D-R21, con trỏ ở `CLAUDE.md`, `docs/agents/traps/survey.md`, `docs/field/BE-15-pilot-drive.md`. **Không** đổi Contract, `docs/openapi/*`, migration, `src/` |

**Hiệu lực lại** (như trước 25/11): phần lux của D-R21; D-FS-20 (~8 mẫu/giây, `seq` + `module_ms` từng mẫu); D-05 / D-7 / P2 /
D-FS-01 (baseline sweep đếm theo run, chia theo chiều, đi–về một phiên); Q3, Q4, Q5, Q7, Q8 của `docs/field/BE-15-pilot-drive.md`.
D-R27 về trạng thái trước D-R29 (còn chờ quyết). ON/OFF lấy từ video sweep (D-R29 O-1 không còn áp).

**Backend không phải sửa cho đường chính:** pipeline sweep của BE-15 chưa từng bị gỡ — `PUT /sweeps/{id}/raw/lux_log`,
`SurveyRawParser`, khớp đồng hồ và căn lux (`SurveyAlgorithms.FitClocks` / `AlignLux`), `peak_lux` ở `pole_observation`,
`luminance_baseline`, `luminance_history` vẫn chạy trên `dev`.

**LUX-BASELINE (đã deploy 26/11) giữ nguyên** — không xoá code, migration hay dữ liệu (cửa hai chiều; `Down()` có preflight). Số đo
có `protocol` trở thành **số đo đối chứng đứng yên** (ứng viên ground truth bước A của D-R23), baseline đứng yên vẫn tách khỏi baseline
sweep (LUX-BASELINE-1).

**Còn mở** (owner: Mỹ; hạn: FW kế tiếp):

- **O-1** Bộ chấm ảnh cột của LUX-BASELINE (`StationaryLuxEvaluator`) vẫn **đổi trạng thái cột và sinh `lamp_dim`** khi Quản lý xác nhận
  ảnh có số đo `protocol`. Sau D-R30 đó là **người ghi `dim` thứ hai** bên cạnh sweep. Khuyến nghị: tắt quyền đổi trạng thái của nó
  (chỉ ghi `lux_evaluation` làm đối chứng) để `dim` khảo sát chỉ có một nguồn và precision / recall đo được tách bạch — cần ticket,
  chạm hành vi đã publish ở Contract v1.24 (LUX-BASELINE-2, -4).
- **O-2** WP6: **app chưa có phần ghi phiên sweep** (video + GPS + log lux BLE trên cùng đồng hồ + `capture_config`, upload theo
  `/sweeps`); `SweepsApi` mới có lớp mạng. Thẻ đo đứng yên hiện tại (gửi `protocol`, sào 1,0 m) giữ hay ẩn tuỳ O-1.
- **O-3** IoT / Member 2: firmware hiện tại có gửi `seq` + `module_ms` từng mẫu ~8 Hz như D-FS-20 không (D-R29 đã nới yêu cầu này;
  chưa kiểm firmware đang nạp).

**Phải báo:** WP6 (ghi phiên sweep), IoT / Member 2 (D-FS-20), WP4 (ON/OFF lại từ video sweep), FO (gắn module ở đầu xe theo
`BE-15-pilot-drive.md`). **Chưa báo.**

## IOT-DIAG-5 — cửa sổ năm mẫu qua nhiều gói LoRa (26/11/2026)

| | |
|---|---|
| **Decision** | Giữ trung bình **5 mẫu** và ngưỡng `current_drop` **giảm >5%**. Chọn 5 mẫu ON mới nhất cùng session, không trùng identity; không bắt sequence liền nhau vì firmware gửi tối đa 4 mẫu/gói. Vẫn kiểm giờ đo/giờ nhận, dung sai áp, và không ghép qua lần OFF hoặc dữ liệu hỏng. Loại `reception_type=backfill`; client cũ chưa gửi loại nhận vẫn phải qua kiểm tra thời gian. |
| **Decision maker** | Người dùng xác nhận kế hoạch trong phiên làm việc: “ok sửa đi”, 26/11/2026. **SELF-SIGNED**, chờ maintainer review vì bổ sung giá trị trạng thái đã công bố. |
| **API** | `GET /iot/feeders/{feederId}/diagnostics`, alias theo node và `GET /iot/diagnostics/summary`: thêm `insufficient_samples` vào `status` / `diagnostic_status`. Bốn mẫu không còn trả `normal`. Không thêm mã anomaly, không đổi request hoặc quyền. |
| **Recovery** | Thiếu mẫu không chứng minh phục hồi, không đóng Fault/đợt lỗi. Giữ vòng đời Fault/inspection hiện tại; không đổi cơ chế audit. |
| **Version** | `calibration_version=electrical-mean5-batched-v2`; kết quả cũ giữ version đã lưu. Không migration, không sửa FE hoặc firmware. Cần deploy BE mới trên VPS. |


## LUX-BASELINE — số lux đo đứng yên được chấm so với baseline của chính cột (26/11/2026)

| | |
|---|---|
| **Decision** | Hiện thực D-R29: số đo lux **có `protocol`** gắn ảnh cột ở phiếu **khảo sát** được chấm lúc Quản lý **xác nhận** ảnh, so với **baseline đứng yên** của chính cột (trung vị các đêm trước). Ticket `.ai/tasks/LUX-BASELINE.md`, D-1…D-16 chốt theo khuyến nghị (Phase 1: `.ai/results/LUX-BASELINE-p1.md`) |
| **Decision maker** | **Mỹ (Dylan)** — "chốt theo khuyến nghị hết", 26/11/2026. D-15 Claude chọn khi hiện thực, chờ Mỹ xác nhận ở review · `SELF-SIGNED` vì chạm bề mặt API |
| **Date** | 26/11/2026 |
| **Scope** | Contract **v1.24** (§5.7, bảng mã lỗi, `PolePhotoItem`, chi tiết cột); migration `AddStationaryLuxBaseline`; module Survey, WorkOrders (`IPhotoLuxLookup`, CHECK `fault`), Map; WP5 / WP6 hiện thị và gửi `protocol` |

| Mã | Nội dung | Ai bị ảnh hưởng |
|---|---|---|
| LUX-BASELINE-1 | Baseline đứng yên ở **bảng song song** (`stationary_baseline`, `stationary_baseline_member`, `lux_evaluation`, mẫu thô `lux_reading_sample`), đều bất biến. Không trộn với `luminance_baseline` của sweep | Nội bộ BE; báo cáo thống kê sau này phải đọc cả hai nguồn |
| LUX-BASELINE-2 | **Luật "ảnh ON giữ nguyên dim / normal" (PP, WSC-6) có ngoại lệ:** ảnh ON có số đo `protocol` chấm được so với baseline ổn định thì **đổi trạng thái** (kể cả `dim` → `normal`) và `SurveyFindingLookup` lấy kết luận đó. Ảnh ON không có số đo / chưa đủ baseline vẫn giữ luật cũ | WP5 (màn ảnh cột, phiếu), phiếu nối tiếp |
| LUX-BASELINE-3 | **Đổi hành vi:** `POST /lux-readings` gắn vào ảnh **đã được quyết định** → `409 POLE_PHOTO_ALREADY_DECIDED` (trước đây nhận). Tạo lux khoá `work_order → pole → photo` như bước quyết định | **WP6** phải gửi lux ngay sau khi upload ảnh |
| LUX-BASELINE-4 | CHECK `ck_fault_pole_photo_source` nới từ `lamp_out` thành `lamp_out | lamp_dim`: ảnh cột có số đo dưới ngưỡng sinh `lamp_dim` **`confirmed`** | WP5 (danh sách sự cố có `lamp_dim` nguồn ảnh) |
| LUX-BASELINE-5 | **D-15:** Contract bỏ giá trị cố định `meter_model = "LuxMap_ESP32"` (LUX-PHOTO D-9); `meter_model` là chuỗi app đọc từ thiết bị. Dữ liệu VPS 26/11: 12 số `ESP32C3_LUX`, 1 số `LuxMap_ESP32`. Nhận ra số đo theo quy trình bằng `protocol`, không bằng `meter_model` | WP6 (giữ nguyên chuỗi đang gửi) |
| LUX-BASELINE-6 | Con số quy trình trong `LuxProtocol` (appsettings): cao 1,0 m ± 0,05; ≥ 5 mẫu; dao động ≤ 0,05; CV baseline ≤ 0,10; `lux_value` = trung vị ± 1%. **Là đề xuất** cho tới buổi đo thử (D-R29 O-3 vẫn mở); đổi số = đổi phiên bản thuật toán và làm lại baseline | FO, WP6 (độ cao sào) |

**D-R29 sau ticket này:** O-1 **đóng** (ON/OFF từ ảnh cột); O-2 **đóng** (quyết định ảnh là bước duyệt số đo); O-4 **đóng**
(`baseline_unstable`); O-3 còn mở (con số thật); O-5 còn mở (pipeline sweep vẫn chạy, không đụng).

**Không đổi:** baseline của **sweep** vẫn đếm theo run và chia theo chiều (`SurveyPublicationRules.Members`); luật "mỗi đêm một lần"
chỉ hiện thực cho baseline đứng yên. `nearest_luminance` vẫn `null` (đối chứng A là việc khác).

## COMMUNE-BOUNDARY-GUARD — ranh giới xã thành chốt chặn khi ghi tài sản dạng điểm (26/11/2026)

| | |
|---|---|
| **Decision** | Đổi CBD-1: ranh giới xã không còn "chỉ để vẽ". Cột (`pole`) và tủ điện (`electrical_cabinet`) phải nằm TRONG ranh giới xã của chính nó; xã chưa có ranh giới thì từ chối lần ghi mang toạ độ. D-1…D-12 chốt trên `.ai/results/COMMUNE-BOUNDARY-GUARD-p1.md` |
| **Decision maker** | **Mỹ (Dylan)**, 26/11/2026 — sau khi import vào `COM-070` nhận cột ở Phường Long Bình. **SELF-SIGNED**, chạm bề mặt API (thêm lý do 400, đổi hành vi import / dời cột / sync push), nền tạm tới FW kế tiếp |
| **Consumer** | WP5 (form tài sản, màn import: hiện lỗi theo dòng), WP6 (nếu có đường gửi vị trí cột / GPS verify). **Chưa báo** |
| **Scope** | `Modules.Assets` (CRUD cột + tủ, import CSV / GeoJSON / workbook), `Modules.WorkOrders` (GPS verify), `Modules.Admin` (khoá hàng khi PUT ranh giới). **Không** migration, **không** index |

| Mã | Nội dung | Ai bị ảnh hưởng |
|---|---|---|
| CBG-1 | Luật chỉ áp cho tài sản **dạng điểm**: `pole`, `electrical_cabinet`. Tuyến và feeder **không** kiểm (`inter_commune` được băng qua nhiều xã). Điểm phải nằm trong ranh giới của **chính xã ghi trên tài sản**; dung sai 0 m, điểm trên đường biên tính là trong (`Covers`, tương đương `ST_Covers`; không `Contains`) | WP5 / WP6: toạ độ gửi lên phải thật nằm trong xã đã chọn |
| CBG-2 | **Xã chưa có ranh giới → từ chối** lần ghi mang toạ độ (không bỏ qua kiểm). Cột tạo với `geom = null` vẫn được tạo ở xã chưa có ranh giới; lần đặt vị trí đầu tiên mới kiểm | WP5: phải nạp ranh giới trước khi đặt cột / tủ qua form hoặc import |
| CBG-3 | **D-2** — lỗi **400 `VALIDATION_FAILED`**, `details { field, reason, commune_id }`; `reason` ∈ `OUTSIDE_COMMUNE_BOUNDARY` \| `COMMUNE_BOUNDARY_MISSING` (chuỗi ổn định). **Không** thêm mã vào `ErrorCodes`. Thông điệp nêu tên + id xã và lý do, **không** nêu toạ độ ranh giới | WP5 / WP6: hiện đúng `reason`, đừng parse thông điệp |
| CBG-4 | **D-1 / D-4 / D-10** — chỉ kiểm khi lần ghi **mang toạ độ và toạ độ đổi** (X hoặc Y khác — khuôn `PoleRelocation.Measured.Unchanged`; không `Equals`). Sửa ghi chú / bóng / mạch của cột cũ đang lệch mà gửi lại đúng toạ độ vẫn được. Tạo mới luôn kiểm | WP5: form sửa phải gửi lại toạ độ hiện có, không được gửi toạ độ "chuẩn hoá" khác |
| CBG-5 | **D-3 / D-12** — thứ tự: các **409 hiện có trước** (`POLE_OFF_SEGMENT` khi dời cột / GPS verify, `CROSS_COMMUNE_REFERENCE` khi feeder khác xã), ranh giới **sau** → điểm vừa ngoài tuyến vừa ngoài xã vẫn nhận 409 như trước | WP6: 409 là lỗi tuyến, 400 là lỗi ranh giới |
| CBG-6 | **D-2 / D-5 / D-12** — import (CSV / GeoJSON / workbook dùng chung planner): lỗi **theo dòng**. Ngoài ranh giới → cột `geom_wkt`; xã thiếu ranh giới → cột `commune_id`; thông điệp cùng câu với CRUD. Dòng trong vẫn được ghi | WP5: hiện lỗi theo dòng như các lỗi import khác |
| CBG-7 | **D-4** — `POST /sync/push`: lỗi ranh giới là 400 → vào **`rejected[]`**, không phải `conflicts[]` (client sửa rồi gửi lại; không phải "server đã khác"). Không mã lỗi mới | **WP6**: xử lý `rejected` như lỗi dữ liệu, không hỏi lại server state |
| CBG-8 | **D-5 / D-6 / D-9** — khoá hàng: import và dời cột lấy `FOR SHARE` trên `administrative_unit` (import một truy vấn cho mỗi loại tài sản trong file — workbook dùng lại planner nên mỗi sheet một lần; theo thứ tự id); `PUT /admin/communes/{id}/boundary` không khoá tường minh — câu `UPDATE` tự giữ `FOR NO KEY UPDATE` tới commit, xung đột với `FOR SHARE`. Không index và không migration: predicate chạy trong bộ nhớ trên hàng đọc theo khoá chính | Nội bộ BE |
| CBG-9 | **Không suy `commune_id` từ ranh giới** và không dùng `bbox`. Phân quyền vẫn theo claim `commune_ids` + cột `commune_id` (§7); phần "suy xã" của Q17 vẫn mở | WP5: chọn xã vẫn là thao tác của người dùng / file |
| CBG-10 | `PUT /admin/communes/{id}/boundary` **không đổi hình dạng hay quyền**; không thêm khoá: câu `UPDATE` ranh giới chờ import / dời cột đang giữ `FOR SHARE` xong mới ghi | WP5: màn Quản trị → Xã giữ nguyên |
| CBG-11 | **D-11** — hiện **không** đường API nào sửa `commune_id` của cột / tủ (chỉ tạo mới đặt). Mọi lần ghi toạ độ đều kiểm theo `commune_id` **hiện tại của bản ghi** (không phải giá trị client gửi), nên nếu SQL thô / seed đổi xã thì lần ghi sau đã kiểm theo xã mới; không có nhánh riêng vì không đường nào với tới | Không |

**Dữ liệu:** `COM-070` (xã mock "Commune 01") nhận một hình chữ nhật `106.488–106.506 / 10.964–10.978` trong
`scripts/data/commune-boundaries.geojson` với `properties.mock = true` — **không phải ranh giới thật**, chỉ để dữ liệu mock còn sửa
được vị trí sau khi luật có hiệu lực. Nạp bằng `python3 scripts/load_commune_boundaries.py --apply`.

**Phải báo:** WP5 (import / form tài sản: lỗi 400 mới, `reason`, và việc phải có ranh giới trước khi đặt điểm), WP6 (GPS verify /
sync push). **Chưa báo.**

## D-R29 — đo lux đứng yên, ngay dưới đèn (25/11/2026)

> ⛔ **Bị huỷ bởi D-R30 (26/11/2026)**, rồi hướng đứng yên được **D-R31 (29/11/2026)** lấy lại ở bản tối giản. Bản hiện hành là D-R31; giữ mục này làm lịch sử.

| | |
|---|---|
| **Decision** | Kênh đo độ sáng chuyển từ module BH1750 **gắn xe, lấy mẫu liên tục suốt sweep** (phần lux của D-R21) sang **thiết bị đo đứng yên, đặt ngay dưới đầu đèn, đo từng cột**. Phân loại giữ D-R20; baseline giữ trung vị tối thiểu 3 (D-05). Việc đo nằm trong **phiếu khảo sát**, không thêm `task_kind` |
| **Decision maker** | **Mỹ (Dylan)**, trực tiếp. Chạm bề mặt API và việc của WP6 / IoT / WP4 → xác nhận với nhóm ở FW kế tiếp (FW-00 mục 3: không im lặng thành approve) |
| **Date** | 25/11/2026 |
| **Scope** | Chỉ tầng tài liệu: mục này, banner đầu file, ghi chú ở D-R21 và mục *Registration v1.3 hiện hành*, con trỏ ở `CLAUDE.md`, `docs/agents/traps/survey.md`, `docs/field/BE-15-pilot-drive.md`. **Không** đổi Contract, `docs/openapi/*`, migration, `src/`. **26/11: hiện thực ở LUX-BASELINE** (mục đầu file) — O-1, O-2, O-4 đóng |

Lý do: Phiếu v1.3 viết "capture each pole's fixture and collect its light reading through the paired light-sensing module". Đo
đứng yên gắn số đo với đúng cột (NFR ≥ 95%) và cho độ lặp lại tốt hơn (NFR CV ≤ 10%). Nó cũng bỏ được bước đồng bộ đồng hồ,
tìm đỉnh lux và ghép cột bằng GPS khi xe đang chạy.

**Đã chốt:**

1. **Thiết bị:** module cảm biến ánh sáng ghép đôi BLE với app (BH1750 + vi điều khiển), gắn trên **sào hoặc chân máy độ cao
   cố định**, mặt cảm biến nằm ngang, hướng lên. Không gắn xe.
2. **Vị trí:** đứng yên, ngay dưới **đầu đèn** (không phải chân cột). Mỗi cột một điểm đo cố định qua mọi lần đo.
3. **Một lần đo** = nhiều mẫu trong một cửa sổ vài giây, ra một giá trị đại diện cho cột.
4. **Phân loại giữ D-R20:** CV `OFF` → `out`; CV `ON` + `baseline_ratio` < `dim_threshold_ratio` → `dim`; còn lại `normal`;
   không có lần đo → `unknown`. ON/OFF vẫn do CV.
5. **Baseline:** trung vị cộng dồn mọi lần đo hợp lệ đã được duyệt, tối thiểu `SurveyReview:BaselineMinimumMembers` (mặc định 3),
   **mỗi đêm tối đa một lần đo mỗi cột**. **Một baseline mỗi cột** (bỏ chia theo chiều đi). Baseline làm lại khi thay bóng hoặc
   đổi thiết bị / độ cao đo.
6. **Phiếu:** đo trong phiếu khảo sát (`task_kind = survey`), Quản lý duyệt hoặc trả về để đo lại. Lux kế cầm tay
   (`POST /lux-readings` hiện tại) giữ vai trò số đo đối chứng (D-R23 bước A).

**Ảnh hưởng tới quyết định cũ:**

| Quyết định | Sau D-R29 |
|---|---|
| D-R21 | Log lux liên tục, đồng hồ chung cho lux, tìm đỉnh lux, ghép cột bằng GPS cho lux: **hết hiệu lực**. Video / GPS còn dùng cho ON/OFF hay không: mở (O-1 bên dưới) |
| D-FS-20 | ~8 mẫu/giây và `module_ms` theo từng mẫu **không còn bắt buộc**; tần số mẫu trong cửa sổ đo chốt lại với IoT |
| D-R27 | Được giải: việc backend cần là nhận số đo đứng yên theo cột, không phải ingest mẫu theo sweep |
| D-R23 | Giữ B (tấm lọc ND) trước, A (lux kế tay) sau. B đặt tấm lọc thẳng lên cảm biến |
| D-05 | Giữ N = 3, trung vị, mỗi đêm một lần; bỏ chia theo chiều |
| D-7 / P2 / D-FS-01 | Quy trình đi–về một phiên và `camera_side` **không còn áp cho lux** |
| `docs/field/BE-15-pilot-drive.md` | Q3, Q4, Q5, Q7, Q8 (đỉnh lux trên xe) hết hiệu lực cho lux |

**Còn mở** (owner: Mỹ; hạn: chưa đặt):

- **O-1** Nguồn ON/OFF: ảnh cột chụp lúc đo (luồng ảnh cột + `photo_id` của LUX-PHOTO đã có) hay vẫn video sweep.
- **O-2** Hình dạng API: mở rộng `POST /lux-readings` hay endpoint "phiên đo" theo phiếu khảo sát. Cần chở được mẫu thô, cấu hình
  thiết bị (mã module, firmware theo BE-34, độ cao), xác nhận cột (QR / GPS), và bước duyệt / trả về.
- **O-3** Con số quy trình: độ cao sào, số giây và tần số mẫu, ngưỡng ổn định trong cửa sổ, bán kính GPS quanh cột.
- **O-4** Kiểm CV ≤ 10% trên các lần đo trong baseline: chỉ gắn cờ hay chặn chấm `dim`.
- **O-5** Pipeline sweep hiện có (BE-15): giữ cho ON/OFF hay đóng băng.

**Code hiện tại chưa đổi:** luồng sweep trên xe vẫn chạy; `LuxReading` chưa vào baseline hay phân loại; baseline vẫn đếm theo
run (`SurveyPublicationRules.Members`, `GroupBy(RunId)`) và chia theo chiều. Ticket hiện thực phải có đặc tả trước.

**Phải báo:** WP6 (app: bỏ đo lux khi chạy, thêm màn đo từng cột), IoT / Member 2 (firmware: đo theo cửa sổ khi đứng yên),
WP4 (nguồn ON/OFF), FO (quy trình thực địa). **Chưa báo.**

## IOT-AUTO-TYPE — AUTO cả ngày hoặc theo giờ (21/11/2026)

**Decision maker:** Đạt yêu cầu triển khai trực tiếp 21/11/2026; **SELF-SIGNED**, nền tạm của đường Bridge; không đổi đường Lighting chính thức.
- `POST /api/v1/iot/nodes/{nodeId}/command` nhận thêm `auto_type: full_time | scheduled` trong AUTO. Bỏ qua/null → scheduled để giữ request cũ. MANUAL không nhận auto_type khác null.
- `full_time`: dùng BH1750 cả ngày; không nhận auto_schedule. `scheduled`: trong [day_start, night_start) dùng BH1750, ngoài khoảng luôn ON. Giờ Việt Nam của DS3231; hỗ trợ khoảng qua nửa đêm.
- Ngưỡng 50 lux và 5 mẫu hợp lệ liên tiếp giữ nguyên: <50 bật, >50 tắt; đúng 50/lỗi đọc/mẫu thuận trạng thái hiện tại đặt lại chuỗi đếm. Đổi chế độ/lịch cũng reset chuỗi. Ngoài khoảng scheduled luôn ON, không chờ 5 mẫu.
- Lịch scheduled bỏ qua thì dùng lịch hiện có của Bridge; nếu chưa có (gồm vừa rời full_time), mặc định firmware cũ 06:00–18:01. Request ví dụ 06:00–18:00 vẫn có hiệu lực đúng giờ được gửi.
- GET command, POST response và command/history trả thêm auto_type; MANUAL null, AUTO cũ scheduled, sự kiện sensor lấy loại AUTO của mẫu lúc đo (mẫu cũ fallback scheduled).
- Bridge MQTT/LoRa dùng autoType camelCase; node lưu NVS, gửi autoType trong ACK và telemetry. ACK thiếu autoType chỉ tương thích scheduled, không xác nhận full_time. SQLite command_receipts nâng cấp thêm cột auto_type tại khởi động, bảo toàn ACK cũ; không thêm migration PostgreSQL.
- full_time điều khiển không cần RTC khi chạy, nhưng kiểm hạn lệnh mới vẫn cần RTC hợp lệ theo cơ chế TTL hiện hành.
- Deploy đồng bộ BE + Bridge và nạp cả gateway + node để dùng full_time. Không sửa FE.



## IOT-COMMAND-HISTORY-2 — ACK không quá hạn và lịch sử chuyển trạng thái AUTO (21/11/2026)

**Decision maker:** Đạt yêu cầu trực tiếp trong phiên làm việc 21/11/2026; **SELF-SIGNED**, nền tạm của đường IoT Bridge.
- Giữ endpoint `GET /api/v1/iot/nodes/{nodeId}/command/history`, quyền ReadNetwork và filter xã.
- Bỏ `expired` khỏi `IotCommandHistoryStatus`; `pending → success` khi nhận ACK đúng lệnh, kể cả sau 12 giây. Không đổi TTL thực thi 5 phút hoặc vòng đời lệnh của kênh Lighting chính thức.
- Bổ sung sự kiện AUTO ON/OFF từ telemetry lưu bền vững ở Bridge, `requested_by: sensor`, trạng thái success, không giả ACK cho một lệnh người dùng. `command_id` có dạng sensor-<cursor>; `auto_schedule` null khi mẫu không chứa lịch.
- Mẫu đầu và chuyển MANUAL→AUTO chỉ làm mốc. Trạng thái AUTO giữ nguyên và bản tin trùng không tạo thêm mục. Gửi bù sắp theo giờ đo; lịch sử tuân theo khoảng gán nguồn.
- Giờ sự kiện là giờ RTC UTC+7 đổi UTC, fallback giờ nhận. `bridge_accepted_at` của sensor là giờ nhận telemetry. Thiết bị chỉ gửi mẫu định kỳ: không thể khôi phục các lần bật rồi tắt nằm hoàn toàn giữa hai mẫu.
- Nguồn lịch sử AUTO là telemetry.sqlite, không thêm bảng PostgreSQL/migration. Mọi lệnh người dùng vẫn giữ audit cũ. BE và Bridge phải được deploy cùng phiên bản; API báo 503 khi không đọc được Bridge.
- Không sửa FE. Chi tiết payload ở docs/LUXMAP-IOT-FE.md.



**Log cũ (v1.0 → v1.3, drift 1–43, quyết định A–F)** đã **archive** tại
[`docs/archive/contract-drift-v1.md`](archive/contract-drift-v1.md). Mọi mục trong đó đã được gộp vào
Contract v1.4 (xem changelog mục 10 của [`api-contract-v1.1.md`](api-contract-v1.1.md)) hoặc chuyển
thành Open item ở mục 9 của Contract. **Không sửa file archive.**

> 🗄️ **Mục đăng ký TRƯỚC 25/09/2026 là lịch sử (D-R18)** — chúng dùng tên vai trò cũ và nói "Quản trị"
> ghi tài sản, "Nhánh C". Không sửa lại; vai trò hiện hành ở mục *Registration v1.2* bên dưới và
> Contract v1.7 §2.
>
> 📄 **Nguồn phiếu hiện hành: v1.3 (ngày phiếu 20/08/2026, áp dụng vào repo 31/10/2026)** — mục *Registration v1.3 hiện hành* bên dưới; v1.4 (27/09/2026) là lịch sử nhưng các D-R20…D-R28 của nó còn hiệu lực. Vai trò không đổi so
> với v1.2; D-R21, D-R24 **đã chốt hướng (SELF-SIGNED)**; D-R20, D-R22, D-R23 **chốt 07/10/2026**; D-R28 = A **chốt 02/10** (BE-15 Phase 1); D-R26 ghi nhận; D-R25, D-R27 **còn chờ quyết**.
> **25/11/2026 — D-R29** (đầu file): lux đo **đứng yên ngay dưới đèn**, thay phần lux của D-R21 và giải D-R27; code chưa đổi.
> **26/11/2026 — D-R30** (đầu file): **huỷ D-R29**, lux lại **gắn trên xe, lấy mẫu khi chạy** (D-R21); LUX-BASELINE giữ làm số đo đối chứng.
> **29/11/2026 — D-R31** (đầu file): **huỷ D-R30**, lux đo **đứng yên ngay dưới đèn**, bản tối giản; LUX-BASELINE là đường chấm `dim` của pilot. Giải D-R27, sửa D-R23 bước B.

**Nguyên tắc vận hành quyết định (FW-00, 07/09/2026)** giữ nguyên hiệu lực — năm mục ở đầu file
archive: (1) ghi ngay, bốn trường Decision / Decision maker / Date / Scope; (2) policy là một vai trò
chính xác; (3) im lặng > 3 ngày làm việc = APPROVE nếu không chạm API, ESCALATE nếu chạm, fallback
signer Dylan → `SELF-SIGNED`; (4) không "bàn thêm" vô thời hạn — phải có owner + deadline; (5) ghi ở
đúng tầng (deviation → file này; luật liên ticket → Contract; ràng buộc kỹ thuật → `CLAUDE.md`; tiến độ
→ `tracking.html`).

---

## Quyết định đã đăng ký

### COMMUNE-INACTIVE — ngừng hoạt động địa bàn (16/12/2026, duyệt thử local)

| | |
|---|---|
| **Decision** | Quản trị hệ thống đổi trạng thái qua `PUT /admin/communes/{id}/status` với `{is_active}`. Item quản trị có thêm `is_active`. Migration đặt mọi địa bàn hiện có thành đang hoạt động. |
| **Decision maker** | Mỹ, duyệt làm bản thử local ngày 16/12/2026. |
| **Date** | 16/12/2026 |
| **Scope** | ACCT-1 giới hạn mỗi kỹ sư đúng một địa bàn. Sau khi xác thực thông tin đăng nhập, backend kiểm tra địa bàn đang hoạt động trước khi cấp hoặc làm mới token cho kỹ sư hiện trường. Địa bàn đã ngừng hoạt động trả `403 COMMUNE_INACTIVE`. Access token đã cấp dùng được đến hạn. Giữ hành vi đăng nhập hiện tại của tài khoản cũ chưa được gán địa bàn. Phân quyền của các vai trò khác, bản ghi lịch sử và liên kết địa bàn được giữ nguyên. |

Chỉ ẩn địa bàn trên web không thực thi được quy tắc đăng nhập. Có thể bật lại để khôi phục đăng nhập. Migration thêm cột có giá trị mặc định và giữ các khóa ngoại hiện có.

### WO-SURVEY-REPAIR — sửa sau khảo sát, kiểm tra trước với báo cáo QR (03/12/2026)

| | |
|---|---|
| **Decision** | Khảo sát thấy đèn tắt / mờ là **xác nhận luôn và đi sửa luôn**, không qua kiểm tra. Sự cố từ báo cáo QR và từ IoT vẫn ở `detected`; sự cố QR phải có kết quả kiểm tra xác nhận lỗi trước khi tạo phiếu sửa, trừ khi chính phiếu khảo sát thấy lỗi đó (WSR-5) |
| **Decision maker** | Yêu cầu của Mỹ ngày 03/12/2026 |
| **Scope** | `follow-up`, tạo phiếu đơn/lô, gợi ý và phân lịch tự động. WP5 hiển thị tác vụ tạo phiếu sửa trên phiếu khảo sát đã nghiệm thu và thông báo cần kiểm tra khi gặp `INSPECTION_REQUIRED`. Chạm hành vi API, nền SELF-SIGNED |

- **WSR-1** Bổ sung cặp `survey → repair` cho `POST /work-orders/{id}/follow-up`, mở rộng WSC-1. Giữ cặp `survey → inspection` cho client hiện có. Chỉ mang sự cố mở, chưa nằm trong phiếu đang hoạt động và khớp kết quả `out` / `dim` đã duyệt theo WSC-2…WSC-6. Sự cố QR khớp kết quả khảo sát cũng được mang sang (WSR-5). Quản lý tạo phiếu sửa đồng thời xác nhận các sự cố mang sang đang `detected`, ghi chuyển trạng thái trong audit tạo phiếu. Giữ `case_id` và `parent_work_order_id`; không sinh sự cố trùng.
- **WSR-2** Sự cố **được tạo** khi accept báo cáo QR cần phiếu `inspection` đã `verified` với `fault_present` cho chính sự cố đó. Tạo phiếu sửa khi thiếu kết quả trả 409 `INSPECTION_REQUIRED` kèm `fault_ids`. Giới hạn áp cả khi sự cố đã `confirmed` theo dữ liệu cũ hoặc qua PATCH, thay phần cho phép sửa sau PATCH của CAD-3. Ngoại lệ duy nhất là WSR-5. Báo cáo **gộp** vào sự cố có sẵn giữ nguồn gốc của sự cố đó. Các phiếu sửa đã tạo giữ nguyên.
- **WSR-3** Gợi ý lịch và auto-dispatch đưa sự cố QR còn mở, chưa qua kiểm tra vào nhóm kiểm tra, kể cả khi sự cố đã `confirmed`. API vẫn hiển thị đúng trạng thái lưu. Khi kiểm tra đã nghiệm thu và ghi nhận có lỗi, áp dụng luồng sửa hiện có.
- **WSR-4** Quản lý **duyệt sweep** là quyết định xác nhận: sự cố `lamp_out` / `lamp_dim` sinh từ sweep được tạo thẳng ở `confirmed`, `confirmed_by` = Quản lý duyệt, `confirmed_at` = lúc duyệt (cùng cách ảnh cột đã làm). Audit tạo sự cố giữ actor `cv` (phát hiện tự động, kèm phiên bản model) và ghi thêm `confirmed_by` / `confirmed_at`; quyết định của người đã có audit duyệt sweep riêng. Hệ quả: gợi ý lịch / auto-dispatch đề xuất **sửa chữa** cho các sự cố này, và `POST /work-orders` tạo phiếu sửa trực tiếp được. `POST /sweeps/{id}/review` chỉ `accept` / `return` **cả sweep**, không loại được từng cột, nên cột CV báo sai được gỡ bằng WSR-6. Sự cố đã sinh trước thay đổi này giữ `detected`.
- **WSR-5** Trong `follow-up` khảo sát → sửa chữa, sự cố QR khớp kết quả `out` / `dim` của **chính phiếu khảo sát** (cùng cột, cùng loại hiệu lực, cùng `data_source`, WSC-2…WSC-6) **không** cần phiếu kiểm tra: khảo sát là lần kiểm tra. Cần ngoại lệ này vì sự cố QR đang mở chặn sweep sinh sự cố CV trùng, nên nếu loại nó thì cột kỹ sư đã thấy hỏng không đi sửa thẳng được. Sự cố QR `detected` được xác nhận lúc tạo phiếu sửa và ghi trong `fault_changes`. Ngoài đường này WSR-2 / WSR-3 giữ nguyên: tạo phiếu sửa thường vẫn trả `INSPECTION_REQUIRED`, gợi ý lịch vẫn đề xuất kiểm tra cho tới khi Quản lý tạo phiếu sửa từ khảo sát.

- **WSR-6** `PATCH /faults/{id}` nhận thêm `confirmed → rejected` cho sự cố **sinh từ quan sát khảo sát**: từ sweep (`source_channel = cv` và có `origin_observation_id`) **hoặc** từ ảnh / clip cột đã confirm (có `origin_pole_photo_id`, kể cả nhãn kỹ sư `field_report`). Cả hai đều được xác nhận hàng loạt (sweep accept cả mẻ; Web xác nhận mọi ảnh chưa quyết khi duyệt báo cáo khảo sát) và quyết định đó không đổi lại được. Ảnh được đưa vào theo ý kiến WP5, Mỹ đồng ý 03/12/2026. `allowed_actions` của sự cố đó có `reject` (không có `confirm`). **Bắt buộc `note`** (lý do) trong chính request reject một sự cố `confirmed`; thiếu hoặc trắng → 400 `VALIDATION_FAILED` `field = note`; `detected → rejected` giữ nguyên, `note` vẫn tuỳ chọn. Giữ chặn cũ: sự cố đang nằm trong phiếu sửa chữa chạy → 409 `FAULT_IN_ACTIVE_REPAIR`; `in_progress` trở đi → 409 `INVALID_STATE_TRANSITION` (huỷ phiếu sửa **đã bắt đầu** không trả sự cố về `confirmed`). Sự cố `confirmed` nguồn khác (kiểm tra, ON/OFF phiếu định vị PG-20, IoT, QR) **không** reject được, trừ ngoại lệ WSR-7. `confirmed_by` / `confirmed_at` ghi người và lúc reject như luồng `detected → rejected`; audit `rejected` giữ trạng thái trước là `confirmed`. Reject chỉ tác động đúng sự cố đó: **không** trả lại trạng thái cột đã công bố (cột vẫn `out` / `dim` tới lần quan sát công bố mới hơn), không đụng sự cố khác trên cột, không đổi quyết định ảnh. Không đổi schema, enum, mã lỗi. WP5 cần làm mới nút "Từ chối sự cố" (Web chưa gọi `PATCH /faults/{id}`).

- **WSR-7** (Mỹ đồng ý 03/12/2026, theo câu hỏi WP5) Hai thay đổi đi cùng WSR-2. (a) `FaultItem` (và `ReportedFault`) thêm **`needs_inspection: boolean`**, luôn có: `true` khi sự cố còn mở, sinh từ báo cáo QR và chưa có phiếu `inspection` `verified` ghi `fault_present` — đúng tập mà `POST /work-orders` loại `repair` trả `INSPECTION_REQUIRED`. Không phụ thuộc người gọi mở được phiếu kiểm tra hay không. Ngoại lệ WSR-5 (phiếu sửa tạo tiếp từ khảo sát) vẫn mang sự cố `true`. (b) Sự cố QR đang `confirmed` mà có phiếu kiểm tra `verified` ghi `fault_absent` và **không** phiếu nào ghi `fault_present` thì Quản lý được `PATCH confirmed → rejected` (`note` bắt buộc, `allowed_actions` có `reject`); `inconclusive` hoặc phiếu chưa nghiệm thu không mở quyền này. Không có đường này thì sự cố đó vừa không sửa được (WSR-2) vừa không đóng được. Trường mới là thay đổi cộng thêm trên response; không đổi schema DB, enum, mã lỗi.

Rollback bằng cách hoàn tác commit ứng dụng. Không đổi schema; các phiếu đã tạo và audit đã ghi tiếp tục là lịch sử nghiệp vụ.

### IOT-BRIDGE-RELAY-1 — giới hạn relay khi ghi nguồn đo

| Trường | Nội dung |
|---|---|
| **Decision** | POST/PUT nguồn đo chỉ nhận relay 1. OpenAPI khai `relay_no` enum `[1]`. Relay khác trả 400 `VALIDATION_FAILED` với `details.field: relay_no`. |
| **Decision maker** | Chủ PR #246 đề xuất. Chờ maintainer duyệt. |
| **Date** | 14/11/2026 |
| **Scope** | Quy tắc trước khi chuyển nguồn đo IoT Bridge sang liên kết trực tiếp node và feeder. Xem IOT-BRIDGE-FEEDER. |

### IOT-BRIDGE-FEEDER — nguồn đo theo feeder và trạng thái cấp điện

| Trường | Nội dung |
|---|---|
| **Decision** | Ghi nguồn IoT Bridge trực tiếp theo `feeder_id`. POST/PUT `/source` bỏ `relay_no` và `pole_id` khỏi hợp đồng. Một node có tối đa một nguồn và một feeder có tối đa một node qua bridge. |
| **Decision maker** | Nhóm IoT đề xuất trên nhánh `iot`. Chờ maintainer duyệt. |
| **Date** | 14/11/2026 |
| **Scope** | API nguồn, điều khiển, chẩn đoán IoT Bridge và dữ liệu trạng thái cấp điện trên bản đồ. API relay của Telemetry tiếp tục phục vụ kênh điều khiển hiện có. |

- Migration lấy `feeder_id` từ JSON của hồ sơ nguồn đã lưu và áp ràng buộc duy nhất cho feeder. Hồ sơ cũ tiếp tục dùng liên kết node và feeder khi feeder còn thuộc cùng tủ và xã. Hai thuộc tính lịch sử `relay_no`, `pole_id` trong hồ sơ cũ không còn ảnh hưởng đến chẩn đoán hay điều khiển.
- `GET /map/poles` và `GET /map/poles/{poleId}` trả `power_state: on \| off \| unknown` cho trụ. Chi tiết trụ trả cùng trạng thái cho các fixture đang lắp. Danh sách và chi tiết `/assets/feeders` cùng `feeders[]` trong `/map/cabinets` dùng chung trạng thái. Trạng thái dựa trên đầu ra node báo trong ACK hoặc telemetry còn mới. `fixture_status` tiếp tục phản ánh tình trạng chiếu sáng.

### IOT-DIAGNOSTICS — đăng ký và chẩn đoán nguồn đo IoT (11/11/2026)

**Mở rộng đăng ký gộp (15/11/2026, SELF-SIGNED theo luồng testbed, chờ maintainer duyệt).** Admin gọi
`POST /api/v1/iot/nodes` với `server_id`, thông tin tủ, feeder và thiết bị MQTT. BE tạo node và lưu nguồn đo trong cùng giao dịch DB; Bridge bổ sung tuyến vào gateway đã cấp secret. Gửi lại cùng cấu hình trả `200` và cùng `node_id`; tạo mới trả `201`; xung đột trả `409`. Với nhiều gateway đủ điều kiện, thiết bị chưa có tuyến cần `gateway_id`. Nếu Bridge đã lưu tuyến mà commit DB thất bại, gửi lại request để hoàn tất cấu hình; tuyến đã cấp được dùng lại. Secret cấp một lần theo gateway và hỗ trợ cấp trước khi thêm node. `POST /iot/servers` cho phép bỏ `base_url` khi có địa chỉ mặc định hợp lệ. MQTT gateway lấy danh sách giới hạn theo Client ID đã xác thực, tối đa 32 node. API quản trị tuyến tiếp tục phục vụ cấu hình hiện có.


| Trường | Nội dung |
|---|---|
| **Decision** | Ghi nhận sáu route IoT của PR #213 để review trước khi hợp nhất Contract. |
| **Decision maker** | Chờ maintainer duyệt PR #213. |
| **Date** | 11/11/2026 |
| **Scope** | Backend và web testbed; chưa nằm trong Contract hoặc tasks-backend. |

| Endpoint | Capability | Hành vi |
|---|---|---|
| `GET /api/v1/iot/servers` | `ReadNetwork` | Hiện server có vị trí trong xã được xem hoặc có node thuộc xã được xem. `online` khi broker nhận heartbeat của gateway trong 30 giây gần nhất, `offline` khi chưa nhận hoặc đã quá hạn. `unconfigured` khi chưa xác định được gateway duy nhất từ ánh xạ thiết bị, `broker_down` khi broker dừng và `unreachable` khi nguồn trạng thái không truy cập được hoặc trả dữ liệu không hợp lệ. |
| `POST /api/v1/iot/nodes/{nodeId}/command` | `ControlLighting` | Gửi ON, OFF hoặc AUTO qua nguồn IoT đã đăng ký của node trong phạm vi xã. Trả 202 khi bridge chấp nhận. Gateway phải online. Yêu cầu và phản hồi chấp nhận được audit theo mã lệnh. Lệnh có hạn 5 phút (expires_at). |
| `GET /api/v1/iot/nodes/{nodeId}/command` | `ReadNetwork` | Đọc mã lệnh hiện tại, ACK và `power_state` của node trong phạm vi xã. |
| `GET /api/v1/iot/nodes/{nodeId}/command/history` | `ReadNetwork` | Lịch sử lệnh qua IoT Bridge theo node và phạm vi xã, mới nhất trước. Đọc audit theo `page` và `page_size`. `requested_by` ưu tiên tên hiển thị, dùng mã tài khoản audit nếu thiếu tên. `status` là `pending` cho tới khi nhận ACK hợp lệ, sau đó `success`, không giới hạn thời gian chờ. Gộp các lần AUTO đổi ON/OFF từ telemetry với `requested_by: sensor`, `command: ON/OFF`, `status: success` trước khi phân trang. Trả `503` khi không thể đối chiếu ACK. |
| `PUT /api/v1/iot/servers/{serverId}/location` | `ManageSettings` | Lưu xã/phường và GPS gateway. GET servers trả vị trí trong phạm vi xã. |
| `GET /api/v1/iot/poles/{poleId}/control` | `ReadNetwork` | Tra feeder và node của trụ. `control_channel` là `iot_bridge` khi node cho phép điều khiển qua bridge. |
| `PUT /api/v1/iot/servers/{serverId}/gateways/{gatewayId}/route` | `ManageSettings` | Gán Gateway ID với Device ID qua bridge đang chạy. |
| `POST /api/v1/iot/servers` | `ManageSettings` | Đăng ký server, trả 201; origin ngoài allowlist hoặc sai định dạng trả 400, ID trùng 409, lỗi lưu 503. |
| `GET /api/v1/iot/servers/{serverId}/gateways/routes` | `ManageSettings` | Liệt kê tuyến của bridge và cờ credential_issued. |
| `PUT /api/v1/iot/nodes/{nodeId}` | `ManageAssets` | Gắn hoặc cập nhật nguồn đo của node hiện có. Khi node đã gỡ tủ, lấy tủ từ feeder trong cùng xã. Kiểm tra xã của server và quyền MQTT. |
| `DELETE /api/v1/iot/nodes/{nodeId}` | `ManageAssets` | Xóa mềm bằng cách gỡ tủ, relay và nguồn đo đang hoạt động. Giữ node, nguồn đã lưu và lịch sử. Trả 204 khi gửi lại. Với nguồn tĩnh, lưu một bản sao đã gỡ vào DB. |
| `GET /api/v1/iot/nodes` | `ReadNetwork` | Phân trang theo xã, sắp created_at / độ dài ID / ID; trạng thái `online`, `offline`, `unconfigured`, `no_data`, `source_unavailable`. |
| `POST /api/v1/iot/servers/{serverId}/gateways/{gatewayId}/credential` | `ManageSettings` | Cấp secret gateway một lần qua bridge. |
| `GET /api/v1/iot/feeders/{feederId}/electrical` | `ReadNetwork` | Mẫu điện mới nhất xác định theo lần gắn nguồn của mạch. Nếu node đã gỡ, giữ số đo cuối với `offline` và `power_state: unknown`. |
| `GET /api/v1/iot/feeders/{feederId}/electrical/history` | `ReadNetwork` | Lịch sử có phân trang và nguồn từng mẫu. Dùng giờ đo RTC để gán mẫu vào mạch theo khoảng gắn nguồn của node, dùng giờ nhận khi thiếu RTC. Trả chung dữ liệu trước và sau thay node. |
| `GET /api/v1/iot/nodes/{nodeId}/electrical/history` | `ReadNetwork` | Đọc lịch sử điện của node trong phạm vi xã. Mặc định trả `page`, `page_size`, `total` và `items`; thứ tự giảm dần theo `sort_by=received_at` (giờ Bridge nhận) hoặc `measured_at` (giờ RTC của node). Mẫu thiếu giờ đo nằm cuối ở chế độ `measured_at`. Truy vấn cũ với `after` hoặc `limit` tiếp tục trả kết quả theo cursor. |
| `GET /api/v1/iot/nodes/{nodeId}/electrical` | `ReadNetwork` | Mẫu mới nhất, đơn vị V/mA/mW, với `status` là `online`, `offline` hoặc `no_data` và `power_state` theo đầu ra node. |
| `GET /api/v1/iot/nodes/{nodeId}/diagnostics` | `ReadNetwork` | Chẩn đoán cấp feeder với `normal`, `anomaly`, `stale`, `no_data`. Có cảnh báo mất áp và tùy chọn hiệu chuẩn 10 bóng. |

- Hai GET chi tiết trả 404 nếu node không tồn tại hoặc ngoài xã, và 503 `IOT_SOURCE_UNAVAILABLE` nếu cấu hình không dùng được hoặc upstream không trả JSON hợp lệ.
- `unconfigured` là chưa có ánh xạ hợp lệ; `no_data` là đã cấu hình nhưng nguồn chưa có mẫu; `source_unavailable` là nguồn lỗi hoặc hết ngân sách truy vấn của trang. Danh sách node giới hạn tổng thời gian chờ upstream 5 giây. OpenAPI hợp nhất khai enum cho trạng thái server, node, mẫu điện, chẩn đoán, mã bất thường và kết quả đếm bóng. Kênh lệnh bridge giữ wire format `AUTO`/`MANUAL`, `ON`/`OFF` hoặc `null`.
- Origin phải khớp chính xác scheme/host/port trong `IotDiagnostics:AllowedOrigins` do bên triển khai cấp. Mặc định danh sách rỗng. Chỉ allowlist origin do bên triển khai kiểm soát, bao gồm DNS nếu dùng hostname; client tắt redirect và proxy.
- Đăng ký mới được ghi vào PostgreSQL cùng người tạo, thời điểm UTC và correlation ID. Ánh xạ khai sẵn trong cấu hình vẫn đọc được nếu origin đã được allowlist. Triển khai dùng cấu hình từ bản thử cũ cần chuyển ánh xạ vào DB hoặc cấp qua cấu hình tĩnh.
- Nguồn HTTP của testbed hỗ trợ `lamp_count_calibration: "4v"` hoặc `"5v"` theo node. Cờ cũ `use_ten_lamp_calibration` chọn 5 V khi không truyền cấu hình mới. Hồ sơ 4 V đánh giá 25 mẫu ON cùng phiên trong dải 4,00–4,13 V, dựa trên dải dòng và số mẫu vượt mốc cho 6–10 bóng. Trả thêm trung vị và số mẫu qua mốc. Điện áp gần 0 khi ON báo `voltage_loss`.
- **Sức khỏe cảm biến testbed 17/11/2026.** Theo kế hoạch người dùng duyệt, API diagnostics thêm `sensor_health` và dùng chung `IotAnomaly` cho các mã DS3231, INA226, BH1750, microSD và LoRa. Bản tin MQTT `sensorHealth` ghi snapshot mới nhất kèm phiên bản firmware tại Bridge và ACK sau khi lưu. Bản tin sức khỏe có thời điểm nhận riêng và hết hạn sau 60 giây. Xem [hướng dẫn FE](LUXMAP-IOT-FE.md#lỗi-sức-khỏe-cảm-biến).
- **Điều chỉnh cảnh báo testbed 16/11/2026.** API chẩn đoán phát `telemetry_stale`, `voltage_loss`, `voltage_deviation`, `lamp_count_shortfall`. Các mã `current_when_off`, `current_deviation`, `power_deviation` được bỏ khỏi phản hồi và OpenAPI. Dữ liệu đo dòng và công suất tiếp tục có ở API điện và lịch sử.



### SURVEY-WEEKLY-CUTOFF — chốt kế hoạch trước khi lưu thay đổi (17/12/2026)

Áp dụng tuần Thứ Hai–Chủ Nhật và mốc 17:00 thứ Năm giờ Việt Nam. Bổ sung quy tắc thực thi của SURVEY-SCHED-1, giữ nguyên hình dạng API và schema DB.

- Job và PATCH/DELETE khóa cùng hàng lịch. Nếu mốc chốt đã đến mà job chưa sinh phiếu, PATCH/DELETE sinh các ca đã chốt từ cấu hình cũ trước khi lưu. Phiếu, thông báo, biên nhận và thay đổi lịch commit cùng giao dịch. Mỗi SaveChanges có đúng một sự kiện audit.
- Sửa kỹ sư, ghi chú, tạm dừng hay xóa lịch sau mốc chốt chỉ ảnh hưởng từ kỳ kế hoạch còn mở. PATCH cấu hình đang chạy trả `starts_on_week` và `first_occurrence_date` theo cấu hình vừa lưu khi có thay đổi. Tuần đã chốt dùng phiếu thật. Quản lý đổi người cho ca đã giao qua chi tiết phiếu như hiện tại.
- Ví dụ 17:05 ngày 17/12 sửa An thành Bình: phiếu 21/12 vẫn giao An, lịch mới áp dụng từ tuần 28/12. Lần chạy lúc 17:10 thấy biên nhận và không sinh lại. Phiếu khảo sát thủ công cùng tuyến/ngày tiếp tục thay thế ca định kỳ theo SURVEY-SCHED-2. Bật lại lịch tính kỳ mở tại thời điểm bật.
- Android tiếp tục dùng thông báo giao phiếu trong app. Mốc chốt không thêm giới hạn cho nút Bắt đầu.

### SURVEY-SCHED-1 — lịch khảo sát định kỳ theo tuần (09/11/2026)

| Trường | Nội dung |
|---|---|
| **Decision** | Cấu hình tuyến khảo sát hàng tuần, CRUD và job sinh phiếu trước tuần khảo sát. |
| **Decision maker** | **Mỹ (Dylan), chốt 09/11/2026 · SELF-SIGNED**, nền tạm tới FW kế tiếp. |
| **Date** | 09/11/2026 |
| **Scope** | WP2 / WP5; chưa hợp nhất Contract/OpenAPI, dùng capability hiện có. |

- Bảng `survey_recurring_schedule`: `schedule_id` SSCH tối thiểu 4 số (sequence `survey_recurring_schedule_id_seq`),
  `commune_id`, `segment_id`, `day_of_week` smallint 1–7 (T2–CN), `assigned_to?`, `is_active` mặc định true,
  `starts_on_week` date bắt buộc T2, `note?` tối đa 1000 ký tự, `created_by`, `created_at`, `updated_at` UTC.
  Unique `(segment_id, day_of_week)` →409 `SURVEY_SCHEDULE_EXISTS`; FK tài sản/người/xã Restrict.
  Bảng `survey_recurring_occurrence`: PK `(schedule_id, scheduled_date)`, xã, work_order_id, created_at;
  FK ghép cùng xã tới lịch Cascade, tới phiếu Restrict. Hai bảng đều scoped; lịch audited.
- `/api/v1/survey-schedules/recurring`: **GET** (`ReadWorkOrders`) có `commune_id?`, page/page_size chuẩn,
  sắp created_at / length(schedule_id) / schedule_id; trả `schedule_id, commune_id, segment_id, segment_name,
  day_of_week, assigned_to, assigned_to_name, is_active, note, starts_on_week, first_occurrence_date,
  created_at, created_by, updated_at`. Không lọc xã = mọi xã trong phạm vi; ngoài phạm vi →403 `COMMUNE_FORBIDDEN`.
  **POST** (`ManageWorkOrders`, chỉ manager, admin/superior/field_engineer →403 `ROLE_FORBIDDEN`):
  `{commune_id,segment_id,day_of_week,assigned_to?,note?}` →201 item.
  Weekday phải số nguyên 1–7 →400 `VALIDATION_FAILED` với details.field; segment không thấy →404 `ASSET_NOT_FOUND`;
  khác xã mà không inter_commune →409 `CROSS_COMMUNE_REFERENCE`; assignee sai →409 `ASSIGNEE_NOT_ELIGIBLE`.
  `schedule_id/starts_on_week/is_active/created_by/first_occurrence_date` có trong POST →400 `SERVER_OWNED_FIELD`.
- **PATCH /{id}** chỉ cho `is_active`, `assigned_to` (nullable), `note` (nullable), ít nhất một field;
  không sửa commune/segment/weekday hay trường server-owned. Tắt rồi bật lại tính lại starts_on_week từ lúc bật.
  **DELETE /{id}** →204 xoá lịch và occurrences, **giữ nguyên phiếu đã sinh**.
  Không thấy/ngoài scope →404 `SURVEY_SCHEDULE_NOT_FOUND`. Tạo/sửa/xoá mỗi SaveChanges đúng một audit của người thực hiện.
- Lịch dùng `Asia/Ho_Chi_Minh` theo `WorkOrderAgendaOptions.TimeZone`, tuần luôn T2–CN, cả 7 ngày.
  Với T là giờ thiết lập, M là T2 tuần chứa T, cutoff = M + 3 ngày 17:00:
  **T < cutoff** → starts_on_week=M+7; **T ≥ cutoff** → M+14.
  first_occurrence_date = starts_on_week+(day_of_week−1), **luôn là lần đầu**, không nhảy theo tuần đang chạy.
  Ví dụ 2025: T3 04/11 10:00 chọn T4 →12/11; T6 07/11 chọn T4 →19/11;
  T2 10/11 chọn T6 →**21/11**. FE spec ghi 14/11 ở ví dụ cuối là sai (cùng tuần), làm theo luật chốt.
  T5 16:59:59 ở phía trước cutoff, 17:00:00 đã ở phía sau.
- Job `survey_recurring_generate` mỗi 15 phút, lease hạ tầng scheduled_job; trước cutoff chỉ tới CN tuần này,
  từ cutoff tới CN tuần kế tiếp. Sinh từ **hôm nay địa phương** tới horizon_end, đúng weekday, tuần ≥ starts_on_week,
  lịch active. Bù lần chạy lỡ, không bù ngày đã qua. Đọc ứng viên unscoped chỉ đọc, ghi bằng Open(commune).
  Chống trùng **hai lớp**: receipt PK, order+receipt một SaveChanges; và bất kỳ survey chưa cancelled chứa tuyến đó
  trong work_order_segment **cùng ngày** (từ 02/12/2026, SURVEY-SCHED-2; trước đó là cùng tuần) ⇒ không sinh, không ghi receipt. Huỷ phiếu thủ công ⇒ kiểm lại và sinh;
  **huỷ phiếu đã sinh vẫn giữ receipt nên không sinh lại**, kể cả khi đổi ngày phiếu.
- Phiếu: survey, xã của lịch, một segment position=0, title `Khảo sát toàn tuyến - {SegmentName}`,
  scheduled_date=due_date=ngày khảo sát, note lịch hoặc `Tự động sinh từ lịch khảo sát định kỳ {schedule_id}`,
  created_by của lịch. Dùng phần ghi chung CreateSurvey (ID/audit Created/thông báo Assigned), một transaction nhỏ mỗi occurrence.
  Assignee chỉ định còn đủ điều kiện thì giữ; không thì `EngineerLoadBoard.SelectOn`: tải tuần ít nhất, rồi ngày,
  rồi user ID length/ordinal; **bỏ quota ngày, không dời ngày**, tính cả phiếu vừa sinh. Không kỹ sư → open, Warning, không thông báo mới.
- **Không hỗ trợ tạm dừng/dời từng tuần cụ thể.** Quản lý huỷ hoặc đổi ngày chính phiếu đã sinh;
  muốn dừng một tuần chưa sinh thì tắt lịch rồi bật lại (starts_on_week tính lại).
  FE vẽ thẻ ảo [Định kỳ] tháng hiện tại/kế tiếp từ starts_on_week + weekday, dùng first_occurrence_date cho lời xác nhận,
  phân biệt thẻ ảo với phiếu thật, tải lại sau CRUD, xử lý 400/403/404/409, không giả định phiếu đã sinh từ thẻ ảo.
  Không có endpoint ngoại lệ tuần, không capability/notification type mới.


### WO-BATCH-1 — tạo hàng loạt phiếu công việc (09/11/2026)

| Trường | Nội dung |
|---|---|
| **Decision** | Thêm `POST /api/v1/work-orders/batch`, dùng capability hiện có `ManageWorkOrders`; body `{ "items": [ <body POST /work-orders>, … ] }`. |
| **Decision maker** | **Mỹ (Dylan), chốt 09/11/2026 · SELF-SIGNED** — nền tạm tới FW kế tiếp, chưa hợp nhất Contract/spec. |
| **Date** | 09/11/2026 |
| **Scope** | WP2 / WP5; không schema, migration, capability mới hay thay đổi field hiện hành. |

- `items` bắt buộc, từ **1–50** phần tử; thiếu/null/rỗng/quá 50 → **400 `VALIDATION_FAILED`**, `details.field = "items"`.
  Phần tử null → cùng mã 400 kèm `details.index` (0-based).
- Mỗi phần tử dùng đúng logic tạo phiếu đơn (kể cả lịch, server-owned field, assignee, audit và thông báo), không đổi thứ tự gửi lên.
  Thành công → **201** `{ "count": N, "created_items": [ WorkOrderDetail, … ] }` theo thứ tự `items`, **không header Location**.
- **Một transaction toàn lô**, mỗi phiếu một SaveChanges / một audit `created`; bất kỳ phần tử lỗi thì rollback mọi phiếu,
  liên kết, audit và thông báo trong lô. Trả nguyên code/status/message/details của lỗi tạo đơn, cộng **`details.index`**.
  Fault trùng giữa các phần tử hoặc đã thuộc phiếu mở → **409 `FAULT_ALREADY_IN_WORK_ORDER`** cùng index.
- **Không idempotency / `client_op_id`**: FE khóa nút trong lúc gửi, khi lỗi mạng phải tải lại danh sách và đối chiếu trước khi thử lại;
  không gửi lại mù vì request trước có thể đã commit. **Không kiểm quota / cân bằng tải**: Quản lý được đổi người và ngày.
- Phạm vi quyền dùng nguyên ma trận `ManageWorkOrders` hiện tại (chỉ `manager`). Ticket yêu cầu test `system_admin` nhận 201
  mâu thuẫn ma trận hiện hành và yêu cầu không đổi quyền; cần Mỹ chốt trước khi mở quyền, chưa thay đổi ma trận trong WO-BATCH.
### WO-AUTODISPATCH-1 — preview phân lịch kiểm tra tự động (09/11/2026)

**Mỹ chốt 09/11/2026 · SELF-SIGNED**, nền tạm tới FW kế tiếp; chưa hợp nhất Contract/spec.

- `POST /api/v1/work-orders/auto-dispatch/preview`, capability có sẵn `ManageWorkOrders`.
  **POST chỉ vì có body** tuỳ chọn `{commune_id?: string|null}`; vắng/body rỗng/null/chuỗi rỗng = toàn phạm vi.
  Không ghi phiếu, audit, thông báo hay lấy khoá. Ngoài xã →403 `COMMUNE_FORBIDDEN`; kiểu sai →400 `VALIDATION_FAILED`.
- Ứng viên chỉ `detected`, không có liên kết `work_order_fault` với `released_at IS NULL`, qua query filter.
  Lấy tối đa 2000 theo severity hạng tường minh rồi `detected_at`, hoà theo length/id.
  Dư vào `skipped[{fault_id,reason:LIMIT_EXCEEDED}]`; không tuyến vào `NO_SEGMENT`.
- Gom `(commune_id,segment_id)`, đếm cột **phân biệt**, mọi fault cùng cột chung ca; fault không cột mỗi cái một đơn vị.
  Tách tối đa 8 đơn vị theo cùng phép chiếu vị trí của WO-12, fault không cột ở cuối theo length/id.
  Tiêu đề `Kiểm tra {n} cột sự cố - {SegmentName}`, tuyến tách ca thêm ` (ca {i}/{k})`; note `Phân lịch tự động`.
  Đường liên xã ngoài scope chỉ dùng hình học để sắp, tên hiển thị dùng segment ID nếu không đọc được tên.
- Khởi điểm = `WorkOrderAgendaOptions.NightOf(TimeProvider.GetUtcNow()) + LeadDays` (mặc định 2),
  **chạy cả 7 ngày, không bỏ T7/CN**, không ngày lễ; due = scheduled.
  `WorkOrders:AutoDispatch` trong appsettings: `LeadDays=2, QuotaPerDay=2, MaxPolesPerOrder=8`, tất cả >0 khi khởi động.
- Kỹ sư dùng chung eligibility với Create/assignees (field_engineer, không khoá, thuộc xã).
  Tải = **mọi loại phiếu trừ cancelled**, có người và ngày; cộng đề xuất đã xếp.
  Xét ngày tăng dần, tải ngày <quota; chọn ít tải tuần **Thứ Hai–Chủ Nhật**, rồi tải ngày, rồi user ID length/ordinal.
  Tối đa 366 ngày; chạm giới hạn trả ca chưa gán với `SEARCH_LIMIT_EXCEEDED` để người quản lý xếp tay.
  Không kỹ sư: vẫn trả ca ngày khởi điểm, assigned_to null, `NO_ELIGIBLE_ENGINEER`.
- Xếp ca: max severity critical/high/medium/low, max priority_score (null thấp nhất), detected_at sớm nhất,
  segment length/id, số ca; response theo ngày rồi thứ tự xếp. Quota **chỉ gợi ý**, Create/batch không kiểm lại.
- Response: `{start_date,fault_count,order_count,proposals[],skipped[]}`; fault_count là số fault trong proposals.
  Mỗi proposal có `task_kind=inspection,title,scheduled_date,due_date,assigned_to,fault_ids,note` khớp trường tạo của
  batch `items[]`, cộng `commune_id,segment_id,segment_name,assigned_to_name,pole_ids,pole_count,max_severity,unassigned_reason`.
  `pole_count` đếm đơn vị (kể cả fault cấp đoạn không cột); fault_ids theo dọc tuyến.
  Ticket gọi nhóm này “sáu trường” nhưng danh sách thực tế có **bảy** khoá kể cả note; giữ đầy đủ cả bảy.
- **FE cần làm:** hiện popup preview, cho sửa người/ngày, gửi các trường tạo vào `POST /work-orders/batch` (WO-BATCH).
  Chưa gửi thông báo WP5 trong phiên này.
- **Mâu thuẫn chờ Mỹ chốt:** ticket yêu cầu system_admin được và caller `*` nhiều xã, nhưng WO-1,
  `docs/authorization-guide.md` và `LuxMapPolicies.Matrix` hiện chỉ cho manager vào ManageWorkOrders.
  Giữ policy hiện hành (system_admin →403), không mở rộng quyền các endpoint Create/Patch/Assign khác.
  Planner vẫn tách xã đúng; chưa có đường HTTP caller `*` được phép theo ma trận hiện hành.

### WO-AUTODISPATCH-2 — sự cố IoT vào phân lịch tự động, trường IoT trên phiếu (18/11/2026)

**Mỹ chốt 18/11/2026 · SELF-SIGNED**, chạm bề mặt API (chỉ thêm trường / nới null), nền tạm tới FW kế tiếp; chưa hợp nhất Contract.

- Sự cố **không tuyến nhưng có `cabinet_id`** (sự cố IoT: thiết bị ở tủ, không cột, không tuyến — I-18) **không còn vào
  `NO_SEGMENT`**: gom theo `(commune_id, cabinet_id)`. Sự cố có tuyến vẫn gom theo tuyến dù có `cabinet_id`.
  `NO_SEGMENT` chỉ còn cho sự cố thiếu cả hai. Không có nhánh gom theo xã: thiết bị luôn gắn một tủ.
- Ca theo tủ: mỗi sự cố là một đơn vị (không cột), tách tối đa `MaxPolesPerOrder` theo length/id;
  tiêu đề `Kiểm tra tủ {cabinet_name} - {n} sự cố IoT` (+ ` (ca {i}/{k})`), tên tủ đọc qua query filter, không đọc được thì dùng mã tủ.
  Cùng severity / điểm / thời điểm: ca theo tuyến xếp trước ca theo tủ.
- Proposal: **`segment_id`, `segment_name` nay nullable** (null ở ca theo tủ), **thêm `cabinet_id`** (null ở ca theo tuyến);
  `pole_ids` rỗng, `pole_count` = số sự cố. Tạo phiếu vẫn qua `POST /work-orders/batch` với `fault_ids` (đã nhận phiếu kiểm tra không tuyến).
- `node_offline` nay **ghi `cabinet_id`** = tủ của thiết bị lúc phát hiện (trước chỉ sự cố chẩn đoán có). Sự cố `node_offline`
  cũ còn mở không có `cabinet_id` — không backfill — vẫn vào `NO_SEGMENT`, Quản lý tạo phiếu tay.
- Thiết bị IoT chỉ ở testbed (`calibration_rig` / `simulated`): phiếu theo tủ là phiếu kiểm tra **tủ testbed**, giao kỹ sư của xã đó.
- `GET /work-orders/{id}` (và `work_orders[]` của `/sync/bundle`): mỗi `faults[]` thêm `origin_node_id`, `feeder_id`, `cabinet_id`,
  `iot_anomaly_code`, `recovered_at` — cùng tên với item `GET /faults`; null ở sự cố CV / hiện trường.
- **FE / mobile cần làm:** hiển thị ca theo tủ (không có tuyến) trong popup preview; hiện thông tin thiết bị trên sự cố của phiếu.
  Chưa báo WP5 / WP6.

### WO-AUTODISPATCH-3 — phân lịch tự động cho sửa chữa và cập nhật vị trí cột (01/12/2026)

**Mỹ chốt 01/12/2026 · SELF-SIGNED** theo yêu cầu của WP5 cùng ngày, chạm API (chỉ thêm trường / nới null), xây trên WO-AUTODISPATCH-1/2,
WO-BATCH-1, PG-2/PG-3 và SS-1…SS-5; nền tạm tới FW kế tiếp, chưa hợp nhất Contract. Im lặng 3 ngày làm việc = **ESCALATE**.
Không migration, không capability mới, không đổi `POST /work-orders` và `/work-orders/batch`.

- **Request** thêm `task_kinds?`: mảng `inspection` | `repair` | `pole_gps_update`. Vắng / `null` = `["inspection"]`: **cùng đề xuất như trước**.
  `survey`, mảng rỗng, trùng → 400 `VALIDATION_FAILED`, `details.field = "task_kinds"`. Giá trị lạ, số, `null` trong mảng, không phải mảng →
  400 `VALIDATION_FAILED` lúc đọc body như mọi enum trong body, **không có** `details.field` (yêu cầu ghi `WireEnum`, nhưng nó chỉ dành cho query string).
  Thứ tự giá trị gửi lên không ảnh hưởng kết quả.
- **Ứng viên:** mỗi sự cố mở thuộc **đúng một** loại: `detected` → `inspection`; `confirmed` / `in_progress` → `repair`; vẫn loại sự cố phiếu mở đang giữ.
  `pole_gps_update`: cột chưa có toạ độ mà không lệnh GPS mở nào giữ; cùng truy vấn với nhóm `missing_gps` của `/work-orders/suggestions`.
  Preview **không lọc `data_source`**, còn `/suggestions` mặc định `field`, nên hai con số có thể khác nhau.
- **Giới hạn 2000 áp riêng từng loại** (`LIMIT_EXCEEDED`). Với GPS, cột bị chặn được loại **trước** khi tính giới hạn, để cột cũ không tạo được phiếu
  không chiếm chỗ của cột tạo được. Cột bị chặn vào `skipped` với đúng mã `blocking_reason` của `/suggestions`:
  `POLE_SEGMENT_REQUIRED`, `SEGMENT_NOT_ACCESSIBLE`, `CROSS_COMMUNE_REFERENCE`.
  ⚠️ **`POLE_SEGMENT_REQUIRED` là trường hợp bình thường:** API vẫn cho tạo, import và tháo cột không tuyến (POLE-SEGMENT-NULL), dù form web bắt buộc tuyến.
  Mỗi tài khoản chỉ thuộc **một** xã (`ux_app_user_commune_user_id`), nên cột trên tuyến của xã khác trả `SEGMENT_NOT_ACCESSIBLE`;
  `CROSS_COMMUNE_REFERENCE` hiện không xảy ra qua HTTP (giữ vì dùng chung truy vấn).
- **Gom ca:** `repair` như `inspection` (tuyến; IoT không tuyến theo tủ; ≤ `MaxPolesPerOrder`), và không trộn hai loại trong một ca.
  `pole_gps_update` theo `(commune_id, segment_id)`, ≤ **`MaxPolesPerGpsOrder`** (cấu hình mới, mặc định **20**, 1…200 theo PG-2, sai thì không khởi động),
  thứ tự `created_at, length(pole_id), pole_id`. ⚠️ 20 là **giá trị khởi điểm, chưa có số đo thực địa**: từ PGP-2 mỗi cột báo toạ độ còn cần ≥ 1 ảnh.
- **Xếp lịch:** mọi loại dùng **chung một** bảng tải, nên mỗi kỹ sư không vượt `QuotaPerDay` đề xuất mỗi đêm khi trộn loại.
  Thứ tự: max severity → **`repair` trước `inspection`** → `priority_score` → `detected_at` → như cũ. So loại ngay sau severity, vì `detected_at`
  hiếm khi trùng và luật sẽ gần như không có tác dụng. **Mọi ca GPS xếp sau** ca có sự cố; giữa các ca GPS: `created_at` sớm nhất, tuyến (length, id), số ca.
- **Response:** thêm `pole_target_count` (tổng cột trong các ca GPS). `proposals[].max_severity` **nay nullable**, `null` ở ca GPS;
  ca GPS có `fault_ids: []`, `pole_ids` = cột cần định vị, `segment_id` luôn có, `cabinet_id: null`.
  `skipped[]` thành `{task_kind, fault_id, pole_id, reason}`: `fault_id` **nay nullable**, mỗi mục chỉ có một trong hai ID.
  Tiêu đề: `Sửa chữa {n} cột sự cố - {SegmentName}`, `Sửa chữa tủ {cabinet_name} - {n} sự cố IoT`, `Cập nhật vị trí {n} cột - {SegmentName}`
  (+ ` (ca {i}/{k})`).
  ⚠️ OpenAPI vẫn xuất `max_severity` là `$ref` không nullable (hạn chế chung, PR #143 chờ WP5), nên **kiểu FE sinh ra không có `null`**.
- 🔴 **Không gửi nguyên `proposals[]` vào `batch` → 400.** Chọn trường theo loại. Chung: `task_kind, title, scheduled_date, due_date, assigned_to, note`.
  `inspection` / `repair` thêm **chỉ** `fault_ids` (có `pole_ids`, kể cả `[]`, hoặc `segment_id` khác null → 400 `VALIDATION_FAILED`).
  `pole_gps_update` thêm `segment_id` + `pole_ids`. Không loại nào được gửi `commune_id`. `batch` nhận **tối đa 50** phiếu, còn preview có thể dài hơn:
  FE chia lô, mỗi lô tạo hết hoặc không tạo gì, lô sau lỗi **không** huỷ lô trước; tải lại và đối chiếu trước khi thử lại.
- **Phương án A (Mỹ chọn):** phiếu `repair` tạo từ đề xuất là **gốc chuỗi mới** (`parent_work_order_id = null`), như khi tạo tay bằng `POST /work-orders`.
  Nó **không nối** với phiếu kiểm tra đã xác nhận sự cố (FR-2); khi phiếu đó còn mở, `follow-up` trên cùng sự cố → 409 `FAULT_ALREADY_IN_WORK_ORDER`.
  Cần giữ chuỗi thì dùng `follow-up` trước. Thống kê đếm theo phiếu (ST-7) nên không đổi. Đã cân nhắc và **bỏ**: B, loại sự cố từ phiếu kiểm tra
  khỏi preview (bỏ sót nhiều việc sửa); C, thêm phiếu cha vào `batch` (đổi API, không gộp được sự cố của nhiều phiếu cha).
- **Tiêu đề không quá 200 ký tự** (giới hạn của `POST /work-orders`): tên tuyến / tủ được tới 256 ký tự, nên **phần tên** bị cắt và kết bằng `…`,
  số ca giữ nguyên. Trước đây ca kiểm tra có tên quá dài sẽ bị `batch` trả 400.
- ⚠️ Một cột **không** được bảo đảm chỉ nằm trong một ca kiểm tra / sửa chữa: cột vừa có sự cố `detected` vừa có `confirmed` sẽ có ở cả ca kiểm tra
  lẫn ca sửa; và `fault.segment_id` giữ tuyến lúc ghi nhận, nên hai sự cố của một cột đã đổi tuyến có thể rơi vào hai ca cùng loại (có từ WO-AUTODISPATCH-1).
  `batch` vẫn nhận vì mỗi **sự cố** chỉ ở một ca.
- ⚠️ Sự cố IoT đã tự phục hồi nhưng còn mở **vẫn được đề xuất** (phục hồi là quan sát, không phải quyết định của người). FE cảnh báo bằng `recovered_at` của `GET /faults`.

**Phải báo:** **WP5** — toàn bộ mục này, nhất là cách chọn trường cho `batch`, giới hạn 50, `null` ở `max_severity` và chuỗi phiếu.
**WP6** — phiếu sửa theo tủ có thể có sự cố ở nhiều mạch: khi bắt đầu sửa mạch phải gửi `feeder_id`, nếu không → 409
`WORK_ORDER_FEEDER_SELECTION_REQUIRED` (luật có sẵn, nay dễ gặp hơn). **Chưa báo.**

### SEG-OUT-1 — sự cố cấp đoạn sinh khi duyệt sweep (10/11/2026, hiện thực SF-3)

| Trường | Nội dung |
|---|---|
| **Decision** | Accept sweep sinh **một** `fault` loại `segment_outage` cho mỗi chuỗi ≥ N cột tối liền nhau dọc tuyến, kèm một `fault_cluster`; N sự cố bóng của cột thành viên **vẫn sinh** và mang cùng `cluster_id`. |
| **Decision maker** | **Mỹ (Dylan), chốt 10/11/2026** — D-1…D-12 của `.ai/results/SURVEY-SEGMENT-OUTAGE-p1.md` theo đề xuất. **SELF-SIGNED** với phần chạm bề mặt API; nền tạm tới FW kế tiếp. |
| **Date** | 10/11/2026 |
| **Scope** | WP2; consumer WP5 (bản đồ, danh sách sự cố), WP6 (`open_faults`), WP4 (CV-15). Migration `AddSegmentOutageClustering`. Không field mới, không endpoint mới. **Chưa báo.** |

- 🔴 **Lệch chữ SF-3 (D-1):** SF-3 ghi "`out` / `dim`"; chốt lại là chuỗi **phải có ít nhất một cột `out`**. `dim` vẫn tính vào độ dài chuỗi.
  Lý do: `dim` là tỉ lệ so với baseline của chính từng cột, nên ba bóng già liền nhau không chung nguyên nhân mà vẫn tô cả tuyến.
- **Chuỗi:** theo `segment_id` + `chainage_m` trong `gis_snapshot` của run (thứ tự lúc xử lý, không phải hình học hiện tại, không phải
  `position` của phiếu); gộp hai bên đường. Thành viên là cột có trạng thái **đang công bố** `out` / `dim` sau khi accept này ghi phần của nó.
  `normal`, `unknown`, không quan sát được, chưa có trạng thái đều **cắt** chuỗi. Chuỗi phải có ít nhất một cột do **chính accept này** công bố
  (duyệt muộn một sweep cũ không dựng sự cố thuần từ số liệu của sweep mới hơn). Run cũ có snapshot thiếu `segment_id` / `chainage_m` → không gom.
- **N** = `system_setting` `segment_outage_min_poles` (số nguyên 2–10, mặc định 3, sửa qua `PUT /admin/settings/{key}`). Giá trị dùng lúc sinh
  lưu ở `fault_cluster.min_members`; luật gom cụm đăng ký ở `artifact_version` thành phần `clustering_algorithm` (hash assembly Survey),
  ghi vào `fault_cluster.clustering_model_version`.
- **Dòng cấp đoạn:** `pole_id = null`, `segment_id`, `cluster_id`, `source_channel = cv`, `data_source` của sweep, `fault_status = detected`,
  `location` = trung điểm cột đầu và cuối chuỗi (toạ độ trong snapshot), `status_confidence = null`, `origin_observation_id = null`
  (CHECK cấm khi không có cột), `detection_model_version = "{model}+{luật}"`, `severity` = `SurveyReview:SegmentOutageSeverity` (mặc định `high`),
  `detected_at` = lần quan sát sớm nhất trong các thành viên accept này công bố. **Xã = xã của tuyến**, kể cả khi chuỗi vắt sang xã khác;
  sự cố thành viên giữ xã của cột.
- **Cụm đang mở:** chuỗi mới **chồng hoặc kề** cụm của một `segment_outage` đang mở cùng tuyến và cùng `data_source` → vào cụm đó, không sinh
  dòng cấp đoạn mới. "Chồng hoặc kề" = một cột của chuỗi, hoặc một trong hai cột đứng sát hai đầu chuỗi, đang mang sự cố bóng thuộc cụm đó.
  Ngoài ra → cụm mới (hai đoạn tối cách nhau bởi cột khác trên một tuyến là hai nguyên nhân).
  Không bao giờ gộp khác `data_source`. Sự cố bóng **đang mở có từ trước** trên cột thành viên được gắn `cluster_id` khi đang null
  (audit `details_changed`); sự cố đã thuộc cụm khác giữ nguyên.
- **Ngữ nghĩa đếm — consumer phải biết:** một đoạn mất điện N cột là **N + 1 dòng** ở `GET /faults` và ở `open_faults` của `GET /sync/bundle`.
  Dòng `segment_outage` là *nguyên nhân*, N dòng bóng là *bằng chứng theo cột*; không cộng chéo, không đưa `segment_outage` vào mẫu
  precision / recall của lớp Normal / Dim / Out. `has_active_segment_fault` của `GET /map/segments` nay **thật sự bật**.
- **Từ chối mới khi accept:** tuyến của chuỗi tồn tại nhưng ngoài phạm vi người duyệt (chỉ xảy ra khi tuyến đã bị gỡ khỏi phiếu sau khi xử lý —
  tuyến còn trên phiếu mà ngoài phạm vi thì sweep vốn đã 404) → **403 `COMMUNE_FORBIDDEN`**, không công bố gì. Tuyến đã bị xoá → bỏ qua chuỗi đó.
- **Không làm ở đây (D-11, D-12):** cắt chuỗi theo mạch điện (audit của dòng cấp đoạn ghi `verified_feeder_poles` để biết độ tin cậy);
  tự đóng khi sweep sau thấy đèn sáng — `has_active_segment_fault` giữ tới khi Quản lý xử lý; hiện sự cố cấp đoạn ở chi tiết cột;
  gom từ ảnh cột được xác nhận (`ReviewedPolePhotoPublisher` không có run / chainage).

**Đưa lên `dev` sau WSR-4 / WSR-6 (06/12/2026):**

- Dòng `segment_outage` **vẫn tạo ở `detected`**, không tự `confirmed` như sự cố bóng của WSR-4. Lý do: nó không có
  `origin_observation_id` (CHECK cấm khi không có cột) nên WSR-6 không cho reject nếu đã `confirmed`; để `detected` thì Quản lý
  còn xác nhận / từ chối được bằng `PATCH /faults/{id}`. Sự cố bóng của cột thành viên theo WSR-4 như mọi sweep.
  **Lựa chọn khi rebase, chờ Mỹ duyệt.**
- Migration dựng lại thành `20261206001434_AddSegmentOutageClustering` (bản `20261110091547` cũ hơn các migration đã vào `dev`
  và chưa từng được push). Giữ nguyên nội dung: bốn CHECK của setting, CHECK thành phần `artifact_version`,
  `fault_cluster.min_members`, seed `segment_outage_min_poles = 3`, `Down()` tự từ chối khi đã có dữ liệu gom cụm.

### ASSET-SEG-1 — tạo / sửa tuyến kèm tập cột (09/11/2026)

| Trường | Nội dung |
|---|---|
| **Decision** | Mở rộng `POST /api/v1/assets/segments` và `PUT /api/v1/assets/segments/{id}` bằng `pole_ids?: string[]`. Giữ mọi field hiện hành, response 201 + Location / 204. Tuyến và mọi cột đổi trong một transaction, một `SaveChangesAsync`. |
| **Decision maker** | **Mỹ (Dylan), chốt 09/11/2026 · SELF-SIGNED** — nền tạm tới FW kế tiếp; chưa hợp nhất Contract/spec. |
| **Date** | 09/11/2026 |
| **Scope** | WP2 / WP5; không schema, migration hay thứ tự lưu. Chỉ Quản lý (`ManageAssets`), query filter và write guard giữ nguyên. |

- `pole_ids` là **TẬP KHÔNG THỨ TỰ**, tối đa 2000 ID duy nhất (so ordinal), dạng `^POLE-[0-9]{4,}$`.
  Thứ tự gửi lên **không lưu và không được dùng**; FE lấy `position` từ `GET /work-orders/{id}/poles` hoặc tính theo hình học.
- PUT: **vắng = giữ nguyên**; `[]` = bỏ mọi cột đang thuộc tuyến mà người gọi **thấy được**;
  mảng có phần tử = thay thế tập cột thấy được. Cột ngoài scope đang thuộc tuyến **vẫn giữ nguyên**.
  POST: vắng / `[]` = tạo tuyến không cột. Cả hai: `null` = **400 `VALIDATION_FAILED`**, `details.field = "pole_ids"`.
  Không phải mảng, phần tử không phải chuỗi / rỗng / sai định dạng, trùng hoặc hơn 2000 phần tử cũng cùng lỗi 400;
  kiểm trước mọi tra cứu (400 thắng 404/409).
- Cột thiếu / ngoài phạm vi → **404 `ASSET_NOT_FOUND`**, message và `details.pole_id` nêu ID đầu tiên thiếu trong mảng.
  **Chỗ lệch trong ticket:** chữ `NOT_FOUND` được đọc theo Contract §0 / bảng lỗi và `RequireAsync` hiện hành:
  tài sản dùng `ASSET_NOT_FOUND`; `NOT_FOUND` dành cho route không tồn tại. Không đổi mã đã publish.
- Cột đã thuộc tuyến khác → **409 `ASSET_IN_USE`**, `details = {pole_id, segment_id}` (tuyến hiện tại);
  không tự chuyển cột từ tuyến khác. Chưa tuyến / đã thuộc chính tuyến này thì được.
- Chỉ với cột **gán mới**: khác xã và tuyến không phải `inter_commune` → **409 `CROSS_COMMUNE_REFERENCE`**,
  `details = {pole_commune_id, segment_commune_id}`. Phải thấy được cả hai xã trước khi xét luật này;
  ngoài scope luôn 404. Cột đã thuộc tuyến và còn trong tập giữ nguyên, kể cả PUT đổi `road_class`.
- Lỗi bất kỳ → không tạo / đổi tuyến, không đổi cột nào. Cột giữ nguyên không được đóng dấu `updated_at` / `updated_by` mới.
  Đua gán một cột tự do vào hai tuyến: một thành công, một 409 `ASSET_IN_USE` (khóa hàng trước khi ghi).
- **FE cần làm:** gửi đầy đủ tập mong muốn khi sửa membership, bỏ field khi chỉ sửa thông tin tuyến;
  gửi `[]` có chủ ý để bỏ hết, không gửi `null`, không dùng thứ tự mảng làm thứ tự dọc tuyến;
  xử lý 400 / 404 / 409 trên đây. Chưa gửi thông báo WP5 trong phiên implement này.
- **Hai đường ghi `segment_id`:** đường segment mới áp luật trên; `POST/PUT /assets/poles` vẫn giữ hành vi cũ
  (cho gán tuyến nhìn thấy được, chưa kiểm `road_class` khác xã và chưa dùng khóa tập cột này). Không mở rộng phạm vi ticket.


### ASSET-SEG-2 — đổi hình học tuyến không được bỏ rơi cột (10/11/2026)

| Trường | Nội dung |
|---|---|
| **Decision** | `PUT /api/v1/assets/segments/{id}` gửi `geom_wkt` **khác** hình học đang lưu mà để một cột của tuyến cách đường mới quá hành lang khảo sát (`SurveyProcessing:RouteCorridorM`, 25 m) → **409 `POLE_OFF_SEGMENT`**, không ghi gì. |
| **Decision maker** | **Mỹ (Dylan), chốt 10/11/2026 · SELF-SIGNED** — nền tạm tới FW kế tiếp; chưa hợp nhất Contract. |
| **Date** | 10/11/2026 |
| **Scope** | WP2 / WP5; không schema, không migration, không mã lỗi mới (dùng lại mã của PL-3 với `details` khác). |

- **Vì sao:** form sửa tuyến của WP5 dựng lại LINESTRING từ các cột **nó thấy**. Tuyến `inter_commune` giữ cả cột của xã
  người gọi không thấy (ASSET-SEG-1); đường mới bỏ qua chúng thì khảo sát sau **âm thầm** không còn thấy các cột đó.
- Đo trên tập cột **sau** thao tác: cột chính PUT này tháo ra không tính, cột nó gán vào có tính. Tính **cả cột ngoài phạm vi** người gọi.
- `details = {segment_id, pole_ids[], pole_count, corridor_m}`. `pole_ids` chỉ gồm cột người gọi **thấy được**, tối đa 100,
  theo `created_at, length(pole_id), pole_id`; `pole_count` là tổng kể cả cột ẩn. `pole_count > pole_ids.length` nghĩa là
  còn cột của xã khác — ID của chúng không bao giờ lộ.
- **Hình học không đổi thì KHÔNG đo** (so toạ độ chính xác): đổi tên / cấp đường / tập cột với đúng `geom_wkt` cũ không bị dữ liệu
  lệch sẵn có chặn. Hệ quả có chủ ý: gán một cột ở xa vào tuyến mà giữ nguyên đường vẫn qua — như `POST /assets/segments` và
  `POST/PUT /assets/poles` (chưa đo hành lang ở ba đường đó; không mở rộng phạm vi ở đây).
- **FE cần làm:** chỉ sửa thông tin tuyến thì gửi lại **nguyên** `geom_wkt` đọc từ `GET /assets/segments/{id}`; gặp 409 này thì
  hiện các cột trong `pole_ids`, và khi `pole_count` lớn hơn thì báo có cột của xã khác trên tuyến (cần người thấy cả hai xã sửa).
  **Chưa báo WP5.**
- **Giới hạn đã biết:** dời cột (`PUT /assets/poles/{id}/location`) và đổi đường của chính tuyến đó chạy đồng thời thì mỗi bên đo
  theo trạng thái cũ của bên kia; chưa có khoá chung cho cặp này.

### ACCT-4 — đăng nhập Google vào tài khoản có sẵn (08/11/2026)

| Trường | Nội dung |
|---|---|
| **Decision** | `POST /api/v1/auth/google` (mobile) và `/api/v1/auth/web/google` (web) nhận `{ "id_token": "<Google JWT>" }`, bắt buộc, tối đa 8192 ký tự. Google chứng minh danh tính, không đăng ký tài khoản. |
| **Decision maker** | **Mỹ (Dylan), chốt 08/11/2026 · SELF-SIGNED** — nền tạm tới FW kế tiếp, chưa hợp nhất Contract/spec. |
| **Date** | 08/11/2026 |
| **Scope** | Identity, WP5/WP6 đăng nhập bằng Google; không migration/schema, vai trò/capability hay CORS mới. Google.Apis.Auth 1.78.0 xác minh chữ ký, issuer, audience, expiry. Không client secret, redirect hoặc authorization code. |

- Chỉ `email_verified = true`; email khớp tài khoản do Quản trị tạo, không phân biệt hoa thường qua cùng lookup ACCT-3. Không tạo tài khoản, đổi email hoặc tên theo Google. Không dùng username để khớp Google.
- Token sai, email chưa xác minh/không khớp, tài khoản đang mời (`password_hash IS NULL`) → `401 INVALID_CREDENTIALS`, thông điệp **Incorrect username or password.** như login mật khẩu. Tài khoản đã đặt mật khẩu nhưng khoá → `403 ACCOUNT_LOCKED` vì danh tính đã được chứng minh.
- Mobile trả `AuthTokenResponse` gồm refresh token. Web trả `WebAuthTokenResponse`, refresh chỉ trong cookie Secure/HttpOnly/SameSite=Lax. Body chỉ có `id_token`: phiên `web_session` như login không gửi `remember_me`. Dùng chung mở refresh chain; thành công mới thu hồi cookie web cũ trong cùng transaction. Login mật khẩu/refresh/logout giữ hành vi cũ.
- Từng action anonymous; cùng policy rate limit Login; giữ ClientSurface mobile/web và RequireAllowedOrigin ở web. Mã phản hồi 200/400/401/403/429.
- `Google:ClientIds` nhận nhiều audience (web/Android). `GOOGLE_CLIENT_IDS` CSV ánh xạ thành các phần tử `Google__ClientIds__N`; trim và bỏ rỗng. CSV có mặt được ưu tiên, kể cả rỗng. Danh sách rỗng tắt tính năng: 401, không gọi verifier; khởi động log Information một dòng. Không bắt buộc Client ID ở dev/CI.
- Log thành công chỉ UserId và `method=google`; thất bại chỉ lý do chung. Không log token, email hoặc Google subject.
- **Giới hạn v1:** (1) khớp email, chưa liên kết Google `sub` với tài khoản (cần bảng liên kết/migration ở ticket sau); (2) không kiểm nonce, ID token lộ có thể dùng lại tới `exp` (~1 giờ), cần FE và ticket sau; (3) chưa tắt quyền Google theo từng tài khoản.

### ACCT-5 — avatar tài khoản (09/11/2026)

- **19/11/2026 — Mỹ quyết (AVATAR-PNG):** avatar nhận JPEG hoặc PNG theo magic bytes, lưu thành JPEG; PNG trong suốt ghép nền trắng. Các luồng ảnh khác giữ JPEG-only.

**Mỹ chốt 09/11/2026 · SELF-SIGNED**, nền tạm tới FW kế tiếp; chưa hợp nhất Contract.

- `POST /api/v1/auth/me/avatar`: multipart field **`file`**, 200 `{avatar_url}`; thiếu file → 400 `VALIDATION_FAILED`, `details.field=file`.
  **JPEG-only theo magic bytes**; PNG/WebP/file không giải mã được → 415 `UNSUPPORTED_IMAGE_FORMAT`. FE tự chuyển PNG/WebP sang JPEG
  bằng canvas trước gửi. Giới hạn **1 MiB (1 048 576 byte)** đọc vào, **16 000 000 pixel**, sanitize xoay orientation, bỏ EXIF/GPS/XMP/IPTC/ICC,
  cạnh dài **≤512 px**. Quá byte → 413 `VALIDATION_FAILED`, quá pixel → 400 `VALIDATION_FAILED` (mã sanitizer hiện có).
- `GET /api/v1/auth/me/avatar`: thumbnail JPEG, 404 **`AVATAR_NOT_FOUND`** nếu chưa có; `Cache-Control: private, max-age=86400`,
  `X-Content-Type-Options: nosniff`, ETag theo `avatar_updated_at`, `If-None-Match` khớp →304.
- `DELETE /api/v1/auth/me/avatar`: 204 idempotent, chỉ gỡ năm cột avatar. **Chưa xoá byte**: object còn tới lần upload kế tiếp;
  xoá thật cần ticket riêng có chữ ký (`DeleteAsync` + audit).
- Ba route self-service dùng capability **`ManageOwnProfile`**, cả bốn vai trò. `GET /api/v1/admin/users/{id}/avatar` có cùng hành vi đọc
  nhưng **`ManageUsers`**, chỉ system_admin; id không tồn tại và chưa có avatar đều 404 `AVATAR_NOT_FOUND`. **Không có endpoint cho manager**
  xem avatar kỹ sư; nếu cần phải có ticket riêng.
- Thêm cuối `/auth/me` và `UserAccountItem` field **`avatar_url: string | null`**. Dạng `/api/v1/auth/me/avatar?v=<Unix mili-giây UTC>` hoặc
  `/api/v1/admin/users/{id}/avatar?v=<Unix mili-giây UTC>`. URL **tương đối, đòi Bearer**: FE phải **fetch → blob URL** (và revoke blob khi bỏ),
  `<img src>` trần sẽ 401. `?v=` để đổi cache key, server bỏ qua giá trị. ETag dùng độ chính xác µs, không lấy `v` làm quyền đọc.
  `v` tính bằng mili-giây nên hai upload cách nhau dưới 1 mili-giây mới có thể trùng (thực tế không xảy ra với một người).
- Bucket riêng **`luxmap-avatar`**, hai key `original/{user_id}.jpg`, `thumb/{user_id}.jpg` ghi đè; original đã sanitize, phục vụ thumbnail.
  Ghi object trước row; lỗi SaveChanges có thể để object mồ côi, lần sau ghi đè. Không khoá/transaction qua sanitize/S3; hai upload cùng người hợp lệ,
  mỗi SaveChanges ghi trọn bộ năm cột, row cuối thắng. Năm cột nullable trên `app_user` và CHECK all-or-none/byte ≥0;
  migration `AddAccountAvatars` (chỉ thêm cột nullable nên không mất dữ liệu cũ) đồng thời mở `ck_storage_reconciliation_bucket` thêm `'avatar'`; `Down()` xoá các dòng báo cáo đối chiếu của bucket đó trước khi trả CHECK cũ.
- WP5/WP6: thêm upload field `file`, chuyển JPEG, fetch ảnh có token, thay URL theo response, hiển thị trạng thái null sau DELETE;
  giải thích gỡ avatar hiện chưa xoá byte khỏi kho.

### ACCT-6 — người dùng tự sửa hồ sơ (11/11/2026)

**SELF-SIGNED** (Mỹ yêu cầu 11/11/2026: API sửa hồ sơ và upload avatar bởi chính người đăng nhập; upload avatar đã có từ ACCT-5), nền tạm tới FW kế tiếp; chưa hợp nhất Contract.

- `PATCH /api/v1/auth/me`, body `{ "full_name": string }`, capability **`ManageOwnProfile`** (cả bốn vai trò). 200 trả **cùng thân với `GET /auth/me`**
  (FE thay nguyên object). 400 `VALIDATION_FAILED` với `details.field = "full_name"` khi thiếu / null / rỗng / chỉ khoảng trắng / dưới 2 ký tự sau khi trim
  hoặc quá 256 ký tự; 401 khi token không còn trỏ tới tài khoản; 403 `ROLE_FORBIDDEN`.
- **Chỉ `full_name` sửa được.** `email`, `username`, `role`, `commune_ids` gửi lên bị **bỏ qua**, không báo lỗi (request không có các trường đó). Email ở lại với Quản trị:
  nó là nơi gửi link đặt lại mật khẩu và là khoá khớp đăng nhập Google, nên một token bị lộ cộng với tự đổi email là chiếm được tài khoản;
  tự đổi email cần xác minh qua mail, là ticket riêng. Quy tắc tên Việt của `POST /admin/users` (để sinh username) **không** áp ở đây: username không bao giờ đổi (D-11).
- `full_name` không nằm trong access token nên đổi tên có hiệu lực ngay ở `/auth/me`, không phải chờ cấp lại token. Không thu hồi phiên.
- Avatar giữ nguyên ACCT-5 (`POST/GET/DELETE /auth/me/avatar`); đổi tên không đụng năm cột avatar. Không migration.
- WP5/WP6: màn sửa hồ sơ gọi `PATCH /auth/me` cho tên và `POST /auth/me/avatar` cho ảnh; email hiện chỉ đọc.

### ACCT-3 — đăng nhập bằng username hoặc email (08/11/2026)

| Trường | Nội dung |
|---|---|
| **Decision** | `POST /auth/login` và `POST /auth/web/login` giữ body field `username`, nhận username **hoặc** email. `Trim()`, so không phân biệt hoa thường; tra username trước, chỉ khi không thấy mới tra email. Username cũ có thể chứa `@` và trùng email người khác; mật khẩu sai của username không được thử tiếp email. |
| **Decision maker** | **Mỹ (Dylan), chốt 08/11/2026 · SELF-SIGNED** — nền tạm tới FW kế tiếp, chưa hợp nhất Contract. |
| **Date** | 08/11/2026 |
| **Scope** | Hai endpoint login, `AuthService`, mô tả và test; không đổi schema/index, DTO JSON, mã/thông điệp lỗi, rate limit hoặc vòng đời token. WP5/WP6 đổi nhãn ô nhập thành **Username hoặc email**, tiếp tục gửi field `username`. |

- Không thể có hai tài khoản trùng email chỉ khác hoa thường: `ix_app_user_email_lower` là UNIQUE trên `lower(email)` (migration `AddCaseInsensitiveIdentityIndexes`), nên tra email luôn ra tối đa một hàng và không cần nhánh xử lý mơ hồ. Không migration, không thêm index.
- PATCH đổi email có hiệu lực ngay cho lần đăng nhập kế tiếp: email cũ ngừng dùng, email mới dùng được (quy tắc ưu tiên username vẫn áp dụng). Không sửa PATCH và không thu hồi phiên vì thay đổi này.
- Tài khoản đang mời chưa có mật khẩu vẫn `401 INVALID_CREDENTIALS`; tài khoản khoá chỉ trả `403 ACCOUNT_LOCKED` sau khi mật khẩu đúng. Một refresh chain mới mỗi lần login như hiện tại.



### ACCT-2 — server sinh username khi tạo tài khoản (08/11/2026)

| Trường | Nội dung |
|---|---|
| **Decision** | `POST /api/v1/admin/users` sinh username từ `full_name`: NFD, bỏ dấu kết hợp, đ/Đ → d, chữ thường; tách khoảng trắng/gạch ngang; từ cuối + chữ đầu các từ trước theo thứ tự + hậu tố số. Ví dụ Nguyễn Hữu Mỹ → `mynh1`, Đỗ Văn Đức → `ducdv1`, Trần Thị Bích Ngọc → `ngocttb1`, Lê Văn-Tám → `tamlv1`. Hậu tố = max đang có khớp chính xác `^<gốc>[1-9][0-9]*$` không phân biệt hoa thường + 1, chưa có → 1 (không đếm hàng). |
| **Decision maker** | Mỹ, chốt 08/11/2026 — **SELF-SIGNED**, nền tạm tới FW kế tiếp. |
| **Date** | 08/11/2026 |
| **Scope** | Identity, WP5 form tạo tài khoản; chưa hợp nhất Contract/spec. Không migration, không đổi username cũ/seed hoặc PATCH (D-11). |

Chỉ áp quy tắc tên Việt: sau chuẩn hoá chỉ nhận a–z, khoảng trắng, gạch ngang; ký tự khác hoặc gốc rỗng → 400 `VALIDATION_FAILED`, `details.field = full_name`. Tên Latin nước ngoài đi cùng quy tắc, không nhận diện riêng.
Field `username` có mặt, kể cả `null`/rỗng → 400 `SERVER_OWNED_FIELD`. FE **bỏ ô nhập username**, hiển thị `user.username` từ response. Đây là thay đổi request có breaking; WP5 cần cập nhật, **chưa báo**.
Mail giữ link một lần (72 giờ), username sinh được ghi trong mail; không sinh/gửi mật khẩu. Lỗi gửi mail vẫn trả tài khoản đã tạo + `invitation_sent: false`.

### ACCT-1 — mỗi tài khoản thuộc đúng một xã (29/10/2026)

| Trường | Nội dung |
|---|---|
| **Decision** | `superior`, `manager`, `field_engineer`: mỗi tài khoản đúng một xã. `system_admin`: không có dòng gán xã, `HasSystemWideScope`, claim `["*"]`. Thay D-R3 nhiều xã; muốn giám sát nhiều xã dùng nhiều tài khoản. |
| **Decision maker** | Mỹ, chốt 29/10/2026; D-1…D-6 đã chốt theo ủy quyền. |
| **Date** | 29/10/2026 |
| **Scope** | Contract v1.22 §2, §4.9, §7; Identity, migration `AccountsSingleCommune`; không đổi capability hoặc logic scope của module khác. |

- **D-1:** Giữ bảng `app_user_commune`, thêm UNIQUE `user_id` tên `ux_app_user_commune_user_id` trong EF model và migration.
- **D-2:** Giữ `commune_ids[]` trên request, response, JWT. Vai trò thường phải gửi đúng một phần tử (không gộp trùng trước khi kiểm); admin không gửi mảng, kể cả `[]`.
- **D-3:** PATCH thay xã duy nhất; không gửi thì giữ xã khi đổi giữa vai trò thường; lên admin bỏ xã; rời admin bắt buộc gửi xã.
- **D-4:** Migration giữ xã có `assigned_at` sớm nhất, hòa thì `commune_id COLLATE "C"` (ordinal) nhỏ nhất; `RAISE NOTICE` từng cặp bị xóa trước khi tạo UNIQUE. `Down()` chỉ bỏ index, không phục hồi dòng đã xóa; bắt buộc sao lưu trước deploy.
- **D-5:** Giữ danh sách scope, guard/filter, `Notifier`, `SurveyProcessor`, `WorkOrder*` như cũ.
- **D-6:** Kiểm thử tài khoản/DB/migration; giữ rõ các kịch bản nhiều xã không còn tới được để Mỹ quyết, không xóa âm thầm.

**Hệ quả (không tự sửa tính năng):**

- Tuyến liên xã (ERD Q7, S-Q7, SC-5): phiếu của Quản lý xã A không chứa được tuyến/cột xã B ngoài scope; không xử lý và báo rõ trong độ phủ. Dữ liệu Nguyễn Xiển & Phước Thiện 28/09 qua Long Phước và Long Bình chỉ phủ phần xã của người giao. Điều kiện SC-5 giữ nguyên; run cũ nhiều xã có thể không còn mở được bởi tài khoản thường.
- **Giới hạn hiện thực cần Mỹ biết:** `SurveyProcessor.Claim` gom xã của mọi cột cùng nguồn trên tuyến rồi `ValidateAssignee` đòi người được giao có đủ mọi xã. Vì vậy tuyến có cột cùng nguồn xã B hiện làm **cả job thất bại `JOB_SCOPE_INVALID`**, chưa có cơ chế xử lý riêng phần xã A và ghi phần B vào độ phủ. ACCT-1 không sửa processor theo D-5; cần ticket riêng nếu muốn xử lý từng phần.
- Cấp giám sát chỉ xem thống kê/bảo hành một xã mỗi tài khoản.
- `POST /faults` không có cột (R-6): nhánh nhiều xã phải chỉ định `commune_id` không còn xảy ra với người thường; giữ logic phòng vệ/claim cũ.
- Thông báo và giao việc theo xã giữ nguyên thuật toán, chỉ ít người nhận hơn.
- Token đã cấp giữ snapshot cũ đến lần cấp lại (tối đa 60 phút), không tự thu hồi phiên.

**Đối chiếu ticket:** ticket ghi `VALIDATION_ERROR`; Contract và `ErrorCodes.ValidationFailed` đã publish là `VALIDATION_FAILED`. Giữ mã Contract, lỗi số phần tử chỉ `details.field = "commune_ids"` (cộng correlation id theo middleware).

### FPS-1 — trạng thái mạch (ASSET-PHOTOS chỉ Phase 2-B)

| | |
|---|---|
| **Decision** | Thêm `control` và `power_state` trên item/detail `/assets/feeders`; thêm `feeders[]` trên `/map/cabinets`, giữ `feeder_ids[]` cùng tập và thứ tự. Phiên bản này tính `power_state` là `unknown`. Xem IOT-BRIDGE-FEEDER để biết cách đọc trạng thái cấp điện của feeder gán nguồn IoT Bridge. Contract v1.21, 141 operation; phần A ảnh tài sản chưa hiện thực. |
| **Decision maker** | **Mỹ (Dylan), ủy quyền Claude chốt 28/10** · `SELF-SIGNED`, nền tạm tới FW kế tiếp; WP5/WP6/BE2 chưa xác nhận |
| **Date** | 28/10/2026 |
| **Scope** | Assets-owned port, một truy vấn control theo lô cho page, giữ count + page; Telemetry hiện thực với filter xã của control/node. Map LEFT JOIN giữ mọi feeder. Enum FeederControlMode dời về Shared giữ wire on/off/auto, không tham chiếu Assets → Telemetry. Không đổi ingest, capability, settings, sync, map poles/segments. |

WP5 phải hiển thị **“Chưa có dữ liệu điện”**, cấm `== 'on' ? 'Có điện' : 'Mất điện'`.
`control_mode` là chế độ thiết bị báo lại, luôn đọc cùng `mode_reported_at`; node offline vẫn giữ lịch sử.
Chưa nối relay → control null; chưa báo → mode/time null. **Có dòng tải ≠ có điện áp**; chưa chốt nghĩa đo điện.
Client sinh từ spec coi `control` / `mode_reported_at` nullable (SPEC-NULLABLE, `$ref` trần).

Bốn câu hỏi firmware/BE2 còn mở (D-09, qua Mỹ, chưa gửi):
1. Sensor dòng/áp từng relay ở trước/sau relay, RMS AC hay tức thời, đơn vị/độ phân giải/nhiễu/sàn đo, hay chỉ tổng node?
2. Tải 0A nhưng có áp: FE cần dòng tải, relay đóng hay điện áp? Ngưỡng, biên bằng ngưỡng và hysteresis theo đo testbed nào?
3. Payload node/relay/reading_time UTC/firmware/schema_version/data_source, chu kỳ từng relay so heartbeat, replay/SNTP/lỗi/thiếu/out-of-order?
4. Sau tháo/nối relay, mapping epoch/snapshot/thời điểm đo/nhận nào ngăn số đo feeder cũ áp sang feeder mới?

Chỉ thêm trường đọc, client cũ không đổi. Rollback code/spec/docs bỏ các trường thêm; không đổi schema/dữ liệu.
Đồng bộ heading Contract và info.version v1.19 bị sót ở #190 dù changelog đã có v1.20.

### Gom sự cố theo đoạn đường — đề xuất đổi Phiếu v1.3 (01/11/2026)

| | |
|---|---|
| **Decision** | Sự cố gom theo **đoạn đường**; giữ cảnh báo dòng điện cấp feeder cho nguyên nhân chung. Thay chữ "group faults along the same power feeder" của Phiếu v1.3, thay SF-12. Chưa đổi Contract, chưa đổi code |
| **Decision maker** | Mỹ |
| **Date** | 01/11/2026 |
| **Scope** | BM01 mục 1.1 và G-06; cần ghi BM03, chờ giảng viên phản biện chốt ở Review 2 |

### JSON-ENUM — enum trong body JSON chỉ nhận chuỗi (04/10/2026)

| | |
|---|---|
| **Decision** | Sửa converter toàn cục về đúng Contract §0/§3.1: từ chối enum dạng số JSON (`2`, `999`) và chuỗi chữ số (`"2"`, `"999"`), gồm enum nullable. Trước converter nhận các giá trị này, có thể đổi nghĩa hoặc gây 500 ở CHECK DB; nay body bind enum sai trả **400 `VALIDATION_FAILED`** qua cơ chế lỗi hiện có. Chuỗi enum hợp lệ vẫn serialize snake_case; tên enum và hình dạng response giữ nguyên. |
| **Decision maker** | **Mỹ**, duyệt sửa toàn cục trong `.ai/tasks/JSON-ENUM.md` |
| **Date** | 04/10/2026 |
| **Scope** | `LuxMapJsonOptions`, cả MVC/HTTP JSON và các lượt deserialize thủ công dùng options chung. Query string và kiểm tra cục bộ giữ nguyên. Client gửi số phải chuyển sang tên enum trong Contract; không cần migration. |

Đây là thay đổi quan sát được với client gửi sai Contract. `audit_event.before_state/after_state` hiện được ghi bằng
options chung (enum có tên ra chuỗi); rà mã không thấy đường đọc lại audit thành enum. Chưa kiểm dữ liệu đã lưu trên DB
theo giới hạn ticket. HTTP regression trên `POST /work-orders` chỉ biên dịch ở lượt thực thi; Claude chạy tích hợp sau.
Rollback code: trả converter về cấu hình trước, nhưng sẽ mở lại việc nhận enum số; không có đổi schema/package.

### BE-REVIEW-02 — 18/09/2026

| | |
|---|---|
| **Decision** | Duyệt **toàn bộ phương án đề xuất** ở mục 5 của `docs/review/BE-REVIEW-02.md` (D-1 … D-14, O-4 … O-13, Q-1 … Q-9) và cho chạy Phase 2 |
| **Decision maker** | **Dylan** — trực tiếp, **không** `SELF-SIGNED` |
| **Date** | 18/09/2026 |
| **Scope** | Contract v1.4 (file `api-contract-v1.1.md`), `docs/openapi/luxmap-v1.4.json` (đổi tên theo version, nay là `luxmap-v1.5.json`), log này, `CLAUDE.md`, code trên nhánh `docs/BE-REVIEW-02` |

Các quyết định con, để tra nhanh (chi tiết và lý do ở BE-REVIEW-02 mục 5):

| Mã | Chốt |
|---|---|
| D-1 | Bản hợp nhất là **v1.4**, giữ tên file `api-contract-v1.1.md` |
| D-2 | Archive log cũ sang `docs/archive/contract-drift-v1.md`; log này mở mới |
| D-3 | Xác nhận bốn quyết định `SELF-SIGNED`: A (`pole_id` filter + khuôn ID), C (`work_order_id` null), D (`LPAD` → hàm), 43 (`DELETE` / `PUT feeder` / `ASSET_IN_USE`) |
| D-4 | 403 sai vai trò → **`ROLE_FORBIDDEN`**; `COMMUNE_FORBIDDEN` chỉ cho địa bàn |
| D-5 | Mạch khác xã với cột → **409 `CROSS_COMMUNE_REFERENCE`** (trước là 403) |
| D-6 | Seeder BE-39 được INSERT ID hiển thị tường minh + `setval` — ngoại lệ hệ thống, vì sequence DB dev đã ở 396 625 và FE hardcode `POLE-0047` |
| D-7 | `feeder_id` cho mock: file gán riêng `mocks/mock-pole-feeders.csv` nạp sau (chưa có dữ liệu — O-6 của Contract) |
| D-8 | Tên tuyến BE ≠ FE: **chưa quyết** (O-1 của Contract) |
| D-9 | Mock đổi ID theo §0.2: `NODE-0nn`, `SWP-001..030`, `FRM-088213`, `USR-004`, bỏ `supplier` — **đã làm**, WP5/WP6 phải kéo lại |
| D-10 | FK ghép `(feeder_id, commune_id)`: ticket riêng trước BE-13 (O-7 của Contract) |
| D-11 | Một bóng đang dùng/cột — `ux_fixture_pole_id_active` UNIQUE, 409 `POLE_HAS_ACTIVE_FIXTURE` |
| D-12 | `from`/`to` không `Z` đọc là UTC |
| D-13 | `data_source` trên 8 entity; `GET /poles`, `GET /segments` mặc định loại `calibration_rig` |
| D-14 | Enum `user_role` vào Contract; EXACT-ROLE; ghi `/assets/*` = Quản trị |
| O-4 cũ | Nhóm `/assets/…` vào Contract (mục 5.3), GET tạm trả ID tới BE-12b |
| O-7 cũ | Fault MỞ = `detected \| confirmed \| in_progress` |
| O-8, O-11, O-13 cũ | Chốt `wo_status`, `processing_status`/thumbnail, hình dạng sync **ở FW kế tiếp** (O-3, O-4, O-5 của Contract) |
| O-10 cũ | `commune_id` tuỳ chọn trong `POST /faults` khi `pole_id` null |
| O-12 cũ | Năm drift BE-42 (17–21) gộp vào 5.7 |
| Q-1..Q-9 | Draft OpenAPI ở `docs/openapi/`; DB dev cặn test → vá tạm N-5, BE-36 là gốc; import bóng theo D-11; CHECK `removed_date >= install_date` + ngừng dùng một lần; `Location` 201 chấp nhận tới BE-12b; `servers` localhost; giữ script sinh spec hợp nhất trong repo; CHECK `status_confidence` làm ngay |

**Việc còn nợ người khác sau quyết định này:**

- **WP5/WP6:** kéo lại `mocks/` (D-9); đọc mục 1.4 (mã lỗi mới) và mục 2 (`ROLE_FORBIDDEN`, `user_role`)
  của Contract v1.4; regex ID dùng `[0-9]{n,}`.
- **Thịnh/Ngọc:** O-1 (tên tuyến), review PR chạm `api-contract-v1.1.md` và `luxmap-v1.json` (CODEOWNERS).
- **BE1:** ~~O-7 FK ghép trước BE-13~~ — **xong 21/09/2026**, xem drift 45; BE-36 sớm (M-1);
  rate limit auth (M-5); CI lint spec (M-7).

### Registration v1.2 — vai trò, phân quyền, phạm vi (25/09/2026)

| | |
|---|---|
| **Decision** | Đồng bộ backend với **Phiếu đăng ký FA26SE222 v1.2** (`docs/registration/FA26SE222_v1.2.md`): D-R1 … D-R18 theo bảng dưới. Contract lên **v1.7** |
| **Decision maker** | **Mỹ (Dylan)** · `SELF-SIGNED` — mọi mục chạm bề mặt API phải được xác nhận lại ở FW kế tiếp (FW-00 mục 3), tới lúc đó **nền là tạm** |
| **Date** | 25/09/2026 |
| **Scope** | `api-contract-v1.1.md` (v1.7: §1.4, §1.6, §2, §3.1, §3.3, §4.1, §4.5, §4.7, §5.3–§5.7, §7, §9, §10); `docs/openapi/luxmap-v1.json` + `luxmap-v1.5.json`; migration `RenameUserRolesToRegistrationV12`; `LuxMapPolicies`, `AuthorizationSetup`, 4 controller; seeder; `CLAUDE.md`, `README.md`, `tracking.html`; nhánh `chore/registration-v1.2-roles-docs`. Khảo sát: `.ai/results/registration-v1.2-phase1.md`, thực thi: `…-phase2.md` |

| Mã | Chốt | Chạm API |
|---|---|---|
| **D-R1** | **Citizen không có account, không có role**; `user_role` vẫn 4 giá trị. Báo sự cố qua QR trên cột → **hàng chờ riêng**, Quản lý duyệt rồi mới thành `fault`; **không** thêm giá trị vào `source_channel`. Chưa có endpoint; `AnonymousEndpointTests` giữ 7 endpoint. Quyết định 20/09/2026 *"bỏ actor guest"* (chỉ ghi trong comment `AnonymousEndpointTests`) **bị thay thế một phần**: không có guest đọc dữ liệu, nhưng có Citizen báo sự cố ẩn danh | Không (chưa có endpoint) |
| **D-R2** | Giữ `text` + CHECK sinh từ `HasContractEnum`. Migration: `DROP CONSTRAINT` → 4 `UPDATE` → `ADD CONSTRAINT`; `Down()` đối xứng, không mất dữ liệu | — |
| **D-R3** | Phạm vi Superior = **tập xã** qua `app_user_commune`. Không schema huyện, không đổi guard/filter, không cấp `*` | — |
| **D-R4** | Vai trò cố định, ma trận quyền trong code. Quản trị hệ thống chỉ **gán** vai trò và xã (API: BE-33) | — |
| **D-R5** | **Sửa D-14** (v1.4): "một vai trò chính xác cho mỗi policy" → **"danh sách vai trò chính xác cho mỗi capability"**, vẫn cấm thứ bậc. Lý do: phiếu có vai trò chỉ-đọc (Superior) và việc chia giữa Quản lý / Kỹ sư hiện trường; một-vai-trò chỉ diễn đạt được bằng endpoint trần — đúng cái đã để `POST /lux-readings` mở cho cả Superior. Ma trận ở `LuxMapPolicies.Matrix` (nguồn duy nhất), Contract §2. Không endpoint nghiệp vụ nào dựa vào fallback (ngoại lệ tên riêng: `GET /auth/me`), canh bằng `CapabilityPolicyCoverageTests` | **Có** |
| **D-R6** | Song ánh `management_agency→superior`, `maintenance_engineer→manager`, `field_crew→field_engineer`, `administrator→system_admin`. 14 tài khoản `administrator` cặn test trên DB dev map máy móc → `system_admin` (migration không biết username; dọn ở BE-36). Tài khoản seed đổi `role` + `full_name` tại chỗ; **giữ** username `admin/agency/engineer/crew`, `USR-001..004`, biến `SEED_*_PASSWORD`. Tên hiển thị: Cấp giám sát / Quản lý / Kỹ sư hiện trường / Quản trị hệ thống | **Có — BREAKING** (giá trị claim `role`) |
| **D-R7** | Điều khiển ON/OFF/AUTO: chỉ **Quản lý**; chỉ thiết bị `supports_remote_control = true` (testbed LED tự dựng) — thiết bị ngoài thực địa luôn `false`; mọi lệnh ghi audit; docs viết *"supported lighting devices (testbed demo)"*. PR này chỉ khai capability `ControlLighting`. Chốt trước khảo sát (Mỹ, 25/09/2026) | Không (chưa có endpoint) |
| **D-R8, D-R9** | Mapping Member 1–5 → tên, và timeline 09/2026–03/2027 so với kế hoạch 13 tuần: **Mỹ xử lý riêng, KHÔNG thuộc PR này** — `CLAUDE.md`, `tracking.html`, `tasks-backend.csv` giữ nguyên mốc W0–W21 | — |
| **D-R10** | **Phiếu v1.2 thay FO-01 (24/08/2026) — FO-01 `SUPERSEDED`.** Ngoài thực địa (xã đối tác): quay video đêm đèn thật, đo sáng tương đối bằng điện thoại, kiểm tra bằng mắt ban đêm (ground truth lớp out); **không** lắp thiết bị, **không** thao tác lưới xã. Testbed tự dựng: toàn bộ IoT, demo ON/OFF/AUTO, Controlled Reference Capture Set. AI khởi động bằng ảnh công khai + controlled reference. Nhãn "Nhánh C" bỏ khỏi văn hiện hành; **luật tách `data_source` giữ nguyên**. Dữ liệu thực địa mang `field`; dữ liệu testbed **không bao giờ** mang `field`. Bốn quyết định dựa trên Nhánh C thành follow-up "nền đã đổi, cần xét lại" (xem `tracking.html`) — `external_ref` **ưu tiên cao** | **Có** (§1.6 câu về `field`; O-9 mới) |
| **D-R11** | ✅ **Hiện thực ở BE-33a (05/10/2026)** — email mời thay mật khẩu tạm, xem mục *BE-33a* cuối file. Mô hình cuối: **chỉ Quản trị hệ thống tạo account**, không tự đăng ký. PR này: `LowestRole → field_engineer`, `POST /auth/register` **DEPRECATED** (Contract §4.1, README, `deprecated: true` trong spec) — **breaking đã báo trước**. **BE-33a** (ngay sau): `POST /api/v1/admin/users` (`ManageUsers`), gỡ `/auth/register` + `RegistrationTests`, `AnonymousEndpointTests` 7→6, báo WP6 bỏ màn đăng ký; Phase 1 của nó mở 3 D-item: mật khẩu tạm + đổi ở lần đầu, bắt buộc ≥1 xã cho 3 vai trò có phạm vi, khoá/mở khoá qua `is_locked` | **Có — breaking báo trước** |
| **D-R12** | (1) Ghi tài sản + import → **Quản lý**; (2) Quản trị hệ thống vẫn **đọc** qua `*`; (3) Quản trị hệ thống **không ghi** nghiệp vụ — nạp đầu kỳ qua seeder / `EnterUnscopedSystemWriteBackdoor` như BE-39 | **Có** (13 endpoint ghi đổi người được ghi) |
| **D-R13** | Audit trail **bắt buộc**, không còn "nếu BE-19 cần": một bảng audit **append-only dùng chung** cho quyết định fault, lệnh điều khiển, review survey session — không `FaultHistory` riêng từng loại. Thiết kế ở Phase 1 của BE-19. PR này không tạo bảng | Không (chưa có bảng) |
| **D-R14** | Video (khảo sát + bằng chứng): ngoài phạm vi, **planned**. BE-11 chỉ nhận JPEG tới khi có ticket video. Hướng đề xuất (chốt cùng Thịnh/mobile): upload thẳng MinIO bằng presigned URL, sync khi có mạng; tách frame ở server hay máy chốt ở ticket đó. ⚠️ Presigned **ngược** BE-11 quy tắc 1 — ticket video phải giải quyết chuyện phân quyền đó, không mặc nhiên | Không (planned) |
| **D-R15** | `lux_value` = số đọc cảm biến ánh sáng **điện thoại**, quy trình cố định (cùng máy, app, tư thế); **tương đối**, chỉ so giữa cột và giữa đêm; không tuyên bố lux tuyệt đối, không đánh giá đạt chuẩn. `meter_model` = model điện thoại. Ngưỡng 200 giữ nhưng ghi lại là kiểm tra hợp lệ dữ liệu thô. Giữ tên cột | Diễn đạt (§5.7), không đổi hình dạng |
| **D-R16** | Đóng mục mở "lưu ảnh dài hạn": ảnh, telemetry, fault giữ **tối thiểu qua hết bảo hành**; hết bảo hành **không** xoá / archive. Tài sản hết bảo hành chỉ mang **cảnh báo**, tính từ ngày hết hạn so với hôm nay, **không lưu cột trạng thái**; hiện trên bản đồ, danh sách tài sản, fault / work order. Hiện thực: BE-31 / BE-35. Schema hiện có: `fixture.install_date` (NOT NULL), `fixture.warranty_expiry` (NULL được), `fixture.removed_date` — **trên `fixture`, không trên `pole`** | Có (§7, §3.3; chưa có trường) |
| **D-R17** | Contract **v1.7**, BREAKING. Giữ tên file spec `luxmap-v1.5.json`; spec sinh lại từ code, không sửa tay. Người ký: Mỹ, `SELF-SIGNED` (CODEOWNERS đã bỏ từ 14/09) | — |
| **D-R18** | Tài liệu lịch sử giữ nguyên + banner (`backend-report.md`, `docs/review/*`, `docs/archive/*`, log này, mục đã xong trong tracking). Khối v1.6 trong `CLAUDE.md` giữ. Chỉ xoá chỗ sót viết ở thì hiện tại (`docs/templates/README.md` hai dòng solar, `CLAUDE.md` `POLE-0047` là cột solar). Không đụng bản sao untracked `.ai/context/tracking.html` | — |

⚠️ **Đính chính khảo sát:** Phase 1 ghi "15 chỗ gắn `Administrator`". Đếm lại lúc hiện thực: **13 attribute**
(12 trong `AssetsController` + 1 cấp class `AssetImportController`); dòng thứ 14 của grep là XML doc.
Ma trận §2 dùng con số 13.

**Việc còn nợ người khác sau quyết định này:**

- **WP5:** đổi giá trị `role` (bốn giá trị mới); màn quản lý tài sản nay là của **Quản lý**, Quản trị hệ
  thống bị `403 ROLE_FORBIDDEN`; đọc `x-luxmap-roles` trong spec để ẩn nút.
- **WP6:** đổi giá trị `role`; **bỏ màn đăng ký** (`/auth/register` deprecated); `POST /lux-readings` chỉ
  Kỹ sư hiện trường.
- **Thịnh/Ngọc:** xác nhận hoặc lật D-R5, D-R6, D-R10, D-R11, D-R12 ở FW kế tiếp.

### Registration v1.3 hiện hành — phiếu cô đọng, đổi nguồn chuẩn (31/10/2026)

| | |
|---|---|
| **Decision** | Nguồn chuẩn cho scope / actor / FR / NFR / deliverable chuyển sang **Phiếu FA26SE222 v1.3** (`docs/registration/FA26SE222_v1.3.md`, từ Google Doc nhóm đang dùng); `FA26SE222_v1.4.md` thành lịch sử. **Chỉ tầng tài liệu** — chưa đổi Contract, OpenAPI, migration, `src/`. D-R20 … D-R28 **giữ nguyên trạng thái** cho tới khi nhóm quyết khác |
| **Decision maker** | Nguồn phiếu: nhóm (nhóm xác nhận phiếu đang dùng). Không có D-item mới |
| **Date** | 31/10/2026 |
| **Scope** | `docs/registration/FA26SE222_v1.3.md` (mới), banner ở `FA26SE222_v1.4.md`, mục này, `CLAUDE.md` (con trỏ nguồn). **Không** đụng Contract, `docs/openapi/*`, migration, `src/` |

**Tên trùng.** Các mục *Registration v1.4* ở trên nói "v1.3 bị bỏ qua có chủ đích" (CV chấm mặt đường theo đoạn). Phiếu v1.3 **hiện hành** này **không** phải bản đó: CV chỉ ON/OFF, mỗi cột một số đọc ánh sáng so với baseline của chính cột, ra Normal / Dim / Out. Phân biệt bằng ngày phiếu và nội dung.

**Khác biệt so với v1.4 cần để mắt (chưa đánh giá tác động từng mục lên code):**

| Chỗ | v1.3 hiện hành | Ghi chú cho backend |
|---|---|---|
| Kênh đo độ sáng | "light sensor", "paired light-sensing module", mỗi cột một "light reading"; **không** nêu BH1750FVI, xe khảo sát, đỉnh lux lúc ngang cột, đồng bộ đồng hồ | Phiếu bớt chi tiết chứ không phủ định v1.4; D-R20 / D-R21 / D-R23 vẫn là cách repo chạy. Hỏi nhóm nếu muốn bỏ hẳn mô hình "đỉnh lux ngang cột" → **đã bỏ: D-R29 (25/11), đo đứng yên dưới đèn**; D-R30 (26/11) đưa lại, **D-R31 (29/11) bỏ lần nữa** |
| Mức quan trọng của đoạn đường | Có (`importance level`), dùng xếp ưu tiên sửa chữa | Đối chiếu cột/field tương ứng ở `road_segments` trước khi coi là đã đủ |
| NFR có số | toạ độ ≤ 5 m; ≥ 95% quan sát gắn đúng cột; ON/OFF F1 ≥ 0,85; Normal/Dim/Out khớp thực địa ≥ 85%; CV số đọc ≤ 10%; phiên ≤ 100 cột có kết quả ≤ 5 phút; offline ≥ 24 giờ không mất bản ghi; ≥ 90% tác vụ usability với ≥ 3 người thử | Đây là chỉ tiêu chấm đồ án, không phải ràng buộc API; ≤ 5 phút / 100 cột và ≥ 24 giờ offline đụng trực tiếp xử lý phiên khảo sát và đồng bộ |
| Manager | "segments with consecutive failed poles"; "supported streetlights" cho ON/OFF/AUTO | Chưa kiểm tra có endpoint/rule cho đoạn có cột hỏng liên tiếp hay chưa |
| Field Engineer | "re-survey rejected segments" | Chưa kiểm tra luồng từ chối phiên → khảo sát lại |
| Citizen, Superior, System Admin | Không đổi so với v1.4 | — |

### Registration v1.4 — CV chỉ ON/OFF, độ sáng đo bằng BH1750 trên xe (27/09/2026)

| | |
|---|---|
| **Decision** | Nguồn chuẩn cho scope / actor / FR / NFR / deliverable chuyển sang **Phiếu FA26SE222 v1.4** (`docs/registration/FA26SE222_v1.4.md`); `FA26SE222_v1.2.md` thành lịch sử. **Chỉ tầng tài liệu** — D-R20 … D-R28 bên dưới: D-R21, D-R24 **chốt hướng (SELF-SIGNED)**, còn lại **đề xuất, CHƯA CHỐT**; chưa đổi Contract, chưa đổi code |
| **Decision maker** | Nguồn phiếu: nhóm (nội dung phiếu). Các D-item: **chưa có người ký** — mục chạm bề mặt API **không** được im lặng thành approve (FW-00 mục 3) → **ESCALATE** ở FW kế tiếp |
| **Date** | 27/09/2026 |
| **Scope** | Tài liệu: `docs/registration/FA26SE222_v1.4.md` (mới), banner ở `FA26SE222_v1.2.md`, mục này, `CLAUDE.md` (con trỏ nguồn + cảnh báo nền đã đổi ở BE-42 / phạm vi), `tracking.html` (bảng follow-up). **Không** đụng `api-contract-v1.1.md`, `docs/openapi/*`, migration, `src/`. Khảo sát tác động: `.ai/results/registration-v1.4-phase1.md` |

**v1.3 bị bỏ qua có chủ đích.** Phiếu v1.3 (đã nộp) chuyển CV sang chấm **mặt đường theo đoạn**
(Insufficient / Adequate / Excessive). Repo chưa từng áp dụng v1.3; v1.4 quay lại **từng bóng**, nên đi
thẳng v1.2 → v1.4. Enum Contract mục 1 **không phải lật** — đó là lý do chính hướng v1.4 rẻ cho backend.

**Điều thay đổi về bản chất (v1.2 → v1.4):**

| | v1.2 | v1.4 |
|---|---|---|
| CV quyết gì | Phát hiện bóng **và chấm** normal / dim / out từ độ sáng ảnh đã chuẩn hoá phơi sáng + khoảng cách | **Chỉ ON/OFF**, và xác nhận đỉnh lux là của chính bóng đó (không phải đèn pha, biển hiệu) |
| Tín hiệu Dim | Độ sáng ảnh so baseline cột | **Đỉnh lux BH1750 lúc xe ngang cột** so baseline cột |
| Đo sáng | Người đứng dưới cột, cảm biến **điện thoại**, từng lần (`LuxReading`, D-R15) | Module **BH1750FVI + vi điều khiển** gắn **đầu xe máy** (xác nhận 03/10/2026), hướng lên, **lấy mẫu liên tục suốt sweep**, đồng bộ đồng hồ với điện thoại đầu phiên |
| Vai trò của lux | **Ground truth** chấm CV (CV-12, RQ1) | **Đầu vào** của phân loại Dim |
| Ground truth `dim` | Lux điện thoại + Controlled Reference Capture Set | **Kiểm tra thực địa** (field verification) — phương pháp chưa định |
| Controlled Reference Capture Set | Deliverable | **Không còn** trong deliverable |

| Mã | Đề xuất | Chạm API | Trạng thái |
|---|---|---|---|
| **D-R19** | Phiếu v1.4 thay v1.2 làm nguồn chuẩn. Vai trò, ma trận capability, Citizen/QR, điều khiển testbed, audit trail (D-R1…D-R18) **giữ nguyên** — v1.4 không đổi actor | Không | ✅ Tầng tài liệu, 27/09 |
| **D-R20** | `fixture_status` **giữ** `normal \| dim \| out \| unknown`. Quy tắc: CV `OFF` → `out`; CV `ON` + `baseline_ratio` < `dim_threshold_ratio` → `dim`; còn lại `normal`; không có quan sát → `unknown`. `lamp_out` / `lamp_dim` vẫn `source_channel = cv` (kênh = sweep khảo sát) — **cần xác nhận**, vì `lamp_dim` nay do CV **và** cảm biến cùng quyết | Có (ngữ nghĩa, không đổi hình dạng) | **Chốt 07/10 (Mỹ): giữ `cv`**, không thêm giá trị enum — kênh là phiên khảo sát, cảm biến lux là một phần của phiên. Không đổi Contract, mock, FE |
| **D-R21** | **Mô hình dữ liệu một phiên khảo sát — hướng (B), chốt 27/09.** App quay riêng (WP6) sinh **bốn file thô, không ai nhập tay**: (1) **video**; (2) **log lux** — module ESP32 + BH1750 gửi **từng mẫu** qua **BLE notify** (`seq`, `module_ms`, `lux`), app gắn `phone_elapsed_ns` lúc nhận; (3) **GPS track** theo thời gian (không phải một toạ độ cho cả file); (4) **cấu hình quay** thực tế. **Cả ba luồng video / GPS / lux dùng CHUNG một đồng hồ** `SystemClock.elapsedRealtimeNanos()` — Camera2 gắn `SENSOR_TIMESTAMP` cùng hệ thời gian khi `SENSOR_INFO_TIMESTAMP_SOURCE = REALTIME` (**phải kiểm trên máy quay thật**); quy đổi UTC **một lần** mỗi phiên, nên **không cần mốc flash**. Jitter BLE ~10–50 ms (≈0,4 m ở 30 km/h) — server khớp tuyến tính `(module_ms, phone_elapsed_ns)` trên cả phiên để khử. **Điện thoại không xử lý gì**: server lưu nguyên byte bốn file, parse log lux thành bảng mẫu theo sweep (không gắn cột), tìm đỉnh, ghép cột bằng GPS track + vị trí cột GIS, lấy ON/OFF của CV, rồi ghi **một dòng cho mỗi cột mỗi sweep** (`peak_at, peak_lux, cv_state, baseline_ratio, classified_as, association_confidence`) vào chuỗi luminance. Khoảng `seq` bị hổng trùng lúc ngang cột → `unknown`, không đoán. `LuxReading` (BE-42) **giữ** cho số đo **thủ công** lúc kiểm tra thực địa — ứng viên ground truth của D-R23. Người quyết: **Mỹ (Dylan)** · `SELF-SIGNED` | **Có** — BE-15 mới, §5.7 diễn đạt lại | **Chốt hướng, SELF-SIGNED** — nền tạm tới FW kế tiếp; **đặc tả BE-15 chưa viết**. ⚠️ Phần lux thay bởi D-R29 (25/11), hiệu lực lại từ D-R30 (26/11), **hết hiệu lực từ D-R31 (29/11)** |
| **D-R22** | `luminance_history` / `luminance_baseline` **giữ hình dạng** (`baseline_ratio`, `classified_as`, `dim_threshold_ratio` 0.80) nhưng **nguồn đổi**: đỉnh lux theo cột, không phải độ sáng ảnh. `out_threshold_ratio` (0.15) **mất vai trò phân loại** vì Out nay do CV quyết — giữ làm kiểm tra nhất quán (CV nói ON mà lux gần 0), hay bỏ? Tên `luminance_*` giữ dù đại lượng là độ rọi (đổi tên = BREAKING không mua được gì) | **Có** — §5.2 detail, BE-33 | **Chốt 07/10 (Mỹ): giữ trường, luôn `null`, ghi Contract "không còn dùng phân loại"** (hướng b) — xem mục *Quyết định khảo sát 07/10/2026* |
| **D-R23** | **Lux không còn là ground truth của `dim`** — nó là đầu vào. Quy tắc BE-42 số 1 trong `CLAUDE.md` (*"ghi lux vào chuỗi luminance là để CV tự chấm chính mình"*) **đảo nghĩa**: ở v1.4 chuỗi luminance **chính là** lux. Cần chốt ground truth mới cho `dim` (kiểm tra thực địa bằng gì, ai làm, trên tập con nào) và cho độ lặp lại của phép đo (nhiều lượt qua cùng cột). `out` vẫn = kiểm tra bằng mắt ban đêm | Không (nghiên cứu) — nhưng đổi tiêu chí CV-12 | **Chốt 07/10 (Mỹ): B (tấm lọc ND) trước, A (lux kế tay) sau** — xem mục *Quyết định khảo sát 07/10/2026* |
| **D-R24** | **Cấu hình quay CỐ ĐỊNH, kiểm ở cấp PHIÊN thay cho kiểm từng JPEG (BE-16).** Camera2 (hoặc CameraX + Camera2Interop): tắt AE, cố định ISO + shutter; lấy nét cố định vô cực; WB cố định; độ phân giải + fps cố định; **tắt EIS / HDR / night mode** (crop, bóp méo, ghép frame). App ghi cấu hình **thực tế** vào file cấu hình phiên; server so với **một profile đã chốt** và **từ chối** phiên lệch, kèm lý do — cùng tinh thần "không nhận, không suy đoán" của BE-16. Con số ISO / shutter chốt sau buổi quay thử. Metadata phiên thêm: làn, chiều đi, tần số lấy mẫu module, phiên bản firmware module (BE-34). Người quyết: **Mỹ (Dylan)** · `SELF-SIGNED` | **Có** — BE-15/16 chưa đặc tả | **Chốt hướng, SELF-SIGNED**; chờ profile từ buổi quay thử |
| **D-R25** | Controlled Reference Capture Set **rời deliverable**. Giá trị `calibration_rig` **giữ trong enum** (xoá giá trị enum là BREAKING, và testbed IoT D-R10 vẫn cần một nhãn không-phải-`field` — Contract O-9). Không seed / không dựng thêm dữ liệu cho nó tới khi có quyết định | Không | Chờ quyết |
| **D-R26** | Trạng thái **đoạn** suy ra từ cột (phiếu 3.2.b: các cột Out/Dim liền nhau). **Tương thích** với CV-15 (`segment_outage`, `has_active_segment_fault`) — không thêm trường | Không | Ghi nhận |
| **D-R27** | Mốc thời gian: `LuxReading` bị đẩy sớm cho **FO-14 đo lux điện thoại W5**. Với BH1750, FO-14 đổi thành đo bằng module trên xe → việc BE thực sự cần sớm là **ingest mẫu theo sweep (D-R21)**, không phải thêm trường cho `POST /lux-readings`. `tasks-backend.csv` giữ nguyên tới khi D-R21 chốt | Không | Chờ quyết cùng D-R21 |
| **D-R28** | **Video là dữ liệu CHÍNH → ticket video (D-R14) thành việc chặn đường.** Dữ kiện (27/09): **mỗi video dưới 1 phút** → 1080p30 ở bitrate điện thoại (~12–20 Mbps) cỡ **~100–150 MB/clip**; một sweep gồm **nhiều clip**. Cỡ này **giữ được BE-11 quy tắc 1** (mọi byte qua API, không presigned) nếu endpoint video **stream thẳng** sang MinIO (S3 multipart), **không** buffer vào RAM, **không** qua `IFormFile` 10 MB; nâng giới hạn body **riêng cho endpoint này** (ví dụ 300 MB). Upload lại cả clip khi lỗi là chấp nhận được; resumable chưa cần. **Đề xuất: (A) proxy qua API** — không phải giải lại phân quyền địa bàn. (B) presigned PUT chỉ xét lại nếu clip dài ra. Hệ quả mô hình: log lux + GPS track là **một luồng liên tục cho cả sweep** (chung đồng hồ), video là **nhiều clip** có `start_elapsed_ns` riêng; cột bị đi ngang **giữa hai clip** → `unknown`, không đoán. Còn chốt: cắt frame ở server hay engine CV, giữ video gốc bao lâu (D-R16) | **Có** — endpoint upload mới | **Đề xuất (A), chờ quyết — chặn BE-15** |

**Việc còn nợ người khác sau mục này:**

- **WP4 (AI):** mô hình đổi đích — phát hiện + phân lớp ON/OFF; CV-12 không còn "chấm CV bằng lux" (D-R23).
- **WP6 (mobile):** **app quay riêng** (D-R21, D-R24): Camera2 khoá cấu hình, GPS track, nhận BLE từng mẫu, mọi luồng dùng
  chung `elapsedRealtimeNanos`; kiểm `SENSOR_INFO_TIMESTAMP_SOURCE` trên máy quay thật. Upload chờ D-R28.
- **IoT (Member 2):** firmware module BH1750 (phiếu 3.2.g) — gói BLE `seq, module_ms, lux`, notify từng mẫu; chốt tần số lấy mẫu với BE.
- **Người ký:** D-R21, D-R24 đã SELF-SIGNED (Dylan, 27/09) → xác nhận ở FW kế tiếp; D-R20, D-R22, D-R28 chạm bề mặt API →
  ESCALATE; D-R23 cần cả WP4.

### Từ v1.5: quyết định đi cùng Contract thì ghi Ở CONTRACT

Changelog Contract (mục 10) nay có cột **Người quyết**. Một thay đổi mà Contract và code cùng vào một
lần thì **không tạo ra chỗ lệch nào**, nên nó không có gì để ghi ở file này; bốn trường FW-00 mục 1
nằm trọn trong dòng changelog cộng phần mô tả.

File này giữ đúng một nghĩa: **nơi code và Contract bất đồng**. Đó cũng là lý do nó cố ý không có
CODEOWNERS, trong khi `api-contract-v1.1.md` và `luxmap-v1.json` thì có.

**Ví dụ đầu tiên đi theo lối này:** `GET /api/v1/auth/me`, Contract v1.5, Dylan, 19/09/2026. Endpoint
mới, hiện thực và đặc tả trong cùng một PR, **không có mục drift**.

---

## Chỗ lệch mới (đăng ký sau 18/09/2026)

| # | Chỗ lệch | Mức | Ai bị ảnh hưởng | Trạng thái |
|---|---|---|---|---|
| 44 | Năm endpoint sửa/xoá tài sản không có trong Contract | Trung bình | WP5 (màn quản trị tài sản) | **Chờ duyệt** — nêu ở FW kế tiếp |
| 45 | Contract mục 9 còn ghi O-7 là việc đang mở; FK ghép đã có trong lược đồ | Thấp | Không ai — thuần nội bộ backend | **Chờ đóng ở v1.6** |
| 46 | Không có endpoint topology nào trong Contract; BE-13 đã hiện thực trên nền TẠM | Cao | WP4 (CV-05, CV-15) | **Đã hiện thực, CHỜ DUYỆT** — đề xuất ở `review/BE-13-topology-shape.md` |
| 47 | `GET /poles` và `GET /segments` trả đúng HÌNH DẠNG mục 5.1–5.2 nhưng ba trường chưa có nguồn | Cao | WP5, WP6 (bản đồ trông sẽ trống) | **Mở** — gỡ dần theo BE-15/17 và bảng IoT |
| 34 | ~~`GET /assets/*` trả danh sách ID~~ | — | — | ✅ **ĐÓNG 22/09/2026** — BE-12b hiện thực, Contract v1.7 mục 5.3.1 |

### 44 — `PUT` và `DELETE` cho tuyến đường, tủ điện, cột đèn (20/09/2026)

**Contract đang ghi gì.** Mục 2.1–2.3 chỉ đặc tả phần ĐỌC cho bản đồ. Nhóm `/assets/…` vốn đã nằm
ngoài Contract (BE-12a), và drift 43 mới chỉ xác nhận `DELETE /assets/poles/{id}` cùng
`PUT /assets/poles/{id}/feeder`. Sửa tài sản và xoá tuyến/tủ điện **chưa có ở đâu cả**.

**Code đang làm gì.** BE-12 thêm năm endpoint, tất cả `[Authorize(Administrator)]`, tất cả trả `204`
không body:

```
PUT    /api/v1/assets/segments/{id}      PUT    /api/v1/assets/feeders/{id}
PUT    /api/v1/assets/poles/{id}
DELETE /api/v1/assets/segments/{id}      DELETE /api/v1/assets/feeders/{id}
```

Bốn quyết định đi kèm, đều là **nội bộ backend** nhưng chạm bề mặt API nên phải nêu:

1. **`PUT` là THAY THẾ TOÀN PHẦN, không phải patch.** Thiếu field nghĩa là field đó rỗng — nên body
   không có `feeder_id` sẽ **xoá mạch điện của cột**. Ai chỉ muốn đổi mạch thì dùng
   `PUT /assets/poles/{id}/feeder`, endpoint đó phân biệt được "không gửi" với "gửi null".
2. **`commune_id` KHÔNG sửa được.** Chuyển tài sản sang xã khác không phải sửa, mà là chuyển giao —
   đổi luôn ai nhìn thấy dòng đó, và phải kiểm scope ở **cả hai** phía. Sai xã thì xoá rồi tạo lại.
3. **`data_source` SỬA ĐƯỢC.** Đây là chỗ đánh đổi: nó là trường provenance của Nhánh C, ghi đè nó là
   ghi đè nguồn gốc dữ liệu. Giữ cho sửa vì một lần import sai không còn đường nào khác sau khi có
   `fault` trỏ vào, và endpoint là Quản trị-only. **Nếu FW thấy rủi ro lớn hơn tiện lợi thì bỏ field
   này khỏi cả ba request là đủ** — không ảnh hưởng gì khác.
4. **Xoá tuyến/tủ điện do KHOÁ NGOẠI quyết định**, không kiểm trong code: `pole`, `fault`,
   `fault_cluster` giữ tuyến bằng `Restrict`; `pole.feeder_id` giữ tủ điện bằng `Restrict` (và
   nullable — nên xoá tủ điện **không** âm thầm gỡ mạch của cột). Vi phạm → `409 ASSET_IN_USE` kèm
   tên constraint trong `details`.

**Đề xuất.** Ghi vào Contract mục 5.3.1 ở lần tăng version kế tiếp (**v1.6**), cùng lúc với
**BE-12b** (hình dạng response khi đọc) — hai thứ này thuộc cùng một màn hình của WP5, tách ra duyệt
hai lần là bắt Thịnh/Ngọc đọc cùng một ngữ cảnh hai lần.

📄 **Đề xuất BE-12b đã soạn sẵn để duyệt chung: [`docs/review/BE-12b-read-shape.md`](review/BE-12b-read-shape.md).**
Ba câu hỏi cần chữ ký, cả ba đều là *"mục 5.1 cấm emit `data_source` / `external_ref` / `feeder_id` —
lệnh cấm đó có áp cho endpoint kiểm kê không"*.

> 🔴 **Điểm 3 ở trên (`data_source` sửa được) BUỘC phải quyết cùng Q2 của tài liệu đó.** Nếu Q2 trả
> lời **không emit** thì phải **bỏ `data_source` khỏi cả ba request `PUT`**: một trường ghi được mà
> không đọc lại được là thiết kế không ai bảo vệ được, và với trường provenance của Nhánh C thì nó là
> đúng điều kiện để trộn nhầm nguồn dữ liệu mà không ai thấy. Đừng duyệt lệch hai câu này.

**Ảnh hưởng.** WP5 chưa code màn quản trị tài sản nên chưa ai bị chặn. Nếu quyết khác ở điểm 1 (đổi
sang `PATCH`) thì phải sửa trước khi WP5 bắt đầu — sau đó là breaking change.

### 45 — O-7 đã xong: FK ghép `(feeder_id, commune_id)` (21/09/2026)

**Contract đang ghi gì.** Mục 9 liệt kê **O-7** là Open item của BE1, hạn *"trước BE-13"*, kèm câu
*"tới lúc đó mọi đường ghi phải gọi kiểm cùng xã"*. Câu đó **nay đã sai**.

**Code đang làm gì.** `pole` mang khoá ngoại ghép tới `feeder` trên **cả hai** cột:

```
fk_pole_feeder_feeder_id_commune_id
    FOREIGN KEY (feeder_id, commune_id) REFERENCES feeder (feeder_id, commune_id) ON DELETE RESTRICT
```

Migration `FeederCommuneCompositeFk`. FK đơn cột `fk_pole_feeder_feeder_id` bị **thay thế**, không
phải thêm chồng — nên `details.constraint` của `409 ASSET_IN_USE` vẫn xác định một giá trị.

Bốn điểm đáng nêu:

1. **Bề mặt API KHÔNG đổi.** `RequireFeederInCommuneAsync` vẫn chạy trước và vẫn là thứ **trả lời**:
   409 `CROSS_COMMUNE_REFERENCE` nêu đúng hai xã. FK chỉ là lớp chặn phía dưới — nếu nó là thứ nổ thì
   người dùng nhận `DbUpdateException` trần và **500**, nên hai lớp đều cần, không thay nhau. Cùng
   hình dạng `CommuneFilter.Narrow` chồng lên `CommuneWriteGuard`.
2. **Khoá ngoại bắt được một ca mà tầng app CHƯA BAO GIỜ phủ:** đổi `commune_id` của **chính cột**
   trong khi nó đang đấu vào một tủ điện. `RequireFeederInCommuneAsync` đọc xã của cột làm vế cố
   định nên không có gì kích hoạt. Hôm nay không request nào hỏi được điều đó — `commune_id` vắng mặt
   ở cả ba body update — nhưng đó là tính chất của controller tuần này, không phải của dữ liệu.
3. **Cột không có mạch vẫn hợp lệ**, nhờ `MATCH SIMPLE` (mặc định của Postgres): một hàng có bất kỳ
   cột FK nào null thì bỏ qua lượt kiểm. `MATCH FULL` sẽ từ chối **mọi** cột không có feeder.
4. **`segment_id` KHÔNG có khoá tương tự, và đó là cố ý** — `road_class = inter_commune` nghĩa là
   đường chạy giữa các xã (BE-REVIEW-02 ràng buộc 1).

**Đề xuất.** Ở **v1.6**, xoá dòng O-7 khỏi mục 9 và đổi câu *"mọi đường ghi phải gọi kiểm cùng xã"*
thành ghi chú rằng lược đồ đã thực thi. Gộp chung lần duyệt với drift 44 và BE-12b — không đáng một
lượt duyệt riêng.

**Ảnh hưởng.** Không ai. Không endpoint nào đổi, không mã lỗi nào đổi, không trường nào đổi. Mục drift
này tồn tại **chỉ vì Contract đang nói một việc đã xong là chưa xong** — và một Open item quá hạn mà
thật ra đã đóng sẽ ngốn thời gian FW-00 y như một cái còn mở thật.


### 46 — BE-13 cần endpoint topology, Contract không có cái nào (21/09/2026)

**Contract đang ghi gì.** Không gì cả. Đã tra toàn văn: không có endpoint nào nhóm cột theo mạch
điện hay theo tuyến. Mục 5.3 phủ CRUD `/assets/…`; mục 2.1 phủ `GET /poles` theo `bbox`, là endpoint
**bản đồ** của BE-14.

**Code đang làm gì.** Đã hiện thực ba endpoint (21/09), **trên nền chưa được duyệt**:

```
GET /api/v1/assets/feeders/{feederId}/poles
GET /api/v1/assets/segments/{segmentId}/poles
GET /api/v1/assets/feeders/poles?unassigned=true
```

> 🔴 **NỀN LÀ TẠM.** Theo nguyên tắc 3 của FW-00: quyết định chạm bề mặt API **chưa ổn định cho tới
> khi FW kế tiếp xác nhận**, và ticket xây lên trên nó **phải ghi rõ nền là tạm**. Mục này là chỗ ghi
> đó. **CV-05 và CV-15 phải biết** trước khi bind theo hình dạng này.

**Vì sao hiện thực trước khi duyệt.** Cùng lối BE-12a đã đi: nhóm `/assets/…` cũng ra đời ngoài
Contract rồi đăng ký drift sau. Điều kiện để lối đó chấp nhận được là **bề mặt MỚI, chưa ai code
theo** — đúng trường hợp này: người dùng là CV-05/CV-15, engine nội bộ của WP4, chưa dựng gì lên
trên. Khác hẳn BE-12b, thứ đang đổi hình dạng một phong bì **đã publish**.

Hạn BE-13 là W4 (28/09–04/10) và hai ticket WP4 chặn sau nó, trong khi chờ duyệt ở nhóm này có
thành tích không tốt: BE-12b treo từ 17/09, drift 29/30/34 đi qua bằng **hết hạn im lặng** chứ không
phải có người đọc.

**Cái gì phải làm lại nếu bị lật:** route + DTO. Truy vấn ở service và toàn bộ test phạm vi địa bàn
**không đổi** dù hình dạng nào được chốt — đó là phần đắt, và nó không nằm trong vùng rủi ro.

**Phần GÁN của BE-13 thì đã xong** từ BE-12a/BE-12: `PUT /assets/poles/{id}/feeder` gán mạch,
`PUT /assets/poles/{id}` gán tuyến, import gán theo lô. Phần thiếu đúng là phần **đọc**.

**Đề xuất.** Chi tiết và lý lẽ ở
📄 [`docs/review/BE-13-topology-shape.md`](review/BE-13-topology-shape.md) — tài liệu **giữ nguyên**
và vẫn đi duyệt; code không thay chữ ký.

Phân trang JSON kèm `{lat, lng}` — **không** GeoJSON, theo đúng tiền lệ `GET /faults` ở mục 2.4.
Vào Contract mục 5.4 ở **v1.6**.

> 🔴 **Phải duyệt CÙNG LÚC với BE-12b Q3.** Câu đó hỏi `GET /assets/poles/{id}` có emit `feeder_id`
> không. Nếu trả lời **không emit**, thì một hệ thống mà `feeder_id` không đọc được ở đâu cả nhưng
> endpoint topology lại **nhóm theo nó** là mâu thuẫn — người dùng thấy kết quả gom nhóm mà không tra
> được cột nào thuộc nhóm nào. Tài liệu BE-12b đã nêu BE-13 như lý do cho Q3 khi BE-13 còn là giả
> định; nay nó có thật.

**Ảnh hưởng.** **WP4 bị chặn** — CV-05 và CV-15 đều đợi. Khác với drift 44 và 45 (WP5 chưa code nên
chưa ai bị chặn), mục này **có người đang đợi thật**, hạn W4.

> ⚠️ **Duyệt xong vẫn chưa chạy được — O-6 chặn phần dữ liệu.** Bộ mock **không có một tủ điện nào**
> và cả 103 cột đều `feeder_id = NULL`. BE-13 giao *khả năng truy vấn*; O-6 giao *dữ liệu để truy
> vấn*. Gộp hai thứ sẽ dẫn tới W4 báo BE-13 xong rồi W5 CV-15 phát hiện không có gì để gom.
>
> **Và O-6 như mục 9 đang ghi là thiếu một nửa:** nó chỉ nhắc `mock-pole-feeders.csv`, nhưng không
> gán cột vào tủ điện chưa tồn tại được — cần `mock-feeders.csv` trước. Khuôn cho cả hai đã dựng sẵn
> ở `mocks/`, chỉ **58 trên 103 dòng** cần điền (45 cột solar để trống là đúng). Đề nghị sửa câu chữ
> của O-6 ở v1.6.


### 47 — BE-14 trả đủ hình dạng, nhưng ba trường chưa có nguồn dữ liệu (22/09/2026)

**Contract đang ghi gì.** Mục 5.1 liệt kê 15 `properties` cho `GET /poles`, mục 5.2 liệt kê 7 cho
`GET /segments`. Không mục nào nói trường nào có thể rỗng vì bảng chưa tồn tại.

**Code đang làm gì.** Cả hai endpoint đã hiện thực **đúng đặc tả** — đủ 15 và 7 khoá, `FeatureCollection`,
`[lng, lat]`, không `feature.id`, `bbox` bắt buộc, quá 2000 cột → 413. Nhưng ba trường **chưa có
nguồn**:

| Trường | Trả về hôm nay | Vì sao | Ai gỡ |
|---|---|---|---|
| `fixture_status` | `unknown` với **mọi** cột | `pole_current_status` rỗng | **BE-15/BE-17** |
| `status_confidence` | `null` với mọi cột | như trên (mục 5.1: null ⟺ `unknown`) | **BE-15/BE-17** |
| `last_seen_at`, `last_sweep_id` | `null` | như trên | **BE-15/BE-17** |
| `has_iot_node` | `false` với mọi cột | **không có bảng `iot_node`** | ticket IoT |
| `controller_node_id` | `null` với mọi tuyến | như trên | ticket IoT |

> 🔴 **`unknown` ở đây KHÔNG phải giá trị tạm.** Mục 3.1 định nghĩa `unknown` là *"sweep gần nhất
> không phủ được cột đó"* — đúng trạng thái của một cột chưa ai phân loại. Nên hình dạng đúng **và**
> giá trị đúng; chỉ là dữ liệu chưa về. **Không được gộp vào `out`** ở bất kỳ thống kê nào.

**Khoá vẫn được emit, không bỏ khỏi JSON** — tiền lệ `nearest_luminance` của BE-42: WP5/WP6 bind
hình dạng cuối ngay bây giờ, và ngày bảng IoT ra đời không response nào đổi hình.

**Ảnh hưởng — đây là phần WP5 cần biết trước khi mở bản đồ.** Bộ mock `mock-poles.geojson` mang
70 `normal` / 10 `dim` / 16 `out` / 7 `unknown`, nhưng API sẽ trả **103 `unknown`** cho tới khi
BE-15/BE-17 ghi `pole_current_status`. Bản đồ chạy đúng, chỉ là một màu. Nếu WP5 demo theo bộ mock mà
đọc từ API thì con số sẽ không khớp — **đó là dữ liệu chưa có, không phải endpoint sai**.

**`GET /iot-nodes` KHÔNG nằm trong PR này.** Mô tả BE-14 ở `tasks-backend.csv` có nó, nhưng bảng
`iot_node` chưa tồn tại và mục 5.6 đánh dấu cả nhóm IoT là `[NOT IMPLEMENTED]`. Tạo bảng đó không
phải việc của BE-14; đây là **thu hẹp phạm vi do lược đồ, không phải lựa chọn**.

**Không có gì cần duyệt.** Hình dạng đã nằm trong Contract và code khớp. Mục này tồn tại để không ai
đọc một bản đồ toàn `unknown` rồi kết luận BE-14 hỏng.


### 34 — ĐÓNG: `GET /assets/*` nay trả hình dạng kiểm kê đầy đủ (22/09/2026)

Mục drift này mở từ BE-12a với hạn dùng rõ ràng: *"xoá khi BE-12b xong"*. BE-12b xong.

`GET /api/v1/assets/{segments|feeders|poles}` trả `PagedResult<T>` với dòng kiểm kê đầy đủ, và ba
endpoint `GET /assets/{kind}/{id}` được thêm. Đặc tả ở **Contract mục 5.3.1 (v1.7)**, nên từ đây
Contract và code không còn lệch — không còn gì để ghi ở file này.

**Ba câu treo từ 17/09 trả lời CÓ cả ba.** Quyết ngày 22/09 sau một lượt review độc lập đối chiếu
**repo WP5 thật** (`luxmap-web`), không phải suy đoán. Điều quyết định là phát hiện rằng màn quản trị
tài sản của WP5 **đọc từ mock local**, chỉ modal import gọi API — nên đổi hình dạng vẫn còn miễn phí,
và `AssetPoleItem` của họ cho thấy bảng hiện **công suất và loại đèn theo từng dòng**, thứ khiến
`has_active_fixture` kiểu boolean trở thành N+1.

⚠️ **`SELF-SIGNED`** — ký một mình, không qua Thịnh/Ngọc. Chạm bề mặt API nên **chưa ổn định cho tới
khi FW kế tiếp xác nhận**; ticket xây lên trên nó phải ghi rõ nền là tạm.

> 🔴 **Việc lớn hơn tìm thấy trong cùng lượt review, và nó KHÔNG ở repo này.**
> `luxmap-web/src/pages/assets/components/ImportAssetModal.tsx` bắt mọi exception rồi dựng
> `inserted: <số dòng>, failed: 0, total_errors: 0` và gọi `onImportSuccess`. Backend 500, 401 hay
> mất mạng đều hiện ra như một lượt nạp hoàn hảo, và `|| 10` khiến file rỗng cũng báo "đã nạp 10".
> **Nhìn giao diện không phân biệt được FE↔BE đã thông hay đã hỏng.** Cần WP5 sửa; tiêu chí nghiệm
> thu nên là *import → đọc lại từ server → sửa → tải lại trang*.


> Ghi theo khuôn: Contract đang ghi gì · Code đang làm gì · Đề xuất · Ảnh hưởng. Chạm bề mặt API thì
> theo nguyên tắc 3 (ESCALATE khi im lặng), không tự coi là approve.


### BE-23 — audit trước và loại việc của mock (27/09/2026)

| | |
|---|---|
| **Decision** | D1/D9: tách hạ tầng audit D-R13 (trước hẹn BE-19) thành BE-23a, merge trước BE-23. D10: WO-0001 và WO-0003 là `inspection`; repair chỉ nhận fault `confirmed` hoặc `in_progress`. |
| **Decision maker** | Mỹ — chốt bổ sung trực tiếp 27/09/2026; thiết kế chi tiết trong `.ai/results/BE-23-claude-decisions.md` theo uỷ quyền |
| **Date** | 27/09/2026 |
| **Scope** | BE-23a chỉ thêm lưu trữ audit nội bộ, không có API đọc audit. D10 chạm ngữ nghĩa mock/API; chưa gộp vào Contract v1.7, cần xác nhận FW. |

**Hiện thực:** BE-23a có bảng audit, guard EF, trigger append-only và lối dọn test đã duyệt.
Phần work order và đổi mock **chưa hiện thực**, đợi BE-23a merge theo D9.
**Phải báo WP5/WP6:** WO-0001/WO-0003 chuyển thành inspection, có `task_kind`, giữ fault detected
cho kiểm tra; không coi đây là repair hợp lệ. Việc thông báo chưa thực hiện; không suy ra họ đã nhận
thay đổi chỉ từ việc ghi log này. Các drift bề mặt API còn lại đăng ký khi triển khai BE-23.

## BE-23 — work orders (28/09/2026)

| | |
|---|---|
| **Decision** | Hiện thực inspection/repair, bảng nối giữ lịch sử, capability, giới hạn người được giao, máy trạng thái và audit theo D2–D11; D3 phương án B |
| **Decision maker** | **Mỹ chốt bổ sung 27/09/2026 + thiết kế Claude theo uỷ quyền người dùng 27/09/2026**; D-WO-P2-01 được Claude giải theo lệnh Mỹ 28/09/2026 |
| **Date** | 28/09/2026 |
| **Scope** | BE-23; Contract §1.4, §2, §3.1–3.3, §5.4–5.5. Không sửa Contract trong ticket này. Mọi mục chạm API là **nền tạm tới FW kế tiếp xác nhận**; im lặng là ESCALATE, không phải approve |

| Mã | Deviation / quyết định áp dụng | Chạm API |
|---|---|---|
| WO-1 | `ReadWorkOrders` = cả bốn vai trò; `ManageWorkOrders` = manager; `ExecuteWorkOrders` = field_engineer. FE chỉ thấy WO được giao cho mình **và** trong xã; WO không thấy → 404 `WORK_ORDER_NOT_FOUND`. `assigned_to=me` hỗ trợ mọi vai trò; FE lọc người khác → trang rỗng. System Admin chỉ đọc | Có |
| WO-2 | Máy trạng thái bên dưới đóng O-3 trên nền tạm. Chỉ repair lan truyền fault qua service FaultTransitions; mỗi thao tác một audit chung. **Sửa bởi FR-2a (29/09/2026):** verify inspection cũng chuyển `fault_present` `detected → confirmed` | Có |
| WO-3 | Enum mới `task_kind: inspection \| repair`; `inspection_outcome: fault_present \| fault_absent \| inconclusive`. Task kind và thành viên fault bất biến. Inspection nhận `FaultStatusSets.Open`; repair nhận Open trừ detected | Có |
| WO-4 | Thêm GET detail, GET assignees, PUT assignee, POST start/complete/verify/return/cancel. PATCH chỉ sửa title/due_date/scheduled_date; không đổi wo_status hoặc người được giao bằng PATCH | Có |
| WO-5 | **BREAKING**: POST bắt buộc `task_kind`. Repair cần 1..200 fault; inspection cần fault hoặc một segment, không cả hai. Server tra commune; POST cấm work_order_id/commune_id/wo_status/cluster_id/priority_score. Item thêm task_kind/commune_id/scheduled_date/updated_at; detail thêm các trường mô tả bên dưới | Có |
| WO-6 | Segment chụp từ fault có priority cao nhất, null cuối; hoà theo created_at/length(id)/id; bỏ fault không segment. Cluster chụp khi các cluster khác null có đúng một giá trị. Priority đọc sống = max trên toàn bộ thành viên, kể cả đã release. Mock lần lượt 98.0/74.2/66.4, API ra 92.9/96.3/72.5 | Có |
| WO-7 | Nguồn `fault.work_order_id` cho BE-40 là bảng nối có released_at NULL, tối đa một do unique partial index. Câu “luôn null tới BE-21” hết nền; **đã hiện thực ở BE-40 (29/09/2026), xem F-3** | Có |
| WO-8 | Thêm `WORK_ORDER_NOT_FOUND` (404), `FAULT_NOT_FOUND` (404), `INVALID_STATE_TRANSITION`, `FAULT_ALREADY_IN_WORK_ORDER`, `FAULT_STATUS_NOT_ELIGIBLE`, `ASSIGNEE_NOT_ELIGIBLE`, `CONCURRENT_MODIFICATION` (409). Bảng §11 của decisions gọi “sáu” nhưng §8 thực tế liệt kê **bảy** mã mới | Có |
| WO-9 | Không đổi mock-work-orders.json. File loại riêng gán WO-0001/0003 inspection, WO-0002 repair. Seed FAULT-0003/0007/0011 thành in_progress để khớp WO-0002; assigned_at và started_at suy từ created_at. Không audit seed; có audit work_order thì seed từ chối. **Cần báo WP5/WP6, chưa gửi thông báo trong phiên này** | Có |
| WO-10 | BE-19 phải từ chối sửa fault đang thuộc repair hoạt động bằng 409 (mã do BE-19 chốt). Fault trong inspection vẫn được review. Đây là ràng buộc cho ticket sau, không thêm endpoint fault ở BE-23 | Có, tương lai |
| WO-11 | Thiết kế audit chung được kéo từ BE-19 lên BE-23a (đã merge PR #53); không endpoint đọc audit. WorkOrder và WorkOrderFault implement IAudited; Fault đợi BE-19 | Không |
| WO-12 | **Thêm** `GET /work-orders/{id}/poles` (`ReadWorkOrders`, phân trang): khi giao việc, kỹ sư thấy **các cột trên đoạn được giao cùng trạng thái đèn lần khảo sát đã duyệt gần nhất — TRƯỚC khi đi**, không phải sau khi khảo sát xong. Cột = cột trên các segment của phiếu (`segment_ids`, hoặc `segment_id` của inspection/repair) **hợp** cột mang fault của phiếu. Mỗi item: `pole_id, segment_id, position` (thứ tự dọc đường, 1-based, tính lại cho từng segment; segment theo thứ tự trên phiếu), `location{lat,lng}`, `fixture_status` (`unknown` khi chưa có sweep nào công bố — `status_confidence`, `last_seen_at` khi đó `null`), `open_fault_count`, `near_sensitive_poi`, `fixture_type`, `lamp_watt` (bóng đang dùng, null nếu không có), `work_order_fault_ids[]` (fault của chính phiếu trên cột). Quyền xem = quyền xem phiếu: phiếu ngoài phạm vi / không phải người được giao ⇒ 404 `WORK_ORDER_NOT_FOUND`; cột của xã ngoài phạm vi trên đường liên xã **không** hiện. Trạng thái chỉ đổi khi Quản lý chấp nhận một sweep (BE-15 P2c). `position` là thứ tự, không phải khoảng cách. **Đã báo WP5 và WP6 ngày 04/10/2026** (Mỹ gửi; PR #85 đã merge); chưa có trong `GET /sync/bundle` (BE-43) | Có (endpoint mới, SELF-SIGNED) |

### Endpoint và hình dạng BE-23 (nền tạm)

Base `/api/v1/work-orders`:

| Endpoint | Capability | Request |
|---|---|---|
| GET base | ReadWorkOrders | wo_status CSV, task_kind, assigned_to (ID hoặc me), segment_id, commune_id lặp, scheduled_from/to (date, đóng hai đầu), page/page_size |
| GET /{id} | ReadWorkOrders | — |
| GET /assignees | ManageWorkOrders | commune_id bắt buộc đúng một; page (page_size cố định 50). Trả trang `{user_id, full_name}` đủ điều kiện |
| POST base | ManageWorkOrders | task_kind, title (trim 1..200), fault_ids? hoặc segment_id?, assigned_to?, due_date?, scheduled_date?, note? → 201 detail + Location |
| PATCH /{id} | ManageWorkOrders | title?, due_date?, scheduled_date? → 200 detail |
| PUT /{id}/assignee | ManageWorkOrders | assigned_to bắt buộc có khoá, ID hoặc null → 200 detail |
| POST /{id}/start | ExecuteWorkOrders | không body → 200 detail |
| POST /{id}/complete | ExecuteWorkOrders | report_note trim ≥10; inspection có fault bắt buộc fault_outcomes[{fault_id,outcome}] phủ đúng một lần mọi thành viên; repair/inspection theo tuyến cấm khoá này |
| POST /{id}/verify | ManageWorkOrders | {note?} |
| POST /{id}/return hoặc /cancel | ManageWorkOrders | {note} bắt buộc không rỗng |

PATCH: thiếu khoá giữ nguyên; null chỉ xoá ngày; title null và body rỗng → 400.
No-op PATCH/assignee trả 200, không audit, không đổi updated_at. `scheduled_date <= due_date`
khi cả hai có; scheduled_date là ngày bắt đầu ca đêm. Listing mới nhất trước:
`created_at DESC, length(work_order_id) DESC, work_order_id DESC`; fault_ids theo chiều tăng.

Detail = item + `note, review_note, report_note, created_by, assigned_at, started_at, completed_at,
closed_at, assignee_eligible, allowed_actions[], faults[]`. Fault detail gồm `fault_id, pole_id,
segment_id, location{lat,lng}, fault_type, fault_status, severity, inspection_outcome`.
Không trả entity EF hoặc thông tin tài khoản nhạy cảm vào response/audit.

Người được giao phải là field_engineer, không khoá, có xã WO trong **DB** app_user_commune.
Mọi lý do từ chối dùng cùng `ASSIGNEE_NOT_ELIGIBLE`, details chỉ assigned_to (ngoài correlation_id).
Không FK ghép tới bảng gán xã: quản trị vẫn gỡ xã được. Không tự gỡ WO khi quyền user đổi;
detail tính assignee_eligible lúc đọc. Role/commune trong JWT vẫn tuân vòng đời token hiện hữu.

### Máy trạng thái và audit

| Trạng thái | Hành động hợp lệ |
|---|---|
| open | assign → assigned; unassign no-op; edit; cancel → cancelled |
| assigned | reassign → assigned (cùng người no-op); unassign → open; edit; start → in_progress; cancel |
| in_progress | reassign → assigned (cùng người no-op); unassign → open; edit; complete → done; cancel |
| done | verify → verified; return → in_progress |
| verified / cancelled | không hành động ghi |

Manager làm assign/unassign/edit/verify/return/cancel; chỉ FE được giao làm start/complete.
Sai capability → 403 không phụ thuộc ID có tồn tại; sau capability và validate, lookup áp cả
commune và assignee → 404; sai trạng thái → 409. Lỗi concurrency cũng lookup lại bằng filter,
không lộ WO nếu vừa bị đổi người giao.

Repair start: confirmed → in_progress, đã in_progress giữ. Complete **chưa** resolved.
Verify: in_progress → resolved → verified trong cùng SaveChanges; resolved_by là người được giao,
resolved_at là completed_at. Fault không đúng trạng thái nguồn bỏ qua, ghi fault_skipped trong
audit. Inspection chỉ ghi outcome, không sửa fault_status. Verify/cancel release mọi dòng nối;
done còn giữ fault. Cancel repair không lùi trạng thái fault.

Đúng một audit/thao tác làm thay đổi, 0 cho no-op/lỗi. Audit chụp DTO riêng, actor và vai trò,
correlation ID, thời điểm chung với nghiệp vụ, before/after và fault_changes/fault_skipped.
Unique index bắt hai create cùng fault; xmin bắt sửa WO/fault đồng thời; transaction rollback cả
nghiệp vụ và audit của bên thua. Không BE-24 evidence, BE-27 notification, SLA, ExternalUnit,
gom địa lý hay khảo sát trong phạm vi này.


### Yêu cầu của FE về phiếu công việc (29/09/2026)

| | |
|---|---|
| **Decision** | Trả lời năm đề nghị của WP5 về `WorkOrder` (survey, mã sự vụ, vật tư, gửi cấp trên, minh chứng) |
| **Decision maker** | **Mỹ chốt 29/09/2026** cho FR-1, FR-2, FR-2a (C), FR-3, FR-5; FR-4 **chờ quyết**. Chạm API, chưa qua FW → `SELF-SIGNED` |
| **Date** | 29/09/2026 |
| **Scope** | BE-15, BE-23 (phiếu công việc), BE-24. Chưa đổi code, chưa migration. Mọi mục chạm API là **nền tạm tới FW kế tiếp** |

| Mã | Đề nghị của FE | Quyết định | Chạm API |
|---|---|---|---|
| **FR-1** | Thêm `survey` vào `task_kind` | **Nhu cầu đúng** (Phiếu v1.4: Quản lý *"create and assign survey routes"*), nhưng **quyết ở Phase 1 của BE-15**, không thêm lẻ: hoàn thành khảo sát là nộp **phiên khảo sát** (D-R21), phiên được duyệt hoặc bác và khảo sát lại. Hướng nghiêng: `task_kind = survey` dùng chung lịch, giao việc, audit của phiếu, gắn với tuyến và phiên khảo sát. Thêm giá trị = đổi CHECK DB (migration) | Có |
| **FR-2** | `case_code` / `parent_id` nối khảo sát → kiểm tra → sửa chữa | **Nhận và ĐÃ HIỆN THỰC 29/09/2026** (Mỹ chốt; đổi từ đề xuất "không làm" — Quản lý làm việc theo từng lịch nối tiếp). Item và chi tiết phiếu thêm `parent_work_order_id` (null ở lịch đầu) và `case_id` (= ID lịch đầu tiên của chuỗi, không prefix mới). `GET /work-orders?case_id=` trả cả chuỗi. **`POST /work-orders/{id}/follow-up`** (`ManageWorkOrders`) body `{task_kind, title?, fault_ids?, assigned_to?, due_date?, scheduled_date?, note?, materials_note?}` → 201 chi tiết: server mang sang các sự cố `fault_present` của lịch cha; `title` mặc định = của cha; `fault_ids` chỉ để **tách** (tập con của các sự cố mang sang, sai → 400 kèm `carried_fault_ids`); nhiều lịch con cùng cha = cây chung `case_id`. Lịch cha phải `verified` (khác → 409 `INVALID_STATE_TRANSITION`); cặp hợp lệ hiện chỉ **kiểm tra → sửa chữa** (khảo sát thêm ở BE-15), sai cặp → 409 `INVALID_STATE_TRANSITION` kèm `allowed_follow_up_kinds`; không có sự cố `fault_present` → **409 `NOTHING_TO_FOLLOW_UP`** (mã mới). `allowed_actions` của Quản lý có `follow_up` ở phiếu kiểm tra `verified`. DB: `parent_work_order_id`, `root_work_order_id` (null ở lịch đầu, API tính `case_id = root ?? chính nó`), FK ghép cùng xã, CHECK `ck_work_order_chain_complete` | Có |
| **FR-2a** | (phát sinh từ FR-2) sự cố `fault_present` vẫn `detected` sau khi nghiệm thu kiểm tra, mà sửa chữa chỉ nhận `confirmed`/`in_progress` | **Chốt C và ĐÃ HIỆN THỰC 29/09/2026:** `verify` một phiếu **kiểm tra** chuyển các sự cố `fault_present` từ `detected` → `confirmed` (`confirmed_by` = Quản lý nghiệm thu, `confirmed_at` = lúc nghiệm thu), ghi vào `fault_changes[]` của audit phiếu; sự cố không ở `detected` → `fault_skipped[]`. `fault_absent` và `inconclusive` **không đổi** — bác bỏ vẫn qua BE-19. **Sửa WO-2** ("chỉ repair lan truyền fault"): nay inspection cũng lan truyền, đúng một chuyển này | Có (ngữ nghĩa) |
| **FR-3** | `materials_note: string?` trên tạo phiếu và hoàn thành | **Nhận, tách HAI trường** vì là hai sự thật khác nhau: `materials_note` (Quản lý, ở `POST` và `PATCH` phiếu — cần mang gì) và `materials_used` (Kỹ sư được giao, ở `complete` — đã dùng gì). Văn bản tự do, không bảng vật tư. Một trường chung thì báo cáo của Kỹ sư ghi đè kế hoạch của Quản lý. **Đã hiện thực 29/09/2026** (migration `AddWorkOrderMaterials`): cắt khoảng trắng, chuỗi rỗng lưu `null` (CHECK `ck_work_order_materials_*_not_blank`); `PATCH` thiếu khoá giữ nguyên, `null` xoá; mỗi lần `complete` ghi lại `materials_used` (kể cả thành `null`) như `report_note`; hai trường chỉ có ở **chi tiết** phiếu, không ở item danh sách; có trong audit snapshot | Có |
| **FR-4** | `POST /work-orders/{id}/submit-superior` | **Chờ quyết.** Đề xuất của BE1: không làm — Cấp giám sát **chỉ đọc** (Phiếu v1.4, Contract §2) và đã đọc được mọi phiếu `verified` trong xã qua `ReadWorkOrders`; báo cáo gửi lên là việc của BE-28…BE-31. Lưu ý FE: nghiệm thu chuyển sang `verified` (không phải `closed`); nhận xét của Quản lý đi qua `note` của `verify` → `review_note`; `report_note` của Kỹ sư không sửa được | Có |
| **FR-5** | `evidence_urls: string[]` khi hoàn thành | **Không dùng URL.** Minh chứng đi qua `POST /work-orders/{id}/evidence` (Contract §5.5, multipart, JPEG theo magic bytes) — **BE-24**; byte phải qua API để canh phạm vi xã (BE-11 quy tắc 1). Video minh chứng vẫn **planned** (D-R14). Việc chốt ở Phase 1 BE-24: repair có **bắt buộc** ≥1 ảnh `after` trước `complete` không | Có |

**Phải báo:** WP5 (người gửi đề nghị) — FR-1, FR-5 đã chốt; FR-2, FR-2a, FR-3 đã chốt **và hiện thực**; FR-4 chờ. Đặc biệt phải báo: nghiệm thu kiểm tra nay **đổi trạng thái sự cố** (FR-2a), và mã lỗi mới `NOTHING_TO_FOLLOW_UP`. WP6 cũng cần `materials_used` ở màn hoàn thành phiếu. **Chưa báo.**

### BE-14 / IoT — chỉ còn thiết bị đo điện ở tủ điện tổng (28/09/2026)

| | |
|---|---|
| **Decision** | Mô hình thiết bị IoT theo phạm vi thật của đồ án: **một loại** thiết bị cố định, gắn ở **trụ điện / tủ điện tổng**, đo dòng điện và trạng thái nguồn, nhận lệnh ON/OFF/AUTO. **Không có IoT trên từng cột đèn.** Module BH1750 trên xe **không** phải `iot_node` (thuộc phiên khảo sát, D-R21 / BE-15) |
| **Decision maker** | **Mỹ (Dylan)** — trực tiếp trong phiên 28/09/2026, trên đề xuất của Claude |
| **Date** | 28/09/2026 |
| **Scope** | Contract §3.1 (`node_role`), §5.1 (`has_iot_node`), §5.2 (`controller_node_id`), §5.6 (`GET /iot-nodes`), mock `mock-iot-nodes.geojson` + chuỗi `POLE-0047`/`NODE-047`; chặn thiết kế IOT-10 / BE-14 `/iot-nodes`. **Chưa đổi Contract, mock hay code** |

| Mã | Chốt | Chạm API |
|---|---|---|
| **I-1** | **Bỏ `sampled_fixture`** — không có thiết bị IoT gắn trên từng cột. 9 node `sampled_fixture` của mock không còn đại diện cho gì | **Có — BREAKING** (enum §3.1, mock) |
| **I-2** | **Bỏ `battery_pct`** khỏi properties của `GET /iot-nodes` (thiết bị ở tủ điện dùng điện lưới; đèn solar đã bỏ từ v1.6) | **Có — BREAKING** (§5.6, mock) |
| **I-3** | `node_status` **tính lúc đọc**, không lưu cột: chưa từng báo → `never_reported`; `last_report_at` quá ngưỡng im lặng → `offline`; còn lại `online`. Ngưỡng cấu hình được (BE-33), cùng ngưỡng IOT-11 dùng để sinh `node_offline` | Không (ngữ nghĩa, giữ enum) |
| **I-4** | Thiết bị có **toạ độ riêng** (vị trí tủ điện, `Point` 4326) và gắn với **mạch điện** (`feeder_id`), không gắn với cột. Tuyến (`segment_id`, `controller_node_id` của `/segments`) **suy ra** từ các cột trên mạch | **Có** (§5.6 thêm `feeder_id`; nguồn của `segment_id` đổi) |
| **I-5** | `data_source` của thiết bị và telemetry = **`calibration_rig`** — theo D-R10 nhóm không lắp thiết bị ngoài thực địa, thiết bị chỉ có trên testbed. Đóng Contract **O-9** mà không thêm giá trị enum | Không (dùng giá trị có sẵn) |
| **I-6** | Bảng thiết bị mang `supports_remote_control` và **chế độ hiện tại** do thiết bị báo về (`on \| off \| auto`). **Lệnh** đã gửi (ai, lúc nào, kết quả) ở bảng lệnh riêng + audit (D-R7, D-R13) — thuộc ticket điều khiển đèn, **không** thuộc BE-14 | **Có** (enum chế độ mới, trường mới trên `/iot-nodes`) |

**Bổ sung cùng ngày — kênh và điều khiển theo segment (Mỹ, 28/09/2026):**

| Mã | Chốt | Chạm API |
|---|---|---|
| **I-12** | ~~Thiết bị có 1..n kênh; mỗi kênh cấp đúng một mạch.~~ **Sửa cùng ngày (Mỹ, 28/09/2026): "kênh" = một RƠ-LE của thiết bị, và KHÔNG phải đối tượng riêng.** Vì mỗi rơ-le cấp đúng một mạch, rơ-le được **gộp vào feeder**: một feeder có **0 hoặc 1** thiết bị điều khiển, mô tả bằng `node_id` + `relay_no` + chế độ hiện tại `on \| off \| auto` (sửa I-6: chế độ thuộc **feeder được điều khiển**, không thuộc cả thiết bị). Lưu ở **bảng riêng khoá theo `feeder_id`**, không thêm cột vào `feeder` — chế độ do thiết bị báo liên tục còn `feeder` do Quản lý sửa qua `/assets` (`PUT` thay thế toàn phần sẽ xoá mất chế độ); cùng lý do `pole_current_status` tách khỏi `pole` (BE-09 quy tắc 2). **UNIQUE `(node_id, relay_no)`**: hai feeder không được khai cùng một rơ-le. Chuỗi: thiết bị → (rơ-le) → `feeder` → `pole.feeder_id` → `pole.segment_id`. Không có bảng thiết bị ↔ cột song song. Giao diện không hiện chữ "kênh"/"rơ-le" — chỉ "feeder và thiết bị điều khiển nó" | **Có** (hình dạng thiết bị) |
| **I-13** | ~~Trên testbed, đi dây mỗi kênh = một segment.~~ **Sửa 28/09/2026 (Mỹ):** testbed thật có **1 thiết bị, 2 feeder — đèn LẺ và đèn CHẴN** — khoảng 10 đèn xen kẽ trên **cùng một segment**, nên một segment có hai feeder. Lệnh điều khiển phải cho chọn **theo segment HOẶC theo feeder**: chọn segment đổi cả hai rơ-le; chọn feeder "đèn lẻ" chỉ đổi rơ-le đó. Ngoài thực địa thiết bị chỉ **đo và báo**, không nhận lệnh (D-R7). Thuộc ticket điều khiển đèn | Có (ticket điều khiển) |
| **I-14** | Lệnh ghi **theo kênh**; giao diện cho chọn **theo segment**, server tra ra các kênh cấp điện cho segment đó. Mạch cấp cho **nhiều segment** → **cảnh báo** (liệt kê segment bị kéo theo) **rồi vẫn cho gửi**. Cột không thuộc kênh nào → báo "N cột không điều khiển được". Mỗi lệnh ghi audit | **Có** — thuộc ticket điều khiển đèn, không thuộc BE-14 |
| **I-15** | Trên bản đồ: thiết bị là **một điểm riêng** tại vị trí tủ; chọn thiết bị → highlight các cột và segment nó cấp điện (suy ra, không nhập tay) | **Có** (§5.6) |
| **I-17** | **Cho IOT-09 (Đạt):** thiết bị không biết mã feeder của hệ thống, chỉ biết số rơ-le. Telemetry dòng điện và phản hồi lệnh gửi lên mang **`node_id` + `relay_no`**; backend tra bảng điều khiển feeder (I-12) để ra `feeder_id` | Có (payload ingest, IOT-07/09) |

**Chốt tiếp cùng ngày (Mỹ, 28/09/2026) — đồng ý đề xuất của Claude:**

| Mã | Chốt | Chạm API |
|---|---|---|
| **I-7** | `node_role` **giữ tên `segment_controller`**, còn đúng một giá trị (tiền lệ `power_source = grid` v1.6). Tên nói "tuyến" trong khi thiết bị gắn mạch — chấp nhận để FE không phải sửa | Có (enum thu hẹp — đi cùng I-1) |
| **I-8** | `has_iot_node` trên `GET /poles` **giữ khoá, luôn `false`** — không xoá để FE không vỡ | Không (hình dạng giữ nguyên) |
| **I-9** | Fault `runtime_decline` (đo theo mạch) có `pole_id` **null**, `location` = **toạ độ tủ điện** của thiết bị. Chưa thêm `feeder_id` vào `fault` — xét lại khi có ticket cần | Có (ngữ nghĩa `runtime_decline`) |
| **I-10** | Demo `POLE-0047` / `NODE-047` **dựng lại ở mức mạch**; phải hỏi WP5 còn dùng màn biểu đồ runtime theo cột không trước khi đổi mock | Có (mock) |
| **I-16** | Dữ liệu "tủ nào cấp cho cột nào": **ngoài thực địa** nhóm thực địa hỏi xã; **testbed** nhóm tự khai theo sơ đồ đi dây | Không |
| **I-7b** | `controller_node_id` của `GET /segments` (§5.2) **đổi thành `controller_node_ids[]`** (Mỹ, 28/09/2026). Danh sách **tính lúc đọc**, không lưu: segment → cột (`pole.segment_id`) → `feeder` (`pole.feeder_id`) → bảng điều khiển feeder (I-12) → thiết bị; không trùng lặp, sắp theo khuôn `created_at, length(id), id`. Rỗng `[]` khi không thiết bị nào điều khiển — **không** `null`. Dữ liệu nhập thêm hay đi dây lại có hiệu lực ở request kế tiếp. Hôm nay mọi segment ra `[]` (0/103 cột có `feeder_id`, bảng điều khiển chưa có). Cùng kiểu `pole_count` / `has_active_segment_fault` (tính lúc đọc) | **Có — BREAKING** (đổi tên + kiểu; hôm nay trường luôn `null` nên FE chưa có logic dựa vào giá trị) |

⚠️ I-12…I-15 **cần O-6** (`feeder_id` của cột) có dữ liệu: hôm nay `luxmap_dev` có **0/103** cột mang `feeder_id`. Chưa có O-6 thì thiết bị không nối được với đèn nào.

**Hệ quả còn phải quyết — ghi lại để không ai coi là đã xong:**

| # | Câu hỏi | Vì sao phải quyết |
|---|---|---|

**BE-14b — hiện thực (Mỹ chốt 28/09/2026, BE1 tự làm):**

| Mã | Chốt / hiện thực | Chạm API |
|---|---|---|
| **I-11** | **BE-14b làm ngay, do BE1.** Mỹ quyết BE1 dựng `iot_node` + `feeder_control` (phần tương ứng của IOT-10); bảng telemetry và ingest **vẫn của Đạt** (IOT-09/10). Ngưỡng offline **1 giờ**, cấu hình `Iot:OfflineAfter` (≤ 0 → không khởi động). Bộ mock có **mạch TẠM** mỗi segment một feeder (`FDR-001..003`, `external_ref = DEMO-SEG-00n`, 103/103 cột gán) và 3 thiết bị dùng toạ độ `mock-iot-nodes.geojson`; **không** phải dữ liệu O-6. Testbed thật (1 thiết bị, 2 feeder lẻ/chẵn, ~10 đèn) seed khi có toạ độ mô hình | Có |
| **I-18** | `GET /iot-nodes` (capability `ReadNetwork`, `bbox` bắt buộc, `FeatureCollection` điểm). `properties` **đúng 8 khoá**: `node_id, node_role, node_status, pole_id, segment_ids, feeder_ids, supports_remote_control, last_report_at`. `pole_id` **luôn null** (giữ khoá); `battery_pct` bỏ; `segment_id` → `segment_ids[]`; `feeder_ids[]` theo **thứ tự rơ-le**, `segment_ids[]` theo khuôn `created_at, length(id), id`. ⚠️ MapLibre lưu mảng trong `properties` thành chuỗi JSON — FE phải parse khi dựng popup. `data_source` **mặc định loại `calibration_rig`** như `/poles`, `/segments` (§1.6) — testbed chỉ hiện khi hỏi tên (`data_source=calibration_rig`, hoặc `calibration_rig,simulated` để thấy cả hai). **Mỹ xác nhận giữ mặc định ẩn, 29/09/2026**; FE cần nút bật/tắt "Hiện testbed" thì chỉ thêm tham số, backend không đổi | **Có — BREAKING** so với §5.6 |
| **I-19** | Thiết bị **mock** mang `data_source = simulated`, `supports_remote_control = false` (dữ liệu demo, không phải phần cứng). Thiết bị testbed: `calibration_rig`, `true`. DB **siết hơn enum**: `ck_iot_node_data_source_not_field` chỉ nhận `calibration_rig \| simulated` (I-5, D-R10) | Không (giá trị có sẵn) |

**Mock đã đổi theo I-1, I-2, I-7b, I-8** (28/09/2026): `mock-iot-nodes.geojson` còn 3 node với hình dạng I-18; `mock-segments.geojson` `controller_node_id` → `controller_node_ids[]`; `mock-poles.geojson` 9 cột `has_iot_node` true → false. `mock-pole-detail.json` (`iot_node: NODE-047`) **chưa sửa** — chờ I-10 hỏi WP5.

**Phải báo:** WP5 (lớp IoT mới + parse mảng, `battery_pct` bỏ, `has_iot_node` luôn false, `controller_node_ids[]`, demo `POLE-0047`, 4 file mock đổi), WP6 (cùng các trường qua sync bundle sau này), và **BE2 – Đạt** (BE1 đã dựng `iot_node` + `feeder_control` theo I-1…I-6, I-12; telemetry vẫn của Đạt, payload mang `relay_no` theo I-17; `last_report_at` là cột Đạt sẽ ghi). **Chưa báo ai.**

## BE-40 — `GET /faults` (29/09/2026)

| | |
|---|---|
| **Decision** | Hiện thực `GET /api/v1/faults` theo §5.4, với sáu điểm Contract không nói (F-1…F-6) |
| **Decision maker** | **Mỹ chốt 29/09/2026** — chọn đúng các đề xuất D-1…D-9 ở `.ai/results/BE-40-p1.md`. Chưa qua FW → `SELF-SIGNED` |
| **Date** | 29/09/2026 |
| **Scope** | BE-40; Contract §2, §5.4. Không sửa Contract trong ticket này. Mọi mục chạm API là **nền tạm tới FW kế tiếp xác nhận**; im lặng là ESCALATE, không phải approve |

| Mã | Deviation / quyết định áp dụng | Chạm API |
|---|---|---|
| **F-1** | Capability mới `ReadFaults` (`cap:read_faults`) = cả bốn vai trò. Tách khỏi `ReadNetwork` để siết quyền đọc sự cố về sau mà không đụng bản đồ (O-2) | Có |
| **F-2** | Kỹ sư hiện trường thấy **mọi** fault trong xã của mình, không chỉ fault thuộc phiếu được giao — để khỏi báo trùng (BE-41). WO-1 chỉ giới hạn *phiếu* | Có |
| **F-3** | `work_order_id` = phiếu đang giữ fault (`released_at IS NULL`, WO-7), **kể cả** khi người gọi không mở được phiếu đó (WO-1 trả 404). `null` nghĩa là thật sự chưa có phiếu. §5.4 ghi "luôn null tới BE-21" — **hết hiệu lực** | Có |
| **F-4** | `location` = `fault.lat/lng`, thiếu thì lấy điểm của cột (cùng luật với chi tiết WO). `bbox` **tuỳ chọn** ở đây, lọc khoảng số bao hai đầu trên chính điểm đó; không cột geometry, không GIST | Có |
| **F-5** | `data_source` mặc định **ẩn `calibration_rig`** như `/poles`, `/segments`, `/iot-nodes` (§1.6); muốn thấy testbed thì truyền tên | Có |
| **F-6** | `sort` ∈ `priority_score`, `detected_at`, `updated_at`, mỗi cái có thể thêm `-`; `priority_score` null **luôn cuối** cả hai chiều; hoà thì `created_at, length(fault_id), fault_id` **tăng dần** bất kể chiều khoá (khớp mock). `status`, `severity`, `fault_type`, `source_channel`, `data_source` nhận CSV theo tên wire; `pole_id`/`segment_id`/`cluster_id` một giá trị; thêm `commune_id` lặp được (thu hẹp, ngoài phạm vi → 403). Giá trị sai → 400 `VALIDATION_FAILED` kèm `details.allowed` | Có |

**Đối chiếu mock (luxmap_test, 29/09/2026):** 28/28 fault, thứ tự mặc định khớp, 18 khoá khớp từng
trường, 11/11 `work_order_id` khớp. Lệch duy nhất: `fault_status` của FAULT-0003/0007/0011 là
`in_progress` (mock ghi `confirmed`) — đã ghi ở **WO-9**, không phải lệch mới.

**Phải báo:** WP5 (F-1…F-6; `work_order_id` nay có giá trị thật), WP6 (cùng item qua sync bundle sau
này). **Chưa báo ai.**

## Ưu tiên sự cố — Quản lý đặt, hoãn chấm điểm tự động (29/09/2026)

| | |
|---|---|
| **Decision** | Quản lý tự đặt mức ưu tiên của sự cố; hoãn chấm điểm tự động (CV-16). P-2, P-3 đã hiện thực; P-1 chờ nhóm |
| **Decision maker** | Mỹ chốt 29/09/2026 cho P-2 và P-3 (`SELF-SIGNED`). P-1 và cả P-3 chạm việc của WP4/WP5/WP6 → **vẫn nêu ở FW kế tiếp** |
| **Date** | 29/09/2026 |
| **Scope** | Contract §5.4 (thứ tự mặc định, `PATCH /faults`), §5.5; BE-19, BE-33; CV-16, FW-25, FM-25 |

**Căn cứ.** Phiếu v1.4 chỉ nêu ưu tiên ở **phần vấn đề** (dòng 41: *"Repairs are unprioritized… no basis
for treating an unlit school approach or bridge as more urgent"*) và ở tài liệu tham khảo (dòng 335);
phần giải pháp, chức năng, vai trò Quản lý và NFR **không** có chấm điểm ưu tiên. "Cơ sở" để Quản lý
phân biệt đã có trên bản đồ (trạng thái đèn, cụm cả đoạn, `near_sensitive_poi`, `road_class`). Công
thức CV-16 hiện **chưa được viết** ở đâu; các tiêu chí đều là mức chữ nên điểm 0–100 chỉ có tối đa ~16
giá trị khác nhau và trọng số không có đối tác xác nhận (ghi chú CV-16 v2.0).

| Mã | Đề xuất | Ai bị ảnh hưởng | Chạm API |
|---|---|---|---|
| **P-1** | Hoãn chấm điểm tự động. `fault.priority_score` **giữ cột, nullable**, không xoá — CV-16 làm sau được mà không migration | Thịnh (CV-16), Khang (FW-25 tab trọng số), BE-33 (phần trọng số) | Không (giữ hình dạng) |
| **P-2** | Quản lý đặt mức ưu tiên bằng **`severity`** (`low\|medium\|high\|critical`, enum có sẵn) qua `PATCH /faults` — làm ở **BE-19**, có audit | WP5, WP6 | **Có** (§5.4 body PATCH thêm `severity`) |
| **P-3** | Thứ tự mặc định `GET /faults` đổi từ `-priority_score` sang **`-severity`** (hạng `critical > high > medium > low`), cùng mức thì **sự cố cũ trước** (`detected_at` tăng), rồi `created_at, length(fault_id), fault_id`. `sort` nhận thêm `severity` / `-severity`; `-priority_score` vẫn dùng được. **Mỹ chốt 29/09/2026, ĐÃ HIỆN THỰC** — `SELF-SIGNED`, nền tạm: vẫn phải nêu ở FW vì chạm việc của Thịnh, Khang, FM-25. Danh sách **phiếu công việc** giữ nguyên (`created_at` giảm dần) — chưa đổi. ⚠️ `mock-faults.json` đang xếp theo `priority_score`, thứ tự API mặc định nay khác mock | **Có** (§5.4) |

**Làm sau được không:** được. Không bước nào xoá dữ liệu hay cột; bật lại CV-16 = ghi `priority_score`
và trả thứ tự mặc định về như cũ. `severity` do Quản lý đặt vẫn là một tiêu chí dùng được cho công thức.

**Phải báo / đưa ra FW kế tiếp:** Thịnh, Khang, WP6 (FM-25). **Chưa báo.**

## BE-19 — `PATCH /faults/{id}`: Quản lý duyệt sự cố (29/09/2026)

| | |
|---|---|
| **Decision** | Hiện thực `PATCH /faults/{id}` theo §5.4, với các điểm Contract không nói (R-1…R-9) |
| **Decision maker** | **Mỹ chốt 29/09/2026** — theo đề xuất D-1…D-10 ở `.ai/results/BE-19-p1.md`, **đã chỉnh sau review độc lập của Codex CLI** (xem mục "Chốt sau review" trong file đó). Chưa qua FW → `SELF-SIGNED` |
| **Date** | 29/09/2026 |
| **Scope** | BE-19; Contract §2, §3.2, §5.4. Không sửa Contract. Mọi mục chạm API là **nền tạm tới FW kế tiếp** |

| Mã | Quyết định | Chạm API |
|---|---|---|
| **R-1** | Capability mới `ReviewFaults` (`cap:review_faults`) = **chỉ Quản lý** | Có |
| **R-2** | `PATCH` **chỉ** làm `detected → confirmed \| rejected`. `confirmed → in_progress → resolved → verified` hợp lệ ở §3.2 nhưng do **phiếu sửa chữa** lái (WO-2) → ở đây 409 `INVALID_STATE_TRANSITION` kèm `allowed_actions` | Có (thu hẹp §5.4) |
| **R-3** | Sự cố đang bị **phiếu sửa chữa** giữ (liên kết chưa giải phóng, **bất kể** trạng thái phiếu: open/assigned/in_progress/done) → **409 `FAULT_IN_ACTIVE_REPAIR`** (mã mới) kèm `work_order_id`. Phiếu **kiểm tra** không chặn (WO-10) | Có |
| **R-4** | `override_fault_type`: chỉ `lamp_out ↔ lamp_dim`; lưu ở cột **`fault.override_fault_type`**, `fault.fault_type` giữ **nguyên loại kênh báo** (không phải ground truth — v1.4 `dim` = CV + lux). API trả và lọc `fault_type` = `override ?? fault_type`. Đặt về đúng loại gốc = xoá override; `null` = xoá. Loại khác hoặc sự cố không phải lamp → 400 | Có |
| **R-5** | Body thêm **`severity?`** (P-2) — Quản lý đặt mức ưu tiên. `null` → 400 | Có |
| **R-6** | `note` của PATCH lưu vào cột mới **`review_note`** (không ghi đè `note` của người báo); cắt khoảng trắng; rỗng/`null` = xoá; thiếu khoá = giữ | Có |
| **R-7** | Item `GET /faults` và response PATCH thêm **`review_note`** và **`allowed_actions[]`** → **20 khoá**. `allowed_actions` ∈ `confirm, reject, reclassify, set_severity, edit_note`; **rỗng** với mọi vai trò khác Quản lý, với sự cố đóng, và với sự cố bị phiếu sửa chữa giữ. Chỉ mang tính gợi ý: race vẫn có thể ra 409 | Có |
| **R-8** | `fault_status` bắt buộc; gửi **đúng trạng thái hiện tại** = không chuyển, vẫn áp `severity`/`override_fault_type`/`note`. Không đổi gì → 200, **không** audit, **không** đổi `updated_at`. Sửa khi sự cố đã đóng → 409. Chặn "phiếu sửa chữa" áp **trước** mọi thứ khác, kể cả no-op | Có |
| **R-9** | Thứ tự lỗi: 403 capability → 400 body → 404 `FAULT_NOT_FOUND` (không tồn tại **hoặc** ngoài phạm vi) → 409 `FAULT_IN_ACTIVE_REPAIR` → 409 `INVALID_STATE_TRANSITION` → 409 `CONCURRENT_MODIFICATION` | Có |

**Ngoài API (không chạm hình dạng):** `Fault` nay là `IAudited` — **mọi** lần ghi sự cố phải kèm đúng một
audit trong cùng `SaveChanges` (D-R13): quyết định của Quản lý ghi `entity_type = fault`, `action =
confirmed | rejected | details_changed`. Tạo phiếu công việc và `PATCH` sự cố **khoá hàng `fault`**
(`FOR UPDATE`) rồi mới đọc trạng thái để kiểm — chặn race "bác bỏ trong lúc đang tạo phiếu" mà `xmin`
không thấy (Codex phát hiện). Phiếu tạo tiếp (FR-2) vẫn **không** tự lọc sự cố đã bị bác bỏ sau khi
kiểm tra: mặc định mang cả nhóm `fault_present`, gặp sự cố không đủ điều kiện → 409
`FAULT_STATUS_NOT_ELIGIBLE`; Quản lý gửi `fault_ids` để chọn.

**Phải báo:** WP5 (FW-12: 20 khoá, `allowed_actions`, `review_note`, 2 mã lỗi mới, `fault_type` là loại
đã quyết). **Chưa báo.**


## Ảnh bằng chứng — hai chỗ Contract còn hở (30/09/2026)

| | |
|---|---|
| **Decision** | **Chỉ đăng ký, chưa quyết.** Hai chỗ Contract không cho gửi ảnh ở tình huống nó tự nêu. Phát hiện khi rà các tình huống dùng ảnh trong app (thảo luận 30/09/2026) |
| **Decision maker** | **Chưa có.** Cả hai chạm bề mặt API → **ESCALATE ở FW kế tiếp**, không tự chốt, im lặng không phải approve |
| **Date** | 30/09/2026 |
| **Scope** | Contract §5.4 (`POST /faults` — `photo_frame_id`), §5.5 (`POST /work-orders/{id}/evidence` — `kind`); BE-24, BE-41; FM-18, FM-19. Chưa đổi Contract, chưa đổi code |

| Mã | Chỗ hở | Hệ quả | Hướng đề xuất (chưa chốt) | Chạm API |
|---|---|---|---|---|
| **EV-1** | Ảnh của **phiếu kiểm tra** không có `kind` đúng nghĩa. Evidence chỉ nhận `kind=before\|after`; kiểm tra không sửa gì nên không có "trước/sau", chỉ có "đã thấy thế này". `task_kind = inspection` và kết quả `fault_present \| fault_absent \| inconclusive` đã có từ BE-23 (nền tạm), Contract chưa nhắc | App phải gửi ảnh kiểm tra dưới nhãn `before` hoặc `after` — sai nghĩa, và không lọc ra được. Ảnh kiểm tra ban đêm là ứng viên **ground truth** cho lớp `out` và có thể cho `dim` (D-R23) — loại ảnh quan trọng nhất về nghiên cứu lại không có chỗ đúng | Thêm giá trị `kind = observation` (hoặc tên khác), chỉ nhận ở phiếu `inspection`; `before`/`after` chỉ nhận ở phiếu `repair`. Chốt ở Phase 1 **BE-24** | **Có** (§5.5 enum `kind`) |
| **EV-2** | **Báo sự cố tại chỗ không upload được ảnh.** `POST /faults` có `photo_frame_id` — *"ảnh upload trước qua luồng evidence"* — nhưng luồng evidence nằm dưới `/work-orders/{id}/`, còn báo tại chỗ (FM-19) **chưa có phiếu nào**. Theo đặc tả hiện tại không có cách lấy `photo_frame_id` | FM-19 không gửi được ảnh; BE-41 sẽ vấp khi hiện thực. Tên trường còn gây nhầm: `frame` là ảnh **khảo sát** (`SurveyFrame`), không phải ảnh bằng chứng — hai luồng ảnh tách riêng từ BE-11 | Hai hướng: (a) endpoint upload ảnh **không gắn phiếu**, trả ID rồi gửi kèm `POST /faults`; (b) `POST /faults` nhận multipart kèm ảnh. Đổi tên trường cho khỏi lẫn với `SurveyFrame`. Chốt ở Phase 1 **BE-41** | **Có** (§5.4, có thể thêm endpoint) |

**Chung cho cả hai:** ảnh bằng chứng là cho **người xem**, **không** vào dữ liệu chấm của CV — ảnh chụp tự
chỉnh phơi sáng (mẫu thực địa 28/09 tự nhảy ISO 8000), không so sánh được; trạng thái đèn lấy từ video khoá
phơi sáng (D-R24). Byte ảnh vẫn qua API (BE-11 quy tắc 1).

**Phải báo / đưa ra FW kế tiếp:** WP6 (FM-18, FM-19), WP5 (màn chi tiết phiếu). **Chưa báo.**

**EV-1 đã chốt (Mỹ, 04/10/2026) và hiện thực ở BE-24:** thêm `kind = observation`. Phiếu **sửa chữa** nhận `before`
(đèn lúc tới nơi) và `after` (sau khi sửa); phiếu **kiểm tra** chỉ nhận `observation` (đã thấy thế này — kiểm tra không sửa
gì nên không có trước/sau); phiếu khảo sát không nhận ảnh. Sai nhãn → `400 EVIDENCE_KIND_NOT_ALLOWED`.

**EV-3 — mọi loại phiếu đều nhận ảnh (Mỹ, 14/11/2026; SELF-SIGNED, chạm API ⇒ nền tạm tới FW; WP5 / WP6 chưa báo).**
Thay câu "phiếu khảo sát không nhận ảnh" của EV-1: `POST /work-orders/{id}/evidence` nay nhận `observation` cho **mọi phiếu
không sửa chữa** — kiểm tra, **khảo sát**, **cập nhật GPS cột** (`pole_gps_update`). Phiếu sửa chữa giữ `before` / `after`;
loại khác gửi `before` / `after` → `400 EVIDENCE_KIND_NOT_ALLOWED`. Không thêm giá trị enum, không đổi DB (CHECK của
`repair_evidence` không ràng `kind` theo loại phiếu), không đổi luật hoàn thành (chỉ sửa chữa bắt ảnh `after`). Ảnh khảo sát
qua đường này vẫn là ảnh cho **người xem**, không vào dữ liệu chấm CV và không thay video / lux của phiên `/sweeps`.

**EV-4 — ảnh bằng chứng gắn cột tuỳ chọn (Mỹ, 14/11/2026; SELF-SIGNED, chạm API ⇒ nền tạm tới FW; WP5 / WP6 chưa báo).**
Theo quyết định PHA 2 EVIDENCE-POLE (D-1…D-8):

- `POST /work-orders/{id}/evidence` thêm form `pole_id` **tuỳ chọn**; thiếu ⇒ lưu/trả `null`. Không backfill, không suy từ lat/lng.
  `EvidenceItem` thêm `pole_id` nullable ở upload/replay/list, kể cả ảnh sự cố (luôn `null`).
- Cột phải nằm trong **toàn bộ** `WorkOrderPoleService.Targets(id)` (WO-12), **và cùng xã với phiếu** (D-3 phương án A, ngoại lệ
  hẹp hơn Q7/WO-12). Nhận cột chưa có `geom`. Kiểm quyền phiếu trước: `404 WORK_ORDER_NOT_FOUND`; cột không tồn tại/ngoài scope ⇒
  `404 POLE_NOT_FOUND`; cột thấy được nhưng ngoài tập hoặc khác xã phiếu ⇒ `409 POLE_NOT_IN_WORK_ORDER`.
- Kiểm cột trước storage, kiểm lại sau storage trong transaction: đọc qua filter → khoá **phiếu → cột** qua `SELECT 1 … FOR UPDATE`
  → đọc lại LINQ. Không giữ khoá qua upload/decode. Row chỉ lưu sau object; lỗi sau storage có thể để orphan cho đối chiếu kho.
- Mọi đường replay so hai cha + nhãn + `pole_id` **chính xác, kể cả NULL**; khác cột / NULL→cột / cột→NULL ⇒
  `409 IDEMPOTENCY_CONFLICT`. Replay có quyền vẫn được trả trước các kiểm dành cho ảnh mới, kể cả phiếu đã hoàn thành hoặc cột rời tập.
- `GET /work-orders/{id}/evidence?pole_id=` lọc tuỳ chọn **trước count/phân trang**, giữ thứ tự capture hiện tại. Không khớp ⇒ trang
  rỗng, không lookup cột. List/media/replay giữ kiểm quyền cha; FK cùng xã không đòi kiểm scope cột riêng.
- DB: `repair_evidence.pole_id text NULL`, index đầy đủ `ix_repair_evidence_pole_id`, FK ghép **DB-only**
  `(pole_id, commune_id) → pole(pole_id, commune_id)` Restrict, tái dùng `ak_pole_photo_target`; không thêm alternate key EF.
  CHECK `ck_repair_evidence_fault_no_pole`: `fault_id IS NULL OR pole_id IS NULL`. `Down()` từ chối khi còn pole_id khác NULL;
  rollback ứng dụng có thể giữ schema cộng thêm, không xoá liên kết để ép rollback.
- `POST /faults/{id}/photos` **không nhận** `pole_id`, không chép từ fault. Không đổi `/pole-photos`, tập nhãn EV-3, điều kiện ảnh
  `after` khi hoàn thành hay sync bundle/push; mobile giữ pole_id cùng file/UUID trong hàng chờ multipart riêng.

**EV-2 đã chốt (Mỹ, 04/10/2026) và hiện thực ở BE-41:** *tạo sự cố rồi gắn ảnh*. `POST /faults` giữ JSON như Contract; ảnh gửi
sau qua `POST /faults/{fault_id}/photos`. Trên app vẫn là **một form** (chụp ảnh ngay trong form, bấm Gửi một lần); app tự gửi
sự cố trước rồi tải ảnh — mất sóng chỉ làm chậm ảnh, không làm mất báo cáo. Trường `photo_frame_id` **bỏ**: gửi lên → 400.

### BE-24 — ảnh của phiếu công việc (04/10/2026)

**SELF-SIGNED, nền tạm tới FW** (quyết định của Mỹ cùng ngày: thêm `observation`, thêm đường xem ảnh, bắt buộc ảnh `after`).

| Endpoint | Quyền | Ghi chú |
|---|---|---|
| `POST /work-orders/{id}/evidence` | `ExecuteWorkOrders`, **chỉ người được giao**, phiếu **`in_progress`** | multipart: `file` (JPEG theo magic bytes, ≤ 16 MiB; cả request ≤ 17 MiB, quá → `413 UPLOAD_TOO_LARGE`), `kind`, `captured_at` (ISO 8601, có offset thì quy về UTC), `lat`, `lng` — năm field này **bắt buộc**, thiếu → `400 VALIDATION_FAILED`; **`client_op_id` (tuỳ chọn, mới)** — gửi lại cùng khoá trả **200** cùng ảnh, khác phiếu/nhãn/**cột (kể cả NULL)** → `409 IDEMPOTENCY_CONFLICT`; **`pole_id` tuỳ chọn** theo EV-4, cột thuộc phiếu và cùng xã, nhận geom NULL. Mới tạo **201**. OpenAPI khai `required` và 400 / 404 / 409 / 413 / 415 từ 14/11/2026 |
| `GET /work-orders/{id}/evidence` | `ReadWorkOrders` | **Mới.** Phân trang, sắp theo `captured_at`; `pole_id?` lọc trước count/phân trang (EV-4); item `evidence_id, work_order_id, fault_id, pole_id` (nullable), `kind, captured_at, lat, lng, uploaded_by, uploaded_at, thumbnail_url, original_url` |
| `GET /evidence/{evidence_id}/thumbnail`, `…/original` | `ReadWorkOrders` | **Mới.** JPEG qua API, không presigned; ảnh gốc **nguyên byte**. Quyền theo phiếu cha (xã **và** người được giao) → ngoài quyền `404 EVIDENCE_NOT_FOUND`; file mất trong kho `503 STORAGE_OBJECT_MISSING` |

Mã lỗi mới: `400 EVIDENCE_KIND_NOT_ALLOWED`, `409 WORK_ORDER_NOT_IN_PROGRESS`, **`409 AFTER_EVIDENCE_REQUIRED`** — `POST
/work-orders/{id}/complete` của phiếu **sửa chữa** bị từ chối khi chưa có ảnh `after` (ảnh `before` không tính). Phiếu kiểm
tra không bắt buộc ảnh. `415 UNSUPPORTED_IMAGE_FORMAT`, `404 WORK_ORDER_NOT_FOUND` giữ như Contract.
`415 UNSUPPORTED_IMAGE_FORMAT` gồm cả file **bắt đầu như JPEG nhưng không giải mã được** (hỏng, bị cắt ngang) — trước đây ra
500, nay quyết ở `ImagePipeline` nên ảnh khảo sát cũng hưởng. `captured_at` phải là **ngày-giờ ISO 8601 đầy đủ**
(`2026-10-04T13:30:00Z`, có thể kèm offset); thiếu ngày hoặc thiếu giờ → `400 VALIDATION_FAILED`.

⚠️ `allowed_actions` của phiếu vẫn liệt kê `complete` khi chưa có ảnh `after`: FE nên tự khoá nút theo danh sách ảnh (hoặc
xử lý 409). Ảnh bằng chứng **không** vào dữ liệu chấm CV (xem "Chung cho cả hai" ở trên). Bảng `repair_evidence` không
có endpoint sửa/xoá: ảnh là bản ghi của điều đã thấy.

**Phải báo:** WP6 (FM-18: upload, nhãn theo loại phiếu, `client_op_id`, ảnh `after` trước khi báo hoàn thành), WP5 (màn
chi tiết phiếu: danh sách và xem ảnh để nghiệm thu). **Đã báo WP5 và WP6 ngày 04/10/2026** (Mỹ gửi; PR #87 đã merge,
`luxmap_dev` đã migrate). Chờ xác nhận ở FW kế tiếp.

## OPS-SCHEMA — lược đồ đích theo Phiếu v1.4 (01/10/2026)

| | |
|---|---|
| **Decision** | ERD đích và Q1–Q17 ở [`docs/database/erd.md`](database/erd.md). Codex khảo sát (`.ai/results/OPS-SCHEMA-p1.md`, 21 D-item), Claude review độc lập và chốt các mục hai bên cùng chắc; Mỹ quyết mục cả hai không chắc (FX-1) |
| **Decision maker** | Mỹ (FX-1) + Claude theo uỷ quyền (còn lại), 01/10/2026 · `SELF-SIGNED` — mục chạm API **ESCALATE ở FW kế tiếp** |
| **Date** | 01/10/2026 |
| **Scope** | Chỉ lược đồ đích và tài liệu. **Chưa có migration, chưa đổi Contract.** Mỗi bảng mới vào qua Phase 1 của ticket sở hữu |

Các mục chạm bề mặt API — chưa sửa Contract, phải đưa ra FW:

| Mã | Thay đổi | Chạm |
|---|---|---|
| **S-Q12 (FX-1)** | `fixture_type`, `lamp_watt`, `install_date` **nullable khi chưa xác minh**; enum `fixture_type` thêm giá trị cho đèn cao áp sodium (tên giá trị chốt ở ticket). 114 bóng thực địa về NULL. Chọn bởi Mỹ | Contract §1 enum, §5.1 / §5.3.1 hình dạng, FE hiển thị "chưa rõ" |
| **S-Q6** | `work_order.task_kind` thêm `survey`; tuyến của phiếu là danh sách có thứ tự (`work_order_segment`) | §5.5 (đóng FR-1 về hướng) |
| **S-Q13** | Bỏ `ExternalUnit`/SLA khỏi domain model | §3.3 còn nhắc — sửa khi Contract lên version |
| **S-Q10** | Tài nguyên mới `electrical_cabinet` (prefix chốt ở ticket) | Endpoint tài sản mới |
| **S-Q7** | Phiếu khảo sát neo một xã nhưng chứa được tuyến/cột của xã khác trong phạm vi người tạo; kết quả mang xã của cột | Phân quyền đọc kết quả khảo sát (BE-15) |

**Phải báo:** WP5 (FX-1 hiển thị NULL, task_kind survey, tủ điện), WP6 (survey, FX-1), WP4 (bảng khảo sát / detection / registry phiên bản). **Chưa báo.**

## BE-15 Phase 1 — chốt (02/10/2026)

| | |
|---|---|
| **Decision** | D-01…D-15 ở `.ai/results/BE-15-p1.md` §11. Trong đó **D-R28 = A** (proxy streaming, cap tạm 300 MiB/clip, MP4 H.264/H.265, giữ gốc theo D-R16); `lamp_dim` giữ `source_channel = cv` (D-R20 đề xuất); capability mới `ReadSurveys` / `SubmitSurveys` / `ReviewSurveys`; enum `processing_status` (O-4) |
| **Decision maker** | Mỹ chốt 02/10: backend chạy model, duyệt ffmpeg, backend làm ghép cột. Còn lại Claude theo uỷ quyền sau khi đối chiếu Codex · `SELF-SIGNED` |
| **Date** | 02/10/2026 |
| **Scope** | BE-15/16/17; Contract §2 (capability), §5.6 (`GET /sweeps`, O-4), endpoint upload video mới. **Chưa đổi Contract** — ESCALATE ở FW kế tiếp |

**Phải báo:** WP6 (định dạng file thô, sidecar frame, upload clip), WP4 (detector theo frame, CV-05 chuyển sang backend), WP5 (màn
duyệt phiên, coverage). **Đã báo một phần (02/10/2026):** WP5/WP6 nhận phần P2a (xem mục dưới). **WP4 chưa báo** phần frame;
màn duyệt phiên và baseline/phân loại đã báo cả ba bên ngày 04/10/2026 (mục P2c bên dưới).

**Sửa D-05 (02/10/2026, Mỹ chốt, SELF-SIGNED):** đèn CV thấy **ON** mà cột **chưa có baseline** → `fixture_status = normal`,
`luminance_history.baseline_ratio = null` (FE hiển thị "chưa đủ dữ liệu để đánh giá độ sáng"), loại khỏi precision/recall của
`dim` và báo riêng. Thay cho "→ `unknown`": `unknown` giữ đúng nghĩa §3.1 (không được quét tới). Không thêm field, không đổi
enum, nhưng **đổi ý nghĩa giá trị trả về** nên đưa FW. Chi tiết: `.ai/results/BE-15-p1.md` §11 "Sửa D-05".

### BE-15 P2a — bề mặt hiện thực để FW đối chiếu (02/10/2026)

Nền SELF-SIGNED ở mục trên giữ nguyên; chi tiết payload tạm tại
[`survey-ingest-p2a.md`](survey-ingest-p2a.md). Ticket P2a dùng **cột/trường `commune_id` hiện có** làm xã neo
cho `task_kind=survey`, không thêm `anchor_commune_id`; inspection/repair vẫn cấm client gửi commune.
Thêm `segment_ids` ở chi tiết phiếu; sáu operation ingest/read tại `/sweeps`, ba capability đã ghi ở Phase 1.
`processing_status` tách khỏi `status`; `coverage_pct=null`, `frame_count=0` cho tới P2b.
PUT clip/raw trả **200** cho lưu mới và retry; raw cap **10 MiB/file** là giới hạn vận hành tạm của P2a.
Chưa tạo profile/registry hay kiểm codec; cấu hình và mapping frame giữ nguyên file thô để P2b kiểm.
OpenAPI đã xuất lại (PR #69); **văn bản Contract chưa sửa**, sửa khi lên version. **Đã báo WP5 và WP6 ngày 02/10/2026**
(Mỹ gửi): WP5 — phiếu `survey`, `GET /sweeps`, nhãn Swagger; WP6 — luồng thu phiên, giới hạn upload, ns dạng chuỗi, nhãn Swagger,
và xin phiên mẫu thật từ thiết bị (D-06). Chờ phản hồi ở FW kế tiếp.

### BE-15 P2c — duyệt, công bố và baseline (04/10/2026)

**SELF-SIGNED, nền tạm tới FW**, theo task P2c/D-03/05/08/10/12/14 đã duyệt; không sửa Contract hay enum.
Bề mặt mới: `GET /sweeps/{id}/results` (`ReadSurveys`, run thành công mới nhất hoặc `run_id`, trang ≤200),
`POST /sweeps/{id}/review` (`ReviewSurveys`, accept/return, `client_op_id`, `run_id`, `expected_version`,
return bắt buộc note). GET sweep/list thêm `version`. Thumbnail `GET /frames/{frame_id}/thumbnail` hiện thực
đúng JPEG proxy của Contract, kiểm cả parent/assignee/tập xã trước mở object; stub generator đã bỏ,
OpenAPI đã xuất lại sau review. Payload/mã lỗi tại [`survey-ingest-p2a.md`](survey-ingest-p2a.md).

Công bố một transaction, mỗi xã một batch history/status/baseline kèm audit; mỗi fault mới một SaveChanges
và audit `cv` riêng. Sweep cũ hoặc bằng timestamp không đè status và không tạo fault hiện tại (vẫn history).
Gộp lượt theo chất lượng, ON/OFF mâu thuẫn → unknown; không tự đóng sự cố/hoàn thành phiếu.
Baseline tách nguồn/chiều, trung vị, tối thiểu 3 member (cấu hình `SurveyReview:BaselineMinimumMembers`),
mỗi run accepted tối đa một member/chiều; lookup loại mọi baseline chứa member của chính sweep hoặc
không trước thời điểm bắt đầu sweep. Profile/protocol tương thích đầy đủ còn chờ D-05/D-06 + BE-33/34;
worker hiện vẫn chỉ nhận simulated. Không dùng kết quả mô phỏng làm chứng cứ chất lượng thực địa.

**Severity tạm cần WP4/FW xác nhận:** lamp_out Medium, lamp_dim Low; near_sensitive_poi tăng một bậc,
trần High. Cấu hình `SurveyReview:LampOutSeverity` / `LampDimSeverity` (Low/Medium/High).
`priority_score` vẫn null, chờ CV-16; nguồn dim vẫn `cv` theo D-14. Không đặt đây là quy tắc photometric.
**Đã báo WP5, WP6 và WP4 ngày 04/10/2026** (Mỹ gửi; PR #80 và #81 đã merge, `luxmap_dev` đã migrate). Chờ xác nhận ở FW
kế tiếp. Nội dung từng bên:
- **WP5:** màn duyệt (`results`, `published_as`, dòng `not_observed`, trường nullable), body và mã lỗi của `review`,
  `version` trên sweep, thumbnail chạy thật (404/503), hệ quả bản đồ khi chấp nhận, mức nghiêm trọng tạm.
- **WP6:** `version` trên sweep (sinh lại DTO), vòng `awaiting_review → accepted | returned` kèm `note`, phiên đã nộp bất biến
  (khảo sát lại = phiên mới), 503 `STORAGE_OBJECT_MISSING` không retry, đi hết tuyến, baseline cần ≥ 3 lần quét mỗi chiều.
- **WP4:** định nghĩa baseline (≥ 3 member `normal`, theo chiều, theo bóng đang lắp, không tự chấm), ngưỡng `dim` 0,80 và hai
  ca `normal` + `baseline_ratio = null` loại khỏi P/R của `dim`, mức nghiêm trọng tạm, truy vết `origin_observation_id` /
  `detection_model_version`, hạn chế *đèn mờ từ đầu*, và nhắc JSON model (D-07).
Test PostGIS và apply/rollback migration: Claude đã chạy (xem `.ai/results/BE-15-p2c.md`).

**Review P2c vòng 2 (04/10):** R1 chỉ nhận normal làm member; R2 thêm fixture_id FK Restrict trên baseline,
member từ ngày lắp UTC của bóng đang dùng, lookup chỉ dùng baseline cùng bóng hiện tại; không có bóng/ngày
lắp thì không lọc thời gian. R3 adapter đọc object thiếu →503 `STORAGE_OBJECT_MISSING`. R4 results thêm
`published_as`, `is_representative` tính trên mọi lượt của cột trong run, độc lập trang. Không có schema viết
tay cho SurveyResultItem trong generator. Nền SELF-SIGNED giữ nguyên.

**Review P2c vòng 3 (04/10):** phiên công bố `unknown` (`reason_codes = ["not_observed"]`) cho **mọi cột dự kiến**
của run mà xe không đi qua — đúng nghĩa `unknown` của Contract mục 1; trước đó các cột này giữ trạng thái cũ trên bản
đồ. **Hệ quả cho WP5/WP6:** chấp nhận một phiên phủ nửa tuyến làm nửa còn lại thành `unknown`. `GET /sweeps/{id}/results`
liệt kê cả các cột này (đứng sau mọi quan sát); trong `SurveyResultItem`, `observation_id`, `pass_id`, `direction`,
`association_confidence` thành **nullable**. Người duyệt phải có xã của cả cột không quan sát. Trả lại không còn bị
chặn khi cột đã được sửa sau xử lý (`SURVEY_SCOPE_CHANGED` chỉ cho accept). OpenAPI đã xuất lại.

## BE-41 — kỹ sư báo sự cố tại chỗ `POST /faults` (04/10/2026)

| | |
|---|---|
| **Decision** | Hiện thực Contract §5.4 (`POST /faults`) kèm luồng ảnh EV-2. Lệch Contract ở các chỗ dưới đây. **SELF-SIGNED, nền tạm tới FW** |
| **Decision maker** | Mỹ chốt EV-2 (04/10/2026); Claude hiện thực. Chạm bề mặt API → **ESCALATE ở FW kế tiếp** |
| **Date** | 04/10/2026 |
| **Scope** | Contract §2 (capability mới), §5.4 (`POST /faults`), §5.5 (ảnh); FM-19 |

| Mã | Chỗ lệch | Hướng đã làm | Chạm API |
|---|---|---|---|
| **R-1** | Contract §2 không có capability cho việc báo sự cố | **Thêm `ReportFaults` = chỉ `field_engineer`** (CLAUDE.md: sự cố do engine sinh hoặc do Kỹ sư hiện trường báo tại chỗ). Quản lý không báo — họ duyệt | **Có** (ma trận §2) |
| **R-2** | Contract áp cứng `data_source = field` | Có `pole_id` → **lấy `data_source` của cột**; không có cột → `field`. Áp cứng `field` sẽ đếm báo cáo trên cột testbed thành dữ liệu thực địa — đúng lỗi luật tách `data_source` sinh ra để chặn | **Có** (ngữ nghĩa) |
| **R-3** | `photo_frame_id` | **Bỏ** (EV-2): gửi lên → `400 VALIDATION_FAILED`. Ảnh: `POST /faults/{fault_id}/photos` (multipart `file`, `captured_at`, `lat`, `lng`, `client_op_id?`; luôn `observation`; chỉ **người báo**, chỉ khi sự cố còn **mở** — ngoài ra `404 FAULT_NOT_FOUND` / `409 FAULT_NOT_OPEN`), xem: `GET /faults/{fault_id}/photos` (`ReadFaults`), ảnh qua `GET /evidence/{id}/thumbnail\|original` như BE-24 | **Có** |
| **R-4** | Báo cáo gửi từ hàng chờ offline tới muộn | **Thêm `detected_at` tuỳ chọn** (lúc nhìn thấy; mặc định giờ server; tương lai quá 5 phút → 400). Không có nó, giờ nhận bị coi là giờ phát hiện | **Có** (trường mới) |
| **R-5** | `client_op_id` trùng | Cùng người báo → **200** trả sự cố đã tạo (`DUPLICATE_OP` là replay, không phải lỗi); người khác dùng lại khoá → `409 IDEMPOTENCY_CONFLICT` | Không |
| **R-6** | Còn lại theo Contract | `fault_status = detected`, `source_channel = field_report`, `reported_by` = JWT, `severity` mặc định `medium`, chỉ `lamp_out`/`lamp_dim` (`400 FAULT_TYPE_NOT_REPORTABLE`), `note` ≥ 10 ký tự, có cột thì xã/tuyến lấy từ cột (gửi `commune_id` kèm → 400; cột ngoài phạm vi → `404 POLE_NOT_FOUND`), không cột thì bắt buộc `location` (`400 LOCATION_REQUIRED`) và xã lấy từ scope (nhiều xã → phải gửi `commune_id` trong scope). `fixture_id` phải là bóng đang dùng của cột. Response 201 = item như `GET /faults` + `client_op_id` | Không |

Bảng ảnh `repair_evidence` nay nhận **một trong hai cha**: phiếu (`work_order_id`) **hoặc** sự cố (`fault_id`, FK ghép cùng xã);
CHECK một cha và ảnh sự cố luôn `observation`. `EvidenceItem` thêm `fault_id`, `work_order_id` thành nullable. Migration
`AttachPhotosToFaults` — `Down()` từ chối khi đã có ảnh sự cố.

**Phải báo:** WP6 (FM-19: `POST /faults`, luồng một form → gửi sự cố rồi tải ảnh, `detected_at` cho hàng chờ offline,
`photo_frame_id` bỏ), WP5 (sự cố `field_report` có ảnh; `GET /faults/{id}/photos`). **Đã báo WP5 và WP6 ngày 05/10/2026**
(Mỹ gửi; PR #91 đã merge, `luxmap_dev` đã migrate). Chờ xác nhận ở FW kế tiếp.

## BE-20 — chi tiết cột `GET /map/poles/{pole_id}` (04/10/2026)

| | |
|---|---|
| **Decision** | Hiện thực màn chi tiết cột theo Contract §5.1 + `mock-pole-detail.json`, **lệch ở chín chỗ dưới đây** vì nền đã đổi (IoT ở tủ điện, đo sáng bằng lux, baseline theo chiều). **SELF-SIGNED, nền tạm tới FW**; không sửa văn bản Contract hay enum |
| **Decision maker** | Claude hiện thực theo yêu cầu của Mỹ (04/10/2026); chạm bề mặt API → **ESCALATE ở FW kế tiếp** |
| **Date** | 04/10/2026 |
| **Scope** | Contract §5.1 (`GET /poles/{pole_id}`, đã dời `/map/…` ở MAP-1); mock `mock-pole-detail.json`; schema OpenAPI `PoleMapDetail*` (tên tránh trùng `PoleDetail` của BE-12b) |

| Mã | Chỗ lệch | Hướng đã làm | Chạm API |
|---|---|---|---|
| **D-1** | `iot_node` theo cột (drift I-1, I-8) | **Luôn `null`**; khoá giữ. Thiết bị ở tủ điện, không gắn cột | Không (hình dạng giữ) |
| **D-2** | `runtime_history[]` theo cột (I-9: runtime đo theo mạch) | **Luôn `[]`**; khoá giữ. Mock `POLE-0047` vẫn có chuỗi 18 đêm — câu hỏi I-10 cho WP5 còn mở | Không |
| **D-3** | Contract có **một** `luminance_baseline`; P2c dựng baseline **theo chiều đi** | `luminance_baseline` = baseline **mới nhất của bóng đang dùng**; **thêm** `luminance_baselines[]` (mỗi chiều một phần tử, có `direction`). `baseline_value` là **trung vị đỉnh lux tương đối** (mock ghi 1.0); `baseline_window_nights` = số phiên đã duyệt tạo nên giá trị (`member_count`, một phiên ≈ một đêm); `computed_at` = lúc tạo. Baseline dựng trên bóng đã thay **không hiện** | **Có** (trường mới, nghĩa số đổi) |
| **D-4** | `out_threshold_ratio` (mặc định 0.15) | **`null`**: từ Phiếu v1.4 `out` do CV ON/OFF quyết, không phải tỉ lệ lux. `dim_threshold_ratio` lấy từ cấu hình khảo sát (0.80) — BE-33 sẽ quản trị | **Có** (nullable) |
| **D-5** | `luminance_history[]` | Tối đa **30** điểm đã công bố mới nhất, **cũ → mới**; gồm cả điểm `unknown` (cột không quan sát, `baseline_ratio` null). `normalized_luminance` = `baseline_ratio` (mock có baseline 1.0 nên hai số trùng); **thêm** `peak_lux`, `reason_codes[]`. `baseline_ratio` nullable khi chưa có baseline | **Có** (nullable + trường mới) |
| **D-6** | `current_status` / `fixture` luôn là object | Chưa có sweep nào công bố cho cột ⇒ `fixture_status = unknown`, `status_confidence`, `determined_at`, `source_channel` đều `null`; `source_channel` là `cv` khi có dòng trạng thái (chỉ sweep được duyệt mới ghi). `determined_at` = lúc **khảo sát** (không phải lúc duyệt). `fixture = null` khi cột không có bóng đang dùng | **Có** (nullable) |
| **D-7** | `open_faults[]` | Chỉ sự cố mở (`FaultStatusSets.Open`), nặng nhất trước (hạng severity, rồi `priority_score` giảm dần, chưa chấm xuống cuối), tối đa 50. `fault_type` là loại **hiệu lực** (`override ?? fault_type`) | Không |
| **D-8** | `recent_frames[]` | Tối đa **10** frame đại diện của các lượt đã công bố, mới nhất trước, **chỉ frame người gọi mở được** ở `/frames/{id}/thumbnail` (cùng quy tắc quyền, `SurveyMediaAccess`) — URL đã liệt kê thì không 404. **`distance_m` và `heading_deg` luôn `null`**: bảng frame không lưu | **Có** (nullable) |
| **D-9** | Phạm vi | Đọc cột trước: ngoài phạm vi xã ⇒ **404 `POLE_NOT_FOUND`**, giống cột không tồn tại (Contract §7). Không trả `data_source`, `external_ref`, `feeder_id` | Không |

**Phải báo:** WP5 (FW-12/FW-13: biểu đồ lịch sử, đường ngưỡng — `out_threshold_ratio` null nên chỉ vẽ đường dim; baseline theo chiều;
`iot_node`/`runtime_history` rỗng — màn biểu đồ runtime theo cột không còn nguồn), WP6 (FM-17: cùng hình dạng; frame chỉ khi mở được). **Đã báo WP5 và WP6 ngày 04/10/2026** (Mỹ gửi; PR #84 đã merge). Chờ xác nhận ở FW kế tiếp; câu hỏi I-10 (màn runtime theo cột) vẫn chờ WP5 trả lời.

## Dữ liệu thực địa đầu tiên — đèn thật không phải LED (01/10/2026)

| | |
|---|---|
| **Decision** | **Chỉ đăng ký, chưa quyết.** Nạp 114 cột khảo sát ảnh 28/09/2026 vào `luxmap_dev` (COM-001 Phường Long Phước, COM-002 Phường Long Bình, `data_source = field`), bóng đèn gán **giá trị tạm** vì enum không biểu diễn được đèn thật |
| **Decision maker** | Nạp dữ liệu tạm: Mỹ chốt 01/10/2026. FX-1 chạm enum (bề mặt API) → **ESCALATE ở FW kế tiếp** |
| **Date** | 01/10/2026 |
| **Scope** | Contract §1 (`fixture_type`, v1.6 thu hẹp còn `led_road_lamp`), `fixture` trong `luxmap_dev`; nguồn và giá trị tạm ghi ở `img_osm/NGUON.txt` (không vào git) |

| Mã | Chỗ lệch | Hệ quả | Hướng (chưa chốt) | Chạm API |
|---|---|---|---|---|
| **FX-1** | Ảnh thực địa cho thấy **đa số đèn ánh cam — cao áp sodium (HPS)**, một số LED. TP.HCM (trừ Thủ Đức) còn 103.374 bộ HPS năm 2024; Thủ Đức đặt mục tiêu LED toàn bộ đến **2030**. Enum `fixture_type` chỉ còn `led_road_lamp` | 114 bóng đang mang `led_road_lamp` **sai sự thật** cho phần lớn; `lamp_watt = 150` và `install_date = 2020-01-01` là **giá trị bịa để qua NOT NULL**, trông y như số thật trên mọi màn hình | (a) thêm lại giá trị cho đèn cao áp (`hps_road_lamp`?) — đảo một phần quyết định v1.6; (b) giữ enum, đánh dấu bóng "chưa xác minh" bằng cột riêng; (c) cho `lamp_watt` / `install_date` nullable khi chưa biết. Cần chốt **trước khi** FE hiển thị số liệu bóng của xã thật | **Có** (§1 enum, §5.1 `fixture_type` / `lamp_watt`) |

**Phải báo / đưa ra FW kế tiếp:** WP5 (màn tài sản sẽ hiện bóng LED 150 W ngày lắp 2020-01-01 cho cả 114 cột), WP4 (CV ON/OFF trên đèn HPS ánh cam khác LED). **Chưa báo.**

## MAP-1 — endpoint bản đồ dời xuống `/api/v1/map/` (02/10/2026)

| | |
|---|---|
| **Contract v1.7** | §5.1 `GET /poles`, `GET /poles/{pole_id}`; §5.2 `GET /segments`; §5.6 `GET /iot-nodes` |
| **Code** | `GET /map/poles`, `GET /map/poles/{pole_id}` (BE-20, chưa hiện thực), `GET /map/segments`, `GET /map/iot-nodes` |
| **Vì sao** | Gom bốn lớp bản đồ dưới một tiền tố, tách hẳn khỏi `/assets/poles` (kiểm kê, BE-12a); `/poles` trần dễ bị đọc như tài nguyên "cột" chung |
| **Query, response** | Không đổi: vẫn `bbox` bắt buộc, `FeatureCollection`, 413 `BBOX_TOO_LARGE`, cùng `properties` |
| **Ai bị ảnh hưởng** | Không client nào gọi đường cũ: đã soát 11 nhánh `luxmap-web` (02/10/2026) — web còn đọc mock; repo mobile chưa có code gọi API. Không giữ alias đường cũ |
| **Quyết định** | Mỹ yêu cầu, **SELF-SIGNED** — chạm bề mặt API nên chưa ổn định tới FW kế tiếp. Contract text chưa sửa; sửa khi lên version |

**Phải báo:** WP5 (FW-08 bản đồ), WP6 (FM-15). **Đã báo ngày 02/10/2026** (Mỹ gửi, PR #70 đã merge). Chờ xác nhận ở FW kế tiếp.

## `external_ref` — chốt (03/10/2026)

| | |
|---|---|
| **Quyết định** | `external_ref` là **mã vĩnh viễn do nhóm quản lý**: cột thực địa giữ `KS-<ngày>-<giờ chụp>`, tuyến giữ `osm-…`, bộ mock giữ mã mock. Không đổi tên, không ghi đè sau khi đã nạp |
| **Mã của xã** | Nếu xã giao mã kiểm kê (số sơn trên cột…) thì lưu ở cột **riêng** `inventory_code` (nullable, duy nhất trong xã), thêm khi có dữ liệu thật; **không** thay `external_ref`, **không** làm khoá import |
| **Ảnh hưởng FO** | File import cột/tuyến **giữ nguyên `external_ref` cũ** cho cột đã có; cột mới mới được mã mới. Khảo sát ảnh lại phải dùng lại mã cũ (công cụ sẽ được sửa) — nếu không import sẽ tạo cột trùng |
| **Ai ký** | Mỹ (BE1), đóng follow-up D-R10. Không chạm bề mặt API hiện có |


## BE-33a — tài khoản do Quản trị tạo, mời qua email (05/10/2026)

| | |
|---|---|
| **Decision** | Hiện thực D-R11: Quản trị hệ thống tạo tài khoản **không mật khẩu**, hệ thống **gửi email mời** chứa link đặt mật khẩu; gỡ `POST /auth/register`. Đã viết vào **Contract v1.8** (§4.8, §4.9, bảng lỗi, ma trận §2). **SELF-SIGNED, nền tạm tới FW** |
| **Decision maker** | Mỹ chọn hướng email (05/10/2026) và chốt D-1…D-14 (`.ai/results/BE-33a-p1.md`); Claude hiện thực. Chạm bề mặt API → **ESCALATE ở FW kế tiếp** |
| **Date** | 05/10/2026 |
| **Scope** | Contract §2, §4 (bảng lỗi, 4.1, 4.8, 4.9); FW (màn quản trị tài khoản, trang đặt mật khẩu); FM-05 (bỏ màn đăng ký) |

| Mã | Điểm | Hướng đã làm | Chạm API |
|---|---|---|---|
| **A-1** | `POST /auth/register` (DEPRECATED từ v1.7) | **Gỡ.** Gọi vào → `401` như route không tồn tại | **Có — BREAKING đã báo trước** |
| **A-2** | Cách giao mật khẩu cho người mới | **Email mời**, không mật khẩu tạm: link `{WEB_APP_BASE_URL}/set-password?token=…`, 72 giờ, dùng một lần; gửi lại thì link cũ hết hiệu lực | **Có** (endpoint mới) |
| **A-3** | Quên mật khẩu | `POST /auth/password/forgot` luôn `202` cùng body; tài khoản chưa đặt mật khẩu nhận **thư mời mới**, tài khoản khoá không nhận gì; giới hạn 5/15 phút/IP → `429 RATE_LIMITED` | **Có** |
| **A-4** | Đặt mật khẩu | `POST /auth/password/set` → `204`; **thu hồi mọi phiên cũ** (lý do mới `password_reset`) | **Có** |
| **A-5** | Khoá | Thu hồi mọi refresh token (lý do mới `account_locked`); không tự khoá, không khoá / hạ vai trò Quản trị cuối còn đăng nhập được | **Có** (ngữ nghĩa) |
| **A-6** | Gửi mail lỗi | Tài khoản vẫn tạo, `invitation_sent: false`; chưa có outbox / thử lại tự động tới BE-26 (Hangfire) | Không |
| **A-7** | Audit | Thao tác quản trị tài khoản **chỉ ghi log Serilog**, chưa vào `audit_event` (bảng đó bắt buộc `commune_id`). Follow-up cùng capability "system log" của Phiếu | Không |

**Lược đồ:** migration `AdminCreatedAccounts` — `app_user.password_hash` thành nullable, thêm `password_set_at`, CHECK
`ck_app_user_system_wide_scope_matches_role` (phạm vi `*` ⇔ `system_admin`) và `ck_app_user_password_set_together`;
bảng `account_token` (chỉ lưu băm). `luxmap_dev` phải chạy `scripts/cleanup_be12_leftover_accounts.sql` **trước** migration
(14 tài khoản test cũ vi phạm CHECK mới). Hạ tầng: MailKit (NuGet mới), Mailpit trong compose cho dev; biến `SMTP_*`,
`WEB_APP_BASE_URL` bắt buộc lúc khởi động.

**Phải báo:** WP5 (trang `/set-password` đọc `token` từ query rồi gọi `POST /auth/password/set`, gửi
`Referrer-Policy: no-referrer`; màn quản trị tài khoản theo §4.9; nút "quên mật khẩu"), WP6 (bỏ màn đăng ký; nút "quên
mật khẩu" gọi `/auth/password/forgot`, link mở trên trình duyệt). **Đã báo WP5 và WP6 ngày 05/10/2026** (Mỹ gửi; PR #93
đã merge, `luxmap_dev` đã migrate). Chờ xác nhận Contract v1.8 ở FW kế tiếp.

## POLE-NOTE — ghi chú của kỹ sư trên cột (05/10/2026)

| | |
|---|---|
| **Decision** | Thêm một ghi chú tự do cho **mỗi cột** (vị trí), để kỹ sư ghi nơi nhạy cảm gần đó hay lưu ý khác. Đã viết vào **Contract v1.9** (mục 2, 5.3, 5.3.1). **SELF-SIGNED, nền tạm tới FW** |
| **Decision maker** | Mỹ chốt 05/10/2026: Kỹ sư hiện trường + Quản lý ghi; một ghi chú, ghi đè; hiện ở kiểm kê, chi tiết cột trên bản đồ, danh sách cột của phiếu. Chạm bề mặt API → **ESCALATE ở FW kế tiếp** |
| **Scope** | Contract §2 (capability `EditPoleNotes`), §5.3 (endpoint), §5.3.1 (trường `note`); drift BE-20 (`GET /map/poles/{pole_id}` thêm khoá `note`) và WO-12 (`GET /work-orders/{id}/poles` thêm `note`) |

| Mã | Điểm | Hướng đã làm | Chạm API |
|---|---|---|---|
| **N-1** | Ai ghi | Capability mới **`EditPoleNotes`** = Quản lý + Kỹ sư hiện trường, chỉ cho ghi chú; mọi ghi tài sản khác vẫn `ManageAssets` | **Có** (ma trận §2) |
| **N-2** | Đường ghi | Ba đường: `PUT /assets/poles/{poleId}/note` (khoá `note` bắt buộc, `null`/rỗng = xoá, ≤ 1000 ký tự → `200 {pole_id, note}`); form tạo `POST /assets/poles` (`note?`); form sửa `PUT /assets/poles/{poleId}` (`note?`, **vắng = giữ nguyên** dù `PUT` là thay thế toàn phần; gửi lại cùng nội dung không đổi tác giả). ~~Import không đụng~~ → xem N-4 | **Có** (endpoint mới + trường mới ở 2 request) |
| **N-3** | Hình dạng đọc | ~~`note: {text, updated_at, updated_by, updated_by_name} \| null`~~ → **chuỗi \| null** từ N-4, giống nhau ở 3 nơi; **không** đưa vào lớp bản đồ bbox | **Có** (thêm khoá) |
| **N-4** | Người sửa cuối + import (06/10/2026, Mỹ chốt) | Ghi chú là **thuộc tính của tài sản** (đặc điểm khu vực nhạy cảm, lưu ý về cột), và người dùng chủ yếu sửa bằng **import**. Nên: (a) ghi chú **mất tác giả riêng** — `pole.note_updated_by` **đổi tên** thành `updated_by` (giữ giá trị), `note_updated_at` **bị xoá**; (b) **`updated_by`** trên `pole`, `road_segment`, `feeder`, `fixture` = người sửa **gần nhất** bằng form, endpoint ghi chú hay import, cạnh `updated_at`; chỉ đổi khi một giá trị **thật sự đổi** (nạp lại file y hệt hay lưu form không sửa → không đổi; kết quả import thêm **`unchanged`**); (c) cột **`note` tuỳ chọn** trong file `poles`: ô có chữ **ghi đè**, ô trống / thiếu cột **giữ**, import không bao giờ xoá; thay ghi chú **khác nội dung** → `warnings[]` (trường mới, kèm `total_warnings`) **trích nguyên văn ghi chú cũ**; (d) **BREAKING** — `note` đọc ra là **chuỗi \| null** ở 3 nơi (thay object N-3), response `PUT …/note` = `{pole_id, note, updated_at, updated_by, updated_by_name}`, kiểm kê thêm `updated_by` + `updated_by_name` cho cột / tuyến / tủ. Chỉ người gần nhất, **không** lịch sử (lịch sử lượt nạp = bảng `asset_import`, chưa làm). Migration `AssetUpdatedBy`. Contract **v1.12**. Cờ `near_sensitive_poi` vẫn phải bật — hệ thống không đọc chữ trong ghi chú | **Có** (BREAKING `note`; trường mới) |

**Lược đồ:** migration `AddPoleNote` — `pole.note`, `note_updated_by` (FK `app_user`, `Restrict`), `note_updated_at`;
CHECK `ck_pole_note_length` (≤ 1000) và `ck_pole_note_stamp_together`. Module Assets nay tham chiếu Identity (cùng khuôn Faults).

**Phải báo:** WP5 (màn kiểm kê, chi tiết cột: hiện và sửa ghi chú), WP6 (danh sách cột của phiếu: hiện ghi chú; màn sửa ghi chú
cho kỹ sư; đưa vào hàng chờ offline khi làm BE-43). **Chưa báo.** N-4: WP5 (`note` thành chuỗi ở kiểm kê và chi tiết cột; cột "người sửa cuối" từ `updated_by_name`; modal import hiện `unchanged` + `warnings[]`; template `poles.csv` có cột `note`), WP6 (`note` thành chuỗi ở cột của phiếu). **Chưa báo.**

## BE-27 — thông báo trong ứng dụng (05/10/2026)

| | |
|---|---|
| **Decision** | Bảng `notification` + 4 endpoint `/notifications` đọc bằng **polling**; 11 `type`. Đã viết vào **Contract v1.10** (mục 1.2, 2, 5.9). **SELF-SIGNED, nền tạm tới FW** |
| **Decision maker** | Mỹ chốt 05/10/2026: phạm vi (b) + 3 sự kiện phụ (đổi lịch, nghiệm thu, xử lý khảo sát lỗi); server soạn nội dung; D-3…D-8 theo đề xuất `.ai/results/BE-27-p1.md` (đã qua review Codex). Chạm bề mặt API → **ESCALATE ở FW kế tiếp** |
| **Task list** | BE-27 ghi *"chốt tên bảng/entity cùng FE2-Ngọc trước W16"* — tên `notification` và hình dạng item **chưa** được FE2 xác nhận |

| Mã | Điểm | Hướng đã làm | Chạm API |
|---|---|---|---|
| **N-1** | Kênh | Polling (`unread-count` mỗi 30–60 s). Push (Firebase) thêm sau, đọc cùng bảng, API giữ nguyên | **Có** (endpoint mới) |
| **N-2** | Nội dung | Server soạn `title`/`body` tiếng Việt, **chụp lúc xảy ra**; client hiển thị nguyên văn, dùng `type` + `entity_*` để điều hướng | **Có** |
| **N-3** | Người nhận | Không báo người gây ra; "Quản lý của xã" = `manager` đang hoạt động có **đủ mọi xã** của sự kiện; khảo sát trả về báo người **đang** giữ phiếu (+ người quay nếu khác) | Không (luật server) |
| **N-4** | Phạm vi | `notification` mang `commune_id` + `ICommuneScoped`; ai bị chuyển khỏi xã thôi thấy thông báo của xã đó (theo luật 60 phút của token) | **Có** (hành vi) |
| **N-5** | ID | Prefix mới `NTF`, tối thiểu 6 chữ số | **Có** (bảng prefix) |
| **N-6** | Mở sự cố | ~~Không có `GET /faults/{id}`~~ → **ĐÓNG 06/10/2026**: thêm `GET /faults/{fault_id}` (Contract v1.11 §5.4), cùng hình dạng item danh sách, ngoài phạm vi = 404 `FAULT_NOT_FOUND`. SELF-SIGNED, báo WP5/WP6 cùng tin BE-27 | **Có** (endpoint mới) |

**Hoãn (cần BE-26 Hangfire):** `work_order_overdue`, `node_offline`. Sự cố CV sinh lúc Quản lý chấp nhận khảo sát
**không** báo — người duy nhất cần biết chính là người vừa duyệt. Thêm `type` sau là **thêm giá trị enum**: Contract
5.9 đã yêu cầu client không lỗi khi gặp giá trị lạ.

**Phải báo:** WP5 (chuông + danh sách thông báo, polling), WP6 (FM-21: chuông, danh sách, polling khi app mở; push sau).
**Chưa báo.**

## BE-43 — đồng bộ offline `/sync/bundle` + `/sync/push` (06/10/2026)

| | |
|---|---|
| **Decision** | Hiện thực mục 5.8 theo 8 đề xuất D-1…D-8 ở `.ai/results/BE-43-p1.md`, đã viết vào **Contract v1.13** (mục 1.4, 2, 5.8; đóng O-5). **SELF-SIGNED, nền tạm tới FW** |
| **Decision maker** | Mỹ chốt 06/10/2026 "theo 8 đề xuất"; hai câu để ngỏ lấy mặc định: `SyncOffline` = **chỉ `field_engineer`**, thao tác bị bỏ qua **gộp vào `rejected`** (`BLOCKED_BY_EARLIER_OP`). Chạm bề mặt API → **ESCALATE ở FW kế tiếp** |
| **Task list** | BE-43 ghi phụ thuộc **BE-25** (chưa làm). D-2 làm luôn phần "việc của tôi" (gói không `segment_id` = tuyến của phiếu mở của người gọi) — phần gom theo địa lý / lịch trong ngày của BE-25 vẫn còn |

| Mã | Điểm | Hướng đã làm | Chạm API |
|---|---|---|---|
| **S-1** | `since` (D-1) | **Bỏ** — luôn bản chụp đầy đủ theo tuyến; `since` → 400. Delta cần tombstone + tính lại thuộc tính dẫn xuất từ 4 bảng; tuyến lớn nhất trên dev 46 cột | **Có** (bỏ tham số đề xuất) |
| **S-2** | Phạm vi gói (D-2) | `segment_id` lặp ≤ 20; vắng = tuyến của phiếu `assigned`/`in_progress` của người gọi | **Có** |
| **S-3** | Nội dung (D-3) | cột = properties bản đồ + `note`; phiếu dạng **chi tiết** (đề xuất cũ: item); thêm `segment_ids[]`; không lồng cột theo phiếu (WO-12) | **Có** |
| **S-4** | `op_type` (D-4) | 5 loại; ảnh/clip **không** qua push | **Có** |
| **S-5** | Khử trùng lặp (D-5) | `fault_report` / `lux_reading` dùng cột `client_op_id` sẵn có (**chung khoá** với endpoint gốc); 3 loại còn lại → bảng mới **`sync_operation`** (PK `(user_id, client_op_id)`, CASCADE từ `app_user`, chỉ ghi thao tác ĐÃ áp, cùng `SaveChanges` với thao tác) | Không (lược đồ) |
| **S-6** | Giờ thao tác (D-6) | `performed_at?` ở push **và** ở `POST /work-orders/{id}/start` (body tuỳ chọn mới) + `…/complete` | **Có** (trường mới) |
| **S-7** | Kết quả (D-7) | `applied[]{client_op_id, op_type, id, replayed}` / `conflicts[]{…, reason, message, server_state}` / `rejected[]{…, error}` — đề xuất v1.4 chỉ có hai nhóm; 404 tính là conflict; `IDEMPOTENCY_CONFLICT` là rejected | **Có** |
| **S-8** | Ghi chú xung đột (D-8) | `base_note` so theo **nội dung** (ghi chú không còn giờ riêng từ N-4) → `409 NOTE_CHANGED` | **Có** (trường + mã mới) |

**Lược đồ:** migration `AddSyncOperation` (chỉ `CreateTable`; apply → rollback → apply trên `luxmap_test`). Bảng nằm trong `SKIPPED`
của `copy_dev_to_supabase.py`.

**Review Codex (06/10/2026, một lượt + một lượt xác nhận):** hai phát hiện, đã sửa ở commit riêng — (1) `client_op_id` dùng lại giữa hai
*loại* thao tác không bị bắt → nay tra chéo ba nơi giữ khoá; (2) bắt đầu với `performed_at` sớm hơn giờ server rồi báo xong không
`performed_at` lưu được `completed_at < started_at` → nay lấy mốc trước. **Hạn chế đã biết, không sửa:** hai yêu cầu **đồng thời** dùng
chung khoá cho hai loại khác nhau vẫn có thể cùng được áp (lượt tra chéo không nguyên tử với lượt ghi). Mỗi loại vẫn chỉ áp một lần,
nên đây là lỗi client không được báo, không phải ghi đôi; đóng hẳn thì cần một bảng khoá chung cho cả `fault` / `lux_reading`.

**Phải báo:** WP6 (FM-20: toàn bộ mục 5.8; tải ảnh **trước** khi đẩy hàng chờ; `performed_at`; `base_note` lấy từ `poles[].note` của gói;
xử lý ba nhóm kết quả). **Chưa báo.**

## BE-25 — việc đêm nay của kỹ sư, gom theo tuyến (06/10/2026)

| | |
|---|---|
| **Decision** | Hiện thực theo 8 đề xuất A của `.ai/results/BE-25-p1.md` (D-1…D-8), đã viết vào **Contract v1.14** (mục 5.5). **SELF-SIGNED, nền tạm tới FW** |
| **Decision maker** | Mỹ chốt 06/10/2026 "theo bạn đề xuất". Chạm bề mặt API (endpoint mới) → **ESCALATE ở FW kế tiếp** |
| **Task list** | `tasks-backend.csv:28` (W11–W12): *"Mở app thấy đúng việc được gán, gom theo địa lý"* |

| Mã | Điểm | Hướng đã làm | Chạm API |
|---|---|---|---|
| **A-1** | Bề mặt (D-1) | Endpoint mới `GET /work-orders/agenda`, cấu trúc đã gom nhóm, không phân trang; listing giữ nguyên | **Có** (endpoint mới) |
| **A-2** | "Đêm nay" (D-2) | `night_of?`; vắng = giờ `Asia/Ho_Chi_Minh`, **trước 12:00 là đêm hôm trước**. Mốc 12:00 là **tạm** — cấu hình `WorkOrders:Agenda:NightStartsAt` / `TimeZone`, múi giờ sai thì dừng khởi động. FO chốt giờ ca | **Có** |
| **A-3** | Phiếu nào (D-3) | `assigned` + `in_progress` của người đó; `in_progress` luôn có, còn lại trừ phiếu lịch **sau** đêm này (chỉ đếm `upcoming_count`). Cờ `in_progress`, `scheduled_tonight` / `carried_over` / `unscheduled` (tối đa một), `overdue` | **Có** |
| **A-4** | Gom (D-4) | Theo tuyến; `near=lat,lng` → nhóm gần nhất trước, `distance_m` qua `SpatialFunctions.DistanceMeters` (EPSG:3405); không `near` → tuyến theo thứ tự tạo. Vị trí nhóm: điểm tuyến gần `near` nhất / điểm đầu tuyến — **gợi ý dẫn đường, không phải phép đo** (chiếu trên toạ độ đã lưu như WO-12) | **Có** |
| **A-5** | Phiếu nhiều tuyến (D-5) | Xuất hiện **một lần** dưới tuyến đầu (khảo sát: tuyến đầu; còn lại: `segment_id`, rồi tuyến của **cột** mang sự cố theo thứ tự ID — cùng thứ tự WO-12); kèm `segment_ids[]` đầy đủ. Không tuyến nào → nhóm `segment_id = null` theo xã, vị trí của sự cố | **Có** |
| **A-6** | Ai xem (D-6) | `ReadWorkOrders`. Kỹ sư: của mình (`me` / vắng / chính mình); tên người khác → `404 USER_NOT_FOUND`. Vai trò khác: `assigned_to` **bắt buộc**, phải là kỹ sư hiện trường có ≥ 1 xã trong phạm vi người gọi, nếu không `404 USER_NOT_FOUND` | **Có** (dùng thêm mã có sẵn) |
| **A-7** | Chiều đi tuyến khảo sát (D-7) | **Tách ticket riêng** (migration `work_order_segment.direction` + đổi `POST /work-orders`) — trùng P2 của file đề xuất sửa Phiếu và D-FS-01; chốt cùng lúc | Không (ở ticket này) |
| **A-8** | Offline (D-8) | **Không** thêm vào `/sync/bundle`; app gom từ gói theo đúng luật A-3…A-5 | Không |

**Tuyến của xã ngoài phạm vi** (đường liên xã): nhóm giữ `segment_id` (đã có trên sự cố) nhưng `segment_name = null`, `commune_id` và
vị trí lấy từ phiếu — không lộ tên hay hình học tuyến của xã khác (cùng nguyên tắc WO-12).

**Code:** `WorkOrderItem` / `WorkOrderDetail` đổi từ `class` sang `record` để mục agenda mở rộng item bằng copy constructor (khuôn
`SyncPoleProperties` của BE-43) — hình dạng JSON không đổi. Phần dựng item của listing tách thành `WorkOrderService.ItemsAsync`, dùng
chung với agenda. Không migration.

**Review (06/10/2026, Claude tự review sau khi hiện thực):** `night_of=06/10/2026` được trả **200** với `night_of = 2026-06-10` — binder
của framework đọc ngày theo văn hoá bất biến (kiểu Mỹ tháng/ngày). **Cùng lỗi có từ trước** ở `scheduled_from` / `scheduled_to` (BE-23,
đã thử: lọc `06/10/2026` trả phiếu ngày 10/06) và `from` / `to` của lux (BE-42). Sửa chung: `IsoDateQueryModelBinderProvider` chỉ kiểm
**hình dạng** ISO rồi giao lại binder cũ (giữ nguyên nghĩa `DateTime` không `Z` = UTC); sai → `400 VALIDATION_FAILED`. Ghi vào Contract mục 0
(v1.14). Ba điểm còn lại ghi thành câu trong Contract mục 5.5: Quản lý phạm vi một phần thấy agenda thiếu mà không có dấu hiệu;
`distance_m` tới tuyến chứ không tới chỗ cần làm; vị trí phiếu `null` khi tuyến thuộc xã ngoài phạm vi.

**Phải báo:** WP6 (FM màn mở app: endpoint + luật gom để gom offline giống server; `night_of` mặc định theo mốc 12:00 tạm; **mọi** ngày trên
query string phải là ISO), WP5 (lịch của Quản lý: `assigned_to` bắt buộc; lọc `scheduled_from/to` phải gửi `YYYY-MM-DD`). **Chưa báo.**

## BE-15 D-06 — ánh xạ video trên máy thật, dung sai một tick (06/10/2026)

| | |
|---|---|
| **Decision** | Worker nhận PTS đầu/cuối khai lệch PTS thực trong file **tối đa một tick** time base (so số nguyên chính xác `\|lệch\| × den ≤ 10⁹ × num`), thay vì bằng tuyệt đối. Kiểm nhất quán NỘI BỘ của số khai (`Δpts == Δsensor`, `VideoClockMapping.Parse`) **giữ nguyên chặt** |
| **Decision maker** | Mỹ chốt 06/10/2026 ("ok" sau khi Claude báo lỗi lúc soi mẫu WP6). Không chạm bề mặt API — chỉ nới một kiểm tra nội bộ |
| **Lý do** | Mẫu thật đầu tiên của WP6 (`Mobile_Report`, SM-A075F, 02/10): điện thoại ghi PTS encoder theo µs, MP4 lưu tick 1/90000 s ⇒ PTS cuối khai 29 908 732 000 ns, trong file 29 908 733 333 ns. Bằng tuyệt đối thì **mọi** phiên thật hỏng `CLOCK_VIDEO_MAPPING` dù mobile làm đúng |

**Bằng chứng trên clip thật** (chạy một lần bằng test tạm, không đưa file 30 MB vào repo): 9 frame trích trong cửa sổ 14–16 s, ảnh
1080×1920 (cờ xoay −90° được áp), thời điểm điện thoại của từng frame so với `sensor_timestamp_ns` của sidecar lệch −4 556…+4 111 ns.
Ánh xạ affine độ dốc 1 đúng trên máy thật ⇒ **phần ánh xạ của D-06 đã chứng minh**. Cổng `VIDEO_DEVICE_MAPPING_PENDING` **vẫn giữ**: còn D-07
(model thật của WP4) và package mobile theo schema v1.

**Phải báo:** WP6 — `*_pts_ns` khai = `(video_pts_us − video_pts_us frame đầu) × 1000`, lệch trong một tick là hợp lệ; `time_base` khai phải đúng
time base của file (`1/90000`). **Chưa báo** (gộp vào tin phản hồi package đã soạn).

## Quyết định khảo sát 07/10/2026 — sau khi soi mẫu WP6 và mô phỏng khả thi

| | |
|---|---|
| **Decision maker** | Mỹ (Dylan), 07/10/2026, theo đề xuất của Claude. Bằng chứng: `.ai/results/feasibility/` (Pha 1–2, S1/S2), mẫu `Mobile_Report` |
| **Chạm API** | Không — trừ D-R22 (câu chữ Contract, không đổi hình dạng) |

| Mã | Quyết định | Việc kéo theo |
|---|---|---|
| **D-FS-20** | Firmware module lux: **H-Resolution Mode 2, ~8 mẫu/giây, `module_ms` = `millis()` lúc đo, `seq` từng mẫu** (hướng a). Firmware cũ 1 Hz / `module_ms` theo giây: log thật bị `FitClocks` từ chối `CLOCK_QUALITY`, mô phỏng S1 cho **0 đỉnh** ở mọi kịch bản | **Đã báo nhóm IoT (Đạt) 07/10.** `docs/field/BE-15-pilot-drive.md` v3 |
| **D-R22** | `out_threshold_ratio` **giữ trường, luôn `null`**; Contract ghi "không còn dùng để phân loại — Out do CV quyết" (hướng b) | Sửa câu Contract §5.2 ở lần lên version kế tiếp |
| **D-R23** | Ground truth `dim`: **B trước** (tấm lọc ND độ truyền 0,9 / 0,8 / 0,7 trên cột đã có baseline), **A sau** (lux kế tay cùng đêm). B chỉ chứng minh độ nhạy cảm biến + thuật toán, không chứng minh bóng mờ thật — báo cáo phải nói thẳng | **BE phải làm TRƯỚC buổi quay B:** trường khai tấm lọc trong `capture_config` (ví dụ `optical_filter_transmittance`), loại lượt có tấm lọc khỏi baseline, xuất tỉ lệ kỳ vọng. A về sau cần nối `nearest_luminance` (drift 17). A không làm bù được cho đêm đã qua. ⚠️ **D-R31 (29/11):** B còn một tấm khoảng 0,5–0,6, khai ở `protocol` của số đo lux; A chờ giảng viên xác nhận |
| **D-7 / P2 / D-FS-01** | **Không** thêm trường chiều đi khi giao tuyến. Quy trình: **mỗi đêm đi–về trọn tuyến trong một phiên**, camera cố định một bên; ngoại lệ đi một chiều thì chọn chiều để cột cùng phía camera. Lý do: `camera_side` khai cho cả phiên, cột khác phía camera ra `unknown` (`DetectionAssociation.cs:17`); 11/27 tuyến thực địa có cột hai bên | `docs/field/BE-15-pilot-drive.md` v3 (quy trình + lượt 14 đi–về). Câu Phiếu P2 gợi ý: *"the actual travel direction of each pass is recorded; each night the route is surveyed in both directions so that fixtures on both sides of the road are captured"*. Gợi ý chiều tự tính (phía đa số cột) chỉ làm khi có tuyến buộc đi một chiều |
| **D-05** | Baseline **N = 3, trung vị**. Mô phỏng: N 3 → 5 chỉ giảm báo nhầm "mờ" 3,9% → 3,3% (sai số mỗi lượt 10%); độ lặp lại của phép đo mới là yếu tố quyết định | Câu Phiếu gợi ý: *"at least three approved surveys on different nights per pole (pilot default, configurable), so Dim is evaluated from the fourth night"*. ⚠️ **Code hiện đếm theo PHIÊN, không theo ĐÊM** (`SurveyPublicationRules.Members` → `GroupBy(RunId)`): ba phiên trong một đêm đủ baseline. **Duyệt 07/10 (Mỹ):** mỗi đêm tối đa một thành viên (mỗi cột / chiều), baseline chỉ từ đêm trước — hiện thực ở ticket BE-15 follow-up |
| **BE-26** | Hàng đợi job bằng **DB** (khuôn lease của BE-15, D-09), **không** thêm Hangfire | Phase 1 của BE-26 |

**File đề xuất sửa Phiếu** (`docs/registration/FA26SE222_v1.4-change-proposals.md`, untracked) — **ba câu lệch code (D-FS-19) đã sửa
07/10**: P2 không còn nói BE loại lượt sai chiều (BE chỉ so cùng chiều); P5 ghi đúng cấu hình `SurveyReview:BaselineMinimumMembers` và đếm
theo đêm; P6 ghi đúng là BE **không** có sửa ghép cột nào — duyệt chỉ `accept` / `return`.

**Phải báo:** WP6 + FO (quy trình đi–về, `camera_side`, lượt 14), WP4 (D-R23 B→A, N = 3 trung vị). **Chưa báo.**

## BE-28 — thống kê cho dashboard (07/10/2026)

| | |
|---|---|
| **Decision maker** | Mỹ (Dylan), 07/10/2026 — duyệt D-1…D-14 theo đề xuất ở `.ai/results/BE-28-p1.md` |
| **Chạm API** | **Có** — nhóm endpoint mới, Contract chưa có đặc tả. **SELF-SIGNED**, nền tạm tới FW kế tiếp; chưa lên Contract |
| **Consumer** | WP5 — **chưa có màn dashboard nào** (khảo sát `luxmap-web` 07/10), phải dựng màn mới. **Chưa báo** |

| Mã | Quyết định |
|---|---|
| ST-1 | `GET /api/v1/statistics/fixture-status` — đếm cột theo `fixture_status`, mỗi dòng một nhóm. **`data_source` luôn là một chiều nhóm**, không có tổng liên nguồn. Mặc định **loại `calibration_rig`** như bản đồ (§1.6); hỏi đích danh mới có |
| ST-2 | Cột **chưa có dòng `pole_current_status`** đếm vào `unknown` (khớp bản đồ, `MapQueryService`), **và** báo riêng `never_surveyed` — tập con của `unknown`, không phải bucket thứ năm. `normal + dim + out + unknown = pole_count` |
| ST-3 | Mẫu số = mọi cột trong phạm vi, không theo bóng (trạng thái thuộc vị trí cột, BE-09). Chỉ ảnh chụp hiện tại; xu hướng theo thời gian là ticket riêng |
| ST-4 | `GET /api/v1/statistics/repair-timeliness` — chỉ phiếu **`repair`**. "Xong" = `completed_at` (lần `complete` cuối; `return` xoá nó), trạng thái `done` hoặc `verified`. Không đợi `verify` |
| ST-5 | Đúng hạn ⇔ **đêm** của `completed_at` ≤ `due_date` (`WorkOrderAgendaOptions.NightOf`, 12:00 Asia/Ho_Chi_Minh). `from`/`to` cũng là đêm, phải trong 2000-01-01…2099-12-31 (ngoài dải → 400). Mặc định 30 đêm tới đêm nay. `due_date` hiện tại — không sửa được sau khi phiếu xong (`WorkOrderRules.Allows("edit")`) |
| ST-6 | Phiếu không hạn → `no_due_date`, ngoài mẫu số. `on_time_rate = on_time / (on_time + late)`, **tính ở backend**, `null` khi mẫu số 0. `open_overdue` = phiếu `repair` chưa xong có `due_date` < đêm nay |
| ST-7 | Đếm theo **phiếu**, không theo `case_id` (FR-2). **Không tách theo `data_source`** (Mỹ ký): phiếu không mang trường này, thời gian sửa là số vận hành chứ không phải số đo |
| ST-8 | Capability mới **`ReadStatistics`** = `superior`, `manager`, `system_admin`. Không `field_engineer`: `work_order` lọc theo người được giao nên số của họ sẽ khác số thật |
| ST-9 | `group_by`: `commune`, `segment` (fixture-status); `commune` (repair-timeliness). Khoá dòng **luôn có mặt**, `null` khi không nhóm theo chiều đó. Chỉ trả nhóm có dữ liệu. BE-30 thêm giá trị `group_by` mà không đổi hình dạng |
| ST-10 | Xuất CSV để **BE-31**, chung cho mọi báo cáo |
| ST-11 | **STAT-SEGMENT — Mỹ đồng ý 06/11/2026. Cộng thêm / SELF-SIGNED**, nền tạm tới FW kế tiếp, chưa lên Contract: `GET /api/v1/statistics/repair-timeliness` nhận `segment_id` tùy chọn, trim; rỗng / khoảng trắng = không lọc. Lọc theo **`work_order.segment_id`**, như danh sách phiếu: **một phiếu một tuyến** (repair nhiều sự cố lấy tuyến của sự cố ưu tiên cao nhất), NULL không khớp. Áp chung cho `completed / on_time / late / no_due_date` **và `open_overdue`**; query filter xã vẫn áp dụng. Tuyến không tồn tại / không có phiếu → 200, `rows: []`. Không đổi response; `group_by=segment` vẫn 400 (ST-9) |
| ST-12 | **Cộng thêm, SELF-SIGNED (Mỹ + FE, 06/11/2026), nền tạm tới FW:** `GET /api/v1/statistics/work-orders`, capability `ReadStatistics` (ST-8). Đếm **phiếu**, không `case_id`, không `data_source` (ST-7). Query `group_by` CSV: `commune`, `task_kind` (giữ thứ tự nhập; `segment` → 400), `commune_id` lặp và thu hẹp trong scope, `segment_id` trim (rỗng = không lọc). Tuyến khớp `work_order.segment_id` **hoặc** target `work_order_segment` qua EXISTS, mỗi phiếu chỉ đếm một lần trong một truy vấn; survey nhiều tuyến hiện ở từng tuyến, **cộng kết quả các lần gọi theo tuyến có thể đếm lặp**. `from`/`to` ISO DateOnly tùy chọn, lọc **scheduled_date**, bao hai đầu; có một bound thì loại phiếu chưa lên lịch, không bound tính tất cả kể cả NULL, **không cửa sổ mặc định**. Dùng dải ST-5; ngoài dải / from > to → 400 VALIDATION_FAILED kèm details.field. JSON `{as_of, group_by, rows[]}`; mỗi hàng luôn có `commune_id`, `task_kind` (null nếu không nhóm), `open, assigned, in_progress, done, verified, cancelled, total` (tổng sáu số), không label / tổng cấp ngoài. Chỉ nhóm có dữ liệu; không nhóm tối đa một hàng hai khóa null; rỗng → rows: []. Sắp xã theo độ dài rồi chuỗi, task_kind theo repair, inspection, survey. `format=csv` xuất rows theo W-5, cùng tên cột JSON; format khác json/csv → 400 |
| ST-13 | **Cộng thêm / SELF-SIGNED, nền tạm tới FW — Mỹ + FE chốt 06/11/2026 (STAT-CITIZEN).** `GET /api/v1/statistics/citizen-feedback`, capability `ReadStatistics` (ST-8). Đếm **CitizenReport**, không đếm CitizenSubmission. Query `group_by=commune,segment` (CSV, chiều riêng, giá trị khác → 400); `commune_id` lặp, thu hẹp scope; `segment_id` trim, rỗng = không lọc, qua `pole.segment_id`; `data_source` CSV theo nguồn cột **lưu trên báo cáo** (D-5 / ST-1), mặc định loại `calibration_rig`, hỏi đích danh thì có. `from`/`to` ISO date tùy chọn, bao hai đầu theo **night_of**, không cửa sổ mặc định, dải 2000-01-01…2099-12-31; sai dải / from > to → 400 `VALIDATION_FAILED`, `details.field` đúng tên. Response `{as_of, group_by, rows[]}`; `data_source` luôn nhóm đầu, rồi chiều yêu cầu theo thứ tự nhập. Mỗi dòng luôn có `data_source, commune_id, segment_id, pending, accepted, merged, rejected, total, resolution_rate`; khoá không nhóm = null; **khi nhóm segment, segment_id null nghĩa là cột chưa phân tuyến**, vẫn đếm đủ. `total` = tổng bốn trạng thái ≥ 1; **rejected là đã xử lý**, `resolution_rate = (accepted + merged + rejected) / total` dạng số thực 0..1, backend làm tròn 4 chữ số `AwayFromZero`. Chỉ nhóm có dữ liệu, rỗng = `rows: []`; sort enum nguồn, xã theo độ dài/chuỗi, tuyến theo độ dài/chuỗi, null tuyến cuối. `format=csv` theo W-5, chỉ rows, BOM + CRLF; lỗi 400/403/413 như các thống kê khác. Thêm đúng một ProjectReference **Statistics → Citizen**, không vòng, không schema mới. |
| ST-14 | **Cộng thêm / SELF-SIGNED, nền tạm tới FW — Mỹ duyệt D-1…D-12 ngày 26/11/2026 (STAT-CITIZEN-CV, `.ai/results/STAT-CITIZEN-CV-p1.md`).** `GET /api/v1/statistics/citizen-screening`, capability `ReadStatistics` (ST-8): gợi ý CV ON/OFF (PC-8) sàng lọc báo cáo QR cho dashboard Quản lý. **Chỉ đọc `citizen_photo.ai_hint` đã lưu, không chạy model** — gợi ý vẫn chạy khi Quản lý mở báo cáo, nên báo cáo chưa ai mở là `not_analyzed` (chạy lúc nhận là ticket riêng). Query `commune_id` (lặp, thu hẹp scope), `segment_id` (qua `pole.segment_id`, trim), `data_source` (CSV, của cột; mặc định loại `calibration_rig`), `from`/`to` theo **night_of**, bao hai đầu, không cửa sổ mặc định, cùng dải / lỗi như ST-13. **Chỉ JSON**: `format=csv` (hay giá trị khác `json`) → 400 `VALIDATION_FAILED`, `details.field = format` — CSV hàng chờ lấy ở `citizen-feedback`. Response `{as_of, from, to, sources[]}`, **mỗi `data_source` một khối** (ST-1), chỉ nguồn có báo cáo, theo thứ tự enum. Mỗi khối: `reports`, `submissions`, `far_from_pole` (báo cáo có lượt gửi ở xa cột), `by_status{pending, accepted, merged, rejected}`, `by_verdict{cv_off, cv_on, inconclusive, not_analyzed, no_photo}`, `by_claim[]{claim, reports, by_verdict}`, `contradicted`, `agreement{…}`, `by_night[]`, `top_poles[]`, `artifact_versions[]{artifact_version, photos}`. **Kết luận cấp báo cáo** trên ảnh còn giữ: `cv_off` = ≥1 ảnh `lamp_off`, 0 `lamp_on`; `cv_on` = ≥1 `lamp_on`, 0 `lamp_off`; `inconclusive` = đã chạy nhưng toàn `inconclusive` hoặc vừa sáng vừa tắt; `not_analyzed` = có ảnh, chưa ảnh nào chạy; `no_photo`. Năm nhóm rời nhau, cộng = `reports`. **`claim`** (enum mới `lamp_out | lamp_dim | other`) = `lamp_out` nếu có lượt gửi "đèn tắt", không thì `lamp_dim` nếu có "đèn mờ", còn lại `other`. **`contradicted`** (nghi báo nhầm) = `claim = lamp_out` **và** `cv_on`; `lamp_dim` + sáng **không** tính (model không đo độ sáng). **`agreement`**: chỉ báo cáo đã quyết, `claim = lamp_out`, kết luận `cv_off`/`cv_on`; "giữ" = accepted ∪ merged; `decided, cv_off_upheld, cv_off_rejected, cv_on_upheld, cv_on_rejected`, `agreement_rate = (cv_off_upheld + cv_on_rejected) / decided`, `cv_off_upheld_rate`, `cv_on_rejected_rate` — số thực 0..1, 4 chữ số `AwayFromZero`, `null` khi mẫu số 0. Là **mức khớp**, không phải precision / recall. `by_night[]` chỉ đêm có báo cáo, tăng dần: `night_of, reports, cv_off, cv_on, inconclusive, not_analyzed, no_photo, contradicted`. `top_poles[]` tối đa 10: `pole_id, segment_id, reports, submissions, contradicted, last_night_of`, sắp `reports` giảm, `submissions` giảm, rồi `length(pole_id)`, `pole_id`. `artifact_versions[]` sắp số ảnh giảm; kết luận không tách theo phiên bản (> 1 phiên bản = hai model lẫn nhau, web cảnh báo). Không migration, không project reference mới (Statistics → Citizen có từ ST-13). Consumer: WP5 dashboard Quản lý — **chưa báo**  **CCA-1…CCA-6 (02/12/2026) thay ghi chú thời điểm chạy ở trên:** job tự gắn hint cho pending; báo cáo chưa ai mở không còn mặc định `not_analyzed`, ý nghĩa các nhóm giữ nguyên |

## CABINET — trụ / tủ điện tổng thành tài sản riêng (07/10/2026)

| | |
|---|---|
| **Decision** | Trụ / tủ điện tổng là **tài sản** (`electrical_cabinet`, có toạ độ điểm, luôn tồn tại); IoT node là **thiết bị gắn lên trụ**, lắp theo yêu cầu của địa phương nên không trụ nào bắt buộc có. Cùng quan hệ `Pole` / `Fixture` (BE-09). Hiện thực **Q10** của `docs/database/erd.md`, sửa ba điểm của Q10 |
| **Decision maker** | **Mỹ (Dylan)**, 07/10/2026 — đồng ý D-1…D-5 trên đề xuất của Claude; Codex review, cả 5 phát hiện đã áp. D-6 do review thêm, **Mỹ chưa duyệt riêng** |
| **Nguồn** | FE hỏi vì sao `GET /assets/feeders` trả `has_geometry` thay vì toạ độ — `feeder.geom` là LineString **tuyến cáp**, toạ độ tủ chỉ có ở `iot_node.geom` nên trụ không IoT không có chỗ lưu |
| **Chạm API** | **Có** — tài nguyên mới + trường mới trên feeder. **SELF-SIGNED**, nền tạm tới FW kế tiếp; chưa lên Contract, **chưa có code** |
| **Chi tiết** | `.ai/tasks/CABINET.md` (lược đồ, migration, kéo theo) · review `.ai/reviews/CABINET-by-codex.md` |

| Mã | Quyết định | Chạm API |
|---|---|---|
| **CAB-1** | Bảng `electrical_cabinet`: `cabinet_id` prefix **`CAB`**, độ rộng tối thiểu 3 (`CAB-001`), `cabinet_name`, `commune_id`, `external_ref` (partial unique theo xã), **`geom` Point 4326 bắt buộc**, `data_source`. `external_ref` dạng `CAB-HVC-A` không xung đột với ID — không parse nó như ID | Có (§0.2 prefix mới) |
| **CAB-2** | `feeder.cabinet_id` nullable (trụ nào cấp mạch này). `feeder.geom` (LineString) **giữ**, không bỏ | Có |
| **CAB-3** | `iot_node.cabinet_id` **bắt buộc**. ~~Tối đa **một** thiết bị / trụ~~ → **một trụ có 0..n thiết bị** (Mỹ duyệt 14/11/2026, CAB-MN-1 bên dưới). **`iot_node.geom` bỏ**, toạ độ thiết bị = toạ độ trụ. `GET /map/iot-nodes` **giữ nguyên hình dạng** | Không (hình dạng giữ) |
| **CAB-4** | Rơ-le chỉ điều khiển feeder **cùng trụ** với thiết bị. DB (FK ghép qua `feeder_control.cabinet_id NOT NULL`) + service | Không |
| **CAB-5** | ~~Thiết bị **không** gắn lên trụ `data_source = field` (D-R10). DB (FK ghép tới `(cabinet_id, data_source)` + CHECK) + service~~ **GỠ 07/10/2026 (Mỹ): không cần luật này.** Migration `DropFieldCabinetRule` bỏ ba ràng buộc + cột `iot_node.cabinet_data_source`; trụ mang thiết bị đổi sang `field` được. Thiết bị tự nó vẫn không bao giờ `field` (`ck_iot_node_data_source_not_field`) | Không |
| **CAB-6** | `GET /assets/feeders` (list + detail) thêm `cabinet: {cabinet_id, cabinet_name, location{lat,lng}} \| null` — tiền lệ `active_fixture`. `PUT /assets/feeders/{id}`: `cabinet_id` **vắng = giữ**, `null` = tháo — ngoại lệ thứ hai của thay thế toàn phần, khuôn `note` | Có (§5.3.1) |
| **CAB-7** | Nhóm `/assets/cabinets` (CRUD + `POST /assets/import/cabinets`, nạp trụ **trước** feeder, feeder tham chiếu `cabinet_external_ref`); `GET /map/cabinets` (bbox bắt buộc, trụ không IoT cũng hiện) | Có (endpoint mới) |
| **CAB-8** | Hình dạng đọc (Mỹ, 07/10/2026). `GET /assets/cabinets` item: `cabinet_id, external_ref, cabinet_name, commune_id, data_source, location{lat,lng}, feeder_ids[], iot_node_id\|null, updated_at, updated_by, updated_by_name`; chi tiết `{cabinet, geom_wkt, created_at}`; `/map/cabinets` properties `cabinet_id, cabinet_name, commune_id, feeder_ids[], iot_node_id\|null`. `iot_node_id` **trần** — trạng thái thiết bị chỉ ở `/map/iot-nodes` (không hai nguồn sự thật). `feeder_ids[]` tính lúc đọc, **trong phạm vi xã của người gọi**, `[]` khi rỗng | Có (§5.3.1, endpoint mới) |

**Cập nhật 15/11/2026:** hình dạng đọc CAB-8 được mở rộng bằng `iot_node_ids[]` ở **CAB-MN-2**; giữ scalar cũ để tương thích. Ảnh tài sản / `feeders[]` / `power_state` đã công bố vẫn giữ nguyên.

**Hiện thực 07/10/2026** (nhánh `feat/CABINET-electrical-cabinet`, migration `AddElectricalCabinet`; chi tiết + bằng chứng ở
`.ai/results/CABINET-p2.md`). Chốt thêm lúc hiện thực — đều chạm API, cùng nền SELF-SIGNED:

| Mã | Quyết định | Chạm API |
|---|---|---|
| **CAB-9** | Lỗi: feeder đang được thiết bị điều khiển mà đổi / tháo trụ → **409 `ASSET_IN_USE`**, `details` gồm `iot_node_id` + `constraint` (vế "trụ mang thiết bị đổi sang `field`" bỏ cùng CAB-5). Trụ của mạch khác xã với mạch → **409 `CROSS_COMMUNE_REFERENCE`** (`feeder_commune_id`, `cabinet_commune_id`). Không thêm mã lỗi mới | Có (mã lỗi, `details`) |
| **CAB-10** | `POST /assets/feeders` nhận `cabinet_id?` (404 khi trụ không thấy được, 409 khi khác xã). Import: `kind = cabinets`, thứ tự nạp **segments → cabinets → feeders → poles → fixtures**; cột `cabinet_external_ref` tuỳ chọn ở `feeders.csv` | Có |
| **CAB-11** | `GET /map/cabinets` theo đúng luật các lớp bản đồ khác: `bbox` bắt buộc, `commune_id` ngoài phạm vi → 403, `data_source` mặc định **loại `calibration_rig`** (§1.6) | Có |
| **CAB-12** | Migration sinh **một trụ cho mỗi thiết bị đang có** tại đúng toạ độ cũ (`cabinet_name = 'Tủ NODE-00n'`, cùng `data_source`), gắn mạch đang được nó điều khiển vào trụ đó. Bộ mock: `CAB-001…003` ↔ `NODE-001…003` (`external_ref` `DEMO-CAB-00n`). `GET /map/iot-nodes` trả **y hệt** trước | Không (hình dạng giữ) |
| **CAB-13** | `GET /api/v1/assets/poles[/{id}]` (`PoleListItem`, dùng chung cho danh sách và chi tiết) thêm **`cabinet_id`, `cabinet_name`, `cabinet_source`** (09/10, WP5 yêu cầu): tủ của **mạch** của cột, tính lúc đọc qua `feeder.cabinet_id` — cột không lưu tủ. `cabinet_source` là nhãn của liên kết mạch → tủ (TOPO-INFER), tách khỏi `feeder_source`; chuỗi cột → tủ chỉ chắc bằng cả hai nhãn. Cột không có mạch, hoặc mạch không có tủ ⇒ cả ba `null`. Chỉ THÊM trường | Có (thêm trường) |

**Phải báo:** WP5 (trả lời câu hỏi `has_geometry`: toạ độ tủ đến qua `cabinet.location`; màn quản lý trụ mới; lớp bản đồ trụ;
`PUT` feeder vắng `cabinet_id` = giữ), IOT-09 / Đạt (testbed: tạo trụ trước, thiết bị gắn vào trụ, rơ-le mang `cabinet_id`).
**Chưa báo.**

## POLE-SEGMENT-NULL — cột chưa phân tuyến (02/11/2026)

| | |
|---|---|
| **Decision** | Cho phép `pole.segment_id` null = chưa phân tuyến; không dùng tuyến giả, không giao khảo sát, thống kê đếm riêng và thao tác không hỗ trợ phải từ chối rõ. Triển khai tuần tự PR 2a–2e: schema trước, bảo vệ consumer trước khi bật writer |
| **Decision maker** | **Mỹ**, 02/11/2026 — chấp nhận D-1…D-14 của Phase 1 đã review |
| **Chạm API** | **Có** |
| **Nền** | **SELF-SIGNED**, nền tạm tới FW; chưa hợp nhất Contract |

**API ĐỌC có hiệu lực từ PR 2b–2d; API GHI (tạo / sửa / nhập cột chưa tuyến) có hiệu lực từ PR 2e.** PR 2a chỉ nới schema/entity (POST/PUT/import vẫn bắt buộc tuyến cho tới 2e); 2b bảo vệ nghiệp vụ; 2c các bề mặt đọc; 2d sync; 2e bật writer.

**PR 2b đã làm:** D-1, D-5, D-7, D-8 (khảo sát); D-14 chưa dùng. `WorkOrderPole.segment_id` / `position` nullable;
POST/PUT/import vẫn bắt buộc tuyến. Đã review và chạy test độc lập (03/11/2026).

**PR 2c đã làm: D-3, D-6, D-9, D-10, D-14** (03/11/2026, đã review và chạy test độc lập).
Các quan hệ cột → tuyến ở inventory/topology list, map/detail, warranty và citizen/QR trả JSON null khi chưa tuyến;
QR vẫn hợp lệ. `FixtureStatusRow.unassigned_segment_pole_count` đếm riêng cột chưa tuyến, nhóm segment null đứng cuối
trong cùng nguồn/xã; CSV thêm cột đếm ở cuối. Lighting lọc null khỏi `affected_segment_ids`, thêm
`unassigned_segment_pole_count` vào preview và kết quả tạo mới; **không lưu bền**, đọc lại/replay request trả null.
Cabinet topology gặp cột chưa tuyến trả **409 `POLE_SEGMENT_REQUIRED`**, details có `operation: "cabinet_topology"`,
`pole_ids` tối đa 100 theo `created_at, length(pole_id), pole_id`, `pole_count` là tổng.
`SyncPoleProperties.segment_id` nullable theo lớp cha `PoleProperties`; **logic/scope bundle giữ nguyên, thuộc PR 2d**.
OpenAPI chỉ nới quan hệ đọc cột → tuyến, không nới PK tuyến, phần tử `segment_ids[]` hay request POST/PUT/import.

**PR 2d đã làm: D-4** (03/11/2026, đã chạy test độc lập; Codex hết hạn mức nên review bằng profile `river`). `GET /sync/bundle` **mặc định** (không `segment_id`) kèm các cột
chưa tuyến mà phiếu mở của kỹ sư còn giữ sự cố (`work_order_fault.released_at IS NULL` **và** phiếu `assigned`/`in_progress` — phiếu `done` giữ liên kết nhưng không còn trong gói), cùng phiếu đó
và các sự cố MỞ trên những cột đó (như với cột trên tuyến: kể cả sự cố do phiếu người khác giữ, `active_work_order_id` cho biết ai); cột chưa tuyến có `properties.segment_id: null`.
Không kéo mọi cột chưa tuyến của xã; `segment_ids[]` không bao giờ có `null` (một phiếu chỉ có việc ở cột chưa tuyến vẫn ra gói với `segment_ids: []`); gói **nêu tuyến** chỉ đúng các tuyến ấy.
**Không thêm trường metadata mới:** gói vẫn là bản chụp đầy đủ, client thay cache; cột được gán tuyến thì lần sau nằm dưới tuyến, phiếu đổi người/đóng thì cột rời gói.
**Chờ WP6 xác nhận (D-20)** quy tắc thay cache (cột `segment_id: null` thay cùng phần còn lại) trước khi coi D-4 xong với client. `/sync/push` không đổi hành vi (đã THÊM test: `fault_report` cho cột chưa tuyến vào bình thường và replay đúng).

**PR 2e đã làm: D-2, D-11** (03/11/2026; Codex hết hạn mức nên Claude viết, review bằng profile `river`). NÚT BẬT: `POST /assets/poles` nhận `segment_id` vắng hoặc `null` ⇒ cột chưa tuyến (chuỗi rỗng/trắng vẫn 400, mã không tồn tại vẫn 404).
`PUT /assets/poles/{id}`: khoá `segment_id` **vẫn bắt buộc** (thiếu ⇒ 400 `VALIDATION_FAILED`, `details.field = segment_id`) nhưng nhận `null` rõ ràng — cách DUY NHẤT tháo cột khỏi tuyến; client cũ gửi chuỗi vẫn chạy. Import (`poles.csv` / `.geojson`): `segment_external_ref` **không còn bắt buộc** ở header;
ô trống/vắng ⇒ cột mới chưa tuyến, cột đã có GIỮ tuyến; mã điền mà không khớp vẫn là lỗi dòng. `GET /assets/poles?unassigned_segment=true` (lọc trước tổng và phân trang; `false` = không lọc; giá trị khác bool ⇒ 400; không đổi nghĩa `feeders/poles?unassigned=true`).
OpenAPI: `CreatePoleRequest.segment_id` thành tuỳ chọn, `UpdatePoleRequest.segment_id` `nullable` + vẫn trong `required`, thêm query `unassigned_segment`. **Chạm `luxmap-v1.json` (CODEOWNERS).** Mock giữ nguyên (D-11 A); thêm ví dụ cột chưa tuyến vào `docs/templates/poles.example.csv`, sửa cảnh báo "ô bắt buộc" của `photos_to_poles.py`.
**Phải báo WP5** (form tạo / sửa cột: tuyến tuỳ chọn, nút "bỏ tuyến" gửi `null`, bộ lọc "chưa phân tuyến", mã `POLE_SEGMENT_REQUIRED` ở sơ đồ nhánh), **WP4** (cột chưa tuyến không vào khảo sát; không suy tuyến), **WP6** (quy tắc thay cache của gói offline — đoạn PR 2d, mục D-20). **Chưa báo.**

| Mã | Quyết định |
|---|---|
| D-1 | Phiếu inspection/repair: vẫn hiện cột mang sự cố của phiếu; cột chưa tuyến có `segment_id: null`, `position: null`, xếp nhóm cuối theo `created_at, length(pole_id), pole_id`. **Chặn `null == null`** ở `WorkOrderPoleService.Targets` (`w.SegmentId == p.SegmentId`). Cùng predicate cho danh sách và ảnh. Survey không nhận cột chưa tuyến |
| D-2 | POST: vắng hoặc `null` = chưa tuyến. PUT: vẫn bắt buộc có key `segment_id` nhưng nhận `null` rõ ràng. Import: ô trống ở cột MỚI = null; ô trống/thiếu cột ở cột ĐÃ CÓ = giữ tuyến; muốn tháo tuyến dùng PUT `null`. Header `segment_external_ref` optional. Bộ lọc `unassigned_segment=true` trên `GET /assets/poles` (không đổi nghĩa `unassigned` của feeder). `segment_external_ref` có giá trị nhưng không khớp → VẪN lỗi dòng, không rơi về null |
| D-3 | `GET /map/cabinets/{id}/topology`: có cột chưa tuyến → từ chối kèm `pole_ids` (không bịa cạnh) |
| D-4 | `GET /sync/bundle` mặc định gồm cả cột / sự cố / phiếu chưa tuyến của phiếu mở được giao; không kéo mọi cột chưa tuyến của xã; không thêm `null` vào `segment_ids[]`; metadata scope + eviction chốt với WP6 |
| D-5 | Dời cột chưa tuyến: cho phép, không đo hành lang, audit không dựng `segment_distance` giả |
| D-6 | `segment_name: null` (FE tự hiện "Chưa phân tuyến"); `PublicQrInfo` cũng null, QR không bị coi là invalid |
| D-7 | Gán / tháo tuyến chỉ đổi cột; fault, history, cluster, snapshot cũ giữ nguyên |
| D-8 | Cột chưa tuyến không thuộc target khảo sát; cluster nhận cột chưa tuyến → từ chối, không nới `fault_cluster` |
| D-9 | Thống kê: nhóm chưa tuyến riêng + số đếm riêng; không gộp vào tuyến khác hay `out`; không thêm giá trị enum |
| D-10 | Lighting: lọc `null` khỏi `affected_segment_ids`; thêm đếm cột chưa tuyến bị ảnh hưởng; `uncontrollable_pole_count` không tăng vì chưa tuyến |
| D-11 | Giữ mock cũ; thêm ví dụ/fixture chưa tuyến riêng; sửa cảnh báo "bắt buộc" của `photos_to_poles.py` |
| D-12 | `Down()`: từ chối khi còn `pole.segment_id IS NULL` (preflight + `SET NOT NULL` trong transaction); không xoá/gán/default ngầm |
| D-13 | Chưa thêm `segment_source` |
| D-14 | 400 `VALIDATION_FAILED` cho input sai; 409 với mã mới **`POLE_SEGMENT_REQUIRED`** (`details.pole_ids` + thao tác bị chặn) cho trạng thái chưa tuyến. Không trả 404 như thể cột không tồn tại |

**Phải báo:** WP5 (form, bộ lọc, nullable model, map/QR/topology/thống kê/lighting và lỗi);
WP6 (nullable model, phiếu/ảnh, bundle scope + eviction/cache — xác nhận trước merge PR 2d);
WP4 (target khảo sát/cluster không nhận cột chưa tuyến; giữ snapshot/sự kiện cũ, không suy tuyến).
**Chưa báo.**

## TOPO-INFER — nhãn nguồn gốc cho topology + sơ đồ nhánh của trụ (07/10/2026)

| | |
|---|---|
| **Decision** | Topology ngoài thực địa được **suy luận công khai, có gắn nhãn** — không giấu, không đoán ngầm. Mỗi quan hệ cột → mạch và mạch → trụ mang `verified \| inferred`; bản đồ vẽ sơ đồ nhánh từ dữ liệu backend; nhãn hiện ở tooltip (TI-7). Nền: phương án A của FEEDER-SCOPE |
| **Decision maker** | **Mỹ (Dylan)**, 07/10/2026 — đồng ý D-1…D-10 của `.ai/results/TOPO-INFER-p1.md` (đã qua review Codex, 8/8 phát hiện áp) |
| **Chạm API** | **Có.** SELF-SIGNED, nền tạm tới FW; chưa lên Contract |

| Mã | Quyết định | Chạm API |
|---|---|---|
| **TI-1** | Enum mới **`topology_source : verified \| inferred`**. `pole.feeder_source` (cặp với `feeder_id`) và `feeder.cabinet_source` (cặp với `cabinet_id`); CHECK: nhãn null ⇔ quan hệ null. Backfill mọi quan hệ đang có → `inferred` | Có (enum mới) |
| **TI-2** | Luật ghi: nhãn vắng + quan hệ không đổi → **giữ**; quan hệ đổi / gắn mới → **`inferred`**; tháo quan hệ → xoá nhãn (gửi kèm `null` cũng được); `null` **khi quan hệ còn** hay sai kiểu → **400**; nhãn có giá trị kèm quan hệ null → **400**. Không đường nào tự nhận `verified`. Ghi **theo cặp** (cả hai cột trong cùng UPDATE) | Có |
| **TI-3** | `feeder_source` trên `POST/PUT /assets/poles`, `PUT /assets/poles/{id}/feeder`, import cột; `cabinet_source` trên `POST/PUT /assets/feeders`, import feeder. Đọc: `PoleListItem`, `TopologyPole` (+`feeder_source`), `FeederListItem.cabinet` (+`cabinet_source`). **Không** thêm vào `/map/poles` | Có |
| **TI-4** | `GET /api/v1/map/cabinets/{cabinetId}/topology` — `FeatureCollection` của `LineString`, **mỗi feature một cạnh**: `feeder_id, segment_id, branch, order, from_id, to_pole_id, feeder_source`. Nhánh theo (mạch, tuyến) và hai phía trụ, thứ tự dọc đường kiểu WO-12; cạnh đầu lấy nhãn thấp hơn của hai quan hệ. Không phát khoảng cách | Có (endpoint mới) |
| **TI-5** | Quản lý (`ManageAssets`) đặt nhãn; không lưu "ai xác minh, lúc nào" (`updated_by` không phải dấu xác minh) | Không |
| **TI-6** | Chặn trộn cột `field` với trụ không-`field` (D-7) và script đề xuất quan hệ suy luận (D-8): **ticket riêng** | — |
| **TI-7** | **Hiển thị (Mỹ, 08/10/2026):** mọi cạnh vẽ **cùng một kiểu nét** — không phân biệt nét đứt / nét liền. Nhãn `feeder_source` **giữ trong dữ liệu** và FE hiện ở **tooltip** của cạnh (*"Quan hệ suy luận từ khảo sát, chưa xác minh"* / *"Đã xác minh"*), kèm dòng chú giải *"Sơ đồ logic, không phải tuyến cáp"*. Backend không đổi | Không (chỉ cách FE trình bày) |

**Phải báo:** WP5 (vẽ từ `/map/cabinets/{id}/topology`, bỏ chia đều trong `useElectricalCascade`; nhãn trên form cột / mạch). **Chưa báo.**

## LIGHT-CTRL — điều khiển ON / OFF / AUTO trên testbed + đăng ký thiết bị (08/10/2026)

| | |
|---|---|
| **Decision** | Hiện thực D-R7: lệnh theo rơ-le, chỉ thiết bị `supports_remote_control`, mọi lệnh audit; đăng ký thiết bị + rơ-le + bí mật qua API (phần BE-34). Chi tiết `.ai/results/LIGHT-CTRL-p1.md` |
| **Decision maker** | **Claude + Codex theo uỷ quyền của Mỹ** (08/10/2026: *"tham khảo cùng với codex và đưa ra quyết định"*). D-1…D-10 chốt; Codex đề nghị đổi D-1, D-4, D-10 và tách D-7 — đều nhận · `SELF-SIGNED` |
| **Chạm API** | **Có** — nhóm endpoint mới + kênh xác thực thiết bị. Nền tạm tới FW; **chưa có code** |

| Mã | Quyết định | Chạm API |
|---|---|---|
| **LC-1** | **Dịch vụ lệnh không phụ thuộc kênh truyền**; adapter đầu tiên là **poll HTTPS** (2–5 s). Kênh cuối cùng chờ Đạt (HTTP hay MQTT); MQTT QoS không thay ACK nghiệp vụ | Có |
| **LC-2** | Scheme `Device` + policy `DeviceOnly` (không `[AllowAnonymous]`): bí mật 32 byte base64url, lưu SHA-256, so `FixedTimeEquals`, header `Device <node_id>.<secret>`; principal mang đúng xã của thiết bị, không `role`; lọc thêm theo `node_id`. Không ghi bí mật vào log | Có (kênh mới) |
| **LC-3** | `lighting_request` (một lần bấm, `client_op_id` + hash) + `lighting_command` (một dòng mỗi rơ-le, prefix `CMD` tối thiểu 6 chữ số, ảnh chụp node / relay / feeder / cabinet / data_source — **không** FK tới `feeder_control`) | Có |
| **LC-4** | Vòng đời `pending → delivered → applied \| failed`, `expired` (60 s, không retry), `superseded` (lệnh mới / rơ-le nối lại). Khoá hàng `iot_node`; poll giao lại lệnh còn hạn cùng ID | Có |
| **LC-5** | **`seq` do server cấp**; thiết bị lưu `seq` đã thực thi mỗi rơ-le (flash), bỏ lệnh cũ; server chỉ đổi `feeder_control.control_mode` khi `seq` > `mode_seq` | Có (hợp đồng thiết bị) |
| **LC-6** | Audit: thêm actor `System`, entity `LightingRequest` / `LightingCommand`, các action; đúng một event mỗi `SaveChanges` (bảng 3.5) | Không |
| **LC-7** | Quyền: gửi = `ControlLighting` (Quản lý); xem = `ReadNetwork`; đăng ký / rơ-le / bí mật = `ManageAssets` (Quản lý). Theo tuyến: gửi phần điều khiển được, `excluded[]` kèm lý do; 409 chỉ khi không còn rơ-le nào | Có |
| **LC-8** | Pilot **không** chống replay ở tầng xác thực (HTTPS + bí mật riêng + TTL + dedup + `seq`) — ghi rõ giới hạn khi bảo vệ | — |
| **LC-9** | Phase 2 **hai PR**: 2a đăng ký thiết bị + rơ-le + bí mật + scheme `Device`; 2b lệnh | — |
| **LC-13** | **Bỏ ba route `/lighting/*` (Mỹ chốt 16/11/2026).** `GET /lighting/preview`, `POST /lighting/commands`, `GET /lighting/commands` bị xoá: web (`origin/dev` d34e782) gửi lệnh qua `POST /iot/nodes/{nodeId}/command` và đọc lịch sử qua `GET /iot/nodes/{nodeId}/command/history` (`ControlLighting` / LC-7 giữ nguyên trên endpoint mới); mobile và mọi nhánh web đang mở không gọi ba route này. Phần `/lighting/*` của LC-11 hết hiệu lực. **Chỉ bỏ route:** kênh thiết bị (`/device/commands`, MQTT LC-12), `LightingCommandService.CreateAsync`, bảng `lighting_request` / `lighting_command` và migration **giữ nguyên** — từ nay không còn đường HTTP nào sinh lệnh mới vào kênh cũ, test vẫn đi qua service. Gỡ cả kênh cũ (kèm migration xoá bảng) là ticket riêng | **Có** (xoá endpoint) — ESCALATE ở review, **báo WP5 và Đạt** |
| **LC-12** | **Kênh thiết bị = MQTT** (Mỹ chốt 08/10, thay hướng "poll HTTPS trước" của LC-1; chi tiết `.ai/results/LIGHT-CTRL-MQTT-p1.md`, Claude + Codex theo uỷ quyền). **EMQX một node**; xác thực bằng callback HTTP về backend trên `iot_node.credential_hash` (DB là nguồn duy nhất; `username = client_id = node_id`, `password` = bí mật LC-2); ACL file mặc định deny, mỗi thiết bị chỉ topic của chính nó. Gốc `luxmap/v1/nodes/{node_id}`: `relays/{relay_no}/command` (server → thiết bị, QoS 1, **không retained**, gửi lại mỗi 2 s tới khi đóng), `receipt` (⇒ `delivered` = **thiết bị đã nhận**, không phải PUBACK), `ack` (`{seq, result, reported_mode, error?}`, gửi lại tới khi có `reply`), `reply`, `heartbeat` (30 s ⇒ `last_report_at`), `status` (LWT), `telemetry` (IOT-09). JSON `schema_version: 1`, ≤ 4 KiB. Chưa có giờ SNTP ⇒ không thực thi lệnh. `Lighting:Channel = mqtt \| http` — endpoint `/device/commands` (LC-11) giữ làm dự phòng, tắt khi chạy MQTT. **API của người dùng không đổi** | Có — hợp đồng firmware (báo **Đạt**); WP5 không đổi |
| **LC-11** | **Hình dạng lệnh (2b, hiện thực 08/10).** `GET /lighting/preview?feeder_id=\|segment_id=` → `{target_kind, target_id, targets[]{node_id, relay_no, feeder_id, cabinet_id}, excluded[]{feeder_id, node_id?, relay_no?, reason: not_wired \| remote_control_unsupported \| no_credential}, affected_segment_ids[], uncontrollable_pole_count}`. `POST /lighting/commands` → **202** `{request_id, client_op_id, target_kind, target_id, mode, requested_by, requested_at, commands[], excluded[], affected_segment_ids[], uncontrollable_pole_count}`; `commands[]` = `{command_id, request_id, seq, node_id, relay_no, feeder_id, cabinet_id, data_source, requested_mode, status, created_at, expires_at, delivered_at, completed_at, reported_mode, error}` (cũng là item của `GET /lighting/commands`, sắp `seq` giảm dần). Thiết bị: `GET /device/commands` → `{server_time, commands[]{command_id, seq, relay_no, mode, expires_at}}`; `POST /device/commands/{id}/ack` `{seq, result: applied \| failed, reported_mode?, error?}` → `{command_id, status}`. **Lệch đặc tả 3.6/3.7, chủ ý:** (a) cùng `client_op_id` khác nội dung → **409 `IDEMPOTENCY_CONFLICT`** (khuôn survey / evidence), **không** `DUPLICATE_OP` — mã đó là mã 200; (b) poll trả **object** có `server_time` (thiết bị không RTC vẫn so được `expires_at`), không phải mảng trần; (c) mã mới `NO_CONTROLLABLE_RELAY`, `LIGHTING_TARGET_CHANGED` (dây nối đổi giữa lúc bấm), `COMMAND_NOT_FOUND`, `COMMAND_CLOSED`, `COMMAND_NOT_DELIVERED` (ACK trước khi lấy lệnh); (d) audit thêm action **`reported`** cho ACK trên lệnh đã đóng — 3.4 đòi "lưu vào lịch sử" mà không nêu action; (e) bị thay **do lần bấm mới** ghi trong event của lần bấm (`superseded[]`), bị thay **do tháo / nối rơ-le** ghi event riêng trên lệnh (đúng bảng 3.5); (f) **thêm** so với 3.4: tắt `supports_remote_control` thay mọi lệnh đang mở, và chế độ chỉ ghi khi chưa có lệnh mới hơn được giao cho rơ-le (Codex review) | Có (endpoint mới, mã lỗi mới) — **báo WP5 và Đạt** |
| **LC-10** | **Hình dạng đăng ký (2a, hiện thực 08/10):** `GET /assets/iot-nodes[/{id}]` → `node_id, cabinet_id, commune_id, node_role, data_source, supports_remote_control, has_credential, credential_set_at, last_report_at, relays[]{relay_no, feeder_id, control_mode, mode_reported_at}, updated_at` — **không** bí mật, **không** `node_status` (ở `/map/iot-nodes`). `POST` `{cabinet_id, data_source, supports_remote_control}` (xã lấy từ trụ, 409 khi trụ đã có thiết bị); `PUT` `{data_source, supports_remote_control}`; `PUT …/relays/{relay_no}` `{feeder_id \| null}` khoá bắt buộc, `relay_no` 1…32, mạch khác trụ → **409 `FEEDER_NOT_IN_CABINET`** (mã mới), mạch đã có rơ-le khác → 409 `ASSET_IN_USE`; `POST …/credential` → `{node_id, secret, credential_set_at}` đúng một lần | Có (endpoint mới, mã lỗi mới) |

**Phải báo:** Đạt (hợp đồng firmware: `command_id`, `seq` lưu flash, `expires_at`, ACK sau thực thi; câu hỏi HTTP / MQTT), WP5 (thay
nút ON/OFF mô phỏng ở `GisDrawerPanel.tsx:740` bằng preview → gửi → chờ ACK; không dùng `fault` cho tắt cưỡng chế). **Chưa báo.**

## AI-1 — model YOLO ON / OFF trong backend (08/10/2026, PR #118 làm lại sau review)

Người quyết: **Mỹ** chọn hướng (giữ endpoint có đăng nhập, model trong git tạm, PR mới thay #118); review cùng Codex. **SELF-SIGNED.**

| Mã | Quyết định | Chạm API |
|---|---|---|
| **AI-1** | `POST /api/v1/ai/detect` (multipart, trường `image`) → `{model_version, width, height, count, detections[]{class_id, class_name: normal \| out, confidence, bounding_box{x1, y1, x2, y2, width, height}}}` — **response superseded by AI-DAYNIGHT**; bbox **pixel** của ảnh đã xoay theo EXIF. Chỉ **Quản lý** (`ReviewSurveys`); JPEG theo magic bytes, khác → **415 `UNSUPPORTED_IMAGE_FORMAT`**; thiếu file → 400; > 40 MP → 400. Route không phiên bản `/api/ai/...` của #118 **bỏ**. Endpoint chỉ để thử model bằng tay — **không ghi gì** | Có (endpoint mới) |
| **AI-2** | Cùng model là **detector của pipeline khảo sát** khi `SurveyProcessing:Frames:Detector = yolo` (BE-15 §6): `normal → on`, `out → off` (CV chỉ quyết ON/OFF — Phiếu v1.4), bbox chuẩn hoá top-left. `artifact_version` = băm của **file model + ngưỡng + tiền xử lý + ánh xạ lớp** ⇒ đổi ngưỡng là phiên bản mới (BE-34). Mặc định vẫn `unconfigured` | Không |
| **AI-3** | Cả `best.onnx` và `daynight.onnx` nằm trong git tạm, ghim SHA-256 lần lượt ở `Ai:ModelSha256` và `Ai:DayNight:ModelSha256`; sai pin từ chối nạp model khi dùng lần đầu. Chuyển LFS / MinIO là follow-up | Không |

**Phải báo:** người viết #118 (vì sao đổi), WP4 (ánh xạ lớp normal/out → on/off, ngưỡng 0.25 / 0.45, resize bilinear — cần mẫu chuẩn để đối chiếu với Ultralytics), WP5 (endpoint thử model chỉ cho Quản lý).

## BE-31 — cảnh báo bảo hành + xuất CSV báo cáo (12/10/2026)

| | |
|---|---|
| **Decision maker** | Mỹ (Dylan), 11/10/2026 — duyệt D-1…D-11 theo đề xuất ở `.ai/results/BE-31-p1.md` |
| **Chạm API** | **Có** — enum mới, trường mới trên bốn bề mặt đọc, endpoint mới, tham số `format`. **SELF-SIGNED**, nền tạm tới FW kế tiếp; chưa lên Contract. Chỉ THÊM, không đổi trường nào đã có |
| **Consumer** | WP5 (bản đồ, kiểm kê, dashboard), WP6 (chi tiết cột, gói offline). **Chưa báo** |

| Mã | Quyết định |
|---|---|
| W-1 | Enum mới **`warranty_status : active \| expiring \| expired \| unknown`**. Thêm vào `properties` của `GET /map/poles` (và vì vậy cả `GET /sync/bundle`), `fixture.warranty_status` của `GET /map/poles/{id}`, `active_fixture.warranty_status` của `GET /assets/poles[/{id}]`. **Tính lúc đọc, không lưu cột** (D-R16, §3.3) |
| W-2 | Luật (một chỗ: `WarrantyWindow`): so `warranty_expiry` của **bóng đang dùng** với **ngày lịch hôm nay ở Asia/Ho_Chi_Minh** (múi giờ lấy từ chính khoá `WorkOrders:Agenda:TimeZone`, không khai lần hai). `expired` ⇔ hết hạn **trước** hôm nay; `expiring` ⇔ từ hôm nay tới hôm nay + N, **cả hai đầu**; `active` ⇔ sau đó; `unknown` ⇔ không có hạn **hoặc** không có bóng đang dùng — không bao giờ đọc thành "còn bảo hành". Ngày lịch, không phải "đêm" (khác ST-5) |
| W-3 | N mặc định **90 ngày**, cấu hình `Assets:Warranty:ExpiringWithinDays` (không hard-code). Từng request ghi đè bằng `within_days` ∈ 0…3650 (ngoài dải → 400) |
| W-4 | **`GET /api/v1/statistics/warranty`** — capability `ReadStatistics` (như ST-8). Phân trang §0 cộng `today`, `expiring_within_days`. Item phẳng: `pole_id, segment_id, commune_id, data_source` (của **cột**), `fixture_id, fixture_type, lamp_watt, install_date, warranty_expiry` (bóng đang dùng, `null` khi không có), `warranty_status`, `days_remaining` (0 = hết hôm nay, âm = đã hết, `null` khi `unknown`). Lọc `status` (CSV), `commune_id` (lặp), `segment_id`, `data_source` — mặc định **loại `calibration_rig`** như ST-1 —, `within_days`. Thứ tự: hạn sớm nhất trước, `unknown` cuối, hoà theo `created_at, length(id), id`. Cột không có bóng đang dùng **vẫn liệt kê** (`unknown`) |
| W-5 | **`format=csv`** trên cả ba endpoint `/statistics/…` (nợ ST-10 của BE-28). `json` mặc định; giá trị khác → 400 `VALIDATION_FAILED`, `details.field = format`. Mỗi item / dòng một hàng; **tên cột và cách viết giá trị đúng như JSON** (enum chuỗi thường, ngày ISO, `null` = ô trống). UTF-8 **có BOM**, CRLF, quote RFC 4180; ô chữ bắt đầu bằng `= + - @` / tab / CR được thêm `'` (chống chạy công thức). `fixture-status` / `repair-timeliness` xuất `rows[]`, không kèm `as_of` / `group_by` |
| W-6 | Xuất CSV **bỏ phân trang**, tối đa **10 000 hàng**; quá thì **413 `EXPORT_TOO_LARGE`** (`details.rows`, `details.max_rows`) — mã lỗi mới |
| W-7 | Tên file `Content-Disposition`: `<endpoint>-<yyyy-MM-dd>.csv` (ngày `today` cho bảo hành, ngày của `as_of` cho hai endpoint kia). Chỉ CSV, **không** Excel / PDF (D-9) |
| W-8 | `GET /faults` và chi tiết phiếu **chưa** mang bảo hành (D-4) — không consumer nào cần (khảo sát 11/10); thêm khi WP5/WP6 hỏi |

**Ở phía consumer (khảo sát 11/10, `.ai/results/BE-31-p1a-by-codex.md`) — cần báo, chưa báo:**

- WP5 `GisDrawerPanel.tsx:405` hiện ngày giả **`2026-12-31`** khi `warranty_expiry` null; `assetImport.schema.ts:732` cũng fallback `2026-12-31` và theo đọc tĩnh còn gửi ngày đó lên API. Trái §3.3: "không biết hạn" phải hiện khác "còn bảo hành". Nay có `warranty_status = unknown` để hiện đúng.
- WP6 `PoleDetailDto.kt:39`, `PoleFeatureDto.kt:38` khai `warranty_expiry: String` **không null** — API thật trả `null` được, giải mã sẽ hỏng cả màn khi bỏ repository giả.

## CITIZEN-QR — đề xuất cập nhật D-R1: báo sự cố của công dân qua QR (12/10/2026)

| | |
|---|---|
| **Decision maker** | Mỹ (Dylan), 12/10/2026 — chốt CQ-1 (cách A) và CQ-10; **chốt CQ-2…CQ-9 cùng D-1…D-19 của Phase 1** (`.ai/results/CITIZEN-QR-p1.md`, bảng sau review Codex). **SELF-SIGNED** — chạm API, nền tạm tới FW kế tiếp |
| **Chạm API** | **Có** — endpoint ẩn danh đầu tiên không phát token (`AnonymousEndpointTests` phải nêu đích danh), bảng mới, endpoint duyệt cho Quản lý. **Chưa có code** |
| **Nguồn** | Phiếu v1.4 mục 3.2.c (*"The Citizen can directly report lighting issues through the QR code attached to each registered light pole"*); D-R1 (không tài khoản, hàng chờ riêng, Quản lý duyệt, không thêm `source_channel`). Ý tưởng ban đầu của Mỹ (QR chứa toạ độ, dân gửi ảnh + video, AI kiểm tra) → thảo luận 11–12/10 ra các mục dưới |
| **Consumer** | WP5 (trang công khai + màn duyệt của Quản lý). WP6 không liên quan (app chỉ cho Kỹ sư hiện trường) |

| Mã | Nội dung | Trạng thái |
|---|---|---|
| CQ-1 | **QR chứa mã ngẫu nhiên lưu trong DB, KHÔNG chứa toạ độ, KHÔNG chứa `pole_id` trần.** URL dạng `https://<web>/r/<code>`; bảng `qr_code (code → pole_id, active, created_at)`. Lý do: toạ độ in cứng sai khi vị trí cột được sửa và không chỉ ra một cột (cặp cột cách 2,4 m, GPS lệch 5–15 m); `POLE-xxxx` đoán được ⇒ báo cáo hàng loạt cho mọi cột từ xa. Mã ngẫu nhiên thu hồi được từng cái (bóc, vẽ bậy, lan truyền) và không cần giữ khoá bí mật (khác cách B — HMAC: không thu hồi lẻ được, lộ khoá là in lại toàn bộ). **Không phải bảo mật tuyệt đối**: ai chụp QR vẫn dùng lại được — chỉ nâng rào từ "gõ số" lên "phải tới cột" | **Chốt** (Mỹ, 12/10) |
| CQ-2 | Báo cáo vào **bảng riêng `citizen_report`**, không vào `fault` (giữ D-R1). Quản lý: duyệt → tạo `fault` mới **hoặc gộp** vào sự cố đang mở của cột; bác bỏ có lý do. Mọi quyết định ghi audit (D-R13) | **Chốt** (12/10, theo D-item P1) |
| CQ-3 | Fault sinh từ báo cáo dân mang **`source_channel = field_report`** (không thêm giá trị — D-R1) **kèm liên kết tới `citizen_report` gốc**, để thống kê vẫn tách được dân / Kỹ sư hiện trường | **Chốt** (12/10, theo D-item P1) |
| CQ-4 | **Đợt đầu chỉ ảnh JPEG** (1–3 ảnh, quy tắc BE-11: magic bytes, giới hạn dung lượng, thumbnail không EXIF/GPS) + loại sự cố + mô tả tuỳ chọn. **Video để sau** — upload video cho chính Kỹ sư còn chưa chốt (D-R14/D-R28), endpoint ẩn danh nhận 100 MB là cửa lạm dụng | **Chốt** (12/10, theo D-item P1) |
| CQ-5 | **AI chỉ gắn nhãn gợi ý** (ảnh đêm → ON/OFF + độ tin cậy, model AI-1), **không** tự tạo sự cố, **không** bác bỏ. Ảnh ban ngày → không kết luận. Kèm đối chiếu sẵn có: trạng thái lần khảo sát công bố gần nhất, sự cố đang mở của cột | **Chốt** (12/10, theo D-item P1) |
| CQ-6 | **Gộp trùng**: nhiều báo cáo cùng cột trong một cửa sổ (đề xuất: cùng đêm, `NightOf`) thành một mục hàng chờ có đếm số lượt | **Chốt** (12/10, theo D-item P1) |
| CQ-7 | **Giới hạn tần suất** theo IP **và** theo mã QR (bộ giới hạn sẵn có, `RateLimitSetup`). ⚠️ Sau reverse proxy mọi client chung một IP — phải cấu hình forwarded headers trước khi triển khai | **Chốt** (12/10, theo D-item P1) |
| CQ-8 | GPS điện thoại **tuỳ chọn**; nếu có và cách cột > ngưỡng (đề xuất 200 m) thì **gắn cờ đáng ngờ**, không từ chối | **Chốt** (12/10, theo D-item P1) |
| CQ-9 | **Riêng tư**: không bắt buộc số điện thoại / email; ảnh gốc chỉ Quản lý xem (proxy, BE-11 quy tắc 1); thời hạn giữ ảnh của dân phải chốt riêng (D-R16 chỉ nói về dữ liệu tài sản) | **Chốt** (12/10, theo D-item P1) |
| CQ-10 | Phát hành và thu hồi QR: Quản lý tạo / in / thu hồi mã theo cột; một cột có tối đa một mã đang hiệu lực. **Backend sinh mã** (CSPRNG phía server, unique ở DB, kèm audit — client không bao giờ sinh mã, cùng nguyên tắc ID hiển thị); **frontend vẽ ảnh QR** từ URL backend trả về (ảnh không chứa bí mật). In hàng loạt (PDF cả xã) có thể do backend sinh — chốt ở Phase 1 (Q-6) | **Chốt** (12/10): backend sinh mã, web vẽ ảnh; in hàng loạt do WP5 ghép từ danh sách |

**Điều chỉnh sau Phase 1 (12/10, review Codex — chi tiết ở D-item):**

- CQ-2 / CQ-6: mỗi lượt gửi là một hàng `citizen_submission`; `citizen_report` là mục hàng chờ gom các lượt cùng cột trong một đêm
  (`NightOf`). Không lượt nào mất nội dung / ảnh khi gộp. Gửi lại đúng khoá + đúng nội dung → kết quả cũ; khoá trùng khác mã / nội dung → 409.
- CQ-3: quyết định lịch sử D-18 (12/10): Quản lý nhận báo cáo → sự cố `field_report`, **`confirmed` ngay**;
  **đã bị CAD-1 thay ngày 02/12/2026**: mới accept là `detected`, chờ xác nhận. `reported_by` = Quản lý duyệt. Chỉ hai loại: đèn tắt →
  `lamp_out`, đèn mờ / chập chờn → `lamp_dim`; "cột hỏng / khác" chỉ bác bỏ hoặc mở phiếu kiểm tra (D-17).
- CQ-4 / CQ-7: decode chỉ sau `Identify` + giới hạn pixel; hạn mức theo IP cho cả GET lẫn POST; quá hạn mức theo mã thì nhận chữ, bỏ ảnh;
  ngân sách byte ảnh theo ngày. **Bật endpoint công khai chỉ sau khi cấu hình forwarded headers.**
- CQ-5: nhãn AI có giá trị "không kết luận"; giờ nhận không chứng minh ảnh chụp đêm.
- CQ-9: ảnh lưu đã bỏ EXIF/XMP/IPTC (ngoại lệ BE-11 quy tắc 4, chỉ cho ảnh công dân); byte ảnh chỉ Quản lý xem; tự xoá ảnh là nợ (cổng lưu
  chưa có delete, job nền BE-26).
- Mới: actor audit `public` cho lượt nhận (không user, không role); mã QR được che trong log request; trang công khai **không** trả
  `has_open_report`.

### CITIZEN-QR P2a — quản lý mã QR (12/10/2026)

| | |
|---|---|
| **Decision maker** | Mỹ (Dylan), 12/10/2026 — theo D-1, D-3, D-11, D-16 của Phase 1. **SELF-SIGNED**, chạm API, nền tạm tới FW kế tiếp |
| **Consumer** | WP5 (màn Quản lý: cấp / thu hồi / in QR). **Chưa báo** |

| Mã | Quyết định |
|---|---|
| QR-1 | `POST /api/v1/qr-codes {pole_id}` → **201** `QrCodeItem`; mã đang dùng của cột (nếu có) bị thu hồi trong cùng giao dịch. Cột ngoài phạm vi / không tồn tại → 404 `POLE_NOT_FOUND` |
| QR-2 | `POST /api/v1/qr-codes/{qr_id}/revoke` → 200; thu hồi lần hai → 409 **`QR_CODE_ALREADY_REVOKED`**; ngoài phạm vi → 404 **`QR_CODE_NOT_FOUND`** (mã lỗi mới) |
| QR-3 | `GET /api/v1/qr-codes?commune_id=&pole_id=&active=` — phân trang §0, thứ tự `created_at, length(id), id` |
| QR-4 | `QrCodeItem`: `qr_id` (`QR-0001`, tiền tố mới), `code` (16 ký tự base62), `url` = `{WEB_APP_BASE_URL}/r/{code}`, `pole_id`, `commune_id`, `active`, `created_at/by`, `revoked_at/by`. Web vẽ ảnh QR từ `url` (CQ-10) |
| QR-5 | **Hai định danh** — điều chỉnh so với khảo sát P1 (ở đó `code` là khoá chính): `qr_id` là thứ Quản lý thao tác (đường dẫn, log, audit); `code` **không bao giờ** nằm trong đường dẫn, log hay audit (D-16), chỉ trong response của Quản lý |
| QR-6 | Capability **`ManageQrCodes`** = Quản lý (D-11), cả đọc lẫn ghi. Nhãn client `web` |

### CITIZEN-QR P2b — công dân gửi báo cáo qua mã QR (13/10/2026)

| | |
|---|---|
| **Decision maker** | Mỹ (Dylan), 12/10/2026 — D-1…D-19 của Phase 1 (`.ai/results/CITIZEN-QR-p1.md`). **SELF-SIGNED**, chạm API (hai endpoint **ẩn danh** đầu tiên ngoài `/auth/`), nền tạm tới FW kế tiếp |
| **Consumer** | WP5 (trang công khai `/r/:code`, D-12). **Chưa báo** |

| Mã | Quyết định |
|---|---|
| PB-1 | `POST /api/v1/public/qr/lookup {code}` → 200 `{segment_name, commune_name}` — **không** `pole_id`, toạ độ hay trạng thái (D-4). Mã sai dạng / không tồn tại / đã thu hồi → **cùng một** 404 **`PUBLIC_QR_NOT_FOUND`** (mã lỗi mới). ⚠️ Điều chỉnh so với khảo sát P1 (`GET /public/qr/{code}`): mã đi trong **body** để không vào log request (D-16) |
| PB-2 | `POST /api/v1/public/reports` multipart `code`, `kind` (`lamp_out \| lamp_dim \| pole_damaged \| other`), `description?` (≤ 1000), `lat?`+`lng?` (cùng có), `client_op_id` (UUID), `photos` (0–3 JPEG) → **202** `{client_op_id, received_at, photos_kept}` — không trả ID nội bộ, không trả trạng thái hàng chờ |
| PB-3 | Cùng `client_op_id` + cùng mã + cùng nội dung (kể cả ảnh) → biên nhận cũ; khoá đó với mã / nội dung khác → 409 **`IDEMPOTENCY_CONFLICT`** |
| PB-4 | Mỗi lượt gửi là một hàng `citizen_submission`; các lượt cùng cột trong cùng **đêm** (`NightOf`, 12:00 Asia/Ho_Chi_Minh) gom vào **một** `citizen_report` `pending` (mã mới `CRP-`, `CSB-`, `CPH-`). Thông báo mới **`citizen_report_received`** (entity `citizen_report`) cho Quản lý của xã — **chỉ** khi mở mục hàng chờ mới. Contract §5.9 cần thêm loại này |
| PB-5 | Ảnh: ≤ 3, ≤ 8 MiB (413), ≤ 40 MP kiểm từ header **trước** decode (400 `details.max_pixels`), không phải JPEG → 415; quá nhiều ảnh đang xử lý cùng lúc → 503 **`SERVER_BUSY`** (mã lỗi mới). Ảnh lưu **đã bỏ mọi metadata**, thu nhỏ về cạnh dài 2560 px và mã hoá lại (ngoại lệ BE-11 quy tắc 4). Mã bị thu hồi trong lúc đang gửi → 404 |
| PB-6 | Hạn mức ảnh: 20 / mã / đêm và 512 MiB / đêm toàn hệ thống — **quá thì vẫn nhận chữ, bỏ ảnh** (`photos_kept` nhỏ hơn số gửi) |
| PB-7 | Giới hạn tần suất theo địa chỉ client: tra mã 30 / 10 phút, gửi 10 / giờ → 429 `RATE_LIMITED`. `X-Forwarded-For` **chỉ** được tin từ proxy khai ở `ForwardedHeaders:*`; không khai gì thì **không** đọc header đó (middleware tắt) |
| PB-8 | Audit actor **`public`** (không user, không role); audit **không bao giờ** chứa mã hay mô tả. Vị trí người gửi cách cột > 200 m → cờ `far_from_pole`, không từ chối |
| PB-9 | **18/11/2026, Mỹ (Dylan) — SELF-SIGNED, chạm API, đảo một phần PB-1 / D-4.** `PublicQrInfo` thêm `external_ref` và `note` của cột (cả hai nullable, luôn có mặt). Vẫn **không** `pole_id`, toạ độ, trạng thái. ⚠️ `note` vốn là ghi chú nội bộ của Quản lý (POLE-NOTE) — nay **ai cầm mã QR cũng đọc được**, không lọc; người viết ghi chú phải coi nó là công khai. WP5 **chưa báo** |

### CITIZEN-QR P2c — hàng chờ duyệt của Quản lý (13/10/2026)

| | |
|---|---|
| **Decision maker** | Mỹ (Dylan), 12/10/2026 — D-5, D-9, D-11, D-17, D-18 của Phase 1; chi tiết dưới đây do Claude chốt theo phản biện kế hoạch của Codex (`.ai/reviews/CITIZEN-QR-p2c-plan-by-codex.md`). **SELF-SIGNED**, chạm API, nền tạm tới FW kế tiếp |
| **Consumer** | WP5 (màn duyệt của Quản lý). **Chưa báo** |

| Mã | Quyết định |
|---|---|
| PC-1 | Hai capability mới: **`cap:read_citizen_reports`** = Cấp giám sát, Quản lý, Quản trị hệ thống (chỉ metadata); **`cap:review_citizen_reports`** = Quản lý (quyết định + mở ảnh) — D-11. Báo cáo / sự cố ngoài phạm vi xã → 404; `commune_id` ngoài phạm vi → 403 `COMMUNE_FORBIDDEN` |
| PC-2 | `GET /api/v1/citizen-reports?status=&commune_id=&pole_id=&page=&page_size=` → phân trang `CitizenReportItem`: `report_id, pole_id, commune_id, data_source, night_of, status, created_at, last_submitted_at, submission_count, photo_count, kinds[], far_from_pole, fault_id, decided_by, decided_at, decision_note`. `status` là danh sách phẩy (`pending \| accepted \| merged \| rejected`), **vắng = `pending`**. Sắp: `last_submitted_at` mới nhất trước, rồi `length(report_id)`, `report_id` giảm dần |
| PC-3 | `GET /api/v1/citizen-reports/{report_id}` → item + `pole {pole_id, segment_id, location{lat,lng}, fixture_status, last_seen_at}` + `open_faults[] {fault_id, fault_type (hiệu lực), fault_status, severity, source_channel, detected_at}` + `submissions[]` (cũ → mới: `submission_id, kind, description, far_from_pole, photos_dropped, received_at, photo_count, photos[]`) + `allowed_actions[]` (`accept \| merge \| reject` — chỉ thao tác người gọi bấm được **lúc này**, không bao giờ một thao tác chắc chắn 409) + `acceptable_fault_types[]` (loại `accept` sẽ nhận: có lượt gửi chứng **và** cột chưa có sự cố mở cùng loại). **Không bao giờ** trả toạ độ người gửi, `client_op_id`, mã QR hay object key |
| PC-4 | `photos[]` (mỗi ảnh `photo_id, position, thumbnail_url, original_url, ai_hint`) **chỉ có** cho người có `review_citizen_reports`; người khác thấy `photo_count` nhưng `photos = []` — không liệt kê link mở ra 403. Ảnh: `GET …/{report_id}/photos/{photo_id}/thumbnail\|original` → JPEG (proxy, BE-11 quy tắc 1), ảnh phải thuộc đúng báo cáo; response `Cache-Control: no-store` |
| PC-5 | Mọi quyết định gửi kèm **`submission_count`** (bắt buộc) — số lượt gửi người duyệt đã xem; khác số thật → 409 **`CITIZEN_REPORT_CHANGED`** (`details.submission_count` là số mới), tải lại rồi quyết. Báo cáo đã quyết → 409 **`CITIZEN_REPORT_ALREADY_DECIDED`**. Mã lỗi mới: `CITIZEN_REPORT_NOT_FOUND`, `CITIZEN_PHOTO_NOT_FOUND`, `CITIZEN_REPORT_CHANGED`, `CITIZEN_REPORT_ALREADY_DECIDED`, `CITIZEN_REPORT_NOT_ACCEPTABLE`, `OPEN_FAULT_EXISTS`, `FAULT_NOT_MERGEABLE` |
| PC-6 | `POST …/accept {submission_count, fault_type, severity?, note?}` → 200 chi tiết: **sự cố mới** `source_channel = field_report`. **Lịch sử D-18:** `fault_status = confirmed`, `reported_by` = `confirmed_by` = Quản lý; **CAD-1 (02/12/2026) thay phần này:** `fault_status = detected`, `reported_by` = Quản lý, `confirmed_by` / `confirmed_at` null, chờ xác nhận. Giữ `data_source` của cột, `detected_at` = lượt gửi **nhận sớm nhất**, `note` do server viết (nêu `report_id` + loại dân báo), ghi chú của Quản lý vào `review_note`. `fault_type` phải được một lượt gửi chứng: `lamp_out` ⇐ dân báo "đèn tắt", `lamp_dim` ⇐ "đèn mờ" (D-17) — không thì 409 `CITIZEN_REPORT_NOT_ACCEPTABLE`. Cột đã có sự cố **mở** cùng loại hiệu lực → 409 `OPEN_FAULT_EXISTS` (`details.fault_ids`) — gộp thay vì tạo trùng. Kiểm "đã có" tại lúc chấp nhận, **không** phải bất biến toàn hệ thống |
| PC-7 | `POST …/merge {submission_count, fault_id, note?}` → báo cáo `merged`, trỏ vào sự cố; sự cố phải **mở** và **cùng cột**, không thì 409 `FAULT_NOT_MERGEABLE`. Sự cố **không** bị sửa. `POST …/reject {submission_count, reason}` → `rejected`, `reason` bắt buộc 1..1000 ký tự |
| PC-8 | **Gợi ý AI theo từng ảnh** (D-9): chạy khi người có quyền duyệt mở chi tiết, tối đa 6 ảnh mỗi lượt mở (`Citizen:HintsPerRequest`), lưu lại. `label`: `lamp_on` / `lamp_off` **chỉ khi** model thấy đúng một bóng **và** ảnh không sáng như ban ngày (`Citizen:DaylightMeanLuma`, 0.45); còn lại `inconclusive` (không `confidence`). `artifact_version` = phiên bản detector + băm luật gợi ý. Model không chạy được → `ai_hint = null`, chi tiết vẫn 200; ảnh lỗi chờ 10 phút mới thử lại để không chiếm suất của ảnh khác. **Chỉ là gợi ý**, không bao giờ tự quyết (CQ-5)  **CCA-1…CCA-6 (02/12/2026):** thêm job tự chạy cho pending; lần mở chi tiết giữ làm dự phòng, báo cáo chưa ai mở có thể đã có hint |
| PC-9 | Audit: `citizen_report` thêm action **`accepted`**, **`merged`**, **`analyzed`** (gợi ý AI, actor `cv`); `rejected` dùng giá trị sẵn có. Chấp nhận = hai event trong một giao dịch (`fault` `created`, `citizen_report` `accepted`). Không thông báo khi quyết định |
| PC-10 | **Chưa làm:** mở phiếu kiểm tra thẳng từ báo cáo "cột hỏng / khác" (D-17 vế sau — Quản lý dùng luồng phiếu thường), tự xoá ảnh cũ (chờ BE-26 + thao tác delete), báo cho người dân kết quả. Rollback migration `AddCitizenReview` gãy khi `audit_event` đã có `accepted` / `merged` / `analyzed` (cùng họ BE-19) |

### BE-17 — tiến độ xử lý sweep + độ phủ tuyến (13/10/2026)

| | |
|---|---|
| **Decision maker** | Mỹ (Dylan), 13/10/2026 — D-1…D-7 của Phase 1 (`.ai/results/BE-17-p1.md`). **SELF-SIGNED**, chạm API (chỉ thêm), nền tạm tới FW kế tiếp |
| **Consumer** | WP5 (màn khảo sát / duyệt / bản đồ), WP6 (F05 — độ phủ). **Chưa báo** |

| Mã | Quyết định |
|---|---|
| SC-1 | `GET /api/v1/sweeps/{id}` thêm **`latest_run`** (chỉ ở chi tiết, danh sách không có): `{run_id, attempt, result_state (succeeded \| failed), stage, error_code, started_at, finished_at, coverage_pct, detection_coverage_pct, dim_coverage_pct, coverage_reason}` — lần xử lý **đã xong** gần nhất; `null` khi chưa lần nào xong. Đang xử lý thì vẫn là lần trước; tiến độ sống là `processing_status` (polling) |
| SC-2 | `stage` và `error_code` là **danh sách mở** (pipeline còn thêm mã): `stage` = `complete` khi thành công, còn lại bước hỏng (`clock`, `video_clock`, `extractor`, `detector`, `association`, `chainage`, `media`, `lease`, `claim`, `scope`, `artifact`, `processing`); `error_code` cùng mã thông báo `survey_processing_failed` đang ghi |
| SC-3 | `GET /api/v1/sweeps/{id}/coverage?run_id=` (`ReadSurveys`; vắng `run_id` = run thành công mới nhất, như `results`) → `{sweep_id, run_id, coverage_pct, segments[]}`; mỗi tuyến của phiếu: `segment_id, length_m, covered_ratio, passes[] {pass_no, direction, from_m, to_m}, gaps[] {from_m, to_m, geometry}, poles_expected, poles_observed, not_observed_pole_ids[]`. Không phân trang. Không có run thành công → 404 `RUN_NOT_FOUND` |
| SC-4 | "Chưa có ảnh" = **chưa được đi qua** theo vết GPS đã ghép tuyến (D-2). `from_m` / `to_m` = phân số dọc tuyến × **`length_m` khai báo** (D-3) — vị trí dọc tuyến tính từ đỉnh đầu, **không** phải khoảng cách giữa hai điểm; lượt `reverse` có `from_m > to_m`. Khoảng trống < 1 m bị bỏ (nhiễu GPS giữa hai lượt chạm nhau). `geometry` = `LineString` **EPSG:4326** của khoảng trống (D-4) |
| SC-5 | Quyền xem độ phủ: phải giữ **mọi** xã của cột trong run **và** mọi xã của phiếu (tuyến liên xã) — thiếu một xã ⇒ 404 `SWEEP_NOT_FOUND`, như ảnh khảo sát |
| SC-6 | Đóng **O-4**: `processing_status` = `not_started \| queued \| processing \| succeeded \| failed` (tách khỏi `status`). Contract §5.6 sửa ở version sau |

### BE-26 — job nền: phiếu quá hạn + thiết bị ngừng báo cáo (14/10/2026)

| | |
|---|---|
| **Decision maker** | Mỹ (Dylan), 13/10/2026 — D-1…D-9 của Phase 1 (`.ai/results/BE-26-p1.md`). **SELF-SIGNED**, chạm API (chỉ thêm một giá trị enum), nền tạm tới FW kế tiếp |
| **Consumer** | WP5 (chuông thông báo, danh sách sự cố), WP6 (thông báo, F04 sự cố). **Chưa báo** |

| Mã | Quyết định |
|---|---|
| JB-1 | `notification.type` thêm **`work_order_overdue`** (entity `work_order`). Client hiển thị loại lạ bằng `title` / `body` thì không phải đổi gì; client `switch` đóng trên `type` phải thêm nhánh |
| JB-2 | **Quá hạn** = `due_date < đêm hiện tại` (đêm cắt lúc **12:00 Asia/Ho_Chi_Minh**, `WorkOrders:Agenda:*` — đúng cờ `overdue` của `GET /work-orders/agenda` và `open_overdue` của thống kê), trạng thái `open \| assigned \| in_progress`, mọi `task_kind`. `due_date` null không bao giờ quá hạn; `done` (chờ nghiệm thu) không báo |
| JB-3 | Báo **người được giao** (nếu có) **và mọi Quản lý của xã** (đang hoạt động, giữ đủ xã), **một lần cho mỗi (phiếu, hạn)**: đổi `due_date` rồi trễ lần nữa thì báo lại; giao lại / trả về **không** báo lại. Job chạy 15 phút một lần — thông báo đến chậm nhất ~15 phút sau mốc 12:00. Dòng phiếu **không** đổi (`updated_at`, `version`, không audit) |
| JB-4 | **Thiết bị ngừng báo cáo** (`node_status = offline`, cùng `Iot:OfflineAfter` với bản đồ) ⇒ một sự cố `node_offline` **cho mỗi đợt im lặng**: `detected_at = last_report_at + OfflineAfter` (lúc vượt ngưỡng, **không** phải lúc job chạy), `source_channel = iot`, `data_source` của thiết bị, `severity = medium`, `fault_status = detected`, `pole_id` / `segment_id` null, `location` = toạ độ **tủ** của thiết bị, `note` nêu mã thiết bị, tủ và lần báo cuối. `never_reported` **không** sinh sự cố |
| JB-5 | Sự cố bị bác / đã đóng trong cùng đợt **không** sinh lại; thiết bị báo lại rồi im lần nữa là đợt mới ⇒ sự cố mới. Thiết bị báo lại **không tự đóng** sự cố — Quản lý xử lý theo luồng thường (`PATCH /faults`) |
| JB-6 | Quản lý của xã nhận thông báo **`fault_reported`** sẵn có (entity `fault`), câu chữ riêng: *"Sự cố mới FAULT-…: Thiết bị mất kết nối"* |
| JB-7 | `origin_node_id` (thiết bị gây ra sự cố) **lưu nội bộ, không emit** ra `GET /faults` — chưa có consumer cần. Thêm vào response là quyết định riêng |
| JB-9 | **Giới hạn đã biết (review Codex):** sự cố `node_offline` không có cột / tuyến, nên phiếu **chỉ** gồm sự cố như vậy **không** vào `GET /sync/bundle` (gói chọn theo tuyến, §5.8) và không lọc được theo tuyến ở `GET /faults`. Đọc / tạo phiếu online vẫn đúng. Cho kỹ sư xử lý tại tủ khi offline là quyết định riêng (phạm vi gói theo tủ / thiết bị) — không tự gán tuyến cho sự cố (trái D-7) |
| JB-8 | **Báo WP6 (D-9):** app đang tính quá hạn theo **ngày lịch của máy**; backend theo **đêm 12:00 Asia/Ho_Chi_Minh**. Từ 00:00 tới 11:59 hai bên lệch một ngày — nên đọc cờ `overdue` của `GET /work-orders/agenda` thay vì tự tính |

### COMMUNE-BBOX — khung bản đồ của xã do Quản trị cấu hình (14/10/2026)

| | |
|---|---|
| **Decision maker** | Mỹ (Dylan), 14/10/2026 — theo góp ý của thầy (Admin cấu hình bbox của xã, gán Quản lý vào xã, bản đồ chỉ hiện trong bbox và mở ở tâm). **SELF-SIGNED**, chạm API (chỉ thêm), nền tạm tới FW kế tiếp |
| **Consumer** | WP5 (màn Quản trị xã; bản đồ khoá `maxBounds` + mở ở tâm), WP6 (bản đồ mở ở tâm). **Chưa báo** |

| Mã | Quyết định |
|---|---|
| CB-1 | `administrative_unit` thêm **khung bản đồ** `bbox {min_lng, min_lat, max_lng, max_lat}` (EPSG:4326, nullable, cả bốn cùng có hoặc cùng null). Là **khung nhìn**, **không** phải ranh giới: phân quyền vẫn theo `commune_id` (§7); tài sản ngoài khung **không** bị ẩn, lọc hay từ chối |
| CB-2 | Capability mới **`ManageCommunes`** = chỉ Quản trị hệ thống. `GET /api/v1/admin/communes` (phân trang, cũ trước), `GET /admin/communes/{id}`, `POST /admin/communes` `{name, bbox?}` → 201, `PUT /admin/communes/{id}` `{name, bbox}` — thay thế toàn phần, **cả hai khoá bắt buộc** (thiếu khoá → 400), `"bbox": null` xoá khung. **Không có DELETE** (mọi bảng giữ xã bằng `Restrict`). Gán Quản lý vào xã vẫn ở `/admin/users` |
| CB-3 | Item: `{commune_id, name, bbox, center, created_at, updated_at}`; `center` = trung điểm của `bbox`, tính lúc đọc, `null` khi chưa có khung. Lưu form không đổi gì thì `updated_at` giữ nguyên |
| CB-4 | Kiểm: `name` 1–200 ký tự (cắt khoảng trắng), trùng tên → 409 `IDENTIFIER_TAKEN`; `bbox` hữu hạn, trong ±180 / ±90, `min < max` cả hai trục (đảo lat/lng thường bị bắt vì vĩ độ > 90) → sai là 400 `VALIDATION_FAILED`; id lạ → 404 **`COMMUNE_NOT_FOUND`**. DB có CHECK tương ứng (kể cả NaN / ±Infinity) |
| CB-5 | `GET /auth/me` **thêm** `communes[] {commune_id, name, bbox, center}` (các xã của tài khoản; Quản trị `*` = mọi xã) và **`map_bounds {bbox, center}`** = khung bao mọi xã **có** khung, `null` khi không xã nào có. `commune_ids` giữ nguyên. FE: `maxBounds = map_bounds.bbox`, mở ở `map_bounds.center`; `null` thì giữ cách hiện tại |
| CB-6 | ⚠️ Spec: `bbox`, `center`, `map_bounds` nullable nhưng xuất ra là `$ref` trần (hạn chế chung SPEC-NULLABLE, như `latest_run`). Client sinh từ spec phải coi chúng là nullable |

**Lược đồ:** migration `CommuneMapFrame` — 4 cột `bbox_*` (`double precision NULL`), CHECK `ck_administrative_unit_bbox_together` và
`ck_administrative_unit_bbox_valid`. Không chạm index. `Down()` xoá cột (mất khung đã nhập).

**Phải báo:** WP5 (màn Quản trị → Xã: danh sách / tạo / sửa khung; bản đồ đọc `map_bounds` từ `/auth/me`), WP6 (mở bản đồ ở `map_bounds.center`). **Chưa báo.**
Ba xã trên `luxmap_dev` (`COM-070`, `COM-001`, `COM-002`) **chưa có khung** — Quản trị nhập sau khi deploy, hoặc tính từ toạ độ cột hiện có.

### COMMUNE-BOUNDARY — ranh giới (polygon) của xã để khoanh vùng trên bản đồ (13/11/2026)

| | |
|---|---|
| **Decision maker** | Mỹ (Dylan), 13/11/2026 — FE đang khoanh vùng bằng hình chữ nhật `bbox`; cần vẽ đúng ranh giới khu vực người dùng làm việc. Hiện thực quyết định Q17 của `docs/database/erd.md` (chỉ phần **vẽ**). **SELF-SIGNED**, chạm API (chỉ thêm), nền tạm tới FW kế tiếp |
| **Consumer** | WP5 (lớp ranh giới trên bản đồ; màn Quản trị → Xã), WP6 (tuỳ chọn). **Chưa báo** |

| Mã | Quyết định |
|---|---|
| CBD-1 | `administrative_unit` thêm `boundary geometry(MultiPolygon,4326) NULL`. Lúc 13/11/2026 cột này **chỉ để vẽ**: tài sản ngoài ranh giới **không** bị ẩn, lọc hay từ chối. **Từ 26/11/2026 (COMMUNE-BOUNDARY-GUARD, CBG-1…CBG-11) ranh giới LÀ chốt chặn khi ghi `pole` / `electrical_cabinet`** — câu "chỉ để vẽ" ở đây là lịch sử, không còn hiệu lực. Phân quyền vẫn theo `commune_id` (§7), và **không** suy `commune_id` từ ranh giới (phần "suy xã" của Q17 vẫn chưa làm, cần quyết định riêng vì đổi BE-18 quy tắc 2) |
| CBD-2 | `PUT /api/v1/admin/communes/{id}/boundary` (`ManageCommunes`), body `{"boundary": <GeoJSON Polygon \| MultiPolygon> \| null}` — khoá **bắt buộc** (thiếu → 400), `null` xoá ranh giới. Polygon đơn được lưu thành MultiPolygon. → 200 `CommuneItem`. Tách khỏi `PUT /{id}` để form tên + khung không phải mang polygon |
| CBD-3 | Kiểm: toạ độ `[lng, lat]` hữu hạn trong ±180 / ±90 (số thứ ba = độ cao theo RFC 7946 được nhận rồi bỏ; `null` hay giá trị thứ tư → 400), vòng khép kín ≥ 4 điểm, hình hợp lệ OGC (không tự cắt), tối đa 10 000 đỉnh → sai là 400 `VALIDATION_FAILED` kèm lý do; id lạ → 404 `COMMUNE_NOT_FOUND`. DB có CHECK `ck_administrative_unit_boundary_valid` (`ST_IsValid` và không rỗng). Gửi lại đúng polygon cũ không đổi `updated_at` |
| CBD-4 | `CommuneItem` (mọi response `/admin/communes`) **thêm** `has_boundary: bool`. Polygon không nằm trong item, không nằm trong `/auth/me` |
| CBD-5 | `GET /api/v1/map/communes` (`ReadNetwork`) → `FeatureCollection`, mỗi feature một xã **trong phạm vi của người gọi** có ranh giới: `geometry` MultiPolygon, `properties {commune_id, name}`, không `feature.id`. Không có `bbox` (một người giữ vài xã). `?commune_id=` thu hẹp như các lớp khác, xã ngoài phạm vi → 403 `COMMUNE_FORBIDDEN`. Xã chưa có ranh giới bị bỏ qua |
| CBD-6 | `bbox` / `map_bounds` (CB-1…CB-5) **giữ nguyên**: FE vẫn dùng `map_bounds.bbox` cho `maxBounds`, vẽ viền từ CBD-5 |

#### COMMUNE-DUPLICATE — chi tiết xung đột địa bàn cho Quản trị (12/12/2026)

Mỹ chốt xử lý cả trùng tên và trùng hình ranh giới (SELF-SIGNED, consumer WP5).

| Mã | Quyết định |
|---|---|
| CD-1 | `POST /admin/communes` và `PUT /admin/communes/{id}` nhận thêm `boundary` tuỳ chọn (cùng kiểu với CBD-2), ghi nguyên tử với tên và khung. POST bỏ trống hoặc gửi null để tạo địa bàn chưa ranh giới. PUT bỏ trống để giữ ranh giới, null để xoá. Endpoint riêng ở CBD-2 vẫn nhận request cũ. |
| CD-2 | Tên trùng (theo phép so sánh và quy tắc trim hiện có) → 409 `IDENTIFIER_TAKEN`. `details` giữ `name[]` và thêm `field: "name"`, `commune_id`, `commune_name`. |
| CD-3 | Hình phủ cùng vùng với một địa bàn khác (`ST_Equals`) → 409 `COMMUNE_BOUNDARY_TAKEN`, `details { field: "boundary", commune_id, commune_name }`. Giáp biên hoặc giao nhau một phần vẫn hợp lệ. Gửi lại hình tương đương cho chính địa bàn đó không đổi ranh giới hoặc `updated_at`. Lỗi từ chối toàn bộ lần ghi. |

Triển khai backend trước web để web có thể gửi ranh giới cùng lúc với tên và khung. Các địa bàn đã có ranh giới trùng
giữ dữ liệu hiện có. Khi cần rollback, triển khai lại web dùng hai request trước rồi quay về backend cũ.

**Lược đồ:** migration `CommuneBoundary` — cột `boundary` + CHECK. **Không index**: COMMUNE-BOUNDARY-GUARD đọc ranh giới theo khoá
chính rồi chạy `Covers` trong bộ nhớ, không chạy `ST_Covers` quét không gian (D-9). `Down()` xoá cột (mất ranh giới đã nạp; nạp lại
bằng script).

**Dữ liệu:** `scripts/data/commune-boundaries.geojson` — COM-001 Phường Long Phước (OSM relation 7342308), COM-002 Phường Long Bình
(OSM relation 7342307), tải 01/10/2026; © OpenStreetMap contributors, ODbL — phải ghi nguồn khi hiển thị. Nạp bằng
`python3 scripts/load_commune_boundaries.py --apply` (đi qua API, cần `LUXMAP_ADMIN_PASSWORD`).

**Phải báo:** WP5 (thêm lớp `GET /map/communes`, thay khung chữ nhật đứt nét; ghi nguồn OSM trên bản đồ). **Chưa báo.**

### POLE-LOCATION — dời cột tới vị trí thật (14/10/2026)

| | |
|---|---|
| **Decision maker** | Mỹ (Dylan), 14/10/2026 — theo góp ý của thầy ("vị trí cột cho kỹ sư hiện trường cập nhật"); WP5 đã làm kéo thả cột trên bản đồ. **SELF-SIGNED**, chạm API (chỉ thêm), nền tạm tới FW kế tiếp |
| **Consumer** | WP5 (kéo thả cột trên bản đồ), WP6 (sửa vị trí tại chỗ). **Chưa báo** |

| Mã | Quyết định |
|---|---|
| PL-1 | `PUT /api/v1/assets/poles/{poleId}/location`, body `{lat, lng}` (EPSG:4326, cùng dạng `location` của `POST /faults`) → `200 {pole_id, lat, lng, moved_m, updated_at, updated_by, updated_by_name}`. Chỉ đổi vị trí; mọi trường khác vẫn qua `PUT /assets/poles/{poleId}` (`ManageAssets`). Thiếu toạ độ, ngoài ±90 / ±180 → 400 `VALIDATION_FAILED`; cột ngoài phạm vi xã → 404 |
| PL-2 | Capability mới **`EditPoleLocation`** = Quản lý + Kỹ sư hiện trường (ma trận §2) |
| PL-3 | **Không** giới hạn khoảng dời so với vị trí cũ (toạ độ ban đầu từ GPS ảnh có thể lệch vài chục mét). Giới hạn duy nhất: vị trí mới cách **tuyến của chính cột** ≤ hành lang khảo sát `SurveyProcessing:RouteCorridorM` (25 m) — đúng ngưỡng truy vấn cột của pipeline khảo sát dùng, đọc từ cùng một option. Vượt → 409 **`POLE_OFF_SEGMENT`**, `details {pole_id, segment_id, distance_m, corridor_m}`, không ghi gì. Đổi cột sang tuyến khác = form sửa đầy đủ. Tuyến `inter_commune` thuộc xã khác vẫn được đo |
| PL-4 | Mỗi lần dời ghi **một** dòng audit: `entity_type = pole`, `action = relocated`, `before {lat, lng}`, `after {lat, lng, moved_m, segment_id, segment_distance_m}`. Gửi lại đúng vị trí đang có = không đổi gì (`moved_m = 0`, không audit, `updated_by` giữ nguyên). ⚠️ Chỉ đường này ghi audit — sửa `geom` qua form đầy đủ hay import **chưa** ghi |
| PL-5 | Lịch sử khảo sát không đổi: mỗi run đã chụp GIS lúc chạy (`gis_snapshot`). Dời offline (op_type mới cho `/sync/push`) là **ticket sau** |

**Lược đồ:** migration `AuditPoleRelocation` — chỉ dựng lại `ck_audit_event_entity_type` (+`pole`) và `ck_audit_event_action` (+`relocated`).
`Down()` gãy khi đã có audit `pole` / `relocated` (cùng họ BE-19).

**Phải báo:** WP5 (kéo thả gọi endpoint này, **không** gọi `PUT /assets/poles/{id}` — thay thế toàn phần sẽ xoá `feeder_id` nếu body thiếu; hiện hộp xác nhận
trước khi gửi; 409 `POLE_OFF_SEGMENT` thì trả cột về chỗ cũ và hiện `distance_m`), WP6 (màn sửa vị trí). **Chưa báo.**

### OPS-DEPLOY-VPS — triển khai lên một VPS (15/10/2026)

| | |
|---|---|
| **Decision maker** | Mỹ (Dylan), 15/10/2026 — V-1…V-6 ở `docs/deploy/vps.md`. **SELF-SIGNED**; không đổi endpoint nào, chỉ đổi **địa chỉ** client gọi |
| **Consumer** | WP5 (build web), WP6 (base URL của app). **Chưa báo** |

| Mã | Quyết định |
|---|---|
| DEP-1 | **Web và API cùng một origin:** web ở `https://<tên miền>/`, API ở `https://<tên miền>/api/v1`. WP5 build với địa chỉ API **tương đối** `/api/v1` (không cần CORS); WP6 đặt base URL `https://luxmap.com.vn/` — **không** kèm `api/v1`, vì mọi đường dẫn trong app đã bắt đầu bằng `api/v1/…` (bản đầu của dòng này ghi `…/api/v1`, sai; sửa 19/10/2026). Tên miền: **`luxmap.com.vn`** (Mỹ thuê 19/10/2026) |
| DEP-2 | Request khai `Content-Length` **lớn hơn 300 MiB** (mức lớn nhất API nhận — clip khảo sát) bị **reverse proxy** trả `413 UPLOAD_TOO_LARGE` đúng hình dạng lỗi, nhưng `details` **rỗng — không có `correlation_id`** (request không tới API). Dưới mức đó, lỗi vẫn do API trả như cũ |
| DEP-3 | `/api/v1/internal/*` (callback của broker MQTT) **không** mở ra internet: 404 từ proxy. Thiết bị testbed dùng kênh **HTTP** (`/api/v1/device/…`), chưa có broker MQTT trên server |
| DEP-4 | Swagger UI **tắt** ở môi trường triển khai (`Swagger:Enabled=false`); `/swagger` trả trang web. Spec đọc từ `docs/openapi/` |

### POLE-PHOTO-AI — ảnh một cột trong phiếu, AI và Quản lý xác nhận (15/10/2026)

| | |
|---|---|
| **Decision** | Hiện thực Pha 2 theo quyết định D-1…D-17 và D-5a…D-5e trong `.ai/tasks/POLE-PHOTO-AI.md`. Các mục PP dưới đây đều **SELF-SIGNED, nền tạm**, chưa ổn định tới FW kế tiếp. |
| **Decision maker** | **Mỹ**, chốt ngày 15/10/2026; Codex chọn các chi tiết an toàn được ticket giao, nêu riêng ở kết quả P2. |
| **Date** | 15/10/2026 |
| **Scope** | WorkOrders / Survey / AI / Shared / Storage; migration chỉ thêm `AddWorkOrderPolePhotos`; API/spec sinh lại. **Consumer WP5/WP6 chưa báo**; chưa gửi thông báo tới ai. Contract văn bản giữ nguyên. |

| Mã | Quyết định / bề mặt client (tất cả nền tạm) |
|---|---|
| **PP-1** | `POST /api/v1/work-orders/{id}/pole-photos`, multipart bắt buộc `pole_id`, `photo` (JPEG), `captured_at`, `lat`, `lng`, `client_op_id` (UUID khác rỗng). **201 + Location** ảnh mới, **200** replay. Trường lạ/server-owned và trường lặp bị từ chối 400. Không nhận bbox. |
| **PP-2** | Nhãn riêng tên **`cv_state: on \| off \| inconclusive`**, nullable khi `ai_status = unavailable`; còn lại `ai_status = available`. `confidence` null cho inconclusive/unavailable; `model_version`, `artifact_version`, `analyzed_at` null cả bộ khi unavailable. Không có `classified_as`, không sinh `dim` từ ảnh. Dùng chính luật Citizen: đúng một detection, thumbnail luma ≤ `Citizen:DaylightMeanLuma`, confidence từ detector đã lọc ngưỡng; ban ngày/0/nhiều bóng → inconclusive. Citizen vẫn `lamp_on/lamp_off/inconclusive` và **giữ nguyên hash cq**. |
| **PP-3** | Cả `survey/inspection/repair`, chỉ người được giao, chỉ `in_progress` mới nhận ảnh mới; POST dùng `ExecuteWorkOrders`, các GET dùng `ReadWorkOrders`. Cột phải nằm trong **toàn bộ** tập WO-12 (tuyến phiếu ∪ cột mang fault của phiếu), không chỉ trang đầu. Đường liên xã: xã và `data_source` của ảnh lấy từ **cột**, không từ phiếu. Chưa chặn khoảng cách GPS. **Ảnh này không thay evidence `after`** và không sửa kết quả kiểm tra/phiếu. |
| **PP-4** | Bảng mới `work_order_pole_photo`, ID DB `PPH-` tối thiểu 6 số, sequence `pole_photo_id_seq`; `ICommuneScoped` + `IAudited`. FK phiếu đơn (cho liên xã), FK pole-commune DB-only; CHECK bộ AI, confidence và lat/lng hữu hạn, byte/pixel, UUID/hash, quyết định. Fault có `origin_pole_photo_id` nullable, FK ghép tới ảnh + pole + xã; không thêm enum fixture. Bucket evidence hiện có; original nguyên byte, thumbnail sạch metadata, keys `original/PPH-….jpg`, `thumb/PPH-….jpg`. Retention theo D-R16; chưa job dọn orphan. PLAN copy có tập lọc ảnh/cha/người tải/người duyệt và lọc fault có nguồn ảnh tương ứng cùng các hàng con tham chiếu fault; bytes MinIO vẫn phải chuyển riêng. |
| **PP-5** | GET list cùng route POST, `pole_id?`, `page/page_size` chuẩn (≤200), thứ tự `captured_at, uploaded_at, length(photo_id), photo_id`. GET `/{photo_id}` trả snapshot; GET `/{photo_id}/thumbnail\|original` proxy JPEG + **no-store**. Mọi GET kiểm cả phiếu cha và scope xã ảnh; khác parent/assignee/xã →404, GET/replay không infer. Chưa thêm lịch sử xuyên phiếu dưới `/map/poles`. |
| **PP-6** | Unique `(uploaded_by, client_op_id)` toàn bảng. Băm SHA256 của work_order/pole/captured_at UTC đã cắt µs/lat/lng chuẩn hoá ±0/hash bytes gốc; không băm filename, Content-Type, model hay dữ liệu server. Cùng key khác nội dung →409 `IDEMPOTENCY_CONFLICT`; cùng nội dung →200 snapshot hiện lưu, không thêm row/object/audit. Sau done vẫn replay nếu còn quyền; giao lại/thu hồi xã vẫn bị chặn. Offline dùng hàng chờ **multipart riêng**, start → photos → complete; không `op_type` sync mới, không base64. |
| **PP-7** | Bounded read → JPEG magic/header ≤40 MP **trước decode** → object → AI đồng bộ **ngoài transaction** → khóa phiếu → cột → kiểm lại → insert ảnh + `submitted` (User), save; nếu có AI thì `analyzed` (Cv), save; commit chung. Mỗi save đúng một audit, entity audit `work_order`, commune theo ảnh. Model thiếu/hỏng/suy luận lỗi vẫn nhận ảnh 201 unavailable; cancellation không giả làm unavailable. Storage/DB/audit lỗi không được trả thành công; lỗi sau object có thể để orphan. Không retry AI trong GET/replay. |
| **PP-8** | File **≤16 MiB**, toàn request **≤17 MiB**, **≤40.000.000 pixel trước decode**, kể cả thiếu model. Caddy chặn sớm Content-Length >17 MiB riêng POST route này để giữ 413 thay vì 502. Timestamp đầy đủ **bắt buộc Z/offset**, quy UTC; lat/lng EPSG:4326 hữu hạn. 400 `VALIDATION_FAILED` cho form/metadata/pixel; 413 `UPLOAD_TOO_LARGE` cho byte/body kể cả không Content-Length; 415 `UNSUPPORTED_IMAGE_FORMAT` cho magic/JPEG hỏng; 404 `WORK_ORDER_NOT_FOUND` / `POLE_NOT_FOUND` / `POLE_PHOTO_NOT_FOUND`; 409 `WORK_ORDER_NOT_IN_PROGRESS`, `POLE_NOT_IN_WORK_ORDER`, `POLE_PHOTO_TARGET_CHANGED`, `IDEMPOTENCY_CONFLICT`; storage theo 503 hiện có. |
| **PP-9** | `POST …/{photo_id}/decision` body `{decision: confirm\|reject, note?}` (note ≤2000), dùng **`ReviewSurveys`** chỉ Quản lý vì đây là duyệt quan sát CV, không sửa fault có sẵn. Quyết định một lần: lần hai →409 `POLE_PHOTO_ALREADY_DECIDED`; confirm inconclusive/null →409 `POLE_PHOTO_INCONCLUSIVE`. Upload chưa đổi status/fault. Confirm off → out; on → normal khi đang out/unknown/chưa có row, **giữ dim/normal và confidence cũ** khi đang dim/normal. Dùng chung writer `PoleStatusPublication` với sweep. Không ghi luminance_history/baseline. |
| **PP-10** | Chỉ publish khi capture **mới hơn** `LastEvaluatedAt ?? LastSeenAt` (bằng cũng không). Ảnh cũ vẫn confirm + audit nhưng `status_applied=false,status_reason=not_newer`, **không tạo fault**. Ảnh mới: `status_applied=true`, reason `applied` hoặc `classification_preserved`; khi giữ dim/normal vẫn tiến mốc quan sát để chặn ảnh off cũ. Sau áp ảnh, **last_sweep_id/last_run_id=null** để không gán kết quả ảnh cho sweep cũ. Reject → false/rejected. Confirm off mới tạo tối đa một fault lamp_out **confirmed** theo D-5d, chỉ khi chưa có effective lamp_out thuộc `FaultStatusSets.Open`; severity dùng cùng cấu hình survey, nguồn CV + nguồn dữ liệu/xã/tuyến từ cột, phiên bản đầy đủ và `origin_pole_photo_id`. On không tự đóng fault. Đây là **khác biệt có chủ ý so với sweep hiện đang tạo detected**, theo quyết định Mỹ (P2 D-item). Khoá cùng cột với sweep để chống đua/chống trùng, audit status + fault + decision là các save riêng trong cùng transaction. |

**WP6 cần nhận:** form/nhãn ON ≠ đủ sáng, UUID + file giữ nguyên qua retry, hàng chờ trước complete, ảnh after vẫn đi evidence.
**WP5 cần nhận:** danh sách/media theo phiếu, thao tác duyệt, thông điệp ảnh cũ/inconclusive/unavailable, `last_sweep_id` có thể null khi cột đã được xác nhận bằng ảnh.
FW cần xác nhận nền tạm; chưa có tuyên bố độ chính xác CV từ ảnh tổng hợp trong test.

### POLE-PHOTO-WITHDRAW (17/11/2026)

**Mỹ chốt 17/11/2026 — SELF-SIGNED, nền tạm, chờ FW xác nhận.** Chạm bề mặt API: endpoint DELETE mới và mã
`POLE_PHOTO_WITHDRAWN`. Consumer **WP6** (đề xuất gốc của Thịnh) và **WP5** (ảnh đã hủy biến khỏi hàng duyệt);
chưa gửi thông báo từ lượt thực thi này. Contract văn bản giữ nguyên.

| Mã | Quyết định / bề mặt client |
|---|---|
| **PP-16** | `DELETE /api/v1/work-orders/{id}/pole-photos/{photo_id}`, không body, policy `ExecuteWorkOrders` (chỉ `field_engineer`). Chỉ kỹ sư được giao, phiếu `in_progress`, ảnh/clip chưa có decision. Thành công **204**, body rỗng. Xóa **mềm** bằng `withdrawn_at/withdrawn_by`, không xóa row: D-R16 giữ ảnh qua bảo hành và sau đó; D-R13 giữ đích tham chiếu của audit `submitted/analyzed`. Bytes ảnh gốc, thumbnail và clip giữ nguyên, vẫn được kiểm kê BE-35. |
| **PP-17** | Thứ tự: kiểm phiếu tồn tại/được giao/trong xã → **404 `WORK_ORDER_NOT_FOUND`**; kiểm ảnh thuộc phiếu và trong xã (kể cả ảnh đã hủy) → **404 `POLE_PHOTO_NOT_FOUND`**; đã hủy → **204 ngay**, kể cả phiếu nay `done`, không ghi/audit thêm. Khóa **work_order → pole → photo**, kiểm lại quyền/ảnh dưới khóa; request song song thấy đã hủy cũng 204. Sau đó phiếu không `in_progress` → **409 `WORK_ORDER_NOT_IN_PROGRESS`**, rồi ảnh có decision → **409 `POLE_PHOTO_ALREADY_DECIDED`**. Quản lý/các vai trò khác bị policy chặn **403 `ROLE_FORBIDDEN`** trước lookup; chưa đăng nhập 401. Mỗi lần hủy thật đúng một audit `deleted`, entity `work_order`, xã theo ảnh, snapshot before/after có photo/pole, nhãn AI, nhãn kỹ sư, có/không clip và dấu hủy; cùng một SaveChanges/transaction. |
| **PP-18** | Ảnh đã hủy biến khỏi list (cả `total`, kể cả lọc `pole_id`); detail/thumbnail/original/video/review/decision coi như không có → **404 `POLE_PHOTO_NOT_FOUND`**. Không ghi lượt xem clip đã hủy. Cột vẫn thuộc phiếu, nhận ảnh/clip mới. Không dùng global query filter: DELETE/replay cần thấy dấu hủy, kiểm kê giữ toàn bộ key. `SurveyFindingLookup` không đổi vì ảnh đã quyết không hủy được. |
| **PP-19** | Upload ảnh và upload clip dùng lại `client_op_id` của row đã hủy → **409 `POLE_PHOTO_WITHDRAWN`**, `details.photo_id`, sau kiểm quyền phiếu/xã, trước kiểm hash/trạng thái phiếu; cả khi nội dung khác hoặc phiếu đã `done`. Mobile phải dùng **client_op_id mới** cho lần chụp mới. Replay không infer/ghi object/audit, không trả snapshot ảnh đã hủy. Bundle sync hiện không chứa ảnh cột; push không thêm op hủy, dùng DELETE online và retry idempotent. |

### SURVEY-VERIFY-PHOTOS (17/11/2026)

**Mỹ + WP5 (Khang) chốt 17/11/2026 — SELF-SIGNED, nền tạm tới FW kế tiếp.** Chạm bề mặt API: mã lỗi mới
trên route verify hiện có; Contract văn bản giữ nguyên. WP5 đã cùng chốt; lượt thực thi này không gửi thông báo riêng.

| Mã | Quyết định / bề mặt client |
|---|---|
| **SVP-1** | `POST /api/v1/work-orders/{id}/verify` trên phiếu **survey** còn ảnh/clip cột chưa hủy (`withdrawn_at = null`) và chưa quyết (`decision = null`) → **409 `POLE_PHOTOS_UNDECIDED`**, `details.photo_ids` là mảng ID theo `captured_at, uploaded_at, length(photo_id), photo_id` (PP-5). Kiểm sau `RequireAction`, trước mọi thay đổi; phiếu vẫn `done`, không audit `verified`. Ảnh đã reject/confirm/hủy không chặn; không ảnh thì nghiệm thu như cũ. Không tự quyết hay suy nhãn. |
| **SVP-2** | Chỉ áp phiếu khảo sát; **cố ý giữ nguyên** verify của `inspection`, `repair`, `pole_gps_update`. `allowed_actions` vẫn có `verify` ở trạng thái/quyền hợp lệ; WP5 xử lý 409 và dùng `photo_ids` để đưa Quản lý tới các ảnh/clip cần quyết trước khi thử lại. Follow-up vẫn theo WSC-6. |
| **SVP-3** | Giữ **409 `POLE_PHOTO_INCONCLUSIVE`**: ảnh không có nhãn on/off không thể công bố. WP5 hướng dẫn Quản lý `return` phiếu, kỹ sư gán nhãn bằng `PATCH …/pole-photos/{photo_id}/review`, nộp lại rồi Quản lý quyết. Giữ **409 `POLE_VIDEO_NOT_VIEWED`**: chính Quản lý phải mở clip trên Web trước khi confirm (cả on/off), vì quyết định có thể công bố trạng thái/tạo sự cố. Ảnh/clip không dùng thì **reject**, không cần ép confirm; reject clip không đòi xem. Không đổi `/decision`, `/review` hay hai cổng này. |

### PHOTO-REVIEW — kỹ sư sửa nhãn trước khi Quản lý công bố (20/10/2026)

**Mỹ SELF-SIGNED 20/10/2026**, theo R-1…R-3 và D-1…D-5 trong `.ai/tasks/PHOTO-REVIEW.md`.
Các mục PP-11…PP-15 chạm API ⇒ **nền tạm, chờ FW xác nhận**. WP5/WP6 **chưa báo**; Contract văn bản giữ nguyên.
Migration `AddPolePhotoReviews`; thay đổi thêm trường/endpoint, giữ `/decision`, policy `ReviewSurveys` và bốn trường `decision*`.

| Mã | Quyết định / bề mặt client (nền tạm) |
|---|---|
| **PP-11** | Thêm `final_cv_state`, `review_note`, `reviewed_by`, `reviewed_at` vào mọi response `PolePhotoItem` (upload/replay/list/detail/decision/review). **Chưa review: cả bốn null**, không backfill; bộ `cv_state/confidence/model_version/artifact_version/analyzed_at` giữ nguyên. `PATCH /api/v1/work-orders/{id}/pole-photos/{photo_id}/review`, policy `ExecuteWorkOrders`, chỉ **người được giao**, phiếu `in_progress`, ảnh chưa có decision. Body `{final_cv_state: on\|off, review_note?: string\|null}`; 200 trả snapshot. Ngoài quyền role →403; chưa đăng nhập →401; cha ngoài xã/không được giao →404 `WORK_ORDER_NOT_FOUND`; ảnh ngoài phiếu/xã →404 `POLE_PHOTO_NOT_FOUND`. |
| **PP-12** | Nhận on/off cả khi AI null/inconclusive. Trim note, trắng thành null; **khác `cv_state` (kể cả null) phải có note**, tối đa 2000 ký tự. Label sai/thiếu/null hoặc note thiếu/trắng khi cần/quá dài →400 `VALIDATION_FAILED`. Không có reset-null. Review không infer, lưu object, công bố current-status hay tạo fault. Khi confirm, nhãn hiệu lực là `final_cv_state ?? cv_state`; chỉ trả 409 `POLE_PHOTO_INCONCLUSIVE` nếu nhãn hiệu lực vẫn không phải on/off. Reject vẫn hợp lệ. |
| **PP-13** | Cho sửa nhiều lần trước decision; cùng nhãn + note đã chuẩn hóa + reviewer là **no-op**: 200, giữ `reviewed_at`, không audit. Về đúng nhãn AI vẫn giữ dấu review, note có thể null. Phiếu không `in_progress` →409 `WORK_ORDER_NOT_IN_PROGRESS` sau kiểm quyền; ảnh đã quyết →409 `POLE_PHOTO_ALREADY_DECIDED`. Thứ tự khóa **work_order → pole → photo**, đọc lại dưới khóa; mỗi thay đổi review một audit `details_changed` User, snapshot before/after. Review/decision cùng transaction với audit; decision thắng thì review bị từ chối, review thắng thì decision dùng review mới. **Không If-Match** (D-5): `/decision` công bố review mới nhất sau khóa, có thể khác nội dung màn hình Quản lý vừa xem. |
| **PP-14** | Nhãn người đổi (khác AI hoặc AI không kết luận) không mượn score/model AI: current-status mới `out`/`normal` có **`status_confidence=null`**. CHECK current-status nay chỉ cấm confidence khi `unknown`, vẫn giữ range hữu hạn; CHECK history/observation không đổi. Nhãn đúng AI dùng bộ AI gốc. Luật PP-9/PP-10 vẫn áp: on giữ dim/normal **và confidence cũ**, tiến observation clock; ảnh cũ/bằng không apply/tạo fault; không history/baseline, không đóng fault; áp ảnh thì last_sweep_id/last_run_id=null. Audit publication/decision/fault lưu nhãn hiệu lực, nguồn `ai`/`engineer`, reviewer/time/note và bộ AI gốc trong `provenance`. |
| **PP-15** | Off người đổi tạo `lamp_out` **confirmed**, `source_channel=field_report`, `reported_by=reviewed_by`, `status_confidence=null`, `detection_model_version=null`; **`confirmed_by` vẫn là Quản lý**. Off đúng AI giữ nguồn `cv`, score/artifact AI. Cả hai giữ `origin_pole_photo_id`, nguồn dữ liệu/xã/tuyến theo cột và severity cấu hình survey; chống trùng effective lamp_out thuộc `FaultStatusSets.Open` bất kể source. FK reviewer Restrict, CHECK bộ review/note và photo-origin fault; PLAN copy giữ reviewer hoặc loại ảnh cùng fault phụ thuộc. `Down()` từ chối nếu đã có review, known-status không score hoặc photo fault nguồn mới: rollback ứng dụng, giữ schema; không xóa dấu review/bịa score/đổi source để ép rollback. |

### LOGIN-RATE — giới hạn tần suất đăng nhập (19/10/2026)

| | |
|---|---|
| **Decision maker** | Mỹ (Dylan) giao 19/10/2026 sau review sẵn sàng deploy v1; con số 10 / 5 phút do Claude đề xuất. **SELF-SIGNED**, chạm bề mặt API (mã trả về mới) ⇒ chờ FW kế tiếp xác nhận |
| **Consumer** | WP5 (form đăng nhập web), WP6 (màn đăng nhập mobile). **Chưa báo** |

| Mã | Quyết định |
|---|---|
| LG-1 | `POST /auth/login` và `POST /auth/web/login` trả **`429 RATE_LIMITED`** kèm header `Retry-After` (giây) khi một địa chỉ client vượt **10 lần / 5 phút** (cửa sổ cố định; cấu hình `RateLimits:Login`). Hình dạng lỗi như `POST /auth/password/forgot` (Contract v1.8 mục 0, bảng mã lỗi) |
| LG-2 | **Hai endpoint chung MỘT xô** theo địa chỉ, và **mọi** lần thử đều đếm — đúng hay sai mật khẩu. Qua giới hạn thì mật khẩu **không được kiểm** (kể cả đúng) cho tới khi cửa sổ mở lại. Client nên hiện thông báo kèm thời gian chờ từ `Retry-After`, không tự thử lại |
| LG-3 | `refresh`, `logout`, `me` **không** bị giới hạn. Địa chỉ là địa chỉ sau reverse proxy tin cậy (`ForwardedHeaders:KnownProxies`); nhiều máy chung một IP công khai (CGNAT nhà mạng, NAT văn phòng xã) dùng chung xô |

### WO-SURVEY-CHAIN — tạo lịch kiểm tra tiếp từ phiếu khảo sát (20/10/2026)

| | |
|---|---|
| **Decision maker** | Mỹ (Dylan) chốt 20/10/2026 sau review đề xuất của WP5 (Claude + Codex). Chạm bề mặt API (cặp `follow_up` mới, ngữ nghĩa `fault_ids`) ⇒ **SELF-SIGNED, nền tạm**, chờ FW kế tiếp xác nhận. Mở rộng FR-2 ("khảo sát thêm ở BE-15") |
| **Đề xuất gốc bị bác** | Tạo sự cố lúc `verify` phiếu khảo sát và ghi `work_order_fault` vào phiếu khảo sát: duyệt sweep **đã** sinh sự cố `detected` (BE-15/BE-17) nên sẽ trùng, và liên kết thêm lúc verify không được giải phóng nên chặn chính phiếu kiểm tra |
| **Consumer** | WP5 (nút "Tạo lịch kiểm tra" trên phiếu khảo sát). **Chưa báo** |
| **Scope** | WorkOrders (`FollowUp`, `FollowUpKinds`, port `ISurveyFindingLookup`), Survey (`SurveyFindingLookup`). Không migration, không endpoint mới, không đổi hình dạng body/response |

| Mã | Quyết định |
|---|---|
| WSC-1 | `POST /work-orders/{id}/follow-up` nhận cặp **khảo sát → kiểm tra** (thêm vào kiểm tra → sửa chữa). Phiếu khảo sát `verified` có `follow_up` trong `allowed_actions` của Quản lý; khảo sát → sửa chữa vẫn 409 `INVALID_STATE_TRANSITION`, `allowed_follow_up_kinds = ["inspection"]`. Phiếu con có `parent_work_order_id` = phiếu khảo sát và `case_id` = phiếu khảo sát (gốc chuỗi) |
| WSC-2 | Tập mang sang **tính lúc gọi**, không lưu trước: lấy kết quả **mới nhất** của từng cột trong các sweep **đã duyệt** của phiếu (`luminance_history` của `accepted_run_id`, theo `evaluated_at`, rồi `published_at`, rồi `sweep_id` theo độ dài) — chọn mới nhất **trước** rồi mới xét `out`/`dim`, nên lần sau `normal`/`unknown` làm mất phát hiện cũ. Mang mọi sự cố **còn mở** trên cột đó cùng `data_source` và cùng **loại hiệu lực** (`override_fault_type ?? fault_type`: `out → lamp_out`, `dim → lamp_dim`), **kể cả sự cố đã mở từ trước** khảo sát (lúc duyệt sweep nó chặn việc sinh sự cố mới) |
| WSC-3 | Bỏ qua sự cố đang nằm trong phiếu **đang chạy** khác (`released_at IS NULL`), kể cả khi bị lấy **trong lúc** chờ khoá: lọc lại sau khi khoá sự cố, không trả 409 cả request. Không còn gì → 409 `NOTHING_TO_FOLLOW_UP`. Khác nhánh kiểm tra → sửa chữa, nơi sự cố bận vẫn là 409 `FAULT_ALREADY_IN_WORK_ORDER` |
| WSC-4 | Khảo sát liên xã: chỉ mang sự cố thuộc **xã neo** của phiếu khảo sát (`work_order.commune_id`). Xã khác cần phiếu riêng |
| WSC-5 | Phiếu khảo sát **không** có liên kết `work_order_fault` và luồng này **không** tạo sự cố. `fault_ids` vẫn là tập con của tập mang sang; sai → 400 kèm `carried_fault_ids`, nay sắp theo độ dài rồi mã (luật ID độ rộng tối thiểu) ở cả hai nhánh |
| WSC-6 | **17/11/2026, Mỹ chốt — sửa lỗi WP5 đã báo, không chạm bề mặt API.** Tập mang sang xét thêm ảnh/clip cột **của chính phiếu**, đúng xã neo, `decision=confirm`, nhãn `final_cv_state ?? cv_state`, bất kể `status_applied`; bỏ ảnh chưa quyết/reject. Gộp từng cột theo thời gian quan sát tăng dần (`evaluated_at` của history / `captured_at` của ảnh): sweep đặt `classified_as`; ảnh off → out; ảnh on giữ dim/normal nếu đang có, còn lại → normal (luật publisher PP-9/PP-14). `data_source` lấy từ quan sát cuối cùng **đổi** trạng thái (ảnh on giữ dim, ảnh off trên out không tạo sự cố riêng nên giữ nguồn của quan sát trước); chỉ trạng thái cuối mới ánh xạ qua `FaultFor` (out → lamp_out, dim → lamp_dim). Hoà giờ sweep–ảnh: sweep thắng; hai ảnh: `decided_at`, rồi độ dài `photo_id`, rồi ordinal (tăng dần); sweep giữ tiebreak WSC-2. Không sinh fault, không đổi port / request / response / mã lỗi / schema. |

### CLAUDE-MD-CLEANUP — chỗ lệch tìm ra khi rà CLAUDE.md (20/10/2026)

| Mã | Chỗ lệch | Xử lý |
|---|---|---|
| CLAUDE-MD-1 | Contract tự mâu thuẫn về nguồn `lamp_out` / `lamp_dim`: `api-contract-v1.1.md:285` nói chỉ từ CV, `:703` (BE-41) cho Kỹ sư hiện trường báo tại chỗ (`field_report`); code nhận cả hai (`FaultReportService`), và ảnh cột người sửa nhãn cũng sinh `field_report` (PP-15) | Sửa câu `:285` ở lần lên version kế tiếp; không đổi hành vi |
| CLAUDE-MD-2 | Tóm tắt đầu file này (dòng 13) ghi D-R25…D-R28 "còn chờ quyết", nhưng **D-R28 = A** đã chốt ở BE-15 Phase 1 (02/10, mục *BE-15 Phase 1 — chốt*) | **Đã sửa** câu tóm tắt cùng PR; D-R25, D-R27 vẫn chờ |

### LAMP-COUNT — cột cần đôi: số bóng trên một bộ đèn (21/10/2026)

| | |
|---|---|
| **Decision maker** | Mỹ (Dylan) chọn hướng **A** ngày 21/10/2026: một bản ghi `fixture` mang số bóng giống nhau lắp cùng lúc, **không** mở nhiều bóng đang dùng trên một cột (hướng B). Giữ D-11 (BE-REVIEW-02): mỗi cột tối đa một bản ghi bóng đang dùng. Chạm bề mặt API (trường mới) ⇒ **SELF-SIGNED, nền tạm** |
| **Consumer** | WP5 (form / import tài sản, popup bản đồ), WP6 (chi tiết cột). **Chưa báo** |
| **Scope** | Assets, Map, WorkOrders, Statistics; migration `AddFixtureLampCount`; mock `mock-poles.geojson` / `mock-pole-detail.json` thêm `lamp_count: 1`; spec sinh lại |

| Mã | Quyết định |
|---|---|
| LMC-1 | Cột `fixture.lamp_count integer NOT NULL` (migration backfill `1` cho bóng hiện có rồi **bỏ default** — EF luôn ghi giá trị), CHECK `ck_fixture_lamp_count` = `1..4` (trần bắt lỗi gõ công suất vào ô số bóng). Bóng hiện có tự thành 1. **`lamp_watt` là công suất MỘT bóng** — tổng = `lamp_count × lamp_watt`, không lưu |
| LMC-2 | `POST /assets/fixtures` nhận `lamp_count?` (1..4, vắng = 1; ngoài khoảng → 400). Import bóng: cột `lamp_count` **tuỳ chọn**, ô trống / thiếu cột = 1, ngoài 1..4 → lỗi theo dòng. Không có PUT: đổi số bóng = ghi bóng cũ đã tháo (`removed_date`) rồi thêm bản ghi mới, như thay bóng |
| LMC-3 | `lamp_count` xuất hiện ở mọi chỗ có `lamp_watt`: `properties` của `GET /map/poles` (**nullable**, `null` khi cột không có bóng đang dùng), `fixture` của `GET /map/poles/{id}`, `active_fixture` của danh sách tài sản, `GET /work-orders/{id}/poles`, `GET /statistics/warranty` (cả CSV) |
| LMC-4 | **Trạng thái đèn vẫn theo cột**, không theo bóng: CV và đỉnh lux mỗi cột không tách được hai bóng. Cột hai bóng tắt một → CV thấy ON, lux tụt so với baseline → `dim`. Thay bộ đèn (đổi số bóng) là bản ghi `fixture` mới nên baseline cũ không còn dùng (khuôn sẵn có của baseline theo bóng) |

### BE-35 — giám sát job nền và dung lượng lưu trữ (22/10/2026)

| | |
|---|---|
| **Decision maker** | Mỹ (Dylan), 22/10/2026 — D-1…D-10 của Phase 1 (`.ai/results/BE-35-p1.md`) theo đề xuất, **D-8 bỏ qua**; D-7 đổi kênh sang **email** (Mỹ, 22/10, khi hiện thực). **SELF-SIGNED**, chạm API (chỉ thêm), đã hợp nhất vào **Contract v1.15 mục 4.10**, nền tạm tới FW kế tiếp |
| **Consumer** | WP5 (màn Quản trị hệ thống). Mobile không dùng. **Chưa báo** |
| **Scope** | Admin (endpoint, 2 job), Persistence (`scheduled_job` + 2 cột), Shared (`IObjectInventory`, `StoredObjectColumn`), Survey / WorkOrders / Citizen (khai bảng ảnh); migration `AddSystemMonitoring` |

| Mã | Quyết định |
|---|---|
| SM-1 | Capability mới **`MonitorSystem` = [system_admin]**. Quản lý theo dõi từng sweep qua BE-17 như cũ |
| SM-2 | **`GET /admin/system/status`** — một request cho cả màn: `jobs[]`, `survey_processing`, `storage` (Contract v1.15 mục 4.10). Toàn hệ thống, không chia theo xã |
| SM-3 | Trạng thái job: `running` (lease còn hạn) > `stalled` (đến hạn quá `Jobs:PollSeconds + Jobs:LeaseSeconds` = 315 s mặc định mà không ai giữ lease, hoặc job chưa có dòng) > `failing` (`consecutive_failures > 0`) > `ok`. So bằng `now()` của DB. Liệt kê job **bản build đăng ký**, không phải mọi dòng của bảng |
| SM-4 | `scheduled_job` thêm `last_failed_at` (giữ qua lần thành công) và `consecutive_failures` (về 0 khi thành công); CHECK `ck_scheduled_job_consecutive_failures` (đếm > 0 thì phải có `last_failed_at`). Không bảng lịch sử từng lượt |
| SM-5 | Đĩa: `statfs` trên **`Monitoring:DiskPath`** (mặc định thư mục của app — trên VPS một đĩa nó nằm cùng đĩa với volume Docker), `null` khi không đo được. Bucket: `object_count` / `bytes` **cộng từ dòng DB** (ảnh gốc + thumbnail) qua `StoredObjectColumn` mỗi module khai; database: `pg_database_size` |
| SM-6 | Job **`storage_reconciliation`** (ngày một lần): đọc key từ dòng **trước**, rồi liệt kê bucket (ListObjectsV2). Mồ côi = object không dòng nào trỏ tới, cũ hơn **`Monitoring:OrphanGraceHours`** (24); thiếu = dòng trỏ tới object không còn. Mẫu ≤ 20 key mỗi loại, một dòng mỗi bucket trong `storage_reconciliation` (ghi đè). **Chỉ báo cáo, không xoá** — xoá là ticket riêng có chữ ký |
| SM-7 | Job **`storage_capacity`** (15 phút): trống dưới **`Monitoring:LowDiskRatio`** (0,15) mở một đợt trong `storage_alert` (`ux_storage_alert_open`: tối đa một đợt mở) và **gửi email** cho mọi `system_admin` đang hoạt động, một lần mỗi đợt; lên lại trên ngưỡng thì đóng đợt. **Lệch đề xuất D-7** (thông báo `storage_low` trong app): `notification.commune_id` bắt buộc và lọc theo xã, đĩa không thuộc xã nào — không thêm type thông báo, §5.9 không đổi. Không gửi được cho **ai** ⇒ job `failing`, lần sau gửi lại; gửi được cho **một số** ⇒ không gửi lại (một địa chỉ hỏng không làm người khác nhận thư mỗi 5 phút), job `failing` kèm username người bị lỡ. Không có Quản trị nào đang hoạt động ⇒ đợt vẫn đánh dấu đã báo, chỉ ghi log |
| SM-8 | **Giới hạn đã biết:** worker chết thì không job nào báo được (D-8 bỏ qua) — chỉ thấy `stalled` khi có người mở màn. Ngưỡng không có vùng trễ: dung lượng dao động quanh 15 % có thể sinh nhiều đợt / nhiều thư |

### BE-33 — cấu hình hệ thống do Quản trị sửa (22/10/2026)

| | |
|---|---|
| **Decision maker** | Mỹ (Dylan), 22/10/2026 — D-1…D-8 của Phase 1 (`.ai/results/BE-33-p1.md`) theo đề xuất. **SELF-SIGNED**, chạm API (chỉ thêm), đã hợp nhất vào **Contract v1.16 mục 4.11** (+ một trường ở 5.1), nền tạm tới FW kế tiếp |
| **Consumer** | WP5 (màn Quản trị hệ thống; biểu đồ chi tiết cột). Mobile không dùng. **Chưa báo** |
| **Scope** | Persistence (`system_setting`, `system_setting_change`, `SystemSettingValues`), Admin (endpoint), Survey (snapshot của run), Map (chi tiết cột, bản đồ thiết bị), Telemetry (`NodeSilence`, job `node_offline`); migration `AddSystemSettings`. `IotOptions` và `Frames:DimThresholdRatio` **bị gỡ** |

| Mã | Quyết định |
|---|---|
| SET-1 | **Thu phạm vi task list:** chỉ hai khoá `dim_threshold_ratio` (0.50–0.95, mặc định 0.80) và `iot_offline_after_minutes` (5–1440, số nguyên, mặc định 60). "Loại đèn / loại sự cố" **không** thành danh mục sửa được (enum khoá cứng, Contract mục 3.1); "trọng số ưu tiên" chờ công thức CV-16 (P-1) |
| SET-2 | **Một nguồn:** bảng `system_setting`, migration seed giá trị đang chạy; khoá **ra khỏi appsettings** (`Iot:OfflineAfter`, `SurveyProcessing:Frames:DimThresholdRatio` không còn được đọc). CHECK miền theo từng khoá sinh từ `SystemSettingKeys.All` |
| SET-3 | **Lịch sử:** `system_setting_change` append-only (trigger `luxmap_reject_processing_mutation` + `IImmutableRecord`), không dùng `audit_event` vì bảng đó bắt buộc `commune_id`. Gửi đúng giá trị đang có → không ghi |
| SET-4 | **Không cache:** mỗi lượt dùng đọc bảng (chi tiết cột, bản đồ thiết bị, mỗi lượt job, mỗi run khảo sát) |
| SET-5 | **Ngưỡng `dim` chụp theo run:** đọc lúc claim, ghi vào `settings_snapshot.frames.dim_threshold_ratio` (đúng chỗ run cũ đã ghi). Không phân loại lại dữ liệu đã có |
| SET-6 | **`GET /map/poles/{pole_id}`:** mỗi điểm `luminance_history[]` thêm `dim_threshold_ratio` của run (chỉ thêm, `null` nếu run không ghi); `luminance_baseline.dim_threshold_ratio` = ngưỡng đang áp, nay từ cấu hình |
| SET-7 | **Sửa lỗi lộ ra khi ngưỡng offline đổi được:** job `node_offline` kiểm trùng theo **lần im lặng** (`detected_at > last_report_at`), không theo `detected_at` chính xác — trước đây ngưỡng đổi giữa một lần im lặng sẽ sinh sự cố thứ hai. Unique index `ux_fault_origin_node_id_detected_at` giữ nguyên cho hai lượt cùng ngưỡng |

### ASSET-COMMUNE-NAME — tên xã trên dòng kiểm kê (23/10/2026)

| | |
|---|---|
| **Decision maker** | Mỹ (Dylan), 23/10/2026 — yêu cầu trực tiếp. **SELF-SIGNED**, chạm API (chỉ thêm), đã hợp nhất vào **Contract v1.17 mục 5.3.1** (23/10, sau khi BE-33 lấy v1.16), nền tạm tới FW kế tiếp |
| **Consumer** | WP5 (bảng kiểm kê cột / tuyến / mạch / tủ điện). Mobile không dùng `/assets`. **Chưa báo** |
| **Scope** | `PoleListItem`, `SegmentListItem`, `FeederListItem`, `CabinetListItem` (và chi tiết bọc chúng: `GET /assets/{kind}/{id}`). Không migration. Bản đồ `/map/…` không đổi |

| Mã | Quyết định |
|---|---|
| ACN-1 | Thêm **`commune_name`** (chuỗi, luôn có) ngay sau `commune_id` trên bốn dòng kiểm kê — tên **hiện tại** của `administrative_unit`, đọc lúc trả (subquery theo khoá), không lưu lên tài sản: đổi tên xã ở `/admin/communes` là mọi dòng đổi theo |

### BE-34 — registry phiên bản, firmware, "kết quả nào do phiên bản nào" (23/10/2026)

| | |
|---|---|
| **Decision maker** | Mỹ (Dylan), 23/10/2026 — D-1…D-9 của Phase 1 (`.ai/results/BE-34-p1.md`, bản sửa sau review Codex `-p river`) theo đề xuất. **SELF-SIGNED**, chạm API (chỉ thêm), đã hợp nhất vào **Contract v1.18 mục 4.12**, nền tạm tới FW kế tiếp |
| **Consumer** | WP5 (màn tra cứu phiên bản). WP6 (D-7: ý nghĩa `module_firmware_version_id` / `profile_id`; giới hạn 200 ký tự). Nhóm IoT — Đạt (D-6: header firmware trên kênh HTTP; **13/11: VR-10, VR-11**). WP4 (gom cụm CV-15 phải ghi `clustering_model_version`). **Chưa báo** — tin soạn sẵn 13/11, chờ Mỹ gửi |
| **Scope** | Persistence (`ArtifactVersion` chuyển từ Survey, `ArtifactRegistry`), Telemetry (`iot_node.firmware_version_id`, `iot_node_firmware`, heartbeat), Survey (nguồn gốc trên `survey_raw_file`), Shared (`VersionedResultColumn`), Admin (3 endpoint); migration `AddVersionTraceability` |

| Mã | Quyết định |
|---|---|
| VR-1 | Registry `artifact_version` chuyển **code** xuống `LuxMap.Persistence.Versions`; bảng không đổi. Thêm thành phần `node_firmware`, `lux_module_firmware` |
| VR-2 | `artifact_hash` nullable **chỉ** cho hai thành phần firmware. ⚠️ CHECK viết `(artifact_hash IS NOT NULL AND artifact_hash ~ …)` — bản đầu thiếu `IS NOT NULL` cho `cv_model` hash NULL lọt (NULL CHECK = qua); bắt được ở phép thử migration |
| VR-3 | `artifact_version.created_by` (FK `app_user`, Restrict) — người đăng ký tay; server ghi thì NULL |
| VR-4 | Firmware thiết bị: `iot_node.firmware_version_id` (bản đang chạy) + bảng bất biến `iot_node_firmware` (thiết bị, phiên bản, `first_seen_at`, FK ghép `(node_id, commune_id)`), chỉ ghi khi **đổi**, dưới khoá thiết bị. **Không** `IAudited` trên `IotNode` (guard audit sẽ vỡ mọi heartbeat) |
| VR-5 | Heartbeat MQTT `firmware_version`: cắt khoảng trắng, 1–100 ký tự, không ký tự điều khiển; sai thì thiết bị vẫn được đánh dấu sống, firmware **không** lưu, log cảnh báo. Kênh HTTP chưa ghi firmware (D-6, chờ Đạt) |
| VR-6 | `node_offline` **không** ghi firmware vào `detection_model_version` (cột của model CV) — tra qua `iot_node_firmware` tại `detected_at` |
| VR-7 | Nguồn gốc phiên khảo sát lưu trên **dòng `survey_raw_file`** của file nói ra nó (lệch D-7 "lên sweep": upload không chạm sweep `IAudited`, ghi lên sweep sẽ đòi một audit mỗi lần upload). `capture_config` mang đủ 5, `lux_log` chỉ id firmware module. Không từ chối vì id chưa đăng ký. Ba trường chữ ≤ 200 ký tự (đếm theo Unicode scalar như `char_length`), không ký tự điều khiển / surrogate lẻ, sai → 400 (giới hạn **mới**; `\u0000` hợp lệ trong JSON nhưng không lưu được vào text — Codex review) |
| VR-8 | Mỗi module khai cột phiên bản của mình (`VersionedResultColumn`: Id / Text / ComposedText / ViaParent), Admin đếm bằng SQL. Chuỗi ghép khớp khi **bằng** phiên bản hoặc **bắt đầu bằng phiên bản + `+`**, không LIKE. `work_order_pole_photo.artifact_version` cố ý không đếm (cùng ảnh với `model_version`). `VersionedResultColumnTests` đỏ khi một FK tới registry hay cột `*model_version` / `*artifact_version` chưa khai |
| VR-9 | `Down()` của migration **từ chối có thông điệp** khi registry đã có dòng firmware / đăng ký tay; dựng lại NOT NULL bằng `ALTER` trần (AlterColumn sinh `UPDATE` bị trigger bất biến chặn, kể cả khi 0 dòng) |
| VR-10 | **Lỗ phát hiện 13/11/2026 — CHƯA SỬA, chờ nhóm IoT (Đạt).** Đường IoT mới của IOT-DIAGNOSTICS (`LuxMap.Modules.IOT` + `LuxMap.IotBridge`, PR #213 / #235 / #239 / #240) **không ghi phiên bản nào**: telemetry (lux, V, mA, mW) lưu trong `telemetry.sqlite` **trên bridge**, bản tin `TelemetryRequest` không có trường firmware, heartbeat gateway `luxmap/gateways/{id}/heartbeat` chỉ là payload `"1"`. Vi phạm luật BE-34 của `CLAUDE.md` ("telemetry (IOT-09) phải ghi phiên bản **lúc sinh ra**"): mẫu điện không truy được firmware nào đo ra. Thêm vào đó, heartbeat MQTT có `firmware_version` của VR-5 chỉ chạy khi `Lighting__Channel=mqtt`; mặc định `http` và `deploy/.env` trên VPS không đặt khoá này ⇒ **production hiện không ghi firmware ở đường nào**. **Đề xuất (chờ Đạt):** heartbeat gateway đổi thành JSON `{schema_version, firmware_version, node_firmware?}` (vẫn nhận `"1"` cũ), bridge lưu `firmware_version` theo thiết bị kèm `first_seen_at` (chỉ khi đổi, như VR-4) và đính `firmware_version` vào từng mẫu telemetry lúc nhận; backend khi đọc khớp chuỗi đó vào `artifact_version` (`node_firmware`) qua `ArtifactRegistry`, không viết lại mẫu cũ. Mẫu đã lưu trước khi sửa giữ nguyên, ghi rõ là **không rõ firmware** — không suy từ bản hiện tại |
| VR-11 | **D-6 thành câu hỏi kiến trúc (13/11/2026):** kênh HTTP / MQTT cũ trong `Modules.Telemetry` (`/api/v1/device/…`, `iot_node`, `lighting_command`) và bridge mới (`/api/v1/iot/…`) cùng tồn tại, cùng điều khiển ON/OFF/AUTO. Trước khi thêm header `X-Firmware-Version` cho kênh HTTP cũ, nhóm phải chốt: đường cũ còn dùng cho testbed không, hay bridge đã thay nó. Nếu bridge thay ⇒ D-6 bỏ, VR-10 là chỗ duy nhất cần sửa, và đường cũ cần ticket gỡ hoặc đánh dấu legacy |
| VR-12 | Chẩn đoán số bóng sáng (`LampCountEstimator`, `GET /iot/nodes/{id}/diagnostics`) là phát hiện tự động nhưng **tính lúc đọc, không lưu**, và response không kèm phiên bản thuật toán (ngưỡng dải dòng điện, 25 mẫu, 15 phiếu đều là hằng số trong code). Chưa vi phạm luật lưu kết quả; nếu sau này kết quả này sinh sự cố hay được lưu / thống kê, phải ghi phiên bản thuật toán lúc sinh ra (`VersionedResultColumn`) |

### SRS-FLOW — chốt luồng nghiệp vụ trước khi viết SRS / SDS (25/10/2026)

| | |
|---|---|
| **Decision maker** | Mỹ (Dylan), 25/10/2026 — trả lời 21 câu hỏi điểm chặn do Claude và Codex (`-p river`, chỉ đọc) soạn từ Phiếu v1.4, `docs/state-machines.md`, drift này; bằng chứng từng câu đã kiểm lại theo dòng. Mục chạm API là **SELF-SIGNED**, nền tạm tới FW kế tiếp |
| **Consumer** | WP4 (SF-3, SF-18…SF-20), WP5 (SF-5, SF-6, SF-14, SF-16), WP6 (SF-8), nhóm IoT — Đạt (SF-10, SF-11). **Chưa báo** |
| **Scope** | Chỉ quyết định. Chưa đổi code, chưa migration. Mỗi mục có cột "Việc kéo theo" là ticket chưa mở |

| Mã | Luồng | Quyết định | Chạm API | Việc kéo theo |
|---|---|---|---|---|
| SF-1 | Khảo sát | SRS / SDS mô tả khảo sát thực địa là **luồng chính có cổng**: sweep `field` dừng ở `video_clock` (`VIDEO_DEVICE_MAPPING_PENDING`) tới khi xong D-07 (WP6) và có model (WP4). Không viết như đã vận hành | Không | — |
| SF-2 | Khảo sát | NFR *"review and correct … pole associations"*: **thêm thao tác sửa ghép cột** khi duyệt sweep (Quản lý gán lại quan sát sang cột đúng). Dời cột không thay được việc này | **Có** (thêm) | Ticket BE mới: hình dạng + audit |
| SF-3 | Khảo sát | `segment_outage` do **BE sinh khi duyệt sweep**: ≥ **N = 3** cột `out` / `dim` liền nhau dọc tuyến (thứ tự `position`) → **một** sự cố cấp đoạn (CV-15, `cluster_id`). N là `system_setting`, cấu hình được. Hiện không gì sinh `segment_outage` | **Có** (ngữ nghĩa) | Ticket BE mới; khoá `system_setting` mới; ghi phiên bản lúc sinh (BE-34, VR-8) |
| SF-4 | Khảo sát | **D-R21 thành nền chính thức** cho SRS. **D-R24 giữ khung**, chờ số ISO / shutter / WB từ buổi quay thử | Không | Điền số D-R24 sau buổi quay thử |
| SF-5 | Sự cố | Severity mặc định **giữ**: `lamp_out` = medium, `lamp_dim` = low, gần POI nhạy cảm tăng một bậc; Quản lý sửa tay qua `PATCH /faults/{id}` | Không | Bỏ chữ "tạm" ở dòng severity mục BE-15 |
| SF-6 | Công dân | Báo cáo `pole_damaged` / `other`: `accept` **mở phiếu kiểm tra** (PC-10), không thêm `fault_type` | **Có** (thêm) | Ticket BE mới (PC-10) |
| SF-7 | Công dân | Ảnh công dân giữ **90 ngày rồi tự xoá** (đóng phần thời hạn của CQ-9). Ngoại lệ có tên của D-R16 — D-R16 chỉ nói dữ liệu tài sản | Không | Job xoá trên `scheduled_job` (nợ tự xoá ở CQ-9) |
| SF-8 | Offline | Xung đột `POST /sync/push`: **server thắng**; app hiện thao tác bị bỏ kèm `reason`, tải lại `server_state` | Không | Báo WP6 |
| SF-9 | IoT | Luật pilot: **offline + OFF bất thường + dòng điện bất thường** (Phiếu mục b, *Operating Condition Analysis*) | **Có** (ngữ nghĩa) | Ticket BE mới: luật OFF / dòng; ngưỡng vào `system_setting` |
| SF-10 | IoT | Sở hữu: **Đạt** giữ bảng telemetry + ingest (I-11, IOT-09/10); **WP2** giữ luật sinh sự cố (đi qua audit, `FaultStatusSets`, thông báo) | Không | Báo Đạt |
| SF-11 | IoT | **`runtime_decline` đổi nghĩa**, giữ tên: *bất thường vận hành theo mạch* — OFF ngoài lịch, hoặc dòng lệch ngưỡng; chi tiết ở trường lý do. Hết nghĩa "suy giảm runtime pin" (solar đã bỏ ở v1.6). Không thêm giá trị enum | **Có** (ngữ nghĩa, không BREAKING) | Sửa Contract mục 1 (`:290`, `:294`) ở lần lên version kế tiếp |
| SF-12 | IoT | Feeder hỗ trợ điều tra bằng **hiển thị topology, người điều tra tay**; không tự gom sự cố theo feeder | Không | — |
| SF-13 | IoT | Sự cố tủ điện (`node_offline`, `runtime_decline`) **chỉ xử lý online** — thiết bị chỉ có trên testbed. Giữ giới hạn JB-9 | Không | — |
| SF-14 | Giám sát | Báo cáo của Cấp giám sát: ba thống kê hiện có (ST-1…) **+ lịch sử bảo trì**, xuất CSV | **Có** (thêm) | Ticket BE mới |
| SF-15 | Quản trị | *"Manage user roles and permissions"* = **gán vai trò + xã cho tài khoản**; ma trận quyền **cố định** (`LuxMapPolicies.Matrix`), SRS công bố ma trận | Không | — |
| SF-16 | Quản trị | *"Monitor system operation / view system logs"* = `GET /admin/system/status` **+ màn xem audit trail** (lọc thời gian / loại). Log kỹ thuật Serilog xem trên server. Hiện chưa có endpoint đọc `audit_event` | **Có** (thêm) | Ticket BE mới; capability mới cho `system_admin` |
| SF-17 | NFR | *Processing Turnaround*: phiên nộp trong đêm có kết quả **trước 07:00 sáng hôm sau** | Không | Đo trên VPS khi có sweep `field` |
| SF-18 | Đánh giá | Kết quả field verification (tấm lọc ND, lux kế, mắt thường cho `out`) lưu **trong phiếu kiểm tra** của hệ thống (`observation` + `LuxReading`), có audit và phiên bản model | Không | Quy trình ghi — kiểm `observation` đủ trường cho D-R23 |
| SF-19 | Đánh giá | Độ lặp lại: **≥ 3 lượt khác đêm** trên cùng cột, báo **CV%** | Không | — |
| SF-20 | Đánh giá | Độ chính xác ghép cột: so với **`pole_id` gán tay** trên mẫu video, báo kèm khoảng cách trung bình giữa các cột | Không | Chọn mẫu + người gán |


## WO-CANCEL-REQUEST — kỹ sư xin hủy / từ chối nhận lịch (26/10/2026)

**SELF-SIGNED:** Mỹ (Dylan) ủy quyền Claude chốt D-1…D-14 ngày 26/10. Hợp nhất Contract **v1.19** cùng code;
WP5 / WP6 chưa xác nhận, nền tạm tới FW kế tiếp. Im lặng 3 ngày làm việc = **ESCALATE** vì chạm API.

| Mã | Quyết định / bề mặt và giới hạn |
|---|---|
| CR-1 | Năm cột trên work_order, trạng thái phụ none/pending/rejected, audit giữ lịch sử; không đổi wo_status. Chỉ assigned, cả inspection/repair/survey; không chạm sweep/video/lux/GPS |
| CR-2 | POST request-cancellation (ExecuteWorkOrders, reason), reject-cancellation (ManageWorkOrders, reject_reason); trim 1…500 UTF-16; sai cạnh 409 INVALID_STATE_TRANSITION. Xin lại sau rejected, không cooldown. Ngoài xã/người không được giao 404 |
| CR-3 | Cả năm trường trên item/detail/agenda/bundle; filter cancellation_request_status một giá trị, badge từ total pending; hai allowed_actions. Polling 30–60 s, không realtime |
| CR-4 | Giao lại/bỏ giao/cancel/start/complete/verify reset; PATCH ngày thật đổi reset = hết hiệu lực, không phải duyệt. No-op, title/vật tư giữ. Thông báo xin tới manager hoạt động phủ xã neo; bác tới assignee. Không manager vẫn pending+audit, không fallback. Audit/notices cùng SaveChanges |
| CR-5 | D-9: màn hình cũ tác động lên yêu cầu hiện tại; xmin chỉ canh race đang chạy, không nhận version/request id của client. Không thêm precondition cho assignee/cancel/reject. WP5/WP6 xác nhận nghĩa dời lịch và giới hạn này ở FW |
| CR-6 | D-10: online-only, WP6 lưu nháp chưa gửi; không sync op mới/không nới CHECK sync. Start đang chờ phải đẩy trước rồi xét xin; start sau pending reset yêu cầu. Op lạ không tự block các op sau. WP6 xác nhận thứ tự hai kênh và cache generated_at |
| CR-7 | Giao lại kèm ngày khác (Mỹ yêu cầu 26/10, nhánh 1a của luồng duyệt): `PUT /assignee` nhận thêm `scheduled_date` / `due_date` tuỳ chọn, atomic với đổi người, một audit `reassigned`. Ngày sai hoặc kèm bỏ giao → 400, không đổi gì. Cùng người + ngày thật đổi = dời lịch (`details_changed`, `rescheduled`, reset yêu cầu). Chỉ thêm; không migration; Contract **v1.20** `SELF-SIGNED`, WP5 xác nhận ở FW kế tiếp |


## AI-DAYNIGHT — gate ngày/đêm cho API thử ảnh (03/11/2026)

- **Decision:** gate chỉ áp cho endpoint thử tay `POST /api/v1/ai/detect`. `day` và `unknown` trả
  `{classification, confidence_percent, daynight_model_version}`; `night` có thêm `model_version`,
  `width`, `height`, `count`, `detections` của YOLO. Day/unknown không có các trường YOLO, kể cả null/[];
  night có `detections: []` nghĩa là YOLO đã chạy nhưng không tìm thấy đèn.
- **Decision maker:** **Mỹ**, ngày chốt **03/11/2026**.
- **Chạm API:** Có: response 200 của `POST /ai/detect` đổi thành union. OpenAPI `oneOf` với hai schema
  có enum classification rời nhau `[day, unknown]` và `[night]`; confidence_percent giới hạn 0..100.
- **Nền:** **SELF-SIGNED, nền tạm tới FW**. Không đổi version Contract.
- **Consumer cần báo:** WP5 (web). WP6 và WP4 không dùng endpoint này theo AI-1.
- Model float32 `[1,3,224,224]` → `[1,2]`, metadata `{0: 'day', 1: 'night'}`, output đã softmax.
  Unknown là backend abstention khi max(P(day),P(night)) dưới ngưỡng 0.7 (cấu hình trong khoảng mở 0..1)
  hoặc hòa điểm; không phải lớp model hay bộ phát hiện ảnh ngoài phân phối.
- `confidence_percent` là max(P(day),P(night)) × 100, làm tròn hai chữ số, không phải độ chính xác tập test.
  Confidence của từng detection vẫn là score YOLO 0..1.
- `daynight_model_version` lấy từ MediaArtifact băm model SHA-256, class mapping, input/output shape,
  tiền xử lý và ngưỡng/quy tắc unknown. Đổi ngưỡng là đổi version. `model_version` ở night vẫn là YOLO.
- Tiền xử lý: xoay EXIF, RGB /255, resize cạnh ngắn 224 bilinear, center crop224, mean=0/std=1.
  Kiểm shape/class metadata khi nạp. Không khẳng định ImageSharp bit-identical với Pillow.
- Endpoint **không ghi DB**, không đăng ký artifact_version. Policy ReviewSurveys và JPEG-only giữ nguyên.
  **Pipeline khảo sát KHÔNG đổi**; Citizen và ảnh cột cũng không qua gate này.

## POLE-VIDEO — clip một đèn gắn vào ảnh cột (04/11/2026)

**Mỹ SELF-SIGNED 04/11/2026**, theo D-1…D-14 trong `.ai/tasks/POLE-VIDEO.md`. Các mục chạm API ⇒ **nền tạm, chờ FW xác nhận**; WP5 / WP6 **chưa báo**; Contract văn bản giữ nguyên.
Lược đồ (PV-a, 17 cột `video_*` trong `work_order_pole_photo`) ghi ở `docs/database/erd.md`; ticket chia ba PR (PV-c1 đọc clip + ghi lượt xem, PV-c2 upload + luật nhãn, PV-c3 buộc xem trước khi xác nhận). Mục dưới thêm dần theo từng PR.

| Mã | Quyết định / bề mặt client (nền tạm) |
|---|---|
| **PV-1** | `GET /api/v1/work-orders/{id}/pole-photos/{photo_id}/video` (PV-c1, D-9): MP4 của ảnh cột **qua API** (BE-11 quy tắc 1), `Cache-Control: no-store`, `Accept-Ranges: bytes`. Quyền `ReadWorkOrders` (như `/original`); phạm vi phiếu và xã của ảnh kiểm như `/original`. Ảnh **không có clip** ⇒ **404 `POLE_VIDEO_NOT_FOUND`** |
| **PV-2** | Range (RFC 9110 §14): **một** khoảng `bytes=a-b` / `a-` / `-n` ⇒ **206** + `Content-Range: bytes a-b/size` + `Content-Length` đúng đoạn (cắt `b` về cuối clip); store chỉ đọc đúng đoạn (`IObjectStore.OpenRangeAsync`, S3 `ByteRange`). Không có `Range`, đơn vị khác `bytes`, nhiều khoảng hoặc sai cú pháp (kể cả `5-3`) ⇒ **bỏ qua**, trả **200** cả clip. Khoảng bắt đầu sau cuối clip hoặc `-0` ⇒ **416** + `Content-Range: bytes */size` + lỗi `RANGE_NOT_SATISFIABLE` (`details.size`, `details.correlation_id`). Chưa hỗ trợ `If-Range`, `HEAD` |
| **PV-3** | Lượt mở clip của **người có `ReviewSurveys` (Quản lý)** được ghi (D-13): lần đầu họ mở một clip **chưa quyết** ⇒ `video_viewed_by/at` + **một** audit `viewed` (`AuditAction.Viewed`, entity `work_order`); các request Range của cùng người đó sau đó, hay người khác không có quyền quyết (kỹ sư, giám sát, quản trị), hay clip đã quyết, **không** ghi. Cột chỉ giữ **người mở gần nhất**: hai Quản lý luân phiên mở thì người trước mất dấu (luật buộc xem ở PV-c3 sẽ đòi đúng người quyết). Đây là rào cản, không chứng minh có xem. Ghi xong mới stream; object thiếu (503 `STORAGE_OBJECT_MISSING`) thì **không** ghi |

### POLE-VIDEO PV-c2 — upload clip một đèn, kết quả là một ảnh cột (05/11/2026)

**Mỹ SELF-SIGNED 04/11/2026** (D-2, D-3, D-4, D-5, D-6, D-7, D-8, D-14 trong `.ai/tasks/POLE-VIDEO.md`). Chạm API ⇒ **nền tạm, chờ FW xác nhận**; WP5 / WP6 **chưa báo**; Contract văn bản giữ nguyên. PV-1…PV-3 (đọc clip, Range, lượt xem) ở mục POLE-VIDEO PV-c1.

| Mã | Quyết định / bề mặt client (nền tạm) |
|---|---|
| **PV-4** | `PUT /api/v1/work-orders/{id}/pole-videos/{client_op_id}`: body là **MP4 thô** (stream sang kho, không multipart, không đệm RAM), `Content-Length` **bắt buộc** (thiếu / chunked ⇒ 400), tối đa **100 MiB** (413 `UPLOAD_TOO_LARGE`; Caddy chặn riêng route này ở 104 857 600). Query `pole_id`, `captured_at`, `lat`, `lng` (khoá lạ ⇒ 400); header `X-Content-SHA256` (64 hex thường). `captured_at` ISO 8601 có Z / offset, **lùi ≤ 7 ngày và tới ≤ 5 phút** so với giờ server, ngoài ra 400 (ảnh cột chưa có biên này — nợ). Quyền `ExecuteWorkOrders`, người được giao, phiếu `in_progress`, cột thuộc tập WO-12 — kiểm **trước** khi nhận thân clip (409 `POLE_NOT_IN_WORK_ORDER` / `WORK_ORDER_NOT_IN_PROGRESS`) và kiểm lại sau khi nhận, trong giao dịch ngắn (phiếu đóng giữa chừng ⇒ không có dòng nào) |
| **PV-5** | Kết quả là **một dòng ảnh cột** (`PPH-…`): ảnh = **frame đại diện** (frame gần trung vị confidence nhất của các frame đồng thuận; clip không có kết luận thì frame giữa). Response là `PolePhotoItem` + khối **`video`** mới (null với ảnh thường): `duration_ms`, `byte_count` (của **clip**), `sha256`, `sampled_frames`, `on_frames`, `off_frames`, `daylight_frames`, `confidence_min/median/max` (trên mọi frame có nhãn; null nếu không frame nào), `median_luma`, `hdr`, `reason_code`, `viewed_by/at`, `video_url`. List / detail `/pole-photos` trả khối này; `/review`, `/decision`, công bố trạng thái cột và sự cố `lamp_out` dùng **nguyên** (D-1 phương án C). `data_source` lấy từ **cột**, không từ client (D-7) |
| **PV-6** | Idempotency: `client_op_id` ở path, chung không gian `(uploaded_by, client_op_id)` với ảnh; `request_hash` = SHA-256 của `{kind=video, phiếu, cột, captured_at µs UTC, lat, lng, sha256 clip}`. Gửi lại cùng nội dung ⇒ **200** snapshot đã lưu, **không đọc body, không chấm, không ghi, không audit**; khác nội dung ⇒ 409 `IDEMPOTENCY_CONFLICT`; hai lần đua nhau ⇒ một dòng (ràng buộc unique + replay). Khoá object clip `pole-videos/{phiếu}/{client_op_id}/{sha256}.mp4` — retry ghi **đúng object cũ**, không sinh mồ côi mới |
| **PV-7** | Lỗi: 400 `VALIDATION_FAILED`, `HASH_MISMATCH`, `CONTENT_LENGTH_MISMATCH`, **`VIDEO_TOO_SHORT`** / **`VIDEO_TOO_LONG`** (`details.duration_ms`, `minimum_seconds`, `maximum_seconds`; sàn 3 s, trần 30 s + 0,5 s dung sai), `VIDEO_INVALID`, `VIDEO_ROTATION_UNSUPPORTED`, `VIDEO_DIMENSIONS`; 413; 415 `UNSUPPORTED_VIDEO_FORMAT`; 409 như PV-4 + `POLE_PHOTO_TARGET_CHANGED`; 503 `VIDEO_PROCESSING_BUSY` / `_TIMEOUT` / `_UNAVAILABLE`, `STORAGE_OBJECT_MISSING`; 500 `VIDEO_STORAGE_MISMATCH`. Clip bị từ chối **sau khi đã ghi** (sai độ dài, hỏng) để lại một object mồ côi (D-12, chưa có xoá) |
| **PV-8** | Nhãn của clip (D-4, số **tạm**, section `PoleVideo`): lấy mẫu 1 fps, ≤ 12 frame, bỏ 1 s đầu chỉ khi clip > 6 s; mỗi frame qua hinter ảnh một đèn; **≥ 60 %** frame phải có nhãn on/off, **≥ 70 %** trong số đó đồng thuận, **frame có nhãn đầu = cuối**; confidence = **trung vị** các frame đồng thuận. Không đạt ⇒ `cv_state = inconclusive`, `confidence = null`, `video.reason_code` ∈ `NO_LAMP` / `MULTIPLE_LAMPS` / `TOO_BRIGHT` / `INCONSISTENT`. Model không dùng được ⇒ vẫn 201, `ai_status = unavailable`, `cv_state` null (hỏi model **một lần**, không lặp lại cho các frame còn lại). `artifact_version` = `{artifact hinter}+pv-{12 hex}` — băm **mọi** tham số lấy mẫu và luật nhãn + số hiệu luật (đổi tham số là đổi phiên bản). Thêm `SingleLampPhotoHint.Reason` (nội bộ) |
| **PV-9** | Nguồn gốc nhãn (D-8, D-14): audit của `/decision` thêm vào `provenance` `media = video` và `video { capture_config = "not_verified", hdr, extractor_version_id, reason_code }`; audit `submitted` / `analyzed` mang `media = video`. Cờ `hdr` đọc từ `color_transfer` (HLG / PQ), **chưa tone-map**. Kết quả clip **không** thuộc phiên khảo sát có kiểm cấu hình quay (D-R24): thống kê chính thức về sau phải loại theo `media` / `hdr`. Phiên bản extractor ghi vào `artifact_version` (`frame_extractor`) cùng digest với extractor khảo sát |

### POLE-VIDEO PV-c3 — xác nhận một clip phải sau khi chính Quản lý đã mở nó (05/11/2026)

**Mỹ SELF-SIGNED 04/11/2026** (D-13). Chạm API ⇒ **nền tạm, chờ FW xác nhận**; WP5 **chưa báo**. Không migration (dùng `video_viewed_by/at` của PV-a, ghi bởi PV-3).

| Mã | Quyết định / bề mặt client (nền tạm) |
|---|---|
| **PV-10** | `POST /work-orders/{id}/pole-photos/{photo_id}/decision` với `decision = "confirm"` trên ảnh **có clip**: người quyết định phải là người **mở clip gần nhất** (`video.viewed_by` của chính họ); chưa thì **409 `POLE_VIDEO_NOT_VIEWED`** (`details.photo_id`, `details.video_url`), không quyết định, không công bố, không sự cố, không audit `confirmed`. Áp cho **cả `on` lẫn `off`** (OFF tạo `lamp_out` ngay, ON có thể gỡ trạng thái `out`). `reject` **không** cần xem; ảnh không có clip **không đổi**. Thứ tự kiểm: đã quyết (409 `POLE_PHOTO_ALREADY_DECIDED`) → không có nhãn (409 `POLE_PHOTO_INCONCLUSIVE`) → chưa xem. Kỹ sư sửa nhãn (`/review`) **không** thay lượt xem của Quản lý. Client nên tắt nút xác nhận tới khi `video.viewed_by` là chính người dùng hiện tại. Giới hạn đã biết (PV-3): cột chỉ giữ người mở **gần nhất**, hai Quản lý luân phiên mở thì người trước phải mở lại. Đây là rào cản, không chứng minh người đó đã xem |

## POLE-GEOM-NULL — cột chưa có GPS (10/11/2026)

| | |
|---|---|
| **Decision** | Cho phép `pole.geom` null = cột mới có trong sổ sách, chưa có GPS; kỹ sư gắn GPS ở thực địa sau. Không dùng toạ độ giả. Triển khai tuần tự: bảo vệ mọi chỗ đọc trước (PR 2a), bật writer sau (PR 2b) |
| **Decision maker** | **Mỹ**, 10/11/2026 — chốt G-1…G-7 và GN-1…GN-11 của Phase 1 (theo đề xuất) |
| **Chạm API** | **Có** |
| **Nền** | **SELF-SIGNED**, nền tạm tới FW; chưa hợp nhất Contract |

**PR 2b đã làm (11/11/2026): API GHI — GN-2, GN-10.** `POST /assets/poles`: `geom_wkt` vắng / `null` ⇒ cột chưa có GPS (chuỗi trắng hoặc sai định dạng vẫn 400). `PUT /assets/poles/{id}`: cột đã có GPS gửi vắng / `null` ⇒ 400 như cũ; cột chưa có GPS gửi vắng / `null` ⇒ giữ chưa có, gửi WKT ⇒ gắn vị trí đầu tiên (không đo hành lang — đường đó là form sửa đầy đủ; đo hành lang là `PUT …/location`). Import `poles.csv` / `.geojson`: `geom_wkt` không còn bắt buộc ở header; ô trống / `geometry` vắng hoặc `null` ⇒ cột MỚI chưa có GPS, cột ĐÃ CÓ giữ vị trí; giá trị sai (kể cả `geometry` là chuỗi / mảng) vẫn lỗi dòng. `GET /assets/poles?missing_location=true` (lọc trước tổng và phân trang; `false` = không lọc; AND với `unassigned_segment`; giá trị khác bool ⇒ 400). OpenAPI: `CreatePoleRequest.geom_wkt` thành tuỳ chọn, `UpdatePoleRequest.geom_wkt` không còn `required`, thêm query `missing_location`. Sửa kèm: WKT sai số (`POINT(abc)`) từng ra **500** ở POST/PUT/import vì `ParseException` không được bắt — nay là 400 / lỗi dòng. **Hết lệch với yêu cầu FE: FE tạo được cột không GPS khi PR này lên `luxmap_dev`.** WP5 / WP6 **chưa báo** (form tạo / sửa cột: GPS tuỳ chọn; bộ lọc 'chờ gắn GPS'; màn gắn GPS dùng `PUT …/location`).

**PR 2a đã làm (10/11/2026): schema + mọi chỗ đọc** — G-3, G-4, G-5, G-7, GN-1, GN-3…GN-7, GN-9, GN-11 và phần gắn GPS lần đầu của G-2 (`.ai/results/POLE-GEOM-NULL-p2a.md`). **API GHI cột chưa GPS (tạo / sửa / nhập, GN-2, GN-10) chưa có hiệu lực — PR 2b**, nên hôm nay chưa API nào tạo ra cột chưa GPS. Thay đổi response đã có trong `luxmap-v1.json`: `PoleListItem.location`, `PoleDetail.geom_wkt`, `TopologyPole.lat/lng`, `PoleMapDetail.location`, `WorkOrderPole.location`, `PoleLocationResponse.moved_m` thành nullable; `PublicQrInfo` thêm `can_report`, `reason`; `GET /map/cabinets/{id}/topology` đổi schema sang `CabinetTopology` (thêm `unlocated_pole_count`, trên dây vẫn là FeatureCollection); Feature cột trong `GET /sync/bundle` có thể `geometry: null` (spec vẫn `$ref` trần — hạn chế nullable object). WP5 / WP6 **chưa báo**.

| Mã | Quyết định |
|---|---|
| G-1 | `pole.geom` nullable = chưa có GPS |
| G-2 | Gắn GPS lần đầu qua `PUT /assets/poles/{poleId}/location` (`EditPoleLocation`). Cột có tuyến: **giữ** giới hạn hành lang của PL-3 (409 `POLE_OFF_SEGMENT`); cột chưa tuyến: không đo (D-5 của POLE-SEGMENT-NULL) |
| G-3 | `location` của cột là `null` trên các response hiện có khi cột chưa GPS (inventory, chi tiết cột, cột của phiếu, bundle offline). Không ẩn cột |
| G-4 | Cột chưa GPS không nhận sự cố theo cột: `POST /faults` có `pole_id` và báo cáo QR của công dân → **409** với mã lỗi riêng (tên mã: GN-1). `location` của sự cố giữ nguyên cam kết luôn có |
| G-5 | QR vẫn cấp cho cột chưa GPS; FE công dân hiện "cột chưa được cập nhật vị trí, vui lòng báo cho đơn vị quản lý" |
| G-6 | Cột chưa GPS vẫn gán được tuyến |
| G-7 | Bản đồ (`GET /map/poles`), thứ tự cột trên mạch, khảo sát đêm bỏ qua cột chưa GPS |
| GN-1 | Mã 409 mới **`POLE_LOCATION_REQUIRED`**, `details {pole_id, operation}`, `operation` ∈ `fault_report` / `citizen_report` / `pole_photo` |
| GN-2 | Cột đã có GPS **không** quay về chưa GPS. `PUT /assets/poles/{id}`: cột chưa GPS gửi `geom_wkt` vắng / `null` ⇒ giữ chưa GPS; cột đã có GPS gửi vắng / `null` ⇒ 400 như cũ. Import: ô trống ở cột MỚI ⇒ chưa GPS, ở cột ĐÃ CÓ ⇒ giữ vị trí |
| GN-3 | Ảnh cột trong phiếu: upload cho cột chưa GPS → 409 `POLE_LOCATION_REQUIRED` (`operation: pole_photo`) |
| GN-4 | `GET /sync/bundle`: cột chưa GPS trên tuyến của phiếu **có** trong gói, Feature `geometry: null` |
| GN-5 | `GET /map/cabinets/{id}/topology`: bỏ qua cột chưa GPS, trả thêm `unlocated_pole_count`. Khác D-3 (cột chưa tuyến → 409) có chủ ý |
| GN-6 | `GET /work-orders/{id}/poles`: cột chưa GPS vẫn hiện, `location: null`, `position: null`, xếp nhóm cuối của tuyến theo `created_at, length(pole_id), pole_id` |
| GN-7 | `PublicQrInfo` thêm `can_report` (bool) và `reason` (`pole_location_required` hoặc null) |
| GN-8 | Gắn GPS lần đầu **offline**: ngoài phạm vi (PL-5). Kỹ sư cần mạng lúc gắn GPS — đã chấp nhận |
| GN-9 | `PUT …/location` lần đầu: `moved_m: null`; audit `relocated` với `before: null`, `after.moved_m: null` |
| GN-10 | `GET /assets/poles?missing_location=true` (PR 2b) |
| GN-11 | Gán tuyến cho cột chưa GPS không đo hành lang; hành lang đo lúc gắn GPS (G-2) |

## MULTI-FIXTURE — một cột mang tối đa HAI bóng đang dùng, mỗi bóng một bản ghi `fixture` (11/11/2026)

> ⚠️ **Giới hạn hai bóng đã bị thay bởi ONE-FIXTURE (15/11/2026)** — một cột một bộ đèn đang dùng. Mục này giữ làm lịch sử;
> MF-3 (hình dạng đọc) và MF-7 (`lamp_count`) còn hiệu lực, MF-1 / MF-2 / MF-5 / MF-6 đọc theo ONE-FIXTURE.

| | |
|---|---|
| **Decision maker** | **Mỹ (Dylan), 11/11/2026**: tách thành hai `fixture` riêng (hướng B của LAMP-COUNT), **đảo D-11** (BE-REVIEW-02) và hướng A của 21/10. Ba lựa chọn chốt cùng lúc: trạng thái theo cột, thêm mảng `fixtures[]` giữ field cũ, giữ `lamp_count` |
| **Chạm API** | **Có** — chỉ THÊM, không đổi trường nào đã có. **SELF-SIGNED**, nền tạm tới FW kế tiếp; chưa hợp nhất Contract |
| **Scope** | Assets (entity, import, inventory), Map (bản đồ, chi tiết cột), Survey (khoá baseline), WorkOrders (cột của phiếu), Statistics (bảo hành); migration `AddFixtureSlot`; `seed_mock_set.py`; spec sinh lại |
| **Consumer** | WP5 (kiểm kê, chi tiết cột, nhập bóng), WP6 (chi tiết cột, gói offline). **Chưa báo** |

| Mã | Quyết định |
|---|---|
| MF-1 | Một cột có tối đa **2 bản ghi `fixture` đang dùng** (`removed_date IS NULL`), mỗi bản ghi ID / công suất / bảo hành / `data_source` riêng. Cột mới **`fixture.slot smallint NOT NULL`**, CHECK `ck_fixture_slot` = `1..2`, UNIQUE partial **`ux_fixture_pole_slot_active`** `(pole_id, slot) WHERE removed_date IS NULL` thay `ux_fixture_pole_id_active`. Giới hạn nằm ở DB nên hai request đua nhau vẫn không vượt được hai bóng. Server chọn **slot trống thấp nhất** và **không** trả `slot` ra API (không có field mới ở đó). Bóng đã ngừng dùng giữ slot cũ làm lịch sử, không chiếm chỗ. Migration backfill `1` rồi bỏ default |
| MF-2 | `POST /assets/fixtures`: bóng thứ hai nhận như bóng đầu; bóng thứ ba → **409 `POLE_HAS_ACTIVE_FIXTURE`** (mã giữ nguyên, thông điệp nay nói "hai bóng"). Dòng đã có `removed_date` là lịch sử, không tốn slot. Import bóng: mỗi dòng đang dùng nhận slot trống kế tiếp, dòng thứ ba cho một cột lỗi **theo dòng** (đếm cả bóng đã có trong DB lẫn dòng trước trong file). Vẫn insert-only, vẫn không có PUT |
| MF-3 | Đọc: `GET /map/poles/{id}` thêm **`fixtures[]`** (theo slot; mỗi item thêm `fixture_id`) và giữ `fixture` = bóng đầu. `GET /assets/poles` thêm **`active_fixtures[]`** và giữ `active_fixture` = bóng đầu. `properties` của `GET /map/poles` (kéo theo `/sync/bundle`) và `GET /work-orders/{id}/poles` thêm **`fixture_count`** (0..2); `lamp_watt` / `lamp_count` / `install_date` / `warranty_*` phẳng mô tả **bóng đầu**. Tổng công suất cột hai bóng **không** cộng sẵn |
| MF-4 | **Trạng thái đèn vẫn theo cột** (giữ LMC-4): `pole_current_status`, `fixture_status`, `status_confidence` và mọi thống kê không tách theo bóng — CV và đỉnh lux không phân biệt được hai bóng cùng một cột. Cột hai bóng tắt một → CV thấy ON, lux tụt so với baseline → `dim` |
| MF-5 | **Baseline neo vào bóng MỚI NHẤT đang dùng** của cột (`FixtureSlots.NewestFirst`: `created_at, length(id), id`). Thay **một trong hai** bóng chèn bản ghi mới hơn ⇒ neo đổi ⇒ baseline cũ ngừng khớp (đúng luật "baseline dựng trên bóng đã thay không còn là baseline của cột" của mô hình một bóng). **Lỗ hổng đã biết:** ngừng dùng bóng CŨ hơn mà KHÔNG thay thì neo vẫn là bóng mới, baseline vẫn hiệu lực dù cột nay sáng kém hơn ⇒ có thể đọc `dim` tới khi baseline mới đủ đêm. Không có chốt chặn nào cho trường hợp này — cần người biết vận hành quyết (đòi chụp lại baseline khi ngừng bóng? cảnh báo ở FE?) |
| MF-6 | `GET /statistics/warranty`: **một hàng mỗi bóng đang dùng**, nên cột hai bóng xuất hiện hai lần và `total` đếm bóng, không đếm cột (cột không bóng vẫn một hàng `unknown`). Thứ tự hoà thêm `fixture_id` theo luật ID |
| MF-7 | `lamp_count` (LMC-1) **giữ nguyên**, mặc định 1: một chao đôi vẫn là một bản ghi `lamp_count = 2`; hai bóng tách riêng là hai bản ghi. Hai cách cùng tồn tại — nhập liệu chọn theo việc bóng có thay / bảo hành riêng được không |
| MF-8 | `Down()` của migration **không đảo được** khi đã có cột hai bóng (tạo lại index cũ báo trùng `pole_id`) — cố ý: ngừng dùng bóng thứ hai của mọi cột đó trước, không bao giờ xoá dòng |

**Cần báo / cần quyết:** WP5, WP6 (shape mới, chỉ thêm); MF-5 cần Mỹ hoặc người vận hành chốt luật khi ngừng bóng; bộ mock `mocks/*.json` **chưa** thêm `fixtures[]` / `fixture_count` (mock vẫn một bóng mỗi cột — thêm nếu FE cần dựng thử cột đôi).

## ROAD-SEGMENT-GEOM-NULL — tuyến chưa có hình (11/11/2026)

| | |
|---|---|
| **Decision** | **ĐÃ DUYỆT (11/11/2026).** Cho phép `road_segment.geom` null = tuyến mới có trong sổ sách, chưa có hình; vẽ hình sau khi cột có GPS. Không hình giả. Triển khai tuần tự: bảo vệ mọi chỗ đọc trước (PR 2a), bật writer sau (PR 2b), theo khuôn POLE-GEOM-NULL |
| **Decision maker** | **Mỹ (Dylan), 11/11/2026** — duyệt RG-1…RG-15 đúng như đề xuất (`.ai/results/ROAD-SEGMENT-GEOM-NULL-p1.md` mục 6). Nguồn yêu cầu: FE (WP5), 11/11/2026 |
| **Chạm API** | **Có** — nới `geom_wkt` thành tuỳ chọn ở tạo / sửa / import tuyến; `SegmentDetail.geom_wkt` nullable; THÊM `SegmentListItem.has_geometry`, `GET /assets/segments?missing_geometry=`, `CabinetTopology.unrouted_pole_count`, mã 409 `SEGMENT_GEOMETRY_REQUIRED`; Feature segment trong `GET /sync/bundle` có thể `geometry: null`. Không đổi / bỏ field hay enum đã publish |
| **Nền** | **SELF-SIGNED**, nền tạm tới FW; chưa hợp nhất Contract. **PR 2a đã merge (#230, `8471bb8`)**: migration `RoadSegmentGeomNullable` + mọi chỗ đọc + chốt chặn `POST /sweeps`. **PR 2b đã code (11/11/2026, chưa push / merge)**: bật writer — `POST` / `PUT` / import tuyến nhận tuyến chưa hình, `?missing_geometry=`, template import. Migration chưa áp lên `luxmap_dev` / VPS |
| **Scope** | Assets, Map, WorkOrders, Survey, Sync; một migration (`AlterColumn road_segment.geom` nullable). Consumer: WP5, WP6 — **chưa báo** |

**Phase 1 (11/11/2026): khảo sát 22 chỗ đọc hình tuyến** — 8 chỗ sẽ trả 500 nếu không sửa, 3 chỗ rơi lặng lẽ có chủ ý; nguy hiểm nhất là khảo sát đêm trên tuyến chưa hình cho coverage trông đủ trong khi cả tuyến không được khảo sát (kết quả mục 2). Tạo / giao / lên lịch phiếu khảo sát và lịch hàng tuần theo `segment_ids` **không đọc hình** nên chạy được với tuyến chưa hình ngay khi cột `geom` nullable.

| Mã | Quyết định (đã duyệt) |
|---|---|
| RG-1 | `road_segment.geom` nullable = chưa có hình. Không hình giả |
| RG-2 | Tuyến đã có hình **không** quay về chưa hình. `PUT`: tuyến chưa hình gửi `geom_wkt` vắng / `null` ⇒ giữ chưa hình, gửi WKT ⇒ gắn hình lần đầu; tuyến đã có hình gửi vắng / `null` ⇒ 400 như hôm nay. `POST`: vắng / `null` ⇒ chưa hình. Import: ô trống ở tuyến MỚI ⇒ chưa hình, ở tuyến ĐÃ CÓ ⇒ giữ hình |
| RG-3 | `length_m` vẫn bắt buộc và khai báo (không tính từ hình). ⚠️ **Phần "vẫn bắt buộc" bị đảo ngược 12/11/2026** — xem *ASSET-SEGMENT-LENGTH-NULL* bên dưới; phần "khai báo, không tính từ hình" giữ nguyên |
| RG-4 | Tuyến chưa hình **không** vào `GET /map/segments` (bbox) |
| RG-5 | `SegmentListItem.has_geometry`, `SegmentDetail.geom_wkt` nullable, `GET /assets/segments?missing_geometry=true` |
| RG-6 | `GET /sync/bundle`: tuyến chưa hình của phiếu **có** trong gói, Feature `geometry: null` |
| RG-7 | Tạo / giao / lên lịch phiếu khảo sát cho tuyến chưa hình **được**; `POST /sweeps` trên phiếu có tuyến chưa hình ⇒ 409 `SEGMENT_GEOMETRY_REQUIRED`, `details {work_order_id, segment_ids}` |
| RG-8 | `GET /work-orders/{id}/poles`: cột của tuyến chưa hình vẫn hiện, `position: null`, xếp nhóm cuối của tuyến |
| RG-9 | `GET /work-orders/agenda`: nhóm tuyến chưa hình giữ tên, `location: null`, `distance_m: null`, xếp sau |
| RG-10 | `GET /map/cabinets/{id}/topology`: bỏ qua cột trên tuyến chưa hình, đếm vào `unrouted_pole_count` (tách khỏi `unlocated_pole_count`) |
| RG-11 | `PUT /assets/poles/{id}/location` với tuyến của cột chưa hình: không đo hành lang. Lưới an toàn: gắn hình tuyến lần đầu đo mọi cột có GPS (ASSET-SEG-2) ⇒ 409 `POLE_OFF_SEGMENT` có thể xuất hiện ở bước **vẽ tuyến** |
| RG-12 | Không đổi luồng nào khác của mobile ngoài bundle |
| RG-13 | `pole_ids` gán được vào tuyến chưa hình, không đo hành lang |
| RG-14 | `Down()` từ chối khi còn tuyến chưa hình; binary cũ cũng không chạy được với hàng `geom IS NULL` — vẽ hoặc xoá hết trước khi triển khai lại binary cũ |
| RG-15 | PR 2a (schema + mọi chỗ đọc, writer vẫn bắt buộc `geom_wkt`) rồi PR 2b (bật writer). Không stack |

**PR 2a (11/11/2026) — response nào đổi.** Chỉ THÊM và nới nullable; chưa có API nào tạo được tuyến chưa hình (hàng chỉ tồn tại nếu ghi thẳng DB), nên consumer chưa thấy giá trị mới trong sản xuất cho tới 2b:

| Response | Đổi |
|---|---|
| `GET /assets/segments` (item) | THÊM `has_geometry` (bool, tính lúc đọc từ `geom IS NOT NULL`, không lưu) — cũng nằm trong `SegmentDetail.segment` |
| `GET /assets/segments/{id}` | `geom_wkt` thành `string` **nullable** (RG-5) |
| `GET /sync/bundle` | Feature trong `segments` có thể `geometry: null` (RG-6; `properties` giữ nguyên, kể cả `length_m` khai báo) |
| `GET /map/segments` | Không đổi hình dạng; tuyến chưa hình **vắng** khỏi kết quả (RG-4, cố ý) |
| `GET /map/cabinets/{id}/topology` | THÊM `unrouted_pole_count` (RG-10): cột **có GPS** trên tuyến chưa hình, bị bỏ khỏi sơ đồ. Cột chưa GPS vẫn chỉ vào `unlocated_pole_count` — hai số không giao nhau |
| `GET /work-orders/{id}/poles` | Cột của tuyến chưa hình: `position: null`, `location` theo cột, xếp sau các cột đã định vị của tuyến theo `created_at, length(pole_id), pole_id` (RG-8) |
| `GET /work-orders/agenda` | Nhóm tuyến chưa hình: `segment_name` giữ, `location: null`, `distance_m: null`, xếp sau nhóm đo được (RG-9) |
| `POST /sweeps` | THÊM 409 `SEGMENT_GEOMETRY_REQUIRED`, `details {work_order_id, segment_ids}` khi phiếu có (dù chỉ một) tuyến chưa hình (RG-7); replay idempotent của sweep đã có không bị chặn |
| `PUT /assets/poles/{id}/location` | Tuyến của cột chưa hình ⇒ không đo hành lang, 200; audit `segment_distance_m: null` (RG-11) |
| `PUT /assets/segments/{id}` | Tuyến chưa hình nhận hình lần đầu (chỉ qua `geom_wkt`, vẫn `[Required]` ở 2a) được tính là "đổi hình" ⇒ đo hành lang mọi cột có GPS ⇒ có thể 409 `POLE_OFF_SEGMENT` (RG-11, lưới an toàn) |

Không đổi: tạo / giao / lên lịch phiếu khảo sát, lịch tuần (`survey-schedules/recurring`) và sinh phiếu cho tuyến chưa hình — chạy được (có test).

**PR 2b (11/11/2026) — writer bật; response / request nào đổi.** Chỉ NỚI và THÊM; không đổi / bỏ field hay enum đã publish:

| Endpoint | Đổi |
|---|---|
| `POST /assets/segments` | `geom_wkt` **bỏ `required`**: vắng / `null` ⇒ tuyến chưa hình (RG-2). Chuỗi trắng, WKT sai, hình không phải LineString, `LINESTRING EMPTY` ⇒ vẫn 400 `VALIDATION_FAILED`. `pole_ids` gán được, không đo hành lang (RG-13). `length_m` vẫn bắt buộc (RG-3) |
| `PUT /assets/segments/{id}` | `geom_wkt` bỏ `required` ở schema, luật chuyển vào service vì phụ thuộc hình đang lưu (khuôn `UpdatePoleRequest`): tuyến **đã có hình** gửi vắng / `null` / trắng ⇒ 400 (như hôm nay); tuyến **chưa hình** gửi vắng / `null` ⇒ giữ chưa hình, 204 (`pole_ids` vẫn nhận, không đo hành lang); gửi WKT ⇒ vẽ lần đầu, đo hành lang mọi cột có GPS ⇒ 409 `POLE_OFF_SEGMENT` (RG-11) |
| `GET /assets/segments` | THÊM query `missing_geometry` (bool; `true` = chỉ tuyến chưa hình, `false` / vắng = không lọc; lọc TRƯỚC total và phân trang, AND với `commune_id`; giá trị không phải bool ⇒ 400) |
| `POST /assets/import/segments` (CSV / GeoJSON) | `geom_wkt` **bỏ khỏi cột bắt buộc** (bỏ hẳn cột cũng được). Ô trống / `geometry` vắng hoặc `null`: tuyến **mới** ⇒ chưa hình; tuyến **đã có** (trùng `external_ref`) ⇒ **giữ hình**. Giá trị sai (WKT hỏng, `Point`, GeoJSON `geometry` là chuỗi / mảng) ⇒ vẫn lỗi dòng. ⚠️ Import **không đo hành lang** khi vẽ lần đầu (không import nào đo khi đổi hình — chỉ `PUT`) |

Template `docs/templates/segments.example.csv` thêm một dòng tuyến chưa hình; `README.md` có mục *Tuyến chưa có hình*. OpenAPI: `POST` / `PUT` body `geom_wkt` nullable và rời `required`, thêm query `missing_geometry` — cần CODEOWNERS.

**Phát hiện lúc code 2a (đo, không giả định):** (1) `SurveyChainageQuery.Gps` trên tuyến chưa hình **không** làm GPS thành "không gán tuyến" như P1 dự đoán: khi tuyến null đứng **một mình**, mọi mẫu GPS bị gán `segment_id` = tuyến đó với `route_distance_m` null và chainage 0 (khoảng cách NULL lọt qua bộ lọc ứng viên); đứng cạnh tuyến có hình thì NULL xếp cuối nên tuyến có hình thắng. Còn `SurveyChainageQuery.Poles` đúng như dự đoán (cột của tuyến null không vào `poles_expected`). Không có chốt chặn nào ở phía SQL — chỉ `POST /sweeps` (#14) đứng trước cả hai. (2) `SpatialFunctions.DistanceMeters(NULL, …)` vào `double` vẫn ném lúc materialize, nên #7 và #13 phải lọc `Geom != null` TRƯỚC khi gọi hàm.

**Cần báo:** khi 2b xong (Mỹ quyết thời điểm): WP5 (model nullable, `has_geometry`, `missing_geometry`, form sửa tuyến đã vẽ **phải gửi lại** `geom_wkt`, `unrouted_pole_count`, mã 409 mới, 409 `POLE_OFF_SEGMENT` lúc vẽ tuyến), WP6 (bundle `geometry: null` cho segment; không bắt đầu sweep được trên tuyến chưa hình). WP4 không đổi. **Chưa báo ai.**

## ASSET-SEGMENT-LENGTH-NULL — `length_m` của tuyến null khi chưa có hình (12/11/2026)

| | |
|---|---|
| **Decision** | `road_segment.length_m` nullable. Tuyến **chưa có hình**: `length_m` vắng / `null`. Tuyến **có hình**: `length_m` bắt buộc, ≥ 1. **Đảo ngược RG-3** (ROAD-SEGMENT-GEOM-NULL, "`length_m` vẫn bắt buộc"). Không tính lại từ hình — `length_m` vẫn là giá trị KHAI BÁO (client đo trên hình rồi gửi) |
| **Decision maker** | **Mỹ (Dylan), 12/11/2026**, theo yêu cầu của FE (WP5): tạo tuyến ở bước "chưa có GPS" thì không có gì để đo; bắt nhập số tay hoặc gửi số giả thì số đó bị thay ở lần vẽ hình đầu tiên và trong lúc ấy là dữ liệu sai hiện ở danh sách tuyến và thống kê |
| **Chạm API** | **Có** — chỉ NỚI, không đổi / bỏ field hay enum đã publish. `POST` / `PUT /assets/segments` bỏ `length_m` khỏi `required`; `SegmentListItem.length_m` và `properties.length_m` của Feature segment (`GET /sync/bundle`) **nullable** — **FE phải chịu `null`**; import tuyến không bắt `length_m` |
| **Nền** | **SELF-SIGNED**, nền tạm tới FW; chưa hợp nhất Contract. Migration `RoadSegmentLengthNullable` (`AlterColumn road_segment.length_m` nullable; `Down()` từ chối khi còn `length_m IS NULL`, không bịa số 0). Chưa áp lên `luxmap_dev` / VPS |

| Endpoint | Luật |
|---|---|
| `POST /assets/segments` | `length_m` vắng / `null` ⇒ được **khi không có `geom_wkt`**. Có `geom_wkt` mà không có `length_m` ⇒ 400 `VALIDATION_FAILED`, `details.field = "length_m"`. Số gửi lên vẫn phải ≥ 1 (0, âm ⇒ 400), có hình hay không |
| `PUT /assets/segments/{id}` | Cùng luật, kiểm trên **hình sẽ lưu**: tuyến chưa hình + vắng `geom_wkt` + vắng `length_m` ⇒ 204, vẫn chưa hình và chưa có số; vẽ hình lần đầu (`geom_wkt` có) mà thiếu `length_m` ⇒ 400, không ghi gì. Tuyến đã có hình thiếu `geom_wkt` vẫn 400 như RG-2. `pole_ids` vắng ⇒ giữ membership (luật cũ) — nên "chỉ gửi `geom_wkt` + `length_m`" để đổi hình là đủ (cùng các trường bắt buộc khác của PUT) |
| `GET /assets/segments`, `/{id}` | `length_m: null` khi tuyến chưa có số |
| `GET /sync/bundle` | `properties.length_m: null` với tuyến chưa hình |
| `GET /map/segments` | Không đổi — tuyến chưa hình không vào bbox (RG-4) nên không gặp `null`; kiểu schema vẫn nullable vì dùng chung `SegmentProperties` |
| `POST /assets/import/segments` | Cột `length_m` **bỏ khỏi cột bắt buộc** (bỏ hẳn cột cũng được). Ô trống hợp lệ khi dòng không để tuyến có hình; dòng có `geom_wkt` mà tuyến chưa có số ⇒ lỗi dòng `length_m`. Tuyến **đã có** (trùng `external_ref`): ô `length_m` trống **giữ** số đang lưu (như ô `geom_wkt` trống giữ hình). Giá trị có mặt phải là số nguyên ≥ 1 |

Không đổi: kiểm tra hành lang 25 m (`POLE_OFF_SEGMENT`); tuyến đã có hình không quay về chưa hình (RG-2); `length_m` không bị tính lại. Hai chỗ đọc `length_m` ở khảo sát (`SweepCoverage`, `SurveyReviewService`) vốn đã nhận `double?` ("độ dài chưa biết: giữ mọi khoảng trống"); `SurveyChainageQuery` tính độ dài từ hình, không đọc cột này.

⚠️ **Không có CHECK ở DB** cho "có hình ⇒ có `length_m`": luật nằm ở service (POST / PUT / import là ba đường ghi duy nhất). Thêm đường ghi mới (sync push, v.v.) phải gọi cùng luật.

**Cần báo:** WP5 (model `length_m` nullable ở list / detail / bundle; form tạo tuyến không gửi `length_m` khi chưa có hình; 400 `length_m` khi có hình mà thiếu) và WP6 (bundle: `length_m` có thể `null`). OpenAPI cần CODEOWNERS. **Chưa báo ai.**


### APH-1 — ảnh tài sản cột và tủ (12/11/2026)

- **Decision:** D-01…D-06 của ASSET-PHOTOS: hai bảng PAP/CAP, Evidence, mười endpoint gallery, UploadAssetPhotos,
  summary/bìa ở inventory và map cabinets; gallery ở chi tiết cột/tủ và map pole detail. `DELETE` ảnh = ẩn, giữ row/key/bytes;
  **tài sản đã có ảnh không xoá được nữa**, kể cả ảnh ẩn (409 `ASSET_IN_USE`). Không AI/publication/fault/sync.
- **Decision maker:** Mỹ (Dylan), chốt 28/10/2026; chạm API là **SELF-SIGNED**, nền tạm tới FW kế tiếp.
- **Date:** 28/10/2026 (thiết kế); 12/11/2026 (hiện thực phần A, bổ sung D-13/D-14 được Claude kiểm lại).
- **Scope:** Contract §1.2/1.4/1.6, §2/3.3, §5.1/5.3/5.8; các route ảnh và response đọc tài sản. B đã merge, FPS-1 giữ nguyên.

PAP/CAP dùng lại Evidence. §4.10 ghi **năm bucket** theo ACCT-5: chỉ sửa chữ cho khớp runtime,
không thay hành vi và không tạo deviation bucket mới. Giữ v1.22, cập nhật changelog v1.21 phần A;
169 →179 operation (sau merge `dev`, 13/11/2026: +3 IoT của dev, +10 ảnh tài sản), không xoá operation ngoài ticket (D-14).
WP5/WP6 còn xác nhận thumbnail 320/q80, online-only, thông điệp không xoá cha sau upload đầu tiên,
`cover_photo=null` và gallery rỗng `[]`; object nullable có thể là `$ref` trần (SPEC-NULLABLE).

## WO-POLE-GPS — lịch "Cập nhật vị trí cột": dán tem QR + lấy GPS, duyệt rồi mới vào GIS (13/11/2026)

| | |
|---|---|
| **Decision maker** | **Mỹ (Dylan), 13/11/2026**, theo yêu cầu + prototype của FE (WP5, `work_schedule_gps_update_prototype.html`). Q1–Q4 và hai điểm phụ (xoá PDF, bỏ mã QR đã quét) chốt cùng ngày theo khuyến nghị |
| **Chạm API** | **Có** — thêm một giá trị `task_kind`, thêm trường và endpoint; không đổi / bỏ field hay enum cũ |
| **Nền** | **SELF-SIGNED**, nền tạm tới FW kế tiếp; chưa hợp nhất Contract. Im lặng 3 ngày làm việc = **ESCALATE** (chạm API). Migration `AddPoleGpsUpdateWorkOrders`, chưa áp lên `luxmap_dev` / VPS |

| Mã | Quyết định |
|---|---|
| PG-1 | `task_kind` thêm **`pole_gps_update`**. Lệnh **đơn lẻ**: không bao giờ có cha / con (`follow-up` từ nó hoặc sang nó → 409 `INVALID_STATE_TRANSITION` với `allowed_follow_up_kinds`; CHECK `ck_work_order_pole_gps_target` cấm `parent_work_order_id`). Không mang sự cố: `fault_ids` gửi kèm → 400. ⚠️ FE đã hardcode enum `task_kind` — **phải thêm giá trị này** ở lọc, nhãn, thống kê (ST-12 sắp `repair, inspection, survey, pole_gps_update`) |
| PG-2 | `POST /work-orders` với `task_kind = pole_gps_update`: bắt buộc `segment_id` + `pole_ids[]` (1…200, không trùng, không rỗng; thứ tự gửi = thứ tự lưu). Mọi cột phải tồn tại trong scope (thiếu → 404 `ASSET_NOT_FOUND`, `details.pole_ids`), đang thuộc `segment_id` (lệch → 400 `VALIDATION_FAILED`, `details {field: "pole_ids", pole_ids_not_on_segment}`), cùng xã với tuyến (khác → 409 `CROSS_COMMUNE_REFERENCE`). Cột **đã có GPS vẫn chọn được** (đo lại). `commune_id`, `segment_ids`, `fault_ids` → 400. `pole_ids` gửi cho loại khác → 400. `POST /work-orders/batch` cùng luật |
| PG-3 | **Q3:** một cột chỉ nằm trong **một** lệnh `pole_gps_update` chưa đóng (`open…done`). Trùng → 409 **`POLE_ALREADY_IN_WORK_ORDER`** `details {pole_id, work_order_id}` (mã mới, khuôn `FAULT_ALREADY_IN_WORK_ORDER`). Canh ở DB bằng unique index một phần `ux_work_order_pole_target_pole_id_active` (`released_at IS NULL`); `verify` / `cancel` giải phóng |
| PG-4 | `WorkOrderItem` **và** `WorkOrderDetail` thêm `pole_ids: string[]` (theo thứ tự tạo; `[]` ở loại khác). Mục tiêu bất biến: `PATCH` có `pole_ids` → 400 như `fault_ids` |
| PG-5 | `GET /work-orders/{id}/poles` với lệnh `pole_gps_update`: **chỉ** các cột trong `pole_ids` (không cả tuyến), cùng hình dạng `WorkOrderPole`; cột chưa GPS `location: null`, `position: null` (GN-6). `location` là vị trí **đang lưu trong GIS** (= "GPS cũ" của prototype) — chưa đổi cho tới `verify` |
| PG-6 | **File PDF gửi kỹ sư** — `POST /work-orders/{id}/attachments` (`ManageWorkOrders`, `multipart/form-data`, trường `file`, **một file mỗi request** — nhiều file thì gọi nhiều lần) → 201 `{attachment_id, file_name, byte_count, uploaded_at, download_url}`. Chỉ ở lệnh `pole_gps_update` (khác → 409 **`ATTACHMENT_NOT_ALLOWED`**), chỉ khi `open / assigned / in_progress` (khác → 409 `INVALID_STATE_TRANSITION`). Nhận PDF theo **magic bytes `%PDF-`**, không tin `Content-Type` / đuôi (sai → 415 `UNSUPPORTED_MEDIA_TYPE`); ≤ **20 MiB** (vượt → 413); tối đa **10** file đang dùng mỗi lệnh (vượt → 409 **`ATTACHMENT_LIMIT_REACHED`**). `file_name` lấy tên gốc (bỏ đường dẫn, ký tự điều khiển; cắt 200 ký tự). ID prefix mới **`ATT`** (4 chữ số) |
| PG-7 | `GET /work-orders/{id}/attachments/{attachmentId}` (`ReadWorkOrders`) → bytes `application/pdf`, `Content-Disposition: attachment; filename=…`. Thấy được đúng khi thấy được lệnh (xã + người được giao); ngoài ra / đã gỡ → 404 **`ATTACHMENT_NOT_FOUND`**. Qua API, không presigned (BE-11 quy tắc 1) — FE / mobile tải bằng `fetch` có Bearer rồi mở blob |
| PG-8 | **Điểm phụ, đã chốt:** `DELETE /work-orders/{id}/attachments/{attachmentId}` (`ManageWorkOrders`) → 204, chỉ khi `open / assigned / in_progress`. **Gỡ mềm** (`removed_at`, `removed_by`): biến mất khỏi chi tiết và tải về, dòng giữ lại; byte còn trong kho (chưa có xoá object — `media-storage.md` BE-35) |
| PG-9 | `WorkOrderDetail.attachments[]` = các file đang dùng, cũ trước. **Q4:** `GET /sync/bundle` đã mang chi tiết phiếu nên tự có `attachments` — WP6 **tải PDF lúc có mạng** theo `download_url` trước khi ra hiện trường |
| PG-10 | `POST /work-orders/{id}/complete` (và op `work_order_complete` của `/sync/push`) thêm **`pole_locations[]`** `{pole_id, lat, lng, accuracy_m, captured_at}`. Lệnh `pole_gps_update`: **bắt buộc ≥ 1 phần tử**; loại khác: có khoá này → 400. **Q1: được báo một phần** — cột không tìm thấy thì bỏ ra, không bịa toạ độ; Quản lý thấy thiếu thì `return`. Mỗi `pole_id` phải thuộc `pole_ids` và xuất hiện một lần; `lat` ±90, `lng` ±180 (hữu hạn); `accuracy_m` **tuỳ chọn từ 26/11** — thiếu hoặc `null` = không rõ (PG-14), có thì ≥ 0 và hữu hạn; `captured_at` ISO 8601 UTC (đọc như `performed_at`), không quá 5 phút tương lai. Sai → 400 `VALIDATION_FAILED`, `details.field = "pole_locations"`. **Không đụng `pole.geom`** |
| PG-11 | `WorkOrderDetail.pole_locations[]` = toạ độ kỹ sư báo ở lần `complete` gần nhất, theo thứ tự `pole_ids` — dữ liệu cho bảng báo cáo và nút "Xem GIS". `return` **giữ** báo cáo cũ để kỹ sư xem lại; `complete` lần sau **thay toàn bộ** (cột không gửi lần này mất toạ độ báo cũ). Bỏ `scanned_qr` của prototype (điểm phụ đã chốt) |
| PG-12 | `POST /work-orders/{id}/verify` với `pole_gps_update`: trong **một** transaction, khoá các cột (thứ tự cố định) rồi ghi `pole_locations` vào `pole.geom` **bằng đúng luật của `PUT /assets/poles/{id}/location`** (PL-3/PL-4: hành lang tuyến, một audit `pole / relocated` mỗi cột thật sự đổi, `after` thêm `work_order_id`), rồi `wo_status → verified`. **Q2: tất cả hoặc không**: có cột lệch hành lang → 409 **`POLE_OFF_SEGMENT`** với `details {work_order_id, poles: [{pole_id, segment_id, distance_m, corridor_m}]}` (⚠️ khác hình dạng `details` của PL-3 — FE đọc theo endpoint), không cột nào đổi, lệnh vẫn `done` để Quản lý `return`. Toạ độ ghi đè vị trí hiện tại kể cả khi ai đó đã dời cột sau lúc kỹ sư báo — audit `before` giữ vị trí bị thay |
| PG-13 | `return`, `cancel`, `assign`, `start`, thông báo: không đổi. `cancel` giải phóng mục tiêu (PG-3) như `verify` |

**Lược đồ:** migration `AddPoleGpsUpdateWorkOrders` — dựng lại `ck_work_order_task_kind` (+`pole_gps_update`), thêm `ck_work_order_pole_gps_target`;
bảng `work_order_pole_target` (mục tiêu + toạ độ báo, CHECK hữu hạn / phạm vi / đủ-hoặc-không, FK cùng xã tới phiếu và cột) và `work_order_attachment`
(object ở bucket `luxmap-evidence`, key `attachment/{ATT-…}.pdf`); sequence `work_order_attachment_id_seq`. `Down()` từ chối khi đã có phiếu `pole_gps_update`.

⚠️ **Đường vòng chưa đóng:** `EditPoleLocation` (PL-2) vẫn cấp cho Kỹ sư hiện trường — kỹ sư gọi thẳng `PUT /assets/poles/{id}/location` được, bỏ qua bước duyệt
của lệnh này. **Không** đổi trong ticket này (có thể WP6 đang dùng); nhóm chốt ở FW kế tiếp.

**Phải báo:** WP5 (enum `task_kind`; form tạo gửi `segment_id` + `pole_ids`, rồi upload từng PDF sau khi có `work_order_id`; bảng báo cáo đọc `pole_locations`,
"GPS cũ" đọc `/poles`; 409 `POLE_OFF_SEGMENT` khi duyệt), WP6 (enum; `/poles` chỉ trả cột mục tiêu; tải PDF trước ca; `complete` gửi `pole_locations`, kể cả qua
`/sync/push`). **Chưa báo.**

### CABINET-MULTI-NODE — một tủ chứa nhiều node, phase 1 (14/11/2026)

| | |
|---|---|
| **Decision** | Mỹ yêu cầu làm trước quan hệ một cabinet chứa nhiều IoT node; phase 2 bỏ relay để sau. Mỹ chọn thêm danh sách node và giữ trường đơn cũ để tương thích |
| **Decision maker / Date** | Mỹ, xác nhận trong chat 14/11/2026 |
| **Status** | Quyết định BE đã duyệt; API xây trên nền CABINET **SELF-SIGNED**, chưa hợp nhất Contract; cần WP5/WP6 xác nhận ở FW kế tiếp |
| **Scope** | Schema / registry / đọc tủ trong assets và map; không đổi MQTT, relay, quyền hoặc enum |

| Mã | Quyết định | Chạm API |
|---|---|---|
| **CAB-MN-1** | Thay phần cardinality của CAB-3: một cabinet chứa **0..n IoT node**; mỗi node vẫn bắt buộc thuộc đúng một cabinet cùng xã. Đổi `ux_iot_node_cabinet_id` thành index **không unique** `ix_iot_node_cabinet_id`; giữ mọi FK cùng xã / cùng tủ và Restrict | Có (đăng ký node thứ hai không còn 409) |
| **CAB-MN-2** | Bổ sung `iot_node_ids: string[]` vào item `GET /assets/cabinets`, `cabinet` trong chi tiết và `properties` của `GET /map/cabinets`; `[]` khi không có node. Tính lúc đọc, trong phạm vi xã, thứ tự **`created_at, length(node_id), node_id`**. Giữ `iot_node_id` = phần tử đầu hoặc `null` cho client cũ; đây **không** phải node chính hay node ưu tiên điều khiển | Có (chỉ thêm trường, giữ kiểu / trường cũ) |
| **CAB-MN-3** | Phase 1 **giữ nguyên relay**: một node vẫn có thể nối nhiều feeder, mỗi feeder tối đa một rơ-le; hai node cùng tủ có thể cùng dùng `relay_no = 1` cho hai feeder khác nhau. Bí mật, trạng thái, lệnh và MQTT vẫn theo `node_id`, không theo cabinet | Không |
| **CAB-MN-4** | Migration `AllowMultipleIotNodesPerCabinet` không thêm / xóa bảng hoặc cột, không sửa dữ liệu. `Down` khôi phục unique chỉ khi mỗi tủ có tối đa một node; nếu không, từ chối rõ ràng trong transaction, không tự xóa / gộp node | Không |

**WP5/WP6:** dùng `iot_node_ids[]` để liệt kê đủ thiết bị; `iot_node_id` cũ chỉ là giá trị tương thích.
MapLibre có thể trả mảng properties dưới dạng chuỗi JSON (cùng lưu ý I-18).
**Đạt:** phase 1 không đổi topic hoặc payload firmware. **Chưa gửi thông báo ngoài repo.**


### CAB-MN-5 — guard tạm giữa Bridge và relay (15/11/2026)

Mỹ chốt trong chat: **chặn thao tác mâu thuẫn, trả lỗi rõ ràng** khi hai kênh gán khác node cho cùng feeder.
Phase 1 vẫn giữ hai kênh; đây không phải quyết định bỏ relay hoặc bỏ module Telemetry.

- Bridge và `feeder_control` có thể cùng tham chiếu một feeder **nếu cùng `node_id`**; feeder chưa nối relay vẫn gán nguồn Bridge được.
- Ghi source hoặc nối relay sang node khác → **409 `IOT_REGISTRATION_CONFLICT`**, `details` gồm `feeder_id`, `node_id`, `controller_node_id`. Kiểm trong service, cùng transaction; thứ tự khóa **node → feeder**.
- Nguồn tĩnh và nguồn DB cùng gán một feeder cho hai node → cùng lỗi 409, không lỗi dictionary 500. Dữ liệu đã mâu thuẫn bị chặn khi đọc power/control hoặc gửi/giao lệnh; không tự chọn một nguồn hay xóa dữ liệu. Cấu hình hợp lệ vẫn trả response như trước.
- Đường relay kiểm lúc lập kế hoạch và lúc giao lệnh (HTTP / MQTT); Bridge kiểm trước khi gửi lệnh. Port nhận DbContext đã scope của caller, kể cả MQTT không có HTTP principal.
- UNIQUE `ux_iot_source_registration_feeder_id` (PR #256, DB-only) vẫn là backstop cho hai source DB. Phase 1 không bỏ index này.
- Các GET feeder/power/map và preview/poll có thể trả 409 khi gặp cấu hình mâu thuẫn; OpenAPI khai response lỗi tương ứng. Không đổi body thành công, capability, enum, MQTT hoặc bí mật.

Quyết định trên nền CABINET / IOT-BRIDGE **SELF-SIGNED** hiện có; cần WP5/WP6/Đạt xác nhận ở FW kế tiếp. Chưa gửi thông báo ngoài repo.

**Cập nhật cấu trúc 15/11/2026 — phase 2-A:** code `Modules.Telemetry` trong các ghi chép lịch sử đã chuyển sang
`Modules.IOT/Lighting`, `Mqtt`, `Registry`, `Entities`, `Configurations`, `Jobs` và lookup. Hai đường thiết bị vẫn tồn tại;
API/schema/quyền/giao thức không đổi. VR-10…12 và IOT-CONS-1 vẫn mở; hợp nhất project không đồng nghĩa đã gỡ kênh cũ.

### IOT-CONS-1 — trạng thái Bridge chưa nối vào last_report_at của registry/map/job (15/11/2026)

**Phát hiện khi khảo sát, chưa sửa; cần chốt khi hợp nhất hai đường IoT (VR-11).**
`Modules.IOT` đọc mẫu từ Bridge để trả status/electrical; Bridge giữ heartbeat gateway trong bộ nhớ và lịch sử mẫu trong SQLite.
Hai đường này **không ghi `iot_node.last_report_at` về Postgres**. Writer hiện tại là `LightingCommandService.TouchLockedAsync`
của kênh HTTP Device / MQTT LC-12; map `NodeSilence` và job `node_offline` cùng đọc trường Postgres đó.
Vì vậy node chỉ chạy Bridge có thể có mẫu mới ở `/iot/nodes` trong khi map vẫn `never_reported` (hoặc offline theo dấu cũ);
job không suy được lần im lặng mới từ mẫu Bridge. Đây là khoảng trống của hai đường hiện có, không phải thay đổi hành vi của phase 1.

Ba tín hiệu hiện khác nhau: heartbeat gateway của Bridge (30 giây), độ mới số đo theo `NodeProfile.MaxSilenceSeconds`
(mặc định 60 giây), và liveness node theo `system_setting.iot_offline_after_minutes` (mặc định 60 phút).
**Chưa quyết định** gộp ngưỡng hoặc lấy heartbeat gateway thay heartbeat node. Phương án cần Mỹ/Đạt chốt: báo cáo có identity/version
của node, cập nhật last-report/firmware qua service có scope, giữ `NodeSilence` + chống trùng một fault/lần im lặng;
replay mẫu cũ không làm node sống giả. Firmware/mẫu đo vẫn cần VR-10, không suy phiên bản cũ từ bản hiện tại.

Chưa đổi API, payload hoặc job trong khảo sát này; chưa báo WP5/WP6/Đạt. Chỉ hiện thực sau khi chốt phương án và tương thích consumer.

### POLE-DELETE-QR — xoá cột xoá luôn mã QR của cột (15/11/2026)

**Phát hiện trên production 15/11:** xoá 6 cột SEG-004 (Phước Thiện) đều trả **409 `ASSET_IN_USE`**, `constraint = fk_qr_code_pole_pole_id`.
`qr_code → pole` là `Restrict`, và thu hồi mã chỉ ghi `revoked_at` — nên **cột nào từng được cấp mã QR thì không bao giờ xoá được**,
không có API nào gỡ được chặn.

- `DELETE /api/v1/assets/poles/{id}` giờ xoá **mọi mã QR của cột** (đang dùng lẫn đã thu hồi) trước khi xoá cột, **cùng một transaction**,
  mỗi mã một audit `deleted` (`entity_type = qr_code`, chỉ `qr_id` / `pole_id` / `active`, không bao giờ `code` — D-16).
- Thứ tự khoá như cấp / thu hồi mã: đọc cột qua filter (404) → `FOR UPDATE` hàng `pole` → đọc lại → xoá mã → xoá cột.
- **Vẫn từ chối** khi công dân đã gửi báo cáo qua mã: `citizen_submission → qr_code` là `Restrict` → 409 `ASSET_IN_USE` với constraint
  `fk_citizen_submission_…`; mã đã xoá trong transaction được rollback. Sự cố, lux reading … vẫn chặn như cũ.
- **Không đổi bề mặt API:** route, mã trạng thái, body lỗi giữ nguyên; chỉ một trường hợp 409 cũ nay thành 204. Không migration
  (FK giữ `Restrict`; xoá do service làm, có audit).

Quyết định nội bộ BE, Mỹ chốt trong chat 15/11. Không chạm bề mặt API → im lặng 3 ngày làm việc là approve.

### POLE-DELETE-PHOTOS — xoá cột xoá luôn ảnh tài sản của cột (16/11/2026)

**Phát hiện trên production 16/11:** cần xoá POLE-0270, POLE-0249 (tuyến SEG-040, cột đợt 03/10 chen giữa các cột đợt 28/09), nhưng
mỗi cột có một ảnh tài sản và `pole_asset_photo → pole` là `Restrict`; ẩn ảnh chỉ ghi `deleted_at` — nên **cột nào từng có ảnh tài sản
thì không xoá được**, cùng kiểu chặn POLE-DELETE-QR đã gỡ cho mã QR.

- `DELETE /api/v1/assets/poles/{id}` giờ xoá **mọi dòng ảnh tài sản của cột** (đang hiện lẫn đã ẩn) sau mã QR, trước khi xoá cột,
  **cùng transaction và dưới cùng khoá hàng `pole`** (khoá mà upload ảnh cũng lấy). Mỗi ảnh một audit `deleted`
  (`entity_type = pole_asset_photo`, `before` = snapshot ảnh + `object_key` / `thumbnail_key`, `after = null`), cũ trước mới sau.
- **Bytes ảnh ở lại object store** — `IObjectStore` không có hàm xoá; object không còn dòng là object mồ côi mà đối soát BE-35 báo
  (cùng nhóm với 22 object mồ côi đang chờ quyết xoá). Không bao giờ ngược lại (dòng còn mà object mất).
- Cột bị từ chối vì bảng khác (sự cố, lux reading, báo cáo công dân …) → 409 như cũ, ảnh và mã QR được rollback.
- **Tủ điện chưa đổi:** `cabinet_asset_photo → electrical_cabinet` vẫn `Restrict`, tủ có ảnh vẫn 409 khi xoá.
- **Không đổi bề mặt API:** route, mã, body lỗi giữ nguyên; chỉ một trường hợp 409 cũ nay thành 204. Không migration.

Quyết định nội bộ BE, Mỹ chốt trong chat 16/11. Không chạm bề mặt API → im lặng 3 ngày làm việc là approve.

### MAP-CENTER — bản đồ mở ở tâm các cột của xã, không ở tâm khung (17/11/2026)

| | |
|---|---|
| **Decision maker** | Mỹ (Dylan), 17/11/2026 — sau khi khung bbox của Long Phước / Long Bình được nới bằng hộp bao ranh giới (COMMUNE-BOUNDARY), tâm khung lệch khỏi cụm đèn ~1,3 km / ~2,0 km nên GIS mở ở vùng trống. Mỹ chọn sửa ở backend để web và mobile cùng đúng mà không sửa client. **SELF-SIGNED**, chạm API (đổi **ý nghĩa** một trường, không đổi hình dạng), nền tạm tới FW kế tiếp |
| **Consumer** | WP5 (GIS mở ở `map_bounds.center`), WP6 (bản đồ mở ở `map_bounds.center`). Không ai phải sửa code. **Chưa báo** |

| Mã | Quyết định |
|---|---|
| MC-1 | `GET /auth/me`: `communes[].center` = **trung bình toạ độ các cột có vị trí của xã**, kẹp vào trong `bbox` của xã; xã không có cột có vị trí → trung điểm `bbox` như CB-3; không có `bbox` → `null` như cũ. Thay CB-3 / CB-5 **chỉ cho `/auth/me`** |
| MC-2 | `map_bounds.center` = trung bình toạ độ cột của các xã **có khung**, mỗi xã nặng theo số cột (xã 3 cột ở xa không kéo bản đồ đi nửa đường), kẹp vào trong `map_bounds.bbox`; không xã nào có cột → trung điểm `bbox`. `map_bounds.bbox` giữ nguyên (CB-5) |
| MC-3 | Item `/admin/communes` **không đổi**: `center` vẫn là trung điểm khung (mô tả khung Quản trị đang sửa) |
| MC-4 | Đọc cột theo **`commune_id` lấy từ DB của tài khoản** (cùng nguồn với `communes[]`), không theo claim của token — chỉ trả trung bình và số đếm, không trả cột nào. Identity hỏi qua port `ICommunePoleCenters`, Assets hiện thực. Tâm tính lúc đọc, không lưu |

**Không đổi hình dạng:** trường, kiểu, nullable giữ nguyên; spec OpenAPI không đổi. Không migration.

**Phải báo:** WP5, WP6 — `center` giờ là tâm cụm cột, không còn là trung điểm `bbox`; client nào tự tính trung điểm từ `bbox` thì nên
dùng `center`. **Chưa báo.**

## ONE-FIXTURE — một cột MỘT bộ đèn đang dùng; hỏng bóng nào thay cả bộ (15/11/2026)

| | |
|---|---|
| **Decision maker** | **Mỹ (Dylan), 15/11/2026**, theo đề xuất của FE (WP5): một trụ một bộ đèn, các bóng trong bộ **giống nhau** (loại, công suất, ngày lắp, bảo hành); hỏng bóng nào thì **thay cả bộ** — tháo bộ cũ, gắn bộ mới, mã mới, bảo hành mới. Lý do: đèn LED đường phố là bộ liền khối; hai bóng khác trạng thái trên một trụ không có cách hiện đúng trên GIS (một trụ một chấm). **Đảo MULTI-FIXTURE (11/11), khôi phục D-11** (BE-REVIEW-02). Cách làm: **khoá còn 1 slot**, không revert schema |
| **Chạm API** | **Có, chỉ hành vi** — không bỏ / đổi trường nào: bóng thứ hai đang dùng trên một cột nay bị 409 (trước đó được nhận). **SELF-SIGNED**, nền tạm tới FW kế tiếp; chưa hợp nhất Contract |
| **Scope** | Assets (giới hạn, thông điệp, import), migration `RestrictFixtureToOneInService`; comment ở Map / WorkOrders / Statistics; `CLAUDE.md`, `traps/assets.md`, `erd.md` Q18, `templates/README.md` |
| **Consumer** | WP5 (form / import bộ đèn: chỉ một bộ mỗi trụ; thay = ngừng dùng bộ cũ rồi thêm bộ mới), WP6 (chi tiết cột). **Chưa báo** |

| Mã | Quyết định |
|---|---|
| OF-0 | **Lý do** (FE nêu, để dẫn khi hội đồng hỏi): (1) trạng thái và sự cố đều tính **theo cột** — cột mang hai bộ khác loại, khác ngày lắp mà bản đồ chỉ hiện một trạng thái thì không trả lời được "bộ nào hỏng"; (2) CV và lux đo trên xe không phân biệt được hai bộ trên cùng một cột; (3) đèn LED đường phố là bộ liền khối, thực tế thay cả bộ; (4) lịch sử vẫn giữ — thay đèn = ngừng dùng bộ cũ + ghi bộ mới. Web đã ẩn nút gắn khi cột có bộ; BE vẫn phải từ chối vì import và mobile cũng gắn được |
| OF-1 | Một cột có tối đa **một** bản ghi `fixture` đang dùng. Giữ cột `slot` và UNIQUE `ux_fixture_pole_slot_active`; thêm CHECK **`ck_fixture_active_slot`** = `removed_date IS NOT NULL OR slot BETWEEN 1 AND 1` ⇒ bộ đang dùng luôn ở slot 1, nên DB từ chối bộ thứ hai kể cả khi hai request đua nhau. `ck_fixture_slot` vẫn `1..2`: **slot 2 chỉ hợp lệ trên bộ đã ngừng dùng** (lịch sử của giai đoạn MULTI-FIXTURE). Hằng số ở `FixtureSlots` (`MaxInService = 1`, `MaxRecorded = 2`). Kiểm dữ liệu 15/11 trước migration: 0 cột hai bộ đang dùng, 0 dòng slot 2 trên `luxmap_dev` (276 bộ) và VPS (175 bộ) |
| OF-2 | `POST /assets/fixtures` khi cột đã có bộ đang dùng → **409 `POLE_HAS_ACTIVE_FIXTURE`** (mã giữ nguyên, thông điệp nay "already has a fitting in service"). Import: dòng đang dùng thứ hai cho một cột (trong file hoặc đã có trong DB) lỗi **theo dòng**. Dòng mang `removed_date` vẫn là lịch sử, không bị chặn |
| OF-3 | **Hình dạng đọc giữ nguyên** để không phá FE / mobile: `fixtures[]`, `active_fixtures[]` còn, nay tối đa 1 phần tử; `fixture_count` nay `0..1`; `fixture` / `active_fixture` / trường phẳng là chính bộ đó. `GET /statistics/warranty` lại một hàng mỗi cột (MF-6 thôi áp). Bỏ hẳn các mảng này nếu muốn là việc của FW khi hợp nhất Contract |
| OF-4 | **Thay bóng = thay cả bộ:** `PUT /assets/fixtures/{id}/removal` cho bộ cũ rồi `POST` bộ mới (mã `FIX-…` mới, `install_date`, `warranty_expiry` mới). Số bóng trong bộ vẫn là `lamp_count` (LMC-1). Bộ thực tế có bóng khác loại là trường hợp đặc biệt, ghi vào ghi chú của bộ (FIXTURE-NOTE), không tách bản ghi |
| OF-5 | **MF-5 đóng:** baseline neo vào bộ mới nhất đang dùng, mà nay chỉ có một bộ ⇒ không còn ca "ngừng bóng cũ hơn mà baseline vẫn hiệu lực". Thay bộ ⇒ neo đổi ⇒ baseline cũ ngừng khớp (giữ luật) |
| OF-6 | **Bộ sáng một phần là `dim`, không phải `out`.** `out` = trụ không có ánh sáng nào; bộ nhiều bóng tắt một phần vẫn sáng nhưng kém hơn baseline của chính trụ ⇒ `dim` (cùng luật LMC-4). Trạng thái vẫn theo cột, không theo bóng |
| OF-7 | **Lỗ hổng đã biết của OF-6:** nhãn ảnh cột chỉ có `on` / `off` (PHOTO-REVIEW), nên ảnh một bộ sáng một nửa sẽ được gắn `on` và **không** hạ cột xuống `dim`. Báo cáo tại chỗ của kỹ sư (`POST /faults`, `lamp_dim`, `field_report`) tạo sự cố mở nhưng **không** ghi `pole_current_status` (chỉ sweep được duyệt và ảnh được xác nhận ghi). Chưa quyết: thêm nhãn "sáng một phần" cho ảnh, hay để lux kế tay quyết `dim` — cả hai chạm bề mặt API, cần FW |

**Cần báo / cần quyết:** WP5, WP6 (409 ở bộ thứ hai; hình dạng đọc không đổi); OF-7 cần chốt kênh phát hiện bộ sáng một phần.

## FIXTURE-NOTE — ghi chú của bộ đèn cho trường hợp đặc biệt (15/11/2026)

| | |
|---|---|
| **Decision maker** | **Mỹ (Dylan), 15/11/2026**, đi cùng ONE-FIXTURE theo đề xuất của FE: thêm ô ghi chú cho trường hợp đặc biệt của bộ đèn (vd một bóng trong bộ khác loại) thay vì tách bản ghi |
| **Chạm API** | **Có, chỉ THÊM** — trường tuỳ chọn mới ở một request và hai response; không đổi trường nào. **SELF-SIGNED**, nền tạm tới FW kế tiếp |
| **Scope** | Assets (entity, `POST /assets/fixtures`, **`PUT /assets/fixtures/{id}`** (FN-4), import, kiểm kê), Map (chi tiết cột); migration `AddFixtureNote`; `templates/README.md`; spec sinh lại |
| **Consumer** | WP5 (form / import bộ đèn, kiểm kê, popup chi tiết cột), WP6 (chi tiết cột). **Chưa báo** |

| Mã | Quyết định |
|---|---|
| FN-1 | Cột `fixture.note text NULL`, CHECK `ck_fixture_note_length` = `char_length(note) <= 1000`. Ghi chú thuộc **lần lắp này**: thay bộ thì bộ mới có ghi chú riêng, ghi chú của bộ cũ ở lại làm lịch sử. Khác `pole.note` (POLE-NOTE — nói về vị trí trụ, ghi đè). Hệ thống không đọc chữ trong ghi chú. `Down()` từ chối khi còn bộ có ghi chú |
| FN-2 | Ghi: `POST /assets/fixtures` nhận `note?` — cắt khoảng trắng, rỗng = không có, > 1000 ký tự → 400 `VALIDATION_FAILED` (`details.field = note`), cùng luật `PoleNoteInput`. Import bộ đèn: cột **`note` tuỳ chọn**, ô trống = không có, quá dài → lỗi theo dòng. Sửa ghi chú: qua `PUT /assets/fixtures/{id}` (FN-4) |
| FN-3 | Đọc: khoá `note` (chuỗi \| null) trong `fixture` và mỗi phần tử `fixtures[]` của `GET /map/poles/{id}`, trong `active_fixture` / `active_fixtures[]` của `GET /assets/poles`. **Không** đưa vào lớp bản đồ bbox, `GET /work-orders/{id}/poles`, gói `/sync/bundle` hay thống kê bảo hành (giữ payload nhẹ như POLE-NOTE N-3); thêm nếu mobile cần |

| FN-4 | **FIXTURE-EDIT — `PUT /assets/fixtures/{fixture_id}`** (FE yêu cầu 15/11, FE đang gọi `PATCH` → **đổi sang `PUT`**, cùng khuôn mọi endpoint sửa tài sản: thay thế toàn phần, **204** không body). Capability `ManageAssets` (Quản lý). Body: `fixture_type`, `power_source`, `lamp_watt` (1..10000), `lamp_count` (1..4) và `install_date` **bắt buộc**; `warranty_expiry` vắng / `null` = không có bảo hành; `note` **vắng = giữ**, `null` / rỗng = xoá, còn lại theo FN-2. **Không đổi** `pole_id`, `removed_date`, `data_source` (không có trong body). Ngoài phạm vi xã → 404; bộ **đã ngừng dùng** → 400 `VALIDATION_FAILED` "That fitting is retired…" (cùng mã như ngừng dùng hai lần); lỗi kiểm tra → 400 có `message` đọc được. Lưu không đổi gì → không đổi `updated_by` |
| FN-5 | **Chỉ để chữa nhập sai.** Sửa giữ nguyên ID, cột và neo baseline (`FixtureSlots.NewestFirst`). Bộ được thay thật, hoặc số bóng thay đổi thật, thì vẫn **ngừng dùng + ghi bộ mới** (OF-4) — sửa tại chỗ sẽ để baseline của bộ cũ tiếp tục áp lên bộ mới. Hệ thống không phân biệt được hai ý định này; dựa vào quy trình và nhãn form của FE |
| FN-6 | Không audit riêng (bộ đèn không phải `IAudited`, như mọi sửa tài sản khác); dấu vết là `updated_by` / `updated_at`. Không có khoá hàng: sửa và ngừng dùng đồng thời không đụng chung cột nào |

**Cần báo:** WP5 (đổi `PATCH` → `PUT /assets/fixtures/{fixture_id}`, 204; trường `note` mới), WP6 (trường mới, chỉ thêm).

## ASSET-IMPORT-WORKBOOK — nạp kiểm kê từ MỘT sheet Excel (18/11/2026)

| | |
|---|---|
| **Decision maker** | **Mỹ (Dylan), 18/11/2026** — xã bàn giao sổ kiểm kê là một bảng Excel phẳng; tách thành 5 CSV đúng thứ tự khoá ngoại là việc người dùng hay làm sai. Chọn endpoint ở backend (không tách ở web) để gộp trùng, kiểm mâu thuẫn và ghi nguyên tử ở một chỗ |
| **Chạm API** | **Có, chỉ THÊM** — một endpoint mới, hai schema mới; không đổi 5 endpoint `/assets/import/{kind}`. Ngoài Contract như cả nhóm BE-12a. **SELF-SIGNED**, nền tạm tới FW kế tiếp |
| **Scope** | Assets (import); dependency mới `DocumentFormat.OpenXml` 3.5.1 (MIT, Microsoft); template `docs/templates/assets-workbook*.xlsx` + script sinh; `templates/README.md`; spec sinh lại. Không migration |
| **Consumer** | WP5 (modal import tài sản: thêm lựa chọn "một file Excel"). **Chưa báo** |
| **Ticket** | `.ai/tasks/ASSET-IMPORT-WORKBOOK.md` |

| Mã | Quyết định |
|---|---|
| WB-1 | `POST /api/v1/assets/import/workbook`, multipart `file`, `ManageAssets`, ≤ 10 MB. Chỉ `.xlsx` có chữ ký zip; khác → **415**; zip không phải OpenXml → **400**. Đọc **sheet đầu tiên**, header dòng 1, bỏ dòng trống hoàn toàn; ≤ 5 000 dòng, ≤ 200 cột, ô ≤ 2 000 ký tự |
| WB-2 | Một dòng = một cột đèn (+ bộ đèn tuỳ chọn); tuyến / tủ / mạch lặp lại theo `*_ref` trong cùng `commune_id`. Dòng đầu nhắc tới ref định nghĩa nó; dòng sau ô trống = không nói gì, ô khác giá trị = lỗi dòng. `pole_ref` trùng = lỗi. Danh sách cột và luật bắt-buộc-theo-nhóm ở ticket mục 3 |
| WB-3 | **All-or-nothing**: kiểm cả sheet, ghi 5 lớp theo thứ tự khoá ngoại trong **một transaction** (khoá advisory của cả 5 lớp, thứ tự tăng); có bất kỳ lỗi nào → không ghi gì, `committed = false`. Khác chủ ý với `{kind}` (ghi phần hợp lệ) — sheet phẳng mà ghi một phần thì lỗi dây chuyền tuyến → cột → bộ đèn khó đọc và để lại dữ liệu nửa vời |
| WB-4 | Bộ đèn: cột chưa có bộ đang dùng → thêm; đã có → so khớp, giống → `unchanged`, khác → lỗi dòng. Workbook không bao giờ sửa / thay bộ đang dùng (thay bộ đi đường CRUD, OF-4). `/assets/import/fixtures` **giữ** insert-only |
| WB-5 | Toạ độ là hai cột `*_lat` / `*_lng` (số, Invariant; `10,97` là lỗi, không tự sửa). Sheet không mang hình tuyến / mạch: tuyến mới chưa hình, tuyến đã có giữ hình (ROAD-SEGMENT-GEOM-NULL) |
| WB-6 | Response **200** + `WorkbookImportResult { committed, segments/cabinets/feeders/poles/fixtures: {inserted, updated, unchanged}, failed, total_errors, truncated, rows[], total_warnings, warnings[] }`. `row` là số dòng Excel thật; `column` là **tên cột của sheet**. Khi `committed = false` mọi số đếm là 0 |
| WB-7 | **Export** (ASSET-EXPORT-WORKBOOK, Mỹ chốt 18/11/2026): `GET /api/v1/assets/export/workbook?commune_id=…` (lặp được, qua `CommuneFilter.Narrow`; vắng = mọi xã trong phạm vi). Capability **`ReadNetwork`** (cả 4 vai trò, như đọc danh sách kiểm kê). 200 file `.xlsx` `assets-<yyyy-MM-dd>.xlsx`, cùng 26 cột và thứ tự với template import |
| WB-8 | Quá **5 000** cột trong phạm vi (giới hạn của import) → **413 `EXPORT_TOO_LARGE`** (mã có sẵn, W-6) — file xuất ra luôn nạp lại được; lọc theo `commune_id` |
| WB-9 | Một dòng một cột đèn kèm tuyến / tủ / mạch / bộ đèn **đang dùng**; bộ đã tháo không xuất. Mục tiêu: xuất → nạp lại nguyên file = mọi dòng `unchanged` |
| WB-10 | Cột **không có `external_ref`**, hoặc có mạch **không có `external_ref`**, không vào sheet 1 (nạp lại sẽ lỗi hoặc tháo mạch) mà liệt kê ở sheet 2 **`Không xuất`** (`pole_id`, `commune_id`, `reason`). Không bỏ im lặng |
| WB-11 | Giới hạn: một dòng một `data_source` (của cột). Tuyến / tủ / bộ đèn khác `data_source` với cột → nạp lại báo mâu thuẫn hoặc đổi nguồn của tài sản cha. Tuyến / tủ / mạch không có cột nào không xuất hiện (import không xoá nên không mất) |

> ⚠️ **WB-2, WB-4, WB-5, WB-9, WB-10, WB-11 bị thay** bởi ASSET-WORKBOOK-MULTISHEET (WB-12…WB-20, cuối file). WB-1, WB-3, WB-6, WB-7, WB-8 vẫn hiệu lực, WB-6 thêm trường `sheet`.

**Cần báo:** WP5 (endpoint import mới, hình dạng kết quả khác `ImportResult`, template `.xlsx`; endpoint export và nút tải). **Chưa báo.**

**Phát hiện khi hiện thực ASSET-EXPORT-WORKBOOK (18/11/2026) — sửa ở PR export, sau khi #271 đã merge với lỗi này:** `PlanFeedersAsync` gán
`feeder.Geom = geometry` mà workbook không có hình mạch, nên xuất → nạp lại xoá lộ trình mạch đã vẽ dù file không sửa.
Nay workbook **giữ** hình mạch như đã giữ hình tuyến (đúng WB-5); CSV / GeoJSON giữ luật cũ (ô `geom_wkt` trống = xoá).



## IOT-HISTORY-30S — lịch sử điện theo feeder (18/11/2026)

| Trường | Nội dung |
|---|---|
| Decision | Hai GET lịch sử chỉ theo feeder, trung bình từng khoảng 30 giây UTC, lọc from/to trước khi phân trang. Bỏ GET lịch sử theo node. |
| Decision maker | Chủ yêu cầu LuxMap IoT duyệt kế hoạch trong phiên 18/11/2026. SELF-SIGNED, chờ maintainer duyệt PR. |
| Scope | BE, Bridge, OpenAPI và tài liệu; không sửa FE, không đổi firmware, không xóa dữ liệu thô. |

- GET /api/v1/iot/feeders/{feederId}/electrical/history theo giờ đo DS3231 (UTC+07 chuyển UTC).
- GET /api/v1/iot/feeders/{feederId}/electrical/history/received theo giờ Bridge nhận UTC.
- Cả hai dùng ReadNetwork, scope xã của feeder, mới nhất trước, from bao gồm / to loại trừ.
  Tham số DateTime ISO 8601, thiếu offset được chuẩn hóa UTC theo convention chung.
  page mặc định 1, page_size mặc định 20, chuẩn hóa 1–200 theo PageRequest.
- Mỗi item: period_start, period_end, sample_count, voltage_avg (V), current_ma_avg (mA),
  power_mw_avg (mW), is_complete. Trung bình số học theo mẫu, kể cả mẫu OFF.
  Lọc mẫu hợp lệ trước khi tính; không tạo khoảng rỗng hoặc điền 0 thay mẫu thiếu.
  total đếm khoảng 30 giây có mẫu sau lọc. Khoảng đang diễn ra có is_complete=false;
  is_complete=true chỉ nói khoảng giờ đã kết thúc, mẫu gửi bù vẫn có thể cập nhật giá trị.
- Các lần thay node/Bridge trong cùng khoảng được gộp theo trọng số sample_count.
  Mẫu vẫn thuộc feeder theo khoảng gắn nguồn lúc đo; thiếu RTC dùng giờ nhận để gán nguồn.
  Lịch sử theo giờ đo bỏ mẫu thiếu RTC, lịch sử giờ nhận vẫn giữ chúng.
- Bỏ sort_by và bộ tham số after/limit của API công khai lịch sử điện.
  API mẫu điện mới nhất và chẩn đoán vẫn đọc dữ liệu thô.
  API nội bộ Bridge giữ cursor cho job đồng bộ, được bảo vệ bằng Bridge key.
- Deploy đồng thời BE và Bridge; không migration PostgreSQL, không mất telemetry.sqlite.

## ASSET-WORKBOOK-MULTISHEET — workbook kiểm kê: mỗi loại tài sản một sheet (18/11/2026)

| | |
|---|---|
| **Decision maker** | **Mỹ (Dylan), 18/11/2026** — theo mẫu `Assets_Template.xlsx` của nhóm. Sheet phẳng (#271/#276) không chứa được tài sản chưa có cột, hình tuyến / lộ trình mạch, lịch sử bộ đèn, và phải gộp trùng giữa dòng |
| **Chạm API** | **Có, đổi định dạng** của `POST /assets/import/workbook` và `GET /assets/export/workbook` (đường dẫn giữ). Chưa consumer nào gọi (WP5 chưa có nút) nên không vỡ ai. **SELF-SIGNED**, nền tạm tới FW kế tiếp |
| **Ticket** | `.ai/tasks/ASSET-WORKBOOK-MULTISHEET.md` |
| **Consumer** | WP5 (modal import / nút xuất). **Chưa báo** |

| Mã | Quyết định |
|---|---|
| WB-12 | Một `.xlsx`, sheet nhận theo **tên** (trim + NFC): `Tuyến đường`, `Tủ điện`, `Mạch điện`, `Cột điện`, `Bóng đèn`; cột = cột file CSV cùng loại trừ `commune_id` / `data_source`. Sheet vắng = không nạp loại đó; không sheet tài sản nào → lỗi. Sheet khác bỏ qua, **trừ** `IoT` có dữ liệu → lỗi "chưa hỗ trợ" |
| WB-13 | `commune_id` và `data_source` đặt **khi upload** (multipart). `data_source` bắt buộc, không mặc định. `commune_id` vắng = xã duy nhất của người gọi; phạm vi ≠ một xã mà vắng → 400; ngoài phạm vi → 403. Hai cột này xuất hiện trong sheet → lỗi |
| WB-14 | Cột không nhận mà **có dữ liệu** → lỗi header của sheet (không âm thầm bỏ); cột lạ toàn trống bỏ qua |
| WB-15 | Toạ độ `geom_wkt` (WKT) mọi sheet — thay WB-5. Tuyến và mạch: ô trống / thiếu cột = **giữ** hình (mạch khác CSV, nơi ô trống xoá). **Phần mạch thay bởi WB-21** (19/11) |
| WB-16 | Cột **mới** không `geom_wkt` thì bắt buộc `note` (chỉ workbook; CSV / form không đổi) |
| WB-17 | Bộ đèn — thay WB-4: khoá khớp `(cột, install_date)`; nhận bộ đã tháo (`removed_date`). Chưa có → thêm (ONE-FIXTURE giữ); một bộ khớp → giống = `unchanged`, khác = lỗi; nhiều bộ khớp → lỗi. CSV fixtures giữ insert-only |
| WB-18 | Vẫn all-or-nothing một transaction (WB-3). Lỗi / cảnh báo thêm **`sheet`**: `{sheet, row, column, message}` (`WorkbookRowError`); `ImportRowError` của CSV không đổi |
| WB-19 | Export — thay WB-9 / WB-10: sheet `Hướng dẫn` + 5 sheet + `Không xuất`; **mọi** tài sản trong phạm vi (cả tuyến / tủ / mạch không có cột, hình tuyến / ~~mạch~~ (WB-21), bộ đã tháo). `Không xuất` liệt kê tài sản thiếu `external_ref`, cột trên mạch thiếu mã, bộ đèn của cột thiếu mã |
| WB-20 | Giới hạn — thay WB-11: mỗi file nạp lại một xã, một `data_source`. Export nhiều xã không nạp lại được; tài sản khác nguồn trong một xã bị đổi theo nguồn chọn khi upload — `Hướng dẫn` của file xuất ghi số tài sản theo từng nguồn |
| WB-21 | **19/11/2026, thay phần mạch của WB-15 và WB-19** (FEEDER-GEOM-1 bên dưới). Sheet `Mạch điện` **không có `geom_wkt`**, ở template lẫn file xuất. Cột `geom_wkt` có dữ liệu trong sheet này → lỗi header WB-14 (*"Column 'geom_wkt' is not supported in this sheet."*); cột trống (file xuất trước WB-21) bỏ qua. Lộ trình mạch đã lưu **giữ nguyên** khi nạp lại. Ngoại lệ của WB-12 "cột = cột CSV": CSV `feeders` **vẫn** nhận `geom_wkt` như cũ |

**Cần báo:** WP5 (định dạng mới, hai trường form `data_source` / `commune_id`, `sheet` trong lỗi; WB-21 bỏ `geom_wkt` khỏi sheet mạch). **Chưa báo.**

### FEEDER-GEOM-1 — lộ trình mạch là dữ liệu lưu, không vẽ (19/11/2026)

| | |
|---|---|
| **Decision** | `feeder.geom` **giữ** (CAB-2 không đổi: cột DB, `geom_wkt` của `POST` / `PUT /assets/feeders`, `has_geometry` ở danh sách, `geom_wkt` ở chi tiết, CSV `feeders`). Nó là trường **chỉ lưu**: không lớp bản đồ nào vẽ, sơ đồ tủ (`CabinetTopologyService`) dựng đường mạch từ toạ độ tủ và cột chiếu lên tuyến. Mô tả OpenAPI của bốn trường ghi rõ điều này. Workbook bỏ cột (WB-21) vì đó là chỗ người dùng nhập tay hàng loạt rồi không thấy kết quả trên bản đồ |
| **Decision maker** | **Mỹ (Dylan), 19/11/2026**, trên đề xuất của thành viên nhóm. Phương án bỏ hẳn hai trường ở API bị **loại**: `has_geometry` đã ở Contract (§5.3.1 `:824`, `:867`), bỏ là thay đổi phá vỡ với WP5 cho một trường vô hại |
| **Chạm API** | Field / hình dạng **không đổi**; chỉ định dạng workbook đổi (WB-21, SELF-SIGNED như WB-12…WB-20). Không migration |
| **Kéo theo** | Muốn vẽ lộ trình mạch sau này → mở lại WB-21 và thêm lớp bản đồ; dữ liệu đã lưu không mất |


## IOT-CONTACT-1 — kết nối node độc lập độ mới mẫu điện (18/11/2026)

| Trường | Nội dung |
|---|---|
| Decision | status ở GET /iot/nodes và GET /iot/nodes/{id}/electrical dựa trên liên lạc node, không chỉ tuổi mẫu điện. Thêm electrical_status, last_seen_at, last_command_ack_at. |
| Decision maker | Chủ yêu cầu LuxMap IoT duyệt và yêu cầu triển khai 18/11/2026. SELF-SIGNED, chờ maintainer review. |
| Scope | BE, Bridge, OpenAPI, tài liệu. Không sửa FE/firmware, không đổi schema PostgreSQL. |

- Giữ last_received_at là giờ nhận latestTelemetry, không ghi đè bằng ACK.
- LastSeenAt theo server khi chấp nhận telemetry, ACK mới hợp lệ hoặc sensorHealth mới hợp lệ.
  Gateway heartbeat không được dùng thay node heartbeat. ACK lặp giữ receipt cũ.
  Bridge lưu LastSeenAt và LastCommandAckAt trong devices.json, đọc được snapshot cũ.
- Dùng max_silence_seconds mặc định 60 cho cả hai phép kiểm độc lập.
  Node có ACK mới vẫn online khi điện stale/no_data; chưa từng có liên lạc trả no_data.
  Loại timestamp ở tương lai khỏi bằng chứng kết nối.
- Điện fresh cần cả giờ nhận và RTC (nếu có) mới; gửi bù vẫn là stale nếu giờ đo cũ.
  Dữ liệu legacy thiếu RTC dùng giờ nhận. Không dùng ACK để cập nhật mẫu điện.
- Diagnostics thêm connection_status, electrical_status, last_seen_at, last_command_ack_at.
  status/anomalies vẫn nói chẩn đoán; telemetry_stale vẫn cảnh báo điện cũ khi node online.
  Summary thêm các trường này từ snapshot job, giữ evaluated_at và hạn cache 90 giây.
- Sửa ngoại lệ ánh xạ IOT-FAULTS-1: telemetry_stale chỉ sinh NodeOffline khi node thực sự offline.
  ACK mới không tạo Fault mất kết nối giả; Fault detected tự phục hồi có audit sau 90 giây
  liên lạc liên tục, giữ nguyên quy tắc có WorkOrder. Thuật toán iot-faults-v2-contact.
- API feeder electrical và lịch sử 30 giây giữ nghĩa số đo/nguồn của mạch; API node thể hiện kết nối.
  Deploy đồng thời BE + Bridge để theo dõi liên lạc khi backlog không thay latestTelemetry.

## ASSET-GEOM-RANGE — từ chối toạ độ ngoài EPSG:4326 khi ghi tài sản (18/11/2026)

| | |
|---|---|
| **Decision maker** | **Mỹ (Dylan), 18/11/2026** — phát hiện khi nạp thử file demo: `POINT(10.97 106.49)` (gõ vĩ độ trước) được lưu thành vĩ độ 106° |
| **Chạm API** | **Có, chỉ SIẾT kiểm tra**: giá trị trước đây được nhận nay bị từ chối; không đổi field, enum hay hình dạng. **SELF-SIGNED** |
| **Scope** | `AssetGeometry` (WKT + GeoJSON): `POST` / `PUT` tuyến, tủ, mạch, cột; import CSV / GeoJSON `{kind}`; import workbook |
| **Consumer** | WP5 (form tài sản, import). WP6 không ghi hình học tài sản qua đường này. **Chưa báo** |

| Mã | Quyết định |
|---|---|
| GR-1 | Mọi toạ độ của hình học tài sản: hữu hạn, kinh độ ∈ [-180, 180], vĩ độ ∈ [-90, 90] (biên được nhận). Sai → form: **400 `VALIDATION_FAILED`**, `details.geom_wkt` = lý do; import: lỗi dòng cột `geom_wkt` |
| GR-2 | Khi vĩ độ ngoài ±90 mà kinh độ trong ±90, thông báo gợi ý cặp số bị đảo ("looks swapped") |
| GR-3 | Không kiểm lại dữ liệu đã lưu; production 18/11/2026: 0 tài sản ngoài phạm vi. `PUT /assets/poles/{id}/location` đã kiểm sẵn (không đổi) |

**Cần báo:** WP5 — form và import có thể trả lỗi mới cho toạ độ ngoài phạm vi. **Chưa báo.**



## IOT-CURRENT-DROP-HISTORY-1 — 19/11/2026
Decision maker: Đạt (yêu cầu trực tiếp); SELF-SIGNED, nền tạm chờ maintainer duyệt.
Bỏ lamp_count_shortfall, lamp_count, estimated_lit/estimated_missing khỏi response chẩn đoán; không đếm bóng.
current_drop, voltage_loss và voltage_deviation dùng trung bình HAI mẫu ON hợp lệ liên tiếp, cùng session,
sequence kề nhau, giờ đo tăng, cả hai còn mới (<=max_silence_seconds), không nhận replay/trùng/mất mẫu.
current_drop khi dòng trung bình < nominal_current_ma*0.95 (đúng 5% không báo); chỉ xét khi CẢ HAI mẫu áp
trong dung sai và >0.1 V. voltage_loss khi |áp trung bình|<=0.1 V; còn lại so áp trung bình với nominal_voltage.
electrical_window nêu số mẫu/required_samples=2 và các trung bình; measurement vẫn mẫu mới nhất.
Giữ các trường cấu hình đếm bóng cũ để đọc profile/client cũ nhưng không dùng tính toán.
Thêm FaultType current_anomaly; lỗi điện đủ hai mẫu là chứng cứ tạo Fault (không chờ 25 mẫu/3 phút).
Giữ hardware debounce 5 phút, recovery/audit 90 giây và chống trùng như cũ. Fault cũ không bị xóa.
GET /iot/feeders/{feederId}/diagnostics và /diagnostics/history, ReadNetwork, scope xã; GET không ghi log.
Giữ node diagnostics và summary để tương thích đường dẫn, shape mới không còn số bóng hư.
Lịch sử do job ghi tối đa mỗi phút UTC: cùng feeder/node/code/nguồn/chuẩn thì gộp, ended_at là phút cuối
xác nhận vẫn có lỗi. Độ giảm thay đổi không tách log; phục hồi -> resolved, đổi nguồn/chuẩn hoặc khoảng
quan sát gián đoạn >1 phút -> interrupted. Không có upstream/dữ liệu hợp lệ không được coi đã phục hồi.
from inclusive/to exclusive lọc đợt lỗi giao khoảng, page/page_size<=200, started_at desc/id desc.
Thêm bảng iot_diagnostic_episode và history_sampled_at; giữ lịch sử khi gỡ/thay node.
Dòng chuẩn bộ 10 bóng 5V đo 93.5546875 mA (R002, AVG16, LoRa nghỉ 1500ms), nhập nominal_current_ma theo feeder.
Không hardcode dòng chuẩn cho mọi thiết bị, không tự học lại từ mẫu đang lỗi.


## IOT-SERVER-DEFAULT-BRIDGE-1 — 19/11/2026
Decision maker: Đạt (yêu cầu trực tiếp); SELF-SIGNED, nền tạm chờ maintainer duyệt.
POST /api/v1/iot/servers bỏ base_url khỏi RegisterServerRequest/OpenAPI; chỉ còn server_id, commune_id, location.
Backend chọn IotDiagnostics:BaseUrl, giữ kiểm allowlist; tương thích triển khai cũ bằng origin duy nhất nếu BaseUrl trống.
Nếu thiếu/không hợp lệ/không allowlist địa chỉ mặc định: 503 IOT_SOURCE_UNAVAILABLE; server_id sai vẫn 400 VALIDATION_FAILED.
JSON dư base_url không thể đổi đích Bridge (được bỏ qua như các unknown field JSON hiện tại).
Giữ địa chỉ nội bộ trong DB/audit, không xóa/sửa server đã đăng ký. Không hardcode docker hostname vào C#.
Admin ManageSettings tạo server, Manager không có quyền. Không đổi schema DB, MQTT broker hoặc FE.


## IOT-SERVER-IDENTITY-1 — 19/11/2026
Phần API gateway-migration bên dưới đã được thay thế bởi IOT-REMOVE-GATEWAY-MIGRATION-1; giữ nội dung để đối chiếu quyết định cũ.
Decision maker: Đạt (yêu cầu trực tiếp); SELF-SIGNED, nền tạm chờ maintainer duyệt.
Mỗi server_id lowercase là đúng một MQTT Client ID/username/gateway; Bridge dùng chung không phải thiết bị.
POST nodes bỏ gateway_id, RegisteredNode bỏ gateway_id. Key dùng /iot/servers/{serverId}/credential (POST/GET/DELETE).
GET servers chỉ đọc heartbeat/key của đúng server_id. GET servers/{serverId}/nodes phân trang ReadNetwork/scope xã.
Route/credential URL cũ chỉ chấp nhận canonical ID hoặc alias legacy đã được Admin xác nhận sau migration; không chọn tùy ý gateway khác.
Admin POST servers/{serverId}/gateway-migration nhận legacy_gateway_id, sau khi key mới đã cấp và gateway mới heartbeat online.
Bridge chuyển danh sách thiết bị có đối chiếu sở hữu, lưu snapshot atomic, ngắt client cũ, cập nhật danh sách mới và thu hồi key cũ; không chấp nhận tuyến chứa thiết bị ngoài nguồn đã đăng ký.
BE lưu alias legacy trong DB/audit để giữ URL cũ; migration idempotent, không sửa lịch sử lệnh/điện/lỗi hoặc đổi device_id.
PUT nguồn chuyển server trong cùng xã dùng compare-and-swap route tại Bridge và rollback bù nếu DB lỗi; lỗi không được âm thầm thành công.
DELETE nguồn gỡ quyền MQTT của đúng server; lịch sử feeder giữ nguyên. Firmware chỉ một Server ID; Client ID/username tự suy ra,
NVS cũ được đọc để chuyển đổi có kiểm soát (không tự đổi danh tính/key đang hoạt động).


## IOT-NODE-REGISTER-COMPACT-1 — 19/11/2026
Decision maker: Đạt (yêu cầu trực tiếp); SELF-SIGNED, nền tạm chờ maintainer duyệt.
POST /api/v1/iot/nodes chỉ nhận server_id, cabinet_id, feeder_id, device_id và nominal_voltage/current_ma/power_mw.
Bỏ data_source, supports_remote_control, lamp_count_calibration, installed_lamp_count khỏi DTO và schema tạo node.
gateway_id đã được bỏ theo IOT-SERVER-IDENTITY-1; server_id là mã gateway duy nhất.
BE tự đặt DataSource.CalibrationRig và SupportsRemoteControl=true cho endpoint thêm bộ IoT testbed này.
Quyền ManageSettings, kiểm xã/tủ/feeder, tuyến MQTT và 201/200 replay giữ nguyên.
Các thuộc tính JSON cũ dư bị bỏ qua theo quy tắc serializer hiện hành, không thay đổi giá trị mặc định do BE chọn.
Không sửa profile/node đã lưu, API registry /assets/iot-nodes hoặc JSON PUT NodeProfile tương thích cũ; không migration DB, không FE.


## IOT-NODE-FEEDER-DETACH-1 — 19/11/2026
Decision maker: Đạt (yêu cầu trực tiếp); SELF-SIGNED, nền tạm chờ maintainer duyệt.
PUT /api/v1/iot/nodes/{nodeId} dùng UpdateNodeRequest chỉ 6 trường: server_id, device_id, feeder_id,
nominal_voltage, nominal_current_ma, nominal_power_mw. Không còn xuất DTO nội bộ NodeProfile qua API.
Các ngưỡng bổ sung do BE chọn mặc định; bỏ các cờ hiệu chuẩn/số bóng cũ khỏi public JSON.
DELETE /api/v1/iot/nodes/{nodeId}/feeder mới: ManageAssets/Manager đúng xã; 204 khi gỡ hoặc gọi lại,
404 ngoài xã/không tồn tại, 409 liên kết xung đột, 503 khi Bridge chưa xác nhận/hoàn tác thất bại.
Chỉ gỡ nguồn đo và binding MQTT/relay, giữ cabinet_id, node và mọi lịch sử. Ghi action source_removed
để đóng khoảng đo theo feeder và kết thúc đợt lỗi; không thực hiện ON/OFF vật lý khi gỡ.
Nguồn cấu hình tĩnh bị nguồn DB đã gỡ ghi đè để không tự sống lại. PUT cùng node_id để gắn lại feeder.
DELETE /nodes/{nodeId} vẫn gỡ cả tủ và feeder như trước. Không migration DB, không FE.


## IOT-REMOVE-GATEWAY-MIGRATION-1 — 19/11/2026
Decision maker: Đạt (yêu cầu trực tiếp); SELF-SIGNED, nền tạm chờ maintainer duyệt.
Thay thế phần API chuyển đổi của IOT-SERVER-IDENTITY-1: gỡ POST /api/v1/iot/servers/{serverId}/gateway-migration
và POST /api/luxmap/gateways/{gatewayId}/migration nội bộ Bridge, DTO và logic ghi alias/chuyển tuyến tương ứng.
Luồng mới chỉ dùng server_id cho MQTT Client ID, username, key và đăng ký node; không có bước migration riêng.
Giữ nguyên schema/migration DB đã phát hành, LegacyGatewayId đã lưu, tuyến/key của gateway hiện có và toàn bộ
node/feeder/lịch sử điện/lệnh/lỗi. Không tự migrate hoặc thu hồi secret cũ khi deploy; mapping cũ đã lưu vẫn đọc được.
Bộ cũ chưa chuyển phải được kiểm tra binding có đối chiếu sở hữu trước khi đổi cấu hình; không xóa dữ liệu để xử lý conflict.
Endpoint đã gỡ trả 404 sau khi deploy BE/Bridge mới. Không sửa FE.


## IOT-NODE-ROUTE-RECONCILE-1 — 19/11/2026
Decision maker: Đạt (yêu cầu trực tiếp); SELF-SIGNED, nền tạm chờ maintainer duyệt.
POST nodes (kể cả replay 200) và PUT cùng nguồn đồng bộ lại tuyến MQTT, đọc xác nhận server_id/device_id.
Nguồn DB hiện có có thể sửa ACL legacy chưa thuộc server đăng ký khác, dưới guard xã/nguồn và compare-and-swap.
Không chiếm canonical ID/alias của server khác, không đoán cho nguồn mới, không thu hồi key, không sửa telemetry/lịch sử.
Giữ nguyên schema request/response, quyền Admin POST/Manager PUT; Bridge không xác nhận thì 503, tranh chấp chủ tuyến 409.
Không thêm lại gateway-migration và không sửa FE.


## IOT-NODE-DETAIL-GET-1 — 19/11/2026
Decision maker: Đạt (yêu cầu trực tiếp); SELF-SIGNED, nền tạm chờ maintainer duyệt.
Thêm GET /api/v1/iot/nodes/{nodeId}, ReadNetwork theo phạm vi xã, response IotNodeSourceDetails gồm
node_id, server_id, device_id, feeder_id, nominal_voltage, nominal_current_ma, nominal_power_mw.
Thông số danh định từ cấu hình đang hoạt động; không gọi Bridge, không trả secret/ngưỡng nội bộ, Cache-Control no-store.
200 khi có cấu hình; 404 node thiếu/ngoài xã/chưa gán nguồn hoặc đã gỡ nguồn. Không sửa dữ liệu và FE.


## REPAIR-STATUS — nghiệm thu phiếu sửa chữa công bố cột `normal` (19/11/2026)

| | |
|---|---|
| **Nguồn** | Đề xuất phía Web: sửa xong, Quản lý nghiệm thu thì cột phải chuyển bình thường ngay, không chờ đợt khảo sát theo lịch |
| **Decision maker / Date** | **Mỹ SELF-SIGNED 19/11/2026** (xác nhận trong chat). Đổi **ngữ nghĩa** `fixture_status`, không đổi hình dạng API ⇒ nền tạm, chờ FW xác nhận |
| **Consumer** | WP5: cột đổi màu ngay sau `verify`, không cần sửa code. WP6: không đổi. **Chưa báo** |
| **Scope** | `POST /work-orders/{id}/verify` của phiếu `repair`; không migration, không trường / enum mới |

| Mã | Quyết định |
|---|---|
| **RS-1** | "Trạng thái hiện tại của cột" = lần quan sát đã công bố gần nhất (sweep được duyệt, ảnh cột được xác nhận) **hoặc nghiệm thu phiếu sửa chữa**. Lý do: kỹ sư đã bật đèn và chụp ảnh `after`, Quản lý duyệt dựa trên ảnh đó — là quan sát của người, cùng loại với ảnh cột người sửa nhãn (PP-14) |
| **RS-2** | Khi `verify` phiếu **repair**, xét các cột mang sự cố có loại hiệu lực (`override_fault_type ?? fault_type`) là `lamp_out` / `lamp_dim` **vừa chuyển `verified` trong chính lần verify này**. Không xét cột chỉ nằm trên tuyến, sự cố bị bỏ qua (`skipped`), hay `segment_outage` / `node_offline` / `runtime_decline` — sự cố IoT không đổi màu cột, `node_status` vẫn theo telemetry |
| **RS-3** | Cột còn sự cố `lamp_out` / `lamp_dim` khác thuộc `FaultStatusSets.Open` ⇒ không công bố (`other_open_fault`). Thời điểm quan sát là **`completed_at`** của phiếu (lúc kỹ sư báo xong), không phải lúc Quản lý bấm; chỉ công bố khi mới hơn `last_evaluated_at ?? last_seen_at` như PP-10, nếu không ⇒ `not_newer` (một sweep sau lúc sửa thắng) |
| **RS-4** | Ghi qua writer chung `PoleStatusPublication`: `normal`, `status_confidence = null`, `last_sweep_id = last_run_id = null`; không ghi `luminance_history` / baseline. Ghi đè cả `dim` (sửa / thay bóng là lý do dim hết) — đây là chỗ khác ảnh `on`, vốn không bác bỏ được `dim` (PP-9) |
| **RS-5** | Verify repair mở transaction, khoá **`work_order` → các `pole` theo thứ tự `pole_id` ordinal**, như duyệt sweep và ảnh cột. Kết quả từng cột (`applied` / `not_newer` / `other_open_fault`) nằm trong audit `verified` của phiếu, cùng một `SaveChanges` |
| **RS-6** | Nghiên cứu: trạng thái từ nghiệm thu **không phải kết quả CV**. Đánh giá độ chính xác làm trên phiếu kiểm tra (SF-18); ai đếm theo `pole_current_status` để chấm CV phải loại các cột có `last_sweep_id = null` hoặc tra audit. Sweep sau mới hơn sẽ ghi đè nếu sửa chưa đạt |

Đường ảnh cột trên phiếu sửa chữa (PP-3, PP-9) vẫn giữ.

### WO-SCHEDULING-SUGGESTIONS — cảnh báo khi Quản lý phân lịch (19/11/2026)

Mỹ yêu cầu hiện thực luồng gợi ý và review bằng provider River; không push / PR khi chưa cho phép.
Nền origin/dev 7d20bf3 đã có cột chưa GPS, import nullable geometry, pole_gps_update và offline complete.
Không tạo staging inventory mới, không migration hay thêm task_kind.

| # | Quyết định (SELF-SIGNED, nền tạm chờ WP5/WP6) |
|---|---|
| SS-1 | Thêm GET /work-orders/suggestions (summary) và GET /work-orders/suggestions/items?kind=… (phân trang), chỉ ManageWorkOrders |
| SS-2 | Năm nhóm fault_inspection / fault_repair / missing_gps / survey_needed / overdue; phân biệt số fault, số cột/tuyến duy nhất; unknown chỉ là gợi ý khảo sát |
| SS-3 | Giữ warning đang có phiếu và trả work_order_id; ready / in_work_order / blocked. Chỉ ready trả recommended_task_kind. Command gốc vẫn kiểm lại dưới khoá, không tự tạo khi GET |
| SS-4 | commune_id lặp, segment_id, data_source CSV; mặc định field, tách testbed. Không giới hạn theo tháng lịch. Overdue dùng luật ca đêm của BE-26; nguồn theo targets, một phiếu nhiều nguồn không được cộng các lượt lọc |
| SS-5 | Dùng lại PG/GN/WSC và luồng survey; prerequisites trả lý do. Tên tuyến vẫn qua scope. Không ngưỡng khảo sát cũ chưa được duyệt, không nới quyền mobile |

Đặc tả đầy đủ / hướng dẫn tích hợp: [work-order-scheduling-suggestions.md](work-order-scheduling-suggestions.md).
WP5/WP6 chưa được báo; implementation không bao gồm giao diện FE.

## IMPORT-INITIAL-STATUS — import cột có ngay trạng thái, chỉ demo (20/11/2026)

| | |
|---|---|
| **Nguồn** | Demo: nạp file xong đèn phải sáng xanh ngay, không chờ đợt khảo sát |
| **Decision maker / Date** | **Mỹ SELF-SIGNED 20/11/2026** (đồng ý trong chat). Thêm cột tuỳ chọn vào file import, không đổi API đọc ⇒ nền tạm, chờ FW xác nhận |
| **Consumer** | WP5: ô `initial_status` mới ở sheet `Cột điện` (dropdown `normal,dim,out`); bản đồ không đổi. WP6: không đổi. **Chưa báo** |
| **Scope** | `POST /assets/import/poles` (CSV / GeoJSON) và `POST /assets/import/workbook`; không migration |

| Mã | Quyết định |
|---|---|
| **IIS-1** | Cột tuỳ chọn `initial_status` ∈ `normal` / `dim` / `out`. Trống hoặc không có cột = không tạo trạng thái (cột `unknown`). `unknown` và giá trị khác → lỗi dòng nêu ba giá trị hợp lệ |
| **IIS-2** | Chỉ khi `data_source` của file = `simulated`; khác → lỗi dòng cột `initial_status`. Lý do: dữ liệu không ai quan sát không được nằm cạnh `field` |
| **IIS-3** | Chỉ cho cột do file tạo. Cột đã tồn tại: ô bị bỏ qua, `warnings[]` có một dòng cột `initial_status`; trạng thái đang có không bao giờ bị ghi đè |
| **IIS-4** | Dòng trạng thái: `status_confidence` NULL, `last_sweep_id` / `last_run_id` NULL, `last_seen_at` = `last_evaluated_at` = lúc nạp. Ghi qua cổng `IInitialPoleStatus` → `PoleStatusPublication.StageForNewPole` (một writer), cùng `SaveChanges` với cột |
| **IIS-5** | Cột chưa GPS vẫn nhận trạng thái nhưng không hiện trên bản đồ (không có điểm) |
| **IIS-6** | Workbook: `initial_status` là cột cuối `Cột điện`, tuỳ chọn (workbook cũ không có cột vẫn nạp được); export để trống cột này. Template `assets-workbook*.xlsx` và `poles*.csv` đã cập nhật |

## IOT-COVERAGE-RADIUS-1 — 23/11/2026
Decision maker: Đạt (yêu cầu trực tiếp); SELF-SIGNED, nền tạm chờ maintainer duyệt.
POST /api/v1/iot/servers và PUT /api/v1/iot/servers/{serverId}/location nhận radius_km: số hữu hạn từ 0 đến 1000, mặc định 0; GET servers trả bán kính theo phạm vi xã.
POST /api/v1/iot/nodes bỏ cabinet_id khỏi request và nhận radius_km với cùng giới hạn; backend khoá feeder, suy ra cabinet_id từ feeder đã gán tủ, rồi tạo node trong tủ đó. Feeder chưa thuộc tủ hoặc khác xã trả 400.
PUT /api/v1/iot/nodes/{nodeId} cập nhật radius_km cùng nguồn; GET node chi tiết và GET danh sách node trả radius_km.
Lưu radius của server trong iot_server_registration và radius của node trong iot_node, migration AddIotCoverageRadius. Giữ nguyên lịch sử điện, lỗi và lệnh; không sửa FE.
Quyết định này mở rộng hợp đồng 6 trường ở mục IOT-NODE-FEEDER-DETACH-1: PUT hiện có thêm radius_km; POST node cũng nhận radius_km và không nhận cabinet_id.

## IOT-COMMAND-DEADLINE-20 — 23/11/2026
Decision maker: Đạt (yêu cầu trực tiếp); SELF-SIGNED, nền tạm chờ maintainer duyệt.
Thay thế cơ chế pending vô hạn: lệnh mới có hạn thực hiện 20 giây, hết hạn ngừng phát và node từ chối thực hiện mới. Không tự đảo đầu ra khi hết hạn; AUTO đã áp dụng vẫn tiếp tục.
GET /api/v1/iot/nodes/{nodeId}/command trả lệnh thành công gần nhất (status success); chưa có trả status no_data và mode/command/command_id null. POST cùng đường dẫn trả pending với expires_at.
GET /api/v1/iot/nodes/{nodeId}/command/history giữ phân trang, status success/pending/expired; bổ sung executed_at, acknowledged_at, expires_at và late_ack. Sự kiện sensor vẫn success, không áp hạn chấp nhận lệnh cho AUTO chuyển trạng thái.
ACK thêm executedAtUnixSeconds UTC: ACK sau hạn chỉ hợp lệ nếu thực hiện trong cửa sổ trước hạn. ACK hợp lệ muộn đổi cùng dòng lịch sử expired thành success, ghi audit command_late_ack khi BE đối chiếu; Bridge giữ sổ receipt bền vững. ACK cũ không ghi đè thành công có version mới hơn. GET command không còn phản ánh yêu cầu chưa ACK; FE theo dõi lệnh đang chờ bằng command_id trong history.
Đồng bộ BE/Bridge/node/gateway; firmware cũ thiếu executedAtUnixSeconds chỉ xác nhận được khi ACK về trước hạn. DS3231 phải có giờ đúng. Giữ nguyên mã nguồn FE và dữ liệu lịch sử.

## IOT-MEAN5-HISTORY5S — 24/11/2026
Decision maker: Đạt (yêu cầu trực tiếp); SELF-SIGNED, nền tạm chờ maintainer duyệt.
GET /api/v1/iot/feeders/{feederId}/diagnostics và route node/summary dùng trung bình cộng 5 mẫu ON mới nhất cùng session, sequence liên tiếp và còn fresh. required_samples=5; 0–4 mẫu insufficient_samples, không kết luận lỗi điện. Ngưỡng current_drop vẫn giảm quá 5%, điện áp dùng trung bình 5 mẫu; baseline vẫn nominal_current_ma của feeder, không tự đổi theo dữ liệu lỗi.
GET /api/v1/iot/feeders/{feederId}/diagnostics/history giữ schema/phân trang/lọc thời gian, worker kiểm tra mỗi 5 giây và gộp theo mốc UTC 5 giây. Lỗi liên tục giữ một dòng và cập nhật ended_at; khoảng trống hơn một phút vẫn interrupted, không đổi lịch sử cũ. Scheduler poll không chậm hơn chu kỳ job ngắn nhất, thực tế có thêm thời gian xử lý. Không sửa FE, không đổi firmware/chu kỳ telemetry 10 giây hay lịch sử điện trung bình 30 giây.

## LUX-PHOTO — số đo lux gắn với ảnh cột, máy đo cầm tay (24/11/2026)

| | |
|---|---|
| **Nguồn** | Yêu cầu WP6 (24/11): đo lux tuỳ chọn bằng máy đo ESP32 cầm tay (Bluetooth) ngay sau khi chụp ảnh / quay video cột trong phiếu; cần biết chắc số lux nào đi với ảnh nào thay vì ghép theo `pole_id` + thời gian |
| **Decision maker / Date** | **Mỹ SELF-SIGNED 24/11/2026** (chốt trong chat). Chạm bề mặt API ⇒ nền tạm, chờ FW kế tiếp xác nhận. Contract **v1.23** |
| **Consumer** | WP6: gửi `photo_id` sau khi upload ảnh thành công; ảnh lỗi hẳn thì gửi không kèm. WP5: hiện `lux_value` cạnh ảnh từ `PolePhotoItem`. WP4 / CV-12: `photo_id` trên `GET /lux-readings`. **Chưa báo** |
| **Scope** | `POST /lux-readings`, hai `GET` lux, `POST /sync/push` (`lux_reading`), mọi response `PolePhotoItem`; migration `AddLuxReadingPhotoLink` |

| Mã | Quyết định |
|---|---|
| **LUX-PHOTO-1** | `photo_id` tuỳ chọn trên `POST /lux-readings` = id `PPH-…` của ảnh hoặc clip cột. Kiểm trong `LuxReadingService` (sync dùng chung): ảnh không có / đã rút / ngoài phạm vi → `404 POLE_PHOTO_NOT_FOUND` (ngoài phạm vi KHÔNG trả 400, để không lộ ảnh tồn tại); khác cột → `400 PHOTO_POLE_MISMATCH`; đã gắn → `409 PHOTO_LUX_ALREADY_LINKED`. Trùng `client_op_id` vẫn trả `200` bản ghi cũ, không so `photo_id` |
| **LUX-PHOTO-2** | **Mỗi ảnh tối đa một số đo.** Unique partial `ux_lux_reading_photo_id` trên `(photo_id, pole_id, commune_id) WHERE photo_id IS NOT NULL` — tương đương unique trên `photo_id` vì FK ghim hai cột còn lại; index này cũng phục vụ FK. Đua nhau → bắt `23505` theo tên → 409, không truy vấn sau lỗi. Đo lại = chụp ảnh mới |
| **LUX-PHOTO-3** | FK ghép `fk_lux_reading_pole_photo` `(photo_id, pole_id, commune_id)` → `work_order_pole_photo`, `Restrict` — DB tự chặn ảnh khác cột / khác xã. Rút ảnh (xoá mềm) **không** đụng số đo và liên kết: lux là ground truth RQ1 |
| **LUX-PHOTO-4** | `PolePhotoItem` thêm `lux_id`, `lux_value`, `lux_measured_at` (null khi chưa gắn), đọc **live** qua port `IPhotoLuxLookup` (WorkOrders khai, Survey hiện thực, một truy vấn theo lô). Không ghép theo thời gian. `photo_id` thêm vào response của cả ba endpoint lux |
| **LUX-PHOTO-5** | §5.7 diễn đạt lại D-R15: `lux_value` từ điện thoại **hoặc máy đo cầm tay** (`meter_model = "LuxMap_ESP32"`), vẫn tương đối; **chỉ so cùng `meter_model`** — trộn hai thiết bị phá điều kiện "cùng máy" của D-R15. `meter_model` giữ không bắt buộc (không đổi tính bắt buộc), Contract ghi client nên luôn gửi. Server **không** dùng `LuxReading` để phân loại `dim` (dim từ sweep, D-R20); `photo_id` phục vụ ghép cặp cho đối chiếu RQ1 / CV-12. Yêu cầu này **mở lại D-R27** (từng nói không cần thêm trường cho `POST /lux-readings`) |

## IOT-NODE-EXCEL-IMPORT — 24/11/2026
Decision maker: Đạt (yêu cầu trực tiếp, file example.xlsx); SELF-SIGNED, nền tạm chờ maintainer duyệt.
POST /api/v1/iot/nodes/import (IotDiagnostics, ManageSettings/Admin) nhận multipart/form-data field file, .xlsx tối đa 5 MiB, tối đa 100 dòng node. Sheet Nodes nếu có, không thì sheet đầu tiên (hỗ trợ Sheet1 như mẫu). Dòng 1 gồm server_id, feeder_id, device_id, nominal_voltage, nominal_current_ma, nominal_power_mw; radius_km tùy chọn/mặc định0. Không nhận công thức, không tạo feeder/server/tủ, không sửa file gốc.
200 IotNodeImportResult: sheet/total/created/existing/failed/items; item có row, server_id, feeder_id, device_id, status created|existing|failed, node_id và error(code,message,field). Mỗi dòng dùng cùng core đăng ký node/feeder/MQTT và transaction độc lập, không rollback dòng thành công khi dòng khác lỗi. Lỗi cấu trúc/file400 hoặc415/413; lỗi từng dòng trả trong items. Gửi lại cấu hình giống hệt dùng node đã có, cấu hình khác trả conflict, không tự sửa qua PUT. Feeder/thiết bị trùng trong file: dòng sau failed. Các kiểm tra xã/allowlist/quyền gateway/audit và cabinet suy từ feeder giữ nguyên. API đơn POST /iot/nodes giữ hợp đồng hiện có; không sửa FE.


## USER-PERSONAL-DETAILS — 2026-11-24 (SELF-SIGNED)

Decision maker: Đạt, theo yêu cầu bổ sung hồ sơ; nền tạm chờ maintainer review.
POST /admin/users và PATCH /admin/users/{id} thêm sáu trường nullable:
`date_of_birth`, `gender`, `address`, `phone_number`, `identity_type`, `identity_number`.
GET /admin/users/{id} và GET /auth/me trả đầy đủ; danh sách admin che identity_number.
PATCH /auth/me giữ nguyên request và hành vi chỉ sửa full_name.
Gender: male/female/other. Identity type: citizen_id/identity_card/passport/other.
PATCH bỏ trường giữ nguyên, null xóa; hai trường định danh phải cùng có hoặc cùng null.
Cặp loại/mã định danh duy nhất sau trim và uppercase; điện thoại không unique. Không thêm PII vào JWT/log.
Migration chỉ thêm cột nullable, index và CHECK; tài khoản cũ không cần điền bổ sung.
Chi tiết: [USER-PERSONAL-DETAILS.md](USER-PERSONAL-DETAILS.md).


## ACCT-EMAIL — 2026-11-24 (SELF-SIGNED)

Decision maker: Đạt theo yêu cầu tách đổi email khỏi PATCH hồ sơ, nền tạm chờ maintainer review.
- PATCH /admin/users/{id} bỏ email; phát hiện trường email (kể cả null) trả 400 VALIDATION_FAILED, details.field=email, không ghi hồ sơ.
- PATCH /admin/users/{id}/email (ManageUsers/system_admin) nhận {email}, kiểm đúng định dạng, max256, không trùng bất kể hoa thường; 200 {user,notification_sent}.
- Email lưu trước SMTP. Gửi xác nhận đến địa chỉ mới qua cùng SMTP và AccountMailTemplate; giữ nguyên mật khẩu/username/phiên. Không log email hay mật khẩu trong luồng mới.
- SMTP lỗi: notification_sent=false, dữ liệu đã lưu; gọi lại cùng email để resend. true chỉ xác nhận SMTP chấp nhận gửi.
- Thu hồi link mời/reset chưa dùng gửi tới email cũ. Account invited cần Admin gửi lại invite; template không hứa mật khẩu cũ nếu chưa đặt mật khẩu.
- 400/401/403/404/409 theo envelope chuẩn. POST /admin/users và PATCH /auth/me không thay hành vi.
Chi tiết và JSON: [USER-PERSONAL-DETAILS.md](USER-PERSONAL-DETAILS.md).


## ACCT-PASSWORD-CHANGE — 2026-11-24 (SELF-SIGNED)

Decision maker: Đạt theo yêu cầu tự đổi mật khẩu với mật khẩu cũ đúng; nền tạm chờ maintainer review.
- POST /auth/password/change: Authorize ManageOwnProfile cho cả bốn vai trò, không AllowAnonymous. Body {old_password,new_password}; tài khoản luôn từ actor.UserId, không nhận ID khác.
- new_password dùng min12/max1024 và Required giống SetPasswordRequest; old_password Required/max1024, không ép min12 cho mật khẩu legacy. Không trim; trường lạ trả 400.
- Mật khẩu cũ sai: 400 VALIDATION_FAILED, details.field=old_password; không ghi dữ liệu.
- Thành công 204, giữ username/email; cập nhật hash bằng cùng hasher, thu hồi refresh sessions (reason PasswordReset hiện có) và link invite/reset chưa dùng. JWT access đã cấp vẫn sống đến hết hạn như reset cũ; client đăng nhập lại.
- Dùng chung rate policy Login, response 400/401/403/429. Hai luồng reset/change khóa account trước token để ngăn tái dùng credential và deadlock.
- Không thêm migration; không sửa PATCH /auth/me hoặc FE; không log mật khẩu.
JSON và hướng dẫn: [USER-PERSONAL-DETAILS.md](USER-PERSONAL-DETAILS.md).


## POLE-GPS-PHOTO — ảnh cột bắt buộc khi báo GPS, chép sang ảnh tài sản khi duyệt (24/11/2026)

| | |
|---|---|
| **Decision maker** | **Mỹ (Dylan), 24/11/2026** trong chat — ba câu hỏi Q-1…Q-3 của `docs/POLE-GPS-PHOTOS-FE.md`, chọn theo khuyến nghị; cùng ngày chốt D-1…D-8 của Phase 1 (`.ai/results/POLE-GPS-PHOTO-p1.md`) theo khuyến nghị, sửa PGP-3 / PGP-4, thêm PGP-6…PGP-8. Bối cảnh: cột import chưa có toạ độ thì kỹ sư đi gắn GPS **và** chụp ảnh cột cùng lúc |
| **Chạm API** | **Có** (PGP-2 thêm một luật từ chối + mã lỗi mới; PGP-3 đổi hệ quả của `verify`). PGP-1 không đổi API |
| **Nền** | **SELF-SIGNED**, nền tạm tới FW kế tiếp, xây trên WO-POLE-GPS / EV-3 / EV-4 / APH-1 (đều SELF-SIGNED). Im lặng 3 ngày làm việc = **ESCALATE**. **Đang hiện thực** (Phase 2) — ticket `.ai/tasks/POLE-GPS-PHOTO.md` |

| Mã | Quyết định |
|---|---|
| PGP-1 | **GPS là trường riêng, BE không bao giờ đọc GPS từ EXIF.** Toạ độ cột chỉ đến từ `pole_locations[]` của `complete`; toạ độ ảnh chỉ đến từ form `lat` / `lng` của `POST …/evidence`. App nên dùng **một lần đo GPS lúc bấm chụp** cho cả hai (cùng `lat`, `lng`; `accuracy_m` của lần đo đó). Mobile **được** ghi thêm GPS vào EXIF — ảnh gốc giữ nguyên byte nên EXIF còn trong bản gốc, thumbnail vẫn bỏ metadata (`media-storage.md`) — nhưng đó chỉ là bản sao, không phải nguồn. Lý do: ảnh lấy từ thư viện trên Android 10+ bị xoá GPS khi app thiếu `ACCESS_MEDIA_LOCATION`; EXIF hiếm khi có độ chính xác; đọc metadata phía server là thêm một đường giải mã ngoài `ThumbnailFactory.JpegOnly`. Hai nguồn đều do máy khách khai, nên tin cậy như nhau. **Sửa 26/11 (PG-14):** ảnh chọn từ album được dùng cho lịch GPS — **app** đọc EXIF và gửi vào các trường riêng, `accuracy_m` để trống; BE **vẫn** không đọc EXIF |
| PGP-2 | **Ảnh bắt buộc cho mỗi cột có toạ độ báo** (thay câu "ảnh không bắt buộc" của EV-3 riêng cho `pole_gps_update`). `POST /work-orders/{id}/complete` (và op `work_order_complete` của `/sync/push`) ở lệnh `pole_gps_update`: mỗi `pole_id` trong `pole_locations[]` phải có **≥ 1** ảnh `repair_evidence` của **chính lệnh này**, `kind = observation`, `pole_id` = cột đó (ảnh vòng trước `return` vẫn tính). Thiếu → **409 `POLE_EVIDENCE_REQUIRED`**, `details {work_order_id, pole_ids: [...]}` (mọi cột thiếu, theo thứ tự `pole_ids` của lệnh), không ghi gì. Cột không báo toạ độ thì không cần ảnh. Ảnh không gắn cột không tính. Kiểm **sau** kiểm hình dạng `pole_locations` (400 vẫn đi trước) |
| PGP-3 | **Ảnh đã duyệt được chép sang ảnh tài sản của cột** — sửa 24/11 theo Phase 1 (D-1, D-2): **chép byte**, không trỏ chung key (`ck_pole_asset_photo_keys` bắt key theo `photo_id` của ảnh tài sản; ảnh bằng chứng không lưu kích thước, không có trần 40 MP; báo cáo dung lượng đếm theo dòng). Một **job nền** (`scheduled_job`, chu kỳ 1 phút) chép **sau khi `verify` commit**: ảnh `observation` của lệnh `pole_gps_update` đã `verified`, `pole_id` thuộc cột có toạ độ báo ở lần `complete` cuối (**22/12: hoặc báo chỉ trạng thái đèn — PGP-9**), chưa có dòng sổ (PGP-4). Mỗi ảnh đi đúng đường upload ảnh tài sản (đọc + kiểm JPEG, trần 40 MP, thumbnail, object mới `PAP-…`). `verify` **không đổi** thời gian, lỗi hay response; gallery có ảnh sau ≤ một chu kỳ. Lệnh `verify` 409 không bao giờ thành `verified` nên không có gì để chép |
| PGP-4 | **Sổ chép** — sửa 24/11 (D-5): bảng `work_order_photo_copy` thuộc WorkOrders (không thêm cột vào `pole_asset_photo` — Assets không trỏ ngược WorkOrders): `evidence_id` (PK, FK), `work_order_id`, `pole_id`, `commune_id`, `outcome` `copied \| skipped_limit \| skipped_pixels \| missing_object`, `photo_id` (FK `pole_asset_photo`, có ⇔ `copied`), `decided_at`. Mọi FK `Restrict`. Item gallery **không** đổi. Mỗi ảnh bằng chứng xử lý đúng một lần |
| PGP-6 | **Hết chỗ / ảnh không chép được** (D-3, D-4): gallery hiện tối đa 10 ảnh — mỗi cột chép ảnh **mới nhất theo `captured_at`** trước cho tới khi đầy, còn lại `skipped_limit`. Ảnh > 40 MP → `skipped_pixels`; object mất / không giải mã được → `missing_object`, log cảnh báo. Không tự thu nhỏ; không bao giờ làm `verify` lỗi |
| PGP-7 | **Dòng chép** (D-6): `uploaded_by` = người chụp, `client_op_id` = UUIDv5(namespace cố định, `evidence_id`), `request_hash` theo công thức upload, `created_at` = lúc chép, `data_source` lấy từ cột. Mỗi ảnh một `SaveChanges` với đúng một audit `pole_asset_photo / created`, actor `system`, `after` thêm `evidence_id`, `work_order_id` |
| PGP-8 | **Sync và FE** (D-7, D-8): 409 `POLE_EVIDENCE_REQUIRED` qua `/sync/push` nằm trong `conflicts[]` với `reason = POLE_EVIDENCE_REQUIRED`, **không có `details`** (hình dạng sync không đổi) — mobile tự tính cột thiếu ảnh. `WorkOrderDetail` không thêm thông tin chép; FE ghi "ảnh sẽ được thêm vào hồ sơ cột trong ít phút" |
| PGP-5 | Không đổi: tập nhãn EV-3, `/pole-photos` (Q-3 của tài liệu FE **vẫn mở**), luật hành lang PL-3, quyền `UploadAssetPhotos`, kênh `PUT /assets/poles/{id}/location` (đường vòng của kỹ sư vẫn còn — WO-POLE-GPS) |
| PGP-9 | **Cột chỉ báo trạng thái đèn cũng được chép ảnh** (22/12/2026, **Mỹ** chốt trong chat, SELF-SIGNED; đảo câu cuối của PG-24). PGP-3 áp cho **mọi cột có trong báo cáo** của lần `complete` cuối, có toạ độ hay không; cột thuộc phiếu nhưng không được báo vẫn không chép. Không đổi request, response, DB; đổi hệ quả của `verify`. Phiếu đã `verified` trước đó mà còn ảnh chưa có dòng sổ sẽ được **chép bù** ở chu kỳ đầu sau deploy, vẫn theo giới hạn PGP-6. WP5 / WP6 **chưa được báo** |

**Đã báo WP5 / WP6 — 24/11/2026** (Mỹ gửi tin nhắn nhóm, kèm link `docs/POLE-GPS-PHOTOS-FE.md` trên nhánh PR #299; lúc gửi PR **chưa merge,
chưa deploy**): WP6 (màn cột: một nút "Chụp ảnh cột" lấy GPS + ảnh cùng lúc; đẩy hết ảnh trước `complete`; chặn "Hoàn thành" khi cột có
toạ độ chưa có ảnh; xử lý 409 `POLE_EVIDENCE_REQUIRED`, kể cả `conflicts[]` của `/sync/push`), WP5 (màn duyệt: sau `verify` gallery của cột có
ảnh trong ít phút — job nền). Còn phải báo lại khi deploy. Chưa có phản hồi; vẫn là nền SELF-SIGNED tới FW kế tiếp.

## IOT-HISTORY-RAW-1 — 25/11/2026 (SELF-SIGNED)

Decision maker: Đạt yêu cầu gộp hai API, bỏ API cũ, nhận từng mẫu và dùng measured_at làm mặc định. Nền tạm chờ maintainer review.
- GET /iot/feeders/{feederId}/electrical/history là API duy nhất: page/page_size/from/to/sort_by, mặc định measured_at, lựa chọn đối chiếu received_at; mới nhất trước.
- Bỏ /history/received (404), không giữ alias. Bỏ endpoint averages của Bridge. Không đổi quyền ReadNetwork/phạm vi xã hay lịch sử binding feeder.
- Thay DTO trung bình 30 giây bằng mẫu thô; bỏ interval_seconds/time_basis và các trường *_avg/period*. Thêm measured_at/received_at/reception_type live|backfill|null và node_id, voltage/current_ma/power_mw/lamp_command.
- Lọc from/to trước phân trang theo sort_by, mặc định giờ đo DS3231. Giữ received_at/loại nhận đầu tiên khi duplicate/restart. Firmware cũ trả loại null, không đoán từ độ trễ trên server.
- Node tạo mẫu mục tiêu 1 giây, giữ R002/trung bình16; gateway forward ngay. Giữ SD/ACK; nhịp nhận cần kiểm tra phần cứng, không bảo đảm 1Hz qua E32.
- Không migration/xóa mẫu cũ, không sửa FE. Deploy đồng bộ BE/Bridge, nạp firmware node/gateway để có metadata/nhịp mới.
Chi tiết: [IOT-ELECTRICAL-HISTORY.md](IOT-ELECTRICAL-HISTORY.md).


## FEEDER-HEALTH-1 — 26/11/2026 (SELF-SIGNED)

Decision maker: Đạt yêu cầu5 nhãn sức khỏe cho power_state của GET /assets/feeders/{id}, đã chốt bảng nhẹ/nặng và mốc20% trong chat. Nền tạm chờ maintainer review.
- FeederListItem.power_state đổi enum thành FeederHealthState: unknown, normal, warning, incident, offline; áp cho danh sách/chi tiết kiểm kê feeder. Thêm lamp_state kiểu FeederPowerState on/off/unknown, giữ control.
- Không đổi FeederPowerState của command/electrical/map. Không đổi Fault/lifecycle hay firmware. Không migration vì trạng thái tính lúc đọc.
- Offline theo liên lạc node/ACK/health, ưu tiên hơn incident; dữ liệu điện cũ khi ACK mới chỉ warning. Chưa gán IoT unknown; đã gán nhưng chưa có nguồn/mẫu/Bridge không xác minh được warning. Normal cần dữ liệu điện mới, ON đủ5 mẫu; OFF chủ động vẫn normal nếu không lỗi.
- Incident: voltage_loss, ba mã ina226_*; current_drop giảm>=20%; voltage_deviation lệch>=20% và đã vượt dung sai. Các mức dòng>5%/<20%, áp vượt dung sai/<20% và mã phần cứng còn lại là warning. Dùng tỷ lệ gốc trước làm tròn.
- Đọc DB theo trang, HTTP tối đa12 luồng/ngân sách5 giây; tái dùng cùng đánh giá diagnostics, không N+1 DB.
Bảng mã, JSON và tương thích FE: [IOT-DIAGNOSTICS.md](IOT-DIAGNOSTICS.md).

## IOT-FAULT-RECOVERY-1 — giữ detected khi tự phục hồi (2026-11-26)

Decision: theo yêu cầu người dùng/FE trong phiên 26/11, SELF-SIGNED, chờ maintainer review.
Tự phục hồi liên tục đủ 90 giây chỉ cập nhật recovered_at, note, audit Reported;
không tự rejected/confirmed hay ghi đè quyết định Manager. Tái phát dùng lại Fault
đang mở cùng node/feeder/code, xóa recovered_at và ghi audit một lần.
Inspection giữ detected khi tạo; nghiệm thu fault_present -> confirmed;
fault_absent -> rejected do Manager; inconclusive giữ nguyên chờ quyết định.
Lịch sử feeder thêm fault_id và fault_status nullable, liên kết lưu bền từng episode;
status active/resolved/interrupted vẫn độc lập. Không có iot_review_status.
Dữ liệu rejected cũ không tự mở hàng loạt; script riêng chỉ xử lý các dòng đã xác minh audit.

## POLE-GPS-ACCURACY — `accuracy_m` tuỳ chọn để lấy toạ độ cột từ ảnh trong album (26/11/2026)

| | |
|---|---|
| **Decision maker** | **Mỹ (Dylan), 26/11/2026** trong chat. Bối cảnh: buổi demo phải chọn ảnh từ album, mà ảnh trong album không có độ chính xác GPS; điền số giả bị loại vì Quản lý dựa vào `accuracy_m` để duyệt toạ độ vào GIS |
| **Chạm API** | **Có**, dạng **nới**: request bỏ bắt buộc một trường, response có thể trả `null`. App cũ gửi đủ trường vẫn chạy như trước |
| **Nền** | **SELF-SIGNED**, nền tạm tới FW kế tiếp, xây trên WO-POLE-GPS PG-10 / PG-11 và POLE-GPS-PHOTO PGP-1. Im lặng 3 ngày làm việc = **ESCALATE**. Migration `AllowUnknownPoleReportAccuracy`: merge #309 (`b97528a`), đã áp VPS 26/11 12:47 UTC và `luxmap_dev` 26/11 |

| Mã | Quyết định |
|---|---|
| PG-14 | **`accuracy_m` trong `pole_locations[]` là tuỳ chọn.** `POST /work-orders/{id}/complete` (và op `work_order_complete` của `/sync/push`): thiếu khoá hoặc `null` = **nguồn không báo độ chính xác**; có giá trị thì vẫn ≥ 0 và hữu hạn (sai → 400 như PG-10). `pole_id`, `lat`, `lng`, `captured_at` vẫn bắt buộc. `WorkOrderDetail.pole_locations[].accuracy_m` có thể là `null` — nghĩa là **không rõ**, không phải "chính xác tuyệt đối". DB: CHECK `ck_work_order_pole_target_report_complete` chỉ còn đòi `lat` / `lng` / `captured_at` đi cùng nhau; `reported_accuracy_m` không bao giờ có mặt khi không có báo cáo. `verify` không đổi: toạ độ không rõ độ chính xác vẫn ghi vào GIS theo luật hành lang PL-3 — Quản lý quyết định có duyệt hay `return` |
| PG-15 | **Mobile (WP6) khi chọn ảnh từ album:** xin quyền `ACCESS_MEDIA_LOCATION` (thiếu thì Android 10+ xoá GPS khỏi ảnh); đọc GPS trong EXIF, gửi vào `lat` / `lng` của cả form ảnh lẫn `pole_locations`; `accuracy_m` gửi giá trị tag `GPSHPositioningError` nếu có, không thì để trống — **không điền số mặc định**. `captured_at`: `DateTimeOriginal` là giờ địa phương không múi giờ, đổi sang UTC bằng `OffsetTimeOriginal`, thiếu thì +07:00. Ảnh không có GPS trong EXIF thì không dùng làm toạ độ cột. Chụp trực tiếp trong app vẫn như PGP-1 (một lần đo, có `accuracy_m`) |
| PG-16 | **Web (WP5):** cột "Độ chính xác" của màn duyệt hiện **"Không rõ"** khi `accuracy_m = null`, để Quản lý cân nhắc trước khi `verify` |

**Rollback:** `Down()` của migration thất bại khi còn báo cáo mang `reported_accuracy_m = NULL` — các báo cáo đó là dữ liệu thật, phải quyết
cách xử lý trước khi quay lại.

**Phải báo:** WP6 (PG-15, trường `accuracy_m` có thể bỏ trống), WP5 (PG-16, `accuracy_m` có thể `null`). Chưa báo.

## WO-SORT — `completed_at` / `closed_at` trên danh sách phiếu + tham số `sort` (27/11/2026)

| | |
|---|---|
| **Decision maker** | **Mỹ (Dylan), 27/11/2026** trong chat. Bối cảnh: màn "phiếu đã đóng" cần hiện và sắp theo lúc hoàn thành / đóng mà không gọi detail từng phiếu |
| **Chạm API** | **Có**, dạng **thêm**: hai khoá mới trên item, một query tuỳ chọn. Vắng `sort` = thứ tự cũ; client cũ không đổi gì |
| **Nền** | **SELF-SIGNED**, nền tạm tới FW kế tiếp. Im lặng 3 ngày làm việc = **ESCALATE**. Không migration |

| Mã | Quyết định |
|---|---|
| WOS-1 | **`completed_at`, `closed_at`** (ISO UTC `Z`, nullable) thêm vào item của `GET /work-orders` — kéo theo phiếu trong `GET /work-orders/agenda` (cùng kiểu item). Detail đã có hai khoá này, giá trị không đổi. `completed_at` = lần `complete` gần nhất, `return` xoá lại `null`; `closed_at` = lúc `verify` / `cancel`. Phiếu huỷ trước khi làm có `closed_at` mà `completed_at = null` |
| WOS-2 | **`GET /work-orders?sort=`** một khoá, tiền tố `-` = giảm dần: `created_at`, `updated_at`, `completed_at`, `closed_at`. Mặc định **`-created_at`** (đúng thứ tự trước đây). `completed_at` / `closed_at` `null` xếp **cuối** ở cả hai chiều. Hoà thì theo `created_at, length(work_order_id), work_order_id` **cùng chiều với khoá**. Khoá lạ, rỗng sau `-`, hay nhiều khoá → `400 VALIDATION_FAILED`. AND với mọi filter, giữ phân trang — ví dụ `?wo_status=verified,cancelled&sort=-closed_at` |

**Rollback:** gỡ tham số và hai khoá — không dữ liệu nào phụ thuộc.

**Phải báo:** WP5 / WP6 (hai khoá mới trên item, `sort`). Chưa báo.

## WO-PEOPLE — tên người tạo, người được giao và người duyệt trên phiếu (29/11/2026)

| | |
|---|---|
| **Decision maker** | **Mỹ (Dylan), 29/11/2026** trong chat, theo yêu cầu của WP5 (Khang). Bối cảnh: "Biên bản nghiệm thu" A4 của Superior chỉ có mã tài khoản, mà Superior không gọi được `/work-orders/assignees` lẫn `/admin/users`. Web đang in `created_by` dưới nhãn "Quản lý thẩm duyệt" và ở ô chữ ký, trong khi mọi Quản lý của xã đều duyệt được — nên thêm cả người duyệt thật |
| **Chạm API** | **Có**, dạng **thêm**: khoá mới trên item và detail; không đổi / bỏ khoá cũ, không thêm quyền |
| **Nền** | **SELF-SIGNED**, nền tạm tới FW kế tiếp. Im lặng 3 ngày làm việc = **ESCALATE**. Không migration |

| Mã | Quyết định |
|---|---|
| WOP-1 | Item của `GET /work-orders` **và** `WorkOrderDetail` có thêm **`assigned_to_name`**, **`created_by_name`** (họ tên tài khoản **lúc đọc**, không phải bản chụp lúc tạo phiếu); item thêm cả **`created_by`** (trước đây chỉ detail có). `assigned_to_name = null` khi phiếu chưa giao. Kéo theo phiếu trong `GET /work-orders/agenda` (cùng kiểu item) và mọi nơi trả detail (`/sync/bundle`, response của các thao tác trên phiếu) |
| WOP-2 | **`verified_by`**, **`verified_by_name`** = Quản lý đã bấm `verify`, đọc từ audit `work_order / verified` (D-R13, append-only) — không thêm cột. `null` khi `wo_status` khác `verified`, và ở phiếu `verified` không có audit đó (dữ liệu nạp thẳng vào DB, như bộ mock). **Không bao giờ thay bằng người tạo** |
| WOP-3 | **Web (WP5):** nhãn "Quản lý thẩm duyệt", ô chữ ký (cả bản PDF) và cột "Duyệt" đọc **`verified_by_name`**, không đọc `created_by_name`; `null` → hiện `-` |

**Rollback:** gỡ các khoá mới — không dữ liệu nào phụ thuộc.

**Phải báo:** WP5 (WOP-1…WOP-3), WP6 (khoá mới trên item / detail / gói sync, không cần sửa code nếu bỏ qua khoá lạ). Chưa báo.

## WO-POLE-GPS (tiếp) — nhãn Sáng/Tắt cho cột chưa có toạ độ (29/11/2026)

| | |
|---|---|
| **Nguồn** | Đề xuất của WP6 (Thịnh): kỹ sư đứng tại cột mới thì ghi luôn đèn đang Sáng hay Tắt, để lúc duyệt toạ độ cột có trạng thái ban đầu. Ảnh cột (`/pole-photos`) không dùng được vì từ chối cột chưa có toạ độ (GN-3) |
| **Decision maker** | **Mỹ (Dylan), 29/11/2026** trong chat: không kiểm giờ ở BE, nhãn tuỳ chọn, cột có toạ độ gửi nhãn → 400. Tên trường và `lamp_state_pole_ids` theo khuyến nghị BE |
| **Chạm API** | **Có**, dạng **thêm**: một trường tuỳ chọn ở request, hai khoá ở response, enum mới `ObservedLampState`. App cũ không gửi nhãn vẫn nộp được. **Đổi ngữ nghĩa** `verify`: thêm một nguồn trạng thái cột và sự cố |
| **Nền** | **SELF-SIGNED**, nền tạm tới FW kế tiếp, xây trên PG-10…PG-16 và PP-9 / PP-10 / PP-14 / PP-15. Im lặng 3 ngày làm việc = **ESCALATE**. Migration `AddPoleGpsLampState`, chưa áp `luxmap_dev` / VPS |

| Mã | Quyết định |
|---|---|
| PG-17 | Phần tử `pole_locations[]` của `POST /work-orders/{id}/complete` (và op `work_order_complete` của `/sync/push`) thêm **`observed_lamp_state`**: `on` \| `off`, **tuỳ chọn**. Thiếu khoá hoặc `null` = **không quan sát được**, không bao giờ hiểu là `off`. Nhãn là trạng thái đèn **tại `captured_at`** (ảnh album: lúc chụp ảnh). Không dùng tên `lamp_state` vì API mạch điện đã dùng tên đó cho trạng thái điện IoT |
| PG-18 | Chỉ nhận nhãn cho cột **chưa có toạ độ lúc tạo lệnh**. Server chốt cờ này khi tạo lệnh và trả **`WorkOrderDetail.lamp_state_pole_ids`** (thứ tự `pole_ids`; `[]` ở loại khác; có trong `/sync/bundle`). Cột được đặt toạ độ giữa chừng **vẫn** nhận nhãn. Gửi `on` / `off` cho cột khác → 400 `VALIDATION_FAILED`, `details {field: "pole_locations", pole_id}`, từ chối **cả báo cáo** (qua sync: nằm trong `rejected[]`); `null` luôn hợp lệ. Giá trị lạ → 400 `details.field = "pole_locations"`. Lệnh còn mở lúc chạy migration: cột hiện chưa có toạ độ thì được nhận nhãn |
| PG-19 | `WorkOrderDetail.pole_locations[].observed_lamp_state` trả nhãn đã báo, `null` = không ghi nhận. `return` **giữ** nhãn; `complete` sau **thay toàn bộ** báo cáo kể cả nhãn, nên mobile phải gửi lại. Trước `verify`, nhãn không chạm bản đồ hay sự cố |
| PG-20 | `verify` công bố nhãn **cùng transaction** với toạ độ, sau khi đặt cột, qua `PoleStatusPublication`, theo luật ảnh cột người gán nhãn: chỉ áp khi `captured_at` **mới hơn** `last_evaluated_at ?? last_seen_at`, không thì `not_newer` và **không** tạo sự cố. `off` → `out`. `on` → `normal`, riêng `normal` / `dim` **giữ nguyên cùng confidence** và chỉ tiến mốc quan sát; `out` / `unknown` / chưa có → `normal`. `on` không đóng sự cố. ⚠️ `on` → `normal` mà không có lux là **cùng chỗ lệch D-R31-2** với ảnh cột (D-R31 điểm 3: thiếu số đo thì không tự coi là Normal); hai đường dùng chung `SurveyPublicationRules.PhotoStatus`, nên O-2 chốt đổi luật thì đổi cả hai. Trạng thái mới có confidence, sweep, run = `null`; không ghi `luminance_history` / baseline. Mọi lỗi duyệt (`POLE_OFF_SEGMENT`, ngoài ranh giới xã…) → không ghi toạ độ, trạng thái hay sự cố nào |
| PG-21 | `off` được áp tạo tối đa một `lamp_out` **`confirmed`**, chỉ khi cột chưa có sự cố mở cùng loại hiệu lực. `source_channel = field_report`, `reported_by` = kỹ sư được giao, `confirmed_by` = Quản lý duyệt, `detected_at = captured_at`; xã / tuyến / `data_source` lấy từ cột; severity theo cấu hình khảo sát; không confidence, không phiên bản model. Audit `fault / created` mang `work_order_id`; kết quả từng cột nằm ở `pole_status` trong audit `verified` của phiếu |
| PG-22 | **BE không kiểm giờ chụp** (Mỹ chọn; **sửa 20/12 bởi PG-25**: nay kiểm ngày, vẫn không kiểm giờ trong ngày; **21/12 PG-25-FLAG**: ảnh trước ngày tạo phiếu được nhận và gắn cờ, không chặn). ⚠️ Đèn tắt ban ngày là bình thường: duyệt một nhãn `off` ghi ban ngày **tạo sự cố `lamp_out` giả**. Chặn ở hai chỗ: **mobile (WP6)** cảnh báo khi `captured_at` là ban ngày và cho chọn "Không quan sát được" (`null`); **web (WP5)** hiện nhãn (Sáng / Tắt / Không ghi nhận) cùng `captured_at` giờ VN **trước nút duyệt**, và báo rõ `off` sẽ tạo sự cố. Nghiên cứu: trạng thái này là quan sát của người, **không phải kết quả CV** — như RS-6, loại khỏi phép chấm CV |

**Thứ tự triển khai:** BE → web hiện nhãn → mobile bắt đầu gửi. Mobile gửi trước web thì Quản lý duyệt mà không thấy nhãn.

**Rollback:** `Down()` từ chối khi đã có nhãn. Gỡ ứng dụng thì giữ schema: code cũ chạy được với hai cột mới (cờ mặc định `false`).
Trạng thái và sự cố đã công bố không tự thu hồi.

**Phải báo:** WP6 (PG-17…PG-19, PG-22), WP5 (PG-19…PG-22). Chưa báo.

## WO-POLE-GPS (tiếp) — nhãn Sáng/Tắt cho mọi cột của phiếu (07/12/2026)

| | |
|---|---|
| **Nguồn** | Kịch bản demo: import 1 tủ điện và 3 cột (2 cột có GPS, 1 cột không). Cột vừa import **không có trạng thái** dù có toạ độ hay không, nên phiếu `pole_gps_update` là lúc ghi trạng thái ban đầu cho cả 3 |
| **Decision maker** | **Mỹ (Dylan), 07/12/2026** trong chat: phiếu cập nhật vị trí nhận trạng thái đèn cho mọi cột, không chỉ cột chưa có toạ độ |
| **Chạm API** | **Có**, dạng **nới ngữ nghĩa**: không đổi hình dạng request / response. Request trước đây bị 400 nay được nhận; `lamp_state_pole_ids` liệt kê mọi cột. Web và mobile đọc trường này nên tự hiện thẻ Sáng/Tắt cho mọi cột, không phải sửa code |
| **Nền** | **SELF-SIGNED**, sửa PG-18, nền tạm tới FW kế tiếp. Im lặng 3 ngày làm việc = **ESCALATE**. Migration `AllowLampStateOnEveryGpsPole` |

| Mã | Quyết định |
|---|---|
| PG-23 | **Thay PG-18.** `observed_lamp_state` nhận cho **mọi cột của phiếu** `pole_gps_update`. `WorkOrderDetail.lamp_state_pole_ids` = toàn bộ `pole_ids` (giữ trường để client cũ chạy đúng; `[]` ở loại khác). Nhãn vẫn đi kèm một báo cáo toạ độ (PG-10, PG-17): cột đã có toạ độ cũng phải gửi `lat` / `lng` / `captured_at`, và `verify` ghi toạ độ đó theo luật hành lang PG-12 — đo lệch hành lang thì cả phiếu 409 `POLE_OFF_SEGMENT`. Giá trị lạ vẫn 400. Luật công bố PG-20 / PG-21 / PG-22 không đổi: chỉ áp khi mới hơn quan sát đã công bố, `on` không đè `dim`, `off` tạo `lamp_out` `confirmed`. DB: CHECK `ck_work_order_pole_target_lamp_state_allowed` còn `reported_lamp_state IS NULL OR reported_lat IS NOT NULL`. `was_unlocated` giữ lại, nay chỉ cho biết phiếu đặt cột mới hay dời cột cũ. Tên loại phiếu trong thông báo: "cập nhật vị trí và trạng thái đèn"; giá trị enum `pole_gps_update` **không đổi** |

**Rollback:** `Down()` từ chối khi đã có nhãn trên cột vốn có toạ độ lúc tạo phiếu — đó là dữ liệu hiện trường.

**Phải báo:** WP6 và WP5 — thẻ Sáng/Tắt sẽ hiện cho mọi cột; đổi chữ tên loại phiếu nếu muốn khớp thông báo. Phiếu tải về trước khi deploy mang danh sách cũ tới lần đồng bộ sau. Chưa báo.

## WO-POLE-GPS (tiếp) — cột đã có toạ độ chỉ ghi trạng thái đèn (07/12/2026)

| | |
|---|---|
| **Nguồn** | Tiếp PG-23: bắt kỹ sư đo lại toạ độ cột đã có GPS là thừa, và số đo lệch có thể làm hỏng toạ độ từ file import hoặc làm cả phiếu 409 |
| **Decision maker** | **Mỹ (Dylan), 07/12/2026** trong chat: cột đã có GPS chỉ cập nhật trạng thái, cột chưa có gì thì cập nhật cả hai; làm BE và mobile |
| **Chạm API** | **Có**, dạng **thêm**: request nới (một phần tử `pole_locations[]` được thiếu `lat` / `lng`), response thêm hai khoá. `pole_locations[]` của response **giữ hình dạng** (`lat` / `lng` không bao giờ `null`), nên client trước PG-24 vẫn đọc được phiếu |
| **Nền** | **SELF-SIGNED**, xây trên PG-10…PG-23, nền tạm tới FW kế tiếp. Im lặng 3 ngày làm việc = **ESCALATE**. Migration `AllowLampOnlyGpsPoleReport` |

| Mã | Quyết định |
|---|---|
| PG-24 | Cột **đã có toạ độ lúc tạo phiếu** (`WorkOrderDetail.gps_optional_pole_ids`, thứ tự `pole_ids`, `[]` ở loại khác, có trong `/sync/bundle`) được báo **chỉ trạng thái đèn**: phần tử `pole_locations[]` của `complete` / `work_order_complete` bỏ cả `lat` lẫn `lng`, **bắt buộc** `observed_lamp_state` (`on` \| `off`) và `captured_at`, **không** có `accuracy_m`. Thiếu một trong hai toạ độ, cột chưa có toạ độ, thiếu nhãn hoặc có `accuracy_m` → 400 `VALIDATION_FAILED` `details {field: "pole_locations", pole_id}`, từ chối cả báo cáo. Cột đó vẫn cần **ít nhất một ảnh `observation`** của phiếu (PGP-2), và `verify` **không dời** nó — chỉ công bố trạng thái theo PG-20 / PG-21, dưới cùng khoá `FOR UPDATE` cột như cột có toạ độ (review Codex 07/12: thiếu khoá thì một ảnh cột mới hơn được duyệt song song có thể bị nhãn cũ đè). Audit `completed` ghi `pole_lamp_reports` cạnh `pole_locations`, để lần `complete` sau thay báo cáo vẫn còn dấu nhãn cũ. Response: báo cáo chỉ-trạng-thái nằm ở **`WorkOrderDetail.pole_lamp_reports[]`** `{pole_id, captured_at, observed_lamp_state}` (thứ tự `pole_ids`), **không** ở `pole_locations[]`. `return` giữ, `complete` sau thay toàn bộ như PG-19. Gửi kèm toạ độ cho cột đã có toạ độ vẫn hợp lệ (dời cột như PG-12). Ảnh của báo cáo chỉ-trạng-thái ~~không chép sang ảnh tài sản~~ **được chép như cột có toạ độ (sửa 22/12, PGP-9)**. DB: CHECK `ck_work_order_pole_target_report_complete` thêm nhánh `lat`/`lng`/`accuracy` null + `captured_at`, nhãn có mặt + `NOT was_unlocated`; `ck_work_order_pole_target_lamp_state_allowed` còn `reported_lamp_state IS NULL OR reported_captured_at IS NOT NULL` |

**Thứ tự triển khai:** BE → mobile bắt đầu gửi báo cáo chỉ-trạng-thái. **Web (WP5) phải hiện `pole_lamp_reports[]` trên màn duyệt trước khi mobile phát hành**: web chưa đọc khoá này thì Quản lý duyệt mà không thấy nhãn, trong khi `off` vẫn tạo sự cố.

**Rollback:** `Down()` từ chối khi còn báo cáo chỉ-trạng-thái.

**Phải báo:** WP6 (gửi báo cáo chỉ-trạng-thái theo `gps_optional_pole_ids`), WP5 (hiện `pole_lamp_reports[]` trên màn duyệt). Chưa báo.

## ASSET-IMPORT-SYNC — preview, xoá dòng và cảnh báo cột gần nhau (09/12/2026)

| | |
|---|---|
| **Nguồn** | Ticket ASSET-IMPORT-SYNC, phản hồi Review 1: Excel cần thêm / sửa / xoá / xử lý dữ liệu trùng |
| **Decision maker** | Mỹ giao hiện thực theo ticket; **SELF-SIGNED**, nền tạm tới FW kế tiếp |
| **Chạm API** | **Có, additive**: form `dry_run`, cột workbook `action`, response `dry_run` và `deleted`. Năm endpoint import từng loại giữ nguyên |
| **Nền** | Xây trên ASSET-IMPORT-WORKBOOK / WB-12…WB-21. Không migration, không dependency mới; im lặng 3 ngày làm việc = **ESCALATE** |

| Mã | Quyết định |
|---|---|
| WB-22 | `POST /api/v1/assets/import/workbook` thêm form bool **`dry_run`**, mặc định `false`. Preview chạy cùng planner/transaction và luôn rollback. Response thêm `dry_run`; preview hợp lệ có `committed=false`, số đếm và cảnh báo thật; có lỗi giữ số đếm 0 / cảnh báo rỗng. Không lưu audit, thông báo hay dấu cập nhật |
| WB-23 | Bốn sheet tuyến / tủ / mạch / cột thêm **`action`** tuỳ chọn: trống / `upsert` hoặc `delete`, trim + không phân biệt hoa thường. Xoá chỉ cần `external_ref`, sheet chỉ xoá không đòi header upsert. Mã không tồn tại / trùng mã trong sheet / action lạ → lỗi dòng. Không có action cho bộ đèn; giữ luật header WB-14 |
| WB-24 | Sau upsert, xoá cột → mạch → tủ → tuyến bằng service CRUD hiện có (QR/ảnh cột cùng transaction). FK chặn → lỗi dòng kèm bảng/constraint, rollback cả file; dừng các lượt xoá còn lại khi gặp FK. Mỗi `WorkbookKindCounts` thêm **`deleted`** (fixtures luôn 0). Không suy xoá từ dòng vắng |
| WB-25 | Cột cách cột khác cùng xã, khác `external_ref`, **≤ 3 m** → một cảnh báo ở `pole_lat` nêu mã gần nhất và khoảng cách mét (vị trí vẫn là `geom_wkt`). Kiểm cả DB và file, sau các lượt ghi/xoá trong transaction; thiếu GPS không cảnh báo. Cắt warnings ở 100, `total_warnings` thật. Chỉ `SpatialFunctions.DistanceMeters` đo mét, bbox 4326 lọc thô trước; chạy theo lô 100, không N+1 |

**Rollback:** gỡ phần mở rộng ứng dụng, không đổi schema. Client cũ bỏ qua các field mới, file cũ không có action vẫn upsert.
**OpenAPI:** chủ repo sinh lại bằng pipeline export → consolidate → lint; không sửa tay `docs/openapi/*.json` trong ticket này.
**Phải báo:** WP5 (preview/confirm, action và số đếm xoá), WP6 nếu đọc workbook result. Chưa báo.

## POLE-LAST-MAINTENANCE — lần bảo trì gần nhất của cột (09/12/2026)

| | |
|---|---|
| **Nguồn** | Phản hồi hội đồng Review 1: chưa có thời điểm bảo trì gần nhất theo cột; ticket `POLE-LAST-MAINTENANCE` |
| **Decision maker** | Yêu cầu triển khai ticket trong chat, 09/12/2026; định nghĩa bám đúng truy vấn cột của phiếu hiện tại |
| **Chạm API** | **Có**, thêm hai trường response nullable, chỉ đọc: `last_maintained_at` (UTC ISO-8601 `Z`) và `last_maintenance_work_order_id` |
| **Nền** | **SELF-SIGNED**, nền tạm tới FW kế tiếp; xây trên WO-12 / PG-5. Im lặng 3 ngày làm việc = **ESCALATE**. Không đổi schema / migration |

| Mã | Quyết định |
|---|---|
| PLM-1 | Trả hai trường ở gốc `GET /api/v1/map/poles/{id}`, từng `PoleListItem` của `GET /api/v1/assets/poles`, và `pole` trong chi tiết `GET /api/v1/assets/poles/{id}`. **Không** thêm vào properties GeoJSON `/map/poles`, gói offline hay request ghi |
| PLM-2 | Lấy `completed_at` lớn nhất **khác null** trong các phiếu `task_kind = repair`, `wo_status = done \| verified` phủ cột. Không có phiếu phù hợp → **cả hai null**. Inspection, survey, pole_gps_update không phải bảo trì; open / assigned / in_progress / cancelled không tính, kể cả còn `completed_at`. Không lấy `closed_at` / thời điểm nghiệm thu. Hoà `completed_at`: ưu tiên `created_at` mới hơn, rồi `length(work_order_id), work_order_id` giảm dần để chọn ID ổn định |
| PLM-3 | “Phủ cột” dùng **chung truy vấn** với `GET /work-orders/{id}/poles`: cột hiện ở `segment_id` của phiếu (trừ pole_gps_update) hoặc tuyến trong `work_order_segment`, **hợp** mục tiêu `work_order_pole_target`, **hợp** cột mang sự cố nối bằng `work_order_fault` (kể cả liên kết đã nhả). Cột chưa tuyến không khớp phiếu chưa tuyến chỉ vì cả hai null. Ảnh `work_order_pole_photo` / `repair_evidence` không tự thêm liên kết phủ cột. Đây là quan hệ **hiện tại**, không phải ảnh chụp lúc hoàn tất: chuyển tuyến / sửa liên kết có thể đổi kết quả |
| PLM-4 | Tính lúc đọc; Assets khai port `IPoleMaintenanceLookup`, WorkOrders hiện thực, Map dùng lại port. Một truy vấn tập hợp cho mọi ID của trang sau phân trang, chọn một phiếu mới nhất mỗi cột trong SQL; không N+1. Giữ query filter trên cột, phiếu, tuyến nối, mục tiêu và sự cố: phạm vi xã **và bộ lọc người được giao của phiếu** giữ nguyên. Kỹ sư chỉ thấy lịch sử phiếu mình mở được; Quản lý thấy các phiếu trong xã. Không bỏ filter để lấy lịch sử của người khác. Cột ngoài xã vẫn 404 trước lookup |

**C3 supersedes PLM-1/2:** AM-C9 thay nghĩa trường thời gian, thêm `last_maintenance_source`, và chỉ trả WO ID khi repair thắng.
PLM-2/3/4 vẫn xác định ứng viên repair (gồm visibility và coverage), không còn mô tả toàn bộ nguồn bảo trì. Xem AM-C8…10.

**OpenAPI:** chủ repo xuất lại và sinh `docs/openapi/*.json`; ticket này không sửa tay các file sinh, không sửa Contract hợp nhất.

**Impact / rollback:** thay đổi response dạng thêm, client cũ bỏ qua được; bỏ lookup và hai trường để rollback ứng dụng, không có dữ liệu hay migration cần hoàn tác.

**Phải báo:** WP5 / WP6 về hai trường mới và giới hạn theo quyền đọc phiếu; chưa báo.

## SEGMENT-PROXIMITY — xếp tuyến gần tuyến đã chọn, kèm khoảng cách (10/12/2026)

| | |
|---|---|
| **Nguồn** | Phản hồi hội đồng Review 1: giao việc theo khu vực liền nhau; ticket `SEGMENT-PROXIMITY` |
| **Decision maker** | **Mỹ (Dylan), 10/12/2026** — ký D-1…D-8 của `.ai/results/SEGMENT-PROXIMITY-p1.md` theo đề xuất |
| **Chạm API** | **Có**, cộng thêm: `GET /api/v1/assets/segments` nhận `near_segment_id` (lặp được) và `radius_m`; `SegmentListItem` thêm `distance_m` (`double \| null`). Không gửi tham số mới thì kết quả và thứ tự như cũ. Không đổi capability, schema hay migration |
| **Nền** | **SELF-SIGNED**, nền tạm tới FW kế tiếp, chưa lên Contract. Im lặng 3 ngày làm việc = **ESCALATE** |
| **Trạng thái** | Đã hiện thực và sinh lại OpenAPI (10/12/2026), chưa deploy. Đặc tả: `.ai/tasks/SEGMENT-PROXIMITY.md` |

| Mã | Quyết định |
|---|---|
| SP-1 | Mở rộng danh sách tuyến hiện có, không thêm endpoint |
| SP-2 | `distance_m` là khoảng cách ngắn nhất giữa **hai đường** trên EPSG:3405 (đường chim bay), không phải tâm–tâm |
| SP-3 | Nhiều tuyến đã chọn → lấy nhỏ nhất |
| SP-4 | Tuyến đã chọn không nằm trong `items` / `total`. Thứ tự `distance_m` (null cuối), `created_at`, `length(segment_id)`, `segment_id` |
| SP-5 | Tuyến chưa hình: không có `radius_m` → xếp cuối với `null`; có `radius_m` → bị loại. Tuyến **đã chọn** chưa hình → 409 `SEGMENT_GEOMETRY_REQUIRED`, `details.segment_ids` |
| SP-6 | Một tuyến đã chọn không tồn tại hoặc ngoài phạm vi xã → 404 `ASSET_NOT_FOUND` cả request. `commune_id` chỉ lọc kết quả |
| SP-7 | `radius_m` tuỳ chọn, không mặc định, `0 < radius_m ≤ 50000`, cần `near_segment_id`; tối đa 200 tuyến đã chọn; sai → 400 `VALIDATION_FAILED`. Mục tiêu < 500 ms với 2 000 tuyến |
| SP-8 | Drift SELF-SIGNED, sinh lại OpenAPI cùng code, không sửa Contract hợp nhất ở ticket này |

**Impact / rollback:** response thêm field, client cũ bỏ qua được; bỏ hai tham số và field để quay lui, không có dữ liệu cần hoàn tác.

**Phải báo:** WP5 — hai tham số mới, `distance_m` là đường chim bay, chỉ gửi tuyến có `has_geometry = true`; tin soạn ở `.ai/results/SEGMENT-PROXIMITY-p2.md`. **Chưa báo.**

## DEVICE-WARRANTY — bảo hành tủ điện, node IoT và danh sách gộp (10/12/2026)

Mỹ ký D-1…D-10 ngày 10/12/2026. **SELF-SIGNED**, chạm API, **chỉ thêm**, nền tạm tới FW.

- **DW-1:** `warranty_expiry` nullable trên tủ và node. POST inventory vắng/null không ghi; PUT vắng giữ, null xoá, ngày sai 400 `VALIDATION_FAILED` (`details.field=warranty_expiry`). POST `/iot/nodes` và import node ghi ngày khác rỗng cả khi node đã có; null/vắng giữ. `PUT /iot/nodes/{id}` không nhận ngày: có khoá `warranty_expiry` → 400 `VALIDATION_FAILED` (cùng cách ASSET-MAINTENANCE D-5 từ chối trường inventory), không lặng lẽ bỏ qua.
- **DW-2:** `warranty_status` của W-1/W-2 áp cho GET `/assets/cabinets[/{id}]` và `/assets/iot-nodes[/{id}]`. Không thêm vào map, `/iot/nodes`, sync bundle. Một luật `WarrantyWindow`, hôm nay qua `WarrantyCalendar`, mặc định 90 ngày (D-9).
- **DW-3:** GET `/api/v1/statistics/asset-warranty`, `ReadStatistics`, enum `asset_kind: fixture | cabinet | iot_node`. Query `asset_kind`, `status`, `data_source` CSV; `commune_id` lặp; `within_days` 0…3650 đổi cửa sổ expiring; `format`, `page`, `page_size`. Chỉ fixture đang dùng, mọi tủ, mọi node còn trong bảng (kể cả đã tháo). Item phẳng theo ticket DEVICE-WARRANTY; fixture lấy nguồn của cột. Mặc định **mọi nguồn** (ngoại lệ ST-1). `counts[]` theo `(asset_kind,data_source)`, active/expiring/expired/unknown/total, bỏ qua `status` và `asset_kind`. Thứ tự hạn sớm trước, unknown cuối; hoà fixture/cabinet/iot_node rồi created_at/length(id)/id. CSV chỉ items, bỏ phân trang, tối đa 10 000, 413 `EXPORT_TOO_LARGE`, tên `asset-warranty-YYYY-MM-DD.csv`.
- **DW-4:** Workbook `Tủ điện`: `external_ref,cabinet_name,geom_wkt,warranty_expiry,action`; CSV/GeoJSON tủ cũng nhận ngày. Ô trống/thiếu cột giữ; delete bỏ qua ngày. Node `Nodes` thêm ngày sau radius_km, `Details` cũng thêm; ISO hoặc ô ngày Excel nguyên, không công thức, 100 dòng giữ nguyên. File cũ vẫn nạp. `/statistics/warranty` không đổi.
- **DW-5:** Migration `AddDeviceWarrantyExpiry`: hai cột date NULL, không backfill/default/index. Down từ chối khi còn hạn; rollback app giữ schema tương thích. DB đích chép dữ liệu phải apply migration trước.

**Phải báo:** WP5 (endpoint mới, bỏ ngưỡng 30 ở card Quản lý và dùng `expiring_within_days` response, cột Excel). WP6 không đổi. Chưa gửi thông báo ngoài repo.

## ASSET-IMPORT-REVIEW — đối chiếu và xác nhận import Excel (10/12/2026)

| Phạm vi | Thay đổi |
|---|---|
| Workbook tài sản | Thêm `POST /api/v1/assets/import/workbook/preview` và `POST /api/v1/assets/import/workbook/commit`, quyền `ManageAssets`. Phiên gắn với người tải và một xã/phường. |
| Hồ sơ bộ đèn | Mã thực tế duy nhất trong xã/phường, có thể null với hồ sơ cũ. Thêm `lamp_code` và `lamp_model` vào thông tin bộ đèn đang lắp. |
| Quyết định và lịch sử | Lưu quyết định trong phiên, lưu các thay đổi trong cùng giao dịch. Trả `IMPORT_PREVIEW_STALE` khi dữ liệu liên quan thay đổi hoặc phiên chưa xác nhận đã hết hạn. |

Xem [Nhập tài sản chiếu sáng bằng Excel](ASSET-WORKBOOK-REVIEW.md).


## ASSET-POLE-PHYSICAL — sở hữu và thông số trụ (cập nhật nhập tự do)

Chủ tính năng đã duyệt thay đổi này, chờ review tích hợp web/mobile; chưa merge phần cập nhật. Quyền API/phạm vi xã không đổi. POST/PUT `/api/v1/assets/poles[/{poleId}]`; GET danh sách trong items, chi tiết inventory trong pole, chi tiết map cấp gốc. Không mở rộng map layer/sync.

| Trường | Kiểu | Quy tắc |
|---|---|---|
| is_owned | boolean | POST thiếu=false; PUT thiếu giữ; null không hợp lệ |
| material | string/null | Tự do, trim, tối đa 128; không enum; POST thiếu/null/chuỗi trắng=null; PUT thiếu giữ, null/trắng xóa |
| height_m | number/null | Mét, hữu hạn >0; PUT thiếu giữ, null xóa |
| cross_section_size_mm | number/null | mm, hữu hạn >0; PUT thiếu giữ, null xóa; không cần mô tả cách đo |
| cross_section_shape | string/null | Tự do, trim, tối đa 128; cùng ngữ nghĩa với material |

Bỏ material_other và cross_section_shape_other khỏi request/response và DB. Quy tắc cũ other + kích thước bắt buộc mô tả bị hủy. note chỉ ghi chú vị trí, Excel vẫn yêu cầu note cho trụ mới chưa GPS. Preview xét văn bản tự do, số đo bắt buộc ô Number; ô trống giữ, số 8.50 bằng 8.5; preview cũ phải tạo lại. Bỏ hai cột “khác”, bỏ dropdown chất liệu/hình dạng, các dropdown còn lại giữ nguyên.

Migration PolePhysicalFreeText chuyển dữ liệu trước khi bỏ cột: mã chuẩn sang tên tiếng Việt; other sang mô tả cũ hoặc Khác; null giữ nguyên. Down khôi phục cặp other + mô tả để không mất văn bản tự do. Mẫu BE/web đồng bộ, chỉ sửa file Excel bên web. Chi tiết: [ASSET-POLE-PROPERTIES.md](ASSET-POLE-PROPERTIES.md).


### ASSET-IMPORT-REVIEW bổ sung Nhà sản xuất (17/12/2026)

Sheet Bóng đèn bổ sung cột tùy chọn **Nhà sản xuất** → `manufacturer` (trim, tối đa 128 ký tự). Preview/commit và export hỗ trợ trường đã có trên Fixture/API CRUD; không thêm cột DB hay endpoint. File cũ/ô trống giữ dữ liệu đang có, bóng mới mặc định null. Trường tham gia so sánh/conflict của bóng đèn; xuất rồi preview lại giữ nguyên. Mẫu tải web đồng bộ với mẫu BE, không thay mã giao diện. Trạng thái: đã được chủ tính năng yêu cầu triển khai, **chờ review liên module**, chưa merge. Chi tiết: [ASSET-WORKBOOK-REVIEW.md](ASSET-WORKBOOK-REVIEW.md#nhà-sản-xuất-bóng-đèn).


### Lịch sử quyết định thuộc tính trụ

Các quyết định bổ sung trường `_other` và chuyển kiểm tra mô tả cách đo sang `_other` trước đây được thay thế hoàn toàn bằng quy tắc nhập tự do ở mục ASSET-POLE-PHYSICAL phía trên. Không còn yêu cầu consumer gửi hoặc đọc hai trường `_other`.


## IOT-HARDWARE-ADMIN-RECOVERY — báo Admin sau tự phục hồi

Chủ tính năng đã duyệt triển khai, chờ review tích hợp; chưa merge. Giữ URL, body và response hai API report-to-admin/complete-admin-report. Manager đúng xã báo được hardware/telemetry_stale còn mở dù recovered_at khác null. Ngoại lệ rejected cũ: recovered_at có giá trị, confirmed_by null, audit iot/rejected tồn tại và không có audit user/confirmed hoặc user/rejected. Từ chối thủ công, resolved/verified không được báo mới. Không thay fault_status/recovered_at khi gửi; nội dung thông báo/email nêu rõ tự phục hồi và hai thời điểm.

Khóa Fault và delivery hiện có tiếp tục chống trùng theo fault_id. Request gửi lại kể cả sau hoàn thành trả kết quả đã lưu, không tạo thêm thông báo/mail job. Admin hoàn thành lỗi mở → resolved; rejected tự phục hồi cũ giữ rejected, chỉ admin_report=completed, giữ recovered_at. Phiếu sửa chữa đang hoạt động vẫn chặn. Không migration, không sửa FE. Tài liệu: [IOT-HARDWARE-FAULT-ADMIN-FE.md](IOT-HARDWARE-FAULT-ADMIN-FE.md).


## IOT-ELECTRICAL-INSPECTION — kết luận lỗi mạch hoặc IoT đo sai

Chủ tính năng duyệt triển khai BE, chờ review web/mobile, chưa merge. Complete inspection mở rộng fault_outcomes với diagnosis (circuit_fault/iot_measurement_fault) và diagnosis_note cho bốn mã lỗi điện IoT. Fault hiện tại không đổi loại; rule outcome/verify được cập nhật theo mục dưới. Báo cáo riêng lưu snapshot và revision; return/cancel giữ lịch sử và supersede. Admin nhận thông báo/email khi IoT đo sai, hoàn thành báo cáo qua API mới, Manager/kỹ sư xem được.

API mới GET /iot/inspection-reports, GET /iot/inspection-reports/{id}, POST /iot/inspection-reports/{id}/complete. Quyền đọc: Manager/FieldEngineer/SystemAdmin với phạm vi xã/phân công; hoàn thành chỉ SystemAdmin. GET WorkOrder thêm inspection_reports; Fault thêm liên kết báo cáo khi có quyền truy cập. Migration thêm bảng report và outbox email; chống trùng trong transaction hoàn thành và unique (work_order_id,fault_id,revision), sync receipt giữ nguyên. Không sửa FE. [Hướng dẫn web/mobile](IOT-ELECTRICAL-INSPECTION-WEB-MOBILE.md).


## IoT electrical inspection: outcome/diagnosis mới (chủ tính năng đã duyệt)

Áp dụng POST /api/v1/work-orders/{id}/complete và work_order_complete trong POST /api/v1/sync/push cho current_drop, current_when_off, voltage_loss, voltage_deviation. Thay thế quy tắc ghép diagnosis trước đây.

- fault_present: bắt buộc diagnosis = circuit_fault hoặc iot_measurement_fault và diagnosis_note trim 1–2000 ký tự. Circuit gửi Manager; IoT đo sai gửi Manager/Admin và xếp email Admin ngay khi complete, dùng chống trùng hiện có.
- fault_absent, inconclusive và lỗi ngoài bốn mã: bỏ hẳn diagnosis/diagnosis_note; gửi kèm kể cả null trả 400 VALIDATION_FAILED. fault_absent không tạo iot_inspection_report và không báo/email Admin.
- Manager verify: lỗi mạch detected → confirmed; IoT đo sai hoặc không có sự cố detected → rejected, giữ fault_type gốc. Trạng thái khác/inconclusive theo quy tắc hiện có.
- Follow-up repair loại báo cáo iot_measurement_fault còn hiệu lực, gồm outcome fault_present và báo cáo cũ fault_absent; explicit fault_ids cũng không được đưa lại lỗi này. Superseded không ảnh hưởng kết luận mới.
- Tương thích báo cáo đã lưu: giữ nguyên outcome/diagnosis, vẫn đọc, verify và Admin complete; request mới phải theo rule mới. Không thêm migration cho thay đổi này. Chưa merge; không sửa giao diện.

Hướng dẫn tích hợp: docs/IOT-ELECTRICAL-INSPECTION-WEB-MOBILE.md.

The `AllowResolvedIotFaultRecurrence` migration changes the unique active-diagnostic index: resolved rows leave the active key only when both Admin completion and recovery are recorded. Open or continuously faulty rows remain protected. Apply both migrations. Downgrade to the former unique index can fail after multiple historical episodes exist; retain data and review rollback rather than deleting history.

## IMPORT-ERROR-CELL — lỗi import chỉ rõ ô và giá trị (20/12/2026)

Mỹ yêu cầu trong chat. `errors[]` của preview import có đối chiếu (`ReviewedImportIssue`) thêm hai trường tuỳ chọn:
`cell` (địa chỉ Excel, ví dụ `M2`; `null` khi lỗi không chỉ vào một cột) và `value` (giá trị đang ghi trong ô, số ngày Excel
đổi sang `YYYY-MM-DD`; `null` khi ô trống). Chỉ thêm, không đổi trường cũ, không đổi schema DB. WP5 hiển thị cả hai.

## FAULT-WAIT — "chờ sửa" đếm từ lúc duyệt, chặn ảnh cũ ở phiếu cập nhật vị trí (20/12/2026)

Mỹ chọn trong chat. Vì sao: một cột vừa import đã hiện "Chờ 52 ngày" — kỹ sư gửi ảnh thư viện chụp 28/10, server lấy giờ chụp làm
`detected_at` (đúng PG-21) và web đếm ngày chờ từ đó. **SELF-SIGNED**, chạm API (thêm một trường, thêm một luật từ chối). Không migration.

| # | Quyết định |
|---|---|
| FW-1 | Item sự cố (`GET /faults` và mọi chỗ trả cùng hình) thêm **`confirmed_at`** (`null` khi chưa duyệt). `detected_at` **giữ nghĩa** "lúc nhìn thấy". Web đếm "Chờ sửa chữa" từ `confirmed_at`; `sort=detected_at`, bộ lọc kỳ và thống kê không đổi |
| PG-25 | **Sửa 21/12 (PG-25-FLAG): từ "từ chối" thành "nhận và gắn cờ".** `complete` của phiếu `pole_gps_update` (và op `work_order_complete` của `/sync/push`) **nhận** phần tử `pole_locations[]` có `captured_at` **trước 00:00 (Asia/Ho_Chi_Minh) của ngày tạo phiếu** và gắn cờ cột đó: `captured_before_order = true` ở phần tử tương ứng của `pole_locations[]` **và** `pole_lamp_reports[]` trong `WorkOrderDetail`. Áp cho cả cột có toạ độ lẫn cột chỉ báo đèn. Quản lý quyết định lúc duyệt; **cờ không chặn `verify`**. Ảnh chụp trong ngày tạo phiếu, trước giờ tạo: cờ `false`. `captured_at` ở tương lai vẫn 400 `VALIDATION_FAILED`. Báo cáo mới (sau `return`) thay cả khối cờ: cột có ảnh mới hoặc không còn trong báo cáo thì cờ về `false`. Sync: không còn vào `rejected[]` vì lý do này. Bản cũ (20/12) trả 400 với `details.earliest_captured_at` — đã bỏ |

⚠️ ~~Toạ độ đọc từ ảnh chụp những ngày trước (PG-14) không còn dùng được cho phiếu mới; báo cáo offline dùng ảnh cũ bị từ chối.~~ **Đã sửa 21/12, xem PG-25-FLAG bên dưới.**
Sự cố đã tạo trước thay đổi này **không** được sửa.

**Phải báo:** WP5 (FW-1). Chưa báo. (WP6 PG-25: thay bằng PG-25-FLAG.)

### PG-25-FLAG — ảnh cũ ở phiếu cập nhật vị trí: gắn cờ thay vì chặn (21/12/2026, SELF-SIGNED)

Mobile (WP6) đề nghị. Vì sao: PR #404 (717c6cc, 20/12) làm hỏng ca nộp lại bằng ảnh thư viện cũ — WO-0004, Quản lý trả về sáng 21/12 và
dời hạn sang 23/12; kỹ sư nộp lại bằng ảnh EXIF 03/10 và 28/10, cả báo cáo bị 400 `VALIDATION_FAILED` mà kỹ sư không biết lý do.
Chạm API (thêm một trường, bỏ một luật từ chối). Một migration: cột `work_order_pole_target.reported_before_order boolean NOT NULL DEFAULT false`.

| # | Quyết định |
|---|---|
| PG-25-FLAG-1 | Server nhận báo cáo và ghi cờ từng cột; mốc so sánh giữ nguyên (00:00 Asia/Ho_Chi_Minh của ngày tạo phiếu). `captured_at` tương lai, toạ độ, PG-24, trùng `pole_id` vẫn kiểm như cũ |
| PG-25-FLAG-2 | `captured_before_order: bool` thêm vào **mỗi** phần tử của `pole_locations[]` và `pole_lamp_reports[]` (`WorkOrderDetail`). Luôn có mặt, `false` khi không cờ. Cờ cũng nằm trong audit `completed` (cùng payload) |
| PG-25-FLAG-3 | Ảnh cũ vẫn là bằng chứng sai ngày: khi duyệt, `detected_at` của sự cố `lamp_out` do nhãn `off` vẫn là giờ chụp (PG-21); "chờ sửa" đếm từ `confirmed_at` (FW-1) nên không bị lệch |
| PG-25-FLAG-4 | **Không đổi:** quy tắc ảnh bằng chứng (PGP-2), kiểm tra hành lang tuyến lúc verify (409 `POLE_OFF_SEGMENT`), kiểm tra ranh giới xã |

**Phải báo:** WP5 — hiện cảnh báo cạnh cột có cờ, **trước nút duyệt**, ví dụ "Ảnh chụp 03/10/2026, trước ngày tạo phiếu 20/12/2026"; không chặn duyệt.
WP6 — bỏ xử lý 400 riêng cho ảnh cũ nếu đã làm. Chưa báo.

## CABINET-SEGMENT — tủ điện ghi tuyến nơi tủ đặt (20/12/2026, SELF-SIGNED, nền tạm tới FW)

Mỹ duyệt trong chat. Mục đích: form thêm cột gợi ý được tủ khi chọn tuyến, kể cả tuyến chưa có cột.

- `electrical_cabinet.segment_id` `text NULL`, FK `road_segment` **Restrict**, không ghép `commune_id` (giống `pole.segment_id`: tuyến liên xã).
  Migration `AddCabinetSegment` chỉ thêm cột + index + FK; không backfill, tủ cũ là `null`. `Down()` bỏ cột (mất giá trị đã nhập).
- **Là vị trí đặt tủ, không phải phạm vi cấp điện.** "Tủ cấp cho tuyến nào" vẫn suy từ tủ → mạch → `pole.segment_id`.
- `POST /assets/cabinets`: `segment_id` tuỳ chọn; chuỗi trắng → 400, tuyến không có / ngoài phạm vi → 404.
  `PUT`: **vắng khoá = giữ**, `null` = xoá; chỉ tra cứu khi đổi sang tuyến khác.
- `GET /assets/cabinets` và `/{id}`: thêm `segment_id`, `segment_name` (`null` khi chưa ghi; `segment_name` `null` khi tuyến ngoài phạm vi).
- `DELETE /assets/segments/{id}` trả 409 `ASSET_IN_USE` khi còn tủ ghi tuyến đó (kể cả tủ đã ngừng dùng).
- **File Excel / CSV:** sheet Tủ điện thêm cột không bắt buộc `segment_external_ref` (tiêu đề tiếng Việt **Đặt trên tuyến**).
  Ô trống hoặc thiếu cột **giữ** tuyến đã lưu; mã không tìm thấy là lỗi dòng; không đối chiếu xã của tủ với xã của tuyến ở CRUD,
  còn file Excel chỉ nhận mã tuyến của đúng xã đang nạp (như cột). Xem trước: đổi tuyến là `RELATION_CONFLICT`; bỏ tuyến mới
  thì tủ vẫn tạo, không gắn tuyến. File xuất ghi cột này. Muốn gỡ tuyến khỏi tủ thì dùng web hoặc `PUT` với `null`.
- Chưa làm: lớp bản đồ `/map/cabinets`, gói sync.
- **FE:** lưu ô chọn tuyến ở form thêm / sửa tủ; gợi ý tủ ở form thêm cột (ưu tiên tủ đang cấp nhiều cột nhất trên tuyến, rồi tủ đặt trên tuyến).
