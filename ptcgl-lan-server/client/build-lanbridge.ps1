param(
    [string]$GameDir = '',
    [string]$BepInExCoreDir = '',
    [string]$DotNetRefDir = ''
)

# Builds the experimental PTCGL.LanBridge BepInEx plugin (Phase 2 protocol capture helper).
# Requires Roslyn csc (VS 2022), .tools\netstandard-ref, BepInEx core assemblies and the game
# Managed folder (UnityEngine.dll / UnityEngine.CoreModule.dll). ASCII-only for PS 5.1.

$ErrorActionPreference = 'Stop'
$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))

function Find-GameDir {
    $publisher = Get-ChildItem -LiteralPath $env:USERPROFILE -Directory -Filter 'The Pok*mon Company International' -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $publisher) { return $null }
    $game = Get-ChildItem -LiteralPath $publisher.FullName -Directory -Filter 'Pok*mon Trading Card Game Live' -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($game) { return $game.FullName }
    return $null
}

$csc = Join-Path $env:ProgramFiles 'Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\Roslyn\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (Test-Path -LiteralPath $vswhere) {
        $install = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -property installationPath 2>$null | Select-Object -First 1
        if ($install) { $csc = Join-Path $install 'MSBuild\Current\Bin\Roslyn\csc.exe' }
    }
}
if (-not (Test-Path -LiteralPath $csc)) { throw "Roslyn csc.exe not found." }

if ([string]::IsNullOrWhiteSpace($GameDir)) { $GameDir = Find-GameDir }
if ([string]::IsNullOrWhiteSpace($GameDir) -or -not (Test-Path -LiteralPath $GameDir)) { throw "Game directory not found." }
$managedDir = Join-Path $GameDir 'Pokemon TCG Live_Data\Managed'

if ([string]::IsNullOrWhiteSpace($DotNetRefDir)) { $DotNetRefDir = Join-Path $root '.tools\netstandard-ref\ref\netstandard2.1' }
if ([string]::IsNullOrWhiteSpace($BepInExCoreDir)) {
    $candidates = @((Join-Path $root '.tools\bepinex\unpacked\BepInEx\core'), (Join-Path $GameDir 'BepInEx\core'))
    $BepInExCoreDir = $candidates | Where-Object { Test-Path -LiteralPath (Join-Path $_ 'BepInEx.dll') } | Select-Object -First 1
}
if (-not $BepInExCoreDir) { throw "BepInEx core not found." }

$outDir = Join-Path $root 'build\lanbridge'
New-Item -ItemType Directory -Path $outDir -Force | Out-Null
$rsp = Join-Path $outDir 'build.rsp'
$lines = New-Object System.Collections.Generic.List[string]
$lines.Add('-nologo')
$lines.Add('-target:library')
$lines.Add('-langversion:latest')
$lines.Add('-nostdlib+')
$lines.Add('-optimize+')
$lines.Add('-utf8output')
$lines.Add('-nowarn:1701,1702')
$lines.Add(('-out:"' + (Join-Path $outDir 'PTCGL.LanBridge.dll') + '"'))
foreach ($r in @(
    (Join-Path $BepInExCoreDir 'BepInEx.dll'),
    (Join-Path $BepInExCoreDir '0Harmony.dll'),
    (Join-Path $managedDir 'UnityEngine.dll'),
    (Join-Path $managedDir 'UnityEngine.CoreModule.dll')
)) { $lines.Add(('-r:"' + $r + '"')) }
foreach ($f in Get-ChildItem -LiteralPath $DotNetRefDir -Filter '*.dll') { $lines.Add(('-r:"' + $f.FullName + '"')) }
foreach ($asmName in @('MatchLogic.dll','SharedLogicUtils.dll','CardDatabase.DataAccess.dll','RainierClientSDK.dll','TPCI.RainierClient.dll','Newtonsoft.Json.dll','Google.FlatBuffers.dll')) {
    $asmPath = Join-Path $managedDir $asmName
    if (Test-Path -LiteralPath $asmPath) { $lines.Add(('-r:"' + $asmPath + '"')) }
}
Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'PTCGL.LanBridge') -Filter '*.cs' | ForEach-Object { $lines.Add(('"' + $_.FullName + '"')) }
[System.IO.File]::WriteAllLines($rsp, $lines)
Write-Host "Compiling PTCGL.LanBridge.dll..."
& $csc ('@' + $rsp)
if ($LASTEXITCODE -ne 0) { throw "csc failed for PTCGL.LanBridge (exit $LASTEXITCODE)" }
Write-Host ("Built -> " + (Join-Path $outDir 'PTCGL.LanBridge.dll'))
