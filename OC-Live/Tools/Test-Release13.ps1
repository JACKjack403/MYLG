# Use the isolated 1.3 copy created by Stage-Bench13.ps1. No user profiles or camera.
param([switch]$SkipFrames)
$ErrorActionPreference='Stop'
$live=Split-Path $PSScriptRoot
$diag=Join-Path $live 'diagnostics/v13'
$work=Join-Path $live 'diagnostics/compare13'
$test=Join-Path $work 'load13'
if (Get-Process MYLG,Bench13 -ErrorAction SilentlyContinue){throw 'Wait for the other character or benchmark to finish.'}
foreach ($name in 'MYLG.exe','MYLG_Data/Managed/Assembly-CSharp.dll','MYLG_Data/globalgamemanagers','MYLG_Data/sharedassets0.assets'){
    if ((Get-FileHash -LiteralPath "$live/Build/Windows/$name").Hash -ne (Get-FileHash -LiteralPath "$test/Build/Windows/$name").Hash) {throw "Stale test build: $name"}
}
if ((Get-FileHash -LiteralPath "$live/MYLG Launcher.exe").Hash -ne (Get-FileHash -LiteralPath "$test/MYLG Launcher.next.exe").Hash) {throw 'Stale launcher in test directory'}
$desktop=Join-Path $PSScriptRoot 'Start-IsolatedDesktop13.ps1'
$env:PYTHONDONTWRITEBYTECODE='1'
$command=@'
$ErrorActionPreference='Stop'
try {
    & .\Tools\test_calibration_ui.ps1 *> .\cal-ui.txt
} catch {
    $_ | Out-String | Out-File .\cal-ui.txt -Append
    exit 1
}
'@
Set-Content -LiteralPath "$test/run-cal-ui.ps1" -Value $command -Encoding UTF8
& $desktop -FilePath 'powershell.exe' -Arguments '-NoProfile -Sta -ExecutionPolicy Bypass -File ".\run-cal-ui.ps1"' -WorkingDirectory $test -TimeoutSeconds 95
$exitCode=$LASTEXITCODE
$lines=Get-Content -LiteralPath "$test/cal-ui.txt"
$lines | Set-Content -LiteralPath "$diag/launcher-test.log" -Encoding UTF8
$lines | Select-Object -Last 7
if ($exitCode -or !($lines -match 'PASS WPF')) {throw "Calibration UI test failed: $exitCode"}
& "$test/Tools/test_receiver.ps1" | Tee-Object -FilePath "$diag/receiver.log"
Push-Location $test
try {
    & .\.venv\Scripts\python.exe -B .\Tools\test_pitch.py | Tee-Object -FilePath "$diag/pitch-test.log"
    if ($LASTEXITCODE) {throw 'Pitch test failed'}
    foreach ($mode in 'quality','balanced','eco','full-balanced'){
        $name=$mode.Replace('full-','')
        $extra=if($name -ne $mode){'--full-resolve'}else{''}
        $h=@{quality=1080;balanced=720;eco=540}[$name]
        $log="$diag/window-$mode.log"
        & $desktop -FilePath "$test/Build/Windows/MYLG.exe" -WorkingDirectory "$test/Build/Windows" -Arguments "--mode $name $extra --verify-window --test -screen-width $([int]($h*16/9)) -screen-height $h -logFile `"$log`"" -TimeoutSeconds 30
        $code=$LASTEXITCODE
        $rows=Get-Content -LiteralPath $log
        if ($code -or ($rows -match 'MYLG window check .*changedBytes=0 ').Count -ne 3) {throw "Window test failed $mode, exit $code"}
        Write-Host "PASS window $mode"
    }
    if (!$SkipFrames) {
        $old="$work/load12/Build/Windows"
        $new="$test/Build/Windows"
        & "$PSScriptRoot/review13.ps1" -Path $old -Reference
        & "$PSScriptRoot/review13.ps1" -Path $new
        & .\.venv\Scripts\python.exe -B "$PSScriptRoot/compare_frames13.py" $old $new | Tee-Object -FilePath "$diag/frames.log"
        if ($LASTEXITCODE) {throw 'Frames differ'}
    }
} finally { Pop-Location }
