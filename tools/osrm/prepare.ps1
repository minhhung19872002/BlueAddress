# Chuẩn bị dữ liệu OSRM trên Windows: ./tools/osrm/prepare.ps1  (xem prepare.sh)
$ErrorActionPreference = 'Stop'
Set-Location (Resolve-Path "$PSScriptRoot/../..")
$data = if ($env:OSRM_DATA) { $env:OSRM_DATA } else { './osrm-data' }; $name = if ($env:OSRM_FILE) { $env:OSRM_FILE } else { 'vietnam-latest' }
$img = 'ghcr.io/project-osrm/osrm-backend:v5.27.1'
New-Item -ItemType Directory -Force $data | Out-Null
$abs = (Resolve-Path $data).Path
if (-not (Test-Path "$data/$name.osm.pbf")) { Invoke-WebRequest "https://download.geofabrik.de/asia/$name.osm.pbf" -OutFile "$data/$name.osm.pbf" }
docker run --rm -v "${abs}:/data" $img osrm-extract -p /opt/car.lua "/data/$name.osm.pbf"
docker run --rm -v "${abs}:/data" $img osrm-partition "/data/$name.osrm"
docker run --rm -v "${abs}:/data" $img osrm-customize "/data/$name.osrm"
Write-Host 'Xong. Khởi động: docker compose --profile osrm up -d osrm'
