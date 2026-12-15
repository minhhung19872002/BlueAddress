<#
.SYNOPSIS  §17.5 Phục hồi trên máy chủ Windows: ./tools/backup/restore.ps1 backups\20261215-010000_Daily   (XÓA dữ liệu hiện tại)
#>
param([Parameter(Mandatory = $true)][string]$Source)
$ErrorActionPreference = 'Stop'
Set-Location (Resolve-Path "$PSScriptRoot/../..")
$dump = Join-Path $Source 'db.dump'
if (-not (Test-Path $dump)) { throw "Không có $dump" }
$manifest = Join-Path $Source 'manifest.json'
if (Test-Path $manifest) {
  $m = Get-Content $manifest -Raw | ConvertFrom-Json
  $want = if ($m.dbSha256) { $m.dbSha256 } else { $m.sha256 }
  if ($want -and $want -ne (Get-FileHash $dump -Algorithm SHA256).Hash.ToLower()) { throw 'Mã băm db.dump không khớp manifest' }
}
$name = Split-Path $Source -Leaf
if ((Read-Host "Gõ chính xác tên bản sao lưu ($name) để xác nhận") -ne $name) { Write-Host 'Hủy.'; exit 1 }

& "$PSScriptRoot/backup.ps1" -Label 'pre-restore'
docker compose stop api
$pg = (docker compose ps -q postgis).Trim()
docker cp $dump "${pg}:/tmp/ba.dump"
docker exec $pg sh -c "pg_restore -l /tmp/ba.dump | grep -Ev '^[0-9]+; [0-9]+ [0-9]+ (EXTENSION|COMMENT - EXTENSION|SCHEMA|COMMENT - SCHEMA) ' > /tmp/ba.list && pg_restore -U blueaddress -d blueaddress --clean --if-exists --no-owner --single-transaction -L /tmp/ba.list /tmp/ba.dump; rc=`$?; rm -f /tmp/ba.dump /tmp/ba.list; exit `$rc"
if ($LASTEXITCODE -ne 0) { docker compose start api; throw 'pg_restore lỗi (giao dịch đã hoàn tác, dữ liệu cũ còn nguyên)' }
$files = Join-Path $Source 'files.tar.gz'
if (Test-Path $files) {
  $mn = (docker compose ps -q minio).Trim()
  docker cp $files "${mn}:/tmp/ba-files.tar.gz"
  docker exec $mn sh -c 'rm -rf /data/blueaddress && tar -C /data -xzf /tmp/ba-files.tar.gz && rm -f /tmp/ba-files.tar.gz'
}
docker compose start api
Write-Host "Đã phục hồi từ $Source"
