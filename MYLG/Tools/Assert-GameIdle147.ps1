# Developer benchmark only. Check at test boundaries, never on a timer.
# A minimized game still counts. No window titles, sensors or GPU APIs.
param([string[]]$AdditionalNames=@())
$known='^(r5apex.*|cs2|Overwatch|TslGame|dota2|cod|bf6|GTA5.*|GenshinImpact|YuanShen|StarRail|ZenlessZoneZero|Cyberpunk2077|eldenring|RainbowSix.*|ForzaHorizon.*|RDR2|Destiny2|Warframe.x64|League of Legends|VALORANT-Win64-Shipping|.*-Win(64|GDK)-Shipping.*)$'
$session=[Diagnostics.Process]::GetCurrentProcess().SessionId
foreach ($p in Get-Process -ErrorAction SilentlyContinue) {
    if ($p.SessionId -ne $session -or $p.ProcessName -in 'MYLG','MYLG Capture','Bench13','Session147','Game14','obs64') {continue}
    if ($p.ProcessName -match $known -or $p.ProcessName -in $AdditionalNames -or
        ($p.WorkingSet64 -gt 300MB -and $p.Path -match '\\(steamapps\\common|Epic Games|XboxGames)\\') -or
        $p.WorkingSet64 -gt 1536MB) {
        throw "Skipping graphics benchmark while a possible game or large application is open ($($p.ProcessName))."
    }
}
