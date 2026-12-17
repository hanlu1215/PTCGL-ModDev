param(
    [string]$GameDir = '',
    [int]$MaxWaitSeconds = 330,
    [switch]$SkipClicks
)

# Launches the game, waits for the main menu scene (detected via the plugin log), captures
# screenshots of the main menu and (optionally) clicks the Decks and CARD DEX tabs to
# capture card-name lists. Closes only the process it started. ASCII-only for PS 5.1.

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
public static class MenuWin32 {
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
}
"@

function Get-GameRect {
    param([System.Diagnostics.Process]$Proc)
    $Proc.Refresh()
    $rect = New-Object MenuWin32+RECT
    [MenuWin32]::GetWindowRect($Proc.MainWindowHandle, [ref]$rect) | Out-Null
    return $rect
}

function Save-Shot {
    param([System.Diagnostics.Process]$Proc, [string]$Path)
    $Proc.Refresh()
    if ($Proc.HasExited) { return }
    $h = $Proc.MainWindowHandle
    [MenuWin32]::ShowWindow($h, 9) | Out-Null
    [MenuWin32]::SetForegroundWindow($h) | Out-Null
    Start-Sleep -Milliseconds 700
    $rect = Get-GameRect -Proc $Proc
    $w = $rect.Right - $rect.Left; $ht = $rect.Bottom - $rect.Top
    $bmp = New-Object System.Drawing.Bitmap $w, $ht
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($rect.Left, $rect.Top, 0, 0, (New-Object System.Drawing.Size $w, $ht))
    $dir = Split-Path -Parent $Path
    if (-not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
    $bmp.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
    Write-Host "Screenshot: $Path"
}

function Click-Rel {
    param([System.Diagnostics.Process]$Proc, [double]$RelX, [double]$RelY)
    $rect = Get-GameRect -Proc $Proc
    $x = [int]($rect.Left + ($rect.Right - $rect.Left) * $RelX)
    $y = [int]($rect.Top + ($rect.Bottom - $rect.Top) * $RelY)
    [MenuWin32]::SetCursorPos($x, $y) | Out-Null
    Start-Sleep -Milliseconds 120
    [MenuWin32]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 70
    [MenuWin32]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero)
    Write-Host ("Clicked rel ({0},{1}) at ({2},{3})" -f $RelX, $RelY, $x, $y)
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
$menuSeen = $false
$errorSeen = $false
while ((Get-Date) -lt $deadline) {
    Start-Sleep -Seconds 2
    $proc.Refresh()
    if ($proc.HasExited) { break }
    if (Test-Path -LiteralPath $logPath) {
        $c = Get-Content -LiteralPath $logPath -Raw -Encoding UTF8 -ErrorAction SilentlyContinue
        if ($c -match 'main menu scene loaded') { $menuSeen = $true; break }
        if ($c -match 'startup text: locID=.app_error_') { $errorSeen = $true; break }
    }
}

Write-Host ("menuSeen={0} errorSeen={1}" -f $menuSeen, $errorSeen)
if ($menuSeen) {
    Start-Sleep -Seconds 8
    Save-Shot -Proc $proc -Path (Join-Path $root 'reports\screenshots\mainmenu.png')
    if (-not $SkipClicks) {
        # Top navigation tabs (window-relative fractions measured from the 1.45.1 main menu layout).
        Click-Rel -Proc $proc -RelX 0.080 -RelY 0.080   # Decks / 卡组
        Start-Sleep -Seconds 7
        Save-Shot -Proc $proc -Path (Join-Path $root 'reports\screenshots\decks.png')
        Click-Rel -Proc $proc -RelX 0.262 -RelY 0.080   # CARD DEX
        Start-Sleep -Seconds 8
        Save-Shot -Proc $proc -Path (Join-Path $root 'reports\screenshots\carddex.png')
    }
}

$proc.Refresh()
if (-not $proc.HasExited) {
    $proc.CloseMainWindow() | Out-Null
    if (-not $proc.WaitForExit(8000)) { Stop-Process -Id $proc.Id -Force }
    Write-Host ("Closed test process PID {0}" -f $proc.Id)
}
