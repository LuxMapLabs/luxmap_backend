# Giờ sử dụng và tuổi thọ bóng đèn

Ngày 30/11/2026. Chỉ thay đổi backend; không sửa FE hay firmware.

## Dữ liệu lưu ở đâu?

Mỗi lần lắp bóng là một `Fixture`. Thêm `rated_lifetime_hours` (tuổi thọ danh định, giờ),
`total_on_seconds` (bộ đếm nội bộ), `runtime_tracked_from` và `runtime_updated_at`.
Tuổi thọ lấy từ thông số nhà sản xuất, độc lập với ngày hết bảo hành.
Không suy số giờ trước khi bắt đầu theo dõi từ ngày lắp bóng.

GET chi tiết trụ có các trường sau trong `pole.active_fixture` / `pole.active_fixtures[]`
ở `/api/v1/assets/poles/{poleId}`, hoặc `fixture` / `fixtures[]` ở `/api/v1/map/poles/{poleId}`:

```json
{
  "fixture_id": "FIX-0001",
  "rated_lifetime_hours": 50000,
  "total_on_hours": 1250.5,
  "remaining_lifetime_hours": 48749.5,
  "runtime_tracked_from": "2026-11-30T01:00:00Z",
  "runtime_updated_at": "2026-11-30T02:00:00Z"
}
```

Đây là phần trích của DTO bóng, không phải toàn bộ JSON trụ. Giờ còn lại = tuổi thọ danh định − giờ đã bật.
Giữ số âm nếu đã vượt tuổi thọ. Thiếu tuổi thọ hoặc chưa theo dõi thì giờ còn lại `null`.
Bóng chưa được theo dõi có `total_on_hours: null`; bắt đầu theo dõi có bộ đếm 0.
Các trường này không xuất thêm lên GeoJSON danh sách điểm bản đồ.

## Nhập tuổi thọ

Giữ nguyên quyền `ManageAssets` và phạm vi xã của API bóng hiện có.

`POST /api/v1/assets/fixtures`:

```json
{
  "pole_id": "POLE-0279",
  "fixture_type": "led_road_lamp",
  "power_source": "grid",
  "lamp_watt": 100,
  "lamp_count": 1,
  "install_date": "2026-11-30",
  "data_source": "calibration_rig",
  "rated_lifetime_hours": 50000
}
```

`PUT /api/v1/assets/fixtures/{fixtureId}`:

```json
{
  "fixture_type": "led_road_lamp",
  "power_source": "grid",
  "lamp_watt": 100,
  "lamp_count": 1,
  "install_date": "2026-11-30",
  "rated_lifetime_hours": 50000
}
```

`rated_lifetime_hours` tùy chọn, lớn hơn 0, tối đa 10.000.000 giờ. POST bỏ trống = chưa biết;
PUT bỏ trường = giữ giá trị cũ; PUT gửi `null` = xóa tuổi thọ. Không cho nhập bộ đếm qua request.
Việc thay bóng thật vẫn là ngừng dùng bóng cũ rồi tạo Fixture mới, không sửa bóng cũ để thay thế lịch sử.
File import chưa có cột tuổi thọ; có thể bổ sung sau qua PUT.

## Cách cộng từ IoT

Job `fixture_runtime` chạy mỗi 30 giây, độc lập với việc mở màn hình và gửi lệnh.
Nó đọc lịch sử telemetry của feeder từ Bridge, gồm cả các khoảng gán nguồn trước đây.
Checkpoint theo `received_at` chỉ phục vụ đọc mẫu mới/gửi bù; tính giờ luôn theo `measured_at`.
Timestamp không ghi múi giờ từ DS3231 được hiểu là giờ Việt Nam (+07:00), lưu UTC.

Thuật toán `fixture-runtime-sequence-v1-gap30`:

1. Gắn thời gian theo dõi Fixture → feeder khi job thấy bóng còn dùng và feeder có nguồn IoT.
2. Dùng `lamp_command` ON/OFF do telemetry báo; không cộng theo POST lệnh, trạng thái pending hay lịch AUTO dự kiến.
3. Hai mẫu phải cùng node/server/device/session và khoảng gán nguồn, sequence liền nhau, thời gian tăng,
   cách nhau tối đa 30 giây. Mẫu đầu không cộng giờ. Nếu mẫu trước ON thì cộng khoảng tới mẫu sau;
   mẫu trước OFF không cộng. ON → OFF chốt khoảng ON tại thời điểm mẫu OFF.
4. Ví dụ ON lúc 18:00:00, ON lúc 18:00:05, OFF lúc 18:00:10 → cộng 10 giây.
5. Mất sequence, gián đoạn >30 giây, đổi session/nguồn hay đồng hồ chạy ngược → không nối qua khoảng đó.
   Không tự cộng tới hiện tại khi node mất mạng.
6. Mẫu gửi bù được lưu theo nhận dạng node/server/device/session/sequence. Gửi trùng không cộng lại;
   gửi bù phần thiếu sẽ tính lại theo giờ đo. Bản ghi cùng nhận dạng nhưng nội dung khác bị từ chối và ghi log.
7. Cắt khoảng theo thời gian Fixture thuộc feeder và ngày lắp/ngừng dùng; hợp nhất các khoảng chồng nhau trước khi cộng.
   Một Fixture có nhiều bóng giống nhau (`lamp_count`) vẫn có một thời gian sử dụng, không nhân số bóng.

Việc đổi feeder/thay bóng được phát hiện theo chu kỳ job. Khoảng chưa biết giữa hai lần kiểm tra liên kết
không được gán cho bóng cũ hoặc bóng mới. Ngày lắp/ngừng dùng chỉ có ngày: ngày lắp bắt đầu 00:00,
ngày ngừng dùng kết thúc trước 00:00 ngày kế tiếp, theo giờ Việt Nam. Khoảng gán Fixture vẫn chốt ở lần job
cuối thấy bóng còn hoạt động; không suy ra giờ thay bóng chính xác và không xóa số giờ đã quan sát trong ngày ngừng dùng.
Không hồi tố số giờ trước `runtime_tracked_from`.

Đây là **thời gian feeder được node báo cấp điện**, không chứng minh từng bóng đã phát sáng hoặc không hỏng.
AUTO toàn thời gian và theo lịch đều dùng trạng thái ON/OFF thực tế được báo về.

## Lưu trữ và triển khai

Migration `20261130072321_AddFixtureRuntimeAccounting` thêm các cột Fixture và 3 bảng:
`fixture_runtime_binding`, `fixture_runtime_sample`, `fixture_runtime_cursor`.
Mỗi bảng có scope và khóa ngoại theo xã. Bằng chứng không có FK tới node/server đang hoạt động,
nên xóa/gỡ node không xóa số giờ đã ghi nhận. Khóa chống trùng, transaction và advisory lock tránh chạy job chồng cộng hai lần.
Backup database chính phải bao gồm các bảng này; script copy dev đã có chúng.

Triển khai BE kèm migration theo quy trình hiện có; Bridge cần truy cập được và phải còn lịch sử gửi bù.
Không cần nạp firmware mới. Nếu Bridge lỗi, giữ bộ đếm cũ và thử lại lần sau, không đoán thời gian.
Bản này lưu bằng chứng từng mẫu và tính lại lịch sử của Fixture khi có mẫu mới để xử lý backfill chính xác.
Với triển khai nhiều năm/nhiều feeder cần bổ sung tổng hợp khoảng và lưu trữ phân vùng; chưa có cơ chế tự xóa bằng chứng.
