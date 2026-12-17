param([string]$Editor = 'D:\Unity\6000.3.30f1\Editor\Unity.exe',[switch]$RegenerateEco)
$ErrorActionPreference = 'Stop'
if (!(Test-Path -LiteralPath $Editor)) { throw "Unity Editor missing: $Editor" }
$log = Join-Path $PSScriptRoot 'unity-build.log'
$argsList = @('-batchmode','-nographics','-quit','-projectPath',('"' + $PSScriptRoot + '"'),
    '-buildTarget','Win64','-executeMethod','OCLive.EcoScene.BuildWindows',
    '-logFile',('"' + $log + '"'))
if ($RegenerateEco) { $argsList += '-regenerateEco' }
$p = Start-Process -FilePath $Editor -ArgumentList $argsList -WindowStyle Hidden -PassThru
if (!$p.WaitForExit(1200000)) { throw "Unity still running (PID $($p.Id)). See $log" }
Get-Content -LiteralPath $log -Tail 5
if ($p.ExitCode -ne 0 -or !(Test-Path -LiteralPath "$PSScriptRoot\Build\Windows\MYLG.exe")) {
    throw "Build failed. See $log"
}
