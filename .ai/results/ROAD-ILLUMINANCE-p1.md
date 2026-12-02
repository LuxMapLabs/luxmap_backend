# ROAD-ILLUMINANCE — Phase 1

01/12/2026 · BE `fa019e4`, web `700c287`. Khảo sát chỉ đọc, **không sửa code hay dữ liệu, không chạy build / test**.

| Phần | Người làm | Tài liệu |
|---|---|---|
| BE | Codex (`gpt-6.1-sol`) | [Báo cáo gốc BE](ROAD-ILLUMINANCE-p1-be-by-codex.md) |
| Web | Codex (`gpt-6.1-sol`) | [Báo cáo gốc web](ROAD-ILLUMINANCE-p1-fe-by-codex.md) |
| DB, kiểm chứng, tổng hợp | Claude | File này và [bằng chứng](ROAD-ILLUMINANCE-evidence/) |

Claude đối chiếu các khẳng định dẫn tới khuyến nghị ở file này với code, trừ chỗ ghi "theo Codex". Hai báo cáo gốc chưa được kiểm từng dòng.
Khi chúng khác file này thì theo file này.

## 1. Dữ liệu trên `luxmap_dev`

Mọi truy vấn chạy trong `BEGIN READ ONLY`. **Chưa kiểm tra VPS.** Lệnh và output: `spacing.sql` / `.out`, `uniform.py` / `.out`,
`hidden.py` / `.out`. `chainage.csv` là dữ liệu đầu vào của hai script Python.

1. **SEG-040 và SEG-041 không có trong `luxmap_dev`** (chỉ tới SEG-030). Ticket yêu cầu thử hai tuyến này ở đây là sai. Toạ độ
   hiện tại của chúng vẫn chưa xác minh.
2. **DB cũ hơn code:** `\d fixture` chưa có `rated_lifetime_hours`, `total_on_seconds`, `runtime_tracked_from`, `runtime_updated_at`.
   Không chạy migration.
3. **Bóng đèn:** 276 / 276 cột có đúng một bộ đèn đang dùng. 173 cột `field` đều ghi 150 W, một bóng (lượt đọc 30/11).
4. **Độ đều:** không tuyến `field` nào có từ 3 cột mà cả tuyến đạt ngưỡng 10%. Nếu xét đoạn con, bỏ đoạn có cột cách tuyến hơn 25 m:

   | Ngưỡng | Tuyến có đoạn đạt ≥ 3 cột | ≥ 5 cột |
   |---:|---:|---:|
   | 10% | 12 | 4 |
   | 15% | 12 | 5 |
   | 20% | 13 | 7 |

   Script đã thử mọi đoạn con để tìm đoạn đạt, nên đoạn 3 cột dễ đạt do ngẫu nhiên. **Kết quả này không chứng minh khoảng cách
   thực tế đều.** Đoạn dài nhất đạt 10% là SEG-023, POLE-0266 → POLE-0245: 9 cột, d ≈ 35,8 m. Chưa biết đèn có ở một bên đường không.
5. **Sai số GPS:** mô phỏng các cột cách đều đúng 30 m, sai số dọc tuyến của mỗi cột độc lập và theo phân phối chuẩn
   (20.000 lượt, seed 1). Tỉ lệ đạt ngưỡng 10%:

   | Độ lệch chuẩn | 3 cột | 5 cột | 10 cột |
   |---:|---:|---:|---:|
   | 1 m | 98,6% | 90,2% | 76,8% |
   | 2 m | 77,8% | 36,4% | 9,1% |
   | 3 m | 58,6% | 15,6% | 0,9% |
   | 5 m | 37,6% | 3,9% | 0,0% |

   Không có `work_order_pole_target` nào trên DB này, nên **chưa biết sai số thật**. Nếu sai số ở các cột có tương quan thì tỉ lệ sẽ khác.
6. **Hành lang 25 m:** SEG-012 có ba cột vượt giới hạn: POLE-0240 (28,5 m), POLE-0249 (25,4 m), POLE-0270 (40,3 m).
7. **Tuyến liên xã:** 15 / 30 tuyến là `inter_commune`, nhưng không tuyến nào có cột thuộc xã khác. Vì vậy **chưa tái hiện được D-8 bằng
   dữ liệu thật**; Phase 2 phải có test PostGIS. Mô phỏng ẩn cột trên năm cột của SEG-004 cho kết quả:

   | Trường hợp | d | Độ lệch lớn nhất |
   |---|---:|---:|
   | Đủ cột | 32,70 m | 3,7% |
   | Ẩn một cột giữa | 43,59 m | 50,7% → bị chặn |
   | Ẩn xen kẽ | 65,39 m | **1,8% → vẫn đạt** |

   🔴 **Phép kiểm độ đều không phát hiện được mọi trường hợp cột bị ẩn.** Ở dòng cuối, d tăng gấp đôi và Eavg chỉ còn một nửa.

## 2. Backend

1. **Đường ghi:** trong toàn bộ `src`, `Pole`, `Fixture`, `RoadSegment` chỉ được tạo ở `AssetCrudService` và `AssetImportService`
   (CSV / GeoJSON / workbook). Ngoài `src` có `scripts/seed_mock_set.py`, nhưng trường mới nullable nên script không phải đổi.
   Module Sync có đọc `Pole` và `RoadSegment`. Theo Codex, bundle dùng properties bản đồ nên không cần thêm trường; Phase 2 phải kiểm lại.
2. **PUT:** `rated_lifetime_hours` đã có mẫu "không gửi = giữ" bằng cờ `Specified`. Đây **chỉ là tiền lệ của PUT**: trường này chưa có
   trong import / export.
3. **Import bóng:** CSV / GeoJSON chỉ thêm mới. Workbook còn so khớp bộ đèn theo `(cột, ngày lắp)`: giống thì `unchanged`, khác thì báo lỗi.
   Mẫu đèn phải được so khớp khi ô có giá trị, nếu không giá trị đó sẽ bị bỏ qua mà không báo lỗi.
4. **Bất biến:** `IImmutableRecord` chặn sửa / xoá ở `SaveChanges`, nhưng **không tự tạo trigger DB**. Migration phải thêm trigger.
   Bảng con vẫn cho **chèn thêm điểm**, nên cả đường cong chưa thực sự bất biến (xem D-3).
5. **Danh mục chung:** theo Codex, bảng không có `commune_id` và không implement `ICommuneScoped` thì không vướng các chốt quét theo xã.
   Không đặt tên cột kết thúc bằng `model_version` hoặc `artifact_version`: `VersionedResultColumnTests` sẽ coi đó là cột phiên bản
   kết quả. `AuditEvent` bắt buộc có xã, nên danh mục dùng `created_by` / `created_at`.
6. **Vị trí dọc tuyến:** không gọi lại `SurveyChainageQuery.Poles`, vì truy vấn này loại cột ngoài hành lang, ngoài xã hoặc khác nguồn
   trước khi ta kịp phát hiện lỗi. Viết truy vấn riêng trong Assets, lấy ngưỡng từ `ISurveyCorridor` và đọc mọi đầu vào trong
   cùng một transaction `RepeatableRead`.
7. **Cột thiếu toạ độ:** không thể biết cột nằm trong đoạn hay không. Nếu tuyến còn cột như vậy thì không tính.

## 3. Web

1. **Form cũ:** hai lần gọi `PUT` tuyến đã kiểm tra (form sửa và bước tự cập nhật hình tuyến) đều chỉ gửi danh sách trường cố định.
   Theo Codex, form cột và bóng cũng vậy. BE giữ giá trị khi không nhận được trường thì form cũ không làm mất dữ liệu mới.
2. 🔴 **Export Excel:** `workbookStyler` bỏ mọi cột không có trong file mẫu; test hiện tại cũng chấp nhận việc này. Theo Codex, phần
   xem trước còn báo lỗi khi cột lạ có dữ liệu. Phải đồng bộ file mẫu, xem trước, nhãn và export.
3. **Quyền:** trên web chỉ Quản lý vào được `/assets`, còn `ReadNetwork` ở API cho cả bốn vai trò.
4. **Nhập số:** theo Codex, ô GPS dùng `parseFloat` nên `-2,5` có thể thành `-2` (chưa chạy thử). Cần bộ đọc số riêng, kiểm toàn bộ chuỗi
   và giữ được số âm cùng giá trị `0`.
5. **Type:** `npm run gen` sinh type từ Swagger của BE. Type hiện chưa có `rated_lifetime_hours`; cập nhật phần còn thiếu trong commit riêng.
6. 🔴 **Lỗi có sẵn, ngoài ticket:** trang tài sản xin 1.000 dòng nhưng chỉ đọc trang đầu, trong khi API giới hạn 200 dòng. Form sửa tuyến tạo
   `pole_ids` từ danh sách này; BE sẽ **gỡ** các cột của tuyến mà người dùng xem được nhưng không có trong `pole_ids`. Lỗi có thể xảy ra
   khi người dùng xem được hơn 200 cột. Mới xác nhận bằng đọc code, chưa chạy thử. Cần sửa ở PR riêng. Màn tính Eavg phải tải đủ các
   trang từ `GET /assets/segments/{id}/poles` và không tự tính d.

## 4. D-1 … D-12 — khuyến nghị sau khảo sát

**Mỹ đã chốt tất cả ngày 01/12/2026**; từ nay theo `docs/contract-drift.md`, RI-1 … RI-12. Bảng dưới giữ lại khuyến nghị trước khi
chốt. Cột "Đổi" so với đề xuất ban đầu trong ticket. Điều kiện về dữ liệu đoạn thử **chưa được nới**.

| Mục | Khuyến nghị | Đổi |
|---|---|---|
| **D-1** Nơi lưu | Giữ sáu trường ở ba bảng. Không thêm vào properties hay chi tiết cột trên bản đồ. Trả ở cả danh sách và chi tiết tài sản, vì form web dùng dữ liệu danh sách. Đổi bộ đèn hoặc cần đèn thì phải rà lại H và o | Bổ sung |
| **D-2** Mẫu đèn | Danh mục chung, bất biến ở cả EF và DB (trigger). ID có prefix do DB sinh, đề xuất `LUM-001`. Khoá duy nhất: hãng + mã mẫu + biến thể + công suất + `source_revision`, sau khi bỏ khoảng trắng thừa và không phân biệt hoa thường. `rated_watt` và Φ là của **cả bộ đèn**. Sửa mẫu sai bằng dòng mới có `replaces_model_id` (duy nhất, nullable); API không cho gán mới hoặc tính bằng mẫu đã bị thay. Không thêm bảng thu hồi | **Đổi** |
| **D-3** Đường cong U | Lưu cả đường cong dạng JSONB trong **cùng dòng** với mẫu đèn, không dùng bảng con. Cả đường cong sẽ bất biến cùng mẫu, không thể chèn thêm điểm; JSON cũng không biểu diễn được NaN / Infinity. Đổi lại, DB không kiểm từng điểm: **service phải kiểm toàn bộ** trước khi ghi. API dùng hai mảng `street_points`, `house_points`, không cần enum mới. Giới hạn số điểm | **Đổi** |
| **D-4** Quyền | API: đọc bằng `ReadNetwork`, thêm bằng `ManageAssets`, không ai sửa / xoá được mẫu đã ghi. Web bản đầu: chỉ Quản lý. Quản lý của một xã có thể thay mẫu dùng chung, khiến xã khác phải trỏ lại bóng trước khi tính. Cần chấp nhận rõ hệ quả này | Bổ sung |
| **D-5** W, K | Giữ ở tuyến. Kết quả ghi rõ giả định W và K không đổi trong đoạn. Web nhắc rà lại K khi đổi mẫu đèn | Bổ sung |
| **D-6** Độ đều | Giữ giới hạn `≤ 10%` cho **khoảng cách đo tại chỗ**, và tối thiểu 3 cột. H và o đo thực tế khó giống hệt nhau: cho chênh tối đa 0,2 m rồi lấy trung bình. Cả hai ngưỡng là **giả định**, cấu hình trong appsettings; xem lại sau đoạn thử | **Đổi** |
| **D-7** Khoảng cách | Chọn **(B)**. Người dùng nhập từng khoảng cách đo tại chỗ, theo thứ tự từ cột đầu tới cột cuối và phải đủ `số cột − 1`. Server tính d và độ đều từ các số này. Vị trí trong hệ thống chỉ dùng để xác định, sắp thứ tự và đếm cột; kết quả trả thêm d theo vị trí để đối chiếu. Bỏ xác nhận "vị trí đã kiểm tra" | **Đổi** |
| **D-8** Cột bị ẩn | Trước khi tính, kiểm **cả tuyến** bằng truy vấn nội bộ chỉ trả có / không. Nếu có cột ngoài phạm vi người gọi thì trả lý do chung `segment_not_eligible`, không kèm chi tiết. Cột bị ẩn hoặc thiếu toạ độ dùng **chung** lý do này. Chỉ kiểm trong đoạn sẽ cho phép đổi hai đầu để dò vị trí cột ẩn. Chặn mọi tuyến `inter_commune` thì quá rộng: cả bốn tuyến có đoạn ≥ 5 cột đạt 10% đều thuộc loại này. **Vẫn lộ một chút:** nếu người gọi thấy mọi cột đều có toạ độ, họ có thể suy ra tuyến có cột bị ẩn. Nguồn của tuyến, mọi cột trong đoạn và bộ đèn của chúng phải giống nhau | **Đổi** |
| **D-9** Góc nghiêng | Giữ xác nhận, không lưu góc lắp. Nếu đoạn thử có nhiều góc khác nhau thì phải thêm trường trước khi dùng rộng hơn | Giữ |
| **D-10** Công suất | So `rated_watt` với `lamp_watt × lamp_count` (bản đầu `lamp_count = 1`). Không khớp thì vẫn cho gán, nhưng không tính | Làm rõ |
| **D-11** API tính | Giữ `GET`, dùng `single_sided=true`, `tilt_matches=true` và `spacing_m=32.1,32.5,…` (số theo culture bất biến). Hai đầu khác nhau, cùng tuyến. Đảo hai đầu thì phải đảo danh sách khoảng cách. Số khoảng cách không khớp trả 400 **chỉ sau khi** qua kiểm tra D-8. Lý do không tính được là mã cố định; không trả U hay d nếu chưa đủ điều kiện | **Đổi** |
| **D-12** Ghi dữ liệu | Không gửi = giữ, `null` = xoá, chỉ áp dụng cho trường mới. K và căn cứ được kiểm **sau khi** ghép với giá trị cũ: chỉ xoá một trong hai → 400. Import dùng `luminaire_model_id`. Workbook so khớp mẫu khi ô có giá trị. Chỉ yêu cầu export → import giữ nguyên dữ liệu với tài sản cùng xã, cùng nguồn và đủ mã tham chiếu | Làm rõ |

**Cần quyết định kỹ nhất:** D-3 (JSONB hay bảng con), D-4 (ai được thay mẫu chung), D-6 (hai ngưỡng), D-7 (A hay B) và
D-8 (mức lộ thông tin chấp nhận được).

## 5. Phác thảo để chốt API và DB

```text
GET  /api/v1/assets/luminaire-models            (phân trang)
GET  /api/v1/assets/luminaire-models/{id}
POST /api/v1/assets/luminaire-models            (kèm toàn bộ đường cong)
GET  /api/v1/assets/segments/{segment_id}/illuminance-estimate
       ?from_pole_id=…&to_pole_id=…&spacing_m=…&single_sided=true&tilt_matches=true

200  { computable, eavg_lux | null, formula_version, inputs, reasons[], warnings[] }
400  VALIDATION_FAILED    thiếu xác nhận, hai đầu trùng nhau / khác tuyến, số sai hoặc sai số lượng khoảng cách
404  ASSET_NOT_FOUND      tuyến / cột đầu / cột cuối không tồn tại hoặc ngoài phạm vi
409  trùng khoá mẫu đèn hoặc mẫu đã bị thay — mã lỗi chốt ở Phase 2
```

Khi `computable = false`, `inputs` chỉ lặp lại tham số người gọi gửi. Riêng `segment_not_eligible` luôn là lý do duy nhất.

| Bảng | Migration dự kiến: chỉ thêm, không điền dữ liệu cũ |
|---|---|
| `pole` | H > 0; o có thể âm; cả hai là số hữu hạn |
| `road_segment` | W > 0; 0 < K ≤ 1; đều là số hữu hạn; K và căn cứ cùng có hoặc cùng trống, căn cứ không được rỗng |
| `fixture` | FK `luminaire_model_id` (`Restrict`) và index |
| `luminaire_model` | Cột D-2 và JSONB D-3; CHECK, khoá duy nhất, FK tự tham chiếu `replaces_model_id` (`Restrict`) và trigger bất biến |

**Chép DB:** đặt `luminaire_model` trước `fixture` trong `PLAN`, chép mẫu cũ trước mẫu thay thế. Không được loại một mẫu đang được dùng
chỉ vì người tạo nó không nằm trong nhóm tài khoản được chép.

**Rollback:** ưu tiên quay lại bản code cũ và giữ schema mới. Chạy `Down()` sẽ **mất mọi dữ liệu ở trường và bảng mới**, nên phải
sao lưu trước. Không xoá function bất biến đang dùng chung. Merge PR code vào `dev` sẽ kích hoạt deploy: phải chốt cách áp migration
và sao lưu trước khi merge.

**WP6:** không phải đổi nếu không hiển thị dữ liệu này và kết luận về Sync ở mục 2 vẫn đúng.

## 6. Chia Phase 2

Mỗi PR tách từ `dev` sau khi PR nó cần đã merge, **không xếp chồng PR**. Codex viết code trong worktree riêng. Claude review, chạy
test và phá thử, rồi commit; việc push cần Mỹ duyệt.

| PR | Nội dung | Phải chờ |
|---|---|---|
| **BE-1** | Ghi quyết định; schema, danh mục mẫu đèn, trường tài sản, import / export, `PLAN`, OpenAPI | D-1…D-5, D-10, D-12 |
| **FE-1** | Cập nhật type, bộ đọc số, danh mục, form tài sản, Excel | BE-1 |
| **BE-2** | Hàm tính thuần, truy vấn D-8, API Eavg, OpenAPI | BE-1, D-6…D-9, D-11 |
| **FE-2** | Màn tính: nhập khoảng cách, hai xác nhận **không tích sẵn**, lý do, đầu vào và cảnh báo | FE-1, BE-2 |

Ticket hiện yêu cầu có dữ liệu đoạn thử **trước toàn bộ Phase 2**. Có thể làm BE-1 và FE-1 trước nếu Mỹ chấp nhận nới điều kiện này.
BE-2 vẫn phải chờ, vì cần kết quả tính tay để đối chiếu và cần số đo để xem lại ngưỡng D-6. Nếu chưa nới thì giữ nguyên điều kiện của ticket.

## 7. Chưa xác minh

- ⚠️ Dữ liệu trên VPS, toạ độ SEG-040 / SEG-041, công suất thật, bố trí một bên đường và sai số GPS.
- ⚠️ D-8 mới được chứng minh qua code và mô phỏng, chưa chạy với dữ liệu liên xã thật.
- ⚠️ Chưa thử giao diện web. Lỗi phân trang chưa được tái hiện khi chạy.
- 📌 Chưa có datasheet hay file IES, nên chưa biết nguồn dữ liệu có đường cong U và cùng cơ sở với Φ hay không.
