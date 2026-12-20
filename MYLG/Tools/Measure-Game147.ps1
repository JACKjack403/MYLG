# Run one fixed, uncapped offscreen D3D11 workload across both tray builds.
# -WithObs launches the children directly with the same scheduling policy
# and locally records only the generated MYLG window in the private fixture.
param([Parameter(Mandatory)][ValidatePattern('^[a-zA-Z0-9_-]+$')][string]$Name,
      [ValidateRange(1,12)][int]$Rounds=4,[ValidateRange(6,18)][int]$Seconds=12,
      [switch]$WithObs,[switch]$Tight,
      [ValidateRange(0,31)][int]$Adapter=0,[switch]$Heavy,[switch]$Sustained,
      [ValidateSet('quality','balanced')][string]$Mode='quality')
$ErrorActionPreference='Stop'
$app=Split-Path $PSScriptRoot
$out=Join-Path $app 'diagnostics\v14'
$frames=Join-Path $out "$Name-frames.csv"
& "$PSScriptRoot\Assert-GameIdle147.ps1"
if (Get-Process MYLG,Bench13,Session147,Game14,obs64,r5apex* -ErrorAction SilentlyContinue) {
    throw 'A player, game or recording is already running'
}
if ((Test-Path $frames) -or (Test-Path "$out\$Name.csv")) {throw 'Choose a new session name'}
if ($WithObs -and ($Seconds -gt 14 -or $Mode -ne 'quality' -or (Test-Path "$out\obs-$Name"))) {
    throw 'Use a fresh name, quality mode and 6 to 14 seconds for OBS'
}
if ($Tight -and !$WithObs) {throw 'Tight comparison requires -WithObs'}
$variant=if ($Tight) {'tight'} else {'standard'}
$exe=& "$PSScriptRoot\Game14\Build.ps1" -Session
$preset=if ($Heavy) {'heavy'} else {'normal'}
$continuity=if ($Sustained) {'sustained'} else {'separate'}
$start=[Diagnostics.ProcessStartInfo]::new($exe,"$Seconds $Adapter ""$frames"" $preset $continuity")
$start.RedirectStandardInput=$start.RedirectStandardOutput=$true
$start.UseShellExecute=$false
$start.CreateNoWindow=$true
$workloadProcess=[Diagnostics.Process]::Start($start)
try {
    $ready=$workloadProcess.StandardOutput.ReadLineAsync()
    if (!$ready.Wait(20000) -or $ready.Result -notmatch '^ready \d+ NVIDIA ') {
        throw 'Expected the dedicated NVIDIA adapter for this test'
    }
    $ready.Result | Set-Content -LiteralPath "$out\$Name-device.txt"
    $run={
        & "$PSScriptRoot\Assert-GameIdle147.ps1"
        $workloadProcess.StandardInput.WriteLine('run')
        $done=$workloadProcess.StandardOutput.ReadLineAsync()
        if (!$done.Wait(42000) -or $done.Result -notmatch '^done (\d+)$') { throw 'Workload interrupted' }
        [int]$Matches[1]
    }
    # The first and last segments are controls with no avatar running.
    [void](& $run)
    if ($WithObs) {
        & "$PSScriptRoot\Measure-Obs14.ps1" -Name $Name -Rounds $Rounds -Modes quality -Warmup 4 -Seconds ($Seconds+6) -Native -CaptureHz 60 -Variants reference,$variant -Workload $run
        Import-Csv -LiteralPath "$out\obs-$Name\results.csv" | Select-Object Round,GameRun,StartQpc,EndQpc,
            @{Name='Version';Expression={if ($_.Variant -eq 'reference') {'147'} else {'148'}}} |
            Export-Csv -LiteralPath "$out\$Name.csv" -NoTypeInformation -NoClobber
    } else {
        & "$PSScriptRoot\Measure-Bench14.ps1" -Name $Name -Rounds $Rounds -Modes $Mode -Warmup 3 -Samples ($Seconds+4) -HighRate:($Mode -eq 'quality') -Cases 147,148 -Workload $run
    }
    [void](& $run)
    $workloadProcess.StandardInput.Close()
    if (!$workloadProcess.WaitForExit(15000) -or $workloadProcess.ExitCode) {throw 'Workload failed'}
} finally {
    if (!$workloadProcess.HasExited) {
        $workloadProcess.StandardInput.Close()
        if (!$workloadProcess.WaitForExit(30000)) { $workloadProcess.Kill() }
    }
    $workloadProcess.Dispose()
}
& "$app\.venv\Scripts\python.exe" -B "$PSScriptRoot\game147.py" $Name
if ($LASTEXITCODE) { throw 'Frame validation failed' }
