param(
    [string]$GameDir = '',
    [switch]$KeepBepInEx,
    [switch]$Force
)

# Removes the PTCGL zh-CN plugin and (unless -KeepBepInEx) the BepInEx 5 runtime that
# install.ps1 added. Original game files are never touched. ASCII-only for PS 5.1.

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
if ([string]::IsNullOrWhiteSpace($GameDir) -or -not (Test-Path -LiteralPath $GameDir)) {
    throw "Pokemon TCG Live directory not found. Pass -GameDir explicitly."
}
$GameDir = (Resolve-Path -LiteralPath $GameDir).Path

if (-not $Force) {
    $running = Get-Process -Name 'Pokemon TCG Live' -ErrorAction SilentlyContinue
    if ($running) {
        throw "Pokemon TCG Live is running (PID $($running[0].Id)). Close the game before uninstalling (or pass -Force)."
    }
}

$pluginDst = Join-Path $GameDir 'BepInEx\plugins\PTCGL.ChineseMod'
if (Test-Path -LiteralPath $pluginDst) {
    Remove-Item -LiteralPath $pluginDst -Recurse -Force
    Write-Host "Removed plugin directory."
}

if (-not $KeepBepInEx) {
    $marker = Join-Path $GameDir 'BepInEx\.installed-by-ptcgl-zh-mod'
    if (Test-Path -LiteralPath $marker) {
        foreach ($rel in @('winhttp.dll', 'doorstop_config.ini', '.doorstop_version', 'BepInEx')) {
            $p = Join-Path $GameDir $rel
            if (Test-Path -LiteralPath $p) {
                Remove-Item -LiteralPath $p -Recurse -Force
                Write-Host "Removed $rel"
            }
        }
        Write-Host "BepInEx runtime removed."
    } else {
        Write-Host "BepInEx was not installed by this mod (marker missing); leaving BepInEx files in place."
    }
}

Write-Host "Uninstall complete. Original game files were not modified."
