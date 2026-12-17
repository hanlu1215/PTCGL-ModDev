param(
    [string]$GameDir = '',
    [int]$WaitSeconds = 80,
    [int]$PostStartupSeconds = 70,
    [string]$ScreenshotPath = '',
    [switch]$KeepRunning
)

# Launches Pokemon TCG Live once with BepInEx, waits for the plugin startup log line,
# captures screenshots of the game window at intervals, then closes the process it
# started. ASCII-only for PS 5.1.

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
if ([string]::IsNullOrWhiteSpace($GameDir) -or -not (Test-Path -LiteralPath $GameDir)) { throw "Game directory not found." }
$GameDir = (Resolve-Path -LiteralPath $GameDir).Path
if ([string]::IsNullOrWhiteSpace($ScreenshotPath)) { $ScreenshotPath = Join-Path $root 'reports\screenshots\launch.png' }

$existing = Get-Process -Name 'Pokemon TCG Live' -ErrorAction SilentlyContinue
if ($existing) { throw "Pokemon TCG Live is already running (PID $($existing[0].Id)); refusing to start a second instance." }

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class Win32Rect {
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
}
"@

function Save-WindowShot {
    param([System.Diagnostics.Process]$Proc, [string]$Path)
    try {
        $bounds = $null
        $rect = New-Object Win32Rect+RECT
        if ($Proc.MainWindowHandle -ne [IntPtr]::Zero) {
            [Win32Rect]::ShowWindow($Proc.MainWindowHandle, 9) | Out-Null
            [Win32Rect]::SetForegroundWindow($Proc.MainWindowHandle) | Out-Null
            Start-Sleep -Milliseconds 600
        }
        if ($Proc.MainWindowHandle -ne [IntPtr]::Zero -and [Win32Rect]::GetWindowRect($Proc.MainWindowHandle, [ref]$rect)) {
            $w = $rect.Right - $rect.Left
            $h = $rect.Bottom - $rect.Top
            if ($w -gt 100 -and $h -gt 100) {
                $bounds = New-Object System.Drawing.Rectangle $rect.Left, $rect.Top, $w, $h
            }
        }
        if ($null -eq $bounds) { $bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds }
        $bmp = New-Object System.Drawing.Bitmap $bounds.Width, $bounds.Height
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.CopyFromScreen($bounds.Location, [System.Drawing.Point]::Empty, $bounds.Size)
        $dir = Split-Path -Parent $Path
        if (-not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
        $bmp.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
        $g.Dispose(); $bmp.Dispose()
        Write-Host "Screenshot: $Path"
    } catch {
        Write-Host ("Screenshot failed: " + $_.Exception.Message)
    }
}

$logPath = Join-Path $GameDir 'BepInEx\LogOutput.log'
$oldLogTime = $null
if (Test-Path -LiteralPath $logPath) { $oldLogTime = (Get-Item -LiteralPath $logPath).LastWriteTimeUtc }

# Do not leak the developer shell's proxy environment into the game process: the game must be
# tested with the same environment a player gets when launching normally. (The mod has its own
# optional Network.ProxyUrl setting inside the game's BepInEx config.)
foreach ($v in @('HTTP_PROXY','HTTPS_PROXY','ALL_PROXY','http_proxy','https_proxy','all_proxy','NO_PROXY','no_proxy')) {
    Remove-Item -Path ("Env:" + $v) -ErrorAction SilentlyContinue
}

$exe = Join-Path $GameDir 'Pokemon TCG Live.exe'
Write-Host "Launching: $exe"
$proc = Start-Process -FilePath $exe -WorkingDirectory $GameDir -PassThru
Write-Host ("Started PID {0}" -f $proc.Id)

$started = Get-Date
$pluginSeen = $false
$deadline = $started.AddSeconds($WaitSeconds)
while ((Get-Date) -lt $deadline) {
    Start-Sleep -Seconds 2
    $proc.Refresh()
    if ($proc.HasExited) { break }
    if (Test-Path -LiteralPath $logPath) {
        $item = Get-Item -LiteralPath $logPath
        if (($null -eq $oldLogTime) -or ($item.LastWriteTimeUtc -gt $oldLogTime)) {
            $content = Get-Content -LiteralPath $logPath -Raw -ErrorAction SilentlyContinue
            if ($content -match 'zh-CN\] startup complete' -or $content -match 'zh-CN\] disabled marker') {
                $pluginSeen = $true
                break
            }
        }
    }
}

# Capture the game window at intervals while the game finishes loading.
$midSeconds = [int]($PostStartupSeconds / 2)
Start-Sleep -Seconds $midSeconds
$proc.Refresh()
if (-not $proc.HasExited) {
    $midPath = $ScreenshotPath -replace '\.png$', '_mid.png'
    Save-WindowShot -Proc $proc -Path $midPath
}
Start-Sleep -Seconds ($PostStartupSeconds - $midSeconds)
$proc.Refresh()
if (-not $proc.HasExited) {
    Save-WindowShot -Proc $proc -Path $ScreenshotPath
}

$alive = -not $proc.HasExited
if ($alive -and -not $KeepRunning) {
    $proc.CloseMainWindow() | Out-Null
    if (-not $proc.WaitForExit(10000)) { Stop-Process -Id $proc.Id -Force }
    Write-Host ("Closed test process PID {0}" -f $proc.Id)
}

Write-Host ("pluginSeen={0} aliveAfterWait={1}" -f $pluginSeen, $alive)
if (Test-Path -LiteralPath $logPath) {
    Write-Host "----- LogOutput.log (tail 60) -----"
    Get-Content -LiteralPath $logPath -Tail 60 -Encoding UTF8
}
