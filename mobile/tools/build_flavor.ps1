<#
.SYNOPSIS
  DD-10 Đóng gói app hiện trường theo đơn vị triển khai (Flutter flavors).
.EXAMPLE
  ./tools/build_flavor.ps1 TANAN              # APK + bản web PWA (/app/)
  ./tools/build_flavor.ps1 TANAN -SkipApk     # chỉ bản web
.NOTES
  Cấu hình đơn vị: mobile/flavors/<MaXa>.json (applicationId, appName, unitName, apiUrl, logo).
  Kết quả: mobile/dist/<MaXa>/  (blueaddress-<maxa>.apk, web/).
  APK cần Android SDK đã chấp nhận license: flutter doctor --android-licenses
#>
param(
  [Parameter(Mandatory = $true)][string]$MaXa,
  [switch]$SkipApk,
  [switch]$SkipWeb,
  # Bản web chạy cùng origin với API (nginx /app/) nên để trống; chỉ đặt khi web ở origin khác.
  [string]$WebApiUrl = ''
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$cfgPath = Join-Path $root "flavors/$MaXa.json"
if (-not (Test-Path $cfgPath)) { throw "Không có cấu hình $cfgPath" }
$cfg = Get-Content $cfgPath -Raw -Encoding UTF8 | ConvertFrom-Json
$flavor = $cfg.flavor
$out = Join-Path $root "dist/$MaXa"
New-Item -ItemType Directory -Force $out | Out-Null

function Resize-Png([string]$src, [string]$dst, [int]$size) {
  Add-Type -AssemblyName System.Drawing
  New-Item -ItemType Directory -Force (Split-Path $dst) | Out-Null
  $img = [System.Drawing.Image]::FromFile($src)
  try {
    $bmp = New-Object System.Drawing.Bitmap $size, $size
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.DrawImage($img, 0, 0, $size, $size)
    $bmp.Save($dst, [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
  } finally { $img.Dispose() }
}

$logo = if ($cfg.logo) { Join-Path $root $cfg.logo } else { $null }
if ($logo -and -not (Test-Path $logo)) { Write-Warning "Không thấy logo $logo — dùng biểu tượng mặc định"; $logo = $null }

$defines = @("--dart-define=UNIT_NAME=$($cfg.unitName)", "--dart-define=APP_NAME=$($cfg.appName)")

if (-not $SkipApk) {
  if ($logo) {
    $sizes = @{ 'mipmap-mdpi' = 48; 'mipmap-hdpi' = 72; 'mipmap-xhdpi' = 96; 'mipmap-xxhdpi' = 144; 'mipmap-xxxhdpi' = 192 }
    foreach ($k in $sizes.Keys) { Resize-Png $logo (Join-Path $root "android/app/src/$flavor/res/$k/ic_launcher.png") $sizes[$k] }
  }
  Write-Host "==> APK $flavor ($($cfg.applicationId)) → $($cfg.apiUrl)"
  flutter build apk --release --flavor $flavor "--dart-define=API_URL=$($cfg.apiUrl)" @defines
  if ($LASTEXITCODE -ne 0) { throw 'flutter build apk lỗi' }
  Copy-Item "build/app/outputs/flutter-apk/app-$flavor-release.apk" (Join-Path $out "blueaddress-$($MaXa.ToLower()).apk") -Force
}

if (-not $SkipWeb) {
  Write-Host "==> Web PWA (/app/)"
  flutter build web --release --base-href /app/ --no-web-resources-cdn "--dart-define=API_URL=$WebApiUrl" @defines
  if ($LASTEXITCODE -ne 0) { throw 'flutter build web lỗi' }
  $manifestPath = 'build/web/manifest.json'
  $m = Get-Content $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
  $m.name = $cfg.appName; $m.short_name = $cfg.appName; $m.theme_color = $cfg.themeColor; $m.description = "Ứng dụng hiện trường – $($cfg.unitName)"
  $m | ConvertTo-Json -Depth 5 | Set-Content $manifestPath -Encoding UTF8
  (Get-Content 'build/web/index.html' -Raw -Encoding UTF8).Replace('<title>BlueAddress Hiện trường</title>', "<title>$($cfg.appName)</title>") | Set-Content 'build/web/index.html' -Encoding UTF8
  if ($logo) {
    foreach ($s in 192, 512) {
      Resize-Png $logo "build/web/icons/Icon-$s.png" $s
      Resize-Png $logo "build/web/icons/Icon-maskable-$s.png" $s
    }
    Resize-Png $logo 'build/web/favicon.png' 32
  }
  $webOut = Join-Path $out 'web'
  if (Test-Path $webOut) { Remove-Item -Recurse -Force $webOut }
  Copy-Item -Recurse 'build/web' $webOut
}
Write-Host "Xong: $out"
