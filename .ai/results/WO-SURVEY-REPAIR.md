# WO-SURVEY-REPAIR

03/12/2026 · Backend trên nhánh `feature/WO-survey-repair-qr-inspection` từ `origin/dev` tại `c160fc3`.

- Đã kiểm tạo phiếu sửa từ khảo sát đã nghiệm thu, cùng hồ sơ và cùng sự cố. Audit của phiếu sửa ghi chuyển trạng thái xác nhận. Phiếu đang chạy giữ liên kết độc quyền với sự cố.
- Đã kiểm API báo cáo QR từ accept → inspection → verify → repair. Trước nghiệm thu, khi kết quả là `fault_absent` hoặc khi chỉ PATCH xác nhận, tạo phiếu sửa trả `INSPECTION_REQUIRED`. Cả hai luồng gợi ý lịch đưa sự cố QR chưa qua kiểm tra vào nhóm kiểm tra.
- WP5 cần nối nút tạo phiếu sửa với `follow-up` và hiển thị phản hồi `INSPECTION_REQUIRED` theo WSR-1…WSR-3 trong [contract-drift](../../docs/contract-drift.md).

## Lệnh kiểm

`dotnet build --disable-build-servers --nologo` (mã thoát 0)

```text
Build succeeded.
    0 Warning(s)
    0 Error(s)
```

`dotnet test tests/LuxMap.Api.Tests --disable-build-servers --filter 'FullyQualifiedName~SurveyPublicationTests|FullyQualifiedName~CitizenReviewTests|FullyQualifiedName~WorkOrderAutoDispatchTests|FullyQualifiedName~SchedulingSuggestionTests|FullyQualifiedName~WorkOrderTests' --nologo` (mã thoát 0)

```text
Passed!  - Failed:     0, Passed:   503, Skipped:     2, Total:   505, Duration: 4 m 20 s - LuxMap.Api.Tests.dll (net10.0)
```

Lượt riêng nhắm 5 ca của hai luồng, gồm kiểm audit khảo sát (mã thoát 0)

```text
Test Run Successful.
Total tests: 5
     Passed: 5
```

Phá thử trong thư mục build riêng, bỏ cặp survey → repair và đổi lookup từ báo cáo accepted sang merged. Hai ca hồi quy đỏ vì khảo sát bị chặn và sự cố QR được sửa sau PATCH (mã thoát 1). Đã khôi phục hai file nguồn.

```text
Failed!  - Failed:     2, Passed:     0, Skipped:     0, Total:     2, Duration: 1 s - LuxMap.Api.Tests.dll (net10.0)
```

`npx @redocly/cli lint docs/openapi/luxmap-v1.5.json` (mã thoát 0)

```text
Woohoo! Your API description is valid. 🎉
You have 10 warnings.
```

Kiểm lại OpenAPI và 5 ca luồng sau khi xuất khai báo 409 mới (mã thoát 0)

```text
Passed!  - Failed:     0, Passed:    49, Skipped:     0, Total:    49, Duration: 9 s - LuxMap.Api.Tests.dll (net10.0)
```

`dotnet test --no-build --disable-build-servers --nologo` (mã thoát 0) trên bản đã build với đầy đủ logic nghiệp vụ.
Khai báo OpenAPI 409 bổ sung sau khi lượt này bắt đầu và được kiểm lại riêng trong lượt 49 ca phía trên.

```text
Passed!  - Failed:     0, Passed:    21, Skipped:     0, Total:    21, Duration: 533 ms - LuxMap.IotBridge.Tests.dll (net10.0)
Passed!  - Failed:     0, Passed:   455, Skipped:     0, Total:   455, Duration: 985 ms - LuxMap.Shared.Tests.dll (net10.0)
Passed!  - Failed:     0, Passed:    47, Skipped:     0, Total:    47, Duration: 1 s - LuxMap.Persistence.Tests.dll (net10.0)
Passed!  - Failed:     0, Passed:    90, Skipped:     0, Total:    90, Duration: 6 s - LuxMap.Infrastructure.Storage.Tests.dll (net10.0)
Passed!  - Failed:     0, Passed:  2191, Skipped:     7, Total:  2198, Duration: 7 m 4 s - LuxMap.Api.Tests.dll (net10.0)
```

## Vòng 2 — WSR-4, WSR-5 (03/12/2026)

- WSR-4: sự cố `lamp_out` / `lamp_dim` sinh từ sweep đã duyệt được tạo ở `confirmed`, `confirmed_by` = Quản lý duyệt sweep.
- WSR-5: `follow-up` khảo sát → sửa chữa không lọc sự cố QR khớp kết quả khảo sát; sự cố `detected` được xác nhận lúc tạo phiếu và ghi `fault_changes`.

`dotnet build --disable-build-servers --nologo` (mã thoát 0, 0 Warning, 0 Error)

`dotnet test tests/LuxMap.Api.Tests --no-build --disable-build-servers --nologo` (mã thoát 0)

```text
Passed!  - Failed:     0, Passed:  2191, Skipped:     7, Total:  2198, Duration: 6 m 41 s - LuxMap.Api.Tests.dll (net10.0)
```

Phá thử: trả sweep về `detected` và bật lại lọc `AwaitingInspection` ở nhánh khảo sát → 3 ca đỏ (mã thoát 1):
`Existing_open_effective_type_suppresses_duplicate_and_normal_does_not_close_fault`,
`A_survey_can_follow_up_into_repair_only_after_verification`,
`A_survey_finding_stands_in_for_the_inspection_of_a_QR_fault_on_the_same_pole`.
Khôi phục bằng `cp` + `touch`, build lại, `SurveyPublicationTests` 46/46 đạt (mã thoát 0).

## Vòng 3 — WSR-6 (03/12/2026)

`PATCH /faults/{id}` nhận `confirmed → rejected` cho sự cố sinh từ sweep (`cv` + `origin_observation_id`), một định nghĩa ở
`FaultReviewRules.RejectableWhenConfirmed`, dùng cho cả `allowed_actions`, PATCH và `FaultTransitions`.

`dotnet test tests/LuxMap.Api.Tests --no-build --disable-build-servers --nologo` (mã thoát 0)

```text
Passed!  - Failed:     0, Passed:  2193, Skipped:     7, Total:  2200, Duration: 6 m 40 s - LuxMap.Api.Tests.dll (net10.0)
```

Phá thử từng chốt (mỗi lần 1 ca đỏ, mã thoát 1), khôi phục bằng `cp` + `touch` rồi 3/3 đạt:
bỏ `reject` khỏi `allowed_actions` → `A_confirmed_sweep_fault_can_still_be_rejected_as_a_false_positive`;
bỏ điều kiện `origin_observation_id` → `FaultReviewTests.Only_the_review_transitions_are_made_here`;
`FaultTransitions` từ chối `confirmed → rejected` → `A_confirmed_sweep_fault_can_still_be_rejected_as_a_false_positive`.

## Vòng 4 — WSR-6 mở rộng (03/12/2026)

Reject `confirmed → rejected` áp thêm cho sự cố từ ảnh / clip cột (`origin_pole_photo_id`) và bắt buộc `note`. Test xác nhận cột giữ
trạng thái đã công bố và sự cố khác trên cột không đổi.

`dotnet test tests/LuxMap.Api.Tests --no-build --disable-build-servers --nologo` (mã thoát 0)

```text
Passed!  - Failed:     0, Passed:  2195, Skipped:     7, Total:  2202, Duration: 6 m 48 s - LuxMap.Api.Tests.dll (net10.0)
```

Phá thử: bỏ nhánh sự cố ảnh → 2 ca `A_confirmed_photo_fault_can_still_be_rejected` đỏ; bỏ bắt buộc `note` →
`A_confirmed_sweep_fault_can_still_be_rejected_as_a_false_positive` đỏ. Khôi phục bằng `cp` + `touch`, 4/4 đạt.

## Vòng 5 — WSR-7 (03/12/2026)

`FaultItem.needs_inspection`; sự cố QR `confirmed` có kiểm tra `verified` ghi `fault_absent` (không phiếu nào ghi `fault_present`) reject
được kèm `note`. OpenAPI xuất lại; `redocly lint` hợp lệ (10 cảnh báo, mã thoát 0).

`dotnet test --no-build --disable-build-servers --nologo` lượt 1 (mã thoát 1): Shared 455, Persistence 47, Storage 90, IotBridge 21 đạt;
Api 2197 đạt, 7 bỏ qua, **1 đỏ** `SurveyIngestTests.Concurrent_create_returns_one_id_and_one_audit_and_conflicting_body_is_409`.
Nhánh không sửa mã nhận sweep hay test đó. Chạy riêng `SurveyIngestTests` 3 lần: 14/14 đạt cả ba. Chạy lại toàn bộ Api (mã thoát 0):

```text
Passed!  - Failed:     0, Passed:  2198, Skipped:     7, Total:  2205, Duration: 7 m 15 s - LuxMap.Api.Tests.dll (net10.0)
```

Nguyên nhân lượt đỏ chưa xác định (không giữ được thông báo lỗi).

Phá thử (mỗi lần mã thoát 1), khôi phục bằng `cp` + `touch` rồi 3/3 đạt: bỏ qua kết luận `fault_absent` → ca `fault_absent` đỏ;
bỏ `IgnoreQueryFilters` → ca `fault_present` đỏ; coi `inconclusive` là vắng → hai ca `inconclusive`, `fault_absent` đỏ.
