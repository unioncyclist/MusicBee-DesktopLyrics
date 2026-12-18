# Installs the patched Desktop Lyrics plugin (1.13.0) into MusicBee.
#
#   powershell -ExecutionPolicy Bypass -File .\install.ps1
#
# MusicBee must be fully closed (including the tray icon). Use -Force to skip
# that check if you know what you are doing.

[CmdletBinding()]
param([switch]$Force)

$ErrorActionPreference = 'Stop'

$pluginDir = Join-Path $env:APPDATA 'MusicBee\Plugins'
$target    = Join-Path $pluginDir 'mb_DesktopLyrics.dll'
$source    = Join-Path $PSScriptRoot 'mb_DesktopLyrics-1.13.0.dll'
$backup    = Join-Path $pluginDir 'mb_DesktopLyrics.dll.bak-upstream'

if (-not (Test-Path $source)) { throw "Missing artifact: $source" }
if (-not (Test-Path $target)) { throw "MusicBee plugin not found at $target (is MusicBee installed?)" }

$running = Get-Process -Name MusicBee -ErrorAction SilentlyContinue
if ($running -and -not $Force) {
    throw "MusicBee is running (PID $($running.Id)). Close it completely (tray icon too), then re-run."
}

# Back up the original plugin exactly once, so rollback always returns to stock.
if (-not (Test-Path $backup)) {
    Copy-Item $target $backup
    Write-Host "backup  : $backup  (original version $([Reflection.AssemblyName]::GetAssemblyName($backup).Version))"
} else {
    Write-Host "backup  : already exists -> $backup"
}

Copy-Item $source $target -Force
$ver = [Reflection.AssemblyName]::GetAssemblyName($target).Version
Write-Host "installed: $target  (version $ver)"

if ($ver -ne [Version]'1.13.0.0') {
    throw "Unexpected installed version '$ver' - expected 1.13.0.0. Run rollback.ps1."
}

Write-Host ''
Write-Host 'Start MusicBee, then check: Preferences > Plugins should list "Desktop Lyrics" 1.13.'
Write-Host 'Rollback at any time with:  powershell -ExecutionPolicy Bypass -File .\rollback.ps1'
