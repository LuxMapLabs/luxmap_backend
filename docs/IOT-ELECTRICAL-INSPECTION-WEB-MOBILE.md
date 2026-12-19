# Kiểm tra lỗi điện IoT: hướng dẫn web và mobile

Trạng thái: BE đã triển khai theo yêu cầu chủ tính năng, chờ review tích hợp. Không sửa code web/mobile trong đợt này, chưa merge. Các URL dưới đây dùng tiền tố `https://luxmap.com.vn/api/v1` khi gọi trên VPS.

## Luồng nghiệp vụ

1. IoT tạo Fault lỗi điện: current_drop, current_when_off, voltage_loss hoặc voltage_deviation.
2. Manager đúng xã tạo phiếu inspection bằng POST /work-orders, giao cho field_engineer.
3. Kỹ sư được giao POST /work-orders/{id}/start rồi kiểm tra, tải ảnh qua API evidence hiện có.
4. POST /work-orders/{id}/complete báo kết quả từng Fault. Một phiếu có thể có cả lỗi mạch thật và IoT đo sai.
5. Lỗi mạch: báo cáo đến Manager qua thông báo trong app. Manager verify phiếu; lỗi phát hiện được xác nhận và có thể tạo repair qua follow-up hiện có.
6. IoT đo sai: kỹ sư chọn fault_present + iot_measurement_fault. Báo cáo đến Manager và Admin trong app, email xếp gửi ngay khi complete qua outbox hiện có, không chờ Manager verify. Admin có thể ghi kết quả kiểm tra riêng; không đổi loại Fault gốc.
7. Khi Manager verify: fault_present + circuit_fault chuyển Fault detected → confirmed; fault_present + iot_measurement_fault và fault_absent chuyển Fault detected → rejected. Fault đã ở trạng thái khác giữ quy tắc hiện có. Inconclusive không tự đổi trạng thái.
8. Follow-up repair chỉ mang lỗi mạch thực tế; loại mọi Fault có báo cáo iot_measurement_fault còn hiệu lực, kể cả khi outcome là fault_present và kể cả Admin đã hoàn thành báo cáo. Nếu yêu cầu chỉ định lại mã lỗi đo sai, BE từ chối; nếu không còn lỗi phù hợp thì trả 409 NOTHING_TO_FOLLOW_UP. Báo cáo superseded không ảnh hưởng kết luận mới. Báo cáo lịch sử fault_absent + iot_measurement_fault cũng bị loại khỏi repair.

Không tự suy IoT đo sai từ việc không tìm thấy lỗi. Chưa đủ căn cứ thì lưu nháp cục bộ hoặc dùng kết luận inconclusive hiện có, chưa gửi báo cáo IoT đo sai. Với inconclusive, Fault tiếp tục chờ kết luận, không có diagnosis.

## API kỹ sư hoàn thành phiếu

POST /work-orders/{workOrderId}/complete, Bearer token của kỹ sư được giao. Phiếu phải đang in_progress, mỗi Fault trong phiếu đúng một dòng fault_outcomes.

```json
{
  "report_note": "Đã đo đối chiếu tại tủ điện và kiểm tra đường dây.",
  "fault_outcomes": [
    {
      "fault_id": "FAULT-0034",
      "outcome": "fault_present",
      "diagnosis": "circuit_fault",
      "diagnosis_note": "Dây dẫn bị đứt, cần giao phiếu sửa chữa."
    },
    {
      "fault_id": "FAULT-0035",
      "outcome": "fault_present",
      "diagnosis": "iot_measurement_fault",
      "diagnosis_note": "Đồng hồ đối chiếu đo bình thường nhưng INA226 báo dòng thấp."
    }
  ]
}
```

| Trường | Quy tắc |
|---|---|
| outcome | fault_present, fault_absent hoặc inconclusive như API hiện có |
| diagnosis | Với fault_present của bốn mã điện IoT: bắt buộc circuit_fault hoặc iot_measurement_fault. Với fault_absent/inconclusive hoặc lỗi ngoài bốn mã: không gửi trường này, kể cả null |
| diagnosis_note | Với fault_present của bốn mã điện IoT: bắt buộc, trim, 1–2000 ký tự. Các trường hợp khác phải bỏ hẳn trường, kể cả null |
| performed_at | Tùy chọn, thời gian thực tế hoàn thành khi gửi muộn/offline, giữ quy tắc hiện có |

Không gửi diagnosis và diagnosis_note với fault_absent, inconclusive hoặc lỗi ngoài bốn mã điện IoT; nếu gửi kèm, kể cả null, BE trả 400 VALIDATION_FAILED. fault_absent nghĩa là không có sự cố, không tạo inspection_report, không gửi thông báo/email Admin; thông báo hoàn thành phiếu cho Manager vẫn theo cơ chế hiện có. Ví dụ một dòng không có sự cố: `{"fault_id":"FAULT-0036","outcome":"fault_absent"}`.

Mobile phải cập nhật cả POST complete và payload work_order_complete trong sync/push theo cùng rule. Báo cáo cũ đã lưu với fault_absent + iot_measurement_fault vẫn đọc được và Admin vẫn hoàn thành được nếu chưa superseded. BE không sửa outcome/diagnosis lịch sử; request mới theo cặp cũ bị trả 400.

GET /work-orders/{id} và phản hồi complete trả thêm inspection_reports[]. Mỗi báo cáo là một kết luận theo Fault và phiên bản. Ảnh dùng GET /work-orders/{id}/evidence; evidence_url trả chính URL này, không phải ảnh gắn riêng với phiên bản báo cáo. Web/mobile đọc ảnh theo Fault trong phiếu khi cần đối chiếu. Đợt này không thêm API upload mới.

## Danh sách và chi tiết báo cáo

GET /iot/inspection-reports?page=1&page_size=20&diagnosis=iot_measurement_fault

Bộ lọc tùy chọn: work_order_id, fault_id, diagnosis, from, to. from/to là ISO UTC, lọc reported_at bao gồm hai đầu; mới nhất trước. page_size tối đa 200. Phản hồi chuẩn page/page_size/total/items.

GET /iot/inspection-reports/{reportId}

```json
{
  "report_id": "04e01d57-50d1-43fa-82a5-7d932ba8d543",
  "work_order_id": "WO-0001",
  "fault_id": "FAULT-0035",
  "revision": 1,
  "commune_id": "COM-070",
  "diagnosis": "iot_measurement_fault",
  "diagnosis_note": "Đã đối chiếu, IoT đo sai.",
  "status": "reported",
  "reported_by": "USR-2091",
  "reported_at": "2026-12-18T08:00:00Z",
  "server_id": "iot-server-01",
  "node_id": "NODE-004",
  "feeder_id": "FDR-009",
  "cabinet_id": "CAB-011",
  "anomaly_code": "current_drop",
  "superseded_at": null,
  "completed_at": null,
  "completed_by": null,
  "completion_note": null,
  "evidence_url": "/api/v1/work-orders/WO-0001/evidence"
}
```

server/node/feeder/cabinet là snapshot lúc kỹ sư gửi báo cáo. Server chỉ tra từ đăng ký node hiện có; nếu không còn đăng ký thì server_id null, không bịa lại server từ lịch sử không xác định được. Node/feeder/cabinet lấy từ Fault gốc, có thể null. Sửa/xóa cấu hình IoT sau đó không làm mất báo cáo.

| status | Ý nghĩa |
|---|---|
| reported | Đã gửi báo cáo, chờ xử lý tương ứng |
| completed | Admin đã hoàn thành kiểm tra IoT đo sai |
| superseded | Phiếu bị trả lại/hủy; không dùng kết luận này để xử lý tiếp |

Báo cáo circuit_fault vẫn reported: kết quả sửa chữa/duyệt nằm ở phiếu hiện có, không dùng API Admin để giải quyết lỗi mạch.

GET /faults/{id} (và từng item danh sách nếu có báo cáo truy cập được) bổ sung inspection_reports gồm report_id, work_order_id, diagnosis, status, reported_at. Trường này vắng khi không có báo cáo truy cập được. Không dùng admin_report của Fault phần cứng để hiển thị kết quả này: đây là báo cáo kiểm tra liên kết với lỗi điện, không đổi fault_type hoặc anomalies.type.

## Phân quyền và thông báo

- Manager: báo cáo trong xã quản lý.
- Field Engineer: chỉ báo cáo của phiếu hiện được giao và trong xã của mình.
- Admin: xem toàn bộ theo phạm vi hệ thống.
- Superior không có quyền đọc báo cáo qua API mới.

Thông báo dùng type=fault_reported, entity_type=work_order, entity_id là mã phiếu. Khi bấm, tải GET /iot/inspection-reports?work_order_id={entity_id}; Admin có thể thêm diagnosis=iot_measurement_fault. Không phân tích chuỗi body để lấy ID. Manager vẫn nhận thông báo hoàn thành phiếu hiện có, ngoài thông báo kết luận theo từng Fault.

Email Admin dùng AccountMailTemplate và link /admin/iot-bridge?inspection_report={reportId}; web cần hỗ trợ tham số này và gọi API chi tiết báo cáo. Kết quả nằm trong dữ liệu trả về, không tự suy trạng thái từ email. Đợt BE này chưa triển khai giao diện.

## Admin hoàn thành

POST /iot/inspection-reports/{reportId}/complete với Bearer Admin:

```json
{ "note": "Đã hiệu chuẩn/thay INA226 và đo đối chiếu lại." }
```

note trim, bắt buộc 1–2000 ký tự. Trả 200 cùng schema chi tiết, status=completed, completed_at/by/note có giá trị. Manager và kỹ sư nhận thông báo. Không sửa trạng thái hoặc loại Fault điện gốc, không tự verify phiếu. Chỉ nhận báo cáo iot_measurement_fault còn hiệu lực. Gọi lại báo cáo đã hoàn thành trả kết quả đầu, không gửi thông báo trùng.

## Chống trùng, trả lại và offline

Hoàn thành phiếu giữ khóa hàng work_order; báo cáo, link kết luận, outbox email, thông báo và một audit hoàn thành lưu trong cùng giao dịch. Hai complete đồng thời chỉ một lần chuyển trạng thái/tạo báo cáo; request sau nhận lỗi chuyển trạng thái hiện có. Đọc lại phiếu trước khi thử gửi lại, không tự tạo phiếu mới.

Sync push hiện có dùng chung service complete và UUID receipt: fault_outcomes chứa hai trường mới, gửi lại cùng client_op_id trả receipt cũ. Bản nháp vẫn lưu ở mobile. Không có API draft mới trong đợt này.

Manager return/cancel đánh dấu báo cáo trước đó superseded; nội dung kết luận không bị ghi đè. Return rồi complete tạo revision tiếp theo và gửi báo cáo mới như một lần sửa kết luận có audit. Admin không thể hoàn thành báo cáo đã superseded. Báo cáo đã completed rồi bị return vẫn giữ completed_at cũ và hiển thị superseded; không xóa lịch sử.

Email có outbox bền vững, khóa theo report+Admin, tối đa ba lần thử với Message-ID cố định. Retry không tạo thêm thông báo. Các thư chưa gửi của báo cáo superseded được bỏ qua; thư đã gửi/đang gửi SMTP không thể thu hồi. SMTP đã nhận nhưng đứt xác nhận có thể gây lặp ngoài hệ thống.

## Lỗi và phát hành

400 VALIDATION_FAILED: thiếu/sai diagnosis khi fault_present, gửi kèm diagnosis/diagnosis_note ở trường hợp không được phép (kể cả null), thiếu ghi chú, thiếu/trùng Fault, bộ lọc/thời gian không hợp lệ. 403: sai vai trò. 404: báo cáo/phiếu không tồn tại hoặc ngoài phạm vi/phân công. 409 IOT_INSPECTION_REPORT_NOT_ALLOWED: báo cáo đã superseded hoặc không thuộc IoT đo sai. 409 FAULT_ADMIN_NO_RECIPIENT: không có Admin hoạt động; rollback hoàn thành phiếu để tránh mất báo cáo.

Lần cài tính năng báo cáo đầu tiên cần migration AddIotInspectionReports. Đợt đổi rule outcome này không thêm migration, không viết lại báo cáo cũ. Đồng bộ OpenAPI và nâng cấp payload mobile. Chưa merge và không sửa giao diện. Cần kiểm tra tích hợp hai kết luận cùng phiếu, double-tap/offline retry, Admin hoàn thành, trả lại/sửa kết luận và phân quyền xã/người được giao.
