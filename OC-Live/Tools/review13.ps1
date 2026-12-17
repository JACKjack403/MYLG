param([Parameter(Mandatory)][string]$Path, [string[]]$Scenes=@('lighting','studio','motion','expression'),[switch]$Reference)
$ErrorActionPreference='Stop'
$dir=(Resolve-Path -LiteralPath $Path).Path
foreach($scene in $Scenes){
    $mode=@{lighting='quality';studio='balanced';motion='eco';expression='eco'}[$scene]
    $height=@{quality=1080;balanced=720;eco=540}[$mode]
    $log=Join-Path $dir "$scene.log"
    $p=Start-Process -FilePath "$dir\MYLG.exe" -WorkingDirectory $dir -ArgumentList "--$scene-review --mode $mode -screen-width $([int]($height*16/9)) -screen-height $height -logFile `"$log`"" -PassThru -WindowStyle Hidden
    if (!$p.WaitForExit(150000) -or $p.ExitCode -ne 0) { throw "Review failed, see $log" }
    $logLines=Get-Content -LiteralPath $log
    if ($logLines -match 'Exception|Shader is not supported|Failed to create') { throw "Invalid review, see $log" }
    if (!$Reference -and !($logLines -match 'MYLG 1.3 portrait=')) {throw "Wrong test version $log"}
    Write-Output "$scene $mode $($logLines -match 'portrait=')"
}
