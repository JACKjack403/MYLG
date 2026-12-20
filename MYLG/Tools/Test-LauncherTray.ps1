# Use stubs by default. With -Runtime, exercise the packaged player and a
# sample video. Backup simulates native exit 42 and Missing omits the EXE.
param([string]$Runtime,[ValidateSet('Native','Python','Backup','Missing','Review')][string]$Backend='Native')
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
if ($Runtime) {
    & "$PSScriptRoot\Assert-GameIdle147.ps1"
    $Runtime=(Resolve-Path -LiteralPath $Runtime).Path
    if (!(Test-Path -LiteralPath "$Runtime\.venv\Scripts\python312._pth")) {throw 'Expected a portable runtime'}
    if (Get-Process MYLG,Bench13 -ErrorAction SilentlyContinue) {throw 'Another player is running'}
    $udp=[Net.Sockets.UdpClient]::new([Net.IPEndPoint]::new([Net.IPAddress]::Loopback,39540))
    $udp.Dispose()
}
$test=Join-Path ([IO.Path]::GetTempPath()) ('MYLG Tray '+[guid]::NewGuid().ToString('N'))
foreach($path in 'Build\Windows','.venv\Scripts','diagnostics\v12','Tools') {
    [void][IO.Directory]::CreateDirectory((Join-Path $test $path))
}
Copy-Item -LiteralPath "$root\Launcher" -Destination $test -Recurse
Copy-Item -LiteralPath "$root\MYLG-Modes.json","$root\Assets\OCLive\PerformanceMode.cs" -Destination $test
Push-Location $test
try {
    if ($Backend -ne 'Review') {
        # Only the throwaway review panel receives this video, which exercises
        # the same typed capture request as the launcher without using a webcam.
        $file=Join-Path $test 'Launcher\Program.cs'
        $s=[IO.File]::ReadAllText($file)
        $snippet='"Tools\\test_capture.py 39540 40"'
        if (!$s.Contains($snippet)) {throw 'Review entry not found'}
        [IO.File]::WriteAllText($file,$s.Replace($snippet,'"Tools\\capture.py --video \"replay test.avi\""'))
    }
    $fx=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    $resources=@('/win32icon:Launcher\Live.ico','/resource:Launcher\Window.xaml,ui','/resource:MYLG-Modes.json,obs','/resource:Launcher\Stage\Aurora.png,aurora')
    $resources+= & .\Launcher\Pack-Stage.ps1
    & "$fx\csc.exe" /nologo /codepage:65001 /target:winexe /optimize+ /out:TestTray.exe /main:OCLive.TrayScenario /platform:x64 /lib:"$fx\WPF" /r:PresentationFramework.dll,PresentationCore.dll,WindowsBase.dll,System.Xaml.dll,System.Web.Extensions.dll,Microsoft.CSharp.dll,System.Drawing.dll,System.Windows.Forms.dll @resources Launcher\*.cs PerformanceMode.cs Launcher\Build\TrayScenario.cs
    if ($LASTEXITCODE) { throw 'Fixture compile failed' }
    $tail="--stub $Backend"
    if ($Runtime) {
        foreach ($folder in 'Build\Windows','.venv\Scripts','Tools') {
            [void][IO.Directory]::CreateDirectory("$test\$folder")
            Get-ChildItem -Force -LiteralPath "$Runtime\$folder" | Copy-Item -Destination "$test\$folder" -Recurse
        }
        if ($Backend -eq 'Review') {
            Copy-Item -LiteralPath "$root\Tools\test_capture.py","$root\Tools\test_calibration.py" -Destination "$test\Tools"
        } else {
            @'
import os
os.environ["OPENCV_OPENCL_RUNTIME"]="disabled"
import cv2, matplotlib
from pathlib import Path
image=cv2.imread(str(Path(matplotlib.get_data_path())/'sample_data/grace_hopper.jpg'))
frame=cv2.copyMakeBorder(cv2.resize(image,(409,480)),0,0,115,116,cv2.BORDER_CONSTANT)
video=cv2.VideoWriter('replay test.avi',cv2.VideoWriter_fourcc(*'MJPG'),15,(640,480))
assert video.isOpened()
for i in range(420):
    video.write(frame)
video.release()
'@ | & .\.venv\Scripts\python.exe -B -
            if ($LASTEXITCODE) {throw 'Replay generation failed'}
        }
        $tail="--runtime $Backend"
    } else {
        Copy-Item TestTray.exe -Destination Build\Windows\MYLG.exe
        Copy-Item TestTray.exe -Destination .venv\Scripts\python.exe
    }
    $native=Join-Path $test 'Tools\MYLG Capture.exe'
    if ($Backend -eq 'Missing') {
        if (Test-Path -LiteralPath $native) {Rename-Item -LiteralPath $native -NewName 'test-unused.exe'}
    } elseif (!$Runtime -or $Backend -eq 'Backup') {
        Copy-Item -LiteralPath .\TestTray.exe -Destination $native -Force
    }
    & "$PSScriptRoot\Start-IsolatedDesktop13.ps1" -FilePath "$test\TestTray.exe" -WorkingDirectory $test -Arguments $tail -TimeoutSeconds 90
    $status=$LASTEXITCODE
    $report=Get-Content .\result.log -Encoding UTF8
    if ($status) {
        $report
        Get-ChildItem -Filter '*.error' | Get-Content -Encoding UTF8
        throw "Tray fixture failed ($status). Details in $test"
    }
} finally { Pop-Location }
# Resolve downstream relative paths (e.g. Tee-Object) in the caller's
# directory so they cannot keep a log open in the disposable fixture.
$report
# Delete only the directory created by this test, and retain failures for diagnosis.
$dir=Get-Item -LiteralPath $test
$parent=[IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
if ($dir.Parent.FullName -eq $parent -and $dir.FullName -eq $test -and
    $dir.Name -match '^MYLG Tray [a-f0-9]{32}$' -and !$dir.LinkType) {
    Remove-Item -LiteralPath $dir.FullName -Recurse -Force
}
