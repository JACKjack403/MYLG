# From the workspace run Tools/Stage-Bench14.ps1 first. Uses only the archived
# reference and candidate test copies, pre-recorded sample and an isolated desktop.
# For -Cases 147,148 use the 1.4.7 worktree as -Reference. Samples is elapsed seconds.
param([int]$Rounds=4, [int]$Samples=12, [string[]]$Modes=@('quality','balanced','eco'),[switch]$MatchCapture,[switch]$LowRate,
    [scriptblock]$Workload,
    [ValidateSet('13','original','14','144','145','146','147','148','stock','narrow','jobs','full','compact','d11','d11compact','native')][string[]]$Cases=@('13','14'),[string]$Name='comparison',[int]$Warmup=6,[switch]$HighRate)
$ErrorActionPreference='Stop'
if($Name -notmatch '^[a-zA-Z0-9_-]+$' -or $Samples -lt 3 -or $Warmup -lt 1 -or $Rounds -lt 1) {throw 'Invalid run options'}
$live=Split-Path $PSScriptRoot
$base=Join-Path $live 'diagnostics\compare14'
$dst=Join-Path $live 'diagnostics\v14'
$desktop=Join-Path $PSScriptRoot 'Start-IsolatedDesktop13.ps1'
[void][IO.Directory]::CreateDirectory($dst)
if (Get-Process MYLG,Bench13 -ErrorAction SilentlyContinue) {throw 'Close the previous avatar before testing.'}
if (Test-Path -LiteralPath "$dst\$Name.csv") { throw 'Choose a fresh output name' }
if (!('MylgProcessSample' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class MylgProcessSample {
    [DllImport("gdi32.dll",ExactSpelling=true)]
    static extern int D3DKMTGetProcessSchedulingPriorityClass(IntPtr process,out int priority);
    public static int RenderClass(IntPtr process) {
        int value;
        try { return D3DKMTGetProcessSchedulingPriorityClass(process,out value)==0 ? value : -1; }
        catch (EntryPointNotFoundException) { return -1; }
    }
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool QueryProcessCycleTime(IntPtr process,out ulong value);
    public static ulong Cycles(IntPtr process) {
        ulong value;
        if (!QueryProcessCycleTime(process,out value)) throw new System.ComponentModel.Win32Exception();
        return value;
    }
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GetProcessIoCounters(IntPtr process, [Out] ulong[] counts);
    public static ulong Writes(IntPtr process) {
        var counters=new ulong[6];
        if (!GetProcessIoCounters(process,counters)) throw new System.ComponentModel.Win32Exception();
        return counters[1];
    }
}
'@
}
function Get-ProcSample($items) {
    $cpu=$ws=$commit=$threads=$writes=$cycles=0.0
    foreach($proc in $items) {
        $proc.Refresh()
        if ($proc.HasExited) {throw "Process $($proc.Id) exited during measurement"}
        $cpu+=$proc.TotalProcessorTime.TotalMilliseconds
        $ws+=$proc.WorkingSet64
        $commit+=$proc.PrivateMemorySize64
        $threads+=$proc.Threads.Count
        $writes+=[MylgProcessSample]::Writes($proc.Handle)
        $cycles+=[MylgProcessSample]::Cycles($proc.Handle)
    }
    [pscustomobject]@{CPU=$cpu;RAM=$ws/1MB;Private=$commit/1MB;Threads=$threads;Writes=$writes;Cycles=$cycles}
}
function Start-CompareRun([string]$ver, [string]$mode, [int]$round) {
    & "$PSScriptRoot\Assert-GameIdle147.ps1"
    $version=if ($ver -eq '13'){'13'}else{'14'}
    $extra=@{d11='-force-d3d11';d11compact='-force-d3d11';stock='--stock-render';narrow='--narrow';jobs='-job-worker-count 3';full='--full-resolve';native='--stock-render --full-resolve'}[$ver]
    $reference=($ver -eq '147' -and $Cases -contains '148') -or $ver -in 'original','144' -or ($ver -eq '146' -and $Cases -contains '147') -or ($ver -eq '145' -and $Cases -contains '146')
    $where=if($reference){Join-Path $base 'load13'}else{Join-Path $base "load$version"}
    $exe=Join-Path $where 'Bench13.exe'
    $log="$dst\$Name-$round-$mode-$ver.log"
    if(Test-Path $log){throw "Log already exists: $log"}
    $index=@{quality=0;balanced=1;eco=2;extreme=3}[$mode]
    if ($null -eq $index -or ($index -eq 3 -and $version -eq '13')) {throw "Invalid mode for player $version"}
    if ($LowRate -and ($index -lt 2 -or $HighRate -or $MatchCapture)) {throw '15 Hz requires eco or extreme and a single rate override'}
    $hz=if ($HighRate) {60} elseif ($LowRate -or ($index -eq 2 -and !$MatchCapture)){15}else{30}
    if (($Samples+6+$Warmup)*$hz -gt 2208 -or ($Samples+$Warmup) -gt 55) {throw 'Run would outlast the fixed replay.'}
    $eventName='Local\MYLG_Bench_'+[guid]::NewGuid().ToString('N')
    $stop=[Threading.EventWaitHandle]::new($false,[Threading.EventResetMode]::ManualReset,$eventName)
    $tail=('"{0}" "{1}\pose.avi" {2} {3} {4}' -f $log,$base,$index,$hz,$eventName)
    $job=Start-Job -ArgumentList $desktop,$exe,$tail,$where,$extra,$ver -ScriptBlock {
        param($desktop,$exe,$tail,$where,$extra,$ver)
        $env:MYLG_TEST_ARGS=$extra
        $env:MYLG_COMPACT_FACE=if($ver -in @('compact','d11compact')){'1'}elseif($ver -notin '144','145','146','147','148'){'0'}
        if ($ver -in '144','145','146','147','148') {
            foreach($key in 'MYLG_ORIGINAL_RENDER','MYLG_CAPTURE_COMPAT','MYLG_NO_TRAY','MYLG_COMPACT_FACE','MYLG_CAPTURE_BACKEND') {
                [Environment]::SetEnvironmentVariable($key,$null,'Process')
            }
            if ($ver -notin '146','147','148') { $env:MYLG_CAPTURE_BACKEND='python' }
        }
        $env:OPENCV_OPENCL_RUNTIME='disabled'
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
        if (@($ui).Count -ne 1 -or @($player).Count -ne 1) {throw "Missing or duplicate player or launcher in $where"}
        if ($ver -in '145','146','147','148' -and ($ui.Modules.ModuleName -match '^(PresentationFramework|PresentationCore|wpfgfx|WindowsBase)')) {
            throw 'WPF is still loaded in the tray host.'
        }
        $python=Get-CimInstance Win32_Process -Filter "Name='python.exe'"
        $parents=@($python | Where-Object ParentProcessId -eq $ui.Id | Select-Object -ExpandProperty ProcessId)
        $workers=@($python | Where-Object ParentProcessId -in $parents | Select-Object -ExpandProperty ProcessId)
        if ($ver -in '146','147','148') {
            $native=@(Get-CimInstance Win32_Process -Filter "Name='MYLG Capture.exe'" | Where-Object ParentProcessId -eq $ui.Id)
            if ($parents.Count -or $native.Count -ne 1) {throw 'Missing native sender or unexpected fallback'}
            $capture=Get-Process -Id $native[0].ProcessId
            if ($capture.Path -ne "$where\Tools\MYLG Capture.exe" -or
                !($capture.Modules.ModuleName -contains 'libmediapipe.dll') -or
                ($capture.Modules.ModuleName -match '^(python|cv2|numpy)')) {throw 'Unexpected sender or loaded module'}
        } else {
            if(!$parents.Count) {throw 'Missing capture process'}
            $capture=Get-Process -Id ($parents+$workers)
        }
        $groups=[ordered]@{Launcher=$ui;Player=$player;Capture=$capture}
        Start-Sleep -Seconds $Warmup
        $values=[ordered]@{Round=$round;Mode=$mode;Version=$ver;Hz=$hz;PythonPids=($capture.Id -join '+')}
        if ($Cases -contains '147' -or $Cases -contains '148') {
            # Startup verification only, using the child process handle.
            $values.PlayerPriority=$player.PriorityClass
            $values.CapturePriority=$capture.PriorityClass -join '+'
            $values.RenderPriority=[MylgProcessSample]::RenderClass($player.Handle)
        }
        $pre=@{}
        foreach($k in $groups.Keys) { $pre[$k]=Get-ProcSample $groups[$k] }
        $values.StartQpc=[Diagnostics.Stopwatch]::GetTimestamp()
        $elapsed=[Diagnostics.Stopwatch]::StartNew()
        # Two process snapshots only. No periodic device or sensor queries.
        if ($Workload) { $values.GameRun=& $Workload $Samples }
        else { Start-Sleep -Seconds $Samples }
        $seconds=$elapsed.Elapsed.TotalSeconds
        $values.EndQpc=[Diagnostics.Stopwatch]::GetTimestamp()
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
            $values[$k+'Writes']=$post.Writes-$pre[$k].Writes
            $values[$k+'MCyclesSec']=[Math]::Round(($post.Cycles-$pre[$k].Cycles)/1e6/$seconds,3)
            $cpu+=$use; $ram+=$rss; $commit+=$private
        }
        $values.TotalCPUmsSec=[Math]::Round($cpu,3)
        $values.TotalCPUPercent=[Math]::Round($cpu*0.1/[Environment]::ProcessorCount,3)
        $values.TotalWSMiB=[Math]::Round($ram,2)
        $values.TotalPrivateMiB=[Math]::Round($commit,2)
    } finally {
        [void]$stop.Set()
        $stop.Dispose()
        if(Wait-Job -Job $job -Timeout 16) {Receive-Job -Job $job; Remove-Job -Job $job}
        else {throw "Test host did not exit normally, see $log"}
    }
    $fps=@()
    if ($Cases -contains '147' -or $Cases -contains '148') {
        $ticks=[IO.File]::ReadAllLines("$log.ticks")
        $values.TrayTimerTicks=@($ticks | Where-Object { [long]$_ -ge $values.StartQpc -and [long]$_ -lt $values.EndQpc }).Count
    }
    foreach ($line in Get-Content -LiteralPath $log){
        if ($line -match 'OC test: t=(\S+) fps=(\S+) udp=(\d+)') {
            if ([double]$Matches[1] -gt (3+$Warmup)) {$fps+=[double]$Matches[2]}
            $count=[int]$Matches[3]
        }
        if($line -match 'Exception|SocketError|Shader error'){throw $line}
    }
    if (!$fps.Count -or $count -lt $Samples*$hz*.75) {throw "Check frame rate and packets $log"}
    $logdata=Get-Content -LiteralPath $log -Raw
    if ($ver -in '147','148' -and ($logdata -notmatch 'garment crop: 14 ranges, .*active=True, savedVertices=[1-9]' -or
        $logdata -notmatch 'garment range switches=1\b')) {throw "Unexpected or unstable garment geometry: $log"}
    if ($logdata -notmatch "MYLG 1\.$($version[1])(\.[1-8])? portrait=") {throw "Wrong build $log"}
    if ($ver -in '144','145','146','147','148') {
        # The published v1.4.4 runtime retained its upstream 1.4.3 log string.
        $stamp=if($ver -eq '144'){'1.4.3'}elseif($ver -eq '148'){'1.4.8'}else{'1.4.5'}
        if (!$logdata.Contains("MYLG $stamp portrait=") -or !$logdata.Contains('Direct3D 11.0') -or
            !$logdata.Contains('resolve=center depth=16') -or !$logdata.Contains('kGfxThreadingModeNonThreaded') -or
            !$logdata.Contains('job-worker-count value 1')) {throw "Wrong runtime flags: $log"}
    }
    if ($ver -eq 'original' -and !$logdata.Contains("MYLG 1.4.3 portrait=")) {throw "Expected a 1.4.3 reference: $log"}
    if (!$logdata.Contains("OC mode=$mode size=")) {throw "Wrong camera mode $log"}
    if ($version -eq '14' -and !$logdata.Contains("stock=$($ver -in @('stock','native'))")) {throw "Renderer override failed $log"}
    if ($ver -like "d11*" -and !$logdata.Contains("Direct3D 11.0")) {throw "D3D11 selection failed"}
    $values.FPS=[Math]::Round(($fps|Measure-Object -Average).Average,3)
    $values.Packets=$count
    [pscustomobject]$values
}
foreach($round in 1..$Rounds){
    $modeOrder=$Modes.Clone()
    if(!($round%2)){[array]::Reverse($modeOrder)}
    foreach($mode in $modeOrder){
        [string[]]$versions=$Cases.Clone()
        if(!($round%2)){[array]::Reverse($versions)}
        foreach ($ver in $versions){
            $record=Start-CompareRun $ver $mode $round
            $record | Export-Csv -NoTypeInformation -Append "$dst\$Name.csv"
            $record | Select-Object Round,Mode,Version,FPS,TotalCPUPercent,TotalWSMiB | Format-Table
        }
    }
}


