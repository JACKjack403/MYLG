# Run from the 1.4.3 workspace in PowerShell 7. No webcam or user OBS profile.
param([switch]$SkipWindows,[switch]$SkipStress,[string]$Ffmpeg)
$ErrorActionPreference='Stop'
Push-Location (Split-Path $PSScriptRoot)
try {
if(Get-Process MYLG,Bench13 -ErrorAction SilentlyContinue){throw 'Wait for the running character to exit.'}
[void][IO.Directory]::CreateDirectory((Join-Path (Get-Location) 'diagnostics/v141'))
if(!$SkipWindows) {
$ErrorActionPreference='Stop'
$dir=(Resolve-Path Build/Windows).Path
$diag=(Resolve-Path diagnostics/v141).Path
foreach($name in 'extreme','full-extreme','quality','balanced','eco','narrow-eco') {
 $mode=$name.Split('-')[-1]
 $h=@{extreme=384;quality=1080;balanced=720;eco=540}[$mode]
 $w=if($name -eq 'narrow-eco'){512}elseif($mode -eq 'extreme'){400}else{[int]($h*16/9)}
 $extra=if($name -eq 'narrow-eco'){'--narrow'}elseif($name -eq 'full-extreme'){'--full-resolve'}else{''}
 $log="$diag\window-$name.log"
 & .\Tools\Start-IsolatedDesktop13.ps1 -FilePath "$dir\MYLG.exe" -Arguments "--verify-window $extra --mode $mode --output-fps 60 -screen-width $w -screen-height $h -logFile ""$log""" -WorkingDirectory $dir -TimeoutSeconds 30
 if($LASTEXITCODE -or (Select-String -LiteralPath $log -Pattern 'changedBytes=0 ').Count -ne 3){Get-Content $log -Tail 13;throw "window $name exit $LASTEXITCODE"}
 "PASS $name"
}
}
$ErrorActionPreference='Stop'
$dir=(Resolve-Path Build/Windows).Path
foreach ($scene in 'lighting','motion'){
 $log="$dir\$scene.log"
 & .\Tools\Start-IsolatedDesktop13.ps1 -FilePath "$dir\MYLG.exe" -Arguments "--$scene-review --mode extreme --output-fps 60 -screen-width 400 -screen-height 384 -logFile ""$log""" -WorkingDirectory $dir -TimeoutSeconds 45
 if($LASTEXITCODE){Get-Content $log -Tail 10;throw "$scene exit"}
 Get-Content $log | Select-String -Pattern '^[^ ]*Exception|mode=|portrait=' | Select-Object -First 3
}
& .\.venv\Scripts\python.exe -B Tools/Audit-Framing141.py Build/Windows/MYLG_Data/Motion --csv diagnostics/v141/motion.csv --min-gap 5
if($LASTEXITCODE){throw 'motion edges'}
foreach($i in 0..14){
 if(!(Test-Path -LiteralPath "Launcher/Stage/Stage-$i.png" -PathType Leaf)){throw "Missing launcher animation frame $i"}
}
if(!$SkipStress){
$ErrorActionPreference='Stop'
$dir=(Resolve-Path Build/Windows).Path
foreach($rate in 30,60) {
 $log="$dir\framing$rate.log"
 & .\Tools\Start-IsolatedDesktop13.ps1 -FilePath "$dir\MYLG.exe" -Arguments "--framing-review --mode extreme --output-fps $rate -screen-width 400 -screen-height 384 -logFile ""$log""" -WorkingDirectory $dir -TimeoutSeconds 100
 if($LASTEXITCODE){Get-Content $log -Tail 12;throw "framing exit $rate"}
 $lines=Get-Content $log | Where-Object {$_ -like 'MYLG safe *'}
 if($lines.Count -ne 20*$rate) {Get-Content $log -Tail 5;throw 'Missing frames'}
 "frame,left,right,top,bottom,ortho,x,y",($lines -replace 'MYLG safe ','' -replace ' ',',' -join [Environment]::NewLine) | Set-Content "diagnostics/v141/vertices$rate.csv" -Encoding ascii
 & .\.venv\Scripts\python.exe -B Tools/Audit-Framing141.py "$dir/MYLG_Data/Framing$rate" --csv "diagnostics/v141/gaps$rate.csv" --min-gap 6
 if ($LASTEXITCODE){throw "edge check failed $rate"}
}
}
if ($Ffmpeg) {
 $exe=(Resolve-Path -LiteralPath $Ffmpeg).Path
 & $exe -loglevel error -y -framerate 30 -i "$dir/MYLG_Data/Motion/frame-%03d.png" -frames:v 330 -an -c:v libx264 -threads 2 -crf 14 -pix_fmt yuv420p -movflags +faststart "diagnostics/v141/Extreme.mp4"
 if($LASTEXITCODE){throw 'demo encoding failed'}
}
} finally {Pop-Location}
