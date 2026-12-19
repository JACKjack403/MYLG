# Reuse the published 1.4.4 Windows player for a script-only change.
# For assets, scenes, serialized fields or build settings use Build-Windows.ps1.
param([string]$EditorData='D:\Unity\6000.3.30f1\Editor\Data')
$ErrorActionPreference='Stop'
$app=Split-Path $PSScriptRoot
$data=Join-Path $app 'Build\Windows\MYLG_Data'
$managed=Join-Path $data 'Managed'
$out=Join-Path $app 'Build\Roslyn'
$assets=@{
    'level0'='F03C37FC4745FAB1BA2276F7E7DBC52E3408AFD4F61A0C0D5CF4C2E783F7DD40'
    'sharedassets0.assets'='CDB909EE3E73E0883E400BA120CAD2503F505924312647A73C02106D8B102E71'
}
foreach($name in $assets.Keys){
    if((Get-FileHash -LiteralPath "$data\$name").Hash -ne $assets[$name]){
        throw "Unexpected player data $name. Use a copy of 1.4.4 or rebuild with the editor."
    }
}
if(Get-Process -Name MYLG -ErrorAction SilentlyContinue | Where-Object Path -eq "$app\Build\Windows\MYLG.exe"){
    throw "Exit this copy of the player before rebuilding."
}
[void][IO.Directory]::CreateDirectory($out)
$refs=Get-ChildItem "$managed\*.dll" -File | Where-Object Name -ne 'Assembly-CSharp.dll' |
    ForEach-Object { '/reference:'+$_.FullName }
$sources=Get-ChildItem "$app\Assets\OCLive\*.cs" -File | Select-Object -ExpandProperty FullName
& "$EditorData\NetCoreRuntime\dotnet.exe" "$EditorData\DotNetSdkRoslyn\csc.dll" /nologo /noconfig /nostdlib+ /target:library /optimize+ /deterministic+ /codepage:65001 "/out:$out\Assembly-CSharp.dll" @refs @sources
if($LASTEXITCODE){throw 'Player script build failed'}
Copy-Item -LiteralPath "$out\Assembly-CSharp.dll" -Destination $managed -Force
Get-FileHash -LiteralPath "$managed\Assembly-CSharp.dll"
