param(
    [string]$GameDir = '',
    [string]$BepInExCoreDir = '',
    [string]$DotNetRefDir = ''
)

# Builds the PTCGL zh-CN mod assemblies with the Roslyn C# compiler that ships with
# Visual Studio 2022 (no .NET SDK required) and assembles a ready-to-install plugin folder
# under build/out/plugins/PTCGL.ChineseMod.
#
# This script is intentionally ASCII-only so Windows PowerShell 5.1 parses it correctly.

$ErrorActionPreference = 'Stop'
$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))

function Find-GameDir {
    $publisher = Get-ChildItem -LiteralPath $env:USERPROFILE -Directory -Filter 'The Pok*mon Company International' -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $publisher) { return $null }
    $game = Get-ChildItem -LiteralPath $publisher.FullName -Directory -Filter 'Pok*mon Trading Card Game Live' -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($game) { return $game.FullName }
    return $null
}

function Find-Csc {
    $candidates = @()
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (Test-Path -LiteralPath $vswhere) {
        $installPath = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -property installationPath 2>$null | Select-Object -First 1
        if ($installPath) {
            $candidates += (Join-Path $installPath 'MSBuild\Current\Bin\Roslyn\csc.exe')
        }
    }
    $candidates += (Join-Path $env:ProgramFiles 'Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\Roslyn\csc.exe')
    $candidates += (Join-Path $env:ProgramFiles 'Microsoft Visual Studio\2022\Professional\MSBuild\Current\Bin\Roslyn\csc.exe')
    $candidates += (Join-Path $env:ProgramFiles 'Microsoft Visual Studio\2022\Enterprise\MSBuild\Current\Bin\Roslyn\csc.exe')
    $candidates += (Join-Path $env:ProgramFiles 'Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\Roslyn\csc.exe')
    foreach ($c in $candidates) {
        if ($c -and (Test-Path -LiteralPath $c)) { return $c }
    }
    return $null
}

if ([string]::IsNullOrWhiteSpace($GameDir)) { $GameDir = Find-GameDir }
if ([string]::IsNullOrWhiteSpace($GameDir) -or -not (Test-Path -LiteralPath $GameDir)) {
    throw "Pokemon TCG Live directory not found. Pass -GameDir explicitly."
}
$managedDir = Join-Path $GameDir 'Pokemon TCG Live_Data\Managed'

$csc = Find-Csc
if (-not $csc) { throw "Roslyn csc.exe not found. Install Visual Studio 2022 (or Build Tools) with the C# workload." }

if ([string]::IsNullOrWhiteSpace($DotNetRefDir)) {
    $DotNetRefDir = Join-Path $root '.tools\netstandard-ref\ref\netstandard2.1'
}
if (-not (Test-Path -LiteralPath $DotNetRefDir)) {
    throw "netstandard 2.1 reference assemblies not found at $DotNetRefDir. Extract NETStandard.Library.Ref 2.1.0 nupkg there."
}

if ([string]::IsNullOrWhiteSpace($BepInExCoreDir)) {
    $candidates = @(
        (Join-Path $root '.tools\bepinex\unpacked\BepInEx\core'),
        (Join-Path $GameDir 'BepInEx\core')
    )
    $BepInExCoreDir = $candidates | Where-Object { Test-Path -LiteralPath (Join-Path $_ 'BepInEx.dll') } | Select-Object -First 1
}
if ([string]::IsNullOrWhiteSpace($BepInExCoreDir) -or -not (Test-Path -LiteralPath (Join-Path $BepInExCoreDir 'BepInEx.dll'))) {
    throw "BepInEx core assemblies not found. Pass -BepInExCoreDir or extract BepInEx to .tools\bepinex\unpacked."
}

$outDir = Join-Path $root 'build\out\plugins\PTCGL.ChineseMod'
if (Test-Path -LiteralPath $outDir) { Remove-Item -LiteralPath $outDir -Recurse -Force }
New-Item -ItemType Directory -Path $outDir -Force | Out-Null
$objDir = Join-Path $root 'build\obj'
New-Item -ItemType Directory -Path $objDir -Force | Out-Null

$refsBase = @()
$refsBase += (Get-ChildItem -LiteralPath $DotNetRefDir -Filter '*.dll' | ForEach-Object { $_.FullName })
$refsBase += (Join-Path $BepInExCoreDir 'BepInEx.dll')
$refsBase += (Join-Path $BepInExCoreDir '0Harmony.dll')
foreach ($gameRef in @(
    'Newtonsoft.Json.dll',
    'UnityEngine.dll',
    'UnityEngine.CoreModule.dll',
    'UnityEngine.AssetBundleModule.dll',
    'UnityEngine.UnityWebRequestModule.dll',
    'TPCIAssetBundleSystem.dll',
    'TPCINetworkSystem.dll',
    'TPCINetworkSystemInterfaces.dll',
    'UnityEngine.UI.dll',
    'Unity.TextMeshPro.dll',
    'TPCILocalization.dll',
    'TPCI.RainierClient.dll',
    'CardDatabase.DataAccess.dll'
)) {
    $p = Join-Path $managedDir $gameRef
    if (-not (Test-Path -LiteralPath $p)) { throw "Required game assembly not found: $p" }
    $refsBase += $p
}

function Invoke-Csc {
    param(
        [string]$AssemblyName,
        [string[]]$Sources,
        [string[]]$ExtraRefs = @(),
        [string[]]$ExtraRefDirs = @()
    )
    $rsp = Join-Path $objDir ($AssemblyName + '.rsp')
    $lines = New-Object System.Collections.Generic.List[string]
    $lines.Add('-nologo')
    $lines.Add('-target:library')
    $lines.Add('-langversion:latest')
    $lines.Add('-nostdlib+')
    $lines.Add('-deterministic')
    $lines.Add('-optimize+')
    $lines.Add('-debug:portable')
    $lines.Add('-utf8output')
    $lines.Add('-nowarn:1701,1702')
    $lines.Add(('-out:"' + (Join-Path $outDir ($AssemblyName + '.dll')) + '"'))
    $allRefs = @()
    $allRefs += $refsBase
    foreach ($d in $ExtraRefDirs) {
        $allRefs += (Get-ChildItem -LiteralPath $d -Filter '*.dll' | ForEach-Object { $_.FullName })
    }
    $allRefs += $ExtraRefs
    foreach ($r in $allRefs) { $lines.Add(('-r:"' + $r + '"')) }
    $sourceDir = Join-Path $root ('src\' + $AssemblyName)
    if (-not $Sources -or $Sources.Count -eq 0) {
        $Sources = @(Get-ChildItem -LiteralPath $sourceDir -Filter '*.cs' -Recurse | ForEach-Object { $_.FullName })
    }
    foreach ($s in $Sources) { $lines.Add(('"' + $s + '"')) }
    [System.IO.File]::WriteAllLines($rsp, $lines)
    Write-Host ("Compiling {0} ({1} source files)..." -f $AssemblyName, $Sources.Count)
    & $csc ('@' + $rsp)
    if ($LASTEXITCODE -ne 0) { throw "csc failed for $AssemblyName (exit $LASTEXITCODE)" }
}

Invoke-Csc -AssemblyName 'PTCGL.Core'
$refsCore = @(Join-Path $outDir 'PTCGL.Core.dll')
Invoke-Csc -AssemblyName 'PTCGL.Localization' -ExtraRefs $refsCore
Invoke-Csc -AssemblyName 'PTCGL.CardDatabase' -ExtraRefs $refsCore
Invoke-Csc -AssemblyName 'PTCGL.Updater' -ExtraRefs $refsCore
$refsPlugin = @(
    (Join-Path $outDir 'PTCGL.Core.dll'),
    (Join-Path $outDir 'PTCGL.Localization.dll'),
    (Join-Path $outDir 'PTCGL.CardDatabase.dll'),
    (Join-Path $outDir 'PTCGL.Updater.dll')
)
Invoke-Csc -AssemblyName 'PTCGL.Plugin' -ExtraRefs $refsPlugin

# Assemble plugin payload
$translationsSrc = Join-Path $root 'translations\zh-CN'
$translationsDst = Join-Path $outDir 'translations\zh-CN'
New-Item -ItemType Directory -Path $translationsDst -Force | Out-Null
foreach ($f in @('ui.json', 'cards.json', 'dictionary.json', 'manifest.json')) {
    $p = Join-Path $translationsSrc $f
    if (Test-Path -LiteralPath $p) { Copy-Item -LiteralPath $p -Destination $translationsDst -Force }
}
$fontsSrc = Join-Path $translationsSrc 'fonts'
if (Test-Path -LiteralPath $fontsSrc) {
    Copy-Item -LiteralPath $fontsSrc -Destination $translationsDst -Recurse -Force
}
foreach ($f in @('LICENSE', 'THIRD-PARTY-NOTICES.md', 'README.md')) {
    $p = Join-Path $root $f
    if (Test-Path -LiteralPath $p) { Copy-Item -LiteralPath $p -Destination $outDir -Force }
}
$licensesSrc = Join-Path $root 'licenses'
if (Test-Path -LiteralPath $licensesSrc) {
    Copy-Item -LiteralPath $licensesSrc -Destination (Join-Path $outDir 'licenses') -Recurse -Force
}

Write-Host ("Build OK -> " + $outDir)
Get-ChildItem -LiteralPath $outDir | Select-Object Name, Length | Format-Table -AutoSize

# Also build the Windows Forms management UI (PTCGL.ClientManager.exe).
$managerScript = Join-Path $PSScriptRoot 'build-manager.ps1'
if (Test-Path -LiteralPath $managerScript) {
    & $managerScript -Csc $csc
    if ($LASTEXITCODE -ne 0) { throw "Manager build failed (exit $LASTEXITCODE)" }
}
