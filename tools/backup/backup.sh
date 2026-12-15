#!/usr/bin/env bash
# §17.5 Sao lưu thủ công từ máy chủ (ngoài lịch tự động 01:00 trong ứng dụng):
#   ./tools/backup/backup.sh [nhãn]      → backups/<yyyyMMdd-HHmmss>_<nhãn>/{db.dump,files.tar.gz,manifest.json}
# Chạy trong thư mục gốc triển khai (có docker-compose.yml và .env). Dùng pg_dump trong container postgis.
set -euo pipefail
cd "$(dirname "$0")/../.."
LABEL="${1:-manual}"
set -a; . ./.env; set +a
DIR="${BACKUP_DIR:-./backups}/$(date +%Y%m%d-%H%M%S)_${LABEL}"
mkdir -p "$DIR"
echo "==> CSDL → $DIR/db.dump"
docker compose exec -T postgis pg_dump -U blueaddress -d blueaddress -Fc --no-owner --exclude-schema=hangfire > "$DIR/db.dump"
echo "==> Tệp đính kèm (MinIO) → $DIR/files.tar.gz"
docker compose exec -T minio sh -c 'tar -C /data -czf - blueaddress 2>/dev/null' > "$DIR/files.tar.gz" || echo "Cảnh báo: không đọc được dữ liệu MinIO"
SHA=$(sha256sum "$DIR/db.dump" | cut -d' ' -f1)
cat > "$DIR/manifest.json" <<JSON
{ "createdAt": "$(date -u +%Y-%m-%dT%H:%M:%SZ)", "kind": "$LABEL", "imageTag": "${IMAGE_TAG:-}", "dbSha256": "$SHA",
  "dbBytes": $(stat -c %s "$DIR/db.dump"), "source": "tools/backup/backup.sh" }
JSON
echo "Xong: $DIR"
