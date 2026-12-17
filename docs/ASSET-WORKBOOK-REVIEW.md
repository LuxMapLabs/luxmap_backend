# Nhập tài sản chiếu sáng bằng Excel

## Phạm vi và quyền

Luồng nằm ở **Quản lý tài sản → Nhập tài sản từ Excel**. Cả hai API yêu cầu quyền `ManageAssets` và dùng Bearer token của người thao tác. Backend kiểm tra quyền trên xã/phường được chọn. Định dạng tệp là `.xlsx`, tối đa 10 MB, với tiêu đề ở dòng 1.

| Thao tác | Endpoint |
| --- | --- |
| Tải mẫu Excel tiếng Việt | `GET /templates/assets-workbook.xlsx` trên web |
| Xuất Excel của một xã | `GET /api/v1/assets/export/workbook?commune_id=COM-070` |
| Xem trước và tìm xung đột | `POST /api/v1/assets/import/workbook/preview` |
| Xác nhận và ghi dữ liệu | `POST /api/v1/assets/import/workbook/commit` |

Workbook này dùng cho Tuyến đường, Tủ điện, Mạch điện, Cột điện và Bóng đèn. Admin tiếp tục import IoT node qua luồng riêng. Các tích hợp dùng mẫu cũ tiếp tục gọi `POST /api/v1/assets/import/workbook`.

## Xuất dữ liệu và đưa file vào preview

Gọi `GET /api/v1/assets/export/workbook?commune_id=COM-070` với Bearer token có quyền `ReadNetwork` và phạm vi của xã. API giữ tên tệp trả về `assets-YYYY-MM-DD.xlsx`. Chọn một xã khi cần nhập lại. API vẫn hỗ trợ lọc nhiều xã bằng cách lặp `commune_id`, còn preview xử lý từng xã một.

File xuất dùng mẫu tiếng Việt có **Mã đèn thực tế** và **Model đèn**. Dữ liệu được điền từ dòng 2 của năm sheet tài sản. Tiêu đề, thứ tự cột, chiều rộng, dropdown, vùng đặt tên và các sheet **Cách điền**, **Danh mục** đến từ mẫu. File xuất bỏ các hộp văn bản trống màu trắng che bảng trên năm sheet tài sản và giữ ghi chú ô. Mã như `0007` được ghi dạng văn bản. Các ngày và số được ghi đúng kiểu Excel. Có thể thêm sheet **Không xuất** để liệt kê tài sản bị loại, ví dụ bộ đèn chưa có mã đèn thực tế.

Đưa file đã xuất vào `POST /api/v1/assets/import/workbook/preview` và chọn cùng xã, cùng nguồn dữ liệu với các tài sản trong file. Dòng hợp lệ giữ nguyên sẽ báo `UNCHANGED`. Các trường chưa có cột trong mẫu, chẳng hạn hạn bảo hành tủ, không xuất hiện trong file này và được giữ nguyên khi cập nhật tài sản hiện có. Preview vẫn áp dụng các quy tắc dữ liệu hiện hành, gồm kiểm tra ranh xã. Với dữ liệu nhiều nguồn, hãy kiểm tra kết quả xem trước trước khi xác nhận vì mỗi lần import chỉ chọn một nguồn.

Bản mẫu BE được nhúng từ `src/LuxMap.Modules.Assets/Export/Templates/assets-workbook.review.xlsx`. Đây là bản mẫu import tiếng Việt có Model đèn. Khi cập nhật định dạng, giữ bản mẫu BE và bản tải trên web đồng bộ.

## 1. Chọn xã/phường và tải tệp

- Hiển thị xã/phường trong phạm vi tài khoản. Nếu chỉ có một xã, có thể chọn sẵn. API cho phép bỏ `commune_id` khi tài khoản có phạm vi đúng một xã. Tài khoản quản trị toàn hệ thống hoặc có nhiều xã phải chỉ định xã đích.
- Nút **Tải mẫu Excel** tải tệp từ web. Cho chọn hoặc kéo thả tệp, hiển thị tên tệp và chặn tệp rỗng, sai đuôi hoặc vượt giới hạn.
- Khi đổi tệp, đổi xã hoặc chạy xem trước lại, xóa kết quả xem trước và các lựa chọn trước đó. Bỏ qua phản hồi đến muộn thuộc lần xem trước cũ.
- Web hiện gửi `data_source=field` cho import tài sản thực địa.

```http
POST /api/v1/assets/import/workbook/preview
Authorization: Bearer <access_token>
Content-Type: multipart/form-data; boundary=<boundary do client tạo>
```

| Trường form | Kiểu | Giá trị mẫu |
| --- | --- | --- |
| `file` | File | `tai-san.xlsx` |
| `commune_id` | Text | `COM-070` |
| `data_source` | Text | `field` |

Trong Postman chọn **Body → form-data** và đặt riêng `file` thành kiểu **File**. Trong web dùng `FormData` và để thư viện HTTP tạo boundary.

### Mã đèn và model

- Sheet **Bóng đèn** bắt buộc có **Mã đèn thực tế**. Backend cũng nhận tiêu đề **Mã đèn**. Chỉ dùng một trong hai tiêu đề trong cùng sheet.
- Mã đèn là `lamp_code` và duy nhất trong xã/phường. Nhập mã dạng văn bản để giữ số 0 đầu, ví dụ `0007`. `fixture_id` là mã nội bộ do hệ thống cấp.
- **Model đèn** là `lamp_model`, có thể để trống hoặc lặp lại giữa các bộ đèn. Bộ đèn mới mặc định `led_road_lamp` khi ô loại đèn để trống. Ô tùy chọn bỏ trống giữ thông tin có sẵn khi cập nhật.

## 2. Hiển thị kết quả xem trước

Preview trả HTTP `200` khi xử lý được workbook, kể cả khi workbook có lỗi dòng. Dùng `status` trong body để chọn bước tiếp theo.

| `status` | Cách hiển thị |
| --- | --- |
| `ready` | Hiện thống kê và cho phép sang bước xác nhận với `decisions: []`. |
| `awaiting_decisions` | Hiện thống kê và mở bước **Xử lý xung đột**. |
| `invalid` | Hiện lỗi theo sheet, dòng và trường. `import_session_id` là `null`. Cho sửa tệp rồi xem trước lại. |

Ví dụ một tủ đã có trong hệ thống và tên trong Excel thay đổi.

```json
{
  "import_session_id": "c1571a12-ebab-4213-841d-dca3c87f9731",
  "status": "awaiting_decisions",
  "summary": {
    "total": 1, "new": 0, "unchanged": 0, "modified": 1, "conflicts": 1, "errors": 0
  },
  "items": [
    {
      "sheet": "Tủ điện", "row": 2, "asset_type": "cabinet",
      "asset_code": "TU-A", "status": "MODIFIED", "conflict_id": "cabinet-2"
    }
  ],
  "conflicts": [
    {
      "conflict_id": "cabinet-2",
      "conflict_type": "ATTRIBUTE_CONFLICT",
      "asset_type": "cabinet",
      "asset_code": "TU-A",
      "existing_data": { "id": "CAB-011", "cabinet_name": "Tủ cũ" },
      "incoming_data": { "external_ref": "TU-A", "cabinet_name": "Tủ mới" },
      "changed_fields": [
        { "field": "cabinet_name", "existing": "Tủ cũ", "incoming": "Tủ mới" }
      ],
      "related_assets": [],
      "available_actions": ["KEEP_EXISTING", "USE_IMPORTED"],
      "recommended_action": "KEEP_EXISTING",
      "dependencies": []
    }
  ],
  "errors": []
}
```

- `summary.total` là số dòng tài sản. `new` gồm `NEW` và `NEW_CHILD`. `modified` gồm `MODIFIED` và `RELATION_CHANGED`. `conflicts` và `errors` đếm riêng các quyết định và lỗi được trả về.
- Trong danh sách dòng, dùng `sheet` và `row` để chỉ chính xác vị trí trong Excel. `asset_code` là mã nghiệp vụ. `asset_type` có các giá trị `segment`, `cabinet`, `feeder`, `pole`, `fixture`. Dùng `conflict_id` để nối dòng với thẻ xử lý. FE nhận ID nguyên văn từ API.
- Trong bảng so sánh, ưu tiên `changed_fields` để hiển thị **Hiện tại / Từ Excel**. Nếu danh sách rỗng, có thể hiển thị thông tin từ `existing_data` và `incoming_data`. Giá trị trong các cấu trúc này là chuỗi hoặc `null`, kể cả khi trường Excel là số. Hiển thị `null` thành dấu gạch ngang.
- Trong `errors[]`, hiển thị `sheet`, `row`, `asset_code`, `field` và `message` khi có. Dòng `1` là tiêu đề. Dòng `0` là lỗi toàn tệp. Mã `code` tùy chọn, hiện có `DUPLICATE_CODE` và `MISSING_PARENT`. Một dòng có thể có nhiều lỗi.
- Gợi ý nhãn cho FE theo thứ tự là `NEW` → **Mới**, `NEW_CHILD` → **Tài sản con mới**, `UNCHANGED` → **Giữ nguyên**, `MODIFIED` → **Có thay đổi**, `RELATION_CHANGED` → **Đổi liên kết**, `INVALID` → **Có lỗi**.

### Kiểm tra hình tuyến theo ranh xã/phường

Nếu Excel có `geom_wkt` cho một tuyến, toàn bộ đường `LineString` phải nằm trong ranh xã/phường được chọn. Đoạn nằm ngay trên biên được chấp nhận. Tuyến có hai đầu bên trong nhưng đi ra ngoài ở giữa vẫn báo lỗi. Ô hình tuyến để trống tiếp tục được hỗ trợ.

Nếu tuyến ở ngoài ranh hoặc xã chưa có ranh, preview trả `status: "invalid"` và lỗi tại sheet **Tuyến đường**, trường `geom_wkt`. FE hiển thị lỗi theo dòng. Commit kiểm lại hình tuyến của các dòng được lưu theo ranh hiện tại. Nếu ranh thay đổi và tuyến không còn hợp lệ, API trả `400 VALIDATION_FAILED` với `details.field: "geom_wkt"` và phiên chưa ghi tài sản nào.

## 3. Xử lý xung đột

Lưu lựa chọn theo từng `conflict_id`. Chỉ hiển thị các hành động có trong `available_actions` của xung đột đó. Có thể hiển thị `recommended_action` là gợi ý và vẫn đợi người dùng chọn. Nút **Xác nhận nhập** bật khi phiên hợp lệ và mọi xung đột đang áp dụng đã có lựa chọn.

| `conflict_type` | Cách xử lý FE |
| --- | --- |
| `ATTRIBUTE_CONFLICT` | Hiện giá trị cũ và mới. `KEEP_EXISTING` giữ hiện trạng. `USE_IMPORTED` áp dụng các giá trị từ tệp cho dòng đó. |
| `RELATION_CONFLICT` | Hiện mã tài sản liên kết cũ và mới, ví dụ cột đổi từ mạch A sang mạch B. Dùng `KEEP_EXISTING` hoặc `USE_IMPORTED` theo cùng quy tắc. |
| `NEW_SEGMENT_CONFIRMATION`, `NEW_CABINET_CONFIRMATION`, `NEW_CIRCUIT_CONFIRMATION`, `NEW_POLE_CONFIRMATION` | Mỗi tuyến, tủ, mạch và cột mới có một lựa chọn riêng. `MERGE_BRANCH` thêm đúng dòng đó. `SKIP_BRANCH` bỏ dòng đó. Dùng `related_assets` để hiển thị các liên kết có thể bị ảnh hưởng. |
| `LAMP_OCCUPANCY_CONFLICT` | Hiện bộ đèn đang lắp và bộ đèn trong Excel. `KEEP_EXISTING` giữ bộ đang lắp. `REPLACE_LAMP` lưu ngày tháo cho bộ cũ và thêm bộ mới, giữ lịch sử bộ cũ. `ASSIGN_CODE_TO_EXISTING` gán mã và model nếu có cho bộ đang lắp chưa có mã, giữ thông tin lắp đặt của bộ đó. Danh sách hành động phụ thuộc tình huống thực tế. |

`dependencies` là mảng rỗng đối với tuyến, tủ, mạch và cột. FE giữ và yêu cầu một quyết định cho từng xung đột của bốn loại này, kể cả khi tài sản được tham chiếu đã bị bỏ qua. Nếu dòng đèn cần quyết định và tham chiếu một cột mới, `dependencies` chứa ID xác nhận của cột đó. Chọn bỏ cột thì FE có thể ẩn và bỏ quyết định của đèn khỏi request.

| Bỏ qua | Dòng khác được chọn thêm |
| --- | --- |
| Tuyến | Cột vẫn được tạo với `segment_id: null`. Giữ mạch nếu mạch có sẵn hoặc được chọn thêm. |
| Tủ | Mạch vẫn được tạo với `cabinet_id: null`. |
| Mạch | Cột vẫn được tạo với `feeder_id: null`. Giữ tuyến nếu tuyến có sẵn hoặc được chọn thêm. |
| Cột mới | Các dòng đèn tham chiếu cột đó được ghi `SKIPPED` trong biên nhận. |

Với tài sản đã tồn tại, nếu file đề xuất chuyển sang cha mới nhưng người dùng bỏ qua cha đó, BE giữ liên kết hiện tại. Với dòng mới, FE có thể dùng `incoming_data`, các lựa chọn theo mã tài sản hoặc danh sách tài sản sau khi tải lại để cảnh báo liên kết còn thiếu. Mã cha có điền nhưng không tìm thấy ở cả file lẫn hệ thống vẫn báo `MISSING_PARENT`.

Bóng đèn cần một cột. Đèn hợp lệ được nhập nếu cột được thêm hoặc đã có trong hệ thống. Khi trên cột đã có bộ đèn đang lắp, FE xử lý `LAMP_OCCUPANCY_CONFLICT` như trên.

## 4. Xác nhận, nhận biên nhận và tải lại danh sách

```http
POST /api/v1/assets/import/workbook/commit
Authorization: Bearer <access_token>
Content-Type: application/json
```

```json
{
  "import_session_id": "c1571a12-ebab-4213-841d-dca3c87f9731",
  "decisions": [
    { "conflict_id": "cabinet-2", "action": "USE_IMPORTED" }
  ]
}
```

Payload chỉ gồm ID phiên và lựa chọn. Để bỏ tuyến mới, gửi quyết định `{"conflict_id": "segment-2", "action": "SKIP_BRANCH"}` với ID thật từ preview trong `decisions`. Có thể xác nhận trực tiếp bằng phiên hiện tại. Dùng cùng `import_session_id` khi thử lại sau mất mạng hoặc hết thời gian chờ HTTP. Khi phiên đã lưu thành công, API trả cùng biên nhận. Khóa nút **Xác nhận nhập** trong lúc gửi để tránh bấm lặp.

```json
{
  "import_session_id": "c1571a12-ebab-4213-841d-dca3c87f9731",
  "status": "committed",
  "summary": {
    "inserted": 0, "updated": 1, "unchanged": 0, "skipped": 0, "retired_fixtures": 0
  },
  "items": [
    {
      "sheet": "Tủ điện", "row": 2, "asset_code": "TU-A", "status": "UPDATED",
      "fixture_id": null, "retired_fixture_id": null
    }
  ]
}
```

- Hiện biên nhận theo `summary` và kết quả theo dòng `INSERTED`, `UPDATED`, `UNCHANGED`, `SKIPPED`. Với dòng thay đèn thành công, có thể hiện `fixture_id` của bộ vừa ghi và `retired_fixture_id` của bộ đã tháo.
- Chỉ báo **Đã lưu** sau khi commit trả `status: "committed"`. Tải lại danh sách tài sản khi `inserted + updated > 0`. Khi toàn bộ dòng được giữ hoặc bỏ qua, hiển thị biên nhận với số thay đổi bằng 0.

### Lỗi API và cách xử lý

| HTTP / mã | FE hiển thị và xử lý |
| --- | --- |
| `200` với `status: "invalid"` ở preview | Hiện lỗi kiểm tra trong `errors[]`. Cho người dùng chọn lại tệp hoặc xem trước sau khi sửa. |
| `400 VALIDATION_FAILED` | Hiện `error.message`. Với quyết định thiếu hoặc không hợp lệ, trở về lựa chọn. Với lỗi workbook, hướng dẫn sửa trường mà API báo. |
| `401` hoặc `403` | Dùng luồng xử lý đăng nhập/quyền truy cập chung của web. |
| `404 IMPORT_SESSION_NOT_FOUND` | Phiên không còn khả dụng cho người dùng đang đăng nhập. Chạy xem trước lại. |
| `409 IMPORT_PREVIEW_STALE` | Phiên chưa commit đã hết hạn một giờ, được tạo trước khi cập nhật quy tắc import, hoặc dữ liệu liên quan đã đổi. Xóa quyết định cũ và cho xem trước lại tệp hiện tại. |
| `413` hoặc `415` | Hiển thị thông báo dung lượng hoặc định dạng tệp tương ứng. |
| Lỗi mạng khi commit | Giữ lựa chọn và ID phiên để thử lại. |

Backend xác nhận và ghi các dòng đã chọn trong một giao dịch. Khi commit lỗi, FE có thể hiện lỗi mà không cần cập nhật danh sách theo dự đoán.

## Vị trí tích hợp trong repo web

| File | Phần phụ trách |
| --- | --- |
| `src/pages/assets/components/ImportAssetModal.tsx` | Chọn tệp, kết quả xem trước, lựa chọn và biên nhận. |
| `src/feature/assets/assetAPI.ts` | `previewWorkbook`, `commitWorkbook`, `getTemplateWorkbook`. |
| `src/feature/assets/assetSlice.ts` và `assetSaga.ts` | Dispatch xem trước, xác nhận và tải lại tài sản. |
| `src/types/assets/reviewedImport.ts` | Kiểu dữ liệu của hai API. |
| `public/templates/assets-workbook.xlsx` | Mẫu tải xuống có tiêu đề tiếng Việt. |

## Kiểm tra trước khi bàn giao FE

- Nhập workbook hợp lệ có mã đèn dạng văn bản `0007`. Chọn `MERGE_BRANCH` riêng cho mỗi tuyến, tủ, mạch và cột mới muốn lưu.
- Đổi tên một tủ đã có. Xem hai giá trị, thử giữ hiện trạng và thử nhập tên mới ở hai phiên riêng.
- Bỏ tuyến, tủ hoặc mạch rồi chọn thêm các dòng con. Kiểm tra chỉ liên kết đến tài sản bị bỏ được để trống.
- Bỏ cột mới và kiểm tra những dòng đèn gắn cột đó có kết quả `SKIPPED`.
- Thử tuyến cắt qua ngoài ranh dù hai đầu đều trong xã.
- Thay bộ đèn trên cột đã có đèn. Kiểm tra biên nhận có mã bộ đèn đã tháo và mã bộ đèn mới.
- Thử mã tài sản trùng hoặc thiếu tài sản cha. Kiểm tra chỉ dẫn đúng sheet và dòng, nút xác nhận bị khóa.
- Xem trước rồi thay đổi một tài sản liên quan trước khi commit. Kiểm tra FE xử lý `409` và cho xem trước lại.

- Xuất một xã đủ dữ liệu, dùng cùng xã và nguồn để preview. Kiểm tra các dòng hợp lệ báo UNCHANGED, sau đó sửa một ô và xác nhận preview chỉ báo thay đổi đúng dòng đó.


## Thuộc tính trụ bổ sung

Sheet Cột điện hỗ trợ 7 cột về sở hữu, chất liệu, chiều cao, tiết diện và tên tự nhập cho lựa chọn Khác. Xem [ASSET-POLE-PROPERTIES.md](ASSET-POLE-PROPERTIES.md) để biết mã JSON, đơn vị đo, quy tắc giữ dữ liệu và ví dụ. Preview/commit so sánh và lưu các trường này. File cũ thiếu cột vẫn dùng được.

### Kiểu ô số và tiết diện Khác

Hai cột Chiều cao trụ (m) và Kích thước ngang trụ (mm) phải dùng ô Number. Số dạng chữ (ví dụ "8.50") báo lỗi tại preview, không tạo conflict để người dùng chọn. Số 8.50 và 8.5 được xem như nhau. Với tiết diện Khác và có kích thước ngang, Hình dạng tiết diện khác phải có tên hình dạng và cách đo. Ghi chú dành cho vị trí/hiện trường. Preview xét cả dữ liệu đang lưu khi ô trống/thiếu cột; commit kiểm tra lại. File mẫu tải trên web được đồng bộ tại public/templates/assets-workbook.xlsx, giữ cùng nội dung với mẫu BE.


### Nhà sản xuất bóng đèn

Sheet **Bóng đèn** bổ sung cột **Nhà sản xuất** (JSON/khóa chuẩn `manufacturer`), độc lập với **Model đèn**. Không bắt buộc, tối đa 128 ký tự sau trim. Ví dụ: Rạng Đông, Philips.

- Preview nhận cả tiêu đề tiếng Việt `Nhà sản xuất` và khóa `manufacturer`, báo lỗi đúng dòng nếu vượt 128 ký tự; so sánh với DB và đưa thay đổi vào conflict của bóng đèn.
- Commit lưu manufacturer khi tạo mới, cập nhật hoặc gán mã cho bóng đang có. Trường tuân theo quyết định giữ/cập nhật/thay bóng trong phiên.
- File cũ thiếu cột hoặc ô trống/toàn khoảng trắng giữ nhà sản xuất hiện có; bóng mới chưa nhập nhận null. Để chủ động xóa dùng API sửa bóng đèn với `manufacturer: null`.
- GET `/api/v1/assets/export/workbook` xuất nhà sản xuất vào cột mới. File xuất nhập lại qua preview không tạo conflict nếu dữ liệu không đổi.
- Mẫu BE và `public/templates/assets-workbook.xlsx` trên web đồng bộ cùng file, giữ nguyên các sheet/ghi chú/dropdown cũ và không thêm Text Box trắng.
- Áp dụng trong luồng POST `/api/v1/assets/import/workbook/preview` → POST `/api/v1/assets/import/workbook/commit`. Không thêm API hoặc migration; entity Fixture và API CRUD đã có manufacturer.


### Chất liệu khác và hình dạng tiết diện khác

Sheet **Cột điện** có hai cột tùy chọn **Chất liệu khác** (`material_other`) và **Hình dạng tiết diện khác** (`cross_section_shape_other`), trim và tối đa 128 ký tự. Ví dụ: Composite, Lục giác.

Chỉ nhập nội dung khi cột lựa chọn tương ứng là **Khác** (hoặc mã `other`). Preview xét lựa chọn sau khi kết hợp dữ liệu đang lưu với file, báo lỗi đúng cột nếu không phù hợp. Commit kiểm tra lại. Ô trống/thiếu cột giữ tên đang có khi vẫn chọn Khác. Nếu đổi lựa chọn sang loại chuẩn, tên cũ tự xóa và xuất hiện trong changed_fields của preview. Các trụ mới chưa nhập tên nhận null.

Khác + kích thước có giá trị bắt buộc nhập tên hình dạng và cách đo ngay trong Hình dạng tiết diện khác, ví dụ Lục giác, đo giữa hai mặt đối diện. Kích thước null thì trường này không bắt buộc. Ghi chú vị trí được xử lý độc lập, không dùng để đáp ứng điều kiện cách đo. Export điền hai cột này và hỗ trợ xuất → preview lại. Mẫu BE và web cùng file, không thêm Text Box trắng. Không sửa code giao diện FE.


### Lỗi mô tả cách đo thuộc Hình dạng tiết diện khác

Preview trả lỗi `field=cross_section_shape_other` tại đúng dòng khi chọn Khác và có kích thước nhưng thiếu mô tả. Ô trống/thiếu cột giữ mô tả đang lưu; nếu dữ liệu cũ cũng thiếu thì yêu cầu bổ sung. Commit kiểm tra lại và từ chối lưu dòng vi phạm. Không tự sao chép Ghi chú vị trí vào mô tả hình dạng. Preview trước quy tắc này phải làm lại.

Giữ quy tắc Ghi chú cho trụ mới chưa GPS để kỹ sư tìm vị trí. Quy tắc này tách biệt với mô tả hình dạng và cách đo.
