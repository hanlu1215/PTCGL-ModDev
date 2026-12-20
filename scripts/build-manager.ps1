param(
    [string]$Csc = ''
)

# Builds the unified green client manager UI (PTCGL.ClientManager.exe) with Roslyn csc against
# the .NET Framework 4.x assemblies that ship with Windows (no .NET SDK required).
# ASCII-only for Windows PowerShell 5.1.

$ErrorActionPreference = 'Stop'
$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))

if ([string]::IsNullOrWhiteSpace($Csc)) {
    $candidates = @()
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (Test-Path -LiteralPath $vswhere) {
        $installPath = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -property installationPath 2>$null | Select-Object -First 1
        if ($installPath) { $candidates += (Join-Path $installPath 'MSBuild\Current\Bin\Roslyn\csc.exe') }
    }
    $candidates += (Join-Path $env:ProgramFiles 'Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\Roslyn\csc.exe')
    $candidates += (Join-Path $env:ProgramFiles 'Microsoft Visual Studio\2022\Professional\MSBuild\Current\Bin\Roslyn\csc.exe')
    $candidates += (Join-Path $env:ProgramFiles 'Microsoft Visual Studio\2022\Enterprise\MSBuild\Current\Bin\Roslyn\csc.exe')
    $candidates += (Join-Path $env:ProgramFiles 'Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\Roslyn\csc.exe')
    $Csc = $candidates | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -First 1
}
if (-not $Csc) { throw "Roslyn csc.exe not found. Install Visual Studio 2022 or Build Tools." }

$fxDir = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
foreach ($a in @('mscorlib.dll', 'System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll')) {
    if (-not (Test-Path -LiteralPath (Join-Path $fxDir $a))) { throw "Missing .NET Framework assembly: $a" }
}

$srcDir = Join-Path $root 'tools\PTCGL.ModManager'
$outDir = Join-Path $root 'build\out'
New-Item -ItemType Directory -Path $outDir -Force | Out-Null
$objDir = Join-Path $root 'build\obj'
New-Item -ItemType Directory -Path $objDir -Force | Out-Null
$outExe = Join-Path $outDir 'PTCGL.ClientManager.exe'

$sources = Get-ChildItem -LiteralPath $srcDir -Filter '*.cs' | ForEach-Object { $_.FullName }
$rsp = Join-Path $objDir 'PTCGL.ClientManager.rsp'
$lines = New-Object System.Collections.Generic.List[string]
$lines.Add('-nologo')
$lines.Add('-target:winexe')
$lines.Add('-langversion:latest')
$lines.Add('-nostdlib+')
$lines.Add('-optimize+')
$lines.Add('-debug:portable')
$lines.Add('-codepage:65001')
$lines.Add('-utf8output')
$lines.Add('-nowarn:1701,1702')
$lines.Add(('-out:"' + $outExe + '"'))
$iconPath = Join-Path $srcDir 'app.ico'
if (Test-Path -LiteralPath $iconPath) {
    $lines.Add(('-win32icon:"' + $iconPath + '"'))
} else {
    Write-Warning ("Icon not found, building without icon: " + $iconPath)
}
foreach ($a in @('mscorlib.dll', 'System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll')) {
    $lines.Add(('-r:"' + (Join-Path $fxDir $a) + '"'))
}
foreach ($s in $sources) { $lines.Add(('"' + $s + '"')) }
[System.IO.File]::WriteAllLines($rsp, $lines)

Write-Host ("Compiling PTCGL.ClientManager.exe ({0} source files)..." -f $sources.Count)
& $Csc ('@' + $rsp)
if ($LASTEXITCODE -ne 0) { throw "csc failed for PTCGL.ClientManager (exit $LASTEXITCODE)" }

try {
    Copy-Item -LiteralPath $outExe -Destination (Join-Path $root 'PTCGL.ClientManager.exe') -Force
    Write-Host ("Manager built -> " + (Join-Path $root 'PTCGL.ClientManager.exe'))
} catch {
    Write-Warning ("Manager built -> " + $outExe + " (root copy skipped: " + $_.Exception.Message + ")")
}
