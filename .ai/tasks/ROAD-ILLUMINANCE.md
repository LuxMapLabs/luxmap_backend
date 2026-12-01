---
ticket: ROAD-ILLUMINANCE
title: Ước tính độ rọi trung bình mặt đường (Eavg) bằng hệ số sử dụng — dữ liệu đầu vào và API tính
status: blocked
phase: 1
owner: chưa giao
branch: feat/ROAD-ILLUMINANCE
contract_refs:
  - "mục tài sản /assets — cột, bóng, tuyến (thêm trường)"
  - "mục 0 — định dạng lỗi, số thực, ID"
  - "endpoint mới và bảng mẫu đèn: chưa có trong Contract"
depends_on:
  - "D-1 … D-12 — chờ Mỹ chốt theo .ai/results/ROAD-ILLUMINANCE-p1.md"
  - "Phase 2: dữ liệu thực địa của một đoạn thử (mục Dữ liệu đoạn thử)"
---

## Bối cảnh

Mục 5.5 *Roadway Illuminance Calculation* của tài liệu nhóm (ảnh Mỹ gửi 30/11/2026) ước tính độ rọi trung bình duy trì bằng:

```text
Eavg = (Φ × U × K) / (W × d)
```

Công thức áp dụng cho bố trí đèn lặp đều. Tài liệu ghi rõ đây là **tham khảo kỹ thuật, nằm ngoài luồng phân loại cột tự động**.
Hệ thống hiện chưa có Φ, U, K, W, chiều cao treo đèn và độ lệch đèn so với mép đường. Chỉ có vị trí cột và hình học tuyến để tính d.
Consumer dự kiến: **WP5** (form nhập và màn kết quả). WP6 chỉ bị ảnh hưởng nếu muốn hiển thị. Ngoài `docs/tasks-backend.csv`.

Khảo sát ban đầu trên `origin/dev` `321b130` và `luxmap_dev` (chỉ đọc, 30/11/2026; chưa kiểm tra VPS):

- `Pole`, `Fixture`, `RoadSegment` chưa có trường nào ở trên. `Fixture.LampWatt` là công suất **một bóng**.
- 173 bóng `field` đang dùng đều là 150 W, `lamp_count = 1`. `scripts/photos_to_poles.py` gán cùng một công suất tạm cho mọi bóng.
  Chưa xác nhận 173 bóng này đến từ script đó. **Công suất này chưa phải bằng chứng để chọn mẫu đèn.**
- Cũng theo script trên, toạ độ lấy từ ảnh là **chỗ người chụp đứng**. `.ai/results/seg041-respace/` (chỉ có ở máy Mỹ, chưa vào git)
  là các file hoàn tác ghi SEG-040 và SEG-041 đã được giãn đều ngày 21/11/2026. Chưa kiểm tra toạ độ hiện tại. Nếu vẫn là toạ độ đã
  giãn thì d tính ra chỉ phản ánh phép giãn, và phép kiểm độ đều luôn đạt.
- `Pole` không lưu nguồn hay độ chính xác của vị trí. `work_order_pole_target.reported_accuracy_m` chỉ có ở lệnh đo GPS.

> **Phase 1 xong 01/12/2026:** `.ai/results/ROAD-ILLUMINANCE-p1.md`. File đó sửa hoặc làm rõ một số khuyến nghị bên dưới, nhất là
> D-2, D-3, D-6, D-7, D-8 và D-11. **Chưa mục nào được chốt.** SEG-040 / SEG-041 không có trên `luxmap_dev`.

## Phải đọc trước

- `CLAUDE.md` và `docs/agents/traps/{assets,spatial-map,migrations,commune-scope,testing,deploy-ops}.md`
- `docs/contract-drift.md`: D-R20, D-R31, FIXTURE-RUNTIME-1, OF-1, LMC-1 · `docs/database/erd.md`: Q12
- `docs/registration/FA26SE222_v1.3.md`: số đo lux chỉ để so tương đối, không phải độ rọi tuyệt đối được chứng nhận
- `src/LuxMap.Modules.Assets/`: `Entities/{Pole,Fixture,RoadSegment}.cs`, `Configurations/AssetConfigurations.cs`,
  `Crud/{AssetContracts,AssetCrudService,AssetsController}.cs`, `Import/`, `Export/AssetExportWorkbook.cs`, `ISurveyCorridor.cs`
- `src/LuxMap.Modules.Survey/Processing/SurveyChainageQuery.cs`: SQL vị trí dọc tuyến để tham khảo. Assets **không được** tham chiếu
  ngược Survey.
- `src/LuxMap.Persistence/Versions/ArtifactVersion.cs`: tiền lệ danh mục dùng chung, bất biến (`IImmutableRecord`)

## Quy ước tính

| Ký hiệu | Ý nghĩa | Nguồn đề xuất |
|---|---|---|
| Φ (lm) | Quang thông của **cả bộ đèn** | `LuminaireModel.luminous_flux_lm` |
| U | Hệ số sử dụng của phần đường | Nội suy từ đường cong của mẫu đèn |
| K | Hệ số duy trì, 0 < K ≤ 1, có căn cứ | `RoadSegment.maintenance_factor` + `maintenance_factor_basis` |
| W (m) | Bề rộng phần đường cần chiếu sáng | `RoadSegment.road_width_m` |
| H (m) | Từ mặt đường tới tâm quang học của đèn, **không phải** chiều cao cột | `Pole.mounting_height_m` |
| o (m) | Khoảng cách ngang từ mép đường phía cột tới tâm đèn: **dương** = vươn vào lòng đường, **âm** = ở ngoài | `Pole.luminaire_offset_m` |
| d (m) | Khoảng cách dọc tuyến giữa hai đèn liên tiếp | Tính từ vị trí cột, không lưu |

Tra U với `U_street(x)` (phía đường) và `U_house(x)` (phía sau đèn), x là tỉ số bề rộng / H:

```text
o = 0       U = U_street(W/H)
0 < o < W   U = U_street((W − o)/H) + U_house(o/H)
o < 0       U = U_street((W + |o|)/H) − U_street(|o|/H)
o ≥ W       không tính ở bản đầu
```

- Nội suy tuyến tính. Ngoài phạm vi đường cong thì **không tính**, không ngoại suy.
- Φ và U phải **cùng cơ sở quang thông của bộ đèn**. Nếu nguồn cho U theo quang thông bóng trần thì phải quy đổi và ghi cách
  quy đổi; nếu không thì không nhận. Không suy Φ từ `lamp_watt`.
- Đường cong chỉ đúng với góc nghiêng ghi trong nguồn (D-9).
- `d = (vị trí cột cuối − vị trí cột đầu) / (số cột − 1)`. Vị trí dọc tuyến tính trong SQL trên EPSG:3405.

**Bộ số chuẩn cho test** (số giả định, không phải datasheet): Φ = 12000, K = 0.80, W = 6, d = 30, H = 8;
`U_street` = (0, 0), (0.5, 0.25), (1, 0.45), (1.5, 0.55); `U_house` = (0, 0), (0.5, 0.10), (1, 0.15).

| o (m) | U | Eavg (lux) |
|---:|---:|---:|
| 0 | 0.350 | 18.6667 |
| +2 | 0.300 | 16.0000 |
| −2 | 0.325 | 17.3333 |

## Phạm vi bản đầu

Một đoạn giữa hai cột trên cùng tuyến, **đèn một bên đường**, khoảng cách đều, ít nhất 3 cột. Mỗi cột có một bộ đèn đang dùng,
`lamp_count = 1`. Cùng mẫu đèn, H và o; W và K lấy từ tuyến.

Đèn hai bên, so le, dải phân cách hoặc nhiều bóng **không tính**: không nhân Φ với `lamp_count`, vì các bóng có thể chiếu sang những
phần đường khác nhau.

Kết quả là ước tính với mọi đèn trong đoạn hoạt động bình thường, mức suy giảm chỉ xét qua K. Không dùng `fixture_status`, số đo lux
hay baseline làm đầu vào.

## Yêu cầu

### Phase 1 — khảo sát, không sửa code

1. Kiểm lại mọi khẳng định ở mục Bối cảnh trên `dev` mới nhất. Dán lệnh và output thật.
2. Đọc schema thật của `pole`, `fixture`, `road_segment`. Liệt kê **mọi** đường ghi, đọc, import, export và sync chạm ba bảng.
3. Thử chỉ đọc cách tính d trên `luxmap_dev`. Với từng tuyến, báo số cột, từng khoảng cách, trung bình và độ lệch lớn nhất so với
   trung bình. Tách theo `data_source`. SEG-040 và SEG-041 không có trên DB này, cần kiểm tra riêng ở nơi có dữ liệu. Nêu rõ kết quả này **không** chứng minh khoảng cách thực tế.
4. Kiểm tra dữ liệu nào cho biết vị trí cột đã được đo tại chỗ và sai số GPS ảnh hưởng thế nào tới phép kiểm độ đều (D-6, D-7).
5. Tái hiện trường hợp tuyến liên xã: bộ lọc xã che cột nằm giữa thì d bị tính quá lớn mà không báo lỗi. Đề xuất cách chặn mà không
   làm lộ cột của xã khác (D-8).
6. Soạn hình dạng request / response, mã lỗi, migration dự kiến, tác động tới WP5 / WP6 và cách rollback. Trả lời từng D-item.

### Phase 2 — chỉ sau khi Mỹ chốt D-item và có dữ liệu đoạn thử

1. Migration chỉ thêm, **không điền giá trị mặc định hay ước lượng** cho dữ liệu cũ. Cột số thực có CHECK miền giá trị, loại `NaN`
   và ±Infinity.
2. Danh mục mẫu đèn và trường mới ở API, import / export theo D-item. Tài sản thay thế không tự kế thừa mẫu đèn cũ.
3. API tính Eavg trả kết quả, **toàn bộ đầu vào đã dùng**, phiên bản công thức và cảnh báo. Không lưu kết quả. Thiếu hoặc sai điều
   kiện thì không trả số, chỉ trả lý do.
4. Ghi quyết định vào `docs/contract-drift.md`. Cập nhật ERD, hướng dẫn / template import, OpenAPI sinh tự động và `tracking.html`.
   Thêm bảng mới vào `PLAN` của `scripts/copy_dev_to_supabase.py`, đúng thứ tự khoá ngoại. Contract chỉ sửa sau khi được duyệt.

## Đề xuất thiết kế — D-item, Mỹ chốt sau Phase 1

Mỗi mục ghi **khuyến nghị**, chưa phải quyết định. Tên trường và endpoint cũng là đề xuất.

- **D-1 · Nơi lưu.** `Pole`: `mounting_height_m`, `luminaire_offset_m`. `Fixture`: `luminaire_model_id`. `RoadSegment`:
  `road_width_m`, `maintenance_factor`, `maintenance_factor_basis`. Tất cả nullable; `maintenance_factor` và căn cứ phải cùng có
  hoặc cùng trống. Không thêm `pole_height_m`. Chỉ hiện ở API tài sản, **không** thêm vào `properties` bản đồ.
- **D-2 · Danh mục mẫu đèn.** Bảng `luminaire_model` dùng chung, **không thuộc xã**: hãng, mã mẫu, biến thể quang học,
  `rated_watt`, `luminous_flux_lm`, góc nghiêng áp dụng của đường cong, cơ sở quang thông, tài liệu nguồn và phiên bản. Khác
  công suất, thấu kính hoặc quang thông là mẫu khác. Dòng là **bất biến**: sai thì tạo phiên bản mới rồi trỏ lại bóng. Phase 1 chốt
  khoá duy nhất và dạng ID. Kiểm ngoại lệ phạm vi xã với các test quét model và chốt cách ngừng dùng một mẫu sai mà không sửa dòng cũ.
- **D-3 · Đường cong U.** Bảng con bất biến `(model, phía, tỉ số, U)`, không dùng JSON, để DB kiểm được từng điểm. Có điểm (0, 0),
  tỉ số tăng dần, U không giảm, 0 ≤ U ≤ 1 và tổng U tối đa của hai phía ≤ 1. Phía đường bắt buộc; phía sau chỉ cần khi o > 0.
  Nếu phía `street | house` ra API thì đó là **enum mới**, cần chốt riêng. Nhập file IES tự động nằm ngoài phạm vi.
- **D-4 · Quyền.** Đọc danh mục và kết quả tính: `ReadNetwork`. Sửa trường tài sản và thêm mẫu đèn: `ManageAssets`. Quản lý chỉ
  **thêm** mẫu, không sửa hay xoá mẫu của người khác. Cần chốt riêng vì người của một xã sẽ ghi vào danh mục chung.
- **D-5 · W và K không đổi trên cả tuyến.** Bản đầu lưu ở tuyến. Nếu W hoặc K thay đổi dọc tuyến thì không dùng phép tính cho tuyến
  đó. Không tách tuyến chỉ để phục vụ phép tính. K phụ thuộc cả mẫu đèn, nên đổi mẫu đèn thì phải rà lại K.
- **D-6 · Độ đều.** Đoạn là đều khi `max |dᵢ − d| / d` không vượt ngưỡng cấu hình. Đề xuất ban đầu 10%; đây là giả định của nhóm,
  **không lấy từ tiêu chuẩn**, và phải xem lại theo kết quả Phase 1.
- **D-7 · Độ tin cậy của vị trí.** `Pole` không cho biết toạ độ đã được đo hay chưa. **(A)** Chỉ dùng cho đoạn có vị trí đã kiểm tra
  ngoài thực địa, người gọi xác nhận tường minh; kết quả luôn ghi d tính từ vị trí trong hệ thống. **(B)** Nhận khoảng cách đo bằng thước
  làm đầu vào và ghi rõ nguồn d. Khuyến nghị (A). Chuyển sang (B) nếu Phase 1 cho thấy sai số GPS khiến phép kiểm độ đều không dùng
  được. Lời xác nhận không thay cho việc đo.
- **D-8 · Cột trong đoạn.** Xét **mọi** cột của tuyến nằm giữa hai cột đã chọn. Không tính khi: có cột mà người gọi không được xem,
  cột thiếu toạ độ trên tuyến, cột ngoài hành lang (`ISurveyCorridor`), cột không có đúng một bộ đèn đang dùng, nhiều `data_source`,
  hoặc hai cột trùng vị trí dọc tuyến. Không bỏ qua cột lỗi để tính phần còn lại. Lý do trả về không được chứa ID, số lượng hay vị trí của
  cột ngoài phạm vi. Riêng việc biết có cột bị ẩn cũng là thông tin, nên Phase 1 phải nêu cách xử lý để Mỹ chốt.
- **D-9 · Góc nghiêng.** Bản đầu không lưu góc lắp. Người gọi xác nhận góc lắp khớp với đường cong; kết quả luôn ghi góc áp dụng. Nếu
  đoạn thử có góc khác nhau thì thêm `Pole.luminaire_tilt_deg` và kiểm tự động.
- **D-10 · Công suất không khớp.** Cho phép gán mẫu đèn khi `lamp_watt` khác `rated_watt`, vì công suất cũ có thể chỉ là giá trị tạm.
  Khi tính thì **từ chối** cho tới khi dữ liệu được xác minh. Không tự sửa `lamp_watt`.
- **D-11 · API tính.** `GET /api/v1/assets/segments/{segment_id}/illuminance-estimate`, nhận `from_pole_id`, `to_pole_id`
  và các xác nhận bố trí một bên, vị trí, góc nghiêng. Thứ tự hai cột không ảnh hưởng kết quả. Tham số sai hoặc thiếu xác nhận → 400.
  Tuyến hoặc cột đầu / cuối không tồn tại hay ngoài phạm vi → 404. Tham số hợp lệ nhưng chưa tính được → 200 với
  `computable = false`, `eavg_lux = null` và đủ các lý do. Server không làm tròn giá trị.
- **D-12 · Tương thích khi ghi.** Trường mới trên `PUT`: **không gửi = giữ, `null` = xoá**, giống `rated_lifetime_hours`. Ô trống
  hoặc thiếu cột khi import cột / tuyến cũng **giữ giá trị cũ**; import bóng không sửa bộ đèn đã có (workbook chỉ so khớp). Đổi mẫu qua `PUT` bóng chỉ để sửa nhập sai;
  thay thiết bị thật vẫn phải ngừng dùng bộ cũ và ghi bộ mới. Cột mới là tuỳ chọn, file import cũ phải chạy được.

## Dữ liệu đoạn thử (người thực hiện, trước Phase 2)

- [ ] Chọn một đoạn một bên đường, khoảng cách đều, ít nhất 3 cột. Chỉ dùng SEG-040 / SEG-041 sau khi đã đo lại.
- [ ] Đọc nhãn hoặc hồ sơ lắp đặt để lấy đúng mã đèn. Không chọn mẫu đèn chỉ dựa vào mức 150 W.
- [ ] Lấy datasheet có Φ và đường cong U cùng cơ sở. Nếu chỉ có file IES, ghi lại công cụ và cách tạo đường cong.
- [ ] Đo W và từng khoảng cách cột; tại mỗi cột đo H, o và góc nghiêng. Ghi ngày, dụng cụ, người đo. Chỉ đo từ mặt đất,
      **không leo cột hay thao tác lưới điện**.
- [ ] Chốt K cùng căn cứ: mức suy giảm quang thông, bám bẩn, chu kỳ bảo trì. Không chọn K để kết quả khớp số đo lux.
- [ ] Tính tay và lưu các bước vào `.ai/results/ROAD-ILLUMINANCE-pilot.md`, rồi so với API.

## Tiêu chí xong (Phase 2)

Tên test là đề xuất. Mỗi chốt chặn mới có phá thử theo `CLAUDE.md`:

- [ ] `IlluminanceCalculatorTests`: ba dòng của bộ số chuẩn (sai số 1e-4), o ≥ W, đúng hai đầu đường cong và ngoài phạm vi,
      thiếu `U_house` khi o > 0.
- [ ] `IlluminanceEstimateTests` trên PostGIS thật: tính được và đổi thứ tự hai cột vẫn ra cùng kết quả. Có ca riêng cho: thiếu từng
      đầu vào, dưới 3 cột, khoảng cách không đều, khác mẫu / H / o, `lamp_count > 1`, thiếu bóng, công suất không khớp, nhiều
      `data_source`, thiếu toạ độ, ngoài hành lang, trùng vị trí dọc tuyến, thiếu từng xác nhận. Ca không tính được không trả số.
- [ ] Tuyến liên xã có cột ẩn ở giữa: **không trả d sai** và không lộ thông tin ngoài mức Mỹ chốt ở D-8.
- [ ] Test DB từ chối `NaN`, ±Infinity, giá trị ngoài miền và K thiếu căn cứ. Mẫu đèn và đường cong không sửa được.
- [ ] Test `PUT` đủ ba trường hợp không gửi / `null` / có giá trị. File import cũ vẫn chạy, ô trống không xoá dữ liệu và
      export → import không làm mất trường mới. Bộ đèn thay thế không kế thừa mẫu cũ.
- [ ] Test quyền với kỳ vọng literal; các test capability và phạm vi xã đều xanh.
- [ ] Gọi API không làm đổi trạng thái cột, sự cố, baseline hay lịch sử độ sáng.
- [ ] Đã đọc `Up()` / `Down()`, `Down()` đối xứng. Cảnh báo trước rằng rollback sẽ **mất dữ liệu ở các cột và bảng mới**.
- [ ] `dotnet test --disable-build-servers` có mã thoát 0; OpenAPI sinh lại và lint không thêm cảnh báo.
- [ ] Kết quả đoạn thử khớp phép tính tay; `ROAD-ILLUMINANCE-p2.md` có output thật.

## KHÔNG ĐƯỢC làm

- Không viết code, migration hoặc ghi vào `luxmap_dev` / VPS ở Phase 1. Truy vấn khảo sát chỉ được đọc.
- Không dùng Eavg để kết luận `normal` / `dim` / `out`, tạo sự cố, thay baseline hoặc sửa luồng đo D-R31.
- Không ghi đạt / không đạt tiêu chuẩn chiếu sáng. Không so trực tiếp Eavg với một số đo lux đơn lẻ.
- Không đoán H, o, W, K, Φ hoặc U. Không suy Φ từ công suất, không ngoại suy U, không lấy W từ `road_class`.
- Không lưu d, U hoặc Eavg ở bảng tài sản. Không tính khoảng cách bằng phép trừ toạ độ; không đưa EPSG:3405 ra API.
- Không chạy file hoàn tác hay sửa vị trí SEG-040 / SEG-041. Việc đó cần Mỹ duyệt riêng.
- Không trộn `data_source`; dữ liệu testbed không bao giờ mang `field`.
- Không mở khoá enum có sẵn, thêm dependency hoặc tham chiếu project ngược chiều. Không sửa tay OpenAPI sinh tự động.
- Không sửa Contract trước khi được duyệt, không tự chốt D-item và không mở rộng sang đèn hai bên hoặc nhiều bóng.
- Không viết tên cột hay constraint từ trí nhớ: đọc schema thật rồi dán output.

## Phase 1 dừng ở đâu

Ghi `.ai/results/ROAD-ILLUMINANCE-p1.md` rồi **dừng hẳn**, chờ Mỹ chốt D-1 … D-12. Không viết code, kể cả khi hướng làm đã rõ.
Phase 2 còn phải chờ dữ liệu đoạn thử.
