param([switch]$Desktop,[switch]$Maps,[switch]$Replay)
$ErrorActionPreference='Stop'
$project=Split-Path -Parent $PSScriptRoot
$src=Join-Path $project 'src'
$build=Join-Path $project 'local\build'
$frames=Join-Path $project 'local\frames'
$fx=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if(!(Test-Path -LiteralPath "$fx\csc.exe")) { $fx=Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319' }
$refs=@('/nologo','/codepage:65001','/optimize+','/r:System.Xaml.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll',"/r:$fx\WPF\WindowsBase.dll","/r:$fx\WPF\PresentationCore.dll","/r:$fx\WPF\PresentationFramework.dll")
function Invoke-CheckedProgram([string]$FileName,[string[]]$Parameters) {
    & $FileName @Parameters
    if($LASTEXITCODE -ne 0){throw "Failed $FileName $Parameters, exit $LASTEXITCODE"}
}
New-Item -ItemType Directory -Path $build -Force | Out-Null
Get-ChildItem -LiteralPath $src -File | Where-Object Extension -In '.cs','.xaml','.ico','.manifest','.ps1','.bin','.csv' | Copy-Item -Destination $build -Force
Push-Location -LiteralPath $build
try {
    & .\build.ps1
    & .\build.ps1 -Checks
    Invoke-CheckedProgram "$fx\csc.exe" ($refs+@('/out:Verify.exe',"$PSScriptRoot\Verify.cs"))
    Invoke-CheckedProgram '.\Verify.exe' @("$build\JumpLine.exe")
    Invoke-CheckedProgram '.\Checks.exe'
    if((Get-FileHash '.\airport-curve.csv').Hash -ne (Get-FileHash "$PSScriptRoot\airport-4624.csv").Hash) {
        throw 'Airport model differs from the 4624 baseline'
    }
    "Airport curve unchanged (401 distances)."
    if($Desktop) { Invoke-CheckedProgram '.\Checks.exe' @('--desktop') }
    if($Maps){
        Invoke-CheckedProgram '.\Checks.exe' @('--small',$frames)
        Invoke-CheckedProgram '.\Checks.exe' @('--map',"$frames\fullA.png")
        Invoke-CheckedProgram '.\Checks.exe' @('--sequence',"$frames\fullA.png","$frames\fullB.png","$frames\zoomA.png","$frames\zoomB.png","$frames\zoomC.png","$frames\crop.png")
        Invoke-CheckedProgram '.\Checks.exe' @('--follow',"$frames\fullB.png","$frames\zoomA.png","$frames\zoomB.png","$frames\zoomC.png","$frames\route.png")
        & .\tools.ps1 -Task Stress -InputDirectory "$project\local\sources"
    }
    if($Replay){
        Copy-Item -LiteralPath "$PSScriptRoot\replay\play60.log" -Destination . -Force
        $files=@('Bindings.cs','PlaneTracker.cs','PlaneWatch.cs','MapScan.cs','GridReader.cs','RouteReader.cs','Landmarks.cs','Flight.cs','Chart.cs','MapWatch.cs','Capture.cs','Overlay.cs','RoomMode.cs')
        Invoke-CheckedProgram "$fx\csc.exe" ($refs+@('/nowarn:0649','/out:ReplayTest.exe','/resource:Rooms.csv,Rooms.csv','/resource:Terrain.bin,Terrain.bin','/resource:SmallMaps.bin,SmallMaps.bin',"$PSScriptRoot\replay\ReplayTest.cs")+$files)
        Invoke-CheckedProgram '.\ReplayTest.exe'
    }
    "All requested checks passed."
} finally { Pop-Location }
