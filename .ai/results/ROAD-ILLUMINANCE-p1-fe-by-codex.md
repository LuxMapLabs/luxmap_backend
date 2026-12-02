**Báo cáo khảo sát WEB — ROAD-ILLUMINANCE, Phase 1**

✅ Đã khảo sát tĩnh, chỉ đọc; đã đọc `CLAUDE.md` và `RULES.md`. Không sửa file, commit, truy cập mạng, cài gói, chạy build/test hoặc mở file secret. Quy định types sinh tự động và luồng Redux-Saga nằm tại `CLAUDE.md:10`, `RULES.md:7`, `RULES.md:29`.

⚠️ Chưa xác minh runtime, BE, DB, Contract/OpenAPI hoặc trạng thái `dev` mới nhất. Các nội dung đó ghi **CHƯA XÁC MINH**; báo cáo phản ánh mã nguồn trong worktree được cung cấp.

Để rút gọn dẫn chứng, dùng các tiền tố sau; mỗi tham chiếu bên dưới vẫn chỉ rõ file và dòng:

- `P` = `src/pages/assets`
- `F` = `src/feature/assets`
- `H` = `src/hooks/assets`
- `T` = `src/types/assets`
- `U` = `src/utils/assets`
- `Q` = `src/test/01-asset-qr-gps`

**1. Luồng tạo / sửa / xem và điểm đổi D-1**

| Đối tượng | Luồng hiện tại và điểm nối |
|---|---|
| Cột — tạo | `PolesTab` mở `AddPoleModal`, truyền callback → `useAssetData.handleAddPoles` dựng `CreatePoleRequest` → dispatch `createPolesBulkRequest` → saga gọi `assetAPI.createPole` → `POST /assets/poles`. Types: `CreatePoleRequest`, `PoleListItem`. Dẫn chứng: `P/components/poles/PolesTab.tsx:435`, `H/useAssetData.ts:138`, `F/assetSaga.ts:457`, `F/assetAPI.ts:143`, `T/poles.ts:10`. |
| Cột — sửa | `EditPoleModal.onSave` → `PolesTab.handleSavePole` → hook → `poleUpdateRequest` → `handleUpdatePole` → `PUT /assets/poles/{id}`. Dẫn chứng: `P/components/poles/components/EditPoleModal.tsx:448`, `P/components/poles/PolesTab.tsx:208`, `H/useAssetData.ts:173`, `U/poleUpdateRequest.ts:4`, `F/assetSaga.ts:487`, `F/assetAPI.ts:151`. |
| Cột — xem | Saga tải danh sách cột → store → hook → `PolesTab` giữ cột đang xem, truyền vào `PoleDetailModal`; đường xem này dùng item danh sách. Dẫn chứng: `F/assetSaga.ts:157`, `H/useAssetData.ts:84`, `P/components/poles/PolesTab.tsx:412`, `P/components/poles/PolesTab.tsx:457`. |
| Bộ đèn — tạo | `FixturesTab` → `AddFixtureModal` dựng `CreateFixtureRequest[]` → hook dispatch → saga gọi POST từng bộ đèn. Dẫn chứng: `P/components/fixtures/FixturesTab.tsx:307`, `P/components/fixtures/components/AddFixtureModal.tsx:174`, `H/useAssetData.ts:191`, `F/assetSaga.ts:788`, `F/assetAPI.ts:233`. |
| Bộ đèn — sửa | Dùng lại **`AddFixtureModal` với `editFixture`**, không có form sửa riêng → callback → hook → saga → `PUT /assets/fixtures/{id}`. Dẫn chứng: `P/components/fixtures/FixturesTab.tsx:316`, `P/components/fixtures/components/AddFixtureModal.tsx:145`, `H/useAssetData.ts:196`, `F/assetSaga.ts:805`, `F/assetAPI.ts:241`. |
| Bộ đèn — xem | Hook dựng danh sách từ `pole.active_fixture`, thêm thông tin cột và đặt `removed_date: null` → `FixtureDetailModal`. Đây không phải danh sách đầy đủ lịch sử bộ đèn. Dẫn chứng: `H/useAssetData.ts:115`, `P/components/fixtures/FixturesTab.tsx:299`. |
| Tuyến — tạo / sửa | `AddSegmentModal` / `EditSegmentModal` → callback của `SegmentsTab` → hook dựng request → saga → POST / PUT tuyến. Dẫn chứng: `P/components/segments/SegmentsTab.tsx:187`, `P/components/segments/SegmentsTab.tsx:73`, `H/useAssetData.ts:263`, `H/useAssetData.ts:280`, `F/assetSaga.ts:739`, `F/assetSaga.ts:754`, `F/assetAPI.ts:209`. |
| Tuyến — xem | `SegmentsTab` truyền `SegmentListItem` vào `SegmentDetailModal`; modal lấy cột từ store. Có API detail riêng, nhưng saga detail hiện chỉ giữ `geom_wkt`. Dẫn chứng: `P/components/segments/SegmentsTab.tsx:200`, `P/components/segments/components/SegmentDetailModal.tsx:23`, `F/assetAPI.ts:65`, `F/assetSaga.ts:729`. |

Điểm thay đổi nếu D-1 được duyệt:

| Trường đề xuất | Những điểm phải nối xuyên suốt |
|---|---|
| `Pole.mounting_height_m`, `luminaire_offset_m` | DTO create/update/list/detail sinh lại; form thêm/sửa và màn xem cột; mapper create trong hook, mapper PUT; workbook. Hiện các DTO và mapper chưa có hai trường này. `T/poles.ts:10`, `T/poles.ts:51`, `T/poles.ts:114`, `H/useAssetData.ts:142`, `U/poleUpdateRequest.ts:4`. |
| `Fixture.luminaire_model_id` | DTO create/update/read, `AddFixtureModal` cả hai chế độ, màn xem, mapper tạo bộ đèn kèm cột nếu vẫn sử dụng đường đó, workbook. Hiện chưa có trường này. `T/fixtures.ts:7`, `T/fixtures.ts:20`, `T/fixtures.ts:37`, `P/components/fixtures/components/AddFixtureModal.tsx:151`, `H/useAssetData.ts:153`. |
| `RoadSegment.road_width_m`, `maintenance_factor`, `maintenance_factor_basis` | DTO create/update/list/detail, form thêm/sửa/xem tuyến, mapper request trong hook, workbook; nếu BE chỉ trả trường mới ở detail thì phải mở rộng store detail. `T/segments.ts:7`, `T/segments.ts:18`, `T/segments.ts:24`, `T/segments.ts:63`, `H/useAssetData.ts:264`, `H/useAssetData.ts:286`, `F/assetSlice.ts:247`. |

Đề xuất chỉ nối dữ liệu vào API tài sản như D-1; không cần đưa vào map properties. Quyết định phân bố trường list/detail của BE: **CHƯA XÁC MINH**; detail hiện bọc item danh sách ở `T/poles.ts:43`, `T/segments.ts:18`.

**2. Payload PUT, `null`, bỏ qua và spread**

| PUT | Luôn được dựng trong đường form hiện tại | Điều kiện / `null` / bỏ qua |
|---|---|---|
| Cột | `external_ref`, `segment_id`, `feeder_id`, `geom_wkt`, `near_sensitive_poi`, `data_source`, `note`. `U/poleUpdateRequest.ts:4`. | Tuyến/mạch rỗng → `null`; không có vị trí → `geom_wkt: null`; note thiếu → `null`; data source thiếu → `field`. Không gửi `commune_id`, thông tin bộ đèn, `feeder_source` và các trường D-1. `U/poleUpdateRequest.ts:5`, `T/poles.ts:114`. |
| Bộ đèn | `fixture_type`, `power_source`, `lamp_watt`, `lamp_count`, `install_date`, `warranty_expiry`, `note`. `P/components/fixtures/components/AddFixtureModal.tsx:151`. | Warranty rỗng → `null`; note trim rỗng → `null`; watt/count dùng fallback 100/1. Thiếu ngày lắp thì không submit. Không gửi `pole_id`, `data_source`, `removed_date`, mẫu đèn. `P/components/fixtures/components/AddFixtureModal.tsx:145`. |
| Tuyến — sửa từ form | `external_ref`, `segment_name`, `road_class`, `data_source`, `pole_ids`. `H/useAssetData.ts:286`. | `length_m` chỉ gửi khi `Number(...) > 0`; `geom_wkt` chỉ gửi khi tồn tại và là string, nên `null` bị bỏ qua. Không gửi xã hoặc các trường D-1. `H/useAssetData.ts:290`. |
| Tuyến — đồng bộ hình sau thao tác cột | Dựng riêng `external_ref`, `segment_name`, `road_class`, `length_m`, `geom_wkt`, `data_source`; không gửi `pole_ids` hay trường D-1. `F/assetSaga.ts:377`, `F/assetSaga.ts:401`. | Đây là đường PUT cần đưa vào kiểm thử tương thích D-12, dù người dùng chỉ sửa cột. `F/assetSaga.ts:515`. |

- API client chuyển nguyên `data` nhận được vào PUT; không tự merge response tại đây. `F/assetAPI.ts:151`, `F/assetAPI.ts:217`, `F/assetAPI.ts:241`.
- **Có spread object response ở tầng form/state:** sửa cột dùng `...pole`; sửa tuyến dùng `...rest` sau khi bỏ geometry/length; hook dựng bộ đèn dùng `...p.active_fixture`. `P/components/poles/components/EditPoleModal.tsx:448`, `P/components/segments/components/EditSegmentModal.tsx:289`, `H/useAssetData.ts:123`.
- **Trong các đường PUT đã khảo sát, không thấy spread toàn bộ response trực tiếp vào body cuối cùng:** mapper cột/tuyến liệt kê trường, form bộ đèn cũng liệt kê trường. `U/poleUpdateRequest.ts:4`, `H/useAssetData.ts:286`, `P/components/fixtures/components/AddFixtureModal.tsx:151`.
- **Nếu BE thực hiện đúng “không gửi = giữ”, form cũ không xoá các trường D-1:** chúng bị bỏ khỏi payload, kể cả PUT đồng bộ hình tuyến. Đây là suy luận có điều kiện từ các mapper trên; hành vi BE thực tế **CHƯA XÁC MINH**.
- Khi nâng cấp form, cần phân biệt **chưa thay đổi / nhập giá trị / chủ động xoá**; không áp dụng đại trà `value || null`. Đặc biệt `o = 0` hợp lệ theo ticket, trong khi code hiện dùng nhiều fallback `||`. Căn cứ triển khai hiện tại: `U/poleUpdateRequest.ts:6`, `P/components/fixtures/components/AddFixtureModal.tsx:154`.
- Tiền lệ `rated_lifetime_hours` mà ticket nhắc: **CHƯA XÁC MINH** trong phạm vi đọc này.

**3. Nhập số thập phân và validation**

- Trong phần đã khảo sát, **chưa xác minh được tiện ích dùng chung** xử lý đầy đủ dấu phẩy/dấu chấm, số âm và ô trống. Form sửa GPS đang `trim` → `parseFloat` → kiểm NaN/phạm vi → làm tròn sáu chữ số; không có bước chuẩn hoá dấu phẩy. `P/components/poles/components/EditPoleModal.tsx:352`.
- Theo cách gọi `parseFloat` hiện tại, chuỗi như `"-2,5"` có nguy cơ bị hiểu thành `-2`, chuỗi có đuôi chữ có nguy cơ chỉ lấy tiền tố số; đây là phân tích tĩnh, chưa chạy thử. Không nên dùng nguyên parser GPS cho H/o/W/K. `P/components/poles/components/EditPoleModal.tsx:364`.
- Form GPS phân biệt ô trống trước khi parse, chấp nhận số âm trong giới hạn toạ độ; nhưng giới hạn địa lý và làm tròn GPS không phù hợp các trường quang học. `P/components/poles/components/EditPoleModal.tsx:359`, `P/components/poles/components/EditPoleModal.tsx:372`.
- Bộ đèn hiện dùng select số nguyên cho watt/count, `parseInt` và fallback 100/1; không phải mẫu nhập số thực nullable. `P/components/fixtures/components/AddFixtureModal.tsx:342`, `P/components/fixtures/components/AddFixtureModal.tsx:151`.
- Schema import được các test hiện có gọi dùng Zod: `length_m` rỗng/null/undefined → undefined, rồi coerce number và positive; `lamp_count` rỗng → 1, số nguyên 1–4. Không có chuẩn hoá dấu phẩy ở các đoạn này. `src/validations/assetImport.schema.ts:108`, `src/validations/assetImport.schema.ts:229`, `Q/FixtureLampCount.test.tsx:13`.
- **Lưu ý luồng:** workbook hiện dùng `previewAssetWorkbook`, rồi gửi nguyên file; không có bằng chứng preview gọi schema import nói trên. Không nên coi test schema cũ là đã bảo vệ workbook hiện tại. `P/components/ImportAssetModal.tsx:297`, `P/components/ImportAssetModal.tsx:316`, `U/workbookPreview.ts:196`.

**Đề xuất, chưa chốt:** tái sử dụng mẫu xử lý rỗng trước khi coerce và cách trình bày lỗi hiện có; bổ sung parser số thực dùng chung trong phạm vi tài sản, kiểm toàn bộ chuỗi và `Number.isFinite`. Cho phép `o < 0`, giữ `0`, không fallback số đo; kiểm H/W dương, `0 < K ≤ 1`, K đi đôi căn cứ theo D-1. Quy tắc dấu phẩy, phân cách hàng nghìn và độ chính xác cần Contract chốt. Căn cứ tái sử dụng: `src/validations/assetImport.schema.ts:108`, `P/components/common/AssetModal.tsx:114`.

**4. Excel: cột viết cứng, preview, lỗi và cột lạ**

- Danh sách kỹ thuật viết cứng ở `ASSET_SHEETS`: tuyến có `external_ref`, `segment_name`, `road_class`, `length_m`, `geom_wkt`; cột có mã/liên kết tuyến/mạch, nguồn liên kết, geometry, POI, note; bộ đèn có mã cột, loại, nguồn điện, watt, ngày lắp, count, ngày tháo, warranty, note. Chưa có D-1. `U/workbookStyler.ts:39`, `U/workbookStyler.ts:132`, `U/workbookStyler.ts:181`.
- Nhãn lỗi viết cứng riêng trong `COLUMN_LABELS`; thêm cột mới cần cập nhật cả nơi này. `P/components/ImportAssetModal.tsx:42`.
- Preview đếm dòng có dữ liệu, kiểm header trống/lặp/thiếu bắt buộc, ô bắt buộc và mã enum; lỗi header làm bỏ bước kiểm dòng của sheet đó. Đây là preview kiểm tra và thống kê, không phải xem trước kết quả tính Eavg. `U/workbookPreview.ts:93`, `U/workbookPreview.ts:129`, `U/workbookPreview.ts:184`, `U/workbookPreview.ts:196`.
- Cột lạ **có dữ liệu** → lỗi, chặn nút nạp; cột lạ **trống** → không lỗi unsupported. Có test riêng cả hai trường hợp. `U/workbookPreview.ts:158`, `P/components/ImportAssetModal.tsx:321`, `Q/workbookPreview.test.ts:201`, `Q/workbookPreview.test.ts:222`.
- Nạp gửi nguyên `.xlsx` bằng multipart, kèm `data_source = field`; các quy tắc “ô trống giữ giá trị”, fixture chỉ thêm mới ở BE **CHƯA XÁC MINH**. `F/assetAPI.ts:254`.
- Lỗi/warning từng dòng được dịch trước khi hiển thị; translator dùng regex, câu chưa nhận diện được trả nguyên bản sau trim. `P/components/ImportAssetModal.tsx:243`, `U/translateImportMessage.ts:165`.
- Export lấy workbook BE và template FE, sau đó tân trang. Khi tân trang lỗi mới fallback file thô; thiếu cột đích chỉ bị bỏ qua, không ném lỗi. `F/assetSaga.ts:254`, `F/assetSaga.ts:271`, `U/workbookStyler.ts:738`.
- **Rủi ro D-12:** BE export cột mới nhưng template cũ không có thì giá trị bị bỏ khỏi file tải xuống sau tân trang. Test hiện tại còn kỳ vọng bỏ cột lạ. Cần đồng bộ template, metadata, preview, nhãn và test cùng thay đổi BE. `U/workbookStyler.ts:744`, `Q/workbookStyler.test.ts:469`.
- Nội dung binary template thực tế và việc export BE hiện có bảo toàn trường mới: **CHƯA XÁC MINH**; chỉ đọc được URL template tại `F/assetAPI.ts:280`.

**5. Vị trí giao diện và quyền**

Các vị trí dưới đây là **đề xuất**, không phải quyết định D-item:

| Chức năng | Vị trí đề xuất và khả năng dùng lại |
|---|---|
| Danh mục mẫu đèn | Tab trong trang tài sản, cạnh “Bộ đèn”; dùng cấu trúc tab hiện tại và modal chung. Có thể tách route đọc riêng nếu D-4 cần người ngoài `/assets` xem. Căn cứ: `P/AssetManagementPage.tsx:116`, `P/AssetManagementPage.tsx:249`, `P/components/common/AssetModal.tsx:32`. |
| Nhập đường cong U | Trong form **thêm phiên bản mẫu đèn**, gồm bảng điểm street/house và metadata nguồn; màn xem chỉ đọc theo tính bất biến D-2/D-3. Dùng khung/header/footer/error hiện có; component biên tập đường cong chuyên dụng **CHƯA XÁC MINH**. Căn cứ UI có thể dùng lại: `P/components/common/AssetModal.tsx:32`, `P/components/common/AssetModal.tsx:86`, `P/components/common/AssetModal.tsx:114`. |
| Tính Eavg | Nút từ chi tiết tuyến → modal riêng chọn hai cột, xác nhận và xem kết quả. Chi tiết tuyến đã có map và dữ liệu tuyến, nhưng bề ngang modal hiện `max-w-xl`; modal riêng tránh dồn thêm bảng đầu vào dài. `P/components/segments/components/SegmentDetailModal.tsx:6`, `P/components/segments/components/SegmentDetailModal.tsx:64`. |
| Chọn mẫu cho bộ đèn | Bổ sung vào `AddFixtureModal` dùng chung tạo/sửa; hiển thị tên, phiên bản, watt/flux để người dùng chọn có căn cứ. Không tự chọn theo watt. Điểm nối hiện có: `P/components/fixtures/FixturesTab.tsx:307`, `P/components/fixtures/FixturesTab.tsx:316`. |

**Quyền hiện tại đã chứng minh:** `/assets` chỉ cho `MaintenanceEngineer`; `ManagementAgency` cùng được vào shell/GIS nhưng không qua guard `/assets`. Guard kiểm `user.role` qua `hasAnyRole`, không kiểm capability tại đây. `src/App.tsx:131`, `src/App.tsx:140`, `src/components/ProtectedRoute.tsx:42`.

**Quyền theo D-4 còn phải chốt:** ai có `ReadNetwork`, ai có `ManageAssets`, FE lấy capability ở đâu, có cho agency xem danh mục/kết quả không. Mapping role → capability và enforcement BE **CHƯA XÁC MINH**. Không nên tự mở toàn bộ `/assets` cho agency chỉ để thêm màn xem. Căn cứ xung đột route: `src/App.tsx:140`.

**6. `computable=false`, đầu vào, cảnh báo và ba xác nhận**

Đề xuất UI, chờ response Contract; DTO hiện tại chưa có cấu trúc kết quả này. `T/segments.ts:18`.

- `computable=false`: hiển thị tiêu đề “Chưa thể tính”, **toàn bộ danh sách lý do**, không hiện Eavg hay dùng `0` thay `null`; tách khỏi lỗi HTTP/mạng. Có thể dùng lại kiểu khung lỗi nhưng cần render danh sách thay vì ép thành một thông báo. `P/components/common/AssetModal.tsx:114`, `RULES.md:30`.
- `computable=true`: hiển thị Eavg với đơn vị lux, phiên bản công thức, mẫu đèn/phiên bản, Φ/U/K/W/H/o/d, nguồn d, góc đường cong và các đầu vào khác mà server thực sự trả. Không lấy số hiện đang sửa trong form để diễn giải kết quả cũ; điểm lấy dữ liệu hiện tại nằm ở hook/store, chưa có snapshot tính. `H/useAssetData.ts:61`, `F/assetSlice.ts:56`.
- Luôn hiển thị “**Chỉ tham khảo kỹ thuật**”; không dùng badge normal/dim/out để diễn giải Eavg. Chi tiết tuyến hiện gán marker `normal` khi có `active_fixture`, nên không tái sử dụng trạng thái marker làm kết luận chiếu sáng. `P/components/segments/components/SegmentDetailModal.tsx:42`.
- Ba checkbox **không tích sẵn**, tương ứng ticket: vị trí đã kiểm tra thực địa (D-7), góc lắp khớp đường cong (D-9), bố trí một bên đường (D-11). Đề xuất reset khi mở lượt tính mới hoặc đổi tuyến/hai đầu; chỉ enable submit khi đủ xác nhận. Footer hiện hỗ trợ `disabled`/`loading`. `P/components/common/AssetModal.tsx:76`.
- Phải vô hiệu kết quả cũ khi đầu vào thay đổi, và bỏ response về muộn của lần tính trước; có tiền lệ kiểm `segmentId` trước khi nhận detail, nhưng query tính cần khoá nhận diện đầy đủ hơn. `F/assetSlice.ts:247`.
- D-8: FE chỉ chọn hai cột được phép xem; không tự suy luận tổng số cột ẩn hoặc tính d từ danh sách hiện có. Chi tiết tuyến đang bỏ cột thiếu GPS; tải tài sản ban đầu chỉ yêu cầu một trang 1.000 mục. `P/components/segments/components/SegmentDetailModal.tsx:25`, `F/assetSaga.ts:165`.
- Tên trường xác nhận, mã lý do, dữ liệu đầu vào được trả khi thất bại và mức thông tin liên xã được phép hiển thị: **CHƯA XÁC MINH**, phải chờ D-7/D-8/D-9/D-11.

**7. FE làm trước được gì, phần nào phải chờ**

| Có thể chuẩn bị sau khi được duyệt triển khai | Bắt buộc chờ D-item / Contract / OpenAPI |
|---|---|
| Khung giao diện, vị trí nút/tab, trạng thái loading/empty/error, nguyên tắc checkbox không mặc định; tái sử dụng modal/footer. `P/components/common/AssetModal.tsx:32`, `RULES.md:30`. | Endpoint danh mục/đường cong, ID, unique key, enum phía, version/ngừng dùng và quyền danh mục chung: D-2/D-3/D-4. DTO hiện tại chỉ chứa tài sản cũ. `T/fixtures.ts:7`. |
| Thiết kế parser số nullable và ma trận kiểm thử, sau khi chốt quy tắc dấu phẩy; tái sử dụng pattern empty → undefined. `src/validations/assetImport.schema.ts:108`. | Tên trường, miền giá trị, omit/null, list/detail, validation K–basis: D-1/D-5/D-12. `T/poles.ts:114`, `T/segments.ts:63`. |
| Chuẩn bị tình huống test tương thích form cũ, export/import, thay bộ đèn và response muộn. Các điểm nối hiện có: `Q/updateFixtureApi.test.ts:10`, `Q/workbookStyler.test.ts:469`, `F/assetSlice.ts:247`. | Request tính, xác nhận, lỗi 400/404, lý do nghiệp vụ, snapshot đầu vào, phiên bản công thức, D-8 chống lộ dữ liệu: D-6…D-11. API tài sản hiện tại ở `F/assetAPI.ts:51`. |

**Types:** quy định repo nói DTO/enum sinh từ Backend bằng `npm run gen`, cấm tự sửa/tạo DTO; header của cả ba nhóm types cũng ghi tự sinh. `RULES.md:7`, `RULES.md:35`, `T/poles.ts:1`, `T/fixtures.ts:1`, `T/segments.ts:1`.

**CHƯA XÁC MINH** generator thực tế đọc OpenAPI hay endpoint sinh types riêng, vì không đọc script/package ngoài phạm vi. Không thể khẳng định “sinh từ OpenAPI” chỉ từ các header trên. `RULES.md:45`, `T/poles.ts:3`.

**8. Ticket còn thiếu từ góc nhìn FE — không tự chốt**

| Cần Mỹ/Contract chốt | D-item và tác động FE |
|---|---|
| Trường mới có trong list, detail hay cả hai? | D-1: màn xem/sửa hiện nhận list item; detail saga tuyến chỉ giữ geometry. Nếu detail-only cần mở rộng đường tải và state. `P/components/poles/PolesTab.tsx:457`, `F/assetSaga.ts:733`. |
| Chính sách ô trống khi sửa: giữ hay xoá; thao tác xoá riêng; xoá K và basis nguyên cặp? | D-1/D-12: mapper hiện thường đổi rỗng thành null; cần ba trạng thái rõ ràng. `U/poleUpdateRequest.ts:11`, `P/components/fixtures/components/AddFixtureModal.tsx:158`. |
| Dấu phẩy, hàng nghìn, scientific notation, số chữ số hiển thị và làm tròn đầu vào? | D-1/D-3/D-11: parser GPS hiện parseFloat và làm tròn; workbook hướng dẫn dùng dấu chấm. `P/components/poles/components/EditPoleModal.tsx:364`, `U/workbookStyler.ts:67`. |
| Metadata bắt buộc, cơ sở quang thông, cách ghi quy đổi, tài liệu nguồn/file hay URL, quy trình thêm phiên bản/ngừng dùng? | D-2/D-3: quyết định form, selector, validation và cách xem mẫu lịch sử; API/types danh mục **CHƯA XÁC MINH**. Điểm gắn selector: `P/components/fixtures/components/AddFixtureModal.tsx:332`. |
| Quyền xem mới được đặt ở đâu và capability được cấp xuống FE thế nào? | D-4: route hiện hạn chế agency; cần thống nhất quyền đọc và nút sửa. `src/App.tsx:140`, `src/components/ProtectedRoute.tsx:43`. |
| Xác nhận W/K đồng nhất và rà lại K khi đổi mẫu là quy trình, cảnh báo hay trường được lưu? | D-5/D-10: mẫu nằm ở bộ đèn, K nằm tuyến; chưa có contract nối hai thao tác. Điểm sửa bộ đèn hiện tại: `P/components/fixtures/components/AddFixtureModal.tsx:151`. |
| Ngưỡng độ đều lấy ở đâu; response có ngưỡng và thống kê từng khoảng không? | D-6/D-11: ảnh hưởng bảng giải thích kết quả; geometry/length hiện không đủ làm chứng cứ tính. `T/segments.ts:18`. |
| Chọn D-7 A hay B; lời xác nhận chính thức; có reset theo lần tính không? Nếu B, nhập một d hay từng khoảng? | D-7/D-11: quyết định form/request; hiện chưa có DTO. `T/segments.ts:18`. |
| D-8 được phép tiết lộ tới mức nào; mã lý do chung có vô tình xác nhận tồn tại cột ẩn không? | D-8/D-11: FE không thể tự quyết bằng việc thay thông báo. Danh sách hiện còn lọc cột thiếu GPS. `P/components/segments/components/SegmentDetailModal.tsx:28`. |
| Tên query xác nhận, tập mã lý do, thứ tự/parameter lỗi, dữ liệu nào được trả khi false, cache của GET? | D-9/D-11: quyết định serializer, dịch lỗi, state và chống hiển thị kết quả cũ; endpoint mới **CHƯA XÁC MINH**. API client hiện tại truyền params ở `F/assetAPI.ts:56`. |
| Import tham chiếu mẫu bằng ID hay mã+version; thêm đường cong bằng bảng tay, paste hay file bảng; template phát hành thế nào? | D-2/D-3/D-12: preview có allowlist, export phụ thuộc template. `U/workbookPreview.ts:114`, `U/workbookStyler.ts:744`. |

**9. Đề xuất chia Phase 2 FE thành commit độc lập**

Chỉ triển khai sau khi Mỹ chốt D-item và đủ dữ liệu đoạn thử như ticket. Đây là kế hoạch, **không có commit nào được tạo**.

| Bước / commit đề xuất | Phạm vi và kiểm thử cần có |
|---|---|
| 1. `chore(assets): sync approved generated contracts` | Sinh lại DTO/enum từ nguồn được duyệt; không sửa tay. Kiểm diff chỉ có contract liên quan, optional/null đúng, không vô tình mở enum cũ. Căn cứ: `RULES.md:7`, `RULES.md:35`. |
| 2. `feat(assets): validate nullable illuminance inputs` | Parser/validation dùng chung; test dấu chấm/phẩy theo quyết định, `-2`, `0`, rỗng, chuỗi lỗi, NaN/Infinity, H/W/K và K–basis. Thay thế phù hợp pattern hiện tại: `src/validations/assetImport.schema.ts:108`, `P/components/poles/components/EditPoleModal.tsx:364`. |
| 3. `feat(assets): support luminaire catalog requests` | API/slice/saga danh mục và capability theo Contract; test tải/thêm, lỗi, phân trang và response muộn. Theo cấu trúc module hiện tại: `RULES.md:8`, `RULES.md:29`, `F/assetSlice.ts:247`. |
| 4. `feat(assets): add immutable luminaire catalog interface` | Danh sách/xem/thêm phiên bản và bảng điểm U; test quyền đọc/thêm, không có sửa/xoá sai chính sách, duplicate ratio, điểm gốc, monotonic/range/tổng hai phía theo Contract. Dùng khung modal hiện tại: `P/components/common/AssetModal.tsx:32`. |
| 5. `feat(assets): edit pole mounting inputs` | Form thêm/sửa/xem H/o và mapper; test omit/null/value, giữ `o=0`, số âm, form cũ không xoá trường mới, PUT đồng bộ hình không gửi thêm trường. Điểm chạm: `H/useAssetData.ts:142`, `U/poleUpdateRequest.ts:4`, `F/assetSaga.ts:377`. |
| 6. `feat(assets): edit segment illuminance inputs` | Form thêm/sửa/xem W/K/basis; test nullable theo cặp, giữ giá trị khi không sửa, xoá tường minh, tuyến chưa có GPS vẫn dùng được form tài sản. Điểm chạm: `H/useAssetData.ts:264`, `H/useAssetData.ts:286`, `Q/SegmentWithoutGps.test.tsx:26`. |
| 7. `feat(assets): assign luminaire models to fixtures` | Chọn/xem mẫu trong form chung; test create/update, không tự chọn bằng watt, mismatch theo D-10, bộ thay mới không kế thừa mẫu cũ. Mở rộng test form/API hiện có: `Q/FixtureLampCount.test.tsx:292`, `Q/FixtureLampCount.test.tsx:309`, `Q/updateFixtureApi.test.ts:10`. |
| 8. `feat(assets): preserve illuminance fields in workbooks` | Đồng bộ template được duyệt, metadata/preview/labels/translator/export; test file cũ, cột tuỳ chọn thiếu/rỗng, cột lạ, số thực và export→import không mất trường. Điểm nguy cơ: `U/workbookPreview.ts:158`, `U/workbookStyler.ts:744`, `Q/workbookStyler.test.ts:469`. |
| 9. `feat(assets): request road illuminance estimates` | API/slice/saga tính, state riêng; test params theo Contract, 400/404, true/false nhiều lý do, lỗi mạng, bỏ response cũ; không tái sử dụng mutation tài sản. Tiền lệ state detail có kiểm ID: `F/assetSlice.ts:247`; mutation hiện tại: `F/assetSaga.ts:805`. |
| 10. `feat(assets): show illuminance estimates from segment details` | Nút mở, hai đầu, ba checkbox false, cảnh báo, snapshot đầu vào và kết quả. Test đổi thứ tự hai cột, reset xác nhận, false không hiện số, không tự tính từ cột visible, quyền đọc/sửa. Điểm tích hợp: `P/components/segments/SegmentsTab.tsx:200`, `P/components/segments/components/SegmentDetailModal.tsx:25`. |
| 11. `docs(assets): document illuminance workflow` | Hướng dẫn trường mới/template, giới hạn kỹ thuật và xác minh với đoạn thử; cập nhật `tracking.html` theo yêu cầu dự án. Vị trí/nội dung dashboard và tài liệu hiện có **CHƯA XÁC MINH** trong phạm vi này. |

Mỗi bước triển khai cần review diff và chạy kiểm tra phù hợp; bộ kiểm tra repo yêu cầu `tsc`, lint, build và test tại `CLAUDE.md:11`, `RULES.md:46`. **Lần khảo sát này chỉ đọc mã/test, không chạy chúng; chưa xác minh hành vi thực tế hay trạng thái xanh của bất kỳ test nào.**