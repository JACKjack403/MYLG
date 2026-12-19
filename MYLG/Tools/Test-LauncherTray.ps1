# Use stubs by default. -Runtime points to an unpacked MYLG package for a
# second test with the shipping player, Python and a sample video on UDP 39540.
param([string]$Runtime)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
if ($Runtime) {
    $Runtime=(Resolve-Path -LiteralPath $Runtime).Path
    if (!(Test-Path -LiteralPath "$Runtime\.venv\Scripts\python312._pth")) {throw 'Expected a portable runtime'}
    if (Get-Process MYLG,Bench13 -ErrorAction SilentlyContinue) {throw 'Another player is running'}
    $udp=[Net.Sockets.UdpClient]::new([Net.IPEndPoint]::new([Net.IPAddress]::Loopback,39540))
    $udp.Dispose()
}
$test=Join-Path ([IO.Path]::GetTempPath()) ('MYLG Tray '+[guid]::NewGuid().ToString('N'))
foreach($path in 'Build\Windows','.venv\Scripts','diagnostics\v12') {
    [void][IO.Directory]::CreateDirectory((Join-Path $test $path))
}
Copy-Item -LiteralPath "$root\Launcher" -Destination $test -Recurse
Copy-Item -LiteralPath "$root\MYLG-Modes.json","$root\Assets\OCLive\PerformanceMode.cs" -Destination $test
Push-Location $test
try {
    $fx=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    $resources=@('/win32icon:Launcher\Live.ico','/resource:Launcher\Window.xaml,ui','/resource:MYLG-Modes.json,obs','/resource:Launcher\Stage\Aurora.png,aurora')
    $resources+= & .\Launcher\Pack-Stage.ps1
    & "$fx\csc.exe" /nologo /codepage:65001 /target:winexe /optimize+ /out:TestTray.exe /main:OCLive.TrayScenario /platform:x64 /lib:"$fx\WPF" /r:PresentationFramework.dll,PresentationCore.dll,WindowsBase.dll,System.Xaml.dll,System.Web.Extensions.dll,Microsoft.CSharp.dll,System.Drawing.dll,System.Windows.Forms.dll @resources Launcher\*.cs PerformanceMode.cs Launcher\Build\TrayScenario.cs
    if ($LASTEXITCODE) { throw 'Fixture compile failed' }
    $tail=''
    if ($Runtime) {
        foreach ($folder in 'Build\Windows','.venv\Scripts','Tools') {
            [void][IO.Directory]::CreateDirectory("$test\$folder")
            Get-ChildItem -Force -LiteralPath "$Runtime\$folder" | Copy-Item -Destination "$test\$folder" -Recurse
        }
        Copy-Item -LiteralPath "$root\Tools\test_capture.py","$root\Tools\test_calibration.py" -Destination "$test\Tools"
        $tail='--runtime'
    } else {
        Copy-Item TestTray.exe -Destination Build\Windows\MYLG.exe
        Copy-Item TestTray.exe -Destination .venv\Scripts\python.exe
    }
    & "$PSScriptRoot\Start-IsolatedDesktop13.ps1" -FilePath "$test\TestTray.exe" -WorkingDirectory $test -Arguments $tail -TimeoutSeconds 90
    $status=$LASTEXITCODE
    Get-Content .\result.log -Encoding UTF8
    if ($status) {
        Get-ChildItem -Filter '*.error' | Get-Content -Encoding UTF8
        throw "Tray fixture failed ($status). Details in $test"
    }
} finally { Pop-Location }
# Delete only the directory created by this test, and retain failures for diagnosis.
$dir=Get-Item -LiteralPath $test
$parent=[IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
if ($dir.Parent.FullName -eq $parent -and $dir.FullName -eq $test -and
    $dir.Name -match '^MYLG Tray [a-f0-9]{32}$' -and !$dir.LinkType) {
    Remove-Item -LiteralPath $dir.FullName -Recurse -Force
}
