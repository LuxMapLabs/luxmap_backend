# LuxMap — Backend (WP2)

LuxMap là nền tảng GIS + IoT + thị giác máy tính để quản lý tài sản và sự cố chiếu sáng đường giao thông nông thôn
(đồ án FA26SE222). Repo này là backend: một modular monolith ASP.NET Core (.NET 10) trên PostgreSQL + PostGIS, phục vụ
Web SPA (WP5), app Android (WP6) và engine CV (WP4) qua REST API `/api/v1`.

Thiết bị IoT, firmware, registry, điều khiển HTTP/MQTT, job offline và Bridge diagnostics cùng nằm trong
`src/LuxMap.Modules.IOT` (phase 2-A). Project `Modules.Telemetry` đã được hợp nhất; dữ liệu đo và lịch sử vẫn được giữ.

- Đặc tả API: [`docs/api-contract-v1.1.md`](docs/api-contract-v1.1.md) — nguồn sự thật, thắng mọi tài liệu khác
- Ngừng sử dụng cột, giữ phiếu và lịch sử (POLE-RETIRE): [`docs/pole-retirement.md`](docs/pole-retirement.md)
- Sổ tài sản, lịch sử bảo trì tủ/node/cột và phiếu bảo trì/offline cho tủ/node (ASSET-MAINTENANCE C+B, SELF-SIGNED): [`docs/asset-maintenance.md`](docs/asset-maintenance.md)
- Gợi ý phân lịch cho Quản lý (5 nhóm cảnh báo, GPS và khảo sát): [`docs/work-order-scheduling-suggestions.md`](docs/work-order-scheduling-suggestions.md)
- Đọc code từ đâu: [`docs/code-walkthrough.md`](docs/code-walkthrough.md)
- Sơ đồ trạng thái (sự cố, phiếu, khảo sát, QR, lệnh đèn…), viết bằng tiếng Anh: [`docs/state-machines.md`](docs/state-machines.md)
- Quy ước lõi và bảng tra cứu theo vùng: [`CLAUDE.md`](CLAUDE.md); bẫy chi tiết ở [`docs/agents/traps/`](docs/agents/traps/)
- Lệnh và cấu hình chi tiết: [`docs/development.md`](docs/development.md)
- Google sign-in (tuỳ chọn, ACCT-4 SELF-SIGNED): [`docs/deploy/google-login.md`](docs/deploy/google-login.md)
- Triển khai lên máy chủ: [`docs/deploy/vps.md`](docs/deploy/vps.md)

## Chạy lần đầu sau khi clone

### 1. Cài sẵn

- [.NET SDK 10.0](https://dotnet.microsoft.com/download)
- [Docker Desktop](https://www.docker.com/products/docker-desktop/) — đang chạy
- Python 3 (chỉ để nạp dữ liệu mẫu, không cần thư viện nào thêm)
- Công cụ migration, đúng phiên bản EF Core của repo: `dotnet tool install --global dotnet-ef --version 10.0.11`

### 2. Cấu hình

```bash
cp .env.example .env
```

`.env.example` đã có sẵn giá trị chạy được trên máy dev (database, MinIO, mật khẩu tài khoản demo, hộp thư Mailpit).
Nên thay `JWT_SIGNING_KEY` bằng một khoá thật: `openssl rand -base64 48`. **Không commit `.env`.**

### 3. Nạp image MinIO (chỉ máy mới)

Image MinIO không còn tải ẩn danh được từ Docker Hub hay quay.io. Xin BE1 file `luxmap-minio-images.tar` rồi:

```bash
docker load -i luxmap-minio-images.tar
```

SHA-256 của file phải là `6832673c39f69e84cb1411fe52e462912ffe2affcb5923bfe572cad75f11c03c`. Máy đã từng chạy dự án thì
bỏ qua bước này. Chưa có file thì vẫn chạy được API và test bằng `docker compose up -d postgres mailpit` — chỉ phần lưu
ảnh / video không hoạt động.

### 4. Bật hạ tầng

```bash
docker compose up -d
docker compose ps
```

Chờ `postgres`, `redis`, `minio`, `mailpit` ở trạng thái `healthy` (lần đầu khoảng 30–60 giây). `luxmap_minio_mc` thoát với
`Exited (0)` là bình thường: nó chỉ tạo bucket.

| Dịch vụ | Địa chỉ |
|---|---|
| PostgreSQL + PostGIS | `localhost:5433` — database `luxmap_dev` |
| Redis | `localhost:6380` |
| MinIO console | http://localhost:9001 |
| Mailpit (thư mời / đặt lại mật khẩu) | http://localhost:8025 |

Trùng cổng thì đổi trong `.env` (`POSTGRES_PORT`, `REDIS_PORT`…), không sửa `docker-compose.yml`.

### 5. Tạo database và dữ liệu mẫu

```bash
dotnet ef database update -p src/LuxMap.Persistence -s src/LuxMap.Api
dotnet run --project src/LuxMap.Api -- --seed
python3 scripts/seed_mock_set.py --apply
```

- `--seed` tạo một xã và bốn tài khoản demo; mật khẩu lấy từ `SEED_*_PASSWORD` trong `.env`.
- `seed_mock_set.py` nạp bộ dữ liệu mẫu của FE (3 tuyến, 103 cột, 28 sự cố) — tuỳ chọn. ⚠️ Nó **xoá trọn các bảng tài
  sản** rồi ghi lại, nên chỉ chạy trên database của chính bạn.

| Username | Vai trò |
|---|---|
| `admin` | Quản trị hệ thống |
| `agency` | Cấp giám sát (chỉ đọc) |
| `engineer` | Quản lý |
| `crew` | Kỹ sư hiện trường |

### 6. Chạy API

```bash
dotnet run --project src/LuxMap.Api
```

Mở **http://localhost:5141/swagger**. Gọi `POST /api/v1/auth/login` với một tài khoản ở trên, copy `access_token`, bấm
**Authorize** và dán token (không kèm chữ `Bearer`). Field `username` nhận username hoặc email ở cả login mobile
và `/api/v1/auth/web/login` (ACCT-3 SELF-SIGNED, xem [contract-drift.md](docs/contract-drift.md#acct-3--đăng-nhập-bằng-username-hoặc-email-08112026)).

### 7. Chạy test

```bash
dotnet test
```

Test tích hợp (`LuxMap.Api.Tests`) **tự dựng một container PostGIS dùng một lần** (Testcontainers, BE-36): migrate, seed
bốn tài khoản và nạp bộ mẫu FO-26 ngay trong lượt chạy, rồi bỏ container khi xong. Chúng **không bao giờ chạm `luxmap_dev`**
và không cần `docker compose up`. Cần: Docker Desktop đang chạy, `python3`, và `.env` (vẫn là nguồn mật khẩu seed, khoá JWT,
cấu hình SMTP). `.env` **không được** chứa `ConnectionStrings__LuxMap` — test từ chối chạy nếu có. Biến cùng tên đặt trong
terminal bị bỏ qua: không có chế độ chạy test trên database có sẵn.

## Khi gặp lỗi

| Hiện tượng | Cách xử lý |
|---|---|
| API dừng ngay lúc khởi động, báo thiếu cấu hình | Thiếu `.env` hoặc thiếu biến — so lại với `.env.example` |
| `--seed` từ chối chạy | Còn migration chưa áp — chạy lại `dotnet ef database update …` |
| `docker compose up` không tải được image MinIO | Làm bước 3 |
| Muốn xoá sạch database dev | `docker compose down -v && docker compose up -d` — **mất toàn bộ dữ liệu**, rồi làm lại bước 5 |

Mọi chi tiết khác (CI, xuất OpenAPI, xác thực, phân quyền, luồng khảo sát): [`docs/development.md`](docs/development.md).
