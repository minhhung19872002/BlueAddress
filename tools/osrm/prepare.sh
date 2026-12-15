#!/usr/bin/env bash
# Chuẩn bị dữ liệu chỉ đường OSRM (BD: /map/route) — chạy 1 lần, ~10 phút, cần ~4 GB RAM cho Việt Nam.
#   ./tools/osrm/prepare.sh            → osrm-data/vietnam-latest.osrm*
# Rồi: docker compose --profile osrm up -d   (API: Routing:OsrmUrl=http://osrm:5000/)
set -euo pipefail
cd "$(dirname "$0")/../.."
DATA="${OSRM_DATA:-./osrm-data}"; NAME="${OSRM_FILE:-vietnam-latest}"
IMG=ghcr.io/project-osrm/osrm-backend:v5.27.1
mkdir -p "$DATA"
[ -f "$DATA/$NAME.osm.pbf" ] || curl -fL -o "$DATA/$NAME.osm.pbf" "https://download.geofabrik.de/asia/$NAME.osm.pbf"
docker run --rm -v "$(realpath "$DATA"):/data" $IMG osrm-extract -p /opt/car.lua "/data/$NAME.osm.pbf"
docker run --rm -v "$(realpath "$DATA"):/data" $IMG osrm-partition "/data/$NAME.osrm"
docker run --rm -v "$(realpath "$DATA"):/data" $IMG osrm-customize "/data/$NAME.osrm"
echo "Xong. Khởi động: docker compose --profile osrm up -d osrm"
