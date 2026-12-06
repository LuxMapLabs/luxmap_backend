# SURVEY-SEGMENT-OUTAGE — Phase 1 (khảo sát, không sửa `src/`)

Ngày 10/11/2026 · nhánh `docs/SURVEY-SEGMENT-OUTAGE-p1` từ `origin/dev` d128e97 · Claude viết, Codex `-p river` khảo sát độc lập rồi
phản biện một vòng (`.ai/reviews/SURVEY-SEGMENT-OUTAGE-p1-by-codex.md`, 329.643 + 212.908 token). **Dừng cứng: chờ Mỹ chốt D-item.**

Cách làm: hai agent trả lời cùng 12 câu của ticket mà không xem bài nhau; Claude mở lại code kiểm trích dẫn của Codex; tám điểm lệch
được gửi lại cho Codex phản biện. Bản này là kết quả gộp, ghi rõ ai đổi ý ở đâu.

## 1. Hiện trạng (đã kiểm trong code)

| # | Sự thật | Chỗ đọc |
|---|---|---|
| H-1 | Accept sweep sinh **một `Fault` mỗi cột** `out` / `dim`, chỉ khi `PoleStatusPublication.StageAsync` trả `true` (trạng thái của sweep này mới hơn trạng thái đã công bố) | `SurveyReviewService.cs:283-286`, `PoleStatusPublication.cs:18-19` |
| H-2 | Sự cố bóng bị bỏ qua khi cột đã có sự cố **mở** cùng loại hiệu lực | `SurveyReviewService.cs:296-299` |
| H-3 | `fault` không có cột **bắt buộc** `lat` + `lng` | `FaultConfigurations.cs:100-102` (`ck_fault_pole_or_location`) |
| H-4 | `origin_observation_id` **bị cấm** khi `pole_id` null | `SurveyPublicationConfigurations.cs:84-85` (`ck_fault_observation_source`) |
| H-5 | `override_fault_type` chỉ nhận `lamp_out` / `lamp_dim` → sự cố cấp đoạn không phân loại lại được | `FaultConfigurations.cs:121-123` |
| H-6 | `fault_cluster` (`ICommuneScoped`, **không** `IAudited`), `fault.cluster_id`, `work_order.cluster_id` có sẵn, chưa gì ghi; FK `fault → fault_cluster` là FK đơn, không kèm xã | `FaultCluster.cs:26-58`, `FaultConfigurations.cs:36-40,145-146` |
| H-7 | Thứ tự dọc tuyến **được chụp lúc xử lý**: `gis_snapshot.poles[]` mang `segment_id`, `chainage_m`, `side_of_route`, `geometry_json`; `pole_observation.chainage_m` | `SurveyProcessor.cs:82-84`, `SurveyChainageQuery.cs:78-96`, `SurveyProcessing.cs:63` |
| H-8 | `position` của `GET /work-orders/{id}/poles` là số thứ tự **tính lúc đọc** từ hình học hiện tại, không phải cột bền | `WorkOrderPoles.cs:138-154` |
| H-9 | Một cột một lựa chọn mỗi run (`PublicationSet` → `Choose`), nên hai pass không nhân đôi; ON/OFF mâu thuẫn giữa các pass → `unknown` | `SurveyPublicationRules.cs:41-46,72-80` |
| H-10 | `SeverityFor` **ném exception** với `SegmentOutage` | `SurveyPublicationRules.cs:85-90` |
| H-11 | `fault_cluster.clustering_model_version` đã đăng ký `VersionReference.Text` → `VersionedResultColumnTests` **đang xanh** dù chưa gì ghi; test không kiểm giá trị | `FaultsModule.cs:28` |
| H-12 | `ArtifactComponents.All` không có thành phần nào cho thuật toán gom cụm; danh sách nằm trong CHECK | `ArtifactVersion.cs:37-55` |
| H-13 | Khoá `system_setting` nằm trong CHECK sinh từ `SystemSettingKeys.All`; thiếu dòng → `ReadAsync` ném | `SystemSetting.cs:55-67,78-84,91-96` |
| H-14 | `AuditWriteGuard`: `SaveChanges` có entity `IAudited` đổi phải mang **đúng một** `AuditEvent` | `AuditWriteGuard.cs:16-21` |
| H-15 | `Publish` khoá **cột**; đường sửa tuyến khoá **tuyến trước, cột sau** | `SurveyReviewService.cs:233-235`, `AssetCrudService.cs` (`UpdateSegmentAsync`) |
| H-16 | `GET /map/segments` đã đọc `has_active_segment_fault` từ `segment_outage` đang mở | `MapQueryService.cs:222-225` |
| H-17 | Follow-up phiếu chỉ mang sự cố **có `pole_id`**; phiếu từ chối tập sự cố khác xã | `WorkOrderService.cs:263-277,330-331` |
| H-18 | Không endpoint `/statistics/…` nào đọc bảng `fault`. `GET /faults` (tổng) và `GET /sync/bundle` (`open_faults`) đếm mọi dòng `fault` | `FaultQueryService.cs:81-90`, `SyncBundleService.cs:75` |
| H-19 | Không có luật tự đóng sự cố khi sweep sau thấy đèn sáng | `FaultTransitions.cs:14-20` |

## 2. Thiết kế đề xuất (hai agent thống nhất sau vòng 2)

1. **Một dòng `fault` cấp đoạn**: `fault_type = segment_outage`, `pole_id = null`, `segment_id`, `cluster_id` → một dòng `fault_cluster` mới,
   `source_channel = cv`, `data_source` của sweep, `fault_status = detected`. `lat` / `lng` = trung điểm hai cột đầu và cuối chuỗi, lấy từ
   `gis_snapshot` (toạ độ lúc xử lý). `origin_observation_id = null` (H-4), `status_confidence = null`.
2. **Giữ N sự cố bóng**, gắn `cluster_id`. N dòng là *bằng chứng theo cột*, dòng cấp đoạn là *nguyên nhân*. Bỏ N dòng thì follow-up không còn
   gì để mang (H-17) và mất dữ liệu đối chiếu precision / recall theo cột.
3. **Chuỗi** dựng trên `gis_snapshot.poles` theo `(segment_id, chainage_m, length(pole_id), pole_id)`, gộp hai bên đường. Thành viên là cột có
   lựa chọn `out` / `dim` của run. `normal`, `unknown`, không quan sát được đều **cắt** chuỗi.
4. **Cột bị từ chối công bố vì cũ** (H-1): là thành viên nếu trạng thái **đang công bố** của nó là `out` / `dim`; cắt chuỗi nếu là `normal` / `unknown`;
   không sinh thêm sự cố bóng cho nó. *(Claude ban đầu đề xuất "cũ thì cắt"; Codex chỉ ra cách đó chẻ đôi một sự cố thật. Claude đổi ý.)*
5. **Không cắt tại ranh giới xã.** Cụm và dòng cấp đoạn mang xã của **tuyến**; sự cố thành viên giữ xã của cột. Không ràng buộc nào ép cắt (H-6).
   *(Codex ban đầu đề xuất cắt; đổi ý sau khi kiểm guard và FK.)*
6. **Gặp cụm đang mở** cùng tuyến + cùng `data_source`: gộp **chỉ khi** chuỗi mới chồng hoặc kề chuỗi cũ (không có cột `normal` / `unknown` nào
   xen giữa trong snapshot); cách xa thì cụm mới. Không bao giờ gộp khác `data_source`. Sự cố bóng mở có sẵn chỉ được gắn khi `cluster_id` đang null.
7. **Audit không cần migration**: `FaultCluster` giữ nguyên không `IAudited`. Cụm + dòng cấp đoạn đi **một `SaveChanges` riêng** với một
   `AuditEvent` trên dòng cấp đoạn (after-state: `cluster_id`, cột thành viên, observation id, khoảng chainage, N, `run_id`, phiên bản luật, tỉ lệ
   `feeder_source = verified`). Cụm được ghi **trước** vòng sinh sự cố bóng để sự cố mới mang `cluster_id` ngay trong event `Created` sẵn có.
   Gắn sự cố cũ: một `SaveChanges` + một event mỗi dòng.
8. **Khoá**: khoá các `road_segment` của run theo thứ tự cố định **trước** khi khoá cột (H-15).
9. **Phiên bản và N**: thêm thành phần `clustering_algorithm` vào `ArtifactComponents` (server tự đăng ký từ code đang chạy, như các thuật toán
   khảo sát), ghi vào `fault_cluster.clustering_model_version`; thêm cột `fault_cluster.min_members` lưu N **lúc sinh**.
10. **`system_setting`**: `segment_outage_min_poles`, số nguyên, mặc định 3, sửa qua `PUT /admin/settings/{key}` sẵn có.
11. **Severity**: option `SurveyReview:SegmentOutageSeverity`, mặc định `high`, không cộng bậc theo POI (dòng cấp đoạn không có một cột đại diện).
12. **Không** thêm field API, **không** thông báo mới, **không** gom ở `ReviewedPolePhotoPublisher` (không có run / chainage), **không** tự đóng.

## 3. D-item — Mỹ chốt

| Mã | Câu hỏi | Đề xuất chung | Phương án kia và giá của nó |
|---|---|---|---|
| **D-1** | Chuỗi **chỉ toàn `dim`** có sinh `segment_outage` không? SF-3 viết "`out` / `dim`" | **Phải có ít nhất một thành viên `out`**; `dim` vẫn được tính vào độ dài chuỗi | Theo đúng chữ SF-3: ba bóng già liền nhau (cùng 0,79 so với baseline riêng) thành "mất điện cả đoạn" và tô cả tuyến. **Đề xuất này lệch chữ SF-3 → cần chốt lại** |
| **D-2** | Giữ N sự cố bóng + 1 dòng cấp đoạn? | Giữ | Chỉ 1 dòng: gọn số đếm, nhưng follow-up mất sự cố, mất bằng chứng theo cột |
| **D-3** | `unknown` / không quan sát được nằm giữa có cắt chuỗi? | Cắt | Coi như trong suốt: bắt được nhiều hơn nhưng dùng "không biết" làm bằng chứng — trái luật `unknown` |
| **D-4** | Hai bên đường: một chuỗi hay tách theo `side_of_route`? | Một chuỗi theo chainage | Tách: an toàn hơn khi hai bên khác mạch, nhưng một sự cố hai bên thành hai |
| **D-5** | Chuỗi vắt ranh giới xã trên tuyến liên xã | Không cắt; cụm theo xã của tuyến | Cắt: đơn giản phạm vi, nhưng mất ca 2 + 2 cột; người một xã có thể không thấy dòng cấp đoạn (vẫn thấy sự cố thành viên) ở phương án đề xuất |
| **D-6** | Sweep cũ duyệt muộn (mục 2.4) | Thành viên theo trạng thái đang công bố | "Cũ thì cắt": đơn giản, nhưng chẻ đôi sự cố thật |
| **D-7** | Cụm đang mở cùng tuyến (mục 2.6) | Gộp khi chồng / kề, ngoài ra cụm mới | Luôn gộp (gán sai nguyên nhân) · Không sinh mới (giấu đoạn mới) |
| **D-8** | Severity của dòng cấp đoạn | Option, mặc định `high` | `critical`; hoặc theo lớp + POI |
| **D-9** | Cận của `segment_outage_min_poles` | 2–10, mặc định 3 | Cận dưới 3 (không cho hạ xuống 2) |
| **D-10** | Hai migration nhỏ: thành phần `clustering_algorithm` (CHECK) và cột `fault_cluster.min_members` | Làm cả hai | Ghi N trong audit, phiên bản là chuỗi ghép: không migration nhưng không truy vấn / tái lập được |
| **D-11** | Không cắt chuỗi theo mạch điện ở Phase 2; chỉ ghi tỉ lệ `feeder_source = verified` vào audit | Đồng ý hoãn | Cắt tại ranh giới feeder đọc từ `pole` **hiện tại**: đúng điện hơn, nhưng là suy ngược lịch sử (feeder không có trong snapshot) |
| **D-12** | Ngoài phạm vi, mở ticket riêng: luật đóng khi sweep sau thấy sáng (H-19); cho trang chi tiết cột thấy sự cố cấp đoạn | Hoãn | Không tự đóng nghĩa là `has_active_segment_fault` đỏ tới khi Quản lý xử lý tay |

## 4. Năm cách sai mà build vẫn xanh (Phase 2 phải có test + phá thử cho từng cái)

1. Dựng chuỗi từ danh sách `faults` (chỉ cột `StageAsync == true`) hoặc từ hình học / `position` hiện tại thay vì snapshot.
2. Nối chuỗi qua `unknown` / không quan sát được.
3. Gộp cụm khác `data_source`, hoặc hai sweep đồng thời sinh hai cụm vì không khoá tuyến.
4. Ghi phiên bản đúng cú pháp nhưng sai kiểu tham chiếu → đếm sử dụng ra 0 (H-11); hoặc đọc N / phiên bản lúc truy vấn thay vì lúc sinh.
5. Khoá cột trước tuyến → deadlock với sửa tuyến; gắn `cluster_id` vào sự cố cũ mà không audit.

Hệ quả đếm cần báo consumer: `GET /faults` và `open_faults` của `GET /sync/bundle` sẽ có **N + 1** dòng cho một đoạn mất điện (H-18).

## 5. Ước lượng Phase 2

- **Code:** hàm thuần `SegmentOutageRules` (dựng chuỗi từ snapshot + lựa chọn) trong `Modules.Survey/Review`; sửa `SurveyReviewService.Accept` (khoá tuyến)
  và `Publish` (cụm trước, rồi sự cố bóng); `SurveyReviewOptions`; `SystemSettingKeys` / `SystemSettingValues`; `ArtifactComponents`; `FaultCluster.MinMembers`.
- **Migration (một, `Down()` đối xứng):** thêm khoá vào CHECK `system_setting` + seed dòng; thêm thành phần vào CHECK `artifact_version`;
  thêm `fault_cluster.min_members` (CHECK ≥ 2). Không bảng mới → không đụng `copy_dev_to_supabase.py`.
- **Test:** test thuần cho luật chuỗi (đủ N, thiếu N, `normal` / `unknown` / không quan sát cắt, hai bên đường, vắt xã, chỉ `dim`, cột cũ);
  test tích hợp accept sweep (một cụm, N + 1 dòng, `cluster_id` trên thành viên, audit đúng một event mỗi save, phiên bản + N ghi lúc sinh,
  gộp / không gộp cụm mở, tách `data_source`, hai accept đồng thời bằng `FOR NO KEY UPDATE`); `has_active_segment_fault` bật.
- **Tài liệu:** drift (SF-3 hiện thực + các D-item), `traps/survey.md`, `traps/faults-workorders.md`, OpenAPI (không đổi hình dạng), `tracking.html`.
- **Báo:** WP5 (đếm N + 1, tô tuyến), WP6 (`open_faults`), WP4 (CV-15 do backend làm theo luật, không phải model).
