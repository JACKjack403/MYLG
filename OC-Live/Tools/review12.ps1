param([string[]]$revs=@('studio'),[string]$extra='', [int]$height=540)
$ErrorActionPreference='Stop'
$build=(Resolve-Path OC-Live/Build/Windows).Path
foreach($rev in $revs){
$mode=if($height -eq 720){'balanced'}elseif($height -eq 1080){'quality'}else{'eco'}
$p=Start-Process -FilePath "$build\MYLG.exe" -WorkingDirectory $build -ArgumentList "--$rev-review --mode $mode -screen-width $([int]($height*16/9)) -screen-height $height $extra -logFile $rev.log" -WindowStyle Hidden -PassThru
if(!$p.WaitForExit(95000)){throw "Review did not exit $($p.Id)"}
Get-Content "$build/$rev.log" -Tail 10
if($p.ExitCode -or (Select-String -Path "$build/$rev.log" -Pattern 'Exception|Shader error|not supported')){throw "Error in $rev"}
}
