# Windows PowerShell 5.1. Exercise both scene exports against an unused private folder.
$ErrorActionPreference='Stop'
$live=Split-Path $PSScriptRoot
Add-Type -AssemblyName PresentationFramework
$asm=[Reflection.Assembly]::LoadFile((Resolve-Path "$live/MYLG Launcher.exe").Path)
$scene=$asm.GetType('OCLive.ObsScene')
$root=Join-Path "$live/diagnostics/compare14" ("scene-"+[guid]::NewGuid().ToString("N"))
$null=[IO.Directory]::CreateDirectory("$root/basic/profiles/Video")
[IO.File]::WriteAllText("$root/user.ini","ProfileDir=Video")
[IO.File]::WriteAllText("$root/basic/profiles/Video/basic.ini",("BaseCX=2560{0}BaseCY=1440" -f [Environment]::NewLine))
if(!$scene::Install($root,$false)) {throw 'Standard collection failed'}
$old="$root/basic/scenes/MYLG-Modes.json"
$before=[IO.File]::ReadAllText($old)
if(!$scene::Install($root,$true)) {throw 'Narrow collection failed'}
$next="$root/basic/scenes/MYLG-Narrow.json"
$added=[IO.File]::ReadAllText($next)
if($scene::Install($root,$true) -or $scene::Install($root,$false)){throw 'Duplicate export'}
if([IO.File]::ReadAllText($old) -cne $before -or [IO.File]::ReadAllText($next) -cne $added){throw 'Export overwrote existing data'}
$a=$before|ConvertFrom-Json
$b=$added|ConvertFrom-Json
if ($a.name -eq $b.name -or $a.resolution.x -ne 2560 -or $b.resolution.y -ne 1440) {throw 'Bad name or resolution'}
$srcA=$a.sources[0] | ConvertTo-Json -Depth 20 -Compress
$srcB=$b.sources[0] | ConvertTo-Json -Depth 20 -Compress
if ($srcA -cne $srcB) {throw 'Filter or window settings changed'}
$i=$a.sources[1].settings.items[0]
$j=$b.sources[1].settings.items[0]
if ($i.crop_left -ne 200 -or $i.crop_right -ne 200 -or $j.crop_left -ne 0 -or $j.crop_right -ne 0) {throw 'Incorrect crop'}
$i.crop_left=0
$i.crop_right=0
if (($i|ConvertTo-Json -Depth 10 -Compress) -cne ($j|ConvertTo-Json -Depth 10 -Compress)) {throw 'Layout changed'}
"PASS standard and narrow at 2560x1440. Identical filters and layout, zero narrow crop, repeated exports leave both files intact."
