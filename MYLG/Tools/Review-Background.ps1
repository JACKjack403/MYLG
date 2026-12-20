# Use a separate copy of each player. Reviews write PNG frames into MYLG_Data.
param([Parameter(Mandatory)][string]$Path, [switch]$WindowsOnly)
$ErrorActionPreference='Stop'
$dir=(Resolve-Path -LiteralPath $Path).Path
$isolate=Join-Path $PSScriptRoot 'Start-IsolatedDesktop13.ps1'
$scenes=if ($WindowsOnly) { @('quality','balanced','eco','extreme','narrow-balanced','tight-quality','tight-balanced','tight-eco') }
        else { @('lighting','studio','motion','expression','framing') }
foreach ($scene in $scenes) {
    & "$PSScriptRoot\Assert-GameIdle147.ps1"
    $mode=if ($WindowsOnly){ $scene.Split('-')[-1] } else {
        @{lighting='quality';studio='balanced';motion='eco';expression='eco';framing='extreme'}[$scene]
    }
    $height=@{quality=1080;balanced=720;eco=540;extreme=384}[$mode]
    $width=if ($scene -like 'tight-*'){@{quality=952;balanced=634;eco=476}[$mode]} elseif ($scene -eq 'narrow-balanced'){672} elseif ($mode -eq 'extreme'){400} else {[int]($height*16/9)}
    $extra=if (!$WindowsOnly){"--$scene-review"} elseif ($scene -like 'tight-*'){'--verify-window --tight'} elseif ($scene -like 'narrow-*'){'--verify-window --narrow'} else {'--verify-window'}
    $log=Join-Path $dir "$scene.log"
    if (Test-Path -LiteralPath $log) { throw "Use a clean review copy to avoid stale results: $log" }
    $tail='--mode {0} {1} -force-d3d11 -force-gfx-st -job-worker-count 1 -screen-fullscreen 0 -screen-width {2} -screen-height {3} -logFile "{4}"' -f $mode,$extra,$width,$height,$log
    & $isolate -FilePath "$dir\MYLG.exe" -WorkingDirectory $dir -Arguments $tail -TimeoutSeconds 180
    $code=$LASTEXITCODE
    $lines=Get-Content -LiteralPath $log
    if ($code -or ($lines -match 'Exception|Shader is not supported|Failed to create|Insufficient hair clearance') -or
        !($lines -match "OC mode=$mode size=$($width)x$height ") -or !($lines -match 'Direct3D 11\.0') -or
        !($lines -match 'portrait=.*resolve=center depth=16')) {throw "Invalid review ($code), see $log"}
    if ($WindowsOnly -and ($lines -match 'MYLG window check .*changedBytes=0 ').Count -ne 3) {throw "Window mismatch: $log"}
    if ($scene -eq 'framing' -and ($lines -match '^MYLG safe ').Count -ne 600) {throw "Incomplete framing review: $log"}
    Write-Output "PASS $scene $mode $($lines -match 'portrait=')"
}
