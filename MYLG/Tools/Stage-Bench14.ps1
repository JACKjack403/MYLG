# Creates throwaway WPF test hosts. All archives remain read-only.
param([string]$Reference, [switch]$Refresh,[switch]$CandidateOnly,[string]$PortablePython)
$ErrorActionPreference='Stop'
$live=Split-Path $PSScriptRoot
$work=Join-Path $live 'diagnostics\compare14'
if(!$CandidateOnly -and !$Reference){$Reference=(Resolve-Path "$live\..\..\releases\OC-Live-1.3\OC-Live").Path}
[void][IO.Directory]::CreateDirectory($work)
$fx=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
foreach($version in '13','14'){
    if ($CandidateOnly -and $version -eq '13') {continue}
    $source=if($version -eq '13'){$Reference}else{$live}
    $target=Join-Path $work "load$version"
    if ((Test-Path $target) -and !$Refresh) { throw "Test folder exists: $target. Pass -Refresh to update its test files." }
    [void][IO.Directory]::CreateDirectory("$target\diagnostics\v12")
    [void][IO.Directory]::CreateDirectory("$target\Build\Windows\MYLG_Data")
    [void][IO.Directory]::CreateDirectory("$target\Tools")
    [void][IO.Directory]::CreateDirectory("$target\Assets\OCLive")
    if (!(Test-Path "$target\.venv")) {
        $python=if($PortablePython){$PortablePython}else{"$source\.venv"}
        Copy-Item -LiteralPath $python -Destination "$target\.venv" -Recurse
    }
    if ($PortablePython -and !(Test-Path "$target\.venv\Scripts\python312._pth")) {throw 'Use a fresh staging directory with the unpacked runtime .venv'}
    foreach($dir in 'D3D12','MonoBleedingEdge'){ Copy-Item -LiteralPath "$source\Build\Windows\$dir" -Destination "$target\Build\Windows" -Force -Recurse }
    Get-ChildItem "$source\Build\Windows" -File | Where-Object {$_.Extension -in '.dll','.exe'} | Copy-Item -Destination "$target\Build\Windows" -Force
    Get-ChildItem "$source\Build\Windows\MYLG_Data" | Where-Object { $_.Name -notin 'Expressions','Motion','Studio','Mouth','Framing30','Framing60' -and $_.Extension -ne '.png' } | Copy-Item -Destination "$target\Build\Windows\MYLG_Data" -Force -Recurse
    Get-ChildItem "$source\Tools" -File | Where-Object {$_.Extension -in '.py','.ps1','.task'} | Copy-Item -Destination "$target\Tools" -Force
    if (Test-Path -LiteralPath "$source\Tools\MYLG Capture.exe") {
        Copy-Item -LiteralPath "$source\Tools\MYLG Capture.exe" -Destination "$target\Tools" -Force
    }
    Copy-Item -LiteralPath "$source\MYLG Launcher.exe" -Destination "$target\MYLG Launcher.next.exe" -Force
    Copy-Item -LiteralPath "$source\MYLG-Modes.json" -Destination $target -Force
    Copy-Item -LiteralPath "$source\Assets\OCLive\PerformanceMode.cs" -Destination "$target\Assets\OCLive" -Force
    Copy-Item -LiteralPath "$source\Assets\OCLive\EcoReceiver.cs" -Destination "$target\Assets\OCLive" -Force
    [void][IO.Directory]::CreateDirectory("$target\Launcher")
    Get-ChildItem -LiteralPath "$source\Launcher" | Copy-Item -Destination "$target\Launcher" -Recurse -Force
    $file=Join-Path $target 'Launcher\Program.cs'
    $tray=Test-Path -LiteralPath "$target\Launcher\TrayHost.cs"
    if ($tray) {
        $hostFile=Join-Path $target 'Launcher\TrayHost.cs'
        $sourceText=[IO.File]::ReadAllText($hostFile)
        $handler='timer.Tick+=delegate { Poll(); };'
        if (!$sourceText.Contains($handler)) { throw 'Cannot locate tray timer in disposable host' }
        [IO.File]::WriteAllText($hostFile,$sourceText.Replace($handler,'timer.Tick+=delegate { TrayReplay.RecordTick(); Poll(); };'))
    }
    if (!$tray) {
        $s=[IO.File]::ReadAllText($file)
        $s=$s.Replace('"Tools\\test_capture.py 39540 40"', '"Tools\\capture.py --video \""+benchInput+"\""')
        $s=$s.Replace('new ProcessStartInfo(exe,PlayerArgs())', 'new ProcessStartInfo(exe,PlayerArgs()+" "+Environment.GetEnvironmentVariable("MYLG_TEST_ARGS")+" --test -logFile \""+benchLog+"\"")')
        if (!$s.Contains('benchInput') -or !$s.Contains('benchLog')){throw "Expected the original test mode hooks"}
        [IO.File]::WriteAllText($file,$s)
    }
    Push-Location $target
    try {
        $resources=@('/resource:Launcher\Window.xaml,ui','/resource:MYLG-Modes.json,obs')
        if ($tray) { $resources+='/define:TRAY_BENCH'; $resources+='/win32icon:Launcher\Live.ico' }
        if (Test-Path 'Launcher\Stage\Aurora.png'){
            $resources+="/resource:Launcher\Stage\Aurora.png,aurora"
            if(Test-Path 'Launcher\Pack-Stage.ps1'){
                $resources+= & .\Launcher\Pack-Stage.ps1
            } else {
                foreach($i in 0..14){ $resources+="/resource:Launcher\Stage\Stage-$i.png,frame$i" }
            }
        } else {
            foreach($i in 0..5){ $resources+="/resource:Launcher\Poses\Portrait-$i.png,pose$i" }
            if (Test-Path 'Launcher\Poses\Extreme-0.png'){
                foreach($i in 0..5){ $resources+="/resource:Launcher\Poses\Extreme-$i.png,extreme$i" }
            }
        }
        $sources=Get-ChildItem 'Launcher\*.cs' | Select-Object -ExpandProperty FullName
        & "$fx\csc.exe" /nologo /codepage:65001 /target:winexe /optimize+ /out:Bench13.exe /main:OCLive.TestHost /platform:x64 /lib:"$fx\WPF" /r:PresentationFramework.dll,PresentationCore.dll,WindowsBase.dll,System.Xaml.dll,System.Web.Extensions.dll,Microsoft.CSharp.dll,System.Drawing.dll,System.Windows.Forms.dll @resources @sources Assets\OCLive\PerformanceMode.cs "$PSScriptRoot\BenchHost13.cs"
        if ($LASTEXITCODE) {throw 'Benchmark compile failed'}
    } finally {Pop-Location}
}
Push-Location $live
try {
@'
import os
os.environ["OPENCV_OPENCL_RUNTIME"]="disabled"
import cv2, math
cv2.setNumThreads(1)
sample=cv2.imread('.venv/Lib/site-packages/matplotlib/mpl-data/sample_data/grace_hopper.jpg')
sample=cv2.copyMakeBorder(cv2.resize(sample,(409,480)),0,0,115,116,cv2.BORDER_CONSTANT)
video=cv2.VideoWriter('diagnostics/compare14/pose.avi',cv2.VideoWriter_fourcc(*'MJPG'),30,(640,480))
assert video.isOpened()
frames=[cv2.warpAffine(sample,cv2.getRotationMatrix2D((320,240),15*math.sin(i*math.pi/24),1),(640,480)) for i in range(48)]
for i in range(2208):
    video.write(frames[i%len(frames)])
video.release()
'@ | & .\.venv\Scripts\python.exe -B -
    if ($LASTEXITCODE) {throw 'Replay generation failed'}
} finally {Pop-Location}
