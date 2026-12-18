# Ngừng sử dụng cột — POLE-RETIRE

Mỹ chốt 18/12/2026; bổ sung tạm tới FW kế tiếp, xem [contract-drift.md](contract-drift.md#pole-retire--ngừng-sử-dụng-cột-18122026).

`PUT /api/v1/assets/poles/{poleId}/retirement`, capability `ManageAssets` (Quản lý), không body, trả **204**.
Gọi lại giữ nguyên thời điểm đầu. Cột không tồn tại hoặc ngoài xã trả **404**; không có endpoint khôi phục.

Còn sự cố `FaultStatusSets.Open`, phiếu chưa `verified`/`cancelled` (kể cả `done`, qua tuyến, đích GPS hoặc sự cố),
hoặc báo cáo công dân `pending` → **409 `POLE_IN_USE`**, `details{fault_ids[], work_order_ids[], citizen_report_ids[]}`.
Tra qua port của Assets, mỗi module sở hữu trả lời trên cùng DbContext/transaction; không thêm reference ngược.

**Mã bóng (Mỹ chốt cách A):** mọi bộ đèn của cột đã ngừng, kể cả bộ đã thay trước đó, nhận `code_released = true` nên `lamp_code`
được dùng lại. Bộ thay trên cột đang dùng **vẫn giữ mã** (RFC-8 không đổi) và vẫn có trong file xuất.

Thành công ghi `pole.retired_at` UTC và ngày UTC vào `removed_date` của mọi bộ đèn đang lắp. Nếu hồ sơ bộ đèn ghi ngày lắp
trong tương lai, cần sửa ngày trước (400 `VALIDATION_FAILED`), để giữ CHECK `removed_date >= install_date`.
Chi tiết kiểm kê trả `retired_at` ở cấp gốc; chi tiết bản đồ cũng trả trường này. Danh sách không có bộ lọc khôi phục.

Không gắn dữ liệu mới vào cột đã ngừng: trigger `*_pole_not_retired` trên 19 bảng có `pole_id`, cộng `work_order_fault`
đi qua sự cố, trả **409 `POLE_RETIRED`**. Sửa hàng lịch sử giữ nguyên `pole_id` vẫn được. Trigger cũng chặn kích hoạt lại
bộ đèn đã tháo trên cột đã ngừng. `FOR SHARE` của trigger phối hợp với `FOR UPDATE` của retirement.

## Các chỗ đọc hiện trạng đã ẩn

| Chỗ đọc | Hiện thực / phạm vi |
|---|---|
| `GET /assets/poles` và hai bộ lọc chưa tuyến/chưa GPS | `AssetCrudService.ListPolesAsync`, lọc trước count/page |
| `pole_count` của tuyến và mạch trong list/detail | `AssetCrudService.SegmentRow`, `FeederRow` |
| Cột trên tuyến, trên mạch, chưa mạch | `AssetCrudService.TopologyPageAsync` |
| `GET /map/poles` | `MapQueryService.PoleQuery`, lọc trước giới hạn 2000 và phép chiếu |
| `GET /map/segments` / offline segments | `ProjectSegmentsAsync`: `pole_count` và suy quan hệ thiết bị chỉ tính cột đang dùng |
| `GET /map/iot-nodes` | `MapQueryService`: suy tuyến của node qua cột đang dùng |
| Sơ đồ tủ điện | `CabinetTopologyService`: không đếm/đặt cạnh/chẩn đoán thiếu tuyến hoặc GPS từ cột đã ngừng |
| Tâm bản đồ của xã trong auth | `CommunePoleCenters.CentersAsync` |
| Thống kê trạng thái, độ phủ hiện tại; danh sách bảo hành và CSV | `StatisticsService.Poles`; `AssetWarranty` lọc cột đang dùng |
| Chọn cột của phiếu mới | `WorkOrderPoleService.CoveredPoles`: phiếu tạo sau retirement không tự nhận cột qua tuyến; đích GPS/sự cố mới còn được trigger canh |
| Đề xuất lịch: chưa GPS/chưa khảo sát và sự cố | `SchedulingSuggestionService.Poles`, `WorkOrderFaultEligibility.ForScheduling` |
| Auto-dispatch / khám phá xã của tuyến khảo sát | Dùng hai query trên và `WorkOrderAssignees.SurveyCommunes` |
| Khảo sát mới / GIS snapshot mới | `SurveyChainageQuery.Poles`, `SurveyProcessor` khám phá scope không lấy cột đã ngừng |
| Sync bundle | `MapQueryService.PolesOnSegmentsAsync`: cột đang dùng; giữ ngoại lệ cột thuộc phiếu đang giữ của chính caller, kể cả qua đích GPS/sự cố |
| Trang công dân / nhận báo cáo QR | `PublicReportService.ResolveAsync`, kiểm lại sau khoá trước khi ghi |
| Danh sách QR | `QrCodeService.ListAsync`; cấp mã mới bị trigger từ chối |
| Điều khiển đèn | `LightingCommandService`: scope, số cột không điều khiển được, tuyến bị ảnh hưởng và số cột chưa tuyến |
| Job runtime bộ đèn | `FixtureRuntimeJob`: chỉ bộ đang lắp trên cột đang dùng |
| Xuất Excel | `AssetExportWorkbook`: cột đang dùng và bộ đèn chưa tháo, lọc trước giới hạn số dòng |
| Đối chiếu import CSV/GeoJSON/Excel, review/commit, xoá theo mã | `HoldingTheirCode`, `ExistingByRefAsync`, `ReferenceIndexAsync`, `ReadInventoryAsync`, `WriteReviewedFixturesAsync`, `WorkbookSync.DeleteIdsAsync` |
| Cảnh báo cột gần nhau trong Excel | `WorkbookSync`: chỉ so vị trí cột đang dùng |
| Kiểm cột ngoài hành lang khi sửa hình tuyến | `RequirePolesInCorridorAsync`: vị trí lịch sử không chặn chỉnh hiện trạng |

Bảo trì đến hạn hiện chỉ có tủ/node, không có cột; không thêm loại tài sản hay thay đổi hành vi đó.

## Các chỗ cố ý giữ cột đã ngừng

| Chỗ đọc / ghi | Lý do |
|---|---|
| `GET /assets/poles/{id}`, `GET /map/poles/{id}` | Hồ sơ, tọa độ, mã cũ và `retired_at`; bộ đèn đang dùng rỗng sau retirement |
| Phiếu cũ và `GET /work-orders/{id}/poles` | Phiếu có trước retirement vẫn đọc cột theo coverage của phiếu |
| Sự cố cũ: list/detail, tọa độ, mã đèn, lịch công việc | Join pole và fixture lịch sử không bị lọc; sửa trạng thái sự cố cũ vẫn được |
| Ảnh tài sản, ảnh trong phiếu/video, minh chứng và thumbnail/original | Luật truy cập cũ giữ nguyên; không xoá đối tượng hoặc lịch sử |
| Kết quả khảo sát, quan sát, frame và độ phủ của run cũ | Giữ GIS snapshot bất biến; không tính lại theo hiện trạng |
| Lux thủ công và đánh giá/baseline/lịch sử độ sáng đã có | Là dữ liệu đo/nghiên cứu, không xoá hoặc đổi nguồn |
| Lịch sử bảo dưỡng / sửa chữa | `PoleMaintenanceReader`, `AssetMaintenanceService` và nguồn sửa chữa đọc như trước |
| Thống kê báo cáo công dân và kết quả xử lý | Đếm các sự kiện lịch sử; không mất báo cáo khi cột rời hiện trạng |
| Lịch sử điện/diagnostics theo ID cột | Giữ khả năng tra cứu theo ID; không gắn thêm điều khiển vào cột |
| Sửa hồ sơ cột, ghi chú, tọa độ, liên kết mạch/tuyến | Không tạo quan sát/sự cố mới; hồ sơ đã ngừng được sửa dù mã đã được dùng lại |
| QR cũ trong DB, audit và báo cáo công dân đã quyết định | Giữ truy vết, nhưng mã không còn mở trang công dân hoặc nhận báo cáo mới |

## Đường ghi theo mẻ và job

- Công bố sweep: vẫn chấp nhận quyết định, audit `skipped_pole_ids` + `reason=pole_retired`; bỏ history/baseline/status/fault mới của cột đó.
  Cột đã ngừng ngắt chuỗi outage, không nối hai cụm qua vị trí đó.
- Kết thúc xử lý sweep: khoá lại các cột trước khi ghi quan sát, bỏ cột đã ngừng và log lý do. GIS snapshot đã chụp vẫn giữ nguyên.
- Xác nhận ảnh, công bố nhãn GPS, nghiệm thu sửa chữa: outcome `pole_retired`; giữ ảnh/báo cáo/phiếu cũ.
- Copy ảnh minh chứng sang gallery: bỏ ứng viên đã ngừng, log `pole_retired`; kiểm lại dưới khoá sau khi đọc/ghi object. Ảnh gốc của phiếu vẫn còn.
- Sync push: một thao tác vấp trigger thành `rejected[].error.code=POLE_RETIRED`, `details.reason=pole_retired`; reset transaction/tracker trước thao tác kế.
- Import: khoá các cột được tham chiếu trước khi lập kế hoạch/ghi; cột đã ngừng không được resolve làm đích mới. Dòng thiếu cột thay thế báo lỗi
  `missing or pole_retired`. Tập hợp lệ của CSV tiếp tục; workbook giữ nguyên quy tắc nguyên khối của nó. Mã cột cũ → INSERT cột mới.

## Migration và rollback

`20261218131541_AddPoleRetirement`: thêm `pole.retired_at` (nullable) và `fixture.code_released` (mặc định false); thay hai index `ux_pole_commune_external_ref` và
`ix_fixture_commune_id_lamp_code` bằng partial index chỉ giữ mã của cột đang dùng và bộ đèn chưa được trả mã; thêm trigger.
Không thêm bảng, không đổi enum, không sửa file JSON OpenAPI sinh. Excel không thêm cột.

Đọc Up/Down trước khi apply. Down gỡ trigger/cột và dựng lại hai index cũ. Sau khi đã dùng lại mã, phải giải quyết trùng mã
trước rollback schema; không tự xoá lịch sử để rollback. Rollback ứng dụng giữ schema mới tương thích với phiên bản cũ,
nhưng không khôi phục quy tắc unique cũ. Không có migration nào được apply lên server trong ticket này.
