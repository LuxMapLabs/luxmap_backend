# Test tích hợp

Tra cứu tách từ `CLAUDE.md` (20/10/2026). Đọc trước khi viết / sửa test, fixture, teardown, sequence, test host. Luật chung cho mọi ticket nằm ở `CLAUDE.md`.

## Quy ước: MỌI test ghi tài sản nằm trong `AssetDatabaseCollection`, và KHÔNG test nào ghim ID bằng literal

`pole_id_seq` là tài nguyên dùng chung **trong một lượt chạy**; mỗi lượt có container PostGIS riêng (BE-36).

**1. Một collection cho mọi class ghi tài sản.** xUnit tuần tự các class trong `AssetDatabaseCollection`.
`PrefixedIdOverflowTests` lùi sequence để chạm ngưỡng độ rộng; người ghi song song có thể cướp ID hoặc nhận ID đã có,
ra `23505 pk_pole`. Không tách collection để tăng tốc.

**2. Chọn dải từ bảng LIVE, không ghim literal ID.** `AssetSchemaFixture` chèn từ chỗ sequence đang đứng, không từ 1.
Dùng `FreeFourDigitDecadeAsync`, assert tiền đề bằng `RequireFreeAsync`; chọn dải trống rồi **trả sequence về giá trị cũ
trong `try/finally`**. Dải đang ghi trống không chứng minh cả đoạn sequence sẽ đi qua đều trống.
Ngưỡng **9999 → 10000** là ngoại lệ cố định bởi độ rộng đệm; loại thập niên `1000` khỏi ứng viên.
**Cột ghi ID tường minh ở xã của fixture dùng chung sống tới hết collection** (`PrefixedIdOverflowTests` để lại `POLE-9999`…`POLE-10002`, rồi
`PoleSegmentNullableReadTests` chọn tiếp `POLE-999999` / `POLE-1000000`): test cần ngưỡng độ rộng của cột lấy `FreePoleWidthBoundary()`, không ghim số
(hai test `WorkOrderTests` đỏ khi chạy cả bộ, xanh khi chạy riêng — 10/12/2026).
**Một lượt đầy đủ tự tiêu ID:** `segment_id_seq` đi qua `SEG-999` / `SEG-1000` khi cả bộ test tạo ~1000 tuyến, nên test ghim ngưỡng 999/1000 (`PrefixedIdOrderingTests`)
đỏ ngay khi một PR thêm vài chục tuyến (gặp ở ROAD-SEGMENT-GEOM-NULL 2a) — nay nó ghim 99999/100000, ngoài tầm sequence. Test mới cần ngưỡng độ rộng của một tiền tố thì chọn ngưỡng sequence không bao giờ tới.
Không `setval` trong fixture để nâng sàn theo ID lớn nhất: nó có thể đẩy khối dữ liệu vào đúng dải ngưỡng mà test giữ.

## Hai bẫy test chốt ở REG-v1.2 — culture và tài khoản seed

**SQL có số thực phải độc lập culture.** Ưu tiên truyền giá trị bằng SQL parameters. Khi test cần
sinh chuỗi SQL literal, dùng `string.Create(CultureInfo.InvariantCulture, $"…")` như
`MapEndpointTests.PlantPolesAsync`. Culture `en_VN` từng biến `108.5` thành `108,5`, khiến
`ST_MakePoint` nhận thêm đối số và PostGIS báo `22023: Geometry has Z dimension`. Đổi locale của
máy chỉ che lỗi; kiểm tra phải chạy được với locale dấu phẩy.

**Test đổi trạng thái tài khoản phải tự tạo tài khoản riêng và dọn trong `finally`.** Các tài khoản
seed được nhiều collection dùng để đăng nhập. Khoá, đổi role, password hoặc scope của chúng sẽ
ảnh hưởng test khác dù có khôi phục ở teardown. `AuthEndpointTests` từng khoá `crew` trong vài ms,
khiến `RoleCapabilityMatrixTests` ngẫu nhiên nhận 403 ngay ở login. Dùng mẫu
`CreateThrowawayAccountAsync` / `DeleteAccountAsync` trong `AuthEndpointTests`; chỉ sửa tài khoản
thuộc test đó, giữ tài khoản seed dùng chung ổn định.

## BE-36 — test chạy trên container PostGIS của chính lượt chạy (11/10/2026)

**Mọi factory trong `LuxMap.Api.Tests` kế thừa `LuxMapTestHost`, không bao giờ kế thừa thẳng
`WebApplicationFactory<Program>`.** `LuxMapTestHost.CreateHost` chờ `TestDatabase` (một container
`imresamu/postgis:17-3.5` mỗi lượt, migrate → seed → SQL của `seed_mock_set.py`) rồi kiểm data source của
host trỏ đúng container. Factory kế thừa thẳng thì đọc DB từ `.env` — **`luxmap_dev`** — và test vẫn xanh.
Canh bằng `TestHostCoverageTests` (phá thử: `DeviceProbeFactory` kế thừa thẳng → đỏ nêu đúng tên).
Ngoại lệ có tên: **`NoDatabaseTestHost`** cho test không chạm DB (CORS, correlation id, phân trang, lỗi khởi động) — chạy
không cần Docker. Nó **không** được đổi `ConnectionStrings__LuxMap` (biến toàn tiến trình, host container đọc song song) mà
thay chính `NpgsqlDataSource` bằng địa chỉ không ai nghe: test lỡ chạm DB thì đỏ "connection refused", không lặng lẽ dùng
`.env` (`NoDatabaseHostTests`).

**Chỉ đặt `ConnectionStrings__LuxMap` (chuỗi nguyên khối), không đặt `POSTGRES_*`.** `Program` nạp `.env` bằng
DotNetEnv với mặc định **ghi đè** biến đã có, ở **mỗi lần** dựng host — các biến thành phần sẽ bị giá trị dev
đè. Vì vậy `.env` **không được** chứa `ConnectionStrings__LuxMap`: `TestDatabase.LoadEnvironment` từ chối chạy.
⚠️ Kiểm "host trỏ đúng container" chạy **sau** khi host đã dựng và khởi động — nó bắt được lỗi, nhưng thứ
**ngăn** ghi nhầm là lượt kiểm `.env` phía trước. Đừng gỡ lượt kiểm đó vì tưởng `AssertTargets` đã đủ.

**Không có chế độ "chạy test trên DB có sẵn"** (D-5): biến `ConnectionStrings__LuxMap` đặt trong terminal bị
container ghi đè. Thêm chế độ đó phải kèm một guard riêng cấm DB dev — guard hiện tại chỉ biết container.

**Nạp mock bằng SQL stdout của script, không bằng `--apply`.** `--apply` mặc định `luxmap_dev` và xoá toàn
bảng; SQL chạy qua kết nối của `TestDatabase` thì đích không thể lạc.

**Mật khẩu seed đọc từ biến môi trường** (`AuthTestExtensions.SeedPassword` gọi `TestDatabase.LoadEnvironment`),
cùng nguồn với `SeedCredentials` — trước đây hai bên đọc hai nơi (file và env).

⚠️ **Khôi phục file sau phá thử bằng `cp` hoặc `touch`, KHÔNG bằng `mv` bản sao lưu.** `mv` giữ thời điểm sửa CŨ của bản
sao, cũ hơn DLL vừa build từ bản đã phá ⇒ MSBuild coi module là chưa đổi và giữ DLL bản phá; test đỏ ở lượt chạy toàn bộ trong khi
mã nguồn đã đúng (gặp thật ở CITIZEN-QR P2a). `git checkout` cũng không cứu được file chưa được track.

⚠️ **`dotnet test --no-build` sau khi đổi branch chạy bin CŨ.** Gặp thật ở P1: bin build trước khi pull
TOPO-INFER làm hàng loạt test đỏ `23514 ck_pole_feeder_source_matches_feeder` — trông như lỗi DB, thực ra
là thiếu code. Build lại trước khi kết luận.

## Test khẳng định "không còn ai khác" chạy MỘT MÌNH (23/10/2026)

Collection xUnit chạy **song song** với nhau, và transaction của test là READ COMMITTED: dòng mà class khác commit **sau** khi
test đã khoá / lọc vẫn hiện ra ở truy vấn kế tiếp trong cùng transaction. Test nào khẳng định một điều về **toàn bảng** —
"không còn Quản trị nào hoạt động", "không còn job nào đến hạn" — sẽ đỏ ngẫu nhiên khi một class khác ghi đúng loại dòng đó.

Gặp thật: `The_last_active_system_admin_can_be_neither_demoted_nor_locked` khoá mọi `system_admin` khác rồi đếm, trong lúc
`SystemMonitoringTests.One_unreachable_admin_…` (collection khác) commit một `system_admin` đang hoạt động — CI run 39919424341.
Sửa: đưa test vào **`SystemAdminCountCollection`** (`DisableParallelization = true`, chạy sau mọi collection song song).
Không dùng `RepeatableRead` để né: nó đổi lỗi thành `40001` khi class khác sửa / xoá đúng dòng đang khoá. Phá thử: commit một
Quản trị từ scope khác **giữa** lệnh khoá và lượt đếm → test đỏ.

**Gặp ở ProfileTests (15/11/2026, IOT-CONSOLIDATE-MODULE):** `Every_role_renames_itself_and_gets_the_me_body_back`
so toàn bộ JSON của PATCH với GET kế tiếp. Với system_admin, `communes[]` và map bounds phụ thuộc mọi xã;
`CommuneAdminTests` đồng thời tạo/xóa/đổi `bbox-test-*`, nên hai snapshot có thể khác dù profile đúng.
Lượt tổng đã đỏ ở tên xã; 35 test hai class chạy riêng xanh. Đã sửa 18/11/2026 (PR #280): đưa ProfileTests vào SystemAdminCountCollection không chạy song song, giữ nguyên so sánh toàn bộ PATCH / GET;
không kết luận hai snapshot dữ liệu động phải bằng nhau chỉ vì cùng hình dạng response.

## AI-DAYNIGHT — response union và fixture model (03/11/2026)

Test HTTP dùng stub IDayNightClassifier đăng ký trong LuxMapTestHost cho day/unknown/night;
assert đúng tập key và Artifact.Version. Day/unknown không có key YOLO; night giữ model_version YOLO.
Test model thật dùng hai JPEG nhỏ, nhãn cố định day/night, mặc định threshold0.7; không rẽ nhánh theo
output thật và không hạ ngưỡng để xanh. Nguồn ảnh ghi trong `.ai/results/AI-DAYNIGHT.md`.
Test OpenAPI kiểm oneOf, enum rời nhau, khoảng confidence, consumer web; artifact thay ngưỡng phải đổi version.

## Test migration lùi: tạo tài khoản bằng SQL, không bằng `db.Add(new AppUser …)`

Test dừng DB ở một migration cũ rồi mới ghi dữ liệu (`WorkOrderCancellationMigrationTests`, `AccountsSingleCommuneMigrationTests`) **không được** ghi `AppUser` qua EF: EF ghi mọi cột của model hiện tại, kể cả cột migration sau (như `avatar_*`) mà schema cũ chưa có ⇒ `42703 column … does not exist`. Dùng `OldSchemaUser.InsertAsync` (SQL chỉ nêu cột có ở mọi schema xuất phát). Thêm cột vào `app_user` ở migration mới thì test cũ kiểu này đỏ nếu còn đi đường EF.


## Danh sách phân trang trong test không đảm bảo chứa tài sản vừa tạo (18/11/2026)

FeederStateTests từng tìm feeder bằng Single trong trang đầu page_size=200. Khi các test cùng
AssetDatabaseCollection đã tạo hơn 200 feeder, feeder mới nằm trang sau, gây CI đỏ dù API đúng
(run 44312524635, PR #280). Khi kiểm tra một tài sản bằng endpoint danh sách, duyệt page cho tới khi
thấy ID hoặc đã đọc hết total; không coi page_size lớn là lấy tất cả. Giữ kiểm tra trên endpoint
danh sách nếu đó là hành vi cần kiểm, không thay bằng GET chi tiết để che lỗi phân trang.

## DDL trong teardown có thể deadlock (25/11/2026)

Các collection chạy song song trên **một** DB. `DROP TABLE` của một bảng có FK (như bảng probe của `ScopeTestFixture`) khoá cả bảng
được tham chiếu (`administrative_unit`), nên có thể deadlock với test của collection khác, và Postgres chọn lệnh DROP làm nạn nhân —
test vẫn xanh hết nhưng `dotnet test` thoát mã 1 ("Test Collection Cleanup Failure", PR #299). DDL trong teardown thử lại khi gặp
`40P01` (`PostgresErrorCodes.DeadlockDetected`); lệnh bị chọn làm nạn nhân chưa làm gì nên chạy lại là an toàn.

## Ranh giới xã trong fixture dùng chung (COMMUNE-BOUNDARY-GUARD, 26/11/2026)

Từ COMMUNE-BOUNDARY-GUARD, mọi lần ghi `pole` / `electrical_cabinet` **mang toạ độ** qua API / service đều kiểm ranh giới xã.
Fixture collection dùng chung phải đặt ranh giới cho xã của nó, nếu không **hàng trăm test** đỏ với 400 `COMMUNE_BOUNDARY_MISSING`:

- `AssetImportFixture` đặt `TestArea` (một MultiPolygon gồm các chữ nhật quanh mọi cụm toạ độ test đang dùng) trên **cả hai** xã của nó.
  `AssetWorkbookTestContext` làm tương tự cho hai xã workbook. Thêm một cụm toạ độ mới vào suite thì thêm chữ nhật vào `TestArea`.
- Test cần **ngoài ranh giới**, **trên biên**, hoặc **xã chưa có ranh giới** phải **tự tạo xã riêng** — đừng xoá / thay ranh giới
  của xã dùng chung (test khác chạy sau sẽ đỏ, và teardown của class không trả lại được hình cũ cho đúng).
- Class tự tạo xã (work-order, sync) mà có ghi toạ độ cột phải đặt ranh giới trên xã đó; xã chỉ để chứa segment / fault / telemetry
  thì không cần.
- Muốn chứng minh một lệnh **có lấy khoá**, giữ khoá bằng `FOR NO KEY UPDATE` trên `administrative_unit`, không `FOR UPDATE`: FK tới
  xã tự lấy `KEY SHARE`, nên `FOR UPDATE` cho xanh giả. Import / dời cột lấy `FOR SHARE`; `PUT boundary` không khoá riêng — chính `UPDATE` giữ `FOR NO KEY UPDATE`, xung đột với `FOR SHARE`.
