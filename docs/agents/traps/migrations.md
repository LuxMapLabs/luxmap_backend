# Migration và ràng buộc DB

Tra cứu tách từ `CLAUDE.md` (20/10/2026). Đọc trước khi tạo / sửa migration, index, CHECK, cột số thực, ghi hàng loạt. Luật chung cho mọi ticket nằm ở `CLAUDE.md`.

## Quy trình: ĐỌC migration sinh ra TRƯỚC khi apply

**Bắt buộc, không phải khuyến nghị.** Sau `dotnet ef migrations add`, mở file `Up()` và `Down()` ra
đọc **trước** khi `database update`. Kiểm hai câu hỏi:

1. **Có thao tác nào mình không yêu cầu không?** Đặc biệt là `DropIndex`, `DropColumn`,
   `AlterColumn`. Thêm một cột thì migration chỉ được có `AddColumn` (+ index nếu mình khai).
2. **`Down()` có đối xứng với `Up()` không?**

Đọc SQL để bắt lỗi ngoài assertion hiện có: `LPAD` cắt ID có thể tạo ID sai; collision thì PK chặn bằng `23505`.
EF có thể drop index đầy đủ khi thêm partial index mà query vẫn trả đúng. `PrefixedIdOverflowTests` đã canh overflow/collision;
`ScheduledJobTests` kiểm catalog index đầy đủ cạnh partial. Test chỉ phủ invariant đã viết thành assertion, không thay việc đọc migration.

## Quy ước: PARTIAL INDEX không bao giờ thay thế được index khoá ngoại

**Khi thêm bất kỳ index nào dẫn đầu bằng `commune_id`, phải khai lại `HasIndex("CommuneId")` tường
minh trong cùng cấu hình đó.**

EF Core tạo index cho khoá ngoại bằng **convention**, và convention **bỏ qua** nếu đã có index khác
dẫn đầu bằng cùng cột. Nó **không phân biệt index đầy đủ với partial index** — đó là toàn bộ vấn đề.
Một partial index chỉ phủ tập con hàng thoả `WHERE` của nó; nó **không** phục vụ được truy vấn trên
những hàng còn lại.

Vì sao ở repo này thì nghiêm trọng: **query filter BE-08 đưa `commune_id` vào `WHERE` của MỌI truy
vấn**. Mất index `commune_id` là mất index của toàn hệ thống, không phải của một tính năng.

Gặp thật ở BE-12a: `HasIndex("CommuneId", "ExternalRef")` với filter `external_ref IS NOT NULL` làm
migration **DROP cả ba** `ix_pole_commune_id`, `ix_road_segment_commune_id`, `ix_feeder_commune_id`.
Index còn lại không phủ hàng `external_ref IS NULL` — tức **đa số cột**, những cột nạp từ ảnh công
khai. Bắt được lúc đọc migration sinh ra, **không phải** lúc chạy: không có lỗi, chỉ chậm dần.

Áp cho mọi index kiểu `(commune_id, <cái gì đó>)`; mẫu đúng ở `ExternalRefColumn.HasExternalRef`.

Xem quy trình đọc migration ở đầu file — không có `DropIndex` nào được phép xuất hiện trong một
migration mà bạn chỉ định thêm cột.

## Quy ước: `ExecuteUpdate` / `ExecuteDelete` bị CẤM ở compile-time

`CommuneWriteGuard` là override của `SaveChanges` và nó duyệt **ChangeTracker**. `ExecuteUpdate` và
`ExecuteDelete` dịch thẳng ra SQL, **không đi qua ChangeTracker**, nên chúng **vô hiệu hoá hoàn toàn
kiểm phạm vi Contract mục 7** ở đường ghi.

Đây là **lỗ hổng kiến trúc**, cùng họ với lỗ hổng BE-08 (query filter chỉ áp lên đọc): guard được
viết ra để bịt phía ghi, mà một API bulk mở lại đúng cái lỗ đó.

Bốn ký hiệu đã vào `BannedSymbols.txt`, RS0030 = error:
`ExecuteUpdate`, `ExecuteUpdateAsync`, `ExecuteDelete`, `ExecuteDeleteAsync`.

Đường đúng: **nạp hàng rồi `Remove` / sửa**, để guard nhìn thấy. Nếu thao tác thật sự nằm ngoài mọi
phạm vi thì **nói ra**: `EnterUnscopedSystemWriteBackdoor()` kèm `#pragma warning disable RS0030`
giải thích vì sao.

Hai nhóm ngoại lệ đang tồn tại, đều chính đáng và đều đã pragma tường minh:

| Chỗ | Lý do |
|---|---|
| `AuthService` | `RefreshToken` **không** `ICommuneScoped` — guard chưa bao giờ áp. Và luồng xoay token của BE-07 **phụ thuộc** vào số dòng mà `UPDATE` có điều kiện trả về để phân xử refresh đồng thời; nạp-rồi-sửa không diễn đạt được điều đó mà không tái tạo race. |
| Test kiểm hành vi / teardown | Dọn dữ liệu theo test dưới scope rỗng hoặc kiểm trực tiếp đường bulk ngoài guard; mỗi ngoại lệ cần pragma giải thích. **BE-36 KHÔNG xoá nhu cầu**: cả lượt chạy dùng chung một DB, class sau vẫn thấy dữ liệu class trước. Chỉ gỡ được khi mỗi collection có DB riêng. |

⚠️ **BannedApiAnalyzers có lỗ, đã đo ở BE-10:** nó chỉ khớp khi **mọi tham số được truyền tường
minh**, mà cả hai API bulk đều có `CancellationToken` tuỳ chọn. Nên có thêm `BannedBulkWriteApiTests`
quét văn bản mã nguồn, khẳng định **mọi** lần gọi nằm trong một vùng `#pragma warning disable RS0030`
và **không file nào để vùng đó hở tới cuối file**. Đừng xoá test đó vì tưởng analyzer đã lo.

## Quy ước cho MỌI cột `double precision` đo được

**Cột số thực biểu diễn một đại lượng đo được PHẢI có CHECK loại `NaN` và `±Infinity`.**
`>= 0` là **không đủ**.

**Vì sao:** Postgres xếp `NaN` **LỚN HƠN mọi số thực** — ngược hoàn toàn với IEEE 754, nơi mọi phép
so sánh với `NaN` đều false. Nên `'NaN'::float8 >= 0` là **`true`**, và `'Infinity' >= 0` cũng vậy.
Chỉ `-Infinity` bị `>= 0` chặn.

⚠️ **Idiom `x = x` KHÔNG dùng được ở Postgres.** Trong IEEE 754 thì `NaN <> NaN`, nên `x = x` bắt
được `NaN`. **Postgres coi `NaN` BẰNG chính nó**, nên `x = x` là tautology thật và bắt được **con số
không**. Kiểm: `SELECT 'NaN'::float8 = 'NaN'::float8` → `t`.

Khuôn đúng:

```sql
CHECK (x >= 0 AND x <> 'NaN'::float8 AND x <> 'Infinity'::float8)
```

**Đây là lỗi câm.** Không exception, không log — chỉ là một hàng trông bình thường trong mọi danh
sách, rồi mọi phép trung bình, độ lệch chuẩn và tương quan tính từ nó trả về `NaN`.

**Cả JSON cũng hở, không chỉ DB.** `JsonSerializerDefaults.Web` bật `AllowReadingFromString`, và với
kiểu số thực cờ đó nhận luôn chuỗi `"NaN"` / `"Infinity"`. Đã bịt bằng `FiniteDoubleConverter` ở
`LuxMapJsonOptions` — **đừng gỡ tưởng thừa**, canh bằng `JsonNumberHandlingTests`. Không dùng
`JsonNumberHandling.Strict` vì nó chặn luôn số có nháy kép hợp lệ như `"12.4"`, đổi hình dạng wire
của mọi endpoint để sửa một vấn đề chỉ nằm ở ba literal.

**Enum JSON cũng phải chặn số lúc đọc:** giữ `allowIntegerValues: false` ở `LuxMapJsonOptions` để từ chối
cả `2` lẫn `"2"` (kể cả enum nullable), trả 400 `VALIDATION_FAILED` trước tầng ghi. Canh bằng
`JsonEnumHandlingTests` và `JsonPipelineConventionTests`; query string vẫn đi qua `WireEnum`, không qua converter JSON.

Các cột đo hiện có (`PeakLux`, `BaselineRatio`, confidence) đã có CHECK trong cấu hình Survey/Assets.
`pole_current_status.status_confidence` có `ck_pole_current_status_confidence_range` hữu hạn `0..1`;
`normalized_luminance` của detail là DTO tương thích từ ratio. Cột mới phải có CHECK từ migration đầu, không dựa tên DTO.

## CHECK nhiều nhánh: toán hạng NULL làm cả nhánh thành NULL — và CHECK cho NULL đi qua

Postgres chỉ từ chối hàng khi CHECK trả `false`; **`NULL` là đạt**. Một nhánh dạng
`(key IS NOT NULL AND on_frames > 0 AND conf BETWEEN 0 AND 1)` mà `conf` là NULL cho `true AND true AND NULL` = **NULL**, và cả biểu thức
`nhánh1 OR nhánh2` thành NULL thay vì false ⇒ hàng vi phạm **lọt**. Mỗi cột mà nhánh cần có giá trị phải được viết **tường minh**
`col IS NOT NULL` trong chính nhánh đó. Gặp thật ở POLE-VIDEO PV-a (`ck_pole_photo_video_confidence`): hàng có frame bỏ phiếu mà không có
confidence được nhận; chỉ lộ vì test thử đúng tổ hợp đó (`PoleVideoMigrationTests`). Test CHECK phải có **cả ca thiếu từng cột**, không chỉ ca sai giá trị.

## Rollback dựng lại CHECK cũ

`Down()` dựng CHECK hẹp hơn sẽ gãy nếu đã ghi giá trị mới; audit append-only còn không cho xoá để lách.
Kiểm điều kiện dữ liệu **trước rollback**; apply/down/reapply chỉ thử trên DB test riêng. Các trường hợp phải xét:

| Migration | Dữ liệu làm CHECK cũ từ chối |
|---|---|
| `AddFaultReview` | audit entity `fault` |
| `AddQrCodes` | audit entity `qr_code` hoặc action `revoked` |
| `AddCitizenReports` | audit actor `public` hoặc entity `citizen_report` |
| `AddCitizenReview` | audit action `accepted`, `merged`, `analyzed` |
| `AddLightingCommands` | audit actor `system`, entity/action `lighting_*` mới |
| `AddScheduledJobs` | notification type `work_order_overdue` |
| `AuditPoleRelocation` | audit entity `pole`, action `relocated` |
| `AddSegmentOutageClustering` | `artifact_version` thành phần `clustering_algorithm`, `system_setting_change` của `segment_outage_min_poles`, `fault_cluster.min_members` khác null — `Down()` tự từ chối kèm lý do |

**Thu hẹp enum:** chuyển dữ liệu sang giá trị còn hợp lệ **trước** khi siết CHECK (`DropSolarFixtures`).
`Down()` khôi phục CHECK không khôi phục thông tin solar đã đổi sang grid.

## `luxmap_format_id` — `CREATE FUNCTION` đứng TRƯỚC mọi migration dùng nó

**Không lọc khoảng bằng ID text trần** khi có thể qua ngưỡng độ rộng: cùng bẫy thứ tự chuỗi của `CLAUDE.md`, mục Quy ước API.

ID có prefix sinh bằng **sequence PostgreSQL**, format ở tầng DB (biểu thức `DEFAULT` chuẩn ở `CLAUDE.md`, mục Quy ước API). EF map bằng
`.HasDefaultValueSql()` + `.ValueGeneratedOnAdd()`; sequence an toàn concurrency sẵn, không cần bảng counter; chấp nhận khoảng trống trong
dãy số khi insert lỗi.

`luxmap_format_id` được tạo trong `FixPrefixedIdOverflow`, và `DEFAULT` của **6 cột ID tồn tại lúc đó** (`segment_id`, `pole_id`,
`fixture_id`, `feeder_id`, `user_id`, `commune_id`) gọi nó; các bảng sinh sau dùng cùng hàm. Gộp / squash migration thì thứ tự này là
**ràng buộc cứng** — đảo là DB không dựng được. `Down()` drop function đúng chữ ký: `DROP FUNCTION IF EXISTS luxmap_format_id(text, bigint, int)`
(`int`, không phải `integer`). Số spec trong `PrefixedIds` (bảng prefix) lớn hơn 6 và tăng theo entity — đừng "sửa" số 6 của migration cho khớp.
