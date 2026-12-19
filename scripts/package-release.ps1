param(
    [string]$Version = '',
    [string]$OutDir = '',
    [switch]$SkipBuild
)

# Packages the single green/portable client zip:
#   dist/PTCGL.Client-<version>/
#     PTCGL.ClientManager.exe
#     payload/bepinex/                         (BepInEx 5.4.23.6 runtime)
#     payload/plugins/PTCGL.ChineseMod/        (Simplified Chinese localization plugin)
#     payload/plugins/LanBridge/               (LAN Bridge + Quaxly PartyConnector runtime)
#     docs/, licenses/, README/INSTALL/CHANGELOG/THIRD-PARTY-NOTICES
#   dist/PTCGL.Client-<version>.zip
#   dist/PTCGL.Client-<version>.zip.sha256
#
# One client, two one-click installable modes:
#   1) Localization + proxy (official servers)
#   2) Localization + self-hosted private server (Docker server)
# Settings live in settings.ini next to the exe (green/portable).
# ASCII-only for Windows PowerShell 5.1.

$ErrorActionPreference = 'Stop'
$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))

if ([string]::IsNullOrWhiteSpace($Version)) {
    $coreCs = Join-Path $root 'tools\PTCGL.ModManager\ModManagerCore.cs'
    $m = Select-String -LiteralPath $coreCs -Pattern 'ClientVersion\s*=\s*"([^"]+)"' | Select-Object -First 1
    if (-not $m) { throw "Could not read ClientVersion from $coreCs" }
    $Version = $m.Matches[0].Groups[1].Value
}

if ([string]::IsNullOrWhiteSpace($OutDir)) { $OutDir = Join-Path $root 'dist' }
if (-not (Test-Path -LiteralPath $OutDir)) { New-Item -ItemType Directory -Path $OutDir -Force | Out-Null }
$OutDir = (Resolve-Path -LiteralPath $OutDir).Path

$pluginOut = Join-Path $root 'build\out\plugins\PTCGL.ChineseMod'
$managerOut = Join-Path $root 'build\out\PTCGL.ClientManager.exe'
$bepInExSrc = Join-Path $root '.tools\bepinex\unpacked'
$bridgeDll = Join-Path $root 'build\lanbridge\PTCGL.LanBridge.dll'
$connectorDll = Join-Path $root 'build\quaxly_asar\resource\Quaxly.DesktopHost\plugins\Quaxly.PartyConnector.Core.dll'
$runtimeDll = Join-Path $root 'build\quaxly_asar\resource\Quaxly.DesktopHost\Quaxly.PatchRuntime.dll'

if (-not $SkipBuild) {
    Write-Host "Running build.ps1..."
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'build.ps1')
    if ($LASTEXITCODE -ne 0) { throw "build.ps1 failed (exit $LASTEXITCODE)" }
}

if (-not (Test-Path -LiteralPath $bridgeDll)) {
    $bridgeScript = Join-Path $root 'ptcgl-lan-server\client\build-lanbridge.ps1'
    if (Test-Path -LiteralPath $bridgeScript) {
        Write-Host "Building PTCGL.LanBridge.dll..."
        & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $bridgeScript
        if ($LASTEXITCODE -ne 0) { throw "build-lanbridge.ps1 failed (exit $LASTEXITCODE)" }
    }
}

foreach ($required in @(
    (Join-Path $pluginOut 'PTCGL.Plugin.dll'),
    (Join-Path $pluginOut 'translations\zh-CN\fonts\quaxly-localization-fonts.bundle'),
    $managerOut,
    (Join-Path $bepInExSrc 'winhttp.dll'),
    (Join-Path $bepInExSrc 'BepInEx\core\BepInEx.dll'),
    $bridgeDll,
    $connectorDll,
    $runtimeDll
)) {
    if (-not (Test-Path -LiteralPath $required)) { throw "Missing release input: $required" }
}

$stageName = 'PTCGL.Client-' + $Version
$stageDir = Join-Path $OutDir $stageName
$zipPath = Join-Path $OutDir ($stageName + '.zip')
$shaPath = $zipPath + '.sha256'
if (Test-Path -LiteralPath $stageDir) { Remove-Item -LiteralPath $stageDir -Recurse -Force }
if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }
if (Test-Path -LiteralPath $shaPath) { Remove-Item -LiteralPath $shaPath -Force }
New-Item -ItemType Directory -Path $stageDir -Force | Out-Null

# Manager executable + launcher cmd
Copy-Item -LiteralPath $managerOut -Destination (Join-Path $stageDir 'PTCGL.ClientManager.exe') -Force
foreach ($cmdFile in @(Get-ChildItem -LiteralPath $root -Filter '*.cmd' -File)) {
    Copy-Item -LiteralPath $cmdFile.FullName -Destination (Join-Path $stageDir $cmdFile.Name) -Force
}

# Payload
$payloadDir = Join-Path $stageDir 'payload'
$bepDst = Join-Path $payloadDir 'bepinex'
$zhDst = Join-Path $payloadDir 'plugins\PTCGL.ChineseMod'
$lanDst = Join-Path $payloadDir 'plugins\LanBridge'
New-Item -ItemType Directory -Path $bepDst, $zhDst, $lanDst -Force | Out-Null
Copy-Item -Path (Join-Path $bepInExSrc '*') -Destination $bepDst -Recurse -Force
$changelog = Join-Path $bepDst 'changelog.txt'
if (Test-Path -LiteralPath $changelog) { Remove-Item -LiteralPath $changelog -Force }
Copy-Item -Path (Join-Path $pluginOut '*') -Destination $zhDst -Recurse -Force
Copy-Item -LiteralPath $bridgeDll -Destination $lanDst -Force
Copy-Item -LiteralPath $connectorDll -Destination $lanDst -Force
Copy-Item -LiteralPath $runtimeDll -Destination $lanDst -Force

$certSrc = Join-Path $root 'dist\ptcgl-lan-https'
if (Test-Path -LiteralPath (Join-Path $certSrc 'lan-cert.cer')) {
    $certDst = Join-Path $payloadDir 'certs'
    New-Item -ItemType Directory -Path $certDst -Force | Out-Null
    foreach ($name in @('lan-cert.cer', 'lan-cert.pem', 'lan-key.pem')) {
        $src = Join-Path $certSrc $name
        if (Test-Path -LiteralPath $src) { Copy-Item -LiteralPath $src -Destination (Join-Path $certDst $name) -Force }
    }
}

# Documents
$docsDir = Join-Path $stageDir 'docs'
New-Item -ItemType Directory -Path $docsDir -Force | Out-Null
$repoDocsDir = Join-Path $root 'docs'
if (Test-Path -LiteralPath $repoDocsDir) {
    Get-ChildItem -LiteralPath $repoDocsDir -File | Copy-Item -Destination $docsDir -Force
}
foreach ($f in @('README.md', 'INSTALL.md', 'CHANGELOG.md', 'LICENSE', 'THIRD-PARTY-NOTICES.md')) {
    $p = Join-Path $root $f
    if (Test-Path -LiteralPath $p) { Copy-Item -LiteralPath $p -Destination (Join-Path $stageDir $f) -Force }
}
$lic = Join-Path $root 'licenses'
if (Test-Path -LiteralPath $lic) { Copy-Item -LiteralPath $lic -Destination (Join-Path $stageDir 'licenses') -Recurse -Force }

# Zip (include the top-level folder so extraction creates PTCGL.Client-<version>\)
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($stageDir, $zipPath, [System.IO.Compression.CompressionLevel]::Optimal, $true)
$hash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
$zipName = Split-Path -Leaf $zipPath
[System.IO.File]::WriteAllText($shaPath, ($hash + '  ' + $zipName + "`n"), (New-Object System.Text.UTF8Encoding($false)))

$sizeMb = [Math]::Round((Get-Item -LiteralPath $zipPath).Length / 1MB, 2)
Write-Host ("Client staged -> " + $stageDir)
Write-Host ("Client zip    -> " + $zipPath + " (" + $sizeMb + " MB)")
Write-Host ("SHA256        -> " + $hash)
