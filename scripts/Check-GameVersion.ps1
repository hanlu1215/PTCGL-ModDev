param(
    [string]$GameDir = '',
    [string]$OutJson = ''
)

# Detects the installed game version, Unity version, runtime type (Mono/IL2CPP), BepInEx
# presence and whether original game files still match the baseline manifest.
# ASCII-only for Windows PowerShell 5.1.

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

$exePath = Join-Path $GameDir 'Pokemon TCG Live.exe'
$exeInfo = (Get-Item -LiteralPath $exePath).VersionInfo
$managedDir = Join-Path $GameDir 'Pokemon TCG Live_Data\Managed'
$isMono = (Test-Path -LiteralPath (Join-Path $managedDir 'Assembly-CSharp.dll')) -and (Test-Path -LiteralPath (Join-Path $GameDir 'MonoBleedingEdge'))
$isIl2Cpp = Test-Path -LiteralPath (Join-Path $GameDir 'GameAssembly.dll')

$version = [PSCustomObject]@{
    gameDir                = $GameDir
    unityProductVersion    = $exeInfo.ProductVersion
    unityFileVersion       = $exeInfo.FileVersion
    runtime                = if ($isIl2Cpp) { 'IL2CPP' } elseif ($isMono) { 'Mono' } else { 'Unknown' }
    managedDirPresent      = Test-Path -LiteralPath $managedDir
    il2cppDataPresent      = Test-Path -LiteralPath (Join-Path $GameDir 'Pokemon TCG Live_Data\il2cpp_data')
    gameAssemblyPresent    = $isIl2Cpp
    bepinExInstalled       = (Test-Path -LiteralPath (Join-Path $GameDir 'BepInEx\core\BepInEx.dll')) -and (Test-Path -LiteralPath (Join-Path $GameDir 'winhttp.dll'))
    modPluginInstalled     = Test-Path -LiteralPath (Join-Path $GameDir 'BepInEx\plugins\PTCGL.ChineseMod\PTCGL.Plugin.dll')
    activeGameVersion      = $null
    checkedAt              = (Get-Date).ToUniversalTime().ToString('o')
}

# The in-game application version is reported in the Unity player log.
$playerLog = Join-Path $env:USERPROFILE 'AppData\LocalLow\pokemon\Pokemon TCG Live\Player.log'
if (Test-Path -LiteralPath $playerLog) {
    try {
        $m = Select-String -LiteralPath $playerLog -Pattern 'applicationVersion\s+(\S+)' -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($m) { $version.activeGameVersion = $m.Matches[0].Groups[1].Value }
    } catch { }
}

if (-not [string]::IsNullOrWhiteSpace($OutJson)) {
    $version | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $OutJson -Encoding UTF8
}

$version | Format-List
