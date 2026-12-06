# SURVEY-SEGMENT-OUTAGE — Phase 1, khảo sát độc lập của Codex

Agent: Codex CLI `-p river` (DeepSeek-V4.1-Flash, effort high), sandbox chỉ đọc, 10/11/2026. Hai vòng: vòng 1 khảo sát 12 câu của ticket
(329.643 token); vòng 2 phản biện 8 điểm Claude không đồng ý hoặc chưa chắc (212.908 token). Nguyên văn câu trả lời cuối của mỗi vòng.
Claude đã mở lại code kiểm các trích dẫn chính của vòng 1 — xem `.ai/results/SURVEY-SEGMENT-OUTAGE-p1.md`.

## Vòng 1

**1. Mười hai câu**

1. **Hình dạng.** Một dòng `fault` với `pole_id = null`, `segment_id`, `cluster_id` là hợp lệ về schema: `ck_fault_pole_or_location` đòi `pole_id` hoặc **cả** `lat` và `lng` (`FaultConfigurations.cs:100-102`); `ck_fault_location_finite` kiểm miền (`:126-129`). Nhưng `ck_fault_observation_source` cấm `origin_observation_id` khi `pole_id` null (`SurveyPublicationConfigurations.cs:84-85`). `ck_fault_override_is_lamp_class` chỉ cho override `lamp_out`/`lamp_dim` (`FaultConfigurations.cs:121-123`), nên `segment_outage` không bao giờ được Quản lý phân loại lại. Đề xuất: một dòng aggregate, `pole_id null`, `cluster_id` trỏ `fault_cluster`, `lat/lng` lấy trung điểm hai cột đầu/cuối của chuỗi từ `GisSnapshot.poles[].geometry_json` — toạ độ lúc xử lý, không phải hình học hiện tại. Alt: đặt `pole_id` = cột đầu để có `origin_observation_id` và location tự fallback (`FaultQueryService.cs:118-131`), nhưng đổi ngữ nghĩa “cấp đoạn” và làm cột đó trông như có sự cố riêng.

2. **Sự cố bóng thành viên.** Giữ N `lamp_out`/`lamp_dim`, gắn thêm `cluster_id`; tạo thêm **một** `segment_outage` aggregate. Bằng chứng: `FollowUp` chỉ lấy fault có `pole_id` (`WorkOrderService.cs:263-277`), và `SurveyFindingLookup` chỉ trả finding theo cột (`SurveyFindingLookup.cs:17-28`). Nếu chỉ sinh aggregate, follow-up mất sự cố, `GET /work-orders/{id}/poles` không có gì để mang, thống kê lamp mất N mẫu. Hệ quả: `GET /faults` đếm cả N+1 dòng, nên phải định nghĩa `segment_outage` là **aggregate/nguyên nhân**, không đưa vào mẫu precision/recall của lớp Normal/Dim/Out; trạng thái cột đã công bố không đổi vì đi qua `PoleStatusPublication` riêng (`:18-25`). Alt: chỉ aggregate — rẻ hơn nhưng phá FR-2/WSC và mất ground truth theo cột.

3. **“Liền nhau”.** Dùng `PoleObservation.ChainageM` (`SurveyProcessing.cs:63`), sinh từ snapshot GIS (`SurveyProcessor.cs:82-84`; `SurveyChainageQuery.cs:84-86,96`), không dùng `position` của work-order — đó là số thứ tự tính lúc đọc từ hình học hiện tại (`WorkOrderPoles.cs:143-154`). `normal` cắt; `unknown` cắt; `not_observed` cắt (không phải bằng chứng). Hai pass: `PublicationSet` đã chọn một observation/cột (`SurveyPublicationRules.cs:41-46,72-80`), nên không nhân đôi. Hai bên đường: đề xuất một chuỗi theo chainage bất kể side (một tuyến/một mạch thường cấp cả hai bên), ghi side mix vào audit; alt: tách theo `side_of_route` trong snapshot, an toàn hơn nhưng một sự cố hai bên thành hai. Tuyến liên xã: cắt tại ranh giới xã vì `fault`/`fault_cluster` chỉ có một `commune_id`, và work-order từ chối tập fault khác xã (`WorkOrderService.cs:330-331`).

4. **`out` và `dim` chung chuỗi?** Đề xuất chung một chuỗi, một `segment_outage`; severity lấy theo thành viên xấu nhất. Một nguyên nhân điện có thể làm cột này tắt, cột kia yếu. Alt: hai chuỗi riêng — rõ lớp hơn nhưng một sự cố vật lý thành hai fault, đúng lỗi CV-15 muốn tránh.

5. **Tuyến hay mạch.** Không cắt theo feeder trong Phase 2: `FeederId`/`FeederSource` nằm trên `Pole` hiện tại (`Pole.cs:69`), không có trong `GisSnapshot`, nên dùng nó là suy ngược lịch sử. Ghi tỉ lệ `feeder_source = verified` của thành viên vào audit; nếu cần lọc được, phải thêm cột `fault_cluster` ở ticket sau. Alt: cắt tại ranh giới feeder đọc hiện tại — chính xác điện hơn nhưng có thể tách một sự cố sau khi sửa topology.

6. **Trùng lặp/idempotency.** Nếu đã có `segment_outage` **đang mở** cùng `segment_id` và cùng `data_source`, tái dùng `cluster_id` đó, không tạo aggregate mới; gắn các fault thành viên mới vào cluster. Không bao giờ gộp khác `data_source`. Với fault bóng đang mở cùng cột, cùng effective type và cùng `data_source`, gắn `cluster_id` vào dòng cũ (audit update), không đổi `fault_type`; khác type thì để nguyên. Cần khoá `road_segment` để hai sweep đồng thời không tạo hai cluster. Alt: luôn tạo mới — đơn giản nhưng trùng aggregate và sai số đếm.

7. **Severity/confidence/detected_at/origin.** `SeverityFor` hiện ném với `SegmentOutage` (`SurveyPublicationRules.cs:85-90`), phải thêm nhánh. Đề xuất: chuỗi có `out` → `high`, chỉ `dim` → `medium`, gần POI nhạy cảm tăng một bậc; `status_confidence = null` (aggregate không có một confidence CV); `detected_at` = `observed_at` sớm nhất của thành viên, `created_at = now`; `origin_observation_id = null` vì CHECK cấm. Provenance nằm ở N fault thành viên + audit after-state (member fault IDs, observation IDs, chainage range, N, run ID, version). Alt: `pole_id` đại diện để giữ origin — đổi hình dạng, đã nêu ở câu 1.

8. **Phiên bản.** `fault_cluster.clustering_model_version` là `text` (`FaultCluster.cs:54`), đã đăng ký `VersionReference.Text` (`FaultsModule.cs:28`), nên `VersionedResultColumnTests` **đang xanh** và không cần khai thêm gì cho cột hiện có (`VersionedResultColumnTests.cs:28-42`). Nhưng test không kiểm giá trị được ghi. Đề xuất thêm component `clustering_algorithm` vào `ArtifactComponents` (`ArtifactVersion.cs:37-55`) + migration CHECK, ghi hash/version lúc tạo. Alt rẻ hơn: ghi `{classification_version}+{rule_hash}` và đổi đăng ký sang `ComposedText`; nếu vẫn để `Text`, usage đếm 0 âm thầm (`VersionUsage.cs:65-73`).

9. **`system_setting`.** Khoá `segment_outage_min_poles`, mặc định 3, min 2, max 10, `WholeNumber: true`, thêm vào `SystemSettingKeys.All` (`SystemSetting.cs:55-67`); migration thêm key vào 3 CHECK sinh từ danh sách (`:91-96`) và seed một dòng như `20261022081113_AddSystemSettings.cs:89-93`. Chỉ SystemAdmin sửa qua `PUT /admin/settings/{key}` sẵn có (`SettingsService.cs:31-61`; `LuxMapPolicies.cs:163`); không cần endpoint mới. Alt: option trong appsettings — không audit được, trái D-2, loại.

10. **Audit/thông báo/khoá/phạm vi.** `FaultCluster` **không** `IAudited` (`FaultCluster.cs:26`), và `AuditEntityType` chưa có `FaultCluster` (`AuditEvent.cs:38`). Đề xuất thêm giá trị + migration, ghi một event cho cluster và event cho từng fault thành viên; nhớ `AuditWriteGuard` đòi **đúng một** audit event mỗi `SaveChanges` (`AuditWriteGuard.cs:16-21`), nên giữ nhịp save riêng như hiện tại (`SurveyReviewService.cs:316`). Khoá: `AssetCrudService` khoá segment **trước** pole (`AssetCrudService.cs:410-412`), còn `Publish` đang khoá pole (`SurveyReviewService.cs:233-235`); phải khoá segment trước pole để tránh deadlock. `commune_id` cluster lấy từ segment; run đã giới hạn segment trong communes (`SurveyChainageQuery.cs:65`) nên guard thường qua, nhưng cột thành viên có thể thuộc xã khác trong cùng run — work-order sẽ từ chối. Không thêm thông báo: hiện fault CV từ sweep không notify, chỉ sweep review mới notify (`SurveyReviewService.cs:256`).

11. **Bề mặt API.** Không cần field mới: `FaultItem` đã có `segment_id`, `cluster_id`, `location` (`FaultItem.cs:13-41`), lọc `fault_type=segment_outage` đã chạy (`FaultQueryService.cs:34-43`), `/map/segments` đã đọc `has_active_segment_fault` (`MapQueryService.cs:222-225`). Chỉ đổi ngữ nghĩa: giá trị trước đây không xuất hiện nay xuất hiện. Lỗ hổng: `GET /map/poles/{id}` chỉ lấy fault theo `pole_id` (`PoleDetailService.cs:160-170`), nên trang cột không thấy nguyên nhân cấp đoạn; nếu FE cần, phải thêm field — quyết định API.

12. **Ngoài phạm vi.** `ReviewedPolePhotoPublisher` chỉ tạo `lamp_out` cho một cột (`:51-76`), không có run/sweep — không gom ở đó. Đóng sự cố: không có auto-close; `FaultTransitions` chỉ cho `detected→confirmed→in_progress→resolved→verified` (`FaultTransitions.cs:14-20`), sweep sau thấy sáng lại không đóng gì, nên `has_active_segment_fault` sẽ đỏ mãi đến khi Quản lý xử lý tay. Đề xuất ticket riêng cho luật đóng; alt auto-resolve cần transition + actor hệ thống + audit mới.

**2. D-item cần Mỹ chốt**

- **D1:** Aggregate `pole_id null` + location neo giữa chuỗi, hay `pole_id` đại diện để giữ `origin_observation_id`. Đề xuất: null + trung điểm.
- **D2:** Giữ N fault bóng + aggregate, hay chỉ aggregate. Đề xuất: giữ N.
- **D3:** `unknown`/`not_observed` cắt chuỗi; một chuỗi hay tách theo side; cắt tại ranh giới xã. Đề xuất: cắt unknown/unobserved, một chuỗi, cắt xã.
- **D4:** Chuỗi trộn `out`/`dim` hay tách lớp. Đề xuất: trộn, severity theo thành viên xấu nhất.
- **D5:** Cắt theo feeder hay không; ghi confidence feeder ở đâu. Đề xuất: không cắt Phase 2, ghi audit, cột riêng ở ticket sau.
- **D6:** Gặp `segment_outage` đang mở thì gộp vào cluster cũ hay tạo mới. Đề xuất: gộp cùng `segment_id + data_source`.
- **D7:** Severity (`high`/`critical`), `status_confidence` null, `detected_at` sớm nhất hay muộn nhất. Đề xuất: high/medium theo lớp, null, sớm nhất.
- **D8:** Component phiên bản mới `clustering_algorithm` hay chuỗi ghép. Đề xuất: component mới.
- **D9:** Min/max của `segment_outage_min_poles`. Đề xuất: 2–10, mặc định 3.
- **D10:** Có thêm `has_active_segment_fault` vào chi tiết cột không. Đề xuất: không Phase 2.
- **D11:** Luật đóng aggregate khi sweep sau sáng lại. Đề xuất: ticket riêng, không auto-close Phase 2.

**3. Năm cách sai âm thầm**

1. **Đếm đôi/đổi lớp:** cộng `segment_outage` như một fault `out` nữa, hoặc đưa nó vào mẫu precision/recall Normal/Dim/Out. Build xanh, số “sự cố” và tỉ lệ lớp sai.
2. **Sai nguồn thứ tự:** dựng chuỗi từ danh sách `faults` chỉ chứa cột có `StageAsync == true` (`SurveyReviewService.cs:283-286`), hoặc từ hình học hiện tại/ID; bỏ sót cột đã `out` nhưng status không tiến, hoặc nối qua `unknown`/`not_observed`.
3. **Gộp bẩn/trùng cluster:** gộp `segment_outage` khác `data_source`, hoặc hai sweep đồng thời tạo hai cluster vì không khoá segment. Tách nguồn `field`/`calibration_rig` bị phá, số sự cố tăng.
4. **Mất truy vết:** `origin_observation_id` null và không gắn `cluster_id` cho fault thành viên; hoặc ghi version chuỗi ghép nhưng đăng ký `Text`, usage đếm 0; hoặc đọc version lúc query thay vì lúc sinh.
5. **Khoá/phạm vi/audit:** khoá segment sau pole gây deadlock với `AssetCrudService`; hoặc dùng `EnterUnscopedSystemWriteBackdoor` để lách guard, cluster vào xã ngoài scope mà không audit; hoặc sửa fault cũ không tạo audit.

**4. Chỗ framing tôi thấy sai**

- **“Thứ tự `position`”** không tồn tại như cột bền: `position` trong `GET /work-orders/{id}/poles` là số thứ tự tính từ hình học hiện tại (`WorkOrderPoles.cs:143-154`). Nguồn đúng là `ChainageM` đã lưu.
- **“Một nguyên nhân, không phải N sự cố bóng”** mâu thuẫn với việc vẫn sinh N fault bóng. Cần nói rõ: N fault là **bằng chứng**, `segment_outage` là **nguyên nhân aggregate**; nếu không, tài liệu tự mời gọi đếm đôi.
- **`origin_observation_id` cho aggregate là bất khả thi** theo CHECK hiện tại (`SurveyPublicationConfigurations.cs:84-85`), không phải một lựa chọn thiết kế.
- **Đoạn ≠ mạch.** `FaultCluster` nói nguyên nhân đi theo circuit (`FaultCluster.cs:10-12`), còn SF-3 chốt theo segment. Với feeder chưa verified, đây là giả định cần ghi rõ, không phải sự thật.
- **Câu 8 hơi lệch:** `clustering_model_version` đã được đăng ký nên `VersionedResultColumnTests` đã xanh; vấn đề là **giá trị có được ghi đúng và đúng loại tham chiếu hay không**, test hiện không bắt.
- **Ảnh cột** không thể gom trong `ReviewedPolePhotoPublisher` như một “sweep thu nhỏ”: nó không có run, pass, hay chainage; gom ở đó sẽ là một tính năng khác.

## Vòng 2 — câu hỏi của Claude

```text
1. STALE SWEEP. PoleStatusPublication.StageAsync returns false when the pole already has a newer published status; today no lamp fault is created for that pole. You said the chain must be built from the run's publication targets, not from the `faults` list. Claude's worry: accepting an OLD sweep late would then raise a segment_outage for a stretch that a newer accepted sweep already showed lit. Proposal: a pole is a chain member only if its status was actually published by THIS accept (StageAsync == true) AND it is out/dim; a pole whose publication was refused as stale BREAKS the chain. Is that right, or does it wrongly drop real outages?

2. AUDIT SHAPE WITHOUT A MIGRATION. You proposed a new AuditEntityType.FaultCluster (+ CHECK migration). Claude proposes none: FaultCluster stays non-IAudited; cluster + aggregate fault go in ONE SaveChanges with ONE audit event on the aggregate Fault whose after-state carries cluster_id, member pole ids, observation ids, chainage range, N, run id, rule version. New member lamp faults get ClusterId at creation (clusters computed BEFORE the per-pole fault loop), so their existing Created event covers it. Only pre-existing open lamp faults being tagged need their own Updated event, one SaveChanges each. Any hole in that?

3. COMMUNE BOUNDARY. You cut the chain at a commune boundary. On an inter_commune segment that silently loses a real outage of 2 + 2 poles straddling the border. Alternative: cluster and aggregate take the SEGMENT's commune, members keep their own; the reviewer already must see every commune of the run. Which is less wrong, and does CommuneWriteGuard or the fault→cluster FK force the cut?

4. DIM-ONLY CHAINS. Three aging lamps in a row classified dim would create a fault literally named segment_outage and paint the whole segment via has_active_segment_fault. SF-3 says "out / dim", so the decision exists, but is "at least one member out" a better default to recommend to the owner, with dim-only as the alternative? Argue from what an electrical cause looks like (breaker trip vs undervoltage vs independent lumen depreciation) and from the fact that dim is a ratio to each pole's own baseline.

5. SEVERITY. You proposed high/medium by class plus the sensitive-POI bump. Claude proposes one configurable option (SurveyReview:SegmentOutageSeverity, default high) and no POI bump, since an aggregate has no single pole. Objection?

6. MERGE INTO AN OPEN CLUSTER. Same segment + data_source, but the new chain is a different stretch (e.g. poles 2-4 open, new chain at poles 30-33 on a 2 km road). Merging says "one cause"; that may be false. Options: (a) merge always; (b) merge only if the chains overlap or touch in chainage order, else new cluster; (c) never merge, skip creating when an open aggregate exists but still tag new members to it. Pick one and say what a reviewer would expect to see on the map.

7. COUNTING. With N lamp faults + 1 aggregate, which existing statistics endpoints would now count N+1 where a reader expects N or 1? Name the endpoints and say whether each groups by fault_type (safe) or sums across types (double count).

8. REPRODUCIBILITY OF N. The threshold N is a system_setting that can change. Where must the N used at generation time be stored so a cluster can be re-derived later: audit after-state only, a new fault_cluster column, or inside the version string? Recommend one.

```

## Vòng 2 — trả lời của Codex

1. **DISAGREE** — `StageAsync` trả `false` chỉ có nghĩa là lần accept này không công bố trạng thái, không có nghĩa cột đang sáng (`src/LuxMap.Modules.Survey/Review/PoleStatusPublication.cs:19`). Nếu trạng thái mới hơn hiện tại vẫn là `out/dim`, cột vẫn tối và phải nối chuỗi; cắt tại đó sẽ chia một sự cố thật thành hai, hoặc làm rơi sự cố nếu đoạn còn lại dưới ngưỡng. Quy tắc đúng: cột bị từ chối vì cũ là thành viên nếu trạng thái hiệu lực hiện tại là `out/dim`, chỉ cắt khi trạng thái mới hơn là `normal/unknown`, và không tạo thêm fault đèn cho cột đó. Như vậy không có chuyện sweep cũ dựng outage trên đoạn sweep mới đã cho thấy sáng.

2. **AGREE**, nhưng có hai chỗ phải siết. `AuditWriteGuard` đòi đúng một audit event cho mỗi `SaveChanges` có entity `IAudited` (`src/LuxMap.Persistence/Audit/AuditWriteGuard.cs:16-21`), nên cluster + aggregate không thể nằm chung `SaveChanges` đang mang event `SurveySweep Completed`; phải tách một `SaveChanges` riêng, và cluster phải được insert trước khi fault đèn tham chiếu `cluster_id`. Khi tag fault cũ, chỉ gán nếu `cluster_id` đang null, không reparent fault đã thuộc cluster khác. Ngoài ra, member mới nhận `ClusterId` lúc tạo là đủ; event `Created` của chúng cùng event `Created` của aggregate che được cluster, không cần `AuditEntityType.FaultCluster`.

3. **AGREE — không cắt theo biên xã.** `CommuneWriteGuard` chỉ kiểm commune có trong scope, không kiểm khớp cha; FK `fault.cluster_id` cũng chỉ là FK đơn, không composite với commune (`src/LuxMap.Modules.Faults/Configurations/FaultConfigurations.cs:40`, `:145-146`). Vì vậy không có ràng buộc kỹ thuật nào buộc phải cắt. Lấy commune của segment cho cluster, member giữ commune riêng; mất mát duy nhất là người chỉ có scope một xã có thể không thấy aggregate nếu segment thuộc xã kia, nhưng vẫn thấy fault thành viên — và reviewer của run vốn phải thấy mọi xã của run.

4. **AGREE với mặc định “ít nhất một member `out`”.** `out` là đèn không sáng, khớp với breaker trip hoặc mất feeder; `dim` là tỉ lệ so với baseline riêng từng cột, nên ba đèn cùng già có thể cùng 0,79 mà không chung nguyên nhân. Cho chuỗi dim-only tạo `segment_outage` sẽ tô cả tuyến và đặt tên sự cố quá mạnh so với bằng chứng. Nên để dim-only sau một option tường minh, không phải mặc định.

5. **AGREE.** Một `SurveyReview:SegmentOutageSeverity` mặc định `high` đơn giản và nhất quán hơn việc chọn một cột làm đại diện cho POI. Aggregate không có một cột duy nhất, nên bump theo POI sẽ phụ thuộc tuỳ tiện vào member nào được chọn. Chỉ cần hạ mặc định xuống `medium` nếu owner cho phép chuỗi dim-only.

6. **Chọn (b).** Merge chỉ khi cùng segment, cùng `data_source`, và hai chuỗi chồng nhau hoặc kề nhau theo chainage; nếu cách xa thì tạo cluster mới. Reviewer sẽ thấy hai đoạn tối tách biệt là hai vùng tô riêng, còn một đoạn liền/kề là một vùng — đúng với kỳ vọng “một nguyên nhân điện”. (a) gán sai nguyên nhân; (c) giấu đoạn mới dưới aggregate cũ.

7. **Không endpoint thống kê nào hiện đếm `Fault`:** `fixture-status`, `citizen-feedback`, `repair-timeliness`, `work-orders`, `warranty` đều không query bảng `fault`, nên không có N+1 ở đó. Các chỗ bị ảnh hưởng là `GET /faults` (tổng/phân trang thành N+1, không nhóm — double count nếu người đọc coi là số bóng) và `GET /sync/bundle` (`open_faults` thành N+1, không nhóm). `GET /work-orders/{id}/poles` đếm `OpenFaultCount` theo từng cột nên aggregate có `pole_id = null` không ảnh hưởng. Nếu sau này thêm thống kê fault, phải nhóm theo `fault_type` (an toàn) và không cộng chéo các loại thành một tổng.

8. **Khuyến nghị thêm cột `fault_cluster.min_members`** (và dùng `ClusteringModelVersion` đã có cho phiên bản rule). Audit after-state không query được để tái dựng, và version string là chuỗi mờ, không máy đọc được. Cột lưu N tại thời điểm sinh, join được với cluster, và cùng version cho phép tái dựng chính xác; đây là migration nhỏ, đáng làm.

**Quyết định cần escalate trước:** điểm 4 — có cho phép chuỗi chỉ toàn `dim` tạo `segment_outage` hay không, vì nó định nghĩa bản chất sự cố và cách tô bản đồ.
