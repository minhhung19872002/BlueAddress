<#
.SYNOPSIS  §17.5 Sao lưu thủ công trên máy chủ Windows (Docker Desktop): ./tools/backup/backup.ps1 [-Label manual]
#>
param([string]$Label = 'manual')
$ErrorActionPreference = 'Stop'
Set-Location (Resolve-Path "$PSScriptRoot/../..")
$envMap = @{}; Get-Content .env | Where-Object { $_ -match '^\s*[^#].*=' } | ForEach-Object { $k, $v = $_ -split '=', 2; $envMap[$k.Trim()] = $v.Trim() }
$root = if ($envMap.BACKUP_DIR) { $envMap.BACKUP_DIR } else { './backups' }
$dir = Join-Path $root ("{0}_{1}" -f (Get-Date -Format 'yyyyMMdd-HHmmss'), $Label)
New-Item -ItemType Directory -Force $dir | Out-Null
# Binary-safe: let the container write the file, then docker cp it out (PowerShell pipes would re-encode bytes).
$pg = (docker compose ps -q postgis).Trim()
docker exec $pg sh -c 'pg_dump -U blueaddress -d blueaddress -Fc --no-owner --exclude-schema=hangfire -f /tmp/ba.dump'
docker cp "${pg}:/tmp/ba.dump" (Join-Path $dir 'db.dump'); docker exec $pg rm -f /tmp/ba.dump
$mn = (docker compose ps -q minio).Trim()
docker exec $mn sh -c 'tar -C /data -czf /tmp/ba-files.tar.gz blueaddress 2>/dev/null || true'
docker cp "${mn}:/tmp/ba-files.tar.gz" (Join-Path $dir 'files.tar.gz'); docker exec $mn rm -f /tmp/ba-files.tar.gz
$db = Get-Item (Join-Path $dir 'db.dump')
@{ createdAt = (Get-Date).ToUniversalTime().ToString('o'); kind = $Label; imageTag = $envMap.IMAGE_TAG
   dbSha256 = (Get-FileHash $db -Algorithm SHA256).Hash.ToLower(); dbBytes = $db.Length; source = 'tools/backup/backup.ps1' } |
  ConvertTo-Json | Set-Content (Join-Path $dir 'manifest.json') -Encoding UTF8
Write-Host "Xong: $dir"
