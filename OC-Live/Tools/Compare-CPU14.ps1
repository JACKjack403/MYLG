# From the workspace run Tools/Stage-Bench13.ps1 first. Uses only the archived
# 1.2 and candidate test copies, pre-recorded sample and an isolated desktop.
param([int]$Rounds=4, [int]$Samples=12, [string[]]$Modes=@('quality','balanced','eco'),
    [string]$Name='comparison',[int]$Warmup=6,[switch]$HighRate)
$ErrorActionPreference='Stop'
if($Name -notmatch '^[a-zA-Z0-9_-]+$' -or $Samples -lt 3 -or $Warmup -lt 1 -or $Rounds -lt 1) {throw 'Invalid run options'}
$live=Split-Path $PSScriptRoot
$base=(Resolve-Path '..\..\OC-Live\diagnostics\compare13').Path
$dst=Join-Path $live 'diagnostics\v14'
$desktop=Join-Path $PSScriptRoot 'Start-IsolatedDesktop13.ps1'
[void][IO.Directory]::CreateDirectory($dst)
if (Get-Process MYLG,Bench13 -ErrorAction SilentlyContinue) {throw 'Close the previous avatar before testing.'}
if (Test-Path -LiteralPath "$dst\$Name.csv") { throw 'Choose a fresh output name' }
function Get-ProcSample($items) {
    $cpu=$ws=$commit=$threads=0.0
    foreach($proc in $items) {
        $proc.Refresh()
        if ($proc.HasExited) {throw "Process $($proc.Id) exited during measurement"}
        $cpu+=$proc.TotalProcessorTime.TotalMilliseconds
        $ws+=$proc.WorkingSet64
        $commit+=$proc.PrivateMemorySize64
        $threads+=$proc.Threads.Count
    }
    [pscustomobject]@{CPU=$cpu;RAM=$ws/1MB;Private=$commit/1MB;Threads=$threads}
}
function Start-CompareRun([string]$ver, [string]$mode, [int]$round) {
    $where=Join-Path $base "load$ver"
    $exe=Join-Path $where 'Bench13.exe'
    $log="$dst\$Name-$round-$mode-$ver.log"
    if(Test-Path $log){throw "Log already exists: $log"}
    $index=@{quality=0;balanced=1;eco=2}[$mode]
    $hz=if ($HighRate) {60} elseif ($index -eq 2){15}else{30}
    if (($Samples+6+$Warmup)*$hz -gt 2208 -or ($Samples+$Warmup) -gt 55) {throw 'Run would outlast the fixed replay.'}
    $eventName='Local\MYLG_Bench_'+[guid]::NewGuid().ToString('N')
    $stop=[Threading.EventWaitHandle]::new($false,[Threading.EventResetMode]::ManualReset,$eventName)
    $tail=('"{0}" "{1}\pose.avi" {2} {3} {4}' -f $log,$base,$index,$hz,$eventName)
    $job=Start-Job -ArgumentList $desktop,$exe,$tail,$where -ScriptBlock {
        param($desktop,$exe,$tail,$where)
        $env:PYTHONDONTWRITEBYTECODE='1'
        & $desktop -FilePath $exe -Arguments $tail -WorkingDirectory $where -TimeoutSeconds 90
        if ($LASTEXITCODE){throw "Test host exited $LASTEXITCODE"}
    }
    try {
        $watch=[Diagnostics.Stopwatch]::StartNew()
        do {
            Start-Sleep -Milliseconds 250
            if($job.State -ne 'Running') { Receive-Job $job; throw "No test process $log" }
            if($watch.Elapsed.TotalSeconds -gt 26){throw "Timed out waiting for motion packets: $log"}
        } until ((Test-Path $log) -and (Select-String -Path $log -Pattern 'fps=\S+ udp=[1-9]'))
        $ui=Get-Process -Name Bench13 | Where-Object Path -eq $exe
        $player=Get-Process -Name MYLG | Where-Object Path -eq "$where\Build\Windows\MYLG.exe"
        if (!$ui -or !$player) {throw "Missing player or launcher in $where"}
        $python=Get-CimInstance Win32_Process -Filter "Name='python.exe'"
        $parents=@($python | Where-Object ParentProcessId -eq $ui.Id | Select-Object -ExpandProperty ProcessId)
        $workers=@($python | Where-Object ParentProcessId -in $parents | Select-Object -ExpandProperty ProcessId)
        if(!$parents.Count) {throw 'Missing capture process'}
        $capture=Get-Process -Id ($parents+$workers)
        $groups=[ordered]@{Launcher=$ui;Player=$player;Capture=$capture}
        Start-Sleep -Seconds $Warmup
        $values=[ordered]@{Round=$round;Mode=$mode;Version=$ver;Hz=$hz;PythonPids=($capture.Id -join '+')}
        $pre=@{}
        foreach($k in $groups.Keys) { $pre[$k]=Get-ProcSample $groups[$k] }
        $elapsed=[Diagnostics.Stopwatch]::StartNew()
        $gpu=Get-Counter "\GPU Engine(pid_$($player.Id)_*engtype_3D)\Utilization Percentage","\GPU Process Memory(pid_$($player.Id)_*)\Dedicated Usage" -MaxSamples $Samples -SampleInterval 1 -ErrorAction SilentlyContinue
        $seconds=$elapsed.Elapsed.TotalSeconds
        $values.Seconds=[Math]::Round($seconds,3)
        $cpu=$ram=$commit=0
        foreach($k in $groups.Keys){
            $post=Get-ProcSample $groups[$k]
            $use=($post.CPU-$pre[$k].CPU)/$seconds
            $rss=($post.RAM+$pre[$k].RAM)/2
            $private=($post.Private+$pre[$k].Private)/2
            $values[$k+'CPUmsSec']=[Math]::Round($use,3)
            $values[$k+'WSMiB']=[Math]::Round($rss,2)
            $values[$k+'PrivateMiB']=[Math]::Round($private,2)
            $values[$k+'Threads']=$post.Threads
            $cpu+=$use; $ram+=$rss; $commit+=$private
        }
        $values.TotalCPUmsSec=[Math]::Round($cpu,3)
        $values.TotalCPUPercent=[Math]::Round($cpu*0.1/[Environment]::ProcessorCount,3)
        $values.TotalWSMiB=[Math]::Round($ram,2)
        $values.TotalPrivateMiB=[Math]::Round($commit,2)
        $list=foreach($s in $gpu){
            $own=@($s.CounterSamples | Where-Object { $_.InstanceName -like "pid_$($player.Id)_*" -and $_.Status -in 0,1 })
            $d=@($own | Where-Object InstanceName -Match 'engtype_3d')
            $m=@($own | Where-Object Path -Like '*dedicated usage')
            if($d.Count -and $m.Count){
                [pscustomobject]@{GPU=($d|Measure-Object CookedValue -Sum).Sum; VRAM=($m|Measure-Object CookedValue -Sum).Sum/1MB}
            }
        }
        if(!$list -or $seconds -lt ($Samples-1.5)){throw "Insufficient GPU samples for $mode"}
        $values.PlayerGPU3D=[Math]::Round(($list|Measure-Object GPU -Average).Average,3)
        $values.PlayerVRAMMiB=[Math]::Round(($list|Measure-Object VRAM -Average).Average,2)
        $values.GPUSamples=$list.Count
    } finally {
        [void]$stop.Set()
        $stop.Dispose()
        if(Wait-Job -Job $job -Timeout 16) {Receive-Job -Job $job; Remove-Job -Job $job}
        else {throw "Test host did not exit normally, see $log"}
    }
    $fps=@()
    foreach ($line in Get-Content -LiteralPath $log){
        if ($line -match 'OC test: t=(\S+) fps=(\S+) udp=(\d+)') {
            if ([double]$Matches[1] -gt (3+$Warmup)) {$fps+=[double]$Matches[2]}
            $count=[int]$Matches[3]
        }
        if($line -match 'Exception|SocketError|Shader error'){throw $line}
    }
    if (!$fps.Count -or $count -lt $Samples*$hz*.75) {throw "Check frame rate and packets $log"}
    $values.FPS=[Math]::Round(($fps|Measure-Object -Average).Average,3)
    $values.Packets=$count
    [pscustomobject]$values
}
foreach($round in 1..$Rounds){
    foreach($mode in $Modes){
        $versions=if($round%2){'12','13'}else{'13','12'}
        foreach ($ver in $versions){
            $record=Start-CompareRun $ver $mode $round
            $record | Export-Csv -NoTypeInformation -Append "$dst\$Name.csv"
            $record | Select-Object Round,Mode,Version,FPS,TotalCPUPercent,TotalWSMiB,PlayerGPU3D,PlayerVRAMMiB | Format-Table
        }
    }
}

