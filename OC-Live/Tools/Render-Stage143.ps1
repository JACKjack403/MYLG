# Re-render the idle loop from the matching Unity build without accessing the camera.
$ErrorActionPreference='Stop'
Push-Location (Split-Path $PSScriptRoot)
try {
    $dir=(Resolve-Path 'Build/Windows').Path
    & ./Tools/Start-IsolatedDesktop13.ps1 -FilePath "$dir\MYLG.exe" -Arguments '--stage-review --full-resolve --no-wind --no-idle --mode quality --narrow -screen-width 992 -screen-height 1080 -logFile stage.log' -WorkingDirectory $dir -TimeoutSeconds 45
    if($LASTEXITCODE){throw 'Stage render failed'}
    $files=foreach($n in 0..14){Get-Item -LiteralPath "$dir\MYLG_Data\Stage-$n.png"}
    if(($files | Get-FileHash | Select-Object -ExpandProperty Hash -Unique).Count -ne 15){throw 'Missing motion frames'}
    $files | Copy-Item -Destination 'Launcher/Stage' -Force
} finally {Pop-Location}
