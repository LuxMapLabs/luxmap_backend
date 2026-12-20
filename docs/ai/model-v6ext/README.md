# Model ON/OFF — YOLO11n trên Roboflow v6 + ảnh ngoài (20/12/2026)

`src/LuxMap.Modules.AI/Models/best.onnx`, SHA-256 `bed88d4ab657c1eb2f938fad42d7793dc8242e92d0b202193b49d15c5dc20b5b` (ghim ở `Ai:ModelSha256`). Thay bản `9007bdbd…` (v4).

## Nguồn

- Train (notebook Colab của nhóm, chưa lưu trong repo): Roboflow version 6 (815 ảnh) + khoảng 1.890 ảnh đêm CC BY 4.0 từ 6 dataset
  Roboflow Universe, Ultralytics `8.4.173`, `imgsz=640, epochs=120, patience=30, seed 0`. File `luxmap_n_best.pt`.
- Export: `format=onnx, imgsz=640, nms=False, simplify=False, dynamic=False, batch=1`, opset 18.

## Đo (20/12/2026, chạy lại trên máy)

Test-final: 164 ảnh một cột mới của version 7, bỏ 64 ảnh có dHash ≤ 4 so với train / valid của nhóm, còn 100 ảnh (70 hộp
`normal`, 30 hộp `out`). ONNX chạy bằng ONNX Runtime, tiền xử lý mô phỏng backend bằng OpenCV, NMS IoU 0,45, khớp IoU 0,5.

| conf | Model | `normal` P / R / F1 | `out` P / R / F1 |
|---|---|---|---|
| 0,25 (đang chạy) | mới | 0,889 / 0,914 / 0,901 | 0,897 / 0,867 / 0,881 |
| 0,25 (đang chạy) | v4 | 0,900 / 0,900 / 0,900 | 0,862 / 0,833 / 0,847 |
| 0,40 | mới | 0,914 / 0,914 / 0,914 | 0,897 / 0,867 / 0,881 |

## Giới hạn — đọc trước khi dùng số ở trên

- **Valid của version 7 (92 ảnh, chủ yếu frame video) cho kết quả thấp**, conf 0,25: `normal` P 0,713 / R 0,878; `out` P 0,757 /
  **R 0,475** (31 trên 59 hộp bị bỏ sót), 1 hộp `out` bị gọi thành `normal`. v4 đạt cao hơn ở đây nhưng đã train trên 60 trong 92
  ảnh đó nên không so được. Trên 32 ảnh v4 chưa train, hai model tương đương (`out` chỉ 7 hộp).
- Test-final là ảnh một cột; không đại diện cho clip hay video khảo sát, chưa có dữ liệu thực địa của xã đối tác.
