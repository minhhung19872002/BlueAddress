#!/usr/bin/env bash
# DD-10 Đóng gói app hiện trường theo đơn vị triển khai: ./tools/build_flavor.sh <MaXa> [--skip-apk] [--skip-web]
# Cấu hình: mobile/flavors/<MaXa>.json. Cần jq; ImageMagick (convert) để sinh biểu tượng từ logo (tùy chọn).
set -euo pipefail
MAXA="${1:?Thiếu mã đơn vị, ví dụ TANAN}"; shift || true
SKIP_APK=0; SKIP_WEB=0; WEB_API_URL="${WEB_API_URL:-}"
for a in "$@"; do case "$a" in --skip-apk) SKIP_APK=1;; --skip-web) SKIP_WEB=1;; esac; done
ROOT="$(cd "$(dirname "$0")/.." && pwd)"; cd "$ROOT"
CFG="flavors/$MAXA.json"; [ -f "$CFG" ] || { echo "Không có $CFG" >&2; exit 1; }
j() { jq -r "$1 // empty" "$CFG"; }
FLAVOR=$(j .flavor); APP_NAME=$(j .appName); UNIT=$(j .unitName); API=$(j .apiUrl); LOGO=$(j .logo); THEME=$(j .themeColor)
OUT="dist/$MAXA"; mkdir -p "$OUT"
DEFINES=(--dart-define="UNIT_NAME=$UNIT" --dart-define="APP_NAME=$APP_NAME")
resize() { command -v convert >/dev/null && [ -n "$LOGO" ] && [ -f "$LOGO" ] && { mkdir -p "$(dirname "$2")"; convert "$LOGO" -resize "$1x$1" "$2"; } || true; }

if [ "$SKIP_APK" = 0 ]; then
  for p in mdpi:48 hdpi:72 xhdpi:96 xxhdpi:144 xxxhdpi:192; do resize "${p#*:}" "android/app/src/$FLAVOR/res/mipmap-${p%%:*}/ic_launcher.png"; done
  flutter build apk --release --flavor "$FLAVOR" --dart-define="API_URL=$API" "${DEFINES[@]}"
  cp "build/app/outputs/flutter-apk/app-$FLAVOR-release.apk" "$OUT/blueaddress-$(echo "$MAXA" | tr '[:upper:]' '[:lower:]').apk"
fi
if [ "$SKIP_WEB" = 0 ]; then
  flutter build web --release --base-href /app/ --no-web-resources-cdn --dart-define="API_URL=$WEB_API_URL" "${DEFINES[@]}"
  tmp=$(mktemp); jq --arg n "$APP_NAME" --arg t "$THEME" --arg d "Ứng dụng hiện trường – $UNIT" '.name=$n | .short_name=$n | .theme_color=$t | .description=$d' build/web/manifest.json > "$tmp" && mv "$tmp" build/web/manifest.json
  sed -i "s#<title>BlueAddress Hiện trường</title>#<title>$APP_NAME</title>#" build/web/index.html
  for s in 192 512; do resize $s "build/web/icons/Icon-$s.png"; resize $s "build/web/icons/Icon-maskable-$s.png"; done
  rm -rf "$OUT/web" && cp -r build/web "$OUT/web"
fi
echo "Xong: $OUT"
