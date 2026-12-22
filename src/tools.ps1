# Optional developer utilities. They do not run during a normal build.
# MakeSmallMaps reads sanhok-full.png and karakin-full.png (centered full map) and replaces SmallMaps.bin.
# .\tools.ps1 -Task Stress -InputDirectory C:\data
#   ref-erangel.raw, ref-miramar.raw, ref-taego.raw, ref-rondo.raw, ref-vikendi.raw,
#   ref-deston.raw, ref-paramo.raw. Each file contains a square, headerless, 8-bit
#   grayscale reference for the full map. The program derives dimensions from length.
# .\tools.ps1 -Task MakeTerrain -InputDirectory C:\data
#   Same naming without the ref- prefix, replaces Terrain.bin. Keep map order in Rooms.csv.
param(
    [Parameter(Mandatory=$true)][ValidateSet('Stress','MakeTerrain','MakeSmallMaps')][string]$Task,
    [Parameter(Mandatory=$true)][string]$InputDirectory
)
$ErrorActionPreference = 'Stop'
$dir = (Resolve-Path -LiteralPath $InputDirectory).Path
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (!(Test-Path -LiteralPath "$fx\csc.exe")) { $fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319' }
Push-Location -LiteralPath $PSScriptRoot
try {
    $opts = @('/nologo','/utf8output','/target:exe','/codepage:65001','/optimize+',"/r:$fx\WPF\WindowsBase.dll",'/r:System.Drawing.dll',"/out:$Task.exe")
    if ($Task -eq 'Stress') { $opts += @('/resource:Rooms.csv,Rooms.csv','/resource:Terrain.bin,Terrain.bin','/resource:SmallMaps.bin,SmallMaps.bin') }
    $source = if ($Task -eq 'MakeSmallMaps') { 'MakeTerrain.cs' } else { "$Task.cs" }
    & "$fx\csc.exe" @opts $source MapScan.cs GridReader.cs RouteReader.cs Landmarks.cs
    if ($LASTEXITCODE -ne 0) { throw 'Compilation failed' }
    if ($Task -eq 'MakeSmallMaps') { & .\MakeSmallMaps.exe $dir small }
    else { & ".\$Task.exe" $dir }
    if ($LASTEXITCODE -ne 0) { throw 'Check failed' }
} finally { Pop-Location }
