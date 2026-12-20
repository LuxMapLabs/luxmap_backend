# Mẫu import kiểm kê tài sản (BE-12)

Một workbook Excel hoặc năm file CSV để nạp hồ sơ tài sản chiếu sáng. Cột lấy **trực tiếp từ schema thật** trong
PostgreSQL (`\d pole`, `\d fixture`, `\d road_segment`, `\d feeder`, `\d electrical_cabinet`), không suy từ entity class.

> **Endpoint import đã có (BE-12a).** Mỗi lần nạp MỘT loại file:
>
> ```
> POST /api/v1/assets/import/{segments|cabinets|feeders|poles|fixtures}
> multipart/form-data, field `file`, tối đa 10 MB
> ```
>
> Chỉ **Quản lý** được nạp (capability `ManageAssets`, Contract v1.7 §2 — tới v1.6 là Quản trị). Trả **200** kèm kết quả `{inserted, updated, unchanged, failed, total_errors,
> truncated, rows[], total_warnings, warnings[]}` — 200 kể cả khi có dòng hỏng, vì những dòng hợp lệ đã ghi thật.
>
> ⚠️ **Contract v1.1 vẫn không đặc tả endpoint này.** Cả đường dẫn lẫn hình dạng kết quả đều là
> drift đã đăng ký, cần chốt ở FW-00. Hình dạng response khi ĐỌC một tài sản thuộc **BE-12b**,
> đã hiện thực, trả dữ liệu kiểm kê và thông tin cập nhật gần nhất.

---

## Workbook nhiều sheet (WB-12…WB-20)

`POST /api/v1/assets/import/workbook`, multipart: `file` (.xlsx, tối đa 10 MB), **`data_source` bắt buộc**
(`field`, `public_imagery`, `calibration_rig`, `simulated`), `commune_id` tuỳ chọn, **`dry_run` tuỳ chọn (bool, mặc định `false`)**. Nguồn testbed không bao giờ chọn `field`.
Quản lý (`ManageAssets`) chọn xã và nguồn khi upload; vắng xã chỉ được dùng xã duy nhất trong phạm vi, ngoài phạm vi → 403.
Không đặt `commune_id` / `data_source` trong sheet, kể cả cột trống. Đây là bề mặt drift SELF-SIGNED, nền tạm tới FW kế tiếp.

Nạp **cả file một lần**, không tách sheet ra CSV. Sheet được nhận theo tên (trim + Unicode NFC, phân biệt hoa thường), không theo
vị trí. Mỗi loại đi qua planner CSV hiện có, theo thứ tự tuyến → tủ → mạch → cột → bộ đèn trong một transaction.
Sheet vắng bỏ qua; không có sheet tài sản → lỗi. Sheet khác như `Hướng dẫn` bỏ qua; `IoT` có dữ liệu → lỗi vì chưa hỗ trợ.

| Sheet | Header đúng thứ tự template (`*` bắt buộc có) |
|---|---|
| `Tuyến đường` | `external_ref`*, `segment_name`*, `road_class`*, `length_m`, `geom_wkt`, `action` |
| `Tủ điện` | `external_ref`*, `cabinet_name`*, `geom_wkt`*, `warranty_expiry`, `segment_external_ref`, `action` |
| `Mạch điện` | `external_ref`*, `feeder_name`*, `cabinet_external_ref`, `cabinet_source`, `action` — **không** `geom_wkt` (WB-21) |
| `Cột điện` | `external_ref`*, `segment_external_ref`, `feeder_external_ref`, `feeder_source`, `geom_wkt`, `near_sensitive_poi`, `note`, `initial_status`, `action` |
| `Bóng đèn` | `pole_external_ref`*, `fixture_type`*, `power_source`*, `lamp_watt`*, `install_date`*, `lamp_count`, `removed_date`, `warranty_expiry`, `note` |

Bốn sheet `Tuyến đường`, `Tủ điện`, `Mạch điện`, `Cột điện` thêm cột **`action` tuỳ chọn** ở cuối:
trống / `upsert` = thêm hoặc sửa; `delete` = xoá, trim và không phân biệt hoa thường. Giá trị khác → lỗi dòng.
Dòng xoá chỉ cần `external_ref`; sheet chỉ có dòng xoá chỉ cần header `external_ref`, `action`.
Không được vừa thêm/sửa vừa xoá cùng mã trong một sheet (lỗi ở dòng sau). `Bóng đèn` không có `action` và không có DELETE;
cột `action` có dữ liệu ở đó vẫn là lỗi header. Không tìm thấy mã xoá → lỗi dòng.
Sau toàn bộ upsert, xoá theo thứ tự cột → mạch → tủ → tuyến, qua cùng service CRUD: FK chặn thì lỗi dòng nêu bảng/constraint,
rollback cả file. Xoá cột cũng dọn QR/ảnh tài sản như CRUD; không xoá dữ liệu nghiên cứu bị FK giữ.

`dry_run=true` chạy đủ kiểm tra, upsert và xoá trong transaction rồi **luôn rollback**, không lưu audit/thông báo hay đổi dấu cập nhật.
Không lỗi: trả số đếm thật và cảnh báo, `committed=false`, `dry_run=true`. Xem xong gửi lại file với `dry_run=false` để ghi;
preview không giữ chỗ, dữ liệu có thể thay đổi trước lần gửi sau. Cột gần cột khác cùng xã **≤ 3 m** với mã khác nhận cảnh báo
`pole_lat` nêu mã và khoảng cách của cột gần nhất (cả DB và file); đây là tên trường cảnh báo, vị trí vẫn nhập bằng `geom_wkt`.

Luật từng cột theo CSV bên dưới, với các khác biệt workbook:

- `geom_wkt` dùng WKT EPSG:4326: `POINT(lng lat)` / `LINESTRING(…)`. Tuyến trống hoặc thiếu cột giữ hình đã có; xoá lộ trình
  qua form. Tủ bắt buộc vị trí; cột trống giữ vị trí cũ.
- Sheet `Mạch điện` **không nhận `geom_wkt`** (WB-21): bản đồ không vẽ lộ trình mạch — sơ đồ tủ dựng từ tủ và cột theo tuyến.
  Cột `geom_wkt` có dữ liệu → lỗi header; cột trống (file xuất cũ) bỏ qua; lộ trình đã lưu giữ nguyên. CSV / form mạch vẫn nhận
  `geom_wkt` (CSV trống = xoá), nhưng đó là dữ liệu chỉ lưu, không hiện trên bản đồ.
- Cột **mới** chưa GPS phải có `note` mô tả vị trí. Cột đã có không bị kiểm lại. Không đổi luật CSV / form.
- `external_ref` là mã kiểm kê của xã (ví dụ `CTA-001`, `TUYEN-A`), không dùng định dạng ID hệ thống `POLE-0001` / `SEG-001`.
  Trùng mã trong cùng sheet là lỗi ở dòng sau, nêu dòng đầu. Mã cha chọn qua named-range dropdown.
- Bộ đèn nhận cả đang dùng và đã tháo. Khớp theo **(cột, install_date)**: không có thì thêm, đúng một thì so nội dung và trả
  `unchanged`, khác thì lỗi “change a fitting through the asset form”, nhiều hơn một thì “ambiguous”. Không sửa bộ đã có.
  So loại / nguồn điện / công suất / số bóng (trống = 1) / ngày tháo / bảo hành / ghi chú; bảo hành và ghi chú trống không nói gì.
  ONE-FIXTURE vẫn áp: không thêm bộ đang dùng thứ hai. CSV fixtures vẫn insert-only.
- Cột lạ có dữ liệu là lỗi header, cột lạ toàn trống bỏ qua. Header trùng / thiếu là lỗi. Dòng hoàn toàn trống bỏ qua.
- Ngày nhận chuỗi `YYYY-MM-DD` hoặc ngày Excel serial nguyên; không có phần giờ. Số dùng Invariant; mã số `7` đọc thành `"7"`.
  Template định dạng ref Text để giữ mã `007`. Mỗi sheet tối đa 5000 dòng dữ liệu, 200 cột, 2000 ký tự/ô; tổng giải nén ≤ 100 MB.

Một lỗi bất kỳ → rollback cả năm lớp, `committed = false`, mọi số đếm 0, không cảnh báo ghi đè.
Trả 200 với `{committed, dry_run, segments/cabinets/feeders/poles/fixtures: {inserted, updated, unchanged, deleted}, failed,
total_errors, truncated, rows[], total_warnings, warnings[]}`. Lỗi / cảnh báo là `{sheet, row, column, message}`;
`sheet = null` cho lỗi cấp file. `row` là số dòng Excel thật; sắp theo thứ tự loại → dòng → cột; tối đa 100 lỗi được trả.

- [assets-workbook.xlsx](assets-workbook.xlsx): `Hướng dẫn` đầu tiên, rồi năm sheet chỉ header; màu xanh đậm bắt buộc / xám tuỳ chọn.
- [assets-workbook.example.xlsx](assets-workbook.example.xlsx): dữ liệu từ `*.example.csv`, gồm tuyến chưa hình và cột chưa GPS.
  Xã **chọn qua form**, không phụ thuộc mã xã trong CSV mẫu. Sinh lại cả hai: `python scripts/make_asset_workbook_template.py`.

Xuất: `GET /api/v1/assets/export/workbook?commune_id=…` (`commune_id` lặp được; vắng = toàn phạm vi),
`ReadNetwork` (cả bốn vai trò), tải `assets-<yyyy-MM-dd>.xlsx` theo UTC. Thứ tự sheet như template; `Không xuất` ở cuối nếu có.
Xuất mọi tài sản, kể cả tuyến / tủ / mạch không có cột, WKT tuyến / mạch, bộ đèn đã tháo. Mỗi loại > 5000 dòng → 413
`EXPORT_TOO_LARGE` trước khi loại tài sản không xuất được.

`Không xuất` có `kind`, `id`, `commune_id`, `reason`: tài sản không mã, cột thuộc mạch không mã, bộ đèn của cột không mã.
Tài sản bị loại không bị sửa / tháo quan hệ. Nạp lại cùng xã và cùng nguồn → mọi lớp `unchanged`, dấu cập nhật không đổi.
**File nhiều xã không nạp lại được** vì upload chỉ chọn một xã. **Mỗi file nạp lại dùng một `data_source`**: nguồn khác nhau ở
các tài sản có thể đổi theo lựa chọn upload; bộ đèn đã có không sửa. Sheet `Hướng dẫn` của file xuất ghi số tài sản theo từng nguồn,
gồm bộ đã tháo, để kiểm trước khi nạp lại.

---

## Hai bộ file: `*.csv` để điền, `*.example.csv` để chạy thử

| File | Nội dung | Dùng khi |
|---|---|---|
| `segments.csv` · `cabinets.csv` · `feeders.csv` · `poles.csv` · `fixtures.csv` | **Chỉ dòng header** | Phát cho đơn vị điền dữ liệu thật |
| `segments.example.csv` · … · `fixtures.example.csv` | Header **+ một dòng chạy được** | Chạy thử pipeline trước khi có dữ liệu thật |

**Quy tắc, áp cho cả năm loại:**

> File template **không được chứa bất kỳ mã nào bắt buộc phải tồn tại trong database**.
> Chỉ `*.example.csv` mới được.

Trước đây mỗi template mang sẵn một dòng mẫu dùng `COM-001`. Cái xã đó **không còn tồn tại** — id
commune do sequence sinh, nên nó chỉ ghi lại lần seed nào chạy trước, không phải một sự thật về lược
đồ. Ai copy template rồi nạp nguyên xi sẽ nhận `'COM-001' is not a known commune.`

Đã cân nhắc và **loại** hai cách khác: đổi thẳng mã trong template sang mã seed hiện tại thì buộc một
file dùng chung vào **một** database dev cụ thể, và BE-39 seed lại là sai tiếp; còn thay bằng chỗ giữ
chỗ kiểu `<MA_XA_CUA_BAN>` thì template mất luôn khả năng chạy thử, mà người ta vẫn copy nguyên chỗ
giữ chỗ như thường.

Tách file làm điều mà một lời dặn trong README không làm được: biến "đừng copy mã này" từ thứ
**phải nhớ** thành thứ **không tồn tại để mà copy**.

⚠️ `*.example.csv` dùng mã xã seed **của database dev hiện tại**. BE-39 seed lại sinh mã khác thì
**chỉ sửa file example** — template không đụng tới.

Nạp nhầm file template trắng **không hỏng gì**: không có dòng dữ liệu nên kết quả là
`{inserted: 0, updated: 0, failed: 0, total_errors: 0}`, không phải lỗi.

---

## Bản v2 — hai cột đã bị BỎ khỏi `poles.csv`

`segment_name` và `feeder_name` **không còn** trong `poles.csv`. Chúng từng có mặt "chỉ để đọc",
nhưng trình nhập **không có kênh cảnh báo** — kết quả import chỉ mang lỗi theo dòng — nên một cái tên
gõ sai sẽ bị nuốt im lặng. Cột trang trí mà không kiểm được thì tệ hơn là không có cột.

Cũng ở bản v2: `poles.csv` tham chiếu bằng `segment_external_ref` / `feeder_external_ref` thay cho
`segment_id` / `feeder_id`, và `segments.csv` / `feeders.csv` thêm cột `external_ref` bắt buộc.

> ⚠️ **Nếu ai đó đã điền file theo bản cũ**: bỏ hai cột thừa đi là đủ với `poles.csv` — trình nhập
> bỏ qua cột lạ, nhưng **`segment_id`/`feeder_id` sẽ không được đọc**, phải đổi tên đầu cột thành
> `segment_external_ref`/`feeder_external_ref` và điền mã của đơn vị thay cho `SEG-001`/`FDR-001`.
> **Hỏi Khang trước khi phát bản v2** xem đã có ai điền theo bản cũ chưa.

---

## Thứ tự import — bắt buộc theo đúng thứ tự này

```
1. segments.csv  →  2. cabinets.csv  →  3. feeders.csv  →  4. poles.csv  →  5. fixtures.csv
```

**Mỗi lần gọi nạp đúng một loại file**, nên khi nạp `poles.csv` thì các tuyến đã nằm sẵn trong DB
và đã có mã thật. Nạp sai thứ tự không hỏng dữ liệu — nó **hỏng ở bước kiểm tra**: mọi dòng pole sẽ
báo `segment_external_ref` không khớp gì cả, và không dòng nào được ghi. (Chỉ áp cho dòng **có điền** ô đó — từ POLE-SEGMENT-NULL cột được phép
chưa thuộc tuyến nào, xem "Cột chưa tuyến" bên dưới.)

Lý do là **khoá ngoại**, không phải sở thích:

| Bước | Vì sao phải trước | Ràng buộc thật |
|---|---|---|
| 1. `segments` | `pole.segment_id` **nullable** (POLE-SEGMENT-NULL): cột có thể chưa tuyến, nhưng nếu dòng cột **điền** `segment_external_ref` thì tuyến phải có sẵn | `fk_pole_road_segment_segment_id` |
| 2. `cabinets` | `feeder.cabinet_id` **nullable**, nhưng nếu điền thì trụ phải tồn tại **và cùng xã với mạch** (CABINET, CAB-7) | `fk_feeder_electrical_cabinet_cabinet_id_commune_id` |
| 3. `feeders` | `pole.feeder_id` **nullable**, nhưng nếu điền thì tủ điện phải tồn tại **và cùng xã với cột** | `fk_pole_feeder_feeder_id_commune_id` |
| 4. `poles` | `fixture.pole_id` **NOT NULL** | `fk_fixture_pole_pole_id` |
| 5. `fixtures` | — | — |

Cả năm bảng đều tham chiếu `administrative_unit`, nên **xã phải tồn tại trước bước 1**
(`fk_*_administrative_unit_commune_id`, `ON DELETE RESTRICT`).

---

## Quy tắc chung

### Cột server sở hữu — KHÔNG có trong template

Không điền các cột server sở hữu; parser bỏ qua cột lạ trong file.

| Cột | Vì sao |
|---|---|
| `segment_id`, `feeder_id`, `pole_id`, `fixture_id` | DB sinh qua `DEFAULT luxmap_format_id(...)`. Client **không sinh ID hiển thị** (Contract mục 0.4). |
| `created_at`, `updated_at` | `DEFAULT now()` |
| `fixture.commune_id` | Sao chép từ cột mang bóng đó. Để người nhập điền thì hai giá trị lệch nhau được, và **không có gì phát hiện**. |

### Hình học — một cột `geom_wkt`

- **Kinh độ TRƯỚC, vĩ độ SAU**: `POINT(106.4900 10.9700)`. Đây là thứ tự của WKT và của
  GeoJSON, ngược với cách người Việt hay đọc "vĩ độ, kinh độ".
- **EPSG:4326** (WGS84). Không dùng VN-2000/EPSG:3405 — hệ đó chỉ dùng nội bộ khi tính
  khoảng cách, toạ độ 3405 lọt vào đây sẽ lệch **226 m** trên bản đồ.
- `LINESTRING` nhiều điểm ngăn bằng dấu phẩy: `LINESTRING(106.4900 10.9700, 106.4950 10.9705)`.
  Vì bên trong có dấu phẩy nên **ô này phải nằm trong dấu nháy kép**.
- Số thập phân dùng **dấu chấm**, không dùng dấu phẩy.
- **Mọi điểm phải nằm trong EPSG:4326**: kinh độ trong ±180, vĩ độ trong ±90, số hữu hạn (ASSET-GEOM-RANGE). Ngoài phạm vi →
  lỗi dòng ở `geom_wkt` (form: 400). Gõ ngược thứ tự ở Việt Nam luôn cho vĩ độ ~106° nên bị bắt, thông báo gợi ý "looks swapped".
  Áp cho CSV, GeoJSON, workbook và form tạo / sửa tài sản.

### Tham chiếu bằng mã, tên chỉ để đọc

`commune_id` và các cột `*_external_ref` là thứ được dùng, và trong template **không còn cột tên
nào đi kèm**.

`poles.csv` từng có `segment_name` / `feeder_name` "chỉ để đọc". Đã **bỏ hẳn**: một cái tên gõ sai
sẽ bị nuốt im lặng — người điền tin là mình đã khai một thứ, hệ thống không khai gì cả, và không ai
biết. Cột trang trí mà không kiểm được thì tệ hơn là không có cột. Kết quả import **đã có**
`warnings[]` từ Contract v1.12, nhưng hiện chỉ dùng cho `note` (mục dưới); đưa lại cột tên để đọc vẫn
là quyết định riêng, phải qua Thịnh/Ngọc.

**Không có `commune_name` ở đâu cả, và đó là chủ đích** — cùng một lý do. Người soạn file kiểm kê
của xã mình biết rõ mình đang ở xã nào; thêm cột tên vào cả ba file không giúp gì mà **nhân ba cơ
hội lệch dữ liệu**. `segment_name` vẫn là cột **thật** trong `segments.csv` vì nó được LƯU vào
`road_segment.segment_name`; điều vừa bỏ là bản sao chỉ-để-đọc của nó trong `poles.csv`.

### Nhãn nguồn gốc `feeder_source` / `cabinet_source` — tuỳ chọn (TOPO-INFER, SELF-SIGNED)

Mỗi quan hệ điện (cột → mạch, mạch → trụ) mang nhãn **`verified`** (xã / EVN xác nhận, hoặc kiểm bằng video chập tối — nhóm
đèn bật cùng lúc) hoặc **`inferred`** (suy từ vị trí trụ và cột ngoài thực địa). Không có quan hệ thì không có nhãn.

| Ô nhãn | Quan hệ trong file giống DB | Quan hệ đổi / mới | Không có quan hệ |
|---|---|---|---|
| trống (hoặc thiếu cột) | **giữ** nhãn đang có | **`inferred`** | không nhãn |
| `verified` / `inferred` | đặt theo ô | đặt theo ô | **lỗi dòng** (nhãn không có quan hệ) |
| giá trị khác, hay object / mảng trong GeoJSON | **lỗi dòng** | **lỗi dòng** | **lỗi dòng** |

Không bao giờ tự thành `verified` — phải ghi rõ trong file. ⚠️ Ô `feeder_external_ref` trống vẫn **tháo** mạch của cột (thay thế
toàn phần) và xoá nhãn theo; ô `cabinet_external_ref` trống thì **giữ** trụ (CAB-6) và giữ nhãn.

### `note` trong `poles.csv` — tuỳ chọn; ô có chữ ghi đè, ô trống giữ nguyên

Ghi chú tự do về **vị trí / tài sản**, tối đa 1000 ký tự: *"Cạnh cổng trường TH Long Phước, tan học 17h"*.
Có dấu phẩy thì bọc ô trong nháy kép. Cột này **không bắt buộc** trong header.

- **Vẫn phải bật `near_sensitive_poi = true`** cho cột gần trường, chợ, cầu, ngã ba. Hệ thống dùng
  cờ đó (biểu tượng trên bản đồ, mức ưu tiên); chữ trong ghi chú chỉ để người đọc, không gì tính từ nó.
- Ô có chữ → **ghi đè** ghi chú trên cột.
- Ô trống, hoặc file không có cột `note` → ghi chú trên cột **giữ nguyên**. Import không bao giờ xoá ghi
  chú; muốn xoá thì xoá trên cột (form hoặc `PUT /assets/poles/{id}/note`).
- Thay một ghi chú **khác nội dung** → dòng vẫn nạp, và kết quả có một mục `warnings[]` **trích nguyên văn
  ghi chú cũ**. Đọc kỹ mục này: hệ thống không giữ lịch sử ghi chú, nên đó là chỗ duy nhất lấy lại được
  nếu kỹ sư đã sửa ngoài hiện trường sau khi file được soạn.
- Quá 1000 ký tự → lỗi dòng, dòng đó không được nạp.

### Ai nạp, lúc nào — `updated_by` / `updated_at`

Mỗi cột, tuyến, tủ điện, bóng ghi **người sửa gần nhất** (`updated_by`) và **lúc đó** (`updated_at`) — sửa
bằng form hay bằng import đều tính. Màn kiểm kê hiện cả tên người đó. Chỉ dòng **thật sự đổi** mới được đóng
dấu: nạp lại y nguyên một file thì các dòng đó vào `unchanged` trong kết quả, không đổi người hay giờ.
Chỉ giữ người **gần nhất**, không giữ lịch sử từng lượt nạp.

### Cột chưa tuyến (POLE-SEGMENT-NULL)

Khu vực mới có thể nhập **cột và tủ điện trước**, tuyến bổ sung sau (từ OSM, GPS track của xe khảo sát hoặc vẽ tay):

- `segment_external_ref` để trống hoặc bỏ hẳn cột ⇒ cột mới được tạo **chưa phân tuyến** (`segment_id: null` ở API). Khảo sát đêm không ghé cột đó cho tới khi có tuyến.
- Nạp lại file với ô trống **không** tháo tuyến của cột đã có. Muốn tháo: `PUT /assets/poles/{id}` với `"segment_id": null` (khoá bắt buộc, giá trị `null`).
- Muốn gán tuyến sau: điền `segment_external_ref` rồi nạp lại file (trùng `external_ref` ⇒ cập nhật), hoặc `PUT` với mã tuyến.
- Lọc cột chưa tuyến: `GET /api/v1/assets/poles?unassigned_segment=true` (khác với `feeders/poles?unassigned=true`, vốn là "chưa gán mạch").
- Gõ nhầm mã tuyến **vẫn là lỗi dòng**, không biến thành chưa tuyến.

### Cột chưa có GPS (POLE-GEOM-NULL)

Cột của xã lúc đầu thường chỉ có trong sổ sách. Nhập cột trước, kỹ sư ra thực địa gắn GPS sau:

- `geom_wkt` để trống hoặc bỏ hẳn cột ⇒ cột mới được tạo **chưa có GPS** (`location: null` ở API). Cột đó không lên bản đồ, không vào khảo sát đêm, và **không nhận sự cố theo cột** (409 `POLE_LOCATION_REQUIRED`) cho tới khi có vị trí. Mã QR vẫn cấp được.
- Nạp lại file với ô trống **không** xoá vị trí của cột đã có — một cột đã có GPS không quay về "chưa có". Muốn đổi vị trí: điền WKT mới, hoặc `PUT /assets/poles/{id}/location`.
- Gắn GPS lần đầu: `PUT /assets/poles/{id}/location` (Quản lý hoặc Kỹ sư hiện trường). Cột **có tuyến** phải nằm trong hành lang khảo sát (25 m quanh tuyến, nếu không 409 `POLE_OFF_SEGMENT`); cột chưa tuyến thì không đo.
- Việc cần làm của kỹ sư: `GET /api/v1/assets/poles?missing_location=true` (có thể kết hợp `unassigned_segment=true`, hai điều kiện là AND).
- Giá trị **sai** (`POINT(abc)`, kiểu không phải Point, GeoJSON `geometry` là chuỗi / mảng) **vẫn là lỗi dòng**, không biến thành "chưa có GPS".

### `external_ref` — mã kiểm kê của đơn vị, CÓ lưu trong database

Ba file `segments.csv`, `feeders.csv`, `poles.csv` đều có cột `external_ref` **bắt buộc**;
`fixtures.csv` trỏ về cột bằng `pole_external_ref`, còn `poles.csv` trỏ về tuyến và mạch điện bằng
`segment_external_ref` và `feeder_external_ref`.

```
road_segment.external_ref  text NULL   UNIQUE (commune_id, external_ref) WHERE external_ref IS NOT NULL
feeder.external_ref        text NULL   UNIQUE (commune_id, external_ref) WHERE external_ref IS NOT NULL
pole.external_ref          text NULL   UNIQUE (commune_id, external_ref) WHERE external_ref IS NOT NULL
```

**Vì sao tham chiếu bằng `external_ref` chứ không bằng `SEG-001` / `FDR-001`:** những mã đó do DB
sinh lúc INSERT, **người soạn file không thể biết trước**. Nếu `poles.csv` đòi `segment_id` thì bộ
bốn file không nạp được từ đầu đến cuối — phải nạp tuyến, mở DB tra mã, rồi mới điền vào file cột.
Dùng mã của chính đơn vị quản lý thì soạn xong cả bộ một lần.

Ba lý do lưu cột này vào DB, không phải một:

1. **Nối lại được giữa các đợt nhập.** Không lưu thì không có cách nào biết `CTA-001` trong
   file tháng này là `POLE-0042` đã nhập tháng trước.
2. **Import trở nên idempotent.** Lược đồ không có khoá tự nhiên nào khác, nên nạp lại cùng một
   file sẽ sinh trùng toàn bộ. `UNIQUE (commune_id, external_ref)` chính là khoá đó, và
   **trùng thì UPDATE chứ không phải lỗi**.
3. **Tổ sửa chữa ngoài hiện trường đọc mã sơn trên cột**, không đọc `POLE-0042`.

**`NULL` được phép trong DB** — cột nạp từ ảnh vệ tinh không có mã kiểm kê nào — nên unique là
**partial index** (`WHERE external_ref IS NOT NULL`), nhiều cột không mã vẫn cùng tồn tại trong một
xã. Nhưng **trong file import thì bắt buộc**: không có nó thì không upsert được.

**Có trong API kiểm kê**, không emit ra `properties` bản đồ; giống `data_source` ở tầng tài sản.

> ⚠️ **`fixture` KHÔNG có `external_ref`, và nạp bóng là INSERT-ONLY.**
> Một cột mang nhiều bóng qua thời gian, nên không mã nào trong file chỉ đúng **một lần lắp đặt**.
> Nạp lại `fixtures.csv` sẽ báo lỗi từng dòng *"cột này đã có bóng"* thay vì âm thầm nhân đôi lịch
> sử thiết bị. Thay bóng dùng endpoint CRUD: `PUT /assets/fixtures/{id}/removal` cho bóng cũ, rồi
> `POST /assets/fixtures` cho bóng mới.

### Encoding — bẫy Excel thật, không phải lý thuyết

**Lưu bằng `CSV UTF-8 (Comma delimited) (*.csv)`**, không phải `CSV (Comma delimited)`.
Hai mục này nằm cạnh nhau trong menu *Save As* của Excel và **chỉ mục đầu ghi UTF-8**.

| Bẫy | Hậu quả | Cách tránh |
|---|---|---|
| Chọn nhầm `CSV (Comma delimited)` | Excel bản Việt ghi **CP1258** hoặc **UTF-16LE**. `Tuyến` đọc ra `Tuy?n` — **không có lỗi nào được ném** | Chọn `CSV UTF-8` |
| **BOM** `EF BB BF` đầu file | Tên cột đầu tiên thành `﻿segment_name`, không khớp header | Trình nhập bỏ BOM; nhưng nếu tự viết script thì phải xử lý |
| **Delimiter `;`** | Windows locale Việt Nam đặt list separator mặc định là dấu chấm phẩy, nên file "CSV" xuất ra ngăn bằng `;` | Kiểm tra file bằng Notepad trước khi gửi |
| **CRLF** | Giá trị cột cuối dính `\r` | Trình nhập cắt; không cần làm gì |
| Ô chứa dấu phẩy | Vỡ cột | Bọc trong nháy kép — Excel làm tự động |

Ngày tháng theo **`YYYY-MM-DD`** (Contract mục 0). Excel rất hay tự đổi sang `dd/mm/yyyy`
theo locale — **định dạng cột thành Text trước khi gõ**.

---

## `segments.csv`

| Cột | Bắt buộc | Kiểu | Ràng buộc / giá trị hợp lệ |
|---|---|---|---|
| `external_ref` | **Có** | text | Mã tuyến của đơn vị quản lý. `poles.csv` trỏ về bằng `segment_external_ref`. Trùng trong cùng xã → **UPDATE** |
| `segment_name` | **Có** | text | |
| `road_class` | **Có** | enum | `inter_commune` · `inter_village` — `ck_road_segment_road_class` |
| `length_m` | Không trong header | integer ≥ 1 | Mét khai báo, không tính lại từ hình. Ô trống giữ chiều dài đã lưu; tuyến có hình phải có chiều dài từ file hoặc DB |
| `geom_wkt` | Không | LineString | `geometry(LineString,4326)`, **nullable** (ROAD-SEGMENT-GEOM-NULL): để trống hoặc bỏ hẳn cột ⇒ tuyến chưa có hình — xem mục *Tuyến chưa có hình* bên dưới |
| `commune_id` | **Có** | mã | FK `administrative_unit` |
| `data_source` | **Có** | enum | `field` · `public_imagery` · `calibration_rig` · `simulated` — `ck_road_segment_data_source` |

### Tuyến chưa có hình (ROAD-SEGMENT-GEOM-NULL)

Xã có tuyến mới chỉ có trong sổ sách: nhập tuyến + cột trước, tạo lịch công tác theo tuyến, ra thực địa lấy GPS sau.

- `geom_wkt` để trống hoặc bỏ hẳn cột ⇒ tuyến mới được tạo **chưa có hình** (`has_geometry: false`, `geom_wkt: null` ở API). Tuyến đó **không lên bản đồ** (`/map/segments`), nhưng vẫn gán được `pole_ids`, vẫn có lịch tuần và phiếu khảo sát. `length_m` để trống được **khi không có `geom_wkt`** (ASSET-SEGMENT-LENGTH-NULL: chưa có hình thì chưa có gì để đo); tuyến có hình phải có chiều dài trong file hoặc đã lưu ở DB, số nguyên ≥ 1.
- Nạp lại file với ô `length_m` trống **giữ** số đang lưu của tuyến đã có.
- Nạp lại file với ô trống **không** xoá hình của tuyến đã có — một tuyến đã có hình không quay về "chưa có". Muốn đổi hình: điền WKT mới, hoặc `PUT /assets/segments/{id}`.
- Vẽ hình lần đầu: điền WKT rồi nạp lại file (trùng `external_ref` ⇒ cập nhật), hoặc `PUT` kèm `geom_wkt`. ⚠️ Import **không** đo hành lang cột (khác `PUT`, vốn trả 409 `POLE_OFF_SEGMENT` khi hình mới bỏ sót cột đã có GPS).
- **Khảo sát đêm không bắt đầu được trên tuyến chưa có hình**: `POST /sweeps` trả 409 `SEGMENT_GEOMETRY_REQUIRED` cho tới khi tuyến được vẽ.
- Việc cần làm của người vẽ tuyến: `GET /api/v1/assets/segments?missing_geometry=true`.
- Giá trị **sai** (`LINESTRING(abc)`, kiểu không phải LineString, GeoJSON `geometry` là chuỗi / mảng) **vẫn là lỗi dòng**, không biến thành "chưa có hình".

> `length_m` là giá trị **khai báo**, không phải dẫn xuất. Đừng "sửa cho đúng" bằng
> `ST_Length` — số đo trên mặt phẳng chiếu ngắn hơn trên ellipsoid khoảng 73 ppm, ghi đè
> sẽ làm số liệu FE nhảy mà không ai giải thích được.

## `cabinets.csv` — trụ / tủ điện tổng (CABINET, SELF-SIGNED)

Trụ là **tài sản**, có hay không có thiết bị IoT đều tồn tại; thiết bị chỉ lắp ở trụ theo yêu cầu của xã
(drift CAB-1…CAB-8). Upsert theo `(commune_id, external_ref)` như `segments.csv`.

| Cột | Bắt buộc | Kiểu | Ràng buộc |
|---|---|---|---|
| `external_ref` | **Có** | text | Mã trụ của đơn vị (số sơn trên trụ). `feeders.csv` trỏ về bằng `cabinet_external_ref` |
| `cabinet_name` | **Có** | text | |
| `commune_id` | **Có** | mã | FK `administrative_unit` |
| `geom_wkt` | **Có** | Point | Vị trí trụ — **bắt buộc** (CAB-1): trụ là thứ đứng cạnh chụp được |
| `data_source` | **Có** | enum | `field` / `public_imagery` / `calibration_rig` / `simulated` |
| `segment_external_ref` | Không | text | Mã tuyến nơi **đặt** tủ, không phải phạm vi cấp điện. Trống / thiếu cột giữ giá trị đã lưu. Bộ mẫu trong thư mục này chưa có cột |

`warranty_expiry` tuỳ chọn, ngày `YYYY-MM-DD`; workbook nhận ngày Excel nguyên. Ô trống / thiếu cột giữ hạn đã lưu.
Xoá hạn bằng `PUT /assets/cabinets/{id}` với `warranty_expiry: null`. Dòng `action=delete` bỏ qua hạn.

## `feeders.csv`

| Cột | Bắt buộc | Kiểu | Ràng buộc |
|---|---|---|---|
| `external_ref` | **Có** | text | Mã mạch điện của đơn vị quản lý. `poles.csv` trỏ về bằng `feeder_external_ref` |
| `feeder_name` | **Có** | text | |
| `commune_id` | **Có** | mã | FK `administrative_unit` |
| `geom_wkt` | Không | LineString | **Nullable** — nhóm không khảo sát tuyến cáp, để trống thay vì bịa lộ trình. **Chỉ lưu**, bản đồ không vẽ (FEEDER-GEOM-1); workbook không có cột này (WB-21) |
| `cabinet_source` | Không | `verified` / `inferred` | Nguồn gốc của quan hệ mạch → trụ (TOPO-INFER). Xem mục "Nhãn nguồn gốc" bên dưới |
| `cabinet_external_ref` | Không | text | Khớp `external_ref` trong `cabinets.csv`, **cùng xã** với mạch. ⚠️ **Ô trống hay thiếu cột = GIỮ trụ đang có** — import không bao giờ tháo mạch khỏi trụ (CAB-6). Mạch đang được thiết bị điều khiển (có rơ-le) **không đổi trụ được** — lỗi theo dòng (CAB-4) |

> ⚠️ **`feeder` KHÔNG có cột `data_source`.** Bốn bảng kia có, bảng này không — kiểm từ
> `\d feeder`. Đừng thêm cột đó vào file này.

## `poles.csv`

| Cột | Bắt buộc | Kiểu | Ràng buộc / giá trị hợp lệ |
|---|---|---|---|
| `external_ref` | **Có** | text | Mã cột của đơn vị quản lý. `fixtures.csv` trỏ về bằng `pole_external_ref`. Trùng trong cùng xã → **UPDATE** |
| `segment_external_ref` | **Không** | text | Khớp `external_ref` trong `segments.csv`. **Điền mà không khớp → lỗi theo dòng** (không bao giờ rơi về "chưa tuyến"). Để trống hoặc không có cột: cột **mới** chưa thuộc tuyến nào; cột **đã có** (trùng `external_ref`) giữ nguyên tuyến |
| `feeder_source` | Không | `verified` / `inferred` | Nguồn gốc của quan hệ cột → mạch (TOPO-INFER). Xem mục "Nhãn nguồn gốc" bên dưới |
| `feeder_external_ref` | Không | text | Khớp `external_ref` trong `feeders.csv`. Để trống = cột chưa gán mạch. ⚠️ Trước Contract v1.6 ô này để trống với cột solar; đèn solar nay đã hết nên **mọi cột đều nên có tủ điện** |
| `commune_id` | **Có** | mã | FK `administrative_unit` |
| `geom_wkt` | Không | Point | `geometry(Point,4326)`, **nullable** (POLE-GEOM-NULL). Để trống / không có cột = cột có trong sổ sách nhưng **chưa có GPS**; nạp lại với ô trống **giữ** vị trí đã có. Sai định dạng vẫn là lỗi dòng |
| `near_sensitive_poi` | Không | bool | `true` / `false`. Mặc định `false`. Gần trường học, chợ, cầu, ngã ba |
| `data_source` | **Có** | enum | `field` · `public_imagery` · `calibration_rig` · `simulated` — `ck_pole_data_source` |
| `initial_status` | Không | `normal` / `dim` / `out` | **Chỉ để demo** (IMPORT-INITIAL-STATUS): cột **mới** nạp xong có ngay trạng thái, bản đồ tô đúng màu không cần đợt khảo sát. **Chỉ chấp nhận khi `data_source` = `simulated`** (khác → lỗi dòng); `unknown` không hợp lệ (không có dòng = `unknown`). Cột đã tồn tại: ô bị bỏ qua kèm cảnh báo, trạng thái đang có không bao giờ bị ghi đè. Trống / không có cột = không tạo trạng thái. Workbook: cột cuối của sheet `Cột điện`, cùng luật |

## `fixtures.csv`

| Cột | Bắt buộc | Kiểu | Ràng buộc / giá trị hợp lệ |
|---|---|---|---|
| `pole_external_ref` | **Có** | text | Khớp `external_ref` trong `poles.csv`. **Cột đã có bộ đèn đang dùng → lỗi theo dòng** (insert-only, ONE-FIXTURE) |
| `fixture_type` | **Có** | enum | `led_road_lamp` — **giá trị duy nhất** từ Contract v1.6 (`ck_fixture_fixture_type`) |
| `power_source` | **Có** | enum | `grid` — **giá trị duy nhất** từ Contract v1.6 — `ck_fixture_power_source` |
| `lamp_watt` | **Có** | integer | Công suất **một** bóng |
| `lamp_count` | Không | integer `1..4` | Số bóng **giống nhau** trong MỘT bộ đèn (chao đôi = `2`). Để trống / không có cột = `1` (LAMP-COUNT). Một cột chỉ có **một** bộ đang dùng (ONE-FIXTURE) |
| `install_date` | **Có** | date | `YYYY-MM-DD` |
| `removed_date` | Không | date | Trống = bộ đang dùng. Ngày có giá trị = thêm bản ghi lịch sử; không sửa bộ cũ. Thay bộ qua form tài sản |
| `warranty_expiry` | Không | date | Không phải bóng nào cũng có bảo hành |
| `data_source` | **Có** | enum | `field` · `public_imagery` · `calibration_rig` · `simulated` — `ck_fixture_data_source` |
| `note` | Không | text ≤ 1000 | Ghi chú trường hợp đặc biệt của **bộ đèn** (vd một bóng khác loại) — FIXTURE-NOTE. Ô trống = không có. Khác cột `note` của file cột (ghi chú vị trí trụ) |

> **Một cột mang MỘT bộ đèn đang dùng** (ONE-FIXTURE) — và nhiều bộ đã ngừng dùng làm lịch sử thay bộ. Import nhận một dòng đang
> dùng (`removed_date` trống) cho mỗi `pole_external_ref`; dòng thứ hai cho cùng cột, hoặc nạp lại file cho cột đã có bộ, bị từ chối
> theo dòng. Không có khoá tự nhiên nào để upsert, và đoán sai sẽ nhân đôi lịch sử thiết bị mà không ai phát hiện. Hỏng bóng nào thì
> thay cả bộ, qua CRUD.
>
> ⚠️ **`fixture` không có cột trạng thái nào.** Tình trạng sáng/mờ/tắt thuộc **vị trí cột**
> (`pole_current_status`), do luồng xử lý ảnh khảo sát ghi (BE-15/BE-17). Import kiểm kê
> **không được** đụng vào bảng đó.

---

## Đối chiếu với bộ mock FO-26

Kiểm chứng template có đủ để nạp lại 103 cột trong `mocks/mock-poles.geojson`. Mọi
`properties` của mock phải có chỗ, hoặc được giải thích thuộc đâu.

| `properties` của mock | Nằm ở đâu |
|---|---|
| `pole_id` | ⚠️ **DB sinh** qua `luxmap_format_id('POLE', …)`. Khi nạp bộ mock, dùng chính giá trị này làm `external_ref` — đó là mã duy nhất bộ mock có |
| `segment_id` | ✅ `poles.csv` → `segment_external_ref` (dùng `segment_id` của mock làm mã tuyến) |
| `commune_id` | ✅ `poles.csv` → `commune_id` |
| `near_sensitive_poi` | ✅ `poles.csv` → `near_sensitive_poi` |
| `power_source` | ✅ `fixtures.csv` → `power_source` (**bảng `fixture`**, không phải `pole`) |
| `fixture_type` | ✅ `fixtures.csv` → `fixture_type` |
| `lamp_watt` | ✅ `fixtures.csv` → `lamp_watt` |
| `lamp_count` | ✅ `fixtures.csv` → `lamp_count` (tuỳ chọn, mặc định 1) |
| `install_date` | ✅ `fixtures.csv` → `install_date` |
| `warranty_expiry` | ✅ `fixtures.csv` → `warranty_expiry` |
| `fixture_status` | ❌ Bảng `pole_current_status` — **BE-15/BE-17 sở hữu quyền ghi**, import cấm đụng |
| `status_confidence` | ❌ `pole_current_status` — như trên |
| `last_seen_at` | ❌ `pole_current_status` — như trên |
| `last_sweep_id` | ❌ `pole_current_status` — như trên |
| `open_fault_count` | ❌ **Tính lúc query** — `COUNT` trên `fault` (BE-18), không lưu |
| `has_iot_node` | ❌ **Tính lúc query** — semi-join sang `iot_node` (IOT-10), không lưu |

**Kết luận: 15/15 trường đều có chỗ.** 9 trường nạp được từ template (4 ở `poles.csv`,
5 ở `fixtures.csv`), 1 do DB sinh, 4 thuộc bảng mà import không được ghi, 2 là giá trị
dẫn xuất lúc truy vấn.

Nghĩa là **template đủ để dựng lại phần tài sản của bộ mock**. Phần trạng thái và phần
thống kê không thuộc kiểm kê — chúng đến từ luồng khảo sát và từ truy vấn.

---

## Kết quả nạp — đọc thế nào

```json
{
  "inserted": 490,
  "updated": 0,
  "failed": 10,
  "total_errors": 14,
  "truncated": false,
  "rows": [
    { "row": 12, "column": "road_class", "message": "'lien_xa' is not one of: inter_commune, inter_village." }
  ]
}
```

- **`row` là số dòng TRONG FILE**, header là dòng 1 — mở file ra là thấy đúng chỗ.
- **`total_errors` có thể lớn hơn `failed`**: một dòng sai ba cột thì đếm ba lỗi, một dòng hỏng.
- **`rows[]` cắt ở 100 phần tử**, `truncated: true` khi bị cắt. `total_errors` vẫn là số thật.
- **Toàn bộ file được kiểm TRƯỚC, rồi mới ghi tập hợp lệ trong MỘT transaction.** Dòng sai không
  bao giờ chạm tới database. Nếu bước ghi hỏng (mất kết nối, deadlock) thì **rollback cả mẻ** và
  trả 500 — không có ca "ghi được một nửa".
- **Trả 200 kể cả khi `failed > 0`**, vì những dòng hợp lệ đã ghi thật. Đây là drift đã đăng ký:
  Contract không phủ hình dạng này.

**Bẫy hay gặp nhất:** cả file báo `Column missing from the header row` ở dòng 1. Gần như luôn là
file lưu sai định dạng — delimiter `;`, hoặc BOM dính vào tên cột đầu. Trình nhập tự nhận cả hai,
nhưng nếu tên cột cũng sai chính tả thì nó không đoán hộ.

---

## 🔴 Việc phải làm khi nạp FO-26: bộ mock không mang `feeder_id`

`mock-poles.geojson` có 15 `properties` và **không có cột nào cho tuyến điện**. Nạp bộ mock
qua template này sẽ cho ra **103 cột chưa gắn feeder nào**.

Vì sao đây không phải chi tiết nhỏ:

- **CV-15 gom cụm sự cố theo MẠCH ĐIỆN, không theo đường.** Một cầu chì nhảy hay một dây
  đứt lan theo **feeder**, và đó là thứ biến một đám cột tối rời rạc thành **một** nguyên
  nhân `segment_outage` thay vì N sự cố bóng lẻ.
- **BE-13 tồn tại để trả lời "mọi cột trên feeder X"**, và đó là đầu vào bắt buộc của CV-15.
- Không có `feeder_id`, truy vấn đó trả rỗng cho toàn bộ 103 cột — **không có gì để gom**.

Đây là khoảng trống của **bộ mock FO-26**, không phải của template: cột `feeder_id` có sẵn
trong `poles.csv` và trong lược đồ. Nhưng nó phải được lấp trước khi CV-15 có thể chạy, bằng
một trong hai cách:

1. **Bổ sung `feeder_id` vào `mock-poles.geojson`** — cần thống nhất với WP5/WP6 vì bộ mock
   là hình dạng FE đã code theo.
2. **Gán thủ công sau khi nạp** — nhanh hơn, nhưng phải ghi lại cách gán, nếu không thì kết
   quả gom cụm không tái lập được.

### Bốn trường bộ mock còn thiếu để nạp được

Kiểm bằng test `AssetImportMockSetTests` — nó nạp trọn 3 tuyến + 103 cột + 103 bóng qua đúng
endpoint thật, sau khi bổ sung ba trường đầu:

| Trường | Thiếu ở đâu | Test làm gì |
|---|---|---|
| `external_ref` | cả hai file | Lấy chính `pole_id` / `segment_id` của mock — mã của mock **là** mã kiểm kê cho tới khi có mã thật |
| `commune_id` | `mock-segments.geojson` không có; `mock-poles.geojson` ghi `COM-001` | Ghi đè bằng xã của test |
| `data_source` | cả hai file | Đặt `public_imagery` — bộ mock dựng từ ảnh đêm công khai, không phải dữ liệu thực địa (`field`) |
| `feeder_id` | cả hai file | **KHÔNG bổ sung.** Test khẳng định cả 103 cột có `feeder_id` NULL, để khoảng trống này không bị che đi |

**BE-39 phải xử lý bốn trường này trước khi seed**, nếu không bộ mock nạp lên sẽ không dựng lại
được đúng thứ FE đang code theo.

## Excel node IoT (DEVICE-WARRANTY, SELF-SIGNED)

Sheet `Nodes` thêm cột tuỳ chọn `warranty_expiry` sau `radius_km`; `Details` cũng có cột này.
Ngày đúng `yyyy-MM-dd` hoặc ô số ngày Excel nguyên; công thức / ngày sai là lỗi dòng.
Ô trống / file cũ không có cột giữ hạn; nạp lại cập nhật cả node đã đăng ký. Tối đa 100 dòng mỗi lần nạp.
