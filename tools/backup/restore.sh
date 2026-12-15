#!/usr/bin/env bash
# §17.5 Phục hồi từ dòng lệnh (khi giao diện không dùng được). XÓA dữ liệu hiện tại!
#   ./tools/backup/restore.sh backups/20261215-010000_Daily
# Bước: sao lưu an toàn → dừng api → pg_restore (giữ extension PostGIS, chỉ thay dữ liệu) → tệp → khởi động api (tự migrate).
set -euo pipefail
cd "$(dirname "$0")/../.."
SRC="${1:?Thiếu thư mục bản sao lưu}"
[ -f "$SRC/db.dump" ] || { echo "Không có $SRC/db.dump" >&2; exit 1; }
if [ -f "$SRC/manifest.json" ] && command -v jq >/dev/null; then
  WANT=$(jq -r '.dbSha256 // .sha256 // empty' "$SRC/manifest.json")
  if [ -n "$WANT" ] && [ "$WANT" != "$(sha256sum "$SRC/db.dump" | cut -d' ' -f1)" ]; then echo "Mã băm db.dump không khớp manifest" >&2; exit 1; fi
fi
read -r -p "Gõ chính xác tên bản sao lưu ($(basename "$SRC")) để xác nhận phục hồi: " CONFIRM
[ "$CONFIRM" = "$(basename "$SRC")" ] || { echo "Hủy."; exit 1; }

./tools/backup/backup.sh pre-restore
docker compose stop api
# Same TOC filter as BackupService: never drop/recreate extensions or schemas (PostGIS type OIDs must stay stable).
docker compose exec -T postgis sh -c 'cat > /tmp/ba.dump' < "$SRC/db.dump"
docker compose exec -T postgis sh -c "pg_restore -l /tmp/ba.dump | grep -Ev '^[0-9]+; [0-9]+ [0-9]+ (EXTENSION|COMMENT - EXTENSION|SCHEMA|COMMENT - SCHEMA) ' > /tmp/ba.list && \
  pg_restore -U blueaddress -d blueaddress --clean --if-exists --no-owner --single-transaction -L /tmp/ba.list /tmp/ba.dump; rc=\$?; rm -f /tmp/ba.dump /tmp/ba.list; exit \$rc"
if [ -f "$SRC/files.tar.gz" ]; then
  docker compose exec -T minio sh -c 'rm -rf /data/blueaddress && tar -C /data -xzf -' < "$SRC/files.tar.gz"
fi
docker compose start api
echo "Đã phục hồi từ $SRC. Kiểm tra: docker compose exec api curl -s localhost:8080/health/ready"
