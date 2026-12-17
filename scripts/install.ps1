param(
    [string]$GameDir = '',
    [string]$BepInExPackageDir = '',
    [string]$PluginSource = '',
    [switch]$Force
)

# Installs BepInEx 5 (if not already present) and the PTCGL zh-CN plugin into the game's
# own directory without modifying any original game file. Everything this script creates
# is recorded in a manifest so uninstall.ps1 can remove exactly those files.
# ASCII-only on purpose (Windows PowerShell 5.1 compatible).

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

$exe = Join-Path $GameDir 'Pokemon TCG Live.exe'
$managed = Join-Path $GameDir 'Pokemon TCG Live_Data\Managed\Assembly-CSharp.dll'
if (-not (Test-Path -LiteralPath $exe) -or -not (Test-Path -LiteralPath $managed)) {
    throw "Not a valid Pokemon TCG Live directory: $GameDir"
}

# IL2CPP guard: this mod targets the Mono build (Unity 6000.3.5f2, game 1.45.x).
if ((Test-Path -LiteralPath (Join-Path $GameDir 'GameAssembly.dll')) -and -not (Test-Path -LiteralPath $managed)) {
    throw "Game appears to be an IL2CPP build; this Mono/BepInEx 5 plugin is not compatible."
}

if (-not $Force) {
    $running = Get-Process -Name 'Pokemon TCG Live' -ErrorAction SilentlyContinue
    if ($running) {
        throw "Pokemon TCG Live is running (PID $($running[0].Id)). Close the game before installing (or pass -Force)."
    }
}

if ([string]::IsNullOrWhiteSpace($PluginSource)) {
    $PluginSource = Join-Path $root 'build\out\plugins\PTCGL.ChineseMod'
}
if (-not (Test-Path -LiteralPath (Join-Path $PluginSource 'PTCGL.Plugin.dll'))) {
    throw "Built plugin not found at $PluginSource. Run scripts\build.ps1 first."
}

if ([string]::IsNullOrWhiteSpace($BepInExPackageDir)) {
    $BepInExPackageDir = Join-Path $root '.tools\bepinex\unpacked'
}
if (-not (Test-Path -LiteralPath (Join-Path $BepInExPackageDir 'winhttp.dll'))) {
    throw "BepInEx package not found at $BepInExPackageDir. Extract BepInEx_win_x64_5.4.23.6.zip there."
}

$timestamp = (Get-Date).ToUniversalTime().ToString('yyyyMMdd-HHmmss')
$backupDir = Join-Path $root ("build\backups\" + $timestamp)
$created = New-Object System.Collections.Generic.List[string]
$backedUp = New-Object System.Collections.Generic.List[string]

function Copy-WithBackup {
    param([string]$SourceFile, [string]$DestinationFile)
    if (Test-Path -LiteralPath $DestinationFile) {
        $rel = $DestinationFile.Substring($GameDir.Length + 1)
        $bak = Join-Path $backupDir $rel
        New-Item -ItemType Directory -Path (Split-Path -Parent $bak) -Force | Out-Null
        Copy-Item -LiteralPath $DestinationFile -Destination $bak -Force
        $backedUp.Add($rel)
    } else {
        $created.Add($DestinationFile.Substring($GameDir.Length + 1))
    }
    New-Item -ItemType Directory -Path (Split-Path -Parent $DestinationFile) -Force | Out-Null
    Copy-Item -LiteralPath $SourceFile -Destination $DestinationFile -Force
}

$marker = Join-Path $GameDir 'BepInEx\.installed-by-ptcgl-zh-mod'
$bepInExInstalled = (Test-Path -LiteralPath (Join-Path $GameDir 'BepInEx\core\BepInEx.dll')) -and (Test-Path -LiteralPath (Join-Path $GameDir 'winhttp.dll'))

if (-not $bepInExInstalled) {
    Write-Host "Installing BepInEx 5 runtime files..."
    $bepFiles = Get-ChildItem -LiteralPath $BepInExPackageDir -Recurse -File -Force
    foreach ($f in $bepFiles) {
        $rel = $f.FullName.Substring($BepInExPackageDir.Length + 1)
        if ($rel -like 'changelog.txt') { continue }
        Copy-WithBackup -SourceFile $f.FullName -DestinationFile (Join-Path $GameDir $rel)
    }
    New-Item -ItemType Directory -Path (Split-Path -Parent $marker) -Force | Out-Null
    Set-Content -LiteralPath $marker -Value ("installedBy=PTCGL-ModDev`ninstalledAt=" + (Get-Date).ToUniversalTime().ToString('o') + "`nbepinex=5.4.23.6") -Encoding UTF8
    $created.Add('BepInEx/')
} else {
    Write-Host "BepInEx runtime already present; keeping existing installation."
}

$pluginDst = Join-Path $GameDir 'BepInEx\plugins\PTCGL.ChineseMod'
if (Test-Path -LiteralPath $pluginDst) {
    $rel = $pluginDst.Substring($GameDir.Length + 1)
    $bak = Join-Path $backupDir $rel
    New-Item -ItemType Directory -Path (Split-Path -Parent $bak) -Force | Out-Null
    Copy-Item -LiteralPath $pluginDst -Destination $bak -Recurse -Force
    $backedUp.Add($rel)
    Remove-Item -LiteralPath $pluginDst -Recurse -Force
}

Write-Host "Installing plugin to $pluginDst ..."
Copy-Item -LiteralPath $PluginSource -Destination $pluginDst -Recurse -Force

# Record the installation manifest (used by uninstall.ps1 and for reporting).
$installRecord = [PSCustomObject]@{
    installedAt = (Get-Date).ToUniversalTime().ToString('o')
    gameDir     = $GameDir
    pluginDir   = 'BepInEx\plugins\PTCGL.ChineseMod'
    backupDir   = $backupDir
    created     = @($created)
    backedUp    = @($backedUp)
}
$stateDir = Join-Path $root 'build\install-state'
New-Item -ItemType Directory -Path $stateDir -Force | Out-Null
$installRecord | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $stateDir 'install.json') -Encoding UTF8

Write-Host "Install complete."
Write-Host ("  Plugin : " + $pluginDst)
Write-Host ("  Log    : " + (Join-Path $GameDir 'BepInEx\LogOutput.log'))
Write-Host ("  Backup : " + $backupDir)
