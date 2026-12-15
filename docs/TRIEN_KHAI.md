# Hướng dẫn triển khai BlueAddress (1 máy chủ, ≤ 1 giờ)

Áp dụng cho Ubuntu Server 22.04/24.04 LTS (hoặc Windows Server có Docker Desktop — dùng các script `.ps1` tương ứng).
Toàn bộ dữ liệu (CSDL, ảnh, tệp đính kèm, bản sao lưu) nằm trên máy chủ của chủ đầu tư (§17.2).

## 1. Cấu hình tối thiểu

| Hạng mục | Tối thiểu | Khuyến nghị (≈ 50.000 hồ sơ, 50 người dùng đồng thời) |
|---|---|---|
| CPU | 4 vCPU | 8 vCPU |
| RAM | 8 GB | 16 GB (thêm 4 GB nếu bật OSRM toàn quốc) |
| Ổ đĩa | 100 GB SSD | 250 GB SSD + ổ/thư mục sao lưu riêng |
| Mạng | IP tĩnh, mở 80/443 | Tên miền `.gov.vn`, chứng thư hợp lệ |

## 2. Thành phần

```
Internet ──443──► nginx (TLS 1.2+, HSTS, CSP, rate limit)
                    ├─ /            → web      (React, quản trị)
                    ├─ /tra-cuu/    → portal   (cổng tra cứu công khai, noindex trang QR)
                    ├─ /app/        → field    (PWA hiện trường cho iOS/trình duyệt)
                    ├─ /api/, /hubs → api      (.NET 10, Hangfire, SignalR)
                    └─ /health      → api
api ──► postgis (PostgreSQL 16 + PostGIS 3.4) · minio (ảnh, tệp) · osrm (chỉ đường, tùy chọn)
```

Tệp: `docker-compose.yml`, `deploy/nginx/*.conf`, `.env.example`, `backend/Dockerfile`, `web/Dockerfile`, `portal/Dockerfile`, `mobile/Dockerfile`.

## 3. Cài đặt từng bước

### 3.1. Docker (≈ 5 phút)
```bash
sudo apt update && sudo apt install -y ca-certificates curl git jq
curl -fsSL https://get.docker.com | sudo sh
sudo usermod -aG docker $USER && newgrp docker
docker compose version     # ≥ v2.20
```

### 3.2. Mã nguồn và cấu hình (≈ 10 phút)
```bash
sudo mkdir -p /opt/blueaddress && sudo chown $USER /opt/blueaddress
git clone https://github.com/<to-chuc>/BlueAddress.git /opt/blueaddress && cd /opt/blueaddress
cp .env.example .env
# Sinh khóa ngẫu nhiên cho 4 biến bí mật:
for k in POSTGRES_PASSWORD MINIO_ROOT_PASSWORD JWT_SIGNING_KEY PII_KEY; do
  sed -i "s|^$k=.*|$k=$(openssl rand -base64 48 | tr -d '\n/+=' | cut -c1-48)|" .env; done
chmod 600 .env
nano .env    # REGISTRY/IMAGE_TAG (nếu dùng image CI), ASPNETCORE_ENVIRONMENT, SEED_DEMO…
```
- `PII_KEY` dùng mã hóa CCCD/SĐT (AES-256-GCM). **Mất khóa = không đọc lại được CCCD/SĐT**: lưu bản sao khóa ở nơi an toàn, tách khỏi bản sao lưu dữ liệu.
- API **từ chối khởi động** nếu khóa ngắn hơn 32 ký tự hoặc là giá trị mẫu (`dev-…`, `change…`).
- Bản trình diễn: `ASPNETCORE_ENVIRONMENT=Demo`, `SEED_DEMO=true` (có nút "Đặt lại dữ liệu demo", khôi phục < 30 giây).

### 3.3. Chứng thư TLS (≈ 5 phút)
- Có tên miền: dùng chứng thư của tỉnh hoặc Let's Encrypt, đặt vào `deploy/certs/fullchain.pem` và `deploy/certs/privkey.pem`.
  ```bash
  docker run --rm -v ./deploy/certs:/etc/letsencrypt -p 80:80 certbot/certbot certonly --standalone -d sonha.example.gov.vn
  # rồi sao chép live/<tên miền>/fullchain.pem, privkey.pem vào deploy/certs/
  ```
- Chưa có tên miền (chạy thử nội bộ): `./deploy/gen-cert.sh <ip-hoặc-tên>` tạo chứng thư tự ký.

### 3.4. Khởi động (≈ 15 phút lần đầu khi build tại chỗ; ≈ 3 phút khi kéo image từ CI)
```bash
docker compose up -d --build        # hoặc: docker compose pull && docker compose up -d
docker compose ps                   # mọi dịch vụ "healthy"/"running"
curl -k https://localhost/health/ready
```
Lần chạy đầu API tự áp dụng migration và tạo dữ liệu nền (quyền, vai trò, tài khoản `admin`). Dữ liệu demo chỉ tạo khi `SEED_DEMO=true`.

### 3.5. Sau cài đặt (≈ 10 phút)
1. Đăng nhập `https://<máy chủ>/` bằng `admin` / mật khẩu trong `docs/TAI_KHOAN_DEMO.md` → **đổi mật khẩu ngay** (Tài khoản cá nhân).
2. **Quản trị → Cấu hình hệ thống**: tên đơn vị, tâm bản đồ, bản đồ nền + khóa (QT-09), quy tắc đánh số (QT-08), URL cổng công khai.
3. **Danh mục → Đơn vị hành chính**: nhập ranh giới khu phố; **Đường, hẻm**: nhập tuyến từ OSM (`tools/osm-streets-import`) hoặc vẽ tay.
4. **Quản trị → Sao lưu, phục hồi**: bấm "Sao lưu ngay" và "Thử nghiệm phục hồi" để xác nhận cấu hình sao lưu.
5. **Quản trị → Giám sát hệ thống**: mọi thành phần "Hoạt động tốt" (OSRM "Suy giảm" nếu chưa bật — chỉ ảnh hưởng chỉ đường).

### 3.6. Chỉ đường OSRM (tùy chọn, ≈ 15 phút)
```bash
./tools/osrm/prepare.sh                     # tải vietnam-latest.osm.pbf + xử lý MLD (~4 GB RAM)
docker compose --profile osrm up -d osrm
```

### 3.7. App hiện trường
- **Android**: `mobile/tools/build_flavor.ps1 <MaXa>` (hoặc `.sh`) → `mobile/dist/<MaXa>/blueaddress-<maxa>.apk`; cấu hình đơn vị ở `mobile/flavors/<MaXa>.json` (applicationId, tên app, logo, địa chỉ máy chủ). CI tạo sẵn APK cho mỗi lần đẩy `main`.
- **iOS / trình duyệt**: mở `https://<máy chủ>/app/` trên Safari → Chia sẻ → "Thêm vào MH chính" (PWA, chạy ngoại tuyến).

## 4. CI/CD (GitHub Actions — `.github/workflows/ci.yml`)

| Job | Nội dung |
|---|---|
| `backend` | build, unit + integration test (Testcontainers PostGIS), kiểm tra gói có lỗ hổng |
| `web` (web, portal) | `tsc`, vitest, build, `npm audit` |
| `mobile` | `flutter analyze`, `flutter test`, build web, APK flavor TANAN |
| `e2e` | dựng toàn bộ stack docker (Demo) + Playwright 14 kịch bản §15 |
| `images` | build & đẩy image `ghcr.io/<owner>/blueaddress/{api,web,portal,field}:<sha>` |
| `deploy` | SSH vào máy chủ → `deploy/deploy.sh <sha>` |

Bật triển khai tự động: biến repo `DEPLOY_ENABLED=true`, secrets `DEPLOY_HOST`, `DEPLOY_USER`, `DEPLOY_SSH_KEY`, `DEPLOY_PATH` (vd. `/opt/blueaddress`).
Trên máy chủ đặt `REGISTRY=ghcr.io/<owner>/blueaddress` trong `.env` và `docker login ghcr.io` (token đọc gói).

**Quay lui (rollback)**: `deploy/deploy.sh` sao lưu trước nâng cấp → kéo image mới → khởi động → nạp lại nginx (để nhận IP container mới) → chờ `/health/ready` tối đa 5 phút → nếu lỗi tự đặt lại `IMAGE_TAG` cũ và khởi động lại. Quay lui thủ công:
```bash
./deploy/deploy.sh <sha-phiên-bản-trước>
```
Migration EF chỉ thêm cột/bảng nên bản cũ chạy được trên CSDL mới; trường hợp không tương thích → phục hồi bản sao lưu `*_pre-upgrade` (xem `SAO_LUU_PHUC_HOI.md`).

## 5. An toàn thông tin khi vận hành
- Chỉ mở cổng 80/443 (`ufw allow 80,443/tcp`), SSH bằng khóa, tắt đăng nhập root.
- PostGIS, MinIO **không** công bố cổng ra ngoài (chỉ trong mạng docker).
- Tắt Swagger trên môi trường thật nếu không cần: `SWAGGER_ENABLED=false`.
- Header bảo mật, CSP, HSTS, rate limit ở `deploy/nginx/`; API còn giới hạn đăng nhập 20 lần/phút/IP và khóa tài khoản theo cấu hình (QT-01).
- Nhật ký container xoay vòng (20 MB × 5). Nhật ký nghiệp vụ trong **Nhật ký hệ thống** (QT-07).
- Hồ sơ đề xuất cấp độ: `HO_SO_DE_XUAT_CAP_DO.md`; xử lý sự cố: `PHUONG_AN_XU_LY_SU_CO.md`.

## 6. Lệnh thường dùng
```bash
docker compose logs -f api                    # nhật ký API
docker compose restart api                    # khởi động lại API
docker compose exec postgis psql -U blueaddress   # truy vấn CSDL
./tools/backup/backup.sh manual               # sao lưu thủ công
docker compose pull && docker compose up -d   # cập nhật thủ công
```
