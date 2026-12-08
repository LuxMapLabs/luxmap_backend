# SURVEY-SEGMENT-OUTAGE — Phase 2 (hiện thực)

Ngày 10/11/2026 · nhánh `feat/SURVEY-segment-outage` (từ `origin/dev` d128e97, gồm commit Phase 1) · Claude viết, Codex `-p river` review
(`.ai/reviews/SURVEY-SEGMENT-OUTAGE-p2-by-codex.md`). D-1…D-12 của Phase 1: **Mỹ chốt theo đề xuất, 10/11/2026**.

## Đã làm

- `SegmentOutageRules` (hàm thuần): đọc cột có `segment_id` / `chainage_m` / `geometry_json` từ `gis_snapshot`; dựng chuỗi tối đa các cột
  `out` / `dim` liền nhau theo chainage; giữ chuỗi có ≥ N cột, ≥ 1 cột `out`, ≥ 1 cột do accept này công bố; trả kèm hai cột kề hai đầu.
- `SurveyReviewService`: accept khoá các tuyến của snapshot (`FOR NO KEY UPDATE`) trước khi khoá cột. `Publish` công bố trạng thái mọi xã trước,
  rồi `RaiseSegmentOutages` (khoá mọi sự cố mở liên quan → gộp vào cụm đang mở chồng / kề cùng tuyến + `data_source`, hoặc ghi cụm + dòng
  `segment_outage` trong một `SaveChanges` với một audit event), rồi sinh sự cố bóng mang `cluster_id`, rồi `JoinOpenLampFaults` gắn sự cố bóng
  mở có từ trước (audit `details_changed`). Tuyến tồn tại mà ngoài phạm vi → 403 `COMMUNE_FORBIDDEN`.
- Setting `segment_outage_min_poles` (2–10, mặc định 3); thành phần phiên bản `clustering_algorithm`; cột `fault_cluster.min_members`;
  option `SurveyReview:SegmentOutageSeverity` (mặc định `high`).
- Migration `20261110091547_AddSegmentOutageClustering`: đã đọc `Up()` / `Down()` — chỉ dựng lại bốn CHECK của setting và CHECK thành phần
  phiên bản, thêm cột + CHECK, seed một dòng. `Down()` từ chối khi đã có dữ liệu mới, rồi xoá dòng seed. Không `DropIndex` / `AlterColumn` lạ.

## Bằng chứng chạy (macOS, PostGIS qua Testcontainers)

```text
$ dotnet test tests/LuxMap.Api.Tests --disable-build-servers --filter "FullyQualifiedName~SegmentOutage"
Passed!  - Failed:     0, Passed:    26, Skipped:     0, Total:    26, Duration: 9 s - LuxMap.Api.Tests.dll (net10.0)

$ dotnet test --disable-build-servers          (sau khi sửa theo review)
Passed!  - Failed:     0, Passed:   421, ... LuxMap.Shared.Tests.dll
Passed!  - Failed:     0, Passed:    45, ... LuxMap.Persistence.Tests.dll
Failed!  - Failed:     1, Passed:  1607, Skipped:     7, Total:  1615, Duration: 4 m 20 s - LuxMap.Api.Tests.dll (net10.0)
  Failed LuxMap.Api.Tests.AvatarTests.Both_concurrent_uploads_succeed_and_leave_one_complete_set   Expected: 3719  Actual: 3712

$ dotnet build src/LuxMap.Api --disable-build-servers
    0 Warning(s)    0 Error(s)

$ python3 docs/openapi/tools/gen_consolidated_spec.py && npx @redocly/cli lint docs/openapi/luxmap-v1.5.json
wrote docs/openapi/luxmap-v1.5.json: paths=122 implemented_ops=157 not_implemented_ops=0 schemas=290
Woohoo! Your API description is valid. 🎉   You have 10 warnings.      (hai file spec không đổi)
```

**`AvatarTests` đỏ ở cả hai lượt chạy toàn bộ trên nhánh này, xanh khi chạy riêng** (`--filter SystemSettingsTests|AvatarTests`: 37 xanh). Thay đổi
này không chạm avatar; test đó kiểm hai upload đồng thời và lần đỏ cho thấy số byte trên row lệch object đã lưu. Xem mục Tồn đọng.

Lượt chạy toàn bộ đầu tiên còn đỏ `SystemSettingsTests.The_list_has_both_settings…` (danh sách khoá là literal) — đã sửa test, thêm kiểm 3 / 2 / 10 / `poles`.

## Phá thử — 12 chốt, mỗi lần chạy `--filter SegmentOutage`, khôi phục bằng `copyfile` + `utime`

| Phá | Test đỏ |
|---|---|
| A `unknown` / không trạng thái không cắt chuỗi | 3 (thuần + tích hợp) |
| B bỏ điều kiện ≥ 1 `out` | `Dim_poles_lengthen_a_chain_but…` |
| C bỏ điều kiện ≥ 1 cột vừa công bố | `A_stale_pole_that_is_still_dark…` |
| D sắp theo ID thay vì chainage | 11 |
| E bỏ `FOR NO KEY UPDATE` trên tuyến | `Accept_waits_for_the_segment…` |
| F gộp cụm bỏ qua `data_source` | `An_open_outage_of_another_data_source_is_never_joined` |
| G `MinMembers` cứng = 3 | `The_threshold_is_read_from_the_setting_and_kept_on_the_cluster` |
| H không gắn sự cố bóng cũ | `An_open_lamp_fault_from_before_the_outage_joins…` |
| I chỉ gộp khi chung cột | `A_chain_touching_an_open_outage_joins_it…` |
| J sự cố bóng mới không mang `cluster_id` lúc tạo | `An_open_lamp_fault_from_before…` (đếm audit) |
| K tuyến ẩn bị bỏ qua thay vì từ chối | `A_reviewer_who_cannot_see_the_segments_commune_is_refused…` |
| L ghi phiên bản model thay cho hash luật | `Three_dark_poles_in_a_row_raise_one_outage…` |

## Tồn đọng

- **Chưa có test:** cuộc đua accept ↔ duyệt sự cố (đã khoá, chưa chứng minh); hai accept đồng thời ra đúng một cụm (mới chứng minh accept chờ khoá tuyến);
  số đếm sử dụng của phiên bản luật qua endpoint Admin.
- **Không tự đóng** sự cố cấp đoạn; **không cắt theo mạch điện**; chi tiết cột không hiện sự cố cấp đoạn (D-11, D-12 — ticket riêng).
- **Chuỗi `dim`** chỉ được kiểm ở test thuần; test tích hợp dùng `out` / `normal` / `unknown` / không quan sát (cột `dim` cần baseline).
- `AvatarTests.Both_concurrent_uploads_succeed_and_leave_one_complete_set` chập chờn — không thuộc ticket này, cần ticket riêng.
- **Chưa áp migration** lên `luxmap_dev` / VPS. **Chưa báo** WP5 / WP6 / WP4 (nội dung ở drift SEG-OUT-1).
- Review tốn 1.065.639 token dù prompt giới hạn file; lần sau cắt theo từng file hoặc đưa diff vào prompt.

## Rebase lên `dev` (06/12/2026)

- Nhánh `feat/SURVEY-segment-outage-v2` từ `origin/dev` (70840e1). Migration `20261110091547_…` ở trên đã dựng lại thành
  `20261206001434_AddSegmentOutageClustering`, nội dung giữ nguyên.
- `SurveyReviewService.Publish`: gom cụm chạy sau khi công bố trạng thái của mọi xã, trước vòng tạo sự cố bóng WSR-4 (để gắn
  `cluster_id` ngay lúc tạo). Dòng `segment_outage` giữ `detected` (drift SEG-OUT-1, mục rebase).
