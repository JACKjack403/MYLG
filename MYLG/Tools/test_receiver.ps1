param([switch]$Native)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
Add-Type -Path "$root/Assets/OCLive/EcoReceiver.cs"
$receiver = [OCLive.EcoReceiver]::new(0)
$sender = [Net.Sockets.UdpClient]::new()
try {
    $sender.Connect('127.0.0.1', $receiver.Port)
    $bytes = [byte[]]::new(28)
    $values = [float[]]@(60,-60,0,1,-1,2,0.5)
    [Buffer]::BlockCopy($values,0,$bytes,0,28)
    [void]$sender.Send($bytes,28)
    [void]$sender.Send($bytes,15)
    [BitConverter]::GetBytes([float]::NaN).CopyTo($bytes,0)
    [void]$sender.Send($bytes,28)
    Start-Sleep -Milliseconds 30
    $receiver.Tick(0,2)
    if ($receiver.Frames -ne 1 -or ($receiver.Smooth -join ',') -ne '25,-25,0,1,0,1,0.5') {
        throw 'Invalid packet handling or bounds'
    }
    $receiver.Tick(2,2)
    if ([Math]::Abs($receiver.Smooth[0]) -gt .01) { throw 'Timeout reset failed' }
    'PASS: UDP bounds, malformed packets, NaN and timeout'
    $extended = [byte[]]::new(36)
    $floatData = [float[]]@(0,0,0,0,0,0,0,-2,2)
    [Buffer]::BlockCopy($floatData,0,$extended,0,36)
    [void]$sender.Send($extended,36)
    [BitConverter]::GetBytes([float]::NaN).CopyTo($extended,32)
    [void]$sender.Send($extended,36)
    Start-Sleep -Milliseconds 15
    $receiver.Tick(2.1,1)
    if (!$receiver.Tracking -or $receiver.Frames -ne 2 -or $receiver.GazeX -gt -.99 -or $receiver.GazeY -lt .99) {
        throw 'Signed gaze or malformed packet check failed'
    }
    $floatData[3]=1
    $floatData[7]=1
    [Buffer]::BlockCopy($floatData,0,$extended,0,36)
    [void]$sender.Send($extended,36)
    Start-Sleep -Milliseconds 15
    $receiver.Tick(2.2,1)
    if ($receiver.GazeX -gt -.99) { throw 'Blink changed gaze' }
    $receiver.Tick(2.6,1)
    if ($receiver.Tracking -or [Math]::Abs($receiver.GazeX) -gt .01) { throw 'Gaze timeout' }
    $floatData[3]=0
    [Buffer]::BlockCopy($floatData,0,$extended,0,36)
    [void]$sender.Send($extended,36)
    Start-Sleep -Milliseconds 15
    $receiver.Tick(2.7,1)
    if ($receiver.GazeX -lt .99) { throw 'Reopen' }
    [void]$sender.Send($extended,28)
    Start-Sleep -Milliseconds 15
    $receiver.Tick(2.8,.03)
    if ($receiver.GazeX -ne 0 -or $receiver.GazeY -ne 0) { throw 'Legacy gaze reset' }
    'PASS: 36-byte gaze bounds, blink, timeout, recovery and 28-byte fallback'
    $studio=[byte[]]::new(88)
    $v=[float[]]@(0,0,0,0,0,.5,.1,0,0, 2,-1,.2,.3,.4,.5,.6,.7,.8,.9,1,-2,2)
    [Buffer]::BlockCopy($v,0,$studio,0,88)
    [void]$sender.Send($studio,88)
    [void]$sender.Send($studio,80)
    [BitConverter]::GetBytes([float]::PositiveInfinity).CopyTo($studio,84)
    [void]$sender.Send($studio,88)
    Start-Sleep -Milliseconds 25
    $accepted=$receiver.Frames
    $receiver.Tick(2.85,1)
    if ($receiver.Frames -ne $accepted+1 -or $receiver.Studio[0] -lt .999 -or $receiver.Studio[1] -ne 0 -or $receiver.Studio[11] -gt -.999 -or $receiver.Studio[12] -lt .999) { throw 'Studio bounds or malformed input' }
    [void]$sender.Send($extended,36)
    Start-Sleep -Milliseconds 15
    $receiver.Tick(2.95,1)
    if ($receiver.Studio | Where-Object {[math]::Abs($_) -gt .001}) {throw 'Studio fallback retained values'}
    'PASS: 88-byte studio face, signed lean, 80-byte rejection, infinity and legacy reset'
    $before=$receiver.Frames
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $senderArgs=@(('"' + $PSScriptRoot + '\test_capture.py"'),$receiver.Port,90,'--studio')
    if ($Native) { $senderArgs+='--native' }
    $replay = Start-Process -FilePath "$root/.venv/Scripts/python.exe" -WindowStyle Hidden -PassThru -ArgumentList $senderArgs -RedirectStandardOutput "$root/replay.log" -RedirectStandardError "$root/replay-error.log"
    $hi = $lo = 0
    $last = 0
    while (!$replay.HasExited -and $timer.Elapsed.TotalSeconds -lt 60) {
        $now = $timer.Elapsed.TotalSeconds
        $receiver.Tick(3+$now, $now-$last)
        $last = $now
        $hi = [math]::Max([double]$hi,$receiver.Smooth[2])
        $lo = [math]::Min([double]$lo,$receiver.Smooth[2])
        Start-Sleep -Milliseconds 30
    }
    Get-Content "$root/replay.log"
    "Received=$($receiver.Frames-$before), roll=$lo .. $hi, end=$($receiver.Smooth -join ',')"
    if ($receiver.Studio | Where-Object {[math]::Abs($_) -gt .01}) {throw 'Studio timeout'}
    if ($replay.ExitCode -ne 0 -or ($receiver.Frames-$before) -lt 85 -or $lo -gt -7 -or $hi -lt 7 -or
        ($receiver.Smooth | Where-Object { [math]::Abs($_) -gt .05 })) {
        Get-Content "$root/replay-error.log" -Tail 25
        throw 'Replay failed'
    }
    $backend=if ($Native) {'C++'} else {'Python'}
    "PASS: MediaPipe -> $backend UDP -> C# receiver -> neutral"
} finally {
    $sender.Dispose()
    $receiver.Dispose()
}
