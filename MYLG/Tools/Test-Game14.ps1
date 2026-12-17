# Offscreen D3D11 simulation and isolated OBS profile. Does not access a webcam.
param([ValidatePattern('^[a-zA-Z0-9_-]+$')][string]$Name='race',
    [int]$Seconds=12,[ValidateRange(1,2)][int]$Rounds=2,[string]$Mode='balanced')
$ErrorActionPreference='Stop'
$live=Split-Path $PSScriptRoot
$diag=Join-Path $live 'diagnostics\v14'
if(Get-Process MYLG,Bench13,Game14,obs64 -ErrorAction SilentlyContinue){throw 'Close the other test or recording first'}
if ((Test-Path "$diag/obs-$Name") -or (Test-Path "$diag/game-$Name.csv")) {throw 'Name already in use'}
if(!(Test-Path "$diag/Game14.exe")) { & "$PSScriptRoot/Game14/Build.ps1" }
$power=Join-Path $diag "power-$Name.csv"
$duration=([Math]::Min(295,42+($Seconds+21)*3*$Rounds))
$log=Join-Path $diag "game-$Name.txt"
$gpu=Start-Process -FilePath 'nvidia-smi.exe' -ArgumentList "--query-gpu=timestamp,power.draw,clocks.gr,utilization.gpu,memory.used --format=csv,noheader,nounits --loop-ms=500 --filename=""$power""" -WindowStyle Hidden -PassThru
try {
    $game=Start-Process -FilePath "$diag/Game14.exe" -ArgumentList "--seconds $duration --warmup 5 --fps 144 --width 1600 --height 900 --samples 2 --name $Name" -WindowStyle Hidden -PassThru
    Start-Sleep -Seconds 4
    if ($game.HasExited -or !(Select-String -LiteralPath $log -Pattern 'ready unix_ms=')) {throw 'Game simulation failed to start'}
    Start-Sleep -Seconds 13
    & "$PSScriptRoot/Measure-Obs14.ps1" -Modes $Mode -Name $Name -Variants reference,standard,narrow -Replay -LoadPid $game.Id -Rounds $Rounds -Seconds $Seconds -Warmup 5 -OutputFps 60
    if (!$game.WaitForExit(95000) -or $game.ExitCode){throw 'Inspect game log'}
} finally {
    if (!$gpu.HasExited){$gpu.Kill();[void]$gpu.WaitForExit(3000)}
    if ($game -and !$game.HasExited){$game.Kill();[void]$game.WaitForExit(3000)}
}
Get-Content $log -Tail 1

