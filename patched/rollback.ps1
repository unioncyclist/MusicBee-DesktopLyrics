# Restores the stock Desktop Lyrics plugin backed up by install.ps1.
#
#   powershell -ExecutionPolicy Bypass -File .\rollback.ps1
#
# MusicBee must be fully closed (including the tray icon).

[CmdletBinding()]
param([switch]$Force)

$ErrorActionPreference = 'Stop'

$pluginDir = Join-Path $env:APPDATA 'MusicBee\Plugins'
$target    = Join-Path $pluginDir 'mb_DesktopLyrics.dll'
$backup    = Join-Path $pluginDir 'mb_DesktopLyrics.dll.bak-upstream'

if (-not (Test-Path $backup)) { throw "No backup found at $backup - nothing to roll back to." }

$running = Get-Process -Name MusicBee -ErrorAction SilentlyContinue
if ($running -and -not $Force) {
    throw "MusicBee is running (PID $($running.Id)). Close it completely (tray icon too), then re-run."
}

Copy-Item $backup $target -Force
$ver = [Reflection.AssemblyName]::GetAssemblyName($target).Version
Write-Host "restored : $target  (version $ver)"
Write-Host 'Start MusicBee again. Behaviour is back to the upstream build.'
