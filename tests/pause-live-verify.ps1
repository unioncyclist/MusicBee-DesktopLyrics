# pause-live-verify.ps1 — end-to-end checks for Desktop Lyrics 1.13.0's pause/stop auto-hide.
#
# Drives the real MusicBee through its documented command-line switches:
#   /PlayPause   /Stop
# and observes the real "Desktop Lyrics" window's IsWindowVisible flag.
#
# It runs two cycles against the installed plugin:
#   A. AutoHide=true : startup while stopped is hidden; play shows; pause hides;
#                      resume shows; stop hides; play from stopped shows; live-verify still passes.
#   B. AutoHide=false: startup, play, pause and stop all keep the lyrics visible.
#
# PREREQUISITE: MusicBee must be fully closed before running. The script snapshots
# desktopLyrics.json in memory and restores the exact bytes (including AutoHide=true)
# in its finally block, after closing MusicBee. It does not touch mp3/lrc files.
#
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File .\pause-live-verify.ps1

[CmdletBinding()]
param(
    [string]$Exe = 'C:\Program Files (x86)\MusicBee\MusicBee.exe',
    [string]$Json = (Join-Path $env:APPDATA 'MusicBee\desktopLyrics.json'),
    [ValidateRange(2000, 20000)]
    [int]$StartupWaitMs = 5000,
    [ValidateRange(500, 10000)]
    [int]$TimeoutMs = 4000
)

$ErrorActionPreference = 'Stop'

Add-Type -TypeDefinition @"
using System;
using System.Text;
using System.Runtime.InteropServices;

public static class PauseLiveProbe
{
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr p);
    delegate bool EnumProc(IntPtr h, IntPtr p);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    public static string State(uint musicBeePid)
    {
        string found = "not-found";
        EnumWindows(delegate(IntPtr h, IntPtr p)
        {
            uint pid; GetWindowThreadProcessId(h, out pid);
            if (pid != musicBeePid) return true;
            var t = new StringBuilder(256); GetWindowTextW(h, t, 256);
            if (t.ToString() != "Desktop Lyrics") return true;
            found = IsWindowVisible(h) ? "visible" : "hidden";
            return false;
        }, IntPtr.Zero);
        return found;
    }

    public static int[] GetLyricsRect(uint musicBeePid)
    {
        int[] found = null;
        EnumWindows(delegate(IntPtr h, IntPtr p)
        {
            uint pid; GetWindowThreadProcessId(h, out pid);
            if (pid != musicBeePid) return true;
            var t = new StringBuilder(256); GetWindowTextW(h, t, 256);
            if (t.ToString() != "Desktop Lyrics") return true;
            RECT r; GetWindowRect(h, out r);
            found = new[] { r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top };
            return false;
        }, IntPtr.Zero);
        return found;
    }
}
"@

if (-not (Test-Path -LiteralPath $Exe)) { throw "MusicBee.exe not found: $Exe" }
if (-not (Test-Path -LiteralPath $Json)) { throw "desktopLyrics.json not found: $Json" }
if (Get-Process -Name MusicBee -ErrorAction SilentlyContinue) {
    throw 'MusicBee is already running. Close it completely (tray icon too), then re-run this script.'
}

$checks = 0
$failures = 0
$original = [System.IO.File]::ReadAllBytes($Json)   # exact bytes, restored in finally
$script:mbPid = 0

function Check([string]$name, [bool]$ok, [string]$detail = '') {
    $script:checks++
    if (-not $ok) { $script:failures++ }
    Write-Host ("  {0}  {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if ($detail) { "  [$detail]" } else { '' }))
}

function Get-State {
    if (-not $script:mbPid) { return 'not-found' }
    return [PauseLiveProbe]::State([uint32]$script:mbPid)
}

function Set-AutoHide([bool]$value) {
    $text = [System.Text.Encoding]::UTF8.GetString([System.IO.File]::ReadAllBytes($Json))
    $literal = if ($value) { 'true' } else { 'false' }
    if ($text -notmatch '"AutoHide":(true|false)') { throw 'AutoHide key not found in desktopLyrics.json' }
    $text = [regex]::Replace($text, '"AutoHide":(true|false)', '"AutoHide":' + $literal)
    [System.IO.File]::WriteAllText($Json, $text, (New-Object System.Text.UTF8Encoding($false)))
}

function Send-MusicBee([string]$switch) {
    Start-Process -FilePath $Exe -ArgumentList $switch -Wait
}

function Wait-State([string]$expected, [string]$label, [bool]$stays = $false) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $last = $null
    while ($sw.ElapsedMilliseconds -lt $TimeoutMs) {
        $state = Get-State
        if ($state -ne $last) { $last = $state }
        if (-not $stays -and $state -eq $expected) {
            Check $label $true ("observed {0} after {1} ms" -f $state, $sw.ElapsedMilliseconds)
            return
        }
        if ($stays) { Start-Sleep -Milliseconds 25; continue }
        Start-Sleep -Milliseconds 25
    }
    if ($stays) {
        Check $label ($last -eq $expected) ("stayed {0} for {1} ms" -f $last, $sw.ElapsedMilliseconds)
    } else {
        Check $label $false ("wanted $expected, last=$last after $($sw.ElapsedMilliseconds) ms")
    }
}

function Start-MusicBee([string]$label) {
    $p = Start-Process -FilePath $Exe -PassThru
    $deadline = [System.Diagnostics.Stopwatch]::StartNew()
    while ($deadline.ElapsedMilliseconds -lt $StartupWaitMs) {
        Start-Sleep -Milliseconds 100
        $proc = Get-Process -Name MusicBee -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($proc) { $script:mbPid = [int]$proc.Id }
    }
    if (-not $script:mbPid) { throw 'MusicBee process did not start' }
    Start-Sleep -Milliseconds 250
    Write-Host ("  {0}: state={1} pid={2}" -f $label, (Get-State), $script:mbPid)
}

function Close-MusicBee {
    $proc = Get-Process -Name MusicBee -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($proc) {
        if (-not $proc.CloseMainWindow()) { throw 'Could not send WM_CLOSE to MusicBee' }
        if (-not $proc.WaitForExit(8000)) {
            Write-Warning 'MusicBee did not exit in 8 s; terminating the test instance.'
            Stop-Process -Id $proc.Id -Force
            Start-Sleep -Milliseconds 500
        }
    }
    $script:mbPid = 0
}

function Capture-Strip([string]$name) {
    Add-Type -AssemblyName System.Windows.Forms, System.Drawing
    $rect = [PauseLiveProbe]::GetLyricsRect([uint32]$script:mbPid)
    if (-not $rect -or $rect[2] -le 0 -or $rect[3] -le 0) { Write-Warning "no lyrics window to capture for $name"; return }
    $bmp = New-Object System.Drawing.Bitmap $rect[2], $rect[3]
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($rect[0], $rect[1], 0, 0, $bmp.Size)
    $path = Join-Path $PSScriptRoot $name
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
    Write-Host "  screenshot: $path"
}

try {
    Write-Host '=== Cycle A: AutoHide=true ==='
    Set-AutoHide $true
    Start-MusicBee 'startup with AutoHide=true (stopped)'
    Wait-State 'hidden' 'startup while stopped is hidden'

    Send-MusicBee '/PlayPause'; Wait-State 'visible' 'play (from stopped) -> visible'
    Send-MusicBee '/PlayPause'; Wait-State 'hidden'  'pause -> hidden'
    Capture-Strip 'pause-live-1.13.0-paused.png'

    Send-MusicBee '/PlayPause'; Wait-State 'visible' 'resume -> visible'
    Start-Sleep -Milliseconds 600
    Capture-Strip 'pause-live-1.13.0-resumed.png'

    Send-MusicBee '/Stop'; Wait-State 'hidden' 'stop -> hidden'
    Send-MusicBee '/PlayPause'; Wait-State 'visible' 'play again from stopped -> visible'
    Start-Sleep -Milliseconds 600
    Capture-Strip 'pause-live-1.13.0-playing.png'

    Write-Host '  regression: existing topmost keep test'
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'live-verify.ps1')
    Check 'existing topmost keep regression still passes' ($LASTEXITCODE -eq 0) ("live-verify exit=$LASTEXITCODE")

    Send-MusicBee '/PlayPause'; Wait-State 'hidden' 'pause again -> hidden'
    Send-MusicBee '/Stop'; Wait-State 'hidden' 'resume+stop path ends hidden'
    Close-MusicBee

    Write-Host '=== Cycle B: AutoHide=false ==='
    Set-AutoHide $false
    Start-MusicBee 'startup with AutoHide=false'
    Wait-State 'visible' 'switch off: startup while stopped stays visible'
    Send-MusicBee '/PlayPause'; Wait-State 'visible' 'switch off: play stays visible' $true
    Send-MusicBee '/PlayPause'; Wait-State 'visible' 'switch off: pause stays visible' $true
    Capture-Strip 'autohide-off-paused.png'
    Send-MusicBee '/Stop'; Wait-State 'visible' 'switch off: stop stays visible' $true
    Capture-Strip 'autohide-off-stopped.png'
    Close-MusicBee
}
finally {
    if (Get-Process -Name MusicBee -ErrorAction SilentlyContinue) {
        try { Close-MusicBee } catch { Write-Warning $_ }
    }
    [System.IO.File]::WriteAllBytes($Json, $original)
    $now = [System.IO.File]::ReadAllBytes($Json)
    $restored = $original.Length -eq $now.Length
    if ($restored) { for ($i = 0; $i -lt $original.Length; $i++) { if ($original[$i] -ne $now[$i]) { $restored = $false; break } } }
    Write-Host ("original desktopLyrics.json restored exactly: {0}" -f $restored)
}

Write-Host ("RESULT : {0} ({1}/{2} checks)" -f $(if ($failures -eq 0) { 'PASS' } else { 'FAIL' }), ($checks - $failures), $checks)
exit $(if ($failures -eq 0) { 0 } else { 1 })
