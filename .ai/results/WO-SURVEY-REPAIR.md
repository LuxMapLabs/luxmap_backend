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
