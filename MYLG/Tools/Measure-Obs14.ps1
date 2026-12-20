# PS7. -Replay uses the offline 1.3 clip. The optional workload PID is sampled only.
[CmdletBinding()]
param(
    [ValidatePattern('^[A-Za-z0-9_-]+$')][string]$Name='comparison',
    [ValidateSet('quality','balanced','eco','eco-narrow','extreme')][string[]]$Modes=@('balanced','quality','eco'),
    [ValidateSet('reference','standard','narrow','tight')][string[]]$Variants=@('standard','narrow'),
    [ValidateRange(1,20)][int]$Rounds=1,
    [ValidateRange(7,60)][int]$Seconds=12,
    [ValidateRange(2,30)][int]$Warmup=5,
    [ValidateSet(30,60)][int]$OutputFps=60,
    [int]$LoadPid=0,[switch]$Replay,[switch]$PrepareOnly,[switch]$IsolatedDesktop,
    [switch]$Native,[ValidateSet(30,60)][int]$CaptureHz=30,[scriptblock]$Workload
)
$ErrorActionPreference='Stop'
$live=Split-Path $PSScriptRoot
$out=Join-Path $live "diagnostics\v14\obs-$Name"
$portable=Join-Path $live 'diagnostics\obs-portable'
$bin=Join-Path $portable 'bin\64bit'
$helper=Join-Path $PSScriptRoot 'Obs14.py'
$python=Join-Path $live '.venv\Scripts\python.exe'
$pose=Join-Path $live 'diagnostics\compare14\pose.avi'
if (!(Test-Path -LiteralPath $pose)) { $pose=Join-Path $live '..\..\OC-Live\diagnostics\compare13\pose.avi' }
if ($PrepareOnly) {
    & $python -B $helper stage
    if ($LASTEXITCODE) { throw 'Could not stage portable test binaries' }
    return
}
if ($OutputFps -eq 30 -and $Modes -contains 'quality') { throw 'Quality requires 60 FPS' }
if ($Native) { $Replay=$true }
if ($Replay -and ($Warmup+$Seconds+12)*$CaptureHz -gt 2208) { throw 'Replay clip too short for this capture rate' }
if ($Warmup+$Seconds -gt 60) { throw 'Run would outlast the fixed replay or player timeout' }
if ($Replay -and !(Test-Path -LiteralPath $pose)) { throw "Missing $pose" }
if (Test-Path -LiteralPath $out) {throw "Use a fresh -Name. Results already exist in $out"}
if ($IsolatedDesktop) {
    if ($Workload) { throw 'The synchronized workload requires the current desktop.' }
    $invoke=@{Name=$Name;Modes=$Modes;Variants=$Variants;Rounds=$Rounds;Seconds=$Seconds;
              Warmup=$Warmup;OutputFps=$OutputFps;LoadPid=$LoadPid;Replay=[bool]$Replay;
              Native=[bool]$Native;CaptureHz=$CaptureHz}
    $encoded=[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes(($invoke|ConvertTo-Json -Compress)))
    $code='$ErrorActionPreference="Stop"; $p=[Text.Encoding]::UTF8.GetString([Convert]::FromBase64String("'+$encoded+'"))|ConvertFrom-Json -AsHashtable; try { & .\Tools\Measure-Obs14.ps1 @p } catch { [IO.File]::WriteAllText((Join-Path $PWD "diagnostics\v14\obs-$($p.Name)-error.txt"),($_|Out-String)+$_.ScriptStackTrace); exit 1 }'
    $command=[Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($code))
    & "$PSScriptRoot\Start-IsolatedDesktop13.ps1" -FilePath "$PSHOME\pwsh.exe" -WorkingDirectory $live -Arguments "-NoProfile -EncodedCommand $command" -TimeoutSeconds ($Rounds*$Modes.Count*$Variants.Count*($Warmup+$Seconds+75)+30)
    if ($LASTEXITCODE) {throw "Isolated test exited $LASTEXITCODE. Check $out-error.txt"}
    Import-Csv -LiteralPath "$out\results.csv"
    return
}
if (Get-Process -Name MYLG,Bench13,r5apex*,obs64 -ErrorAction SilentlyContinue) {throw 'Close the previous avatar before testing'}
if ($Native -and !('OCLive.GameScheduling' -as [type])) { Add-Type -Path "$live\Launcher\GameScheduling.cs" }
if (Get-Process -Name obs64 -ErrorAction SilentlyContinue | Where-Object Path -eq "$bin\obs64.exe") {throw 'Private fixture is already running'}
$port=[Net.Sockets.UdpClient]::new([Net.IPEndPoint]::new([Net.IPAddress]::Loopback,39540))
$port.Dispose()
[void](New-Item -ItemType Directory -Path $out)
if (-not ('Obs14Window' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class Obs14Window {
    delegate bool EnumProc(IntPtr w, IntPtr state);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc proc, IntPtr state);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr w,out uint pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr w,StringBuilder b,int n);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int metric);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr w,IntPtr after,int x,int y,int cx,int cy,uint flags);
    public static bool Park(int pid) {
        bool parked=false;
        EnumWindows(delegate(IntPtr w,IntPtr state){
            uint owner;
            GetWindowThreadProcessId(w,out owner);
            if (owner!=pid) return true;
            var b=new StringBuilder(100);
            GetClassName(w,b,b.Capacity);
            if (b.ToString()!="UnityWndClass") return true;
            parked=SetWindowPos(w,new IntPtr(1),GetSystemMetrics(76)+GetSystemMetrics(78)-1,
                                GetSystemMetrics(77)+GetSystemMetrics(79)-1,0,0,0x4051);
            return !parked;
        },IntPtr.Zero);
        return parked;
    }
}
'@
}
function Wait-Obs14([Diagnostics.Process]$Process,[scriptblock]$Condition,[int]$Limit,[string]$Failure) {
    $watch=[Diagnostics.Stopwatch]::StartNew()
    do {
        if ($Process.HasExited) {throw "$Failure. PID $($Process.Id) exited with $($Process.ExitCode)"}
        if (& $Condition) {return}
        Start-Sleep -Milliseconds 100
    } while ($watch.Elapsed.TotalSeconds -lt $Limit)
    throw $Failure
}
function Get-Obs14Sample($Processes) {
    $cpu=$working=$commit=0.0
    foreach ($p in $Processes) {
        $p.Refresh()
        if ($p.HasExited) {throw "PID $($p.Id) exited during measurement"}
        $cpu+=$p.TotalProcessorTime.TotalMilliseconds
        $working+=$p.WorkingSet64
        $commit+=$p.PrivateMemorySize64
    }
    [pscustomobject]@{Cpu=$cpu;WS=$working/1MB;Private=$commit/1MB}
}
function Measure-Obs14Pair([string]$Mode,[string]$Variant,[int]$Round) {
    & "$PSScriptRoot\Assert-GameIdle147.ps1"
    if (Get-Process obs64 -ErrorAction Ignore) { throw 'OBS is already in use' }
    if ($Mode -eq 'eco-narrow') { $Mode='eco'; $Variant='narrow' }
    if ($Mode -eq 'extreme' -and $Variant -ne 'standard') { throw 'Extreme has a single window' }
    $build=if ($Variant -eq 'reference') {Join-Path $live 'diagnostics\compare14\load13'} else {$live}
    $unity=Join-Path $build 'Build\Windows'
    $worker=Join-Path $build '.venv\Scripts\python.exe'
    foreach ($required in "$unity\MYLG.exe",$worker,"$build\Tools\capture.py") {
        if (!(Test-Path -LiteralPath $required -PathType Leaf)) {throw "Missing runtime $required"}
    }
    $dir=Join-Path $out "$Round-$Mode-$Variant"
    [void](New-Item -ItemType Directory -Path $dir)
    $h=@{quality=1080;balanced=720;eco=540;extreme=384}[$Mode]
    $w=if ($Mode -eq 'extreme'){400} elseif($Variant -eq 'tight'){@{quality=952;balanced=634;eco=476}[$Mode]} elseif($Variant -eq 'narrow'){@{quality=992;balanced=672;eco=512}[$Mode]}else{[int]($h*16/9)}
    $size="$($w)x$h"
    & $python -B $helper setup $dir $w $h $Seconds $Warmup
    if ($LASTEXITCODE) {throw 'Portable configuration failed'}
    $flags="--test --mode $Mode --output-fps $OutputFps -screen-fullscreen 0 -screen-width $w -screen-height $h -logFile ""$dir\player.log"""
    if ($Variant -eq 'tight') { $flags+=' --tight' }
    if ($Variant -eq 'narrow') { $flags+=' --narrow' }
    if ($Native) {
        $worker=Join-Path $build 'Tools\MYLG Capture.exe'
        $flags+=' --capture-feedback -force-d3d11 -force-gfx-st -job-worker-count 1'
    }
    $player=$obsProc=$sender=$null
    $result=[ordered]@{Round=$Round;Mode=$Mode;Variant=$Variant;Width=$w;Height=$h;TargetFPS=$OutputFps;Replay=[bool]$Replay}
    try {
        $player=Start-Process -FilePath "$unity\MYLG.exe" -WorkingDirectory $unity -ArgumentList $flags -WindowStyle Hidden -PassThru
        Wait-Obs14 $player { (Test-Path "$dir\player.log") -and (Select-String -LiteralPath "$dir\player.log" -Pattern 'OC test: head=') -and [Obs14Window]::Park($player.Id) } 22 "Missing player window $dir"
        $sendArgs=if ($Native) {
            "--video ""$pose"" --studio --hz $CaptureHz --watch-pid $($player.Id) --profile ""$dir\bench.json"""
        } elseif ($Replay) {
            "-B -u ""$build\Tools\capture.py"" --video ""$pose"" --studio --hz $CaptureHz --watch-pid $($player.Id)"
        } else { "-B -u ""$helper"" drive $($player.Id)" }
        $sender=Start-Process -FilePath $worker -WorkingDirectory $build -ArgumentList $sendArgs -WindowStyle Hidden -PassThru -RedirectStandardOutput "$dir\input.log" -RedirectStandardError "$dir\input-error.log"
        # Both staged versions starting with 1.4.7 use GameScheduling.
        if ($Native -and ($Variant -ne 'reference' -or (Test-Path "$build\Launcher\GameScheduling.cs"))) {
            [OCLive.GameScheduling]::Apply($sender,$false)
            [OCLive.GameScheduling]::Apply($player,$true)
        }
        Wait-Obs14 $sender { Select-String -LiteralPath "$dir\player.log" -Pattern "fps=\S+ udp=[1-9]\d* size=$size" } 12 "Incorrect dimensions or missing packets $dir"
        $groups=[ordered]@{Player=$player}
        if ($Native) {
            $groups.Capture=$sender
            $result.Renderer=(Select-String -LiteralPath "$dir\player.log" -Pattern 'Renderer: (.+)').Matches.Groups[1].Value
        } elseif ($Replay) {
            $childIds=@(Get-CimInstance -ClassName Win32_Process -Filter "ParentProcessId=$($sender.Id) AND Name='python.exe'" | Select-Object -ExpandProperty ProcessId)
            $groups.Capture=Get-Process -Id (@($sender.Id)+$childIds)
        }
        if ($LoadPid) { $groups.Load=Get-Process -Id $LoadPid }
        $targets=@(Get-Process -Name MYLG -ErrorAction SilentlyContinue)
        if ($targets.Count -ne 1 -or $targets[0].Id -ne $player.Id) { throw 'Ambiguous MYLG capture target' }
        $obsProc=Start-Process -FilePath "$bin\obs64.exe" -WorkingDirectory $bin -ArgumentList '--multi --portable --disable-updater --disable-shutdown-check --only-bundled-plugins --profile Obs14 --collection Obs14' -WindowStyle Hidden -PassThru
        $groups.OBS=$obsProc
        Wait-Obs14 $obsProc {
            if (Test-Path "$dir\invalid-window.txt") {throw "Missing WGC frame or wrong dimensions $dir\invalid-window.txt"}
            (Test-Path "$dir\started.txt") -and (Get-Item "$dir\started.txt").Length -gt 0
        } ($Warmup+20) "Recording never started $dir"
        if ((Get-Content "$dir\started.txt" -Raw) -ne $size) { throw "Incorrect WGC size in $dir\started.txt" }
        $priorFPS=@(Select-String -LiteralPath "$dir\player.log" -Pattern 'OC test: t=').Count
        $before=@{}
        foreach ($k in $groups.Keys){$before[$k]=Get-Obs14Sample $groups[$k]}
        $result.StartQpc=[Diagnostics.Stopwatch]::GetTimestamp()
        $result.start_unix_ms=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
        $timer=[Diagnostics.Stopwatch]::StartNew()
        if ($Workload) { $result.GameRun=& $Workload }
        else { Start-Sleep -Seconds ($Seconds-2) }
        $duration=$timer.Elapsed.TotalSeconds
        $result.EndQpc=[Diagnostics.Stopwatch]::GetTimestamp()
        $result.end_unix_ms=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
        if ((Test-Path "$dir\ending.txt") -or $duration -lt $Seconds-4) {throw "Measurement not within active recording $dir"}
        $result.Seconds=[Math]::Round($duration,3)
        foreach ($k in $groups.Keys) {
            $after=Get-Obs14Sample $groups[$k]
            $result[$k+'Pids']=$groups[$k].Id -join '+'
            $result[$k+'CPUmsSec']=[Math]::Round(($after.Cpu-$before[$k].Cpu)/$duration,3)
            $result[$k+'WSMiB']=[Math]::Round(($after.WS+$before[$k].WS)/2,2)
            $result[$k+'PrivateMiB']=[Math]::Round(($after.Private+$before[$k].Private)/2,2)
        }
        $log=(Get-ChildItem -LiteralPath "$portable\config\obs-studio\logs" -Filter '*.txt' | Sort-Object LastWriteTime | Select-Object -Last 1).FullName
        Wait-Obs14 $obsProc { Select-String -LiteralPath $log -Pattern '==== Recording Stop' } 15 "Recording did not stop $dir"
        $lastFPS=@(Select-String -LiteralPath "$dir\player.log" -Pattern 'OC test: t=').Count
    } finally {
        # Only close the exact processes started here. Never stop the optional load.
        foreach ($app in $obsProc,$player,$sender) {
            if (!$app) {continue}
            if (!$app.HasExited) {
                if ($app -ne $sender) { $app.Refresh(); [void]$app.CloseMainWindow() }
                if (!$app.WaitForExit(4000)) { $app.Kill(); [void]$app.WaitForExit(2500) }
            }
            if ($app -eq $player) { $result.PlayerExitCode=$app.ExitCode }
            $app.Dispose()
        }
        if ($obsProc -and (Test-Path "$portable\config\obs-studio\logs")) {
            $log=Get-ChildItem -LiteralPath "$portable\config\obs-studio\logs" -Filter '*.txt' | Sort-Object LastWriteTime | Select-Object -Last 1
            if ($log) { Copy-Item -LiteralPath $log.FullName -Destination "$dir\obs.log" }
        }
    }
    if ($result.PlayerExitCode -ne 0) {throw "Player exit failure in $dir, code $($result.PlayerExitCode)"}
    if ($Native -and $Variant -ne 'reference' -and
        !(Select-String -LiteralPath "$dir\player.log" -Pattern 'garment crop: 14 ranges, .*active=True, savedVertices=[1-9]')) {
        throw "Missing candidate Unity optimization in $dir"
    }
    & $python -B $helper verify $dir $w $h $Seconds
    if ($LASTEXITCODE) {throw "Video validation failed $dir"}
    $video=Get-Content -LiteralPath "$dir\video.json" -Raw | ConvertFrom-Json -AsHashtable
    foreach ($key in $video.Keys) {$result[$key]=$video[$key]}
    $fps=@();$packets=@();$times=@()
    foreach ($line in Get-Content -LiteralPath "$dir\player.log") {
        if ($line -match 'Exception|Shader error|SocketError'){throw $line}
        if ($line -match 'OC test: t=(\S+) fps=(\S+) udp=(\d+) size=(\d+x\d+)') {
            if ($Matches[4] -ne $size) {throw "Unexpected player output $line"}
            $times+=[double]$Matches[1];$fps+=[double]$Matches[2]; $packets+=[int]$Matches[3]
        }
    }
    if ($priorFPS -lt 1 -or $lastFPS -le $priorFPS) {throw "Missing FPS log during recording $dir"}
    $result.LogicalProcessors=[Environment]::ProcessorCount
    $result.Packets=$packets[$lastFPS-1]-$packets[$priorFPS-1]
    $result.PacketHz=[math]::Round($result.Packets/($times[$lastFPS-1]-$times[$priorFPS-1]),3)
    $minimumHz=if ($Replay){0.95*$CaptureHz}else{20}
    if ($result.PacketHz -lt $minimumHz) {throw "Missing motion records $dir"}
    $result.PlayerFPS=[math]::Round(($fps[$priorFPS..($lastFPS-1)]|Measure-Object -Average).Average,3)
    [pscustomobject]$result
}
foreach ($round in 1..$Rounds) {
    $order=$Variants.Clone()
    if (!($round%2)) { [array]::Reverse($order) }
    $modeOrder=$Modes.Clone()
    if (!($round%2)) { [array]::Reverse($modeOrder) }
    foreach ($mode in $modeOrder) {
        foreach ($variant in $order) {
            $entry=Measure-Obs14Pair $mode $variant $round
            $entry | Export-Csv -LiteralPath "$out\results.csv" -Append -NoTypeInformation
            $entry | Select-Object Round,Mode,Variant,PlayerFPS,PlayerCPUmsSec,OBSCPUmsSec,RenderLag,EncodeLag,VisibleSamples,HeadRangePx
        }
    }
}

