# Offline geometry regression. Only the new diagnostics copy runs the test driver.
param([string]$EditorData='D:\Unity\6000.3.30f1\Editor\Data')
$ErrorActionPreference='Stop'
$app=Split-Path $PSScriptRoot
$src=Join-Path $app 'Build\Windows'
$out=Join-Path $app ('diagnostics\crop-'+[Guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory("$out\MYLG_Data")
foreach ($name in 'D3D12','MonoBleedingEdge','MYLG.exe','UnityPlayer.dll','UnityCrashHandler64.exe') {
    Copy-Item -LiteralPath "$src\$name" -Destination $out -Recurse
}
Get-ChildItem "$src\MYLG_Data" | Where-Object {
    $_.Name -in 'Managed','Resources','Plugins' -or (!$_.PSIsContainer -and $_.Extension -ne '.png')
} | Copy-Item -Destination "$out\MYLG_Data" -Recurse
$managed=Join-Path $out 'MYLG_Data\Managed'
$refs=Get-ChildItem "$managed\*.dll" -Exclude 'Assembly-CSharp.dll' | ForEach-Object { '/reference:'+$_.FullName }
$files=Get-ChildItem "$app\Assets\OCLive\*.cs" -Exclude 'EcoAvatar.cs' | Select-Object -ExpandProperty FullName
& "$EditorData\NetCoreRuntime\dotnet.exe" "$EditorData\DotNetSdkRoslyn\csc.dll" /nologo /noconfig /nostdlib+ /target:library /optimize+ /codepage:65001 "/out:$managed\Assembly-CSharp.dll" @refs @files "$PSScriptRoot\Test-PortraitCrop.cs"
if ($LASTEXITCODE) { throw 'Crop test compile failed' }
foreach ($mode in 'balanced','extreme') {
    foreach ($rate in 30,60) {
        $log="$mode-$rate.log"
        $arg="-batchmode -force-d3d11 -force-gfx-st -job-worker-count 1 --mode $mode --output-fps $rate -logFile $log"
        $test=Start-Process -FilePath "$out\MYLG.exe" -WorkingDirectory $out -WindowStyle Hidden -ArgumentList $arg -PassThru
        if (!$test.WaitForExit(90000)) { $test.Kill(); throw "Crop test timed out in $out\$log" }
        $pass=Get-Content -Encoding UTF8 -LiteralPath "$out\$log" | Where-Object { $_ -like 'PASS crop *' }
        if ($test.ExitCode -or !$pass) { throw "Failed geometry review, see $out\$log" }
        Write-Output $pass
    }
}
