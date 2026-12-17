param(
    [string]$Version = '',
    [string]$OutDir = '',
    [switch]$SkipBuild
)

# Packages a portable Plan-A release zip:
#   dist/PTCGL.ModManager-<version>/
#     PTCGL.ModManager.exe
#     <launcher>.cmd
#     payload/plugin/   (PTCGL.ChineseMod build output)
#     payload/bepinex/  (BepInEx 5.4.23.6 runtime files)
#     docs, licenses, README/INSTALL/CHANGELOG/THIRD-PARTY-NOTICES
#   dist/PTCGL.ModManager-<version>.zip
#   dist/PTCGL.ModManager-<version>.zip.sha256
#
# ASCII-only for Windows PowerShell 5.1.

$ErrorActionPreference = 'Stop'
$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))

if ([string]::IsNullOrWhiteSpace($Version)) {
    $pluginCs = Join-Path $root 'src\PTCGL.Plugin\Plugin.cs'
    $m = Select-String -LiteralPath $pluginCs -Pattern 'PluginVersion\s*=\s*"([^"]+)"' | Select-Object -First 1
    if (-not $m) { throw "Could not read PluginVersion from $pluginCs" }
    $Version = $m.Matches[0].Groups[1].Value
}

if ([string]::IsNullOrWhiteSpace($OutDir)) { $OutDir = Join-Path $root 'dist' }
if (-not (Test-Path -LiteralPath $OutDir)) { New-Item -ItemType Directory -Path $OutDir -Force | Out-Null }
$OutDir = (Resolve-Path -LiteralPath $OutDir).Path

$pluginOut = Join-Path $root 'build\out\plugins\PTCGL.ChineseMod'
$managerOut = Join-Path $root 'build\out\PTCGL.ModManager.exe'
$bepInExSrc = Join-Path $root '.tools\bepinex\unpacked'

if (-not $SkipBuild) {
    Write-Host "Running build.ps1..."
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'build.ps1')
    if ($LASTEXITCODE -ne 0) { throw "build.ps1 failed (exit $LASTEXITCODE)" }
}

foreach ($required in @(
    (Join-Path $pluginOut 'PTCGL.Plugin.dll'),
    (Join-Path $pluginOut 'translations\zh-CN\fonts\quaxly-localization-fonts.bundle'),
    $managerOut,
    (Join-Path $bepInExSrc 'winhttp.dll'),
    (Join-Path $bepInExSrc 'BepInEx\core\BepInEx.dll')
)) {
    if (-not (Test-Path -LiteralPath $required)) { throw "Missing release input: $required" }
}

$stageName = 'PTCGL.ModManager-' + $Version
$stageDir = Join-Path $OutDir $stageName
$zipPath = Join-Path $OutDir ($stageName + '.zip')
$shaPath = $zipPath + '.sha256'
if (Test-Path -LiteralPath $stageDir) { Remove-Item -LiteralPath $stageDir -Recurse -Force }
if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }
if (Test-Path -LiteralPath $shaPath) { Remove-Item -LiteralPath $shaPath -Force }
New-Item -ItemType Directory -Path $stageDir -Force | Out-Null

# Manager executable + launcher cmd(s)
Copy-Item -LiteralPath $managerOut -Destination (Join-Path $stageDir 'PTCGL.ModManager.exe') -Force
foreach ($cmd in @(Get-ChildItem -LiteralPath $root -Filter '*.cmd' -File)) {
    Copy-Item -LiteralPath $cmd.FullName -Destination (Join-Path $stageDir $cmd.Name) -Force
}

# Payload
$payloadDir = Join-Path $stageDir 'payload'
New-Item -ItemType Directory -Path $payloadDir -Force | Out-Null
Copy-Item -LiteralPath $pluginOut -Destination (Join-Path $payloadDir 'plugin') -Recurse -Force
Copy-Item -LiteralPath $bepInExSrc -Destination (Join-Path $payloadDir 'bepinex') -Recurse -Force
$changelog = Join-Path $payloadDir 'bepinex\changelog.txt'
if (Test-Path -LiteralPath $changelog) { Remove-Item -LiteralPath $changelog -Force }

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

# Zip
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($stageDir, $zipPath, [System.IO.Compression.CompressionLevel]::Optimal, $true)
$hash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
$zipName = Split-Path -Leaf $zipPath
[System.IO.File]::WriteAllText($shaPath, ($hash + '  ' + $zipName + "`n"), (New-Object System.Text.UTF8Encoding($false)))

$sizeMb = [Math]::Round((Get-Item -LiteralPath $zipPath).Length / 1MB, 2)
Write-Host ("Release staged -> " + $stageDir)
Write-Host ("Release zip    -> " + $zipPath + " (" + $sizeMb + " MB)")
Write-Host ("SHA256         -> " + $hash)
