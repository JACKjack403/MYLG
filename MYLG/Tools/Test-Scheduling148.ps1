# One thread-state check per replay after the first real motion packet.
# No camera, personal settings, global scheduling changes or GPU queries.
param([string]$Runtime=(Split-Path $PSScriptRoot))
$ErrorActionPreference='Stop'
$clip=(Resolve-Path "$PSScriptRoot\..\diagnostics\compare14\pose.avi").Path
$exe=(Resolve-Path "$Runtime\Tools\MYLG Capture.exe").Path
foreach ($case in 'default','standard','original') {
    & "$PSScriptRoot\Assert-GameIdle147.ps1"
    $sink=[Net.Sockets.UdpClient]::new([Net.IPEndPoint]::new([Net.IPAddress]::Loopback,0))
    $child=$null
    try {
        $port=$sink.Client.LocalEndPoint.Port
        $psi=[Diagnostics.ProcessStartInfo]::new($exe,"--video ""$clip"" --studio --hz 60 --stop-on-eof --port $port")
        $psi.UseShellExecute=$false
        $psi.CreateNoWindow=$true
        $psi.RedirectStandardInput=$true
        foreach ($key in 'MYLG_GAME_PRIORITY','MYLG_ORIGINAL_RENDER') { $psi.EnvironmentVariables.Remove($key) }
        if ($case -eq 'standard') { $psi.EnvironmentVariables['MYLG_GAME_PRIORITY']='0' }
        if ($case -eq 'original') { $psi.EnvironmentVariables['MYLG_ORIGINAL_RENDER']='1' }
        $child=[Diagnostics.Process]::Start($psi)
        $packet=$sink.ReceiveAsync()
        if (!$packet.Wait(12000) -or $packet.Result.Buffer.Length -ne 88) {throw "Missing motion packet for $case"}
        $main=$child.Threads | Sort-Object StartTime | Select-Object -First 1
        $boost=$main.PriorityBoostEnabled
        if ($boost -ne ($case -ne 'default')) {throw "Unexpected priority boost for $case ($boost)"}
        Write-Output "PASS $case inference thread boost enabled=$boost"
    } finally {
        $sink.Dispose()
        if ($child) {
            $child.StandardInput.Close()
            if (!$child.WaitForExit(5000)) { $child.Kill() }
            $child.Dispose()
        }
    }
}
