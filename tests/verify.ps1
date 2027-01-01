param([string]$Fixtures,[switch]$Desktop,[switch]$Maps,[switch]$Replay,[switch]$Performance,[switch]$FlightReplay,[string]$Videos="E:\")
$ErrorActionPreference='Stop'
$project=Split-Path -Parent $PSScriptRoot
$src=Join-Path $project 'src'
$build=Join-Path $project 'local\build'
if(!$Fixtures){$Fixtures=Split-Path -Parent $project}
$frames=Join-Path $Fixtures 'frames'
$expLocal=Join-Path $Fixtures 'experiment-1.2.3\local'
$stabilityData=if(Test-Path -LiteralPath (Join-Path $expLocal 'rondo-44533')){$expLocal}else{$Fixtures}
$planeFrames=if(Test-Path -LiteralPath (Join-Path $expLocal 'plane-frames')){Join-Path $expLocal 'plane-frames'}else{Join-Path $Fixtures 'plane-frames'}
$flightClips=Join-Path $build 'flight-frames'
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
    # Default path is offline. No screen capture, visible window or global hotkey registration.
    Invoke-CheckedProgram '.\Checks.exe' @('--offline-model')
    Invoke-CheckedProgram '.\Checks.exe' @('--stability',$stabilityData)
    Invoke-CheckedProgram '.\Checks.exe' @('--plane-video',$planeFrames)
    if((Get-FileHash '.\airport-curve.csv').Hash -ne (Get-FileHash "$PSScriptRoot\airport-4624.csv").Hash) {
        throw 'Airport model differs from the 4624 baseline'
    }
    "Base airport curve unchanged (401 distances)."
    $expected = @(Import-Csv -LiteralPath "$PSScriptRoot\early.csv")
    $actual = @(Import-Csv -LiteralPath '.\early-curve.csv')
    if($actual.Count -ne 26 -or $expected.Count -ne 26){throw 'Incomplete early jump curve'}
    for($i=0;$i -lt 26;$i++){
        $a=$actual[$i]
        $b=$expected[$i]
        if($a.d -ne $b.d -or $a.radius -ne $b.rounded -or [int]$a.cs -ne [math]::Round(100*[double]$b.rounded_dive) -or
           [math]::Abs([double]$a.kmh-[double]$b.rounded_kmh) -gt 0.5){throw "Early jump mismatch $($a.d)"}
    }
    "Raw early-jump inputs match split_v4 (26 rows). Applied curve saved in effective-curve.csv."
    if($Performance) {
        Invoke-CheckedProgram "$fx\csc.exe" ($refs+@('/out:ScanPerf.exe',"$PSScriptRoot\ScanPerf.cs"))
        $perf=@()
        $legacy=Join-Path $expLocal 'rondo-44533\JumpLine.exe'
        if(Test-Path -LiteralPath $legacy){ $perf+=$legacy }
        $stable03=Join-Path $project 'local\experiment-1.2.3\航线尺-稳定版03.exe'
        if(Test-Path -LiteralPath $stable03){ $perf+=$stable03 }
        $perf+="$build\JumpLine.exe"
        $scanImage=Join-Path $stabilityData 'rondo-44533\f12.png'
        foreach($binary in $perf) {
            Invoke-CheckedProgram '.\ScanPerf.exe' @($binary,$scanImage)
        }
    }
    if($FlightReplay) {
        $clips=$flightClips
        Invoke-CheckedProgram 'python' @('-B',"$PSScriptRoot\flight_frames.py",$clips,$Videos)
        $files=@('Bindings.cs','PlaneTracker.cs','PlaneWatch.cs','MapScan.cs','GridReader.cs','RouteReader.cs','Landmarks.cs','Flight.cs','Chart.cs','MapWatch.cs','Capture.cs','Overlay.cs','RoomMode.cs')
        Invoke-CheckedProgram "$fx\csc.exe" ($refs+@('/nowarn:0649','/out:FlightReplay.exe','/resource:Rooms.csv,Rooms.csv','/resource:Terrain.bin,Terrain.bin','/resource:SmallMaps.bin,SmallMaps.bin',"$PSScriptRoot\FlightReplay.cs")+$files)
        Invoke-CheckedProgram '.\FlightReplay.exe' @($clips)
    }
    if($Desktop -or $Performance) {
        Invoke-CheckedProgram "$fx\csc.exe" ($refs+@('/out:Verify.exe',"$PSScriptRoot\Verify.cs"))
        Invoke-CheckedProgram '.\Verify.exe' @("$build\JumpLine.exe")
    }
    if($Desktop) {
        Invoke-CheckedProgram '.\Checks.exe' @('--hotkeys')
        Invoke-CheckedProgram '.\Checks.exe' @('--desktop')
    }
    if($Maps){
        Invoke-CheckedProgram '.\Checks.exe' @('--small',$frames)
        Invoke-CheckedProgram '.\Checks.exe' @('--map',"$frames\fullA.png")
        Invoke-CheckedProgram '.\Checks.exe' @('--sequence',"$frames\fullA.png","$frames\fullB.png","$frames\zoomA.png","$frames\zoomB.png","$frames\zoomC.png","$frames\crop.png")
        Invoke-CheckedProgram '.\Checks.exe' @('--follow',"$frames\fullB.png","$frames\zoomA.png","$frames\zoomB.png","$frames\zoomC.png","$frames\route.png")
        & .\tools.ps1 -Task Stress -InputDirectory "$Fixtures\sources"
    }
    if($Replay){
        Invoke-CheckedProgram 'python' @('-B',"$PSScriptRoot\video.py","$Fixtures\video\QQ20261222-3354-HD.mp4",'--lobby')
        Copy-Item -LiteralPath "$PSScriptRoot\replay\play60.log" -Destination . -Force
        $files=@('Bindings.cs','PlaneTracker.cs','PlaneWatch.cs','MapScan.cs','GridReader.cs','RouteReader.cs','Landmarks.cs','Flight.cs','Chart.cs','MapWatch.cs','Capture.cs','Overlay.cs','RoomMode.cs')
        Invoke-CheckedProgram "$fx\csc.exe" ($refs+@('/nowarn:0649','/out:ReplayTest.exe','/resource:Rooms.csv,Rooms.csv','/resource:Terrain.bin,Terrain.bin','/resource:SmallMaps.bin,SmallMaps.bin',"$PSScriptRoot\replay\ReplayTest.cs")+$files)
        Invoke-CheckedProgram '.\ReplayTest.exe'
    }
    "All requested checks passed."
} finally { Pop-Location }
