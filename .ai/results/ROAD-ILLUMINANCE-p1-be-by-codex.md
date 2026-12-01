**Báo cáo khảo sát backend — ROAD-ILLUMINANCE, Phase 1**

✅ **Đã xác minh bằng đọc mã nguồn** trong phạm vi được phép. Không sửa file, commit, truy cập mạng/DB, chạy build/test hoặc mở `.env`.

⚠️ **CHƯA XÁC MINH:** schema DB đang chạy, dữ liệu 173 bóng, nguồn toạ độ, SEG-040/041, sai số GPS thực tế, kết quả tính theo từng tuyến, trạng thái `dev` mới nhất và toàn bộ call site ngoài phạm vi đọc. Những phần này vốn thuộc khảo sát ticket nhưng không thực hiện được trong phạm vi chỉ đọc mã nguồn lần này. (`.ai/tasks/ROAD-ILLUMINANCE.md:29`, `:101`, `:103`)

Các mục ghi **Đề xuất** dưới đây là phương án để Mỹ duyệt, chưa phải quyết định D-item. (`.ai/tasks/ROAD-ILLUMINANCE.md:122`)

**1. Các đường chạm tài sản và tác động của D-1**

| Đường | Bằng chứng | Cần đổi theo D-1 |
|---|---|---|
| Tạo tuyến | `src/LuxMap.Modules.Assets/Crud/AssetCrudService.cs:298`, `:309` | Request, validation, gán W/K/căn cứ |
| Sửa tuyến | `src/LuxMap.Modules.Assets/Crud/AssetCrudService.cs:474`, `:491` | Đọc trạng thái gửi trường; kiểm cặp K/căn cứ sau khi hợp nhất |
| Tạo cột | `src/LuxMap.Modules.Assets/Crud/AssetCrudService.cs:353`, `:381` | Request, validation, gán H/o |
| Sửa cột | `src/LuxMap.Modules.Assets/Crud/AssetCrudService.cs:631`, `:670` | Giữ/xoá/gán H/o theo D-12 |
| Tạo bộ đèn | `src/LuxMap.Modules.Assets/Crud/AssetCrudService.cs:405`, `:423` | Nhận model, kiểm tồn tại/được dùng; không kế thừa model cũ |
| Sửa bộ đèn | `src/LuxMap.Modules.Assets/Crud/AssetCrudService.cs:1071` | Nhận model theo D-12; tiếp tục chỉ sửa bộ chưa tháo |
| Ngừng dùng bộ đèn | `src/LuxMap.Modules.Assets/Crud/AssetCrudService.cs:1109` | Không cần ghi trường mới; giữ nguyên model lịch sử |
| Xoá cột/tuyến | `src/LuxMap.Modules.Assets/Crud/AssetCrudService.cs:721`, `:764` | Không cần tham số mới; kiểm hồi quy FK và xoá dây chuyền |
| Gán/tháo cột của tuyến qua POST/PUT tuyến | `src/LuxMap.Modules.Assets/Crud/AssetCrudService.cs:993`, `:1035` | Không sửa H/o/model; kết quả tính phải phản ánh membership mới |
| Sửa feeder, note, vị trí cột | `src/LuxMap.Modules.Assets/Crud/AssetCrudService.cs:856`, `:884`, `:928` | Không mở quyền sửa D-1 ở các endpoint chuyên biệt; vị trí mới làm đổi d |
| Danh sách/chi tiết tài sản | `src/LuxMap.Modules.Assets/Crud/AssetCrudService.cs:49`, `:82`, `:139`, `:173` | Bổ sung projection và DTO tài sản |
| Projection cột/bộ đèn/tuyến | `src/LuxMap.Modules.Assets/Crud/AssetCrudService.cs:1304`, `:1328`, `:1354` | Emit H/o, model ID, W/K/căn cứ |
| Đọc topology | `src/LuxMap.Modules.Assets/Crud/AssetCrudService.cs:1142`, `:1157`, `:1172` | Không bắt buộc mở rộng DTO topology nếu chỉ phục vụ quan hệ |
| Import CSV/GeoJSON | `src/LuxMap.Modules.Assets/Import/AssetImportService.cs:46`, `:66`, `:157` | Sửa planner của cả ba loại; trường mới không vào danh sách bắt buộc |
| Import workbook | `src/LuxMap.Modules.Assets/Import/AssetImportWorkbook.cs:47`, `:72` | Dùng chung planner; cập nhật header và so khớp bộ đèn đã có |
| Export workbook | `src/LuxMap.Modules.Assets/Export/AssetExportWorkbook.cs:37`, `:64`, `:72`, `:79` | Thêm trường vào dữ liệu và `WorkbookSheets` |
| Template/hướng dẫn | `src/LuxMap.Modules.Assets/Import/WorkbookSheets.cs:13`, `:16`, `:17`; `docs/templates/README.md:33` | CSV, workbook, ví dụ, hướng dẫn giữ/xoá và model ID |
| Map layer, kể cả đọc cột theo tuyến | `src/LuxMap.Modules.Map/Features/MapQueryService.cs:88`, `:103`, `:220` | **Không thêm** D-1 vào properties theo ticket |
| Map chi tiết cột | `src/LuxMap.Modules.Map/Features/PoleDetailService.cs:63`; `src/LuxMap.Modules.Map/Features/PoleMapDetail.cs:81` | D-1 nói chỉ API tài sản: đề xuất giữ nguyên; cần ghi rõ vì đây là DTO khác properties |
| Survey chainage | `src/LuxMap.Modules.Survey/Processing/SurveyChainageQuery.cs:78` | Không cần emit D-1; không dùng nguyên query này cho phép tính mới |
| Ảnh tài sản/copy ảnh | `src/LuxMap.Modules.Assets/Photos/AssetPhotoService.cs:48`; `src/LuxMap.Modules.Assets/Photos/PoleAssetPhotoCopy.cs:50` | Chỉ đọc cha; không cần thêm D-1 |
| Tâm cụm cột theo xã | `src/LuxMap.Modules.Assets/CommunePoleCenters.cs:25` | Không cần thêm D-1 |
| Sao chép DB | `scripts/copy_dev_to_supabase.py:96`, `:100`, `:103` | Thêm bảng model/curve và xử lý đầy đủ FK; xem mục 7 |

**Sync:** test hiện có chứng minh bundle chứa GeoJSON cột/tuyến và properties bản đồ; một batch push được kiểm gồm `fault_report`, `lux_reading`, `pole_note`, start/complete phiếu. Không có bằng chứng trong test này về ghi D-1. Đề xuất giữ D-1 ngoài bundle nếu giữ nguyên properties bản đồ; implementation Sync và mọi nhánh push khác **CHƯA XÁC MINH**, vì ngoài phạm vi đọc. (`tests/LuxMap.Api.Tests/SyncTests.cs:184`, `:194`, `:358`; `.ai/tasks/ROAD-ILLUMINANCE.md:126`)

**Tạo mới ngoài `AssetCrudService`:**

- Trong mã production được phép tìm: `new Pole` ở import dòng 517; `new Fixture` ở import dòng 726. CSV, GeoJSON và workbook cùng đi vào các planner này. (`src/LuxMap.Modules.Assets/Import/AssetImportService.cs:59`, `:92`, `:517`, `:726`; `src/LuxMap.Modules.Assets/Import/AssetImportWorkbook.cs:72`)
- Test trực tiếp tạo đối tượng có ở schema, cardinality, retirement và sync; đây là dữ liệu thử, không phải đường API production. (`tests/LuxMap.Api.Tests/AssetSchemaTests.cs:46`, `:157`; `tests/LuxMap.Api.Tests/FixtureCardinalityTests.cs:268`, `:302`; `tests/LuxMap.Api.Tests/FixtureRetirementTests.cs:133`, `:167`; `tests/LuxMap.Api.Tests/SyncTests.cs:78`)
- **CHƯA XÁC MINH mọi đường tạo trong toàn backend**, đặc biệt script seed/ảnh và module ngoài danh sách cho phép. Không thể kết luận “chỉ có import” trên toàn repo từ phạm vi này. Ticket tự nhắc một script tạo dữ liệu nhưng script đó không thuộc phạm vi đọc. (`.ai/tasks/ROAD-ILLUMINANCE.md:32`)

**2. D-12 — ba trạng thái trên PUT và import**

Có hai tiền lệ thực sự:

| Cách | Hành vi hiện tại | Áp dụng đề xuất |
|---|---|---|
| Nullable có backing field + cờ `Specified` | Setter chỉ chạy khi JSON có key; phân biệt thiếu/null/giá trị | Các số H, o, W, K; model ID nullable cũng dùng được |
| `JsonElement` + hàm đọc | `Undefined` = thiếu, `Null` = xoá, kiểu đúng = giá trị; sai kiểu → lỗi | Chuỗi căn cứ K hoặc model ID nếu theo khuôn chuỗi hiện có |

Bằng chứng: `RatedLifetimeHoursSpecified` tại `src/LuxMap.Modules.Assets/Crud/AssetContracts.cs:230`, `:235`; service chỉ gán khi cờ bật tại `src/LuxMap.Modules.Assets/Crud/AssetCrudService.cs:1093`. Khuôn `JsonElement` tại `src/LuxMap.Modules.Assets/Crud/AssetContracts.cs:708`.

**Khuyến nghị từng PUT:**

- **PUT cột:** nullable số + cờ presence cho H/o; ưu tiên `init` để theo quy ước body mới. Không thay semantics những trường cũ. (`src/LuxMap.Modules.Assets/Crud/AssetContracts.cs:405`; `CLAUDE.md:280`)
- **PUT tuyến:** presence riêng cho W/K/căn cứ; dựng giá trị cuối cùng rồi kiểm K/căn cứ cùng có hoặc cùng trống. Ví dụ gửi `maintenance_factor=null` nhưng bỏ căn cứ khi căn cứ cũ còn tồn tại phải bị từ chối, trừ khi Mỹ duyệt quy tắc xoá cả cặp. (`src/LuxMap.Modules.Assets/Crud/AssetCrudService.cs:474`; `.ai/tasks/ROAD-ILLUMINANCE.md:125`, `:156`)
- **PUT fixture:** model ID nullable + presence; giữ giới hạn chỉ sửa bộ đang dùng. (`src/LuxMap.Modules.Assets/Crud/AssetCrudService.cs:1078`; `.ai/tasks/ROAD-ILLUMINANCE.md:157`)
- Nullable thông thường **không đủ** phân biệt thiếu/null; `[JsonRequired]` cũng không phù hợp với trường mới được phép bỏ qua. PUT cột hiện còn có trường `segment_id` cố ý bắt buộc key, nên không được đồng nhất mọi PUT thành patch. (`src/LuxMap.Modules.Assets/Crud/AssetContracts.cs:418`; `docs/agents/traps/assets.md:410`)

**Import không tự động “bỏ qua null” khi EF ghi:** planner chủ động chỉ gán khi ô có giá trị. Tuyến giữ length/geometry ở dòng 201–203; cột giữ segment/geometry ở dòng 493–501; note có quy ước ô trống giữ. Cần áp dụng tường minh cùng cách cho D-1. (`src/LuxMap.Modules.Assets/Import/AssetImportService.cs:201`, `:493`, `:499`, `:574`)

GeoJSON object/array có thể bị indexer đọc thành null; trường mới phải kiểm `IsNonScalar` trước để không coi dữ liệu sai kiểu là “giữ”. Workbook thiếu ô trả null qua dictionary. (`src/LuxMap.Modules.Assets/Import/ImportRow.cs:33`, `:80`, `:93`; `src/LuxMap.Modules.Assets/Import/WorkbookSheetRow.cs:13`)

**`rated_lifetime_hours` chưa có trong import/export:** planner fixture không đọc/gán nó, layout workbook không khai nó, export không xuất nó. Vì vậy đây chỉ là tiền lệ **PUT**, không phải tiền lệ round-trip import/export. (`src/LuxMap.Modules.Assets/Import/AssetImportService.cs:651`, `:726`; `src/LuxMap.Modules.Assets/Import/WorkbookSheets.cs:17`; `src/LuxMap.Modules.Assets/Export/AssetExportWorkbook.cs:81`)

“Import bóng chỉ thêm mới” cần viết chính xác: CSV/GeoJSON insert-only; workbook còn khớp `(pole, install_date)`, so nội dung rồi `unchanged` hoặc lỗi, không update fixture. Trường model mới phải tham gia phép so này khi ô có giá trị. (`src/LuxMap.Modules.Assets/Import/AssetImportService.cs:635`, `:669`, `:683`; `docs/templates/README.md:51`)

**3. D-2/D-3 — danh mục và tính bất biến**

**Hai lớp thực thi hiện có:**

- `IImmutableRecord` là marker; `SaveChanges` đồng bộ/bất đồng bộ đều từ chối entity `Modified` hoặc `Deleted` trước khi ghi DB. Backdoor phạm vi xã không bỏ qua lớp này. (`src/LuxMap.Persistence/Conventions/IImmutableRecord.cs:3`; `src/LuxMap.Persistence/LuxMapDbContext.cs:79`, `:88`, `:105`, `:113`)
- DB có trigger `BEFORE UPDATE OR DELETE OR TRUNCATE`, gọi `luxmap_reject_processing_mutation()`, lỗi SQLSTATE `55000`. Hàm có ngoại lệ `luxmap.audit_purge='on'`; không nên mô tả là tuyệt đối không thể sửa bởi thao tác đặc quyền. (`src/LuxMap.Persistence/Migrations/20261002095348_AddSurveyProcessing.cs:301`)
- Chỉ implement interface **không tạo trigger DB tự động**; migration phải thêm trigger cho cả model và point. (`src/LuxMap.Persistence/LuxMapDbContext.cs:105`; `src/LuxMap.Persistence/Migrations/20261003172809_AddSurveyPublication.cs:384`)

**Danh mục không thuộc xã:**

- Model/curve không có `commune_id`, không implement `ICommuneScoped`: không cần ngoại lệ cho hai chốt commune hiện có, vì một chốt quét interface, chốt kia quét cột. (`src/LuxMap.Persistence/Conventions/CommuneScopeBuilderExtensions.cs:56`; `src/LuxMap.Persistence/Conventions/CommuneReferenceBuilderExtensions.cs:93`)
- `CommuneReferenceTests` cũng quét theo cột; `ModelDefaultValueTests` quét mọi model nhưng kiểm default của value type, không bắt mọi entity phải thuộc xã. (`tests/LuxMap.Api.Tests/CommuneReferenceTests.cs:31`; `tests/LuxMap.Persistence.Tests/ModelDefaultValueTests.cs:40`)
- Tránh đặt tên cột như `model_version` một cách vô ý: test version quét tên hậu tố `%model_version`/`%artifact_version`, không chỉ FK registry. Tên `source_revision` hoặc `revision` cần được chốt theo nghĩa nghiệp vụ. (`tests/LuxMap.Api.Tests/VersionedResultColumnTests.cs:28`)

**ID và khoá — đề xuất:**

- Có hai tiền lệ: ID hiển thị prefix của tài sản và `bigint identity always` của registry. Đề xuất model là tài sản danh mục có ID prefix do DB sinh; prefix/độ rộng cụ thể **chưa chốt**, không tự thêm vào khoá hiện có. Nếu chọn bigint theo registry, phải chốt kiểu wire và khả năng biểu diễn trên WP5. (`src/LuxMap.Modules.Assets/Configurations/AssetConfigurations.cs:196`, `:266`; `src/LuxMap.Persistence/Versions/ArtifactVersion.cs:73`; `CLAUDE.md:116`)
- Point dùng PK ghép `(luminaire_model_id, side, width_height_ratio)`; không cần ID hiển thị riêng. Khóa này ngăn trùng x trong mỗi phía; thứ tự lấy bằng x. Đây là đề xuất từ dạng bảng con D-3. (`.ai/tasks/ROAD-ILLUMINANCE.md:131`)
- Đề xuất unique model theo **hãng + mã mẫu + biến thể quang học + công suất + revision**, các thành phần khoá bắt buộc và chuẩn hoá rõ. Không dùng riêng tên hãng/mã vì ticket cho phép nhiều biến thể; không nhét toàn bộ quang thông/đường cong vào khoá. (`.ai/tasks/ROAD-ILLUMINANCE.md:127`)
- Cần chốt quy tắc hoa/thường, khoảng trắng, revision và nhập trùng đồng thời; tiền lệ registry dùng unique `(component, version)`. (`src/LuxMap.Persistence/Versions/ArtifactVersion.cs:78`, `:104`)

**Bảng con bất biến chưa đồng nghĩa tập đường cong bất biến:** marker/trigger chặn sửa/xoá point nhưng vẫn cho **INSERT thêm point**. Đề xuất tạo model và toàn bộ points trong một transaction, không có API append; nếu yêu cầu DB bảo vệ cả tập sau công bố thì cần thêm cơ chế đóng tập, chẳng hạn số điểm khai ở header và constraint trigger kiểm cuối transaction. Chỉ service validation chưa chặn SQL ngoài service. (`src/LuxMap.Persistence/LuxMapDbContext.cs:107`; `.ai/tasks/ROAD-ILLUMINANCE.md:129`, `:131`)

CHECK từng hàng kiểm được miền x/U/side; không đủ kiểm điểm gốc, tính đơn điệu hay tổng cực đại hai phía vì chúng liên quan nhiều hàng. Cần validation toàn bộ curve; nếu muốn DB bảo đảm tất cả thì phải bổ sung trigger, không ghi nhầm thành CHECK thường. (`.ai/tasks/ROAD-ILLUMINANCE.md:131`)

**Ngừng dùng mẫu sai — đề xuất append-only:** thêm bản ghi thu hồi trỏ model cũ, lý do/người/thời điểm và model thay thế nếu có; không update `is_active` trên model. Danh mục chọn mới loại mẫu bị thu hồi; đọc lịch sử vẫn mở được. Quyền thu hồi, tính estimate với fixture còn trỏ mẫu cũ và khả năng huỷ thu hồi cần Mỹ chốt. (`.ai/tasks/ROAD-ILLUMINANCE.md:129`, `:134`)

**4. D-4 — capability**

`ReadNetwork` hiện cho cả bốn vai trò; `ManageAssets` chỉ manager. Hai capability đủ cho **đúng hai thao tác D-4 đề xuất**: đọc và tạo; không cần thêm capability chỉ để đặt tên riêng. Chúng chưa trả lời ai được thu hồi mẫu dùng chung. (`src/LuxMap.Shared/Authorization/LuxMapPolicies.cs:141`, `:144`; `.ai/tasks/ROAD-ILLUMINANCE.md:134`)

- Giữ nguyên tập role thì không cần sửa expected matrix; cần thêm test literal cho **từng endpoint mới**, vì probe hiện tại chỉ gọi endpoint đại diện. (`tests/LuxMap.Shared.Tests/CapabilityMatrixTests.cs:23`, `:26`; `tests/LuxMap.Api.Tests/RoleCapabilityMatrixTests.cs:49`, `:52`)
- Nếu đổi tập role hoặc thêm capability thu hồi: sửa cả hai bộ literal trên. `CapabilityPolicyCoverageTests` kiểm metadata policy và đăng ký, không thay test đúng quyền nghiệp vụ của endpoint mới. (`tests/LuxMap.Api.Tests/CapabilityPolicyCoverageTests.cs:45`, `:127`)
- “Không sửa/xoá mẫu của người khác” nên đổi thành **không sửa/xoá bất kỳ mẫu đã ghi nào**, kể cả mẫu mình tạo, để khớp D-2. (`.ai/tasks/ROAD-ILLUMINANCE.md:129`, `:134`)

**5. D-8 — cột bị che trên tuyến liên xã**

Predicate chính xác cho tài sản là:

```text
CurrentCommuneScope.IsSystemWide
OR CurrentCommuneScope.CommuneIds.Contains(candidate.CommuneId)
```

Không kiểm commune của tuyến để mở quyền đọc cột. Predicate assignee chỉ thêm cho entity implement `IAssigneeScoped`; ba tài sản không dùng nó. (`src/LuxMap.Persistence/Conventions/CommuneScopeBuilderExtensions.cs:101`, `:111`; `src/LuxMap.Modules.Assets/Entities/Pole.cs:29`; `src/LuxMap.Modules.Assets/Entities/Fixture.cs:28`; `src/LuxMap.Modules.Assets/Configurations/AssetConfigurations.cs:99`)

`CommuneFilter.Narrow` chỉ kiểm xã client yêu cầu: không truyền → không thu hẹp thêm; có xã ngoài scope → 403; không bao giờ mở rộng scope. Nó **không phát hiện thiếu cột trên tuyến**. (`src/LuxMap.Shared/Authorization/CommuneFilter.cs:27`, `:37`, `:42`)

Tuyến có commune A, cột có thể thuộc B hợp lệ vì FK pole→segment không ghép commune. Caller A thấy tuyến và hai đầu A nhưng cột giữa B bị filter loại. Ví dụ logic chainage `[0,30,60,90]`, cột 30 bị che: dùng phần nhìn thấy cho d trung bình ra `90/2=45` thay vì `90/3=30`. Đây là minh hoạ suy luận, **chưa tái hiện DB**. (`src/LuxMap.Modules.Assets/Configurations/AssetConfigurations.cs:224`, `:246`; `.ai/tasks/ROAD-ILLUMINANCE.md:75`)

Đã có tiền lệ đọc bỏ filter chỉ để tính kiểm tra: reroute tuyến đếm toàn bộ cột lệch, rồi chỉ liệt kê ID nhìn thấy. Nhưng response hiện còn trả tổng `pole_count`; **không sao chép response này cho D-8** vì ticket cấm lộ số lượng cột ẩn. Test hiện cố ý chấp nhận số đếm đó. (`src/LuxMap.Modules.Assets/Crud/AssetCrudService.cs:550`, `:563`; `tests/LuxMap.Api.Tests/SegmentPoleMembershipTests.cs:259`, `:276`)

| Phương án để Mỹ chọn | Cách chặn | Ưu/nhược và mức lộ |
|---|---|---|
| **A. Kiểm tra tồn tại nội bộ** | Sau lookup tuyến/hai đầu có scope, query bỏ filter chỉ trả boolean có cột ngoài scope trong khoảng; nếu có thì dừng trước trả metrics | Chính xác hơn cho đoạn; không lộ ID/count/toạ độ nhưng việc từ chối vẫn tiết lộ một bit. Gộp lý do chung chỉ giảm độ rõ, không xoá suy luận khi dò nhiều đoạn |
| **B. Chặn theo loại tuyến/quyền trước khi xét cột ẩn** | Từ chối mọi estimate `inter_commune` cho caller không có quyền bao phủ được xác lập; bản tối giản từ chối tất cả caller scope hữu hạn trên loại tuyến này | Không phụ thuộc sự tồn tại cột ẩn, giảm kênh dò dữ liệu; bảo thủ, chặn cả đoạn thực tế nằm trọn trong một xã. Cần chính sách quyền mới vì admin hiện cũng chỉ có scope rộng, không phải manager |
| **C. Kiểm đủ quyền cho toàn tuyến** | Query nội bộ kiểm mọi cột của tuyến đều thuộc scope, rồi mới xét đoạn | Đơn giản, chặn được cột thiếu GPS; từ chối cả khi cột ẩn nằm ngoài đoạn. Vẫn lộ bit về toàn tuyến nếu kết quả phụ thuộc dữ liệu |

Các phương án là **đề xuất**, dựa trên scope hiện có và yêu cầu không lộ D-8; chưa chọn phương án. (`src/LuxMap.Shared/Authorization/CommuneScope.cs:24`; `.ai/tasks/ROAD-ILLUMINANCE.md:144`)

**Lỗ hổng yêu cầu cần chốt:** cột không có GPS thì không biết có nằm “giữa hai đầu” hay không. Đề xuất chặn nếu có bất kỳ cột chưa GPS trên tuyến, hoặc bổ sung thứ tự vị trí được xác minh độc lập; không thể chỉ lọc chainage giữa hai đầu rồi tuyên bố đã xét đủ. (`src/LuxMap.Modules.Assets/Entities/Pole.cs:77`; `.ai/tasks/ROAD-ILLUMINANCE.md:144`)

Mọi kiểm đủ quyền và đọc đầu vào cần chung snapshot nhất quán, tránh cột đổi xã/tuyến/toạ độ giữa hai query. Tiền lệ Survey dùng transaction `RepeatableRead`; tính đúng đồng thời ở endpoint mới **CHƯA XÁC MINH**. (`src/LuxMap.Modules.Survey/Processing/SurveyChainageQuery.cs:38`)

**6. Nơi đặt calculator và SQL chainage**

Đề xuất đặt calculator thuần, service điều phối và query chuyên biệt **trong Assets**; dùng Persistence cho `DbContext`/spatial. Assets hiện chỉ tham chiếu Shared, Persistence, Identity; port ghi rõ không được tham chiếu ngược Survey. (`src/LuxMap.Modules.Assets/LuxMap.Modules.Assets.csproj:4`; `src/LuxMap.Modules.Assets/ISurveyCorridor.cs:8`)

Có thể dùng lại **`ISurveyCorridor.RouteCorridorM`**, vì implementation trả đúng setting Survey đang dùng. Port chỉ cấp ngưỡng, không thực hiện query hoặc kiểm membership. (`src/LuxMap.Modules.Assets/ISurveyCorridor.cs:17`; `src/LuxMap.Modules.Survey/Processing/SurveyCorridor.cs:7`)

SQL chainage tham khảo:

```text
ST_LineLocatePoint(ST_Transform(route.geom,3405), ST_Transform(pole.geom,3405))
× ST_Length(ST_Transform(route.geom,3405))
```

Đây là đúng phép chiếu hiện có; không dùng `RoadSegment.LengthM` khai báo làm chiều dài để nhân fraction. (`src/LuxMap.Modules.Survey/Processing/SurveyChainageQuery.cs:84`; `src/LuxMap.Modules.Assets/Entities/RoadSegment.cs:55`)

Không gọi nguyên `SurveyChainageQuery.Poles`: query đó lọc bbox, xã, data source và khoảng cách hành lang, khiến cột lỗi biến mất trước khi kiểm. Query estimate phải giữ tập ứng viên và đánh dấu lỗi; kiểm toàn vẹn không được chỉ nhìn tập đã qua lọc không gian. Chỉ scalar chainage/khoảng cách rời SQL; geometry 3405 không ra response. (`src/LuxMap.Modules.Survey/Processing/SurveyChainageQuery.cs:87`, `:93`; `docs/agents/traps/spatial-map.md:25`, `:37`)

**7. Phác API, lỗi, migration và rollback**

**Đề xuất bề mặt:** giữ GET estimate của D-11; tên route danh mục dưới đây là đề xuất mới, chưa tồn tại được xác minh. (`.ai/tasks/ROAD-ILLUMINANCE.md:152`, `:11`)

```text
GET  /api/v1/assets/luminaire-models
GET  /api/v1/assets/luminaire-models/{id}
POST /api/v1/assets/luminaire-models
GET  /api/v1/assets/segments/{segment_id}/illuminance-estimate
     ?from_pole_id=...
     &to_pole_id=...
     &single_side_confirmed=true
     &positions_verified=true
     &tilt_matches_curve=true
```

POST model nhận metadata D-2 cùng toàn bộ `street_points[]`, `house_points[]`; mỗi point có `width_height_ratio`, `utilization_factor`. Dùng hai mảng tránh phải đưa enum `street|house` ra wire, nhưng vẫn phải duyệt shape mới. (`.ai/tasks/ROAD-ILLUMINANCE.md:127`, `:131`)

Response estimate đề xuất gồm:

```text
computable, eavg_lux
formula_version
inputs:
  segment_id, from_pole_id, to_pole_id, data_source
  road_width_m, maintenance_factor, maintenance_factor_basis
  luminaire_model_id, luminous_flux_lm, curve_tilt_deg
  mounting_height_m, luminaire_offset_m
  pole_ids[], fixture_ids[], lamp_watt, rated_watt, lamp_count
  chainages_m[], spacings_m[], mean_spacing_m
  max_spacing_deviation_ratio, spacing_tolerance_ratio
  curve_points_used, interpolation_arguments, utilization_factor
  confirmations, spacing_source
reasons[], warnings[]
```

Đây là shape đề xuất để đáp ứng “toàn bộ đầu vào”, phiên bản công thức và cảnh báo; khi D-8 không đạt, không trả các ID/metrics có thể suy ra tài sản ẩn. `computable=false` phải có `eavg_lux=null`; U/d không được trình bày như kết quả hợp lệ khi điều kiện tương ứng thất bại. (`.ai/tasks/ROAD-ILLUMINANCE.md:115`, `:146`, `:154`)

| Trường hợp | Mã/hành vi đề xuất |
|---|---|
| Query sai, thiếu xác nhận, giá trị trường sai | 400 `VALIDATION_FAILED`, theo tiền lệ validation tài sản |
| Tuyến/hai đầu không tồn tại hoặc ngoài scope | 404 `ASSET_NOT_FOUND` |
| Yêu cầu xã ngoài scope ở endpoint có lọc xã | 403 `COMMUNE_FORBIDDEN` |
| Đầu vào hợp lệ nhưng không tính được | 200 + reason code nghiệp vụ **mới, cần chốt**, không biến thành exception |
| Model revision trùng/thu hồi đua nhau | Đề xuất 409; tên error code **CHƯA XÁC MINH**, không tự giả định đã có |

Nguồn các mã hiện có: `src/LuxMap.Modules.Assets/Crud/AssetCrudService.cs:500`, `:1445`; `src/LuxMap.Shared/Authorization/CommuneFilter.cs:45`. Hành vi 200 không tính được: `.ai/tasks/ROAD-ILLUMINANCE.md:154`.

**Migration dự kiến, chưa phải schema DB thật:**

| Bảng | Thêm/kiểm |
|---|---|
| `pole` | Nullable double H/o; H > 0; o cho phép âm; cả hai hữu hạn |
| `road_segment` | Nullable double W/K, text căn cứ; W > 0; 0 < K ≤ 1; K/căn cứ cùng null hoặc cùng có; căn cứ trim không rỗng |
| `fixture` | Nullable model ID cùng kiểu PK model; FK `Restrict`; index FK |
| `luminaire_model` | PK, metadata D-2, nguồn/revision, công suất/quang thông > 0 hữu hạn, góc hữu hạn, unique danh tính phiên bản |
| Curve points | PK ghép model/side/x; FK model `Restrict`; x ≥ 0, 0 ≤ U ≤ 1, hữu hạn; CHECK side |
| Thu hồi nếu được duyệt | Model FK `Restrict`, unique model bị thu hồi; model thay thế nullable; tác giả/lý do/thời gian |
| Bất biến | Marker EF và trigger DB cho header/point/thu hồi; cơ chế ngăn append curve cần chốt riêng |

Căn cứ phạm vi cột: `.ai/tasks/ROAD-ILLUMINANCE.md:124`, `:127`, `:131`. Quy tắc finite/CHECK nullable: `docs/agents/traps/migrations.md:71`, `:105`. Không tự chốt giới hạn H/W/góc hay độ dài chuỗi khi ticket chưa nêu.

Không backfill/default các đầu vào mới; giữ nguyên index commune, GIST và unique fixture đang dùng. Unique fixture hiện là `(pole_id,slot) WHERE removed_date IS NULL`, kết hợp CHECK slot active. (`.ai/tasks/ROAD-ILLUMINANCE.md:112`; `src/LuxMap.Modules.Assets/Configurations/AssetConfigurations.cs:60`, `:222`, `:311`, `:317`)

**PLAN:** sau `app_user` nếu model có FK tác giả; thứ tự model → points → thu hồi, tất cả trước `fixture`. Parent thay thế cũng phải được chép. Không lọc bỏ model chỉ vì tác giả không nằm trong nhóm user được chép mà vẫn giữ fixture tham chiếu nó; cần preflight tương tự vấn đề registry hiện có. (`scripts/copy_dev_to_supabase.py:89`, `:95`, `:103`, `:387`)

**Rollback:** ưu tiên rollback application nhưng giữ schema bổ sung. Nếu chạy `Down()`: bỏ FK/index fixture mới trước, bỏ bảng con/thu hồi rồi model, cuối cùng các cột; mất dữ liệu mới, phải có cảnh báo và backup. Không xoá function bất biến dùng chung. `Up/Down` phải đọc đối xứng trước apply. (`docs/agents/traps/migrations.md:5`; `.ai/tasks/ROAD-ILLUMINANCE.md:185`; `src/LuxMap.Persistence/Migrations/20261002095348_AddSurveyProcessing.cs:301`)

**WP5/WP6:** WP5 cần form, chọn model, xác nhận và hiển thị reasons/inputs; WP6 không cần thay đổi nếu D-1 chỉ xuất ở API tài sản và bundle giữ map properties. Hành vi client thật **CHƯA XÁC MINH**. (`.ai/tasks/ROAD-ILLUMINANCE.md:27`, `:126`; `tests/LuxMap.Api.Tests/SyncTests.cs:194`)

**8. Đánh giá D-1…D-12 và thiếu sót ticket**

| D-item | Khuyến nghị | Lý do/nghiên cứu cần bổ sung |
|---|---|---|
| **D-1** | **Đồng ý có bổ sung** | Nơi lưu phù hợp mô hình vị trí cột/bộ đèn thay được; cần chốt H/o có phải rà lại sau thay bộ đèn và map detail có bị loại khỏi phạm vi emit. (`src/LuxMap.Modules.Assets/Entities/Fixture.cs:9`; `.ai/tasks/ROAD-ILLUMINANCE.md:124`) |
| **D-2** | **Sửa** | Chốt identity/revision, chuẩn hoá unique, thu hồi append-only và chính sách toàn cục; interface không tự bảo vệ DB. (`src/LuxMap.Persistence/LuxMapDbContext.cs:105`; `.ai/tasks/ROAD-ILLUMINANCE.md:127`) |
| **D-3** | **Sửa** | Phân biệt bất biến point và bất biến tập; quy tắc nhiều hàng cần validation/trigger. Nên dùng hai mảng để tránh enum wire mới. (`.ai/tasks/ROAD-ILLUMINANCE.md:131`; `src/LuxMap.Persistence/LuxMapDbContext.cs:107`) |
| **D-4** | **Đồng ý có điều kiện** | Capability đủ cho đọc/thêm; không đủ quyết định governance thu hồi mẫu chung. Cấm sửa/xoá cả mẫu của chính mình. (`src/LuxMap.Shared/Authorization/LuxMapPolicies.cs:141`, `:144`) |
| **D-5** | **Đồng ý có bổ sung** | W/K theo tuyến là giới hạn hợp lý, nhưng hiện không có trường chứng minh chúng không đổi dọc tuyến; cần xác nhận và cảnh báo khi đổi model. (`.ai/tasks/ROAD-ILLUMINANCE.md:136`) |
| **D-6** | **Sửa** | 10% chưa có bằng chứng thực địa; chốt nơi cấu hình, biên `≤`, dương tính của d và xử lý sai số số học. (`.ai/tasks/ROAD-ILLUMINANCE.md:138`) |
| **D-7** | **Giữ A tạm, chưa chốt A/B** | Pole chưa có nguồn/độ chính xác vị trí; không thể dùng xác nhận để chứng minh GPS đủ tốt. Dữ liệu thực tế chưa khảo sát. (`src/LuxMap.Modules.Assets/Entities/Pole.cs:71`, `:77`; `.ai/tasks/ROAD-ILLUMINANCE.md:140`) |
| **D-8** | **Sửa bắt buộc** | Chọn mức lộ thông tin, xử lý cột thiếu GPS không định vị được trong đoạn và snapshot đồng thời. Không tự chọn A/B/C ở mục 5. (`.ai/tasks/ROAD-ILLUMINANCE.md:144`; `src/LuxMap.Modules.Survey/Processing/SurveyChainageQuery.cs:38`) |
| **D-9** | **Đồng ý có điều kiện** | Xác nhận góc là dữ liệu người gọi, phải trả lại cùng góc nguồn; nếu khác góc thì không tính. (`.ai/tasks/ROAD-ILLUMINANCE.md:148`) |
| **D-10** | **Sửa nhẹ** | Cho gán lệch nhưng chặn tính hợp lý; phải định nghĩa `rated_watt` là công suất một bóng hay cả bộ. Bản đầu count=1 giảm mơ hồ nhưng danh mục dùng lâu dài vẫn cần rõ. (`src/LuxMap.Modules.Assets/Entities/Fixture.cs:51`; `.ai/tasks/ROAD-ILLUMINANCE.md:150`) |
| **D-11** | **Đồng ý có bổ sung** | GET phù hợp phép tính không lưu; bổ sung reason schema, confirmations bắt buộc true, cùng tuyến, hai đầu khác nhau và quy tắc snapshot. (`.ai/tasks/ROAD-ILLUMINANCE.md:152`) |
| **D-12** | **Đồng ý, sửa diễn đạt** | Presence là ngoại lệ cho trường mới, không đổi PUT cũ; workbook fixtures có match/unchanged, không hoàn toàn insert-only. (`src/LuxMap.Modules.Assets/Crud/AssetContracts.cs:235`; `src/LuxMap.Modules.Assets/Import/AssetImportService.cs:669`) |

Các chỗ còn sai/thiếu cần ghi lại:

- Mệnh đề “import bóng chỉ thêm mới” thiếu ngoại lệ workbook; tiền lệ `rated_lifetime_hours` chỉ đúng ở PUT, không có import/export. (`.ai/tasks/ROAD-ILLUMINANCE.md:156`; `src/LuxMap.Modules.Assets/Import/AssetImportService.cs:669`; `src/LuxMap.Modules.Assets/Export/AssetExportWorkbook.cs:81`)
- “Thiếu toạ độ trong đoạn” chưa xác định được membership; tuyến cũng có thể chưa có hình, phải có reason riêng trước tính chainage. (`.ai/tasks/ROAD-ILLUMINANCE.md:145`; `src/LuxMap.Modules.Assets/Entities/RoadSegment.cs:68`)
- Chưa định nghĩa tolerance khi so H/o, chainage trùng và công suất; không nên dùng tolerance khoảng cách để hợp thức hoá sai khác H/o ngoài quy định. (`.ai/tasks/ROAD-ILLUMINANCE.md:89`, `:146`, `:150`)
- “Nhiều data_source” chưa nói kiểm cột, fixture hay cả tuyến. Các nguồn này có thể độc lập; DTO active fixture ghi rõ nguồn của riêng bộ đèn. (`src/LuxMap.Modules.Assets/Crud/AssetContracts.cs:545`, `:578`; `.ai/tasks/ROAD-ILLUMINANCE.md:145`)
- Chưa chốt nguồn cấu hình ngưỡng đều, version công thức, thu hồi mẫu, audit cho danh mục toàn cục và giới hạn kích thước curve/request. Audit hiện yêu cầu commune và enum entity chưa có luminaire model. (`src/LuxMap.Persistence/Audit/AuditEvent.cs:14`, `:38`; `.ai/tasks/ROAD-ILLUMINANCE.md:115`, `:138`)
- Export→import không phải round-trip toàn bộ dữ liệu trong mọi trường hợp: tài sản thiếu ref bị loại, nhiều xã không nạp lại một lần, nguồn upload có thể đổi nguồn tài sản. Tiêu chí cần giới hạn dataset hợp lệ cho round-trip D-1. (`docs/templates/README.md:73`)
- Độ tin cậy GPS và việc giãn SEG-040/041 vẫn **CHƯA XÁC MINH**; không dùng kết quả hình học trong hệ thống làm bằng chứng khoảng cách thực địa. (`.ai/tasks/ROAD-ILLUMINANCE.md:34`, `:103`)

**9. Chia Phase 2 BE thành commit độc lập**

Các commit sau chỉ bắt đầu khi Mỹ chốt D-item và có dữ liệu đoạn thử; mỗi commit cập nhật tracking, kiểm diff và verification tương ứng. Đây là kế hoạch, **chưa chạy test**. (`.ai/tasks/ROAD-ILLUMINANCE.md:110`, `:117`; `CLAUDE.md:49`)

| Commit đề xuất | Nội dung | Test cần đi cùng |
|---|---|---|
| `docs(illuminance): record approved design` | Ghi quyết định đã duyệt, shape/lỗi, D-8, unique/thu hồi, cấu hình, giới hạn | Review đối chiếu D-item; không sửa Contract khi chưa duyệt. (`.ai/tasks/ROAD-ILLUMINANCE.md:117`) |
| `feat(assets): add illuminance schema` | Entity/config/migration nullable, model/points/thu hồi đã duyệt, trigger, PLAN, ERD | DB miền giá trị/finite/K-căn cứ; FK/unique; EF và SQL bất biến; chống append nếu yêu cầu; Up/Down và PLAN. (`.ai/tasks/ROAD-ILLUMINANCE.md:112`, `:118`, `:180`) |
| `feat(assets): expose luminaire catalog` | Đọc/tạo danh mục và thu hồi nếu được duyệt; tạo curve atomically | Literal quyền bốn role; duplicate race; curve gốc/đơn điệu/tổng; rollback khi point lỗi; global read không lộ dữ liệu tác giả không cần thiết. (`.ai/tasks/ROAD-ILLUMINANCE.md:127`, `:131`, `:134`) |
| `feat(assets): support illuminance fields in inventory` | POST/PUT, DTO/projection tài sản, kiểm model | Thiếu/null/value từng PUT; K/căn cứ sau merge; fixture đã tháo; retire+tạo mới không kế thừa; map properties giữ nguyên. (`.ai/tasks/ROAD-ILLUMINANCE.md:126`, `:156`, `:181`) |
| `feat(assets): round-trip illuminance inventory data` | CSV/GeoJSON/workbook, export, template và hướng dẫn | File cũ; blank giữ; sai kiểu GeoJSON; workbook match model; export-import cùng xã/nguồn đủ ref; rollback workbook. (`src/LuxMap.Modules.Assets/Import/AssetImportWorkbook.cs:80`; `.ai/tasks/ROAD-ILLUMINANCE.md:181`) |
| `feat(assets): add illuminance calculator` | Hàm thuần nội suy U và Eavg | Ba bộ chuẩn, biên đường cong, không ngoại suy, thiếu house, o≥W, finite và d>0. (`.ai/tasks/ROAD-ILLUMINANCE.md:77`, `:174`) |
| `feat(assets): add scoped illuminance estimate` | Query chainage, snapshot, gate D-8 đã chọn, kiểm điều kiện, endpoint/inputs/reasons | PostGIS thật: đảo hai đầu, cột ẩn/thiếu GPS/ngoài hành lang, mixed source, thiếu fixture/model, spacing/H/o/watt sai; không trả số khi lỗi; không thay status/fault/baseline. (`.ai/tasks/ROAD-ILLUMINANCE.md:176`, `:179`, `:184`) |
| `docs(api): publish illuminance contract artifacts` | OpenAPI sinh/lint, tài liệu consumer, kết quả pilot và rollback | Chạy kiểm tra liên quan, full test theo yêu cầu ticket, so phép tính tay pilot, ghi output/exit code thật. (`.ai/tasks/ROAD-ILLUMINANCE.md:186`, `:187`) |

Test ghi tài sản phải ở `AssetDatabaseCollection`, dùng host PostGIS riêng và teardown đúng FK; mỗi chốt mới có phá thử. Không có kiểm chứng thực thi nào được tuyên bố trong báo cáo này. (`docs/agents/traps/testing.md:5`, `:35`; `CLAUDE.md:302`)