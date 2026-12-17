# Use the isolated 1.4 copy created by Stage-Bench14.ps1. No user profiles or camera.
param([switch]$SkipFrames,[switch]$ResumePitch)
$ErrorActionPreference='Stop'
$live=Split-Path $PSScriptRoot
$diag=Join-Path $live 'diagnostics/v14'
$work=Join-Path $live 'diagnostics/compare14'
$test=Join-Path $work 'load14'
$otherPlayers=Get-CimInstance Win32_Process -Filter "Name='MYLG.exe' OR Name='Bench13.exe'" | Where-Object {
    # A separate instance generating offline reference frames has no UDP receiver.
    !($ResumePitch -and $_.ExecutablePath -eq (Join-Path $live 'Build\Windows\MYLG.exe') -and $_.CommandLine -match '--(motion|lighting|expression|studio)-review\b')
}
if ($otherPlayers){throw 'Wait for the other character or benchmark to finish.'}
foreach ($name in 'MYLG.exe','MYLG_Data/Managed/Assembly-CSharp.dll','MYLG_Data/globalgamemanagers','MYLG_Data/sharedassets0.assets'){
    if ((Get-FileHash -LiteralPath "$live/Build/Windows/$name").Hash -ne (Get-FileHash -LiteralPath "$test/Build/Windows/$name").Hash) {throw "Stale test build: $name"}
}
if ((Get-FileHash -LiteralPath "$live/MYLG Launcher.exe").Hash -ne (Get-FileHash -LiteralPath "$test/MYLG Launcher.next.exe").Hash) {throw 'Stale launcher in test directory'}
$desktop=Join-Path $PSScriptRoot 'Start-IsolatedDesktop13.ps1'
$env:PYTHONDONTWRITEBYTECODE='1'
if (!$ResumePitch) {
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
}
Push-Location $test
try {
    & .\.venv\Scripts\python.exe -B .\Tools\test_pitch.py | Tee-Object -FilePath "$diag/pitch-test.log"
    if ($LASTEXITCODE) {throw 'Pitch test failed'}
    foreach ($mode in 'quality','balanced','eco','narrow-quality','narrow-balanced','narrow-eco','full-balanced','stock-balanced'){
        $name=$mode.Split('-')[-1]
        $extra=switch -Wildcard ($mode){'full-*'{'--full-resolve'} 'narrow-*'{'--narrow'} 'stock-*'{'--stock-render'} default{''}}
        $h=@{quality=1080;balanced=720;eco=540}[$name]
        $w=if($extra -eq '--narrow'){@{quality=992;balanced=672;eco=512}[$name]}else{[int]($h*16/9)}
        $log="$diag/window-$mode.log"
        & $desktop -FilePath "$test/Build/Windows/MYLG.exe" -WorkingDirectory "$test/Build/Windows" -Arguments "--mode $name $extra --verify-window --test -screen-width $w -screen-height $h -logFile `"$log`"" -TimeoutSeconds 30
        $code=$LASTEXITCODE
        $rows=Get-Content -LiteralPath $log
        if ($code -or ($rows -match 'MYLG window check .*changedBytes=0 ').Count -ne 3) {throw "Window test failed $mode, exit $code"}
        Write-Host "PASS window $mode"
    }
    if (!$SkipFrames) {
        $old="$work/load13/Build/Windows"
        $new="$test/Build/Windows"
        & "$PSScriptRoot/review14.ps1" -Path $old -Reference
        & "$PSScriptRoot/review14.ps1" -Path $new
        & .\.venv\Scripts\python.exe -B "$PSScriptRoot/compare_frames14.py" $old $new | Tee-Object -FilePath "$diag/frames.log"
        if ($LASTEXITCODE) {throw 'Frames differ'}
        & "$PSScriptRoot/review14.ps1" -Path $new -Narrow
        & .\.venv\Scripts\python.exe -B "$PSScriptRoot/compare_frames14.py" $old $new --narrow | Tee-Object -FilePath "$diag/narrow-frames.log"
        if ($LASTEXITCODE) {throw 'Narrow frames differ'}
    }
} finally { Pop-Location }


