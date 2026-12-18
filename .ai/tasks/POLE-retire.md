---
status: done
owner: codex
---

# POLE-RETIRE — "xoá" cột nhưng giữ phiếu và lịch sử (18/12/2026, Mỹ chốt)

Nhánh `feat/POLE-retire`, tách từ `feat/CABINET-retire`. Đọc hai commit cuối (`git log -p -2 -- src tests`): tủ điện đã làm đúng
kiểu này (cột `retired_at`, trigger từ chối gắn mới, `HoldingTheirCode()`, mã dùng lại). Làm cột theo cùng khuôn.

## Phạm vi

1. `pole.retired_at timestamptz null`; `external_ref` của cột chỉ unique giữa cột đang dùng; `lamp_code` chỉ unique giữa bóng
   chưa tháo (`removed_date IS NULL`). Một migration; `Up()` không có drop nào ngoài hai index đó, `Down()` đối xứng.
2. `PUT /api/v1/assets/poles/{poleId}/retirement` (`ManageAssets`), 204, lặp lại không đổi gì, ngoài phạm vi xã → 404.
   **Không** làm khôi phục.
3. Từ chối 409 `POLE_IN_USE` khi cột còn: sự cố mở (`FaultStatusSets.Open`), phiếu chưa kết thúc (kể cả qua sự cố của phiếu),
   hoặc báo cáo công dân đang chờ duyệt. `details` nêu ID. Hỏi qua port, không thêm project reference ngược chiều.
4. Khi ngừng: mọi bóng đang lắp nhận `removed_date` (ngày UTC).
5. Trigger DB từ chối gắn mới vào cột đã ngừng (bảng nào trỏ `pole_id` mà một thao tác mới có thể ghi), middleware → 409
   `POLE_RETIRED`, cùng kiểu `cabinet_not_retired`. Đường ghi **tự động hoặc theo mẻ** (công bố sweep, job, sync, import) phải
   **bỏ qua có lý do** cột đã ngừng, không để trigger làm hỏng cả mẻ. Ghi lại dữ liệu lịch sử (đổi trạng thái sự cố cũ, sửa hồ sơ)
   vẫn được.
6. Ẩn cột đã ngừng ở **hiện trạng**: danh sách tài sản và `pole_count`, bản đồ, độ phủ, thống kê trạng thái cột, chọn cột khi tạo
   phiếu / đề xuất lịch / auto-dispatch, khảo sát mới, sync bundle (trừ cột còn nằm trong phiếu đang giữ), trang công dân + QR,
   điều khiển đèn, bảo trì đến hạn, file xuất và đối chiếu import. **Giữ đọc được**: chi tiết theo ID (thêm `retired_at`), phiếu cũ,
   sự cố cũ (vẫn có toạ độ và mã), ảnh, kết quả khảo sát cũ, lịch sử bảo dưỡng.
7. Tạo hoặc nhập Excel trùng mã cột đã ngừng → cột mới. Excel không thêm cột nào.
8. Cột nhập nhầm chưa có dữ liệu vẫn xoá thật như hiện nay; thông báo từ chối gợi ý ngừng sử dụng.

## Không được

Không query filter toàn cục mới (lịch sử phải đọc được). Không `ExecuteUpdate`/`ExecuteDelete`. Không đổi hành vi tủ điện.
Không commit, không đụng server, không sửa `docs/openapi/*.json` (file sinh).

## Xong khi

Build 0 lỗi (`dotnet build --disable-build-servers`); có test tích hợp trong `tests/LuxMap.Api.Tests` cho các mục 2–7 (sandbox
không có Docker: viết, biên dịch, không chạy); dòng tóm tắt trong `docs/openapi/tools/gen_consolidated_spec.py` cho endpoint mới;
mục drift `POLE-RETIRE` đầu `docs/contract-drift.md`; một card ở `tracking.html`. Báo cáo cuối: liệt kê **từng** chỗ đọc cột đã
ẩn, từng chỗ cố ý giữ, và chỗ nào còn phân vân.

**Chốt sau Codex (cách A):** `lamp_code` chỉ được trả bởi bộ đèn của cột đã ngừng (`fixture.code_released`), thay cho mục 1 về `removed_date`.
