# CITIZEN-ACCEPT-DETECTED — kết quả 02/12/2026

Nhánh `feat/CITIZEN-ACCEPT-DETECTED`. Để thay đổi trong working tree, **không stage / commit / push**, theo yêu cầu của Mỹ.

## File thay đổi

- `src/LuxMap.Modules.Faults/FaultReportService.cs`: bỏ xác nhận ngay, dependency `FaultTransitions` hết dùng và `confirmed_by` trong audit created; sửa XML comment.
- `src/LuxMap.Modules.Citizen/{CitizenReviewService,CitizenReportsController}.cs`: mô tả accept tạo detected, chờ xác nhận.
- `tests/LuxMap.Api.Tests/CitizenReviewTests.cs`: sửa hai kỳ vọng cũ; kiểm null người / giờ xác nhận, audit không có confirmed_by, allowed_actions confirm / reject; teardown phiếu mới theo FK (work_order_fault → work_order).
- `tests/LuxMap.Api.Tests/CitizenReviewLifecycleTests.cs`: thêm 4 ca (theory 2 nhánh + 2 fact): inspection present → Manager verify confirmed; absent → nhả liên kết, giữ detected → reject tay; QR thứ hai → 409 → merge không đổi fault; danh sách / bản đồ / thống kê và Manager PATCH confirm. Kèm bundle trên cột có / chưa tuyến, repair chờ xác nhận, kỹ sư không PATCH confirm, thông báo phiếu. Dùng helper / tài khoản fixture, AssetDatabaseCollection và ID sinh thật; fixture chung dọn báo cáo trước fault / QR / cột.
- `docs/contract-drift.md`: CAD-1…CAD-4 ở đầu, Mỹ 02/12/2026 SELF-SIGNED; D-18 superseded, giữ lịch sử CQ-3 / PC-6 và ghi chú WP5 / WP6.
- `docs/agents/traps/{citizen,faults-workorders}.md`, `docs/state-machines.md`, `tracking.html`: đồng bộ luồng và giới hạn kiểm.
- `docs/openapi/tools/gen_consolidated_spec.py`, `docs/openapi/luxmap-v1.5.json`: mô tả detected thay confirmed; file sinh chỉ đổi summary accept, không đổi schema / field / enum.

## ✅ Đã kiểm

Restore offline từ cache (mã thoát 0):

```bash
dotnet restore --disable-build-servers --disable-parallel --source /Users/nhm809/.nuget/packages -p:NuGetAudit=false -m:1
dotnet build --disable-build-servers --no-restore -m:1 -v:quiet
```

Output lượt build cuối, mã thoát **0**:

```text
Build succeeded.
    0 Warning(s)
    0 Error(s)

Time Elapsed 00:00:08.19
```

`git diff --check` và Python AST của generator đạt. Generator offline, mã thoát 0:

```text
wrote docs/openapi/luxmap-v1.5.json: paths=163 implemented_ops=211 not_implemented_ops=0 schemas=365
```

`npx --offline @redocly/cli lint …` không tìm được metadata cache (`ENOTCACHED`); gọi đúng CLI đã có trong cache thay thế:

```bash
node /Users/nhm809/.npm/_npx/1738445911c9ab26/node_modules/@redocly/cli/bin/cli.js lint docs/openapi/luxmap-v1.5.json
```

Mã thoát **0**, `Your API description is valid`, **10 warnings** ở phần không đổi (license, localhost, ref sibling, unused components).

## ⚠️ Chưa kiểm / lệnh chạy ngoài sandbox

- Không có Docker: **chưa chạy integration tests, vòng HTTP / DB thực tế, toàn bộ LuxMap.Api.Tests hay mutation**. Build chỉ chứng minh các test biên dịch được.
- `dotnet build --disable-build-servers` mặc định bị treo không output; build một worker sau restore offline đã đạt như trên.
- Lệnh Swagger export thô bị treo không output, đã ngắt (130); **không sửa tay `luxmap-v1.json`**. Python generator chạy offline từ raw spec hiện có; diff sinh ra chỉ một summary. Chạy lại pipeline chuẩn ngoài sandbox:

```bash
dotnet tool restore
dotnet build src/LuxMap.Api --disable-build-servers
Swagger__Enabled=true Cors__AllowedOrigins__0=https://localhost:3000 dotnet swagger tofile --output docs/openapi/luxmap-v1.json src/LuxMap.Api/bin/Debug/net10.0/LuxMap.Api.dll v1
python3 docs/openapi/tools/gen_consolidated_spec.py
npx @redocly/cli lint docs/openapi/luxmap-v1.5.json
dotnet test tests/LuxMap.Api.Tests --disable-build-servers
```

Phá thử: tạm đưa lại `FaultTransitions.Apply(fault, FaultStatus.Confirmed, now, ActorId)` ở StageReviewedReportAsync (khôi phục dependency hoặc dùng instance tạm), build lại và chạy `CitizenReviewTests`. Các assert trước inspection phải đỏ; khôi phục bằng `cp` / `touch`, build lại rồi chạy cả suite. Chưa thực hiện trong sandbox.

## 📌 Quyết định ngoài chữ ticket

Không quyết định hành vi mới. Sửa thêm đúng đoạn QR trong `docs/state-machines.md` vì nó vẫn mô tả accept tạo confirmed; giữ tiếng Anh theo file. Thêm kiểm repair bị chặn, kỹ sư không confirm và bundle cột chưa tuyến để bảo vệ các đường sẵn có. Không sửa dữ liệu cũ / migration / FSM / capability / client / CITIZEN-CV-AUTO C. WP5 / WP6 chưa được gửi thông báo; ghi chú đã nằm trong CAD.

## ✅ Kiểm lại ngoài sandbox (Claude, 02/12/2026)

- `dotnet test tests/LuxMap.Api.Tests --no-build --disable-build-servers` toàn bộ: **2180 đạt, 7 bỏ qua, 0 lỗi, mã thoát 0** (6 phút 51 giây).
- Lọc `CitizenReview`/`CitizenReport`: 76/76 đạt.
- **Phá thử:** thêm lại `fault.FaultStatus = Confirmed; ConfirmedBy; ConfirmedAt` ngay trước `db.Add(fault)` trong `StageReviewedReportAsync` → **6 test đỏ**
  (hai test accept, `Accepted_detected_QR_fault_appears_in_reads_and_can_be_confirmed_by_Manager_PATCH`, hai nhánh của
  `Accepted_QR_fault_waits_for_inspection_verification_or_manual_rejection`, `A_second_QR_report_conflicts_then_merges…`). Khôi phục bằng `cp`, build lại, suite xanh.
- Không chạy lại pipeline swagger đầy đủ (`dotnet swagger tofile`): spec chỉ đổi một dòng summary do generator Python sinh, lint do Codex chạy (valid, 10 cảnh báo cũ).
