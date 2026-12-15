#!/usr/bin/env bash
# Triển khai phiên bản mới trên máy chủ (CI gọi qua SSH): ./deploy/deploy.sh <IMAGE_TAG>
# 1) sao lưu trước khi nâng cấp  2) kéo image  3) khởi động lại  4) chờ /health/ready
# 5) không đạt → quay về IMAGE_TAG trước đó (migration EF chỉ thêm, bản cũ vẫn chạy được; nếu không → phục hồi bản sao lưu bước 1).
set -euo pipefail
cd "$(dirname "$0")/.."
NEW_TAG="${1:?Thiếu IMAGE_TAG}"
ENV_FILE=.env
PREV_TAG=$(grep -E '^IMAGE_TAG=' "$ENV_FILE" | cut -d= -f2- || echo latest)
set_tag() { if grep -qE '^IMAGE_TAG=' "$ENV_FILE"; then sed -i "s/^IMAGE_TAG=.*/IMAGE_TAG=$1/" "$ENV_FILE"; else echo "IMAGE_TAG=$1" >> "$ENV_FILE"; fi; }
wait_ready() {
  for i in $(seq 1 60); do
    if docker compose exec -T api curl -fsS http://localhost:8080/health/ready >/dev/null 2>&1; then return 0; fi
    sleep 5
  done
  return 1
}

echo "==> Sao lưu trước nâng cấp ($PREV_TAG → $NEW_TAG)"
./tools/backup/backup.sh pre-upgrade || echo "Cảnh báo: sao lưu trước nâng cấp lỗi"

set_tag "$NEW_TAG"
docker compose pull api web portal field
docker compose up -d --remove-orphans
# nginx resolves upstream names at start: reload so recreated containers (new IPs) are reached
docker compose exec -T nginx nginx -s reload || docker compose restart nginx
if wait_ready; then
  echo "==> Đã triển khai $NEW_TAG"
  docker image prune -f >/dev/null
  exit 0
fi

echo "!! $NEW_TAG không sẵn sàng sau 5 phút — quay về $PREV_TAG" >&2
docker compose logs --tail=200 api >&2 || true
set_tag "$PREV_TAG"
docker compose up -d --remove-orphans
# nginx resolves upstream names at start: reload so recreated containers (new IPs) are reached
docker compose exec -T nginx nginx -s reload || docker compose restart nginx
wait_ready && echo "Đã quay về $PREV_TAG" >&2 || echo "!! Bản cũ cũng không lên — xem docs/PHUONG_AN_XU_LY_SU_CO.md (phục hồi bản sao lưu pre-upgrade)" >&2
exit 1
