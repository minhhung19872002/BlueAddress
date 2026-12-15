#!/usr/bin/env bash
# Tạo chứng thư tự ký cho lần cài đặt đầu (thay bằng Let's Encrypt / chứng thư của tỉnh khi có tên miền).
#   ./deploy/gen-cert.sh sonha.example.gov.vn
set -euo pipefail
CN="${1:-localhost}"
DIR="$(cd "$(dirname "$0")" && pwd)/certs"
mkdir -p "$DIR"
openssl req -x509 -nodes -newkey rsa:2048 -days 825 \
  -keyout "$DIR/privkey.pem" -out "$DIR/fullchain.pem" \
  -subj "/C=VN/O=BlueAddress/CN=$CN" \
  -addext "subjectAltName=DNS:$CN,DNS:localhost,IP:127.0.0.1"
chmod 600 "$DIR/privkey.pem"
echo "Đã tạo $DIR/fullchain.pem (tự ký, 825 ngày) cho $CN"
