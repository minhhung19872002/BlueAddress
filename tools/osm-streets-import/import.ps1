<#
.SYNOPSIS
  DM-03: fetch named streets from OpenStreetMap (Overpass) for a bounding box and import them into BlueAddress.
.EXAMPLE
  ./import.ps1 -Bbox "10.5283,106.4025,10.5427,106.4245" -Api http://localhost:5080 -User admin -DryRun
.EXAMPLE
  ./import.ps1 -File streets.geojson -Api http://localhost:5080 -User admin
#>
param(
  [string]$Bbox,
  [string]$File,
  [string]$Api = "http://localhost:5080",
  [string]$User = "admin",
  [switch]$DryRun,
  [switch]$Overwrite,
  [string]$OverpassUrl = $(if ($env:OVERPASS_URL) { $env:OVERPASS_URL } else { "https://overpass-api.de/api/interpreter" })
)
$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$work = Join-Path ([IO.Path]::GetTempPath()) ("ba-osm-" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory $work | Out-Null
try {
  if (-not $File) {
    if (-not $Bbox) { throw "-Bbox or -File is required" }
    $q = (Get-Content "$here/overpass.ql" -Raw).Replace("{{BBOX}}", $Bbox)
    Write-Host "Querying $OverpassUrl ..."
    Invoke-WebRequest -Method Post -Uri $OverpassUrl -Body @{ data = $q } -OutFile "$work/overpass.json"
    python "$here/osm2geojson.py" "$work/overpass.json" "$work/streets.geojson"
    $File = "$work/streets.geojson"
  }
  $pw = if ($env:BA_PASSWORD) { $env:BA_PASSWORD } else { [Net.NetworkCredential]::new("", (Read-Host "Password for $User" -AsSecureString)).Password }
  $login = Invoke-RestMethod -Method Post -Uri "$Api/api/v1/auth/login?client=mobile" -ContentType "application/json" -Body (@{ username = $User; password = $pw } | ConvertTo-Json)
  $form = @{ file = Get-Item $File }
  $res = Invoke-RestMethod -Method Post -Uri "$Api/api/v1/streets/import-geojson?dryRun=$($DryRun.IsPresent.ToString().ToLower())&overwriteGeometry=$($Overwrite.IsPresent.ToString().ToLower())" `
    -Headers @{ Authorization = "Bearer $($login.accessToken)" } -Form $form
  $res | ConvertTo-Json -Depth 5
}
finally { Remove-Item -Recurse -Force $work }
