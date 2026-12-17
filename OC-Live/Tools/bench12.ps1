param([int]$Rounds=2,[string[]]$Modes=@('quality','balanced','eco'),[string]$Name='profile')
$ErrorActionPreference='Stop'
$live=Split-Path $PSScriptRoot
$out=Join-Path $live diagnostics/v12
if(Get-Process MYLG -ErrorAction SilentlyContinue){throw 'Close the existing avatar first.'}
# The archived project stays untouched. Add the identical offscreen draw to a test copy.
$reference=Join-Path $live diagnostics/perf11
if(!(Test-Path -LiteralPath "$reference/Build/Windows/MYLG.exe")){
    $source=(Resolve-Path "$live/../releases/OC-Live-1.1/OC-Live").Path
    if(Test-Path -LiteralPath $reference){throw 'Incomplete reference build. Move diagnostics/perf11 before rebuilding.'}
    [void](New-Item -ItemType Directory -Path $reference)
    foreach($item in 'Packages','ProjectSettings','Assets','Build-Windows.ps1'){
        Copy-Item -LiteralPath "$source/$item" -Destination $reference -Recurse
    }
    Copy-Item "$live/Assets/OCLive/OfflineBenchmark.cs" "$reference/Assets/OCLive"
    & "$reference/Build-Windows.ps1"
}
Add-Type -TypeDefinition @"
using System;
using System.Net.Sockets;
using System.Threading;
public static class RepeatPose {
 public static Thread Send(bool studio) {
  var thread=new Thread(()=> {
   using(var s=new UdpClient()) {
    s.Connect("127.0.0.1",39540);
    var f=new float[studio?22:9];
    var bytes=new byte[4*f.Length];
    var timer=System.Diagnostics.Stopwatch.StartNew();
    for(int i=0;i<180;i++) {
     double t=i/30.0;
     f[0]=(float)Math.Sin(2*t)*12; f[1]=(float)Math.Sin(3*t)*17; f[2]=f[0]*.6f;
     f[3]=f[4]=i%67<3?.92f:0;
     f[5]=(float)Math.Abs(Math.Sin(t*8))*.6f; f[6]=.35f;
     f[7]=f[0]/20; f[8]=-.2f;
     if(studio) {
      f[9]=Math.Max(f[7],0); f[11]=Math.Max(-f[7],0);
      f[14]=.22f; f[15]=.48f; f[18]=.55f;
      f[20]=f[7]; f[21]=f[1]/22;
     }
     Buffer.BlockCopy(f,0,bytes,0,bytes.Length);
     s.Send(bytes,bytes.Length);
     Thread.Sleep(Math.Max(1,(int)((i+1)*1000.0/30-timer.ElapsedMilliseconds)));
    }
   }
  });thread.IsBackground=true;thread.Start();return thread;
 }
}
"@
$all=foreach($round in 1..$Rounds) {
foreach($mode in $Modes){
 $height=@{quality=1080;balanced=720;eco=540}[$mode]
 $versions=if($round%2){'11','12'}else{'12','11'}
 foreach($ver in $versions){
  $dir=if($ver -eq '11'){(Resolve-Path "$live/diagnostics/perf11/Build/Windows").Path}else{"$live/Build/Windows"}
  $log="$out/$Name-$round-$mode-$ver.log"
  $p=Start-Process "$dir/MYLG.exe" -WorkingDirectory $dir -WindowStyle Hidden -ArgumentList "--mode $mode --profile-test --draw-test -screen-width $([int]($height*16/9)) -screen-height $height -logFile $log" -PassThru
  Start-Sleep -Milliseconds 350
  $ready=[Diagnostics.Stopwatch]::StartNew()
  while (!(Test-Path $log) -or !(Select-String -Path $log -Pattern 'OC test: head=')){
    if ($ready.Elapsed.TotalSeconds -gt 20 -or $p.HasExited) {throw 'Startup timeout'}
    Start-Sleep -Milliseconds 30
  }
  $sender=[RepeatPose]::Send($ver -eq '12')
  Start-Sleep -Milliseconds 1400
  $p.Refresh()
  $sw=[Diagnostics.Stopwatch]::StartNew()
  $cpu=$p.TotalProcessorTime.TotalSeconds
  $gpu=Get-Counter "\GPU Engine(pid_$($p.Id)_*engtype_3d)\Utilization Percentage","\GPU Process Memory(pid_$($p.Id)_*)\Dedicated Usage" -MaxSamples 3 -SampleInterval 1 -ErrorAction SilentlyContinue
  $p.Refresh()
  $usage=($p.TotalProcessorTime.TotalSeconds-$cpu)*1000/$sw.Elapsed.TotalSeconds
  $ram=$p.WorkingSet64/1MB
  $samples=$gpu.CounterSamples | Where-Object { $_.InstanceName -like "pid_$($p.Id)_*" }
  $draw=($samples | Where-Object {$_.InstanceName -match 'engtype_3d'}|Measure-Object CookedValue -Average).Average
  $mem=($samples | Where-Object {$_.Path -like '*dedicated usage'}|Measure-Object CookedValue -Average).Average
  if(!$p.WaitForExit(16000)){throw "Player timeout"}
  $sender.Join()
  if (!(Select-String -Path $log -Pattern 'MYLG verified draw') -or (Select-String -Path $log -Pattern 'Exception')){throw "Unverified draw in $log"}
  $line=Get-Content -LiteralPath $log | Where-Object {$_ -match 'fps='} | Select-Object -Last 1
  if($line -notmatch 'fps=(\S+) udp=(\d+)' -or [int]$Matches[2] -lt 140){throw "Unexpected run $line"}
  Write-Host $round $mode $ver $line CPU $usage GPU $draw VRAM ($mem/1MB)
  [pscustomobject]@{Round=$round;Mode=$mode;Version=$ver;FPS=$Matches[1];Packets=$Matches[2];CPUmsPerSec=[math]::Round($usage,2);GPU3D=[math]::Round($draw,3);WorkingMB=[math]::Round($ram,1);VramMB=[math]::Round($mem/1MB,1)}
 }
}
}
$all | Export-Csv "$out/$Name.csv" -NoTypeInformation
$all | Format-Table
