param(
    [string]$GameDir = '',
    [int]$MaxWaitSeconds = 150,
    [int]$AfterRetrySeconds = 20
)

# Waits for the startup error popup (detected via the plugin log line for
# app_error_failed_load), clicks its primary red button, captures screenshots
# before/after, and closes the process it started. ASCII-only for PS 5.1.

$ErrorActionPreference = 'Stop'
$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))

function Find-GameDir {
    $publisher = Get-ChildItem -LiteralPath $env:USERPROFILE -Directory -Filter 'The Pok*mon Company International' -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $publisher) { return $null }
    $game = Get-ChildItem -LiteralPath $publisher.FullName -Directory -Filter 'Pok*mon Trading Card Game Live' -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($game) { return $game.FullName }
    return $null
}

if ([string]::IsNullOrWhiteSpace($GameDir)) { $GameDir = Find-GameDir }
$GameDir = (Resolve-Path -LiteralPath $GameDir).Path
$existing = Get-Process -Name 'Pokemon TCG Live' -ErrorAction SilentlyContinue
if ($existing) { throw "Game already running (PID $($existing[0].Id))." }

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class RetryWin32 {
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
}
"@

function Save-State {
    param([System.Diagnostics.Process]$Proc, [string]$Path)
    $Proc.Refresh()
    if ($Proc.HasExited) { return }
    $h = $Proc.MainWindowHandle
    [RetryWin32]::ShowWindow($h, 9) | Out-Null
    [RetryWin32]::SetForegroundWindow($h) | Out-Null
    Start-Sleep -Milliseconds 700
    $rect = New-Object RetryWin32+RECT
    [RetryWin32]::GetWindowRect($h, [ref]$rect) | Out-Null
    $w = $rect.Right - $rect.Left; $ht = $rect.Bottom - $rect.Top
    $bmp = New-Object System.Drawing.Bitmap $w, $ht
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($rect.Left, $rect.Top, 0, 0, (New-Object System.Drawing.Size $w, $ht))
    $bmp.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
    return @($rect.Left, $rect.Top, $w, $ht)
}

foreach ($v in @('HTTP_PROXY','HTTPS_PROXY','ALL_PROXY','http_proxy','https_proxy','all_proxy','NO_PROXY','no_proxy')) {
    Remove-Item -Path ("Env:" + $v) -ErrorAction SilentlyContinue
}

$logPath = Join-Path $GameDir 'BepInEx\LogOutput.log'
if (Test-Path -LiteralPath $logPath) { Remove-Item -LiteralPath $logPath -Force -ErrorAction SilentlyContinue }

$exe = Join-Path $GameDir 'Pokemon TCG Live.exe'
$proc = Start-Process -FilePath $exe -WorkingDirectory $GameDir -PassThru
Write-Host ("Started PID {0}" -f $proc.Id)

$deadline = (Get-Date).AddSeconds($MaxWaitSeconds)
$errorSeen = $false
while ((Get-Date) -lt $deadline) {
    Start-Sleep -Seconds 2
    $proc.Refresh()
    if ($proc.HasExited) { break }
    if (Test-Path -LiteralPath $logPath) {
        $c = Get-Content -LiteralPath $logPath -Raw -Encoding UTF8 -ErrorAction SilentlyContinue
        if ($c -match 'startup text: locID=.app_error_') { $errorSeen = $true; break }
    }
}

if (-not $errorSeen) {
    Write-Host "Error popup was not observed within the wait window."
    $proc.Refresh()
    if (-not $proc.HasExited) {
        $proc.CloseMainWindow() | Out-Null
        if (-not $proc.WaitForExit(8000)) { Stop-Process -Id $proc.Id -Force }
    }
    exit 0
}

Start-Sleep -Seconds 2
$shot1 = Join-Path $root 'reports\screenshots\retry_before.png'
$shot2 = Join-Path $root 'reports\screenshots\retry_after.png'
$r = Save-State -Proc $proc -Path $shot1
Write-Host ("Error popup screenshot {0}x{1} at {2},{3}" -f $r[2], $r[3], $r[0], $r[1])

# Primary red popup button: horizontally centred, ~72% down the popup/window (detected from screenshot layout).
$clickX = [int]($r[0] + $r[2] * 0.50)
$clickY = [int]($r[1] + $r[3] * 0.73)
[RetryWin32]::SetCursorPos($clickX, $clickY) | Out-Null
Start-Sleep -Milliseconds 150
[RetryWin32]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 80
[RetryWin32]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero)
Write-Host ("Clicked ({0},{1})" -f $clickX, $clickY)

Start-Sleep -Seconds $AfterRetrySeconds
Save-State -Proc $proc -Path $shot2 | Out-Null
Write-Host "After retry screenshot saved."

$proc.Refresh()
if (-not $proc.HasExited) {
    $proc.CloseMainWindow() | Out-Null
    if (-not $proc.WaitForExit(8000)) { Stop-Process -Id $proc.Id -Force }
    Write-Host ("Closed test process PID {0}" -f $proc.Id)
}
