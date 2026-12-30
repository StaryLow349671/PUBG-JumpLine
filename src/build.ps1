param([switch]$Checks)
$ErrorActionPreference = 'Stop'
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (!(Test-Path -LiteralPath "$fx\csc.exe")) { $fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319' }
Push-Location -LiteralPath $PSScriptRoot
try {
    $opts = @('/nologo','/utf8output','/codepage:65001','/optimize+','/platform:anycpu','/win32manifest:app.manifest',
              '/resource:Main.xaml,Main.xaml','/r:System.Xaml.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll',
              "/r:$fx\WPF\WindowsBase.dll","/r:$fx\WPF\PresentationCore.dll","/r:$fx\WPF\PresentationFramework.dll")
    if (Test-Path -LiteralPath 'JumpLine.ico') { $opts += '/win32icon:JumpLine.ico' }
    if ($Checks) { $opts += @('/target:exe','/main:JumpLine.Checks','/out:Checks.exe','Checks.cs','StabilityChecks.cs') }
    else { $opts += @('/target:winexe','/out:JumpLine.exe') }
    & "$fx\csc.exe" @opts /resource:Rooms.csv,Rooms.csv /resource:Terrain.bin,Terrain.bin /resource:SmallMaps.bin,SmallMaps.bin Bindings.cs PlaneTracker.cs PlaneWatch.cs Flight.cs Chart.cs Overlay.cs KeyEditor.cs App.cs GridReader.cs MapScan.cs RouteReader.cs Capture.cs Landmarks.cs RoomMode.cs MapWatch.cs
    if ($LASTEXITCODE -ne 0) { throw 'Compilation failed' }
} finally { Pop-Location }
