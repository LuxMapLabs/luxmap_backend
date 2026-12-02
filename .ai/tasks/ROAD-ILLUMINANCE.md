---
ticket: ROAD-ILLUMINANCE
title: Ước tính độ rọi trung bình mặt đường (Eavg) bằng hệ số sử dụng — dữ liệu đầu vào và API tính
status: blocked
phase: 2
owner: chưa giao
branch: feat/ROAD-ILLUMINANCE
contract_refs:
  - "mục tài sản /assets — cột, bóng, tuyến (thêm trường)"
  - "mục 0 — định dạng lỗi, số thực, ID"
  - "endpoint mới và bảng mẫu đèn: chưa có trong Contract"
depends_on:
  - "D-1 … D-12 — đã chốt 01/12/2026: docs/contract-drift.md, RI-1 … RI-12 (SELF-SIGNED)"
  - "ĐANG CHẶN toàn bộ Phase 2: dữ liệu thực địa của một đoạn thử (mục Dữ liệu đoạn thử)"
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

> **Phase 1 xong, D-1 … D-12 đã chốt 01/12/2026** (Mỹ: "Chốt tất cả"). Nội dung quyết định: `docs/contract-drift.md`,
> RI-1 … RI-12. Khảo sát: `.ai/results/ROAD-ILLUMINANCE-p1.md`. **Chưa được code:** Phase 2 còn chờ dữ liệu đoạn thử.
> SEG-040 / SEG-041 không có trên `luxmap_dev`.

## Phải đọc trước

- `CLAUDE.md` và `docs/agents/traps/{assets,spatial-map,migrations,commune-scope,testing,deploy-ops}.md`
- `docs/contract-drift.md`: **RI-1 … RI-12**, D-R20, D-R31, FIXTURE-RUNTIME-1, OF-1, LMC-1 · `docs/database/erd.md`: Q12
- `docs/registration/FA26SE222_v1.3.md`: số đo lux chỉ để so tương đối, không phải độ rọi tuyệt đối được chứng nhận
- `src/LuxMap.Modules.Assets/`: `Entities/{Pole,Fixture,RoadSegment}.cs`, `Configurations/AssetConfigurations.cs`,
  `Crud/{AssetContracts,AssetCrudService,AssetsController}.cs`, `Import/`, `Export/AssetExportWorkbook.cs`, `ISurveyCorridor.cs`
- `src/LuxMap.Modules.Survey/Processing/SurveyChainageQuery.cs`: SQL vị trí dọc tuyến để tham khảo. Assets **không được** tham chiếu
  ngược Survey.
- `src/LuxMap.Persistence/Versions/ArtifactVersion.cs`: tiền lệ danh mục dùng chung, bất biến (`IImmutableRecord`)

## Quy ước tính

| Ký hiệu | Ý nghĩa | Nguồn |
|---|---|---|
| Φ (lm) | Quang thông của **cả bộ đèn** | `LuminaireModel.luminous_flux_lm` |
| U | Hệ số sử dụng của phần đường | Nội suy từ đường cong của mẫu đèn |
| K | Hệ số duy trì, 0 < K ≤ 1, có căn cứ | `RoadSegment.maintenance_factor` + `maintenance_factor_basis` |
| W (m) | Bề rộng phần đường cần chiếu sáng | `RoadSegment.road_width_m` |
| H (m) | Từ mặt đường tới tâm quang học của đèn, **không phải** chiều cao cột | `Pole.mounting_height_m` |
| o (m) | Khoảng cách ngang từ mép đường phía cột tới tâm đèn: **dương** = vươn vào lòng đường, **âm** = ở ngoài | `Pole.luminaire_offset_m` |
| d (m) | Khoảng cách dọc tuyến giữa hai đèn liên tiếp | Trung bình các khoảng cách **đo tại chỗ** do người dùng nhập, không lưu (RI-7) |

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
- `d = tổng các khoảng cách đo tại chỗ / (số cột − 1)`. Server cũng tính d theo vị trí dọc tuyến (trong SQL, EPSG:3405), nhưng
  **chỉ để đối chiếu**.

**Bộ số chuẩn cho test** (số giả định, không phải datasheet): Φ = 12000, K = 0.80, W = 6, d = 30, H = 8;
`U_street` = (0, 0), (0.5, 0.25), (1, 0.45), (1.5, 0.55); `U_house` = (0, 0), (0.5, 0.10), (1, 0.15).

| o (m) | U | Eavg (lux) |
|---:|---:|---:|
| 0 | 0.350 | 18.6667 |
| +2 | 0.300 | 16.0000 |
| −2 | 0.325 | 17.3333 |

## Phạm vi bản đầu

Một đoạn giữa hai cột trên cùng tuyến, **đèn một bên đường**, khoảng cách đều, ít nhất 3 cột. Mỗi cột có một bộ đèn đang dùng,
`lamp_count = 1`. Cùng mẫu đèn; H và o nằm trong mức chênh RI-6, rồi lấy trung bình. W và K lấy từ tuyến.

Đèn hai bên, so le, dải phân cách hoặc nhiều bóng **không tính**: không nhân Φ với `lamp_count`, vì các bóng có thể chiếu sang những
phần đường khác nhau.

Kết quả là ước tính với mọi đèn trong đoạn hoạt động bình thường, mức suy giảm chỉ xét qua K. Không dùng `fixture_status`, số đo lux
hay baseline làm đầu vào.

## Yêu cầu

### Phase 1 — đã xong 01/12/2026, giữ lại làm lịch sử

1. Kiểm lại mọi khẳng định ở mục Bối cảnh trên `dev` mới nhất. Dán lệnh và output thật.
2. Đọc schema thật của `pole`, `fixture`, `road_segment`. Liệt kê **mọi** đường ghi, đọc, import, export và sync chạm ba bảng.
3. Thử chỉ đọc cách tính d trên `luxmap_dev`. Với từng tuyến, báo số cột, từng khoảng cách, trung bình và độ lệch lớn nhất so với
   trung bình. Tách theo `data_source`. SEG-040 và SEG-041 không có trên DB này, cần kiểm tra riêng ở nơi có dữ liệu. Nêu rõ kết quả này **không** chứng minh khoảng cách thực tế.
4. Kiểm tra dữ liệu nào cho biết vị trí cột đã được đo tại chỗ và sai số GPS ảnh hưởng thế nào tới phép kiểm độ đều (D-6, D-7).
5. Tái hiện trường hợp tuyến liên xã: bộ lọc xã che cột nằm giữa thì d bị tính quá lớn mà không báo lỗi. Đề xuất cách chặn mà không
   làm lộ cột của xã khác (D-8).
6. Soạn hình dạng request / response, mã lỗi, migration dự kiến, tác động tới WP5 / WP6 và cách rollback. Trả lời từng D-item.

### Phase 2 — D-item đã chốt, còn chờ dữ liệu đoạn thử

1. Migration chỉ thêm, **không điền giá trị mặc định hay ước lượng** cho dữ liệu cũ. Cột số thực có CHECK miền giá trị, loại `NaN`
   và ±Infinity.
2. Danh mục mẫu đèn và trường mới ở API, import / export theo D-item. Tài sản thay thế không tự kế thừa mẫu đèn cũ.
3. API tính Eavg trả kết quả, **toàn bộ đầu vào đã dùng**, phiên bản công thức và cảnh báo. Không lưu kết quả. Thiếu hoặc sai điều
   kiện thì không trả số, chỉ trả lý do.
4. Làm theo RI-1 … RI-12; có chỗ cần đổi thì hỏi Mỹ và ghi vào drift. Cập nhật ERD, hướng dẫn / template import, OpenAPI sinh tự động và `tracking.html`.
   Thêm bảng mới vào `PLAN` của `scripts/copy_dev_to_supabase.py`, đúng thứ tự khoá ngoại. Contract chỉ sửa sau khi được duyệt.

## Quyết định D-1 … D-12 — đã chốt 01/12/2026

**Nguồn duy nhất là `docs/contract-drift.md`, mục ROAD-ILLUMINANCE** (`RI-n` tương ứng với `D-n`). Ticket không chép lại để tránh hai
bản lệch nhau. Đề xuất ban đầu nằm trong lịch sử git; lý do thay đổi ở `.ai/results/ROAD-ILLUMINANCE-p1.md` mục 4.

Luật kiểm đường cong (bổ sung cho RI-3): mỗi mảng có mặt phải bắt đầu từ điểm (0, 0), tỉ số tăng dần, U không giảm, 0 ≤ U ≤ 1.
Tổng U tối đa của hai phía ≤ 1. Phía đường bắt buộc; phía sau chỉ bắt buộc khi o > 0. Không nhập file IES tự động.

Luật chọn cột (bổ sung cho RI-8), chỉ xét sau khi cả tuyến qua kiểm tra: cột ngoài hành lang (`ISurveyCorridor`), không có đúng một
bộ đèn đang dùng hoặc trùng vị trí dọc tuyến thì không tính. Không bỏ qua cột lỗi để tính phần còn lại. Không dùng lại
`SurveyChainageQuery.Poles`. Mọi đầu vào được đọc trong cùng một transaction `RepeatableRead`.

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
- [ ] `IlluminanceEstimateTests` trên PostGIS thật: tính được; đảo hai đầu **cùng với** danh sách khoảng cách vẫn ra cùng kết quả. Có ca riêng cho: thiếu từng
      đầu vào, dưới 3 cột, khoảng cách nhập không đều hoặc sai số lượng, khác mẫu, mẫu đã bị thay, H / o chênh quá mức, `lamp_count > 1`, thiếu bóng, công suất không khớp, nhiều
      `data_source`, thiếu toạ độ, ngoài hành lang, trùng vị trí dọc tuyến, thiếu từng xác nhận. Ca không tính được không trả số.
- [ ] D-8: ẩn một cột giữa, **ẩn xen kẽ** và ẩn cột **ngoài** đoạn đều trả đúng `segment_not_eligible`, không kèm chi tiết.
      Cột thiếu toạ độ trả kết quả giống hệt. Sai số lượng khoảng cách trên tuyến như vậy vẫn không trả 400.
- [ ] Test DB từ chối `NaN`, ±Infinity, giá trị ngoài miền và K thiếu căn cứ. Mẫu đèn và đường cong không sửa / xoá được qua EF
      lẫn SQL thường. Service từ chối mọi đường cong sai luật.
- [ ] Test `PUT` đủ ba trường hợp không gửi / `null` / có giá trị. File import cũ vẫn chạy, ô trống không xoá dữ liệu và
      export → import không làm mất trường mới. Bộ đèn thay thế không kế thừa mẫu cũ.
- [ ] Test quyền với kỳ vọng literal; các test capability và phạm vi xã đều xanh.
- [ ] Gọi API không làm đổi trạng thái cột, sự cố, baseline hay lịch sử độ sáng.
- [ ] Đã đọc `Up()` / `Down()`, `Down()` đối xứng. Cảnh báo trước rằng rollback sẽ **mất dữ liệu ở các cột và bảng mới**.
- [ ] `dotnet test --disable-build-servers` có mã thoát 0; OpenAPI sinh lại và lint không thêm cảnh báo.
- [ ] Kết quả đoạn thử khớp phép tính tay; `ROAD-ILLUMINANCE-p2.md` có output thật.

## KHÔNG ĐƯỢC làm

- Không viết code hay migration khi chưa có dữ liệu đoạn thử, trừ khi Mỹ nới điều kiện này. Không ghi vào `luxmap_dev` / VPS khi
  chưa được duyệt.
- Không dùng Eavg để kết luận `normal` / `dim` / `out`, tạo sự cố, thay baseline hoặc sửa luồng đo D-R31.
- Không ghi đạt / không đạt tiêu chuẩn chiếu sáng. Không so trực tiếp Eavg với một số đo lux đơn lẻ.
- Không đoán H, o, W, K, Φ hoặc U. Không suy Φ từ công suất, không ngoại suy U, không lấy W từ `road_class`.
- Không lưu d, U hoặc Eavg ở bảng tài sản. Không dùng d theo vị trí để tính Eavg. Không tính khoảng cách
  bằng phép trừ toạ độ; không đưa EPSG:3405 ra API.
- Không chạy file hoàn tác hay sửa vị trí SEG-040 / SEG-041. Việc đó cần Mỹ duyệt riêng.
- Không trộn `data_source`; dữ liệu testbed không bao giờ mang `field`.
- Không mở khoá enum có sẵn, thêm dependency hoặc tham chiếu project ngược chiều. Không sửa tay OpenAPI sinh tự động.
- Không sửa Contract trước khi được duyệt, không tự đổi RI-1 … RI-12 và không mở rộng sang đèn hai bên hoặc nhiều bóng.
- Không viết tên cột hay constraint từ trí nhớ: đọc schema thật rồi dán output.

## Đang dừng ở đâu

Phase 1 xong, D-item đã chốt. **Chưa bắt đầu Phase 2** vì chưa có dữ liệu đoạn thử. Báo cáo đề xuất làm BE-1 và FE-1 trước, nhưng
**Mỹ chưa nới điều kiện này**. BE-2 vẫn phải chờ dữ liệu trong mọi trường hợp.
