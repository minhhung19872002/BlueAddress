#!/usr/bin/env bash
# DM-03: fetch named streets from OpenStreetMap (Overpass) for a bounding box and import them into BlueAddress.
#
#   ./import.sh --bbox 10.5283,106.4025,10.5427,106.4245 --api http://localhost:5080 --user admin [--dry-run] [--overwrite]
#   ./import.sh --file streets.geojson --api http://localhost:5080 --user admin     # import an existing GeoJSON
#
# Env: BA_PASSWORD (asked if missing), OVERPASS_URL (default https://overpass-api.de/api/interpreter).
set -euo pipefail
API=http://localhost:5080; USER_NAME=admin; BBOX=""; FILE=""; DRY=false; OVERWRITE=false
while [[ $# -gt 0 ]]; do
  case "$1" in
    --bbox) BBOX="$2"; shift 2 ;;
    --file) FILE="$2"; shift 2 ;;
    --api) API="$2"; shift 2 ;;
    --user) USER_NAME="$2"; shift 2 ;;
    --dry-run) DRY=true; shift ;;
    --overwrite) OVERWRITE=true; shift ;;
    *) echo "Unknown argument $1"; exit 2 ;;
  esac
done
HERE="$(cd "$(dirname "$0")" && pwd)"
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT
if [[ -z "$FILE" ]]; then
  [[ -n "$BBOX" ]] || { echo "--bbox or --file is required"; exit 2; }
  OVERPASS_URL="${OVERPASS_URL:-https://overpass-api.de/api/interpreter}"
  sed "s/{{BBOX}}/$BBOX/" "$HERE/overpass.ql" > "$WORK/q.ql"
  echo "Querying $OVERPASS_URL ..."
  curl -sS --fail -X POST "$OVERPASS_URL" --data-urlencode "data@$WORK/q.ql" -o "$WORK/overpass.json"
  python3 "$HERE/osm2geojson.py" "$WORK/overpass.json" "$WORK/streets.geojson"
  FILE="$WORK/streets.geojson"
fi
if [[ -z "${BA_PASSWORD:-}" ]]; then read -rsp "Password for $USER_NAME: " BA_PASSWORD; echo; fi
TOKEN=$(curl -sS --fail -X POST "$API/api/v1/auth/login?client=mobile" -H 'Content-Type: application/json' \
  -d "$(printf '{"username":"%s","password":"%s"}' "$USER_NAME" "$BA_PASSWORD")" | python3 -c 'import sys,json;print(json.load(sys.stdin)["accessToken"])')
curl -sS --fail -X POST "$API/api/v1/streets/import-geojson?dryRun=$DRY&overwriteGeometry=$OVERWRITE" \
  -H "Authorization: Bearer $TOKEN" -F "file=@$FILE;type=application/geo+json" | python3 -m json.tool --no-ensure-ascii
