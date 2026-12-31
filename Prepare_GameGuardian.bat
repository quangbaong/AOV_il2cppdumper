@echo off
chcp 65001 >nul
powershell -NoProfile -ExecutionPolicy Bypass -Command "$outDir = '%~dp0'.TrimEnd('\'); $s = Get-Content -LiteralPath '%~f0' -Encoding UTF8 | Select-Object -Skip 5; Invoke-Expression ($s -join \"`n\")"
pause
exit /b
$ErrorActionPreference = "Stop"
$pkgCandidates = @("com.garena.game.kgid", "com.garena.game.kgvn")
$adbCandidates = @(
    (Get-Process adb -ErrorAction SilentlyContinue | Select-Object -First 1).Path,
    (Get-Process dnplayer -ErrorAction SilentlyContinue | ForEach-Object { Join-Path (Split-Path $_.Path) "adb.exe" } | Select-Object -First 1),
    "P:\LDPlayer\LDPlayer14\adb.exe",
    "$env:LOCALAPPDATA\Android\Sdk\platform-tools\adb.exe"
) | Where-Object { $_ -and (Test-Path $_) }
$adb = if ($adbCandidates) { $adbCandidates[0] } else { "adb" }

Write-Host "[*] Ket noi ADB ($adb)..." -ForegroundColor Cyan
$devLines = & $adb devices | Select-String "\s+device$" | ForEach-Object { ($_.Line -split "\s+")[0] }
$dev = ($devLines | Where-Object { $_ -like "emulator-*" } | Select-Object -First 1)
if (-not $dev) { $dev = $devLines | Select-Object -First 1 }
if (-not $dev) {
    Write-Host "[!] Khong tim thay thiet bi/gia lap ADB nao dang chay!" -ForegroundColor Red
    exit 1
}
Write-Host "[*] Su dung thiet bi: $dev" -ForegroundColor Cyan
& $adb -s $dev root | Out-Null
& $adb -s $dev wait-for-device

# Chon goi dang chay; neu khong co thi chon goi da cai dat (uu tien kgid)
$installedPkgs = @()
foreach ($p in $pkgCandidates) {
    $pmPath = (& $adb -s $dev shell "pm path $p" 2>$null | Out-String).Trim()
    if ($pmPath) { $installedPkgs += $p }
}
$runningPkg = $null
foreach ($p in $installedPkgs) {
    $pidNow = (& $adb -s $dev shell "pidof $p" 2>$null | Out-String).Trim()
    if ($pidNow) { $runningPkg = $p; break }
}
$pkg = if ($runningPkg) { $runningPkg } elseif ($installedPkgs.Count -gt 0) { $installedPkgs[0] } else { "com.garena.game.kgid" }
Write-Host "[*] Goi game: $pkg" -ForegroundColor Cyan

$remoteLib = (& $adb -s $dev shell "find /data/data/$pkg/files/Resources -name libil2cpp.so 2>/dev/null" | Select-Object -First 1)
if ($remoteLib) { $remoteLib = $remoteLib.Trim() }
if (-not $remoteLib) {
    Write-Host "[!] Khong tim thay libil2cpp.so cua $pkg! Hay mo game it nhat 1 lan." -ForegroundColor Red
    exit 1
}
$resRoot = $remoteLib -replace "/arm[^/]+/libil2cpp\.so$", ""
$remoteMeta = "$resRoot/Managed/Metadata/global-metadata.dat"
$scriptPath = Join-Path $outDir "Dump_GameGuardian.sh"
if (-not (Test-Path -LiteralPath $scriptPath)) {
    Write-Host "[!] Khong tim thay Dump_GameGuardian.sh cung thu muc." -ForegroundColor Red
    exit 1
}

$localLib = Join-Path $outDir "libil2cpp_static.so"
$localMeta = Join-Path $outDir "global-metadata_static.dat"

Write-Host "[*] Dang keo file tinh libil2cpp.so + metadata tu game..." -ForegroundColor Cyan
& $adb -s $dev pull $remoteLib $localLib | Out-Null
& $adb -s $dev pull $remoteMeta $localMeta | Out-Null

Write-Host "[*] Dang day len /sdcard/Download..." -ForegroundColor Cyan
& $adb -s $dev push $localLib /sdcard/Download/libil2cpp_static.so | Out-Null
& $adb -s $dev push $localMeta /sdcard/Download/global-metadata_static.dat | Out-Null
& $adb -s $dev push $scriptPath /sdcard/Download/Dump_GameGuardian.sh | Out-Null

Write-Host "[OK] Da chuan bi cho GameGuardian:" -ForegroundColor Green
Write-Host "     /sdcard/Download/libil2cpp_static.so"
Write-Host "     /sdcard/Download/global-metadata_static.dat"
Write-Host "     /sdcard/Download/Dump_GameGuardian.sh"
Write-Host "     Mo GameGuardian -> chon process $pkg -> chon Dump_GameGuardian.sh de chay." -ForegroundColor Gray
