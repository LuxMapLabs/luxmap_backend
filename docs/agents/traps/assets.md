# Tài sản: cột, bóng, tuyến, feeder, tủ điện

## ASSET-MAINTENANCE C — ranh giới sổ và lịch sử (09/12/2026)

- Tám trường register mới dùng `AssetRegisterInput`: PUT bỏ khoá giữ, null xoá; đọc hết giá trị trước khi sửa entity track.
  Không mở rộng ngoại lệ này sang trường cũ. Ngày lắp cột là cấu trúc, không thay ngày fixture/map; không tự đưa trường mới vào workbook/sync.
- `AssetMaintenance` là `ICommuneScoped, IAudited, IImmutableRecord`; log và đúng một audit save chung. Actor là Manager nhập,
  `performed_by` là người thực hiện, được khác nhau. Event của người không phải automatic result, không gắn version model giả.
- Node metadata đi qua `IMaintenanceNodeLookup` với **cùng DbContext**; log mới khoá node active rồi đọc lại, history trỏ identity giữ lại.
  Đổi source/xoá node dùng cùng khoá hàng. Không join active node vào GET history/replay, nếu không lịch sử biến mất sau xoá thiết bị.
- `fk_asset_maintenance_work_order_same_commune` là FK ghép Restrict **chỉ trong DB**, migration
  `20261209132943_AddAssetRegisterAndMaintenanceHistory`, để C không sửa source WorkOrders. Catalog test trong
  `AssetMaintenanceMigrationTests` canh nó; snapshot không thấy. Lượt B nếu đưa quan hệ vào EF phải giữ đúng constraint đã tồn tại,
  không tạo FK trùng hoặc bỏ chốt. FK node-history thì IOT mapping thật tới `iot_node_identity`.
- C3: `PoleMaintenanceReader` ở Assets hợp port repair materialized của #348 với một query MAX log cho cả trang.
  Map và inventory dùng cùng reader; giữ filter người được giao ở port repair, log chỉ theo xã. Hoà giờ giữ repair,
  maintenance thắng phải xoá WO ID. Pole log có FK ghép cùng xã Restrict, không interval/due; migration C1 bất biến.
  FK `fk_asset_maintenance_pole_pole_id_commune_id` chỉ ở DB, dùng lại `ak_pole_photo_target` như ảnh cột;
  không khai principal key ở EF (nếu khai, `Pole.CommuneId` thành key property và phá hành vi `CommuneWriteGuard`).
  Catalog test canh FK này; migration Down không được xoá unique đích dùng chung.
- Run B chỉ target tủ/node; manual history vẫn nhận pole. Assets `StageWorkOrderAsync` chỉ stage log, không save/audit riêng:
  caller WorkOrders giữ WO lock và save N log cùng một audit Completed. Return/recomplete không sửa log đầu (D-7 A).
  Source lấy từ từng asset dưới cùng khoá, không suy node source từ cabinet. Hai unique WO×target không chặn các manual visits riêng.
- Metadata target đã xoá node: retained identity chỉ có id/xã/deleted_at; không bịa source/cabinet/location/register từ history.
  Last visit vẫn đọc MAX theo identity; due/status không có interval hiện tại nên null/unknown. Reader batch mọi target.
- Due list hợp tủ/node trước filter/count/page; không ghép hai trang. Trong UNION, enum **hằng** có thể ra integer dù enum cột
  lịch sử lưu text; so trực tiếp hai expression đó sinh SQL `text = integer`. So typed XOR refs trong query ngày, kiểm SQL render
  và test chạy PostGIS. Tính hạn từ ngày địa phương của `MAX(performed_at)` hoặc `install_date` rồi cộng tháng lịch.
  Giữ riêng mốc tính hạn với timestamp lịch sử. Áp fallback trong query chung để filter/count/page và các reader dùng cùng kết quả.
- Raw UPDATE/DELETE/TRUNCATE lịch sử bị trigger chặn; rollback từ chối dữ liệu/audit mới. Không bỏ trigger, audit hoặc dùng backdoor
  để chữa lịch sử. Quyết định correction/supersession chưa có trong API.

Tra cứu tách từ `CLAUDE.md` (20/10/2026). Đọc trước khi CRUD / import tài sản, topology, tủ điện, khung xã, dời cột, bảo hành, bộ mock. Luật chung cho mọi ticket nằm ở `CLAUDE.md`.

## Sáu quy tắc chốt ở BE-12a — nhập và sửa tài sản

**1. Nhóm endpoint là `/api/v1/assets/…`, KHÔNG phải `/poles`.**

Bề mặt bản đồ là `/api/v1/map/poles` (MAP-1); xem `CLAUDE.md`, mục API đã đặc tả. Danh sách kiểm kê dùng `/assets/…`.

```
GET/POST      /api/v1/assets/{segments|cabinets|feeders|poles}    POST /api/v1/assets/fixtures
PUT/DELETE    /api/v1/assets/{segments|cabinets|feeders|poles}/{id}
PUT           /api/v1/assets/poles/{id}/feeder           PUT  /api/v1/assets/fixtures/{id}/removal
POST          /api/v1/assets/import/{segments|cabinets|feeders|poles|fixtures}
```

**Fixture KHÔNG có DELETE** — ngừng dùng thiết bị là việc của
`fixture.removed_date`, vì đó là sự kiện có thật, còn một dòng gõ nhầm thì không. `PUT /assets/fixtures/{id}`
(FIXTURE-EDIT, 15/11/2026) chỉ để **chữa nhập sai** bộ đang dùng: giữ ID, cột và neo baseline. Bộ thay thật hay đổi
số bóng thật thì phải ngừng dùng + ghi bộ mới, nếu không baseline của bộ cũ vẫn áp lên bộ mới (LMC-4, OF-4). Bốn loại còn lại xoá
được và **khoá ngoại quyết định**, không kiểm trong code: `fault` / `lux_reading` giữ pole,
`pole` / `electrical_cabinet` / `fault` / `fault_cluster` giữ segment, `pole.feeder_id` giữ feeder — tất cả `Restrict`, vi
phạm là 409 `ASSET_IN_USE` kèm tên constraint trong `details` (kể cả khi ràng buộc vấp ở bóng của
cột). Drift 43 (18/09/2026) mở đường cho pole; **drift 44 (20/09/2026)** cho năm endpoint còn lại.

> ⚠️ **`PUT` ở đây là THAY THẾ TOÀN PHẦN, không phải patch — và nó cắn.** Body thiếu `feeder_id` sẽ
> **XOÁ mạch điện của cột**, âm thầm. Ai chỉ muốn đổi mạch thì dùng `PUT /assets/poles/{id}/feeder`,
> endpoint đó phân biệt được "không gửi" với "gửi null" (`SetPoleFeederRequest`). Đã ghim bằng
> `Replacing_a_pole_without_a_feeder_id_clears_its_circuit` — test đó **ghi lại một quyết định**,
> đừng "sửa" cho field dính lại.
>
> **`commune_id` KHÔNG nằm trong request update tài sản.** Chuyển tài sản sang xã khác không phải sửa mà
> là chuyển giao: đổi luôn ai nhìn thấy dòng đó, và phải kiểm scope ở **cả hai** phía. Riêng với
> `feeder` thì còn nặng hơn — `RequireFeederInCommuneAsync` chỉ chạy khi ghi **POLE**, không bao giờ
> chạy khi feeder đổi xã, nên cho sửa sẽ kéo tủ điện ra khỏi các cột đang đấu vào nó và **mọi cặp đó
> lặng lẽ thành liên-xã mà không còn lượt ghi nào bắt được**.

**2. `external_ref` — khoá tự nhiên DUY NHẤT của lược đồ, trên BỐN bảng.**

`road_segment`, `electrical_cabinet`, `feeder`, `pole`. `text NULL` trong DB, **BẮT BUỘC trong file import**, unique là
**partial index** `(commune_id, external_ref) WHERE external_ref IS NOT NULL`. Inventory API emit `external_ref`;
**không emit ra properties bản đồ** (`AssetContracts`, `AssetConfigurations`).

`fixture` **không có** — một cột mang nhiều bóng qua thời gian nên không mã nào chỉ đúng một lần lắp
đặt. Vì vậy **nhập bóng là INSERT-ONLY**: cột đã có bóng → lỗi theo dòng. Upsert bừa ở đây sẽ nhân
đôi lịch sử thiết bị mà không ai phát hiện.

Template tham chiếu bằng `segment_external_ref` / `cabinet_external_ref` / `feeder_external_ref` / `pole_external_ref`, **không
phải `SEG-001` / `FDR-001`** — mã đó do DB sinh lúc INSERT, người soạn file không biết trước.

Quy tắc partial index: xem `docs/agents/traps/migrations.md`, mục PARTIAL INDEX.

**3. Ngữ nghĩa nhập: kiểm TOÀN BỘ trước, ghi tập hợp lệ trong MỘT transaction, trả 200.**

Dòng vi phạm FK / CHECK / enum / phạm vi xã **phải bị bắt ở bước kiểm**, không được lọt xuống bước
ghi. Lỗi ở bước ghi **rollback cả mẻ, trả 500**, không đổ lỗi cho dòng nào.

> **Import đồng thời xếp hàng theo loại bằng advisory lock (BE-12a import race, 21/10/2026).**
>
> Transaction mở **trước bước lập kế hoạch**; câu lệnh đầu tiên là `SELECT pg_advisory_xact_lock(...)`, với
> khoá số nguyên hằng cố định riêng cho `segments` / `cabinets` / `feeders` / `poles` / `fixtures` (không dùng
> `GetHashCode` của .NET). Lượt sau chờ lượt trước commit rồi mới đọc hàng hiện có, nên cùng một file được cập
> nhật / giữ nguyên thay vì cả hai cùng `Add` rồi thua `ux_*_commune_external_ref` → 500. Commit, rollback hay
> dispose đều nhả khoá, kể cả nhánh không có gì để ghi. Canh bằng `AssetImportConcurrencyTests`.
>
> **Không dùng SQL thô `ON CONFLICT` hay `ExecuteUpdate`:** ghi vòng qua ChangeTracker sẽ vô hiệu
> `CommuneWriteGuard` và bỏ đường đóng dấu `AssetStamp.Touch` (N-4). Mọi ghi hàng vẫn qua `SaveChanges`. Import
> hiếm nên chấp nhận **hai lượt cùng loại chạy tuần tự, kể cả khác xã**; loại khác nhau có khoá riêng. Khoá này
> chỉ phối hợp các request import, **không** bao phủ CRUD hay nối rơ-le (`PUT /assets/iot-nodes/{id}/relays/…`):
> nối rơ-le xen giữa lượt đọc và lượt ghi của import feeder vẫn làm cả mẻ rollback và trả 500.

Kết quả: `{inserted, updated, unchanged, failed, total_errors, truncated, rows[], total_warnings, warnings[]}` (`ImportResult`).

- **200 chứ không phải 4xx**, vì các dòng hợp lệ đã ghi thật; bọc trong `{error:…}` là nói sai. Tiền
  lệ: `POST /lux-readings` trùng `client_op_id` trả 200 (Contract mục 5.8). **Không dùng 207** — nó
  không có trong Contract và không có trong repo.
- **`rows[]` là MẢNG, không phải dictionary khoá-là-số-dòng.** Dictionary không cam kết thứ tự, và
  khoá số dạng chuỗi thì `"10"` đứng trước `"9"` — danh sách người ta đọc sẽ nhảy lung tung.
- Cắt ở **100** phần tử, `total_errors` vẫn là số thật. Một file sai delimiter làm hỏng mọi dòng;
  không cắt thì body trả về lớn hơn cả file gửi lên.

**Mỗi request nạp ĐÚNG MỘT loại file.** Đó là thứ làm cho tham chiếu an toàn: tuyến của một cột đã
được commit ở request trước nên đã có `SEG-001` thật. Thứ tự: **segments → cabinets → feeders → poles → fixtures** (`ImportKindExtensions.LoadOrder`). Nạp cả năm loại trong một transaction sẽ phải
phân giải tham chiếu tới hàng chưa có ID. Thứ tự tự thực thi: nạp cột trước tuyến thì **mọi** dòng
báo `segment_external_ref` không khớp gì cả.

**4. Phân quyền — capability, mỗi capability là một DANH SÁCH vai trò chính xác, KHÔNG phải một bậc.**

> Từ Contract v1.7 (D-R5, 25/09/2026). Tới v1.6 mỗi policy là **một** vai trò và GET để trần; ghi
> tài sản là của Quản trị. Nay:

| | |
|---|---|
| POST / PUT / DELETE / import | `[Authorize(Policy = LuxMapPolicies.ManageAssets)]` — **chỉ Quản lý** |
| GET | `[Authorize(Policy = LuxMapPolicies.ReadNetwork)]` — cả bốn vai trò |

Ma trận ở **`LuxMapPolicies.Matrix`**, nguồn DUY NHẤT; `AuthorizationSetup` đăng ký policy bằng vòng lặp
trên nó, `RequireClaim(role, <danh sách>)` — OR giữa các giá trị, **không** thứ bậc. Vai trò được vào vì
được **nêu tên**. Quản trị hệ thống **không** ghi tài sản nữa (D-R12): nó đọc qua `*`, nhưng `*` làm
guard `SaveChanges` cho nó qua hết — nên **chỉ policy** đứng giữa nó và bảng tài sản.

Luật capability, fallback, capability rỗng và test literal: xem `CLAUDE.md`, mục Vai trò và phân quyền.
`CapabilityPolicyCoverageTests` có ngoại lệ máy đặt tên trong `MachineEndpoints`; `ControlLighting` và `ManageUsers`
đã có endpoint thật. Giữ `RoleCapabilityMatrixTests` và `CapabilityMatrixTests`, không cố định số capability trong tài liệu.

`LuxMapPolicies` nằm ở **`LuxMap.Shared`** từ BE-12a — chuyển từ
`LuxMap.Api` sang **`LuxMap.Shared`**: host tham chiếu module chứ không ngược lại, nên controller
trong module không thấy được hằng khai ở host.

> ⚠️ **Đây là quyết định KIẾN TRÚC, chưa được chốt ở cấp nhóm — đang chờ FW-00.**
> Hệ quả: khái niệm authorization rò vào `LuxMap.Shared`, mà `LuxMap.Persistence` và các assembly
> không-API cũng tham chiếu. Chấp nhận được **nếu** coi `Shared` là nơi chứa hằng liên-tầng — đúng
> vai trò nó đang giữ cho `ErrorCodes` và `PrefixedIds`. Nếu không chấp nhận thì đường đúng là **mỗi
> module tự khai tên policy của mình, host đăng ký khớp** — đổi được sau, chỉ là đổi ở nhiều chỗ
> hơn. Chốt ở FW-00 rồi hãy sửa; đừng để một ticket import quyết thay.

Ma trận vai trò nay nằm ở Contract **§2** (v1.7); drift 31 và D-14 là lịch sử.

**5. `CommuneFilter.Narrow` giờ có call site thật.**

Trước BE-12a nó không được gọi ở đâu trong `src/`. Nay gọi ở hai chỗ: tham số `?commune_id=` của
danh sách, và `commune_id` trong body khi tạo tài sản. Nó trả **403 nêu đúng xã bị từ chối**; query
filter một mình chỉ cho ra 200 rỗng, người dùng không hiểu vì sao.

⚠️ **Guard `SaveChanges` KHÔNG bao giờ nổ trên đường HTTP của BE-12a**, vì mọi lối ghi đã kiểm phạm
vi ở entry point trước. Đó là phân tầng đúng — nhưng nghĩa là **không thể** viết test HTTP cho guard
ở ticket này; test guard đi thẳng qua `DbContext`
(`The_write_guard_still_refuses_a_pole_for_a_foreign_commune_even_with_no_entry_point_check`).

**Trong import thì xã ngoài phạm vi là lỗi THEO DÒNG, không phải 403 cả request** — file là một mẻ,
một dòng sai không được vứt 499 dòng còn lại.

**6. `commune_id` lấy từ đâu — khác nhau theo bảng, và có lý do.**

| Bảng | Nguồn |
|---|---|
| `road_segment`, `electrical_cabinet`, `feeder`, `pole` | **BODY / file**, kiểm bằng `Narrow` |
| `fixture` | **Chép từ pole.** Client gửi cũng không đọc |

`fixture` chép xã từ pole ở server; luật feeder cùng xã và ngoại lệ tuyến liên xã: xem mục O-7.

**Parser CSV tự viết**, ở `LuxMap.Shared/Csv/` (144 dòng code, không thêm package). Xử lý BOM UTF-8,
CRLF, ô bọc nháy kép chứa dấu phẩy, và tự dò delimiter `,` / `;` bằng cách **chỉ đếm ký tự ngoài
nháy** — hai dấu phẩy trong `LINESTRING(...)` không được phép thắng phiếu. Đặt ở Shared vì nó không
kéo theo dependency nào, nên test chạy trong assembly **không cần DB và không cần Docker**.

**GeoJSON parse tay bằng `System.Text.Json`** cho `Point` và `LineString`: NTS lõi **không có
GeoJSON reader** (namespace `IO` chỉ có GML2, GML3, KML), và thêm `NetTopologySuite.IO.GeoJSON4STJ`
là thêm package.

> ⚠️ **`ImportGeoJsonAsync` phải là `async`, không được trả thẳng inner Task.** `JsonDocument` giữ
> bộ nhớ pooled mà mọi `JsonElement` trỏ vào; trả Task từ hàm không-async sẽ dispose document **trước
> khi** import đọc xong hàng. Đã gặp thật: 500 `INTERNAL_ERROR` khi nạp bộ mock.

> ⚠️ **`WKTReader` trả SRID 0, không phải 4326.** WKT không mang hệ toạ độ nên reader không có gì để
> đọc. Phải gán SRID **tường minh** trên mọi geometry rời `AssetGeometry`.

**Giới hạn upload 10 MB**, nhận qua `IFormFile`. Mặc định của framework không phải thứ ai cũng nhớ:
Kestrel `MaxRequestBodySize` = **30.000.000 byte (~28,6 MB)**, **thấp hơn** con số 128 MB của
`FormOptions.MultipartBodyLengthLimit` mà người ta hay trích; và form **value** bị chặn ở 4 MB, nên
gửi GeoJSON dưới dạng field sẽ vỡ ở một ngưỡng chẳng liên quan. Repo trước đó chưa cấu hình cái nào.

## Tám ràng buộc chốt ở BE-REVIEW-02 (18/09/2026)

**1. Mạch điện cùng xã, tuyến liên xã được phép: xem mục O-7 (FK ghép + lớp app trả 409 `CROSS_COMMUNE_REFERENCE`).**

**2. `DateTime` trên query string KHÔNG đi qua `UtcDateTimeConverter`.** Converter đó chỉ áp cho JSON.
Query binder trả `Kind=Unspecified` khi thiếu `Z`, và `.ToUniversalTime()` trên nó dịch theo múi giờ
máy chủ (đo được 7 giờ trên máy Asia/Saigon). Chuẩn hoá bằng `UtcNormalization.ToUtc` — Unspecified
= UTC, đúng Contract. Test `A_from_or_to_bound_without_a_Z_suffix…` chỉ đỏ trên máy không phải UTC,
đừng xoá vì thấy nó "luôn xanh" trên CI.

   ⚠️ **Hình dạng cũng phải chặn, không chỉ múi giờ.** Binder của framework đọc ngày theo văn hoá bất biến (kiểu Mỹ), nên
   `06/10/2026` thành **10/06**, trả 200, không lỗi (gặp ở BE-25 `night_of`; có sẵn ở `scheduled_from/to`, lux `from/to`).
   `IsoDateQueryModelBinderProvider` (`LuxMap.Api/Http`) chặn mọi `DateOnly`/`DateTime` trên query string không đúng ISO → 400,
   rồi giao lại binder cũ nên nghĩa không đổi. Tham số ngày mới **không cần làm gì** — chỉ đừng nhận ngày dưới dạng `string`
   rồi tự `DateTime.Parse`, như vậy là đi vòng qua chốt chặn. Canh bằng `A_bound_that_is_not_iso_8601_is_a_400_never_a_guess`.

**3. Một cột có MỘT bộ đèn đang dùng (ONE-FIXTURE, drift OF-1, 15/11/2026 — khôi phục D-11 sau MULTI-FIXTURE 11/11).** Giới hạn là
**UNIQUE partial `ux_fixture_pole_slot_active`** `(pole_id, slot WHERE removed_date IS NULL)` **+ `ck_fixture_active_slot`** (bộ đang dùng
ở slot 1), không phải đếm dòng: đếm dòng thì hai request đua nhau vẫn qua được, còn index thì không. `ck_fixture_slot` vẫn `1..2` vì slot 2
còn trên bộ **đã ngừng dùng** từ giai đoạn MULTI-FIXTURE — đừng siết nó về 1. Hằng số ở `FixtureSlots` (`MaxInService`, `MaxRecorded`);
service chọn slot qua `FixtureSlots.FirstFree` để trả 409 có thông điệp trước khi index phải từ chối; slot **không ra API**. Thay bóng =
**thay cả bộ**: ngừng dùng bộ cũ rồi ghi bộ mới; bộ có `removed_date` là lịch sử. CRUD trả 409 `POLE_HAS_ACTIVE_FIXTURE` ở bộ thứ hai,
import báo theo dòng. 🔴 **Mọi đường ghi `fixture` bằng SQL thô phải kèm `slot`** (cột `NOT NULL`, không default — `seed_mock_set.py`
đã làm). Hình dạng đọc của MULTI-FIXTURE (`fixtures[]`, `active_fixtures[]`, `fixture_count`) **giữ** để không phá FE, nay tối đa một bộ;
đọc bộ đang dùng vẫn `OrderBy(Slot)` thay vì `SingleOrDefault`, để nới giới hạn về sau không làm ném lỗi. Baseline neo vào bộ mới nhất
đang dùng (`FixtureSlots.NewestFirst`); MF-5 đóng vì chỉ còn một bộ.

**4. `removed_date >= install_date` và ngừng dùng đúng một lần.** CHECK
`ck_fixture_removed_after_install` ở DB; API trả 400 `VALIDATION_FAILED` nêu cả hai ngày; PUT lần hai
là 400 — `removed_date` là lịch sử thiết bị, không ghi đè.

**5. `pole_current_status.status_confidence` đã có CHECK hữu hạn 0..1** (`ck_pole_current_status_confidence_range`,
đóng drift 24). BE-15/BE-17 ghi vào bảng này phải qua nó; NaN/Infinity/42.5 giờ là 500 chứ không âm
thầm vào — hãy validate ở API trước cho ra 400.

**6. 403 có HAI mã.** `ROLE_FORBIDDEN` khi policy vai trò từ chối (`ForbiddenCodeResultHandler` ghi lý do
lên `HttpContext.Items`, trang status-code đọc lại); `COMMUNE_FORBIDDEN` chỉ cho địa bàn và cho claim
`["*"]` lệch vai trò. Đừng ném `COMMUNE_FORBIDDEN` cho việc không phải địa bàn.

**7b. Nạp bộ mock: dùng `scripts/seed_mock_set.py`, KHÔNG dùng endpoint import.**
Endpoint import nạp đúng dữ liệu nhưng **không giữ được ID của mock**: EF Core không bảo toàn thứ tự
`Add` khi database sinh khoá. FE tham chiếu ID mock nên script phải INSERT ID tường minh rồi `setval`
sequence trên vùng đã dùng (D-6, Contract §1.2). Canh kỳ vọng thứ tự bằng `PrefixedIdOrderingTests`, không dựa `AddRange`.

**7. Sequence dùng chung trong một lượt test:** xem `docs/agents/traps/testing.md`, mục bộ test tài sản; không chạy trên DB dev.

**8. Spec hợp nhất `docs/openapi/luxmap-v1.5.json` là file SINH.** Sinh bằng
`python3 docs/openapi/tools/gen_consolidated_spec.py` từ `luxmap-v1.json` (xuất từ code) — chạy lại
**sau mỗi lần** xuất `luxmap-v1.json`, rồi `npx @redocly/cli lint`. Không sửa tay cả hai.

## Ba bẫy chốt ở O-7 — FK ghép `(feeder_id, commune_id)` (21/09/2026)

`pole` trỏ tới `feeder` bằng **cả hai** cột, nên "mạch điện của cột nằm trong xã của cột" là **luật
của lược đồ**, không còn là một lượt gọi hàm phải nhớ. Migration `FeederCommuneCompositeFk`. FK đơn
cột `fk_pole_feeder_feeder_id` **bị thay thế**, không phải thêm chồng — hai FK chồng nhau sẽ làm
`details.constraint` của `409 ASSET_IN_USE` thành không đoán được.

**1. 🔴 `MATCH SIMPLE` là thứ giữ cho cột-không-có-mạch hợp lệ. ĐỪNG "siết" sang `MATCH FULL`.**

Luật FK ghép nullable: xem `docs/agents/traps/survey.md`, mục BE-15 P2c. Ở đây `feeder_id` null, `commune_id` không null vẫn hợp lệ.

⚠️ **Lý do ban đầu của quy tắc này đã đổi, quy tắc thì không.** Trước v1.6 nó tồn tại vì cột
`solar_all_in_one` không đấu vào mạch nào; đèn solar nay hết, nên **mọi cột rồi sẽ có feeder**.
Nhưng `feeder_id` vẫn nullable và vẫn phải nullable: cột mới tạo chưa gán mạch, và `PUT` thay thế
toàn phần vẫn xoá mạch được. `MATCH FULL` vẫn sẽ từ chối đúng những hàng đó. `MATCH FULL` đòi các cột phải null **cùng nhau**; vì
`commune_id` không bao giờ null, nó sẽ từ chối **mọi** cột không có mạch trong bảng, tức đa số.

Đây là loại sửa trông *đúng hơn* lúc review. Canh bằng
`A_pole_with_no_feeder_is_still_legal_even_though_its_commune_is_not_null`.

**2. 🔴 `ak_feeder_feeder_id_commune_id` TRÔNG thừa và KHÔNG thừa.**

`feeder_id` đã là khoá chính, nên unique trên `(feeder_id, commune_id)` tự nó chẳng thêm gì — và đó
đúng là lý do sẽ có người xoá nó đi như rác. Nó là **đích** của FK ghép: Postgres chỉ cho khoá ngoại
trỏ vào cột có ràng buộc unique. Xoá nó là kéo theo cả FK ghép.

**3. `segment_id` KHÔNG có khoá tương tự, và đó là cố ý.** `road_class = inter_commune` nghĩa là
đường chạy **giữa** các xã (BE-REVIEW-02 ràng buộc 1). Thêm "cho đối xứng" sẽ làm tuyến liên xã hợp
lệ trở thành không ghi được. Canh bằng `A_pole_may_still_sit_on_a_segment_owned_by_another_commune`.
`electrical_cabinet.segment_id` (tuyến nơi tủ đặt, CABINET-SEGMENT) theo cùng luật.

**Hai lớp, và cần cả hai — đừng bỏ lớp app vì "DB lo rồi".** `RequireFeederInCommuneAsync` vẫn chạy
trước và vẫn là thứ trả lời, vì FK một mình nổ ra `DbUpdateException` trần → middleware BE-04 trả
**500**. Cùng hình dạng `CommuneFilter.Narrow` chồng lên `CommuneWriteGuard`: thông điệp đọc được ở
trước, thứ không thể quên ở sau.

⚠️ **FK bắt được một ca mà tầng app CHƯA BAO GIỜ phủ:** đổi `commune_id` của **chính cột** trong khi
nó đang đấu vào một tủ điện. Lượt kiểm đọc xã của cột làm vế cố định nên không có gì kích hoạt. Hôm
nay không request nào hỏi được điều đó, nhưng đó là tính chất của controller tuần này chứ không phải
của dữ liệu.

⚠️ **Tác dụng phụ của alternate key: KHÔNG sửa được `commune_id` của `Feeder` đang track nữa.**
`Feeder.CommuneId` nay là **key property**, và EF Core cấm sửa key trên entity đang track: ném
`InvalidOperationException` từ `DetectChanges`, **trước** `CommuneWriteGuard`, nên ra **500** thay vì
403 `COMMUNE_FORBIDDEN`. **Dữ liệu không gặp rủi ro** — cả hai lớp đều từ chối. Cố ý **không** vá:
chuyển feeder sang xã khác vốn đã bị BE-12a cấm (nó kéo tủ điện ra khỏi các cột đang đấu vào, và không
còn lượt ghi nào bắt được), nên EF đang thực thi một luật nhóm đã chốt. Dịch lại lỗi thì phải bắt
`InvalidOperationException` quanh `SaveChanges` và khớp theo thông điệp có thể đổi khi nâng phiên bản
— bắt quá rộng một kiểu lỗi quá phổ biến, để làm đẹp thông điệp cho một thao tác không bao giờ được
phép thành công. Canh bằng `Changing_a_tracked_feeders_own_commune_is_refused_by_EF_before_the_guard_sees_it`
(`docs/agents/traps/commune-scope.md`, mục 1c).

⚠️ **Index đổi hình:** `ix_pole_feeder_id` → `ix_pole_feeder_id_commune_id`. Vẫn dẫn đầu bằng
`feeder_id` nên phục vụ được mọi truy vấn lọc theo feeder, và vì query filter BE-08 luôn nhét
`commune_id` vào `WHERE`, index ghép còn phủ tốt hơn. **`ix_pole_commune_id` KHÔNG bị drop** — đã soi
riêng lúc đọc migration, vì đây đúng là cái bẫy đã cắn ở BE-12a (xem `docs/agents/traps/migrations.md`, mục PARTIAL INDEX).

## Testbed dùng cùng mô hình tài sản

Bộ testbed FO-07 đăng ký như `RoadSegment` thật, không tạo thực thể riêng; cùng pipeline với dữ liệu khác,
phân biệt bằng `data_source` (`calibration_rig`, Contract §1.6). Controlled Reference Capture Set rời deliverable v1.4;
không dùng luật này để seed thêm khi D-R25 còn chờ.

## Bộ mock FO-26 — đã bàn giao

`mock-poles.geojson`, `mock-pole-detail.json`, `mock-faults.json`, `mock-work-orders.json`, `mock-iot-nodes.geojson`.

Bộ mock có 103 cột và **3 IoT node ở tủ điện** (`mocks/mock-iot-nodes.geojson`); seed bằng
`scripts/seed_mock_set.py`, giữ ID để demo khớp FE. Detail/runtime của `POLE-0047` còn theo mô hình NODE-047 cũ:
xem deviation tại `docs/contract-drift.md` (I-18 và BE-20), không dùng làm ngoại lệ cho IoT ở tủ.

> ✅ **`external_ref` — CHỐT 03/10/2026 (Mỹ, D-R10 đóng): mã VĨNH VIỄN do nhóm quản lý; mã kiểm kê của xã đi cột RIÊNG.**
>
> - Cột thực địa giữ mã hiện có `KS-<ngày>-<giờ chụp>` (114 cột Long Phước / Long Bình), tuyến giữ `osm-…`; bộ mock giữ
>   `pole_id` / `segment_id` của mock. **Không đổi tên, không ghi đè** `external_ref` sau khi đã nạp.
> - Mã kiểm kê của xã (nếu xã giao, ví dụ số sơn trên cột) vào cột **`inventory_code`** riêng — nullable, unique trong mỗi xã —
>   thêm bằng migration **khi xã thật sự giao**, ánh xạ bằng vị trí + người kiểm. **Không** dùng nó làm khoá import.
> - Khảo sát ảnh lần sau **phải dùng `scripts/photos_to_poles.py --existing`**: vị trí khớp thì dùng lại
>   `group.matched.external_ref`, không import lại cột cũ; ca mơ hồ đưa vào review. Sinh lại `KS-…` theo giờ ảnh mới sẽ tạo cột trùng.
> - Đường "xoá sạch nạp lại" cho cột thực địa còn mở tới khi **phiên khảo sát thực địa đầu tiên được xử lý** (`pole_observation`
>   trỏ vào `pole` bằng `Restrict`); quyết định này làm cho đường đó không còn cần thiết.

## POLE-NOTE — ghi chú cột (05/10/2026)

**Ghi chú đi qua bốn đường:** `PUT /assets/poles/{id}/note` (`EditPoleNotes`, kỹ sư + quản lý), form tạo
(`POST /assets/poles`, `note?`), form sửa (`PUT /assets/poles/{id}`) và import cột (cột `note` tuỳ chọn). Ở form sửa, `note`
là **trường duy nhất GIỮ NGUYÊN khi vắng** trong một `PUT` thay thế toàn phần (đọc bằng `PoleNoteInput.Read`, `JsonElement`):
đừng "sửa cho nhất quán" thành vắng = xoá — form cũ chưa có ô ghi chú sẽ xoá sạch ghi chú (cùng họ bẫy `feeder_id`). Ở import,
**ô trống cũng là giữ** — import không bao giờ xoá ghi chú; thay ghi chú khác nội dung thì `warnings[]` **trích nguyên văn cũ**,
vì không có lịch sử ghi chú nào khác để khôi phục. Canh bằng
`Replacing_the_pole_without_the_note_key_keeps_the_note` và
`The_import_overwrites_a_different_note_warning_with_the_old_text_and_never_clears_one`. Trường `JsonElement` mới trong request
phải thêm vào `JsonElementFieldSchemaFilter`, nếu không spec ra `{}` và FM-04 sinh `Any`.

**Ghi chú KHÔNG có tác giả riêng từ N-4 (06/10/2026).** Ai sửa — ghi chú hay bất cứ gì — là `updated_by` của cột.

## `updated_by` của tài sản — chỉ đóng dấu khi giá trị THẬT SỰ đổi (06/10/2026, drift N-4)

`pole`, `road_segment`, `feeder`, `fixture` implement `IUpdateStamped`; **mọi** đường ghi gọi `AssetStamp.Touch` **sau khi**
gán giá trị (sau `Add` với hàng mới). `Touch` đọc `Entry().State` — `Entry()` chạy dò thay đổi cho đúng entity đó — nên gán
lại giá trị bằng giá trị đang lưu thì hàng vẫn `Unchanged` và **không** đóng dấu. Hệ quả cho code mới:

- 🔴 **Không gán `UpdatedAt` trực tiếp** trên bốn bảng này. Chính phép gán đó làm hàng thành `Modified`, phá luật "nạp lại file
  y hệt không đổi gì" — và test so `updated_at` mới bắt được, test so dữ liệu thì không.
- Geometry đọc lại từ WKT là object mới mỗi lần, nhưng comparer của NTS so theo giá trị nên vẫn `Unchanged` — đã kiểm bằng
  test (`Re_importing_an_identical_file_changes_nothing_and_a_changed_row_names_the_importer`), đừng thêm so sánh tay.
- Import đếm `updated` / `unchanged` theo **giá trị trả về** của `Touch`, không đếm theo "khớp `external_ref`".
- `updated_by` là FK `Restrict` tới `app_user` trên **cả bốn bảng**: fixture test tạo tài khoản rồi để tài khoản đó ghi tài
  sản phải xoá **tài sản trước, tài khoản sau** (bài học PR #93). Script `copy_dev_to_supabase.py` chỉ chép tài khoản seed, nên
  hàng có `updated_by` là tài khoản khác sẽ vấp FK — cùng giới hạn đã có với `reported_by` / `created_by`.
- Chỉ người **gần nhất**. Cần lịch sử lượt nạp thì là bảng riêng (`asset_import`), không phải nới cột này.

## BE-31 — bảo hành và xuất CSV (12/10/2026)

**`warranty_status` có ĐÚNG MỘT định nghĩa: `WarrantyWindow` (`LuxMap.Shared/Contracts/Warranty`).** Mọi bề mặt đọc tính
bằng `WarrantyWindow.Classify` **sau** truy vấn (`AssetCrudService.WithWarranty`, `MapQueryService`, `PoleDetailService`),
không viết lại luật trong projection SQL. Luật SQL cho **lọc** của `/statistics/warranty` và `/statistics/asset-warranty` nằm chung ở `WarrantyStatusFilter`: nó lọc
trên `window.Today` / `window.LastExpiringDay`, không tự tính ngày, và `WarrantyTests.The_status_filter_agrees_with_the_one_definition_on_every_edge`
đối chiếu từng dòng trả về với `Classify` trên cả năm mép. Lấy "hôm nay" qua `WarrantyCalendar` — múi giờ đọc từ chính
`WorkOrders:Agenda:TimeZone`, đừng khai khoá múi giờ thứ hai.

Trong RFW-4, báo cáo `/statistics/asset-warranty` chiếu cờ bộ đèn có `warranty_expiry = install_date` từ SQL và loại
các dòng đó khỏi bốn nhóm ngày của `WarrantyWindow`. Dùng chung cờ cho danh sách, số đếm và filter, kể cả khi nhiều bộ có
cùng ngày hết hạn. Tủ và node luôn đi qua `WarrantyWindow`. Giữ `AssetWarrantyStatus` riêng để enum kiểm kê và báo cáo BE-31
vẫn có bốn trạng thái cũ.

`ActiveFixture.WarrantyStatus` và `PoleMapFixture.WarrantyStatus` **mặc định `unknown`**, vì chúng được gán sau truy vấn: đường
đọc mới nào quên gán thì ra `unknown` — sai nhưng an toàn — chứ không ra `active`. Đừng đổi mặc định.

🔴 **Hai `ProducesResponseType` cùng một mã trạng thái: cái SAU THAY cái trước, không gộp.** Khai
`[ProducesResponseType<T>(200, "application/json")]` rồi `[ProducesResponseType<string>(200, "text/csv")]` làm schema `T` **biến
khỏi spec** (gặp thật: `FixtureStatusStatistics` và ba schema nữa mất), mà build, test và lint đều xanh. Action trả thêm CSV
gắn `[CsvExport]`; `CsvExportOperationFilter` thêm `text/csv` bên cạnh JSON. So spec theo **ngữ nghĩa** (path/schema đổi gì),
đừng chỉ đọc số dòng diff.

**CSV đi qua đúng một đường: `CsvExport.Write`**, tuần tự hoá từng dòng bằng chính `LuxMapJsonOptions` rồi đọc ô ra — nên tên
cột, enum, ngày, `null` viết y như JSON. Dòng phải **phẳng** (ô object/array → ném lỗi). Báo cáo mới cần CSV thì trả record
phẳng và gọi nó, đừng tự format. `GetTypeInfo` cần options đã có resolver: `Write` khoá options trước (`MakeReadOnly`) — gặp
thật ở test đơn vị, đỏ hay xanh tuỳ test nào chạy trước.

Trường mới trong properties bản đồ phải cập nhật schema viết tay: xem `docs/agents/traps/iot-lighting.md`, mục BE-14b (kể cả `warranty_status`).

**DEVICE-WARRANTY (10/12/2026, SELF-SIGNED):** tủ và node có `warranty_expiry` nullable, trạng thái tính sau query bằng
`WarrantyCalendar` / `WarrantyWindow`. PUT inventory vắng giữ, null xoá (`OptionalJson.Date` kiểm trước lookup); import trống / thiếu cột giữ.
Workbook `Tủ điện`: ngày ở trước `action`, delete bỏ qua ngày. Node Excel chỉ đổi serial ở cột ngày; text sai phải lỗi dòng.
Đăng ký lại node có ngày khác phải SaveChanges **và commit transaction** trước trả lời; chỉ đóng dấu `updated_at` khi thật sự đổi.
Ngày không đổi thì **không** commit: đường node-có-sẵn của `RegisterNodeAsync` trước nay rollback, kể cả phần sửa tuyến gateway.
Khoá node trước feeder khi ghi hạn của node có sẵn; đọc lại liên kết sau khoá, đổi chủ giữa hai lượt → conflict để retry, không lấy khoá ngược.
Danh sách gộp chỉ bộ đèn đang dùng, mọi tủ, mọi node kể cả đã tháo; mặc định mọi nguồn, counts tách nguồn và bỏ qua bộ lọc status / asset_kind.
Endpoint BE-31 cũ vẫn loại calibration_rig mặc định và vẫn liệt kê cột không bóng. Ngưỡng mặc định chung giữ 90 ngày.
Không thêm bảo hành tủ/node vào map, diagnostics list hoặc sync bundle.

## CABINET — trụ điện tổng là tài sản, IoT là thiết bị gắn lên trụ (07/10/2026, drift CAB-1…CAB-8)

**CAB-MN-1…4 (14/11/2026): một tủ có 0..n IoT node.** `ICabinetDeviceLookup.DevicesAsync` trả danh sách node
cho mỗi tủ, không dictionary tủ → một node (nhiều node sẽ đụng khóa). List / detail / map thêm `iot_node_ids[]`
có thứ tự `created_at, length(node_id), node_id`; `iot_node_id` cũ là phần tử đầu hoặc null, không phải node chính.

**Toạ độ thuộc `electrical_cabinet`, không thuộc `iot_node` nữa** — `iot_node.geom` đã bỏ. Mọi chỗ cần vị trí thiết bị
(bản đồ, IOT-11 sinh `node_offline` / `runtime_decline` với `location` = toạ độ tủ theo I-9) phải join trụ qua
`iot_node.cabinet_id`. Lọc bbox thì `ST_Intersects` trên **`electrical_cabinet.geom` trần** (`MapQueryService.IotNodeQuery`),
canh bằng `MapQueryPlanTests.The_device_and_cabinet_bbox_queries_can_ride_the_cabinet_gist_index`.

🔴 **Bốn ràng buộc chỉ có ở DB, EF không biết** (`CabinetConstraints`, raw SQL trong `AddElectricalCabinet`): hai unique đích
`(feeder_id, cabinet_id)`, `(node_id, cabinet_id)` và hai FK rơ-le-cùng-trụ của CAB-4. Lý do: mỗi đích
chứa một cột người ta sửa được; khai `HasAlternateKey` là biến cột đó thành key property và EF ném ngay trong
`DetectChanges` (cùng bẫy `Feeder.CommuneId` của O-7), còn alternate key trên cột nullable thì EF không cho. Hệ quả:
**snapshot không thấy chúng, migration sau không tự dựng lại, và không ai biết khi một cái mất** — chỉ
`CabinetTests.Every_database_only_cabinet_constraint_exists` biết. Gộp/squash migration thì phải chép khối SQL đó theo.

- **Viết `feeder_control` thì `cabinet_id` phải là trụ của CẢ thiết bị lẫn feeder** — gắn feeder vào trụ trước. Hệ quả ngược:
  feeder đang có rơ-le **không đổi trụ / tháo trụ được**, thiết bị đang có rơ-le không chuyển trụ được (FK `NO ACTION`).
  Service trả 409 `ASSET_IN_USE`; import báo lỗi theo dòng — **phải** bắt ở bước kiểm, FK ở bước ghi làm hỏng cả mẻ (500).
- **Assets không thấy `iot_node` / `feeder_control`** (IOT tham chiếu Assets, không ngược lại): hỏi qua port
  **`ICabinetDeviceLookup`** (IOT hiện thực), khuôn `IActiveWorkOrderLookup`. Đừng thêm project reference, đừng
  `SqlQuery` thẳng bảng của IOT từ Assets.
- **`PUT /assets/feeders/{id}`: `cabinet_id` vắng = GIỮ** — ngoại lệ thứ hai của thay thế toàn phần, cùng khuôn `note` của cột.
  Import feeder: ô trống / thiếu cột = giữ, import không bao giờ tháo trụ. Đừng "sửa cho nhất quán" với `feeder_id` của cột.
- **Teardown xoá `feeder_control` → `iot_node` → `feeder` → `electrical_cabinet`** (tất cả `Restrict`). Fixture tài sản đã làm;
  fixture mới tạo thiết bị phải theo.
- Trụ có thể `field`, **kể cả khi đang mang thiết bị** — luật CAB-5 đã **gỡ** (Mỹ, 07/10/2026, migration
  `DropFieldCabinetRule`), canh bằng `A_cabinet_carrying_a_device_may_become_field_data`. Thiết bị thì không bao giờ `field`
  (`ck_iot_node_data_source_not_field` giữ nguyên); mở rộng nó là quyết định phạm vi (lắp IoT ngoài xã), không phải sửa lỗi.

## TOPO-INFER — nhãn nguồn gốc topology (07/10/2026, drift TI-1…TI-6)

Topology ngoài thực địa là **suy luận công khai**: `pole.feeder_source` và `feeder.cabinet_source` (`verified | inferred`), mỗi
nhãn **null đúng khi quan hệ null** (`ck_pole_feeder_source_matches_feeder`, `ck_feeder_cabinet_source_matches_cabinet`).

- 🔴 **Mọi đường ghi `pole.feeder_id` / `feeder.cabinet_id` đi qua `TopologyLink`** (`Resolve` rồi `ApplyPoleFeeder` /
  `ApplyFeederCabinet`). Đó là chỗ DUY NHẤT có luật TI-2 (vắng + quan hệ không đổi → giữ; đổi → `inferred`; `null` / sai kiểu /
  nhãn không quan hệ → 400) và chỗ **ghi theo cặp**: EF chỉ ghi cột đổi so với snapshot, nên hai lượt xen nhau (A xác minh F1,
  B chuyển sang F2) sẽ để lại `(F2, verified)` — cặp không ai khẳng định. `Apply*` đánh dấu cả hai cột khi một trong hai đổi,
  và **không** đánh dấu gì khi cả hai giữ nguyên (giữ luật N-4: nạp lại file y hệt không đóng dấu). Canh bằng
  `Interleaved_writers_never_leave_a_pair_nobody_asserted`. Gán `FeederId` / `CabinetId` trực tiếp trong code mới là mở lại lỗ đó.
- **Không đường nào tự nhận `verified`.** Backfill, seed, mặc định đều `inferred`. Fixture test gán quan hệ phải kèm nhãn (CHECK).
- **Import: ô trống = vắng.** GeoJSON object / mảng ở ô nhãn phải là lỗi dòng — `GeoJsonImportRow` đọc chúng thành `null`, tức
  "trống", nên cột có nghĩa "trống = giữ" phải hỏi `IImportRow.IsNonScalar` trước (`ImportRowReader.Label`).
- **`GET /map/cabinets/{id}/topology`** (`CabinetTopologyService`): sơ đồ **logic**, thứ tự dọc đường bằng `LengthIndexedLine`
  trên 4326 — **chỉ thứ tự, không bao giờ khoảng cách**. Hình học tuyến đọc **bỏ query filter** (tuyến `inter_commune` có thể
  thuộc xã khác, cùng lý lẽ WO-12); bỏ `IgnoreQueryFilters` thì tra cứu trượt và ra 500. Cạnh đầu lấy nhãn **thấp hơn** của hai
  quan hệ. `verified` của cột nghĩa là "cột thuộc mạch này", **không** phải cạnh đó là dây thật.
- Chưa làm (ticket riêng): chặn trộn cột `field` với trụ không-`field` (phải kiểm ở ba đường), script đề xuất quan hệ suy luận.

## COMMUNE-BBOX — khung bản đồ của xã (14/10/2026, drift CB-1…CB-6)

- **bbox là KHUNG NHÌN, không phải ranh giới.** Đừng dùng nó để lọc, ẩn hay từ chối tài sản, và đừng suy `commune_id` từ nó: phân quyền
  vẫn một nguồn là cột `commune_id` (`CLAUDE.md`, mục Phạm vi xã). Ranh giới thật (polygon) ở mục COMMUNE-BOUNDARY bên dưới.
- Bốn cột `bbox_*` trên `administrative_unit` đọc/ghi qua **`GetBbox()` / `SetBbox()`** (EF không dịch được — đọc sau truy vấn). Trung điểm
  (`center`) và khung gộp (`CommuneBbox.Union`) **tính lúc đọc, không lưu**.
- `/admin/communes` nằm ở **module Admin** (nay tham chiếu Persistence). `AdministrativeUnit` không bị lọc theo xã — capability
  `ManageCommunes` là thứ duy nhất giữ endpoint cho Quản trị.
- `PUT /admin/communes/{id}` dùng **`[JsonRequired]`** để cả hai khoá bắt buộc mà `bbox` vẫn nhận `null` — khác khuôn `JsonElement` của
  `feeder_id` / `note`, vì `bbox` là object có schema riêng. Gỡ `[JsonRequired]` thì form thiếu khoá sẽ xoá khung (canh bằng
  `Put_needs_both_keys_and_an_explicit_null_clears_the_frame`).
- Test tạo xã đặt tên tiền tố `bbox-test-` và tài khoản riêng; teardown xoá **tài khoản trước, xã sau** (`app_user_commune` giữ xã).
- 🔴 **`AccountTestFactory.DeleteTestAccountsAsync()` xoá MỌI tài khoản tiền tố `acct-`, và `AccountAdminTests` gọi nó sau MỖI test.**
  Class khác dùng chung tiền tố hay gọi chung hàm đó sẽ xoá tài khoản của nhau khi chạy song song → test đỏ ngẫu nhiên và
  `40P01 deadlock` ở teardown (chạy riêng từng class có thể che race). Class mới: **tiền tố riêng** (`cbx-`)
  và chỉ xoá tiền tố đó. Cũng đừng assert **tổng số** xã / tài khoản — class khác tạo cùng lúc; kiểm theo id hoặc tên.

## COMMUNE-BOUNDARY — ranh giới xã (13/11/2026, drift CBD-1…CBD-6; thành chốt chặn 26/11/2026, CBG-1…CBG-11)

- **Ranh giới LÀ chốt chặn khi ghi tài sản dạng điểm** (COMMUNE-BOUNDARY-GUARD, sửa CBD-1): `pole` và `electrical_cabinet` phải
  nằm trong ranh giới xã của **chính nó**. Xã chưa có ranh giới → 400 `VALIDATION_FAILED`, `reason = COMMUNE_BOUNDARY_MISSING`;
  ngoài biên → `OUTSIDE_COMMUNE_BOUNDARY`. Dung sai 0 m, điểm trên biên là trong (`Covers`, không `Contains`). Tuyến và feeder
  **không** kiểm (`inter_commune` được băng qua nhiều xã) và **không** suy `commune_id` từ ranh giới. Muốn suy xã cho sự cố không
  cột (phần còn lại của Q17) vẫn là quyết định riêng — đổi BE-18 quy tắc 2.
- **Một luật duy nhất:** `CommuneBoundary.Verdict` (`LuxMap.Persistence`). CRUD đọc ranh giới theo PK rồi gọi hàm thuần; import
  đọc **một truy vấn** cho cả file (dưới `FOR SHARE`) rồi gọi cùng hàm. Không `HasDbFunction`, không `ST_Covers` trong SQL,
  không GIST index — predicate chỉ chạy trên hàng đã lấy theo khoá chính, không quét không gian.
- **Chỉ kiểm khi toạ độ đổi**: tạo mới luôn kiểm; `PUT` chỉ kiểm khi `X` hoặc `Y` khác (khuôn `PoleRelocation.Measured.Unchanged`,
  không `Equals`). Cột `geom = null` không kiểm, kể cả ở xã chưa có ranh giới. Sửa ghi chú / bóng / mạch của cột cũ đang lệch mà
  gửi lại đúng toạ độ vẫn được.
- **Thứ tự:** các 409 hiện có trước (`POLE_OFF_SEGMENT` khi dời cột / GPS verify, `CROSS_COMMUNE_REFERENCE` khi feeder khác xã),
  ranh giới 400 sau. Import: lỗi theo dòng — cột `geom_wkt` khi ngoài, `commune_id` khi xã thiếu ranh giới; dòng trong vẫn ghi.
- **Khoá:** import và dời cột lấy `FOR SHARE` trên `administrative_unit` (import một lần cho mỗi loại tài sản trong file — workbook
  dùng lại planner nên mỗi sheet một lần; id sắp xếp);
  `PUT /admin/communes/{id}/boundary` **không** khoá tường minh: câu `UPDATE` tự giữ `FOR NO KEY UPDATE` tới commit, xung đột với `FOR SHARE` — thêm `SELECT … FOR UPDATE` là chốt thừa, phá đi test vẫn xanh. Không giữ khoá qua stream upload hay chạy model.
- Fixture dùng chung phải đặt ranh giới (`AssetImportFixture.TestArea`); test cần "ngoài" / "thiếu ranh giới" **tự tạo xã riêng**
  (`docs/agents/traps/testing.md`).
- 🔴 **`GET /map/communes` tự áp phạm vi.** `AdministrativeUnit` không có query filter, mà `CommuneFilter.Narrow` trả `null` nghĩa là
  "để query filter lo" — trên bảng này `null` thành **mọi xã**. `CommuneLayerService` luôn giới hạn caller không system-wide vào id
  trong claim (claim rỗng → không gì). Canh bằng `A_manager_gets_only_the_outlines_of_their_own_communes` và
  `An_empty_scope_gets_no_outlines_not_all_of_them` (token ký đúng, không claim xã) — cả hai đã phá thử.
- Đọc GeoJSON polygon bằng **`CommuneBoundaryReader`** (Admin), không thêm package GeoJSON — cùng lý do `AssetGeometry`. Polygon đơn bọc
  thành MultiPolygon, SRID gắn tường minh, hợp lệ kiểm bằng `IsValidOp` (lý do lỗi trả về FE) và DB CHECK `ST_IsValid`.
  Vị trí nhận 2 hoặc 3 số (độ cao bị bỏ); đừng nới thành "bỏ qua phần thừa" — `[lng, lat, null]` phải là 400 (Codex review 13/11).
- `/auth/me` và `/admin/communes` vẫn đọc cả entity, nên polygon được kéo theo dù không trả ra. Vài xã × vài trăm đỉnh thì không đáng kể;
  nếu số xã lớn lên, chiếu cột (`Select`) ở hai chỗ đó.
- Test dùng tiền tố riêng `bnd-test-` (xã) và `bnd-` (tài khoản). Tài khoản không phải admin chỉ giữ **một** xã (ACCT-1).

## POLE-LOCATION — dời cột (14/10/2026, drift PL-1…PL-5)

- **Ngưỡng hành lang có ĐÚNG MỘT nguồn: `SurveyProcessing:RouteCorridorM`.** Assets hỏi qua port **`ISurveyCorridor`** (Survey hiện thực,
  khuôn `ICabinetDeviceLookup`) — đừng khai hằng 25 hay option thứ hai ở Assets: cột dời quá ngưỡng của khảo sát sẽ **âm thầm** rơi khỏi
  mọi sweep sau (`SurveyChainageQuery.Poles` lọc theo đúng ngưỡng đó), không lỗi nào báo.
- **Khoảng cách tới tuyến đọc `RoadSegment` BỎ query filter** — tuyến `inter_commune` có thể thuộc xã người gọi không thấy (cùng lý lẽ
  WO-12, TOPO-INFER). Chỉ một `double` rời truy vấn. Bỏ `IgnoreQueryFilters` → 500 (`The_corridor_is_measured_from_a_segment_owned_by_another_commune`).
- **`Pole` KHÔNG phải `IAudited`**: audit `relocated` do service ghi chủ động, guard không ép. Làm `Pole` thành `IAudited` sẽ bắt **mọi**
  đường ghi cột (form, import, ghi chú, sync, seeder, fixture) kèm audit — quyết định riêng. Hệ quả: sửa `geom` qua form đầy đủ / import chưa có vết.
- Thứ tự: kiểm có cột **qua filter** (404) → `FOR UPDATE` → đọc lại → đo → `AssetStamp.Touch` (không đổi ⇒ không audit). Rollback
  `AuditPoleRelocation`: xem `docs/agents/traps/migrations.md`, mục Rollback dựng lại CHECK cũ.

## POLE-SEGMENT-NULL — ghi cột chưa tuyến (PR 2e)

- **`UpdatePoleRequest.SegmentId` là `JsonElement`, không phải `string?` + `[Required]`.** `[Required]` từ chối `null`, mà `null` là cách DUY NHẤT tháo cột khỏi tuyến; còn đọc khoá vắng như `null` sẽ để
  một form cũ lặng lẽ tháo tuyến của cả cột. Mẫu giống `SetPoleFeederRequest.feeder_id`: đọc qua `ReadSegmentId()` ở ĐẦU service (400 trước mọi tra cứu), schema OpenAPI do `JsonElementFieldSchemaFilter`
  khai `nullable` + giữ trong `required`. `CreatePoleRequest.SegmentId` là `string?` tuỳ chọn: vắng/`null` ⇒ chưa tuyến, chuỗi rỗng/trắng ⇒ 400 (đừng "chuẩn hoá" thành `null`).
- **Import:** `segment_external_ref` không còn trong `RequiredColumns(Poles)`. Ô trống/vắng ⇒ cột MỚI chưa tuyến, cột ĐÃ CÓ giữ tuyến (chỉ `PUT … null` tháo); mã điền mà không khớp vẫn là lỗi dòng qua `Resolve`
  — đừng đổi chỗ đó để "tha" cho mã sai. `required: false` của `Resolve` chỉ nói ô được phép trống, không nói mã sai được phép qua.
- **Bộ lọc `unassigned_segment`** áp trước `CountAsync` và phân trang (`ListAsync` nhận `Expression<Func<TEntity,bool>>? filter`); `false` là không lọc, không phải "chỉ cột đã có tuyến". Khác `feeders/poles?unassigned=true` (chưa gán MẠCH).


## POLE-GEOM-NULL — cột chưa có GPS (PR 2a, 10/11/2026)

- **`Pole.Geom` là `Point?`.** `geom IS NULL` = cột mới có trong sổ sách. Không bao giờ điền toạ độ giả để "cho chạy".
  Cột đã có GPS **không** quay về null (GN-2) — nhiều chốt chặn dựa vào điều này nên không cần khoá (xem `citizen.md`).
- **Hai cách hỏng khác nhau.** Ở C#, `pole.Geom.X` của null là 500. Ở SQL / LINQ dịch sang SQL, `ST_Y(NULL)`, `ST_Intersects(NULL, …)`,
  `ST_Distance(NULL, …)` trả NULL: predicate thành "không khớp" (hàng **lặng lẽ rơi**), còn projection vào `double` thì ném lúc
  materialize. Projection phải ghi rõ `pole.Geom == null ? null : …`; `SpatialFunctions.DistanceMeters(pole.Geom!, …)` chỉ sau khi đã lọc `Geom != null`.
- **Chỗ cố ý để rơi** (G-7, GN-11): `GET /map/poles` theo bbox, `SurveyChainageQuery.Poles`, `RequirePolesInCorridorAsync` (cột chưa GPS
  không thể "lệch tuyến"). Mỗi chỗ có test trồng cột null — đừng "sửa" bằng `COALESCE`.
- **`PUT …/location` lần đầu** (G-2, GN-9): `moved_m: null`, audit `relocated` với `before: null`. Hành lang của tuyến **vẫn đo** nếu cột có tuyến
  — nó đo tới tuyến, không tới vị trí cũ, nên "chưa có vị trí cũ" không phải lý do bỏ qua.
- **PR 2b đã bật writer.** `CreatePoleRequest.GeomWkt` là `string?` tuỳ chọn (vắng / `null` ⇒ chưa GPS; `""`, `"  "`, WKT sai ⇒ 400 — đừng "chuẩn hoá" chuỗi trắng thành null).
  `UpdatePoleRequest.GeomWkt` **không** `[Required]` nữa vì quy tắc phụ thuộc cột đang lưu (GN-2): kiểm trong `UpdatePoleAsync`, không ở DataAnnotations.
- **Import: "rỗng" ≠ "sai".** `IImportRow.GeometryIsEmpty` chỉ true cho ô CSV trắng / thiếu cột hoặc GeoJSON `geometry` vắng / `null`. `geometry` là chuỗi, mảng, số vẫn không rỗng ⇒ lỗi dòng.
  `ImportGeoJsonAsync` KHÔNG được ép mọi giá trị không-object về null nữa (đó chính là lỗi "object / array bị đọc thành rỗng" từng gặp ở `segment_external_ref`).
  Cột đã có + ô trống ⇒ giữ vị trí; chỉ cột MỚI nhận null.
- `AssetGeometry.TryReadWkt` phải bắt `NetTopologySuite.IO.ParseException` (WKT `POINT(abc)`); thiếu nó là 500, và chốt "sai không phải rỗng" ở trên thành vô nghĩa.
- Bộ lọc `missing_location` đi cùng `unassigned_segment` trong **một** `Expression` (AND) áp trước `CountAsync` — đừng gọi `ListAsync` hai lần.

## ROAD-SEGMENT-GEOM-NULL — tuyến chưa có hình (PR 2a + 2b, 11/11/2026)

- **`RoadSegment.Geom` là `LineString?`.** `geom IS NULL` = tuyến mới có trong sổ sách (RG-1). Không bao giờ nối cột đầu–cuối, tâm xã hay hình suy ra cho "chạy được".
  Tuyến đã có hình **không** quay về null (RG-2) — nhiều chốt chặn dựa vào đây. Từ 2b POST / PUT / import nhận tuyến chưa hình (bên dưới); ở 2a hàng null chỉ có khi ghi thẳng DB.
- **Hai cách hỏng, y như cột chưa GPS (mục POLE-GEOM-NULL) — nhưng ở đây còn một cách thứ ba.** C# đọc `.Coordinates` / `.StartPoint` / `new LengthIndexedLine(null)` / `EqualsExact` của null ⇒ **500**.
  `ST_Intersects(NULL, …)` ⇒ hàng **rơi**. `ST_Distance(NULL, …)` ⇒ NULL: **đưa vào `double` thì ném lúc materialize** (500), đưa vào `ORDER BY` / `lead()` thì **lọt qua** và NULL xếp cuối. Chỗ đo khoảng cách phải
  lọc `segment.Geom != null` **trước** (`SpatialFunctions.DistanceMeters(segment.Geom!, …)`), không tin SQL tự rơi.
- **Chỗ CỐ Ý để rơi, đừng `COALESCE`** (RG-4): `GET /map/segments` (bbox không chọn được thứ không có vị trí; tuyến chưa hình đi qua `GET /assets/segments?missing_geometry=` ở 2b, và qua bundle); `SurveyChainageQuery.Gps` / `.Poles`
  — xem `survey.md`, đó là chỗ **xanh giả** nếu chốt `POST /sweeps` bị bỏ. Mỗi chỗ có test trồng tuyến null.
- **`has_geometry` tính lúc đọc** (`segment.Geom != null` trong `SegmentRow`), như `FeederListItem.HasGeometry`. Không thêm cột lưu: hai nơi giữ một sự thật thì lệch nhau.
- **Gắn hình lần đầu là "đổi hình"** (`rerouted = old is null || !old.EqualsExact(new)`): hành lang 25 m (ASSET-SEG-2) đo mọi cột **có GPS** của tuyến. Đây là lưới an toàn của RG-11 — `PUT …/location` trên tuyến chưa hình
  **không đo** (`SetPoleLocationAsync` lọc `segment.Geom != null` rồi `SingleOrDefaultAsync`, `offSegment` null, audit `segment_distance_m: null`). Ép `rerouted = false` khi hình cũ null là lỗi im lặng: cột lệch lọt qua mãi mãi.
  FE cần biết: 409 `POLE_OFF_SEGMENT` có thể tới ở bước **vẽ tuyến**, kèm `pole_ids`.
- **`length_m` không bị tính lại khi vẽ lần đầu** (bẫy 4 của `spatial-map.md`); `SpatialFunctions` ghi rõ `segment.geom` nay nullable.
- **`length_m` nullable, và chỉ được null khi chưa có hình** (ASSET-SEGMENT-LENGTH-NULL, đảo RG-3). Luật "có hình ⇒ có `length_m` ≥ 1" nằm ở **service**, không ở CHECK DB: `RequireLengthWhenDrawn` (POST / PUT, kiểm trên hình SẼ LƯU) và kiểm dòng
  trong `PlanSegmentsAsync` (import; ô `length_m` trống **giữ** số đang lưu, như ô `geom_wkt` trống giữ hình). Đường ghi mới vào `road_segment` phải gọi cùng luật. Đọc `RoadSegment.LengthM` là `int?`: dịch `?? 0` thành "dài 0 m" là
  số bịa — `SweepCoverage` đã coi null là "độ dài chưa biết, giữ mọi khoảng trống"; `SurveyChainageQuery` tính từ hình nên không đụng. Migration `RoadSegmentLengthNullable`: `Down()` từ chối khi còn `length_m IS NULL` (EF sinh
  `defaultValue: 0` — phải thay, không để nó bịa số).
- **Migration** `RoadSegmentGeomNullable`: `Up()` một `AlterColumn`, **không** Drop/CreateIndex trên `ix_road_segment_geom` (GIST nhận NULL). `Down()` từ chối khi còn `geom IS NULL` (RG-14): đó cũng là lý do **binary cũ không chạy được**
  với hàng null (`required LineString`) — vẽ hoặc xoá hết tuyến chưa hình trước khi triển khai lại bản cũ.
- **Writer (2b) — ba chỗ dễ sai, cả ba im lặng.**
  1. **`UpdateSegmentRequest.GeomWkt` không còn `[Required]`** — luật "tuyến đã có hình thì bắt buộc" nằm trong `UpdateSegmentAsync` vì nó phụ thuộc hình đang lưu (như `UpdatePoleRequest`). Thêm lại `[Required]` sẽ chặn luôn việc giữ tuyến chưa hình;
     bỏ nhánh 400 ở service thì một form cũ gửi thiếu `geom_wkt` **xoá hình** của tuyến đã vẽ. `Read<LineString>` chạy TRƯỚC mọi phép gán (400 không được để lại entity đang track bị sửa dở).
  2. **Import: ô trống KHÔNG được ghi đè hình** của tuyến đã có (`if (geometry is not null) segment.Geom = geometry`). Bản "gán thẳng" trông đúng, và test import một-lượt vẫn xanh — chỉ lượt nạp lại mới xoá hình.
     Dùng `OptionalGeometry` (rỗng ⇒ null, sai ⇒ lỗi dòng) chứ không phải `Geometry` (rỗng ⇒ lỗi dòng). Import **không đo hành lang** khi vẽ lần đầu — không import nào đo khi đổi hình; chỉ `PUT` có ASSET-SEG-2.
  3. **`rerouted = geometry is not null && (segment.Geom is null || !EqualsExact)`.** Vế `geometry is not null` không có test nào bắt được: tuyến chưa hình nhận `pole_ids` mà không có hình, nếu `rerouted` = true thì `RequirePolesInCorridorAsync` chạy với đường `null` và SQL trả NULL
     (≠ ném) nên đếm 0 — **xanh giả**. Giữ vế đó vì lý do "đừng dựa vào NULL của SQL", không phải vì test. Phá thử: bỏ nó ⇒ 8/8 test vẫn xanh (đã đo).
- **`missing_geometry` lọc bằng MỘT `Expression` trước `CountAsync`** (`ListAsync` nhận `filter`), cùng khuôn `missing_location`; lọc sau phân trang thì `total` sai.

## ASSET-SEGMENT-POLES — tập cột trên tuyến (09/11/2026, drift ASSET-SEG-1)

- `pole_ids` **không có thứ tự**; vắng ≠ `[]` ≠ `null`: PUT vắng giữ, `[]` bỏ cột thấy được, null lỗi 400.
  Đọc qua `ReadPoleIds()` trước DB; không bỏ query filter để bỏ cột của xã người gọi không thấy.
- `ReplaceSegmentPolesAsync` là nơi chung cho POST/PUT: đọc ID qua filter → khóa pole theo ID cố định → đọc lại
  (lượt trước chỉ projection ID, tránh entity track cũ) → kiểm toàn bộ → đổi navigation / FK → `Touch` chỉ cột đổi.
  Transaction tường minh bao cả khóa và **một** SaveChanges. PUT có tập cột khóa tuyến trước để serialize hai lần thay thế cùng tuyến.
  POST dùng navigation `Pole.Segment` hiện có để EF truyền ID tuyến sinh ở DB, không save tuyến riêng để lấy ID.
- Có **hai đường ghi `pole.segment_id`**: segment API mới chặn cột thuộc tuyến khác và kiểm khác xã chỉ lúc gán mới;
  pole CRUD cũ giữ hành vi cũ, chưa áp hai luật này. Không âm thầm sửa đường cũ trong ticket khác.
  `Pole` chưa implement `IAudited`; giữ nguyên không `Touch`, không sinh audit thừa.
- **Đổi `geom` của tuyến đo hành lang SAU `SaveChanges`, trong transaction (drift ASSET-SEG-2).** `RequirePolesInCorridorAsync`
  đếm cột lệch **bỏ query filter** (cột xã khác trên tuyến `inter_commune` chính là ca cần bắt), nhưng liệt kê ID **qua filter**
  — đừng gộp hai truy vấn thành một: hoặc mất cột ẩn (xanh giả), hoặc lộ ID xã khác. Vì đo sau khi ghi nên `UpdateSegmentAsync`
  **luôn** mở transaction, kể cả khi vắng `pole_ids`; bỏ transaction là 409 trả về nhưng tuyến đã lưu.
  Chỉ đo khi hình học **thật sự đổi** (`EqualsExact`): đo mọi PUT sẽ khoá việc đổi tên những tuyến có cột lệch sẵn.

## ASSET-PHOTOS — gallery và khoá quota

Upload/hide PAP/CAP lấy cùng khoá cha sau lookup có scope; **không** giữ khoá khi decode hoặc ghi storage.
Đọc lại cha/scope/nguồn sau khoá; replay ưu tiên trước quota. Ảnh giữ snapshot nguồn lúc upload;
đổi data_source cha/import/dời cột không sửa ảnh. Không đặt IAudited lên cha chỉ để audit ảnh.
List/gallery dùng `created_at, length(photo_id), photo_id`, bỏ ảnh ẩn; bìa = ảnh `is_cover`, không có thì ảnh **cuối** (mới nhất, APH-2).
Đổi bìa lưu cờ cũ về `false` **trước** (`SaveChanges` riêng) rồi mới đặt cờ mới — unique index `ux_*_asset_photo_cover` kiểm từng câu lệnh. Dùng AssetPhotoReader theo lô;
không kéo summary vào PoleProperties/bundle. Cha còn ảnh ẩn vẫn 409 ASSET_IN_USE, không cascade.

Khoá `(uploaded_by, client_op_id)` là toàn bảng của từng loại ảnh. Sau lỗi unique operation phải rollback
trước lookup có scope; row cũ nay ngoài scope vẫn là 409 IDEMPOTENCY_CONFLICT, không truy vấn bỏ scope
và không để lỗi thành 500. Snapshot audit trước/sau ẩn giữ cả cha, xã và nguồn ảnh, không chỉ cặp deleted.

## ASSET-IMPORT-WORKBOOK — mỗi loại một sheet, chung planner (18/11/2026, drift WB-12…WB-20)

- **Không có validator nghiệp vụ thứ hai.** `WorkbookSheets` giữ tên sheet / header CSV; `WorkbookSheetRow` giữ nguyên tên cột,
  chỉ đưa `commune_id` / `data_source` từ multipart vào indexer và commune dùng resolve mã cha. Mỗi sheet vào planner theo LoadOrder;
  không chiếu dòng phẳng, gộp cha hay ánh xạ tên cột. Lỗi CSV giữ `ImportRowError`; workbook bọc thành `WorkbookRowError` có `sheet`.
- **All-or-nothing có SaveChanges giữa các lớp** để resolve ID vừa sinh. Bỏ rollback vẫn build xanh nhưng để dữ liệu dở trong DB;
  test `Last_sheet_failure_rolls_back_inserts_and_updates_and_zeroes_counts` kiểm cả tạo và sửa. Năm advisory lock cùng khoá CSV,
  lấy tăng dần trước planner. Cha lỗi được giữ theo `(kind, commune, ref)` để con không sinh lỗi “matches nothing” dư thừa.
- **Geometry trống phụ thuộc định dạng.** `IImportRow.KeepEmptyGeometry` true ở workbook: tuyến / mạch trống hoặc thiếu cột giữ hình;
  CSV / GeoJSON mạch vẫn trống = xoá. `RequireLocationNote` chỉ bật ở workbook: kiểm note khi cột mới chưa GPS, không áp CSV / form.
- **Workbook fixtures khớp (pole, install_date), cả đã tháo.** Đọc tất cả fitting theo các pole có scope, nhóm theo cặp; nhiều bản ghi
  là lỗi ambiguous. Đúng một thì so nội dung, không ghi / không Touch; chưa có thì thêm, vẫn ONE-FIXTURE. CSV fixtures insert-only.
- **Chặn dữ liệu bị nuốt:** cột commune_id / data_source luôn lỗi header, cột lạ chỉ được trống; IoT có dữ liệu là lỗi. Sheet nhận theo
  tên trim + NFC phân biệt hoa thường, mỗi sheet giữ số dòng Excel thật. Lỗi sắp LoadOrder → dòng → cột, không trộn dòng cùng số giữa sheet.
- **Chốt giải nén đứng trước OpenXml:** `WorkbookDocument.MaxUncompressedBytes` kiểm tổng entry zip ≤ 100 MB;
  OpenXmlReader.GetText có thể materialize text trước khi chốt độ dài ô kiểm được. Giữ SAX và giới hạn mỗi sheet.
- Template sinh bằng `scripts/make_asset_workbook_template.py`, header / thứ tự và dropdown phải khớp export. Test tải chính hai file
  đã commit, example chọn xã qua multipart. Mã kiểm kê của xã không dùng định dạng ID hệ thống.
- **Export đọc riêng từng loại qua query filter**, không chỉ đi từ cột; giữ WKT và fitting đã tháo. Giới hạn 5000 mỗi loại kiểm trước
  loại tài sản thiếu mã. Sheet `Không xuất` phải nêu mọi loại thiếu mã và cột có mạch thiếu mã / fitting có cột thiếu mã; không bỏ im lặng.
  `Hướng dẫn` ghi số theo data_source, cảnh báo nhiều xã không nạp lại được và upload chỉ một nguồn.

## IMPORT-INITIAL-STATUS — cột nạp xong có ngay trạng thái, chỉ cho demo (20/11/2026)

- **Đổi luật cũ có chủ đích:** trước đây import / CRUD tài sản không được đụng `pole_current_status` (`commune-scope.md`, BE-09 rule 2).
  Nay import poles (CSV, GeoJSON, workbook) nhận cột tuỳ chọn `initial_status` (`normal` / `dim` / `out`) **chỉ khi `data_source = simulated`**,
  và **chỉ cho cột do chính file đó tạo**. Cột đã có: bỏ qua + cảnh báo; không bao giờ ghi đè một trạng thái đang có.
- **Vẫn một writer:** `AssetImportService` không ghi bảng này. Nó gọi cổng `IInitialPoleStatus` (khai ở Assets), Survey hiện thực bằng
  `PoleStatusPublication.StageForNewPole`. Cột mới chưa có `pole_id` (DB sinh), nên dòng trạng thái treo ở `Pole.CurrentStatus` và
  chung một `SaveChanges` với cột — đừng đổi sang `StageAsync` (cần id có trước).
- **Dòng trạng thái do import tạo:** confidence `NULL`, `last_sweep_id` / `last_run_id` `NULL`, `last_seen_at` = `last_evaluated_at` = lúc nạp.
  Một sweep hay ảnh được duyệt sau đó ghi đè bình thường qua `SurveyPublicationRules.IsNewer`.
- **Vì sao chỉ `simulated`:** trạng thái không ai quan sát mà nằm cạnh dữ liệu `field` là đúng lỗi luật "testbed không bao giờ mang `field`"
  sinh ra để chặn. `unknown` bị từ chối: không có dòng = `unknown`.
- Canh bằng `AssetImportInitialStatusTests` (bỏ lệnh gọi cổng → 6 đỏ; bỏ kiểm `simulated` → 4 đỏ).

## ASSET-GEOM-RANGE — toạ độ ngoài EPSG:4326 (18/11/2026)

- **WKTReader và PostGIS đều nhận `POINT(10.97 106.49)`** (vĩ độ 106°): cột `geometry(Point,4326)` không kiểm phạm vi. Chốt chặn
  duy nhất là `AssetGeometry.OutOfRange`, gọi ở cả `TryReadWkt` lẫn `TryReadGeoJson` — mọi đường ghi hình học tài sản (POST / PUT,
  CSV, GeoJSON, workbook) đi qua đây. Đường ghi mới nhận `lat` / `lng` dạng số (vd `PUT …/location`) phải tự kiểm như
  `SetPoleLocationAsync`. Phát hiện khi nạp thử file demo Review 2.
- Dữ liệu cũ không bị kiểm lại; production 18/11 có 0 tài sản ngoài phạm vi.

## CABINET-RETIRE — tủ đã ngừng sử dụng

- `electrical_cabinet.retired_at` null = đang dùng. Chặn gắn mới nằm ở **trigger DB** `*_cabinet_not_retired` (`feeder`, `iot_node`,
  `work_order_asset_target`; chỉ có trong SQL của migration `AddCabinetRetirement`), middleware đổi thành 409 `CABINET_RETIRED`.
  Bảng mới trỏ tới tủ → thêm trigger cùng migration.
- Đọc danh sách tủ mới (bản đồ, nhắc việc, thống kê, xuất file) phải tự lọc `RetiredAt == null`; không có query filter chung, vì
  chi tiết, lịch sử và phiếu cũ vẫn phải đọc được tủ đã ngừng.
- **Mã tủ đã ngừng được dùng lại** (CR-6): hai tủ có thể cùng `external_ref`. Mọi chỗ tra tủ theo mã đi qua `HoldingTheirCode()`, nếu không
  `ToDictionary` theo mã sẽ vỡ hoặc ghi đè vào tủ đã ngừng.


## POLE-RETIRE — cột đã ngừng sử dụng

- Không query filter toàn cục: hiện trạng tự lọc `RetiredAt == null`, lịch sử đọc như trước. Audit đọc/ghi chi tiết:
  `docs/pole-retirement.md`. Mã cột/bộ đèn tra hiện trạng bằng `HoldingTheirCode()`; mã lịch sử không unique.
- Thêm bảng có pole_id nhận ghi mới → thêm trigger cùng migration và đường batch skip có lý do. Guard cùng tên constraint
  `pole_not_retired`; sync phải chuyển lỗi từng op, không đẩy cả mẻ ra middleware.
- Retirement giữ khoá pole, không lấy khoá WO/fault trong port blocker (tránh đảo thứ tự WO → pole). Trigger attachment lấy FOR SHARE;
  các lookup blocker chỉ đọc. WorkOrders dùng chung CoveredPoles để không bỏ sót đích GPS, cả tuyến và sự cố có tuyến khác.
- Tính độ phủ cũ từ GIS snapshot vẫn giữ; công bố mới bỏ cột đã ngừng, không xoá/viết lại run cũ.
