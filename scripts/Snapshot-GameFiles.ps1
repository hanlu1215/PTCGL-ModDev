param(
    [string]$GameDir = '',
    [string]$Output = (Join-Path $PSScriptRoot '..\reports\game_manifest_before_install.json')
)

$ErrorActionPreference = 'Stop'

function Find-GameDir {
    # The publisher folder contains non-ASCII characters; match it with wildcards so this
    # script works from Windows PowerShell 5.1 regardless of the script file encoding.
    $publisher = Get-ChildItem -LiteralPath $env:USERPROFILE -Directory -Filter 'The Pok*mon Company International' -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $publisher) { return $null }
    $game = Get-ChildItem -LiteralPath $publisher.FullName -Directory -Filter 'Pok*mon Trading Card Game Live' -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($game) { return $game.FullName }
    return $null
}

if ([string]::IsNullOrWhiteSpace($GameDir)) {
    $GameDir = Find-GameDir
}
if ([string]::IsNullOrWhiteSpace($GameDir) -or -not (Test-Path -LiteralPath $GameDir)) {
    throw "Game directory not found: $GameDir"
}

$game = (Resolve-Path -LiteralPath $GameDir).Path.TrimEnd('\')
$files = Get-ChildItem -LiteralPath $game -Recurse -File
$list = foreach ($f in $files) {
    $rel = $f.FullName.Substring($game.Length + 1).Replace('\', '/')
    $hash = (Get-FileHash -LiteralPath $f.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    [PSCustomObject]@{
        path   = $rel
        size   = $f.Length
        sha256 = $hash
        mtime  = $f.LastWriteTimeUtc.ToString('o')
    }
}

$manifest = [PSCustomObject]@{
    generatedAt = (Get-Date).ToUniversalTime().ToString('o')
    gameDir     = $game
    fileCount   = @($list).Count
    files       = @($list)
}

$outPath = [System.IO.Path]::GetFullPath($Output)
$outDir = Split-Path -Parent $outPath
if (-not (Test-Path -LiteralPath $outDir)) { New-Item -ItemType Directory -Path $outDir -Force | Out-Null }
$manifest | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $outPath -Encoding UTF8
Write-Output ("Wrote {0} files to {1}" -f @($list).Count, $outPath)
