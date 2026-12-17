param([switch]$Unity)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$obsDir = "$root\diagnostics\obs-portable\bin\64bit"
$out = "$root\diagnostics"
$python = "$root\.venv\Scripts\python.exe"
$program = "$root\Build\Preview\MYLGPreview.exe"
$kind = 'preview'
if ($Unity) { $program = "$root\Build\Windows\MYLG.exe"; $kind='unity' }
if (!(Test-Path -LiteralPath $program)) { throw "Missing $program" }
if (Get-Process obs64,MYLGPreview,'MYLG' -ErrorAction SilentlyContinue) { throw 'Test needs its own windows' }
$config=Join-Path $out 'obs-portable\config'
if(Test-Path -LiteralPath $config) {
    Rename-Item -LiteralPath $config -NewName ('prior-'+(Get-Date -Format 'yyyyMMdd-HHmmss'))
}
$stats = [System.Collections.Generic.List[object]]::new()
function Measure-EcoGpu([string]$phase,[int]$count) {
    for ($i=0;$i -lt $count;$i++){
        $gpu = (nvidia-smi --query-gpu=utilization.gpu,utilization.encoder,memory.used,power.draw --format=csv,noheader,nounits | Select-Object -First 1) -split ', '
        $data = [ordered]@{phase=$phase;time=[DateTimeOffset]::Now.ToUnixTimeMilliseconds();gpu=$gpu[0];encoder=$gpu[1];vramMiB=$gpu[2];watts=$gpu[3]}
        foreach($name in @('obs64','MYLGPreview','MYLG','python')){
            $proc = @(Get-Process -Name $name -ErrorAction SilentlyContinue | Where-Object {
                $_.Path -like "$root\*" -or ($name -eq 'python' -and $_.Id -in $script:workerIds)
            })
            $data["$name CPU"] = ($proc | Measure-Object CPU -Sum).Sum
            $data["$name MiB"] = [math]::Round(($proc | Measure-Object WorkingSet64 -Sum).Sum/1MB,1)
        }
        $stats.Add([pscustomobject]$data)
        Start-Sleep -Milliseconds 850
    }
}
try {
    Measure-EcoGpu baseline 6
    # OBS window capture requires a mapped interactive render window.
    $flags = @('--test')
    if ($Unity) { $flags += @('-logFile',('"'+$out+'\unity-player.log"'),'-screen-fullscreen','0','-screen-width','960','-screen-height','540') }
    $actor = Start-Process -FilePath $program -ArgumentList $flags -WorkingDirectory (Split-Path $program) -WindowStyle Normal -PassThru
    Start-Sleep -Seconds 5
    $actor.Refresh()
    if ($actor.HasExited -or !$actor.MainWindowHandle) { throw 'No visible avatar window' }
    $actor | Format-List MainWindowTitle,Id
    if ($Unity) { & $python "$PSScriptRoot\obs_test.py" --unity } else { & $python "$PSScriptRoot\obs_test.py" }
    if ($LASTEXITCODE) { throw 'Profile setup failed' }
    Measure-EcoGpu avatar 7
    $task = Start-Process -WindowStyle Hidden -FilePath $python -ArgumentList @(
        ('"'+$PSScriptRoot+'\test_capture.py"'),'39540','1155') -PassThru -RedirectStandardOutput "$out\$kind-capture.log" -RedirectStandardError "$out\$kind-capture-error.log"
    Start-Sleep -Seconds 4
    $script:workerIds = @(Get-CimInstance Win32_Process -Filter "Name='python.exe'" | Where-Object { $_.CommandLine -like '*capture.py*' -and $_.CommandLine -like '*39540*' } | Select-Object -ExpandProperty ProcessId)
    $obs = Start-Process -FilePath "$obsDir\obs64.exe" -WorkingDirectory $obsDir -WindowStyle Hidden -PassThru -ArgumentList @(
        '--portable','--disable-updater','--disable-shutdown-check','--only-bundled-plugins','--profile','Eco','--collection','Eco')
    "Private OBS PID $($obs.Id)"
    Start-Sleep -Seconds 10
    Measure-EcoGpu combined 55
    for ($i=0; $i -lt 17; $i++){
        $logFile = Get-ChildItem -Path "$config\obs-studio\logs\*.txt" -ErrorAction SilentlyContinue | Select-Object -Last 1
        if($logFile -and (Select-String -LiteralPath $logFile.FullName -SimpleMatch '==== Recording Stop')) { break }
        Start-Sleep -Seconds 1
    }
} finally {
    $stats | Export-Csv "$out\$kind-stats.csv" -NoTypeInformation
    foreach($app in @($obs,$actor)){
        if($app -and !$app.HasExited) {
            $app.Refresh()
            if(!$app.CloseMainWindow() -or !$app.WaitForExit(6000)) {
                if ($app.Path -eq "$obsDir\obs64.exe" -or $app.Path -eq $program) {
                    Stop-Process -InputObject $app
                    [void]$app.WaitForExit(5000)
                }
            }
        }
    }
    if($task) { [void]$task.WaitForExit(18000) }
}
