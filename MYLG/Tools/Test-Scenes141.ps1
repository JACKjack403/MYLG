# Windows PowerShell 5.1 -STA. No player, OBS, camera, or user preferences.
# Use -Stage after Build-Launcher.ps1 -Stage to check the candidate executable.
param([switch]$Stage)
$ErrorActionPreference='Stop'
$live=Split-Path $PSScriptRoot
$exe=if($Stage){'MYLG Launcher.next.exe'}else{'MYLG Launcher.exe'}
Add-Type -AssemblyName PresentationFramework
$asm=[Reflection.Assembly]::LoadFile((Resolve-Path -LiteralPath (Join-Path $live $exe)).Path)
if ($asm.GetName().Version -ne [Version]'1.4.8.0'){throw 'Build the 1.4.8 launcher first'}
$scene=$asm.GetType('OCLive.ObsScene')
$program=$asm.GetType('OCLive.Program')
$modes=$asm.GetType('OCLive.PerformanceMode')
$extreme=$modes::Extreme
$flags=[Reflection.BindingFlags]'Instance,NonPublic'
$load=$program.GetMethod('ReadPreferences',$flags)
$save=$program.GetMethod('WritePreferences',$flags)
$arguments=$program.GetMethod('PlayerArgs',$flags)
$expectName='MYLG '+[char]0x6781+[char]0x9650
$parent=[IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$testName='MYLG-scenes141-'+[guid]::NewGuid().ToString('N')
$root=Join-Path $parent $testName
$null=New-Item -ItemType Directory -Path $root
function New-ReviewLauncher {
    [Activator]::CreateInstance($program,$flags,$null,@($true),$null)
}
function Get-FrameHash([Windows.Media.Imaging.BitmapSource]$Image) {
    $format=[Windows.Media.PixelFormats]::Pbgra32
    if($Image.Format -ne $format){
        $Image=[Windows.Media.Imaging.FormatConvertedBitmap]::new($Image,$format,$null,0)
    }
    $bytes=[byte[]]::new($Image.PixelWidth*$Image.PixelHeight*4)
    $Image.CopyPixels($bytes,$Image.PixelWidth*4,0)
    $stream=[IO.MemoryStream]::new($bytes)
    try { (Get-FileHash -InputStream $stream).Hash } finally { $stream.Dispose() }
}
function Test-SceneGeometry([string]$Dir,[int]$Width,[int]$Height) {
    $null=[IO.Directory]::CreateDirectory("$Dir/basic/profiles/Video")
    [IO.File]::WriteAllText("$Dir/user.ini","ProfileDir=Video")
    [IO.File]::WriteAllText("$Dir/basic/profiles/Video/basic.ini",("BaseCX=$Width{0}BaseCY=$Height" -f [Environment]::NewLine))
    if(!$scene::Install($Dir,$false)){throw 'Standard scene export failed'}
    $standard="$Dir/basic/scenes/MYLG-Modes.json"
    $standardJson=[IO.File]::ReadAllText($standard)
    if(!$scene::Install($Dir,$true)){throw 'Narrow scene export failed'}
    $narrow="$Dir/basic/scenes/MYLG-Narrow.json"
    $narrowJson=[IO.File]::ReadAllText($narrow)
    if(!$scene::Install($Dir,$false,$false,$true) -or $scene::Install($Dir,$false,$false,$true)){throw 'Tight scene export failed'}
    $tight=[IO.File]::ReadAllText("$Dir/basic/scenes/MYLG-Tight.json")|ConvertFrom-Json
    if(!$scene::Install($Dir,$false,$true)){throw 'Extreme scene export failed'}
    $closeup="$Dir/basic/scenes/MYLG-Extreme.json"
    $closeupJson=[IO.File]::ReadAllText($closeup)
    if($scene::Install($Dir,$true,$true) -or $scene::Install($Dir,$true) -or $scene::Install($Dir,$false)){
        throw 'Duplicate scene export'
    }
    if([IO.File]::ReadAllText($standard) -cne $standardJson -or [IO.File]::ReadAllText($narrow) -cne $narrowJson -or
       [IO.File]::ReadAllText($closeup) -cne $closeupJson){throw 'Existing scene data changed'}
    $a=$standardJson|ConvertFrom-Json
    $b=$narrowJson|ConvertFrom-Json
    $c=$closeupJson|ConvertFrom-Json
    if ($a.name -ne 'MYLG' -or $b.name -eq $a.name -or $c.name -ne $expectName -or $b.name -eq $c.name){
        throw 'Incorrect collection names'
    }
    if ($tight.name -in $a.name,$b.name,$c.name -or
        ($tight.sources|ConvertTo-Json -Depth 20 -Compress) -cne ($b.sources|ConvertTo-Json -Depth 20 -Compress)){throw 'Unexpected tight scene layout'}
    foreach($collection in $a,$b,$c,$tight){
        if($collection.resolution.x -ne $Width -or $collection.resolution.y -ne $Height){throw 'Unexpected canvas'}
        if (($collection.sources[0]|ConvertTo-Json -Depth 20 -Compress) -cne ($a.sources[0]|ConvertTo-Json -Depth 20 -Compress)){
            throw 'Window or filters changed'
        }
    }
    $i=$a.sources[1].settings.items[0]
    $j=$b.sources[1].settings.items[0]
    $k=$c.sources[1].settings.items[0]
    if ($i.crop_left -ne 200 -or $i.crop_right -ne 200 -or $j.crop_left -ne 0 -or $j.crop_right -ne 0){
        throw 'Incorrect legacy crop'
    }
    $i.crop_left=0
    $i.crop_right=0
    if (($i|ConvertTo-Json -Depth 10 -Compress) -cne ($j|ConvertTo-Json -Depth 10 -Compress)){throw 'Legacy layout changed'}
    foreach ($side in 'left','right','top','bottom'){
        if ($k.("crop_"+$side) -ne 0){throw "Unexpected extreme $side crop"}
    }
    $ew=$extreme.WindowWidth($false)
    $eh=$extreme.Height
    $scale=[math]::Min(1.0,[math]::Min($Width/$ew,$Height/$eh))
    if ($k.bounds_type -ne 2 -or $k.align -ne 5 -or $k.bounds.x -ne $ew*$scale -or $k.bounds.y -ne $eh*$scale -or
        $k.pos.x -ne ($Width-$k.bounds.x)/2 -or $k.pos.y -ne $Height-$k.bounds.y) {throw 'Incorrect extreme framing'}
    "PASS $Width x $($Height): four independent scenes, original filters, no extreme crop, centered $($k.bounds.x) x $($k.bounds.y)"
}
try {
    Test-SceneGeometry "$root/full" 2560 1440
    Test-SceneGeometry "$root/small" 320 180
    $file="$root/Launcher.ini"
    $legacy=@{'Launcher.ini'='2,Q2FtZXJh,60,20'; 'Launcher.fps'='60,30,60,60'; 'Launcher.source14'='narrow'}
    foreach ($entry in $legacy.GetEnumerator()) {[IO.File]::WriteAllText((Join-Path $root $entry.Key),$entry.Value)}
    $ui=New-ReviewLauncher
    $load.Invoke($ui,@($file))
    $a=$program.GetField('rates',$flags).GetValue($ui)
    $b=$program.GetField('outputs',$flags).GetValue($ui)
    if (($a -join ',') -ne '60,60,60,30' -or ($b -join ',') -ne '60,30,60,30' -or
        $arguments.Invoke($ui,$null) -notmatch '--mode eco .* --narrow'){throw '1.4 preference migration failed'}
    $win=$program.GetField('win',$flags).GetValue($ui)
    $select=$program.GetMethod('SelectMode',$flags)
    function Invoke-LauncherButton($control) {
        if (!$control.IsEnabled) {throw 'Disabled control'}
        $control.RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Button]::ClickEvent))
    }
    $select.Invoke($ui,@([int]3))
    $loop=$program.GetField('loop',$flags).GetValue($ui)
    $expected=@{}
    foreach ($n in 0..14) {
        $fileImage=Join-Path $live "Launcher/Stage/Stage-$n.png"
        # The original launcher decodes each PNG at this height. Compare pixels
        # after WPF conversion so the same test covers legacy and packed builds.
        $stream=[IO.File]::OpenRead($fileImage)
        try {
            $png=[Windows.Media.Imaging.BitmapImage]::new()
            $png.BeginInit()
            $png.CacheOption=[Windows.Media.Imaging.BitmapCacheOption]::OnLoad
            $png.DecodePixelHeight=800
            $png.StreamSource=$stream
            $png.EndInit()
            $expected[$n]=Get-FrameHash $png
        } finally { $stream.Dispose() }
    }
    foreach($n in ((0..14)+(14..0)+@(11,13,14,13,12,11,0,5))){
        $loop.Show([int]$n)
        $hero=$win.FindName('Hero').Source
        if($hero.PixelHeight -ne 800 -or (Get-FrameHash $hero) -ne $expected[$n]){
            throw "Displayed frame $n changed"
        }
    }
    if($win.FindName('Hero').Height -ne 850){throw 'Unexpected close-up size'}
    $select.Invoke($ui,@([int]2))
    if($win.FindName('Hero').Height -ne 710){throw 'Portrait not restored'}
    'PASS all 15 frames and portrait sizing'
    $rows=$win.FindName('Rows').Children
    foreach($mode in 2,3){
        $select.Invoke($ui,@([int]$mode))
        Invoke-LauncherButton $win.FindName('Obs')
        if($mode -eq 2){
            foreach($i in 0,2,1){
                Invoke-LauncherButton $rows[$i]
                if ($i -eq 2) {
                    $save.Invoke($ui,@($file))
                    $tightUI=New-ReviewLauncher
                    $load.Invoke($tightUI,@($file))
                    if ($arguments.Invoke($tightUI,$null) -notmatch '-screen-width 476 -screen-height 540 .* --tight'){throw 'Tight preference lost'}
                }
                $save.Invoke($ui,@($file))
                if($rows[$rows.Count-1].Name -ne 'ImportObs'){throw 'Missing import action'}
                Invoke-LauncherButton $rows[$rows.Count-1]
            }
        } else {
            if($rows.Count -ne 3 -or !$rows[1].Text.Contains($expectName)){throw 'Wrong fixed scene'}
            Invoke-LauncherButton $rows[2]
        }
        Invoke-LauncherButton $win.FindName('Dismiss')
    }
    foreach($fileName in 'MYLG-Modes','MYLG-Narrow','MYLG-Tight','MYLG-Extreme'){
        $jsonPath=Join-Path $live "diagnostics/v143/test-obs/basic/scenes/$fileName.json"
        if(!(Test-Path -LiteralPath $jsonPath)){throw "No export for $fileName"}
    }
    'PASS all four imports through the launcher using isolated OBS settings'
    $a[3]=20
    $b[3]=60
    $save.Invoke($ui,@($file))
    foreach ($entry in $legacy.GetEnumerator()) {
        if ([IO.File]::ReadAllText((Join-Path $root $entry.Key)) -cne $entry.Value){throw "Changed $($entry.Key)"}
    }
    $restored=New-ReviewLauncher
    $load.Invoke($restored,@($file))
    $cmd=$arguments.Invoke($restored,$null)
    if ($cmd -notmatch '--mode extreme --output-fps 60' -or $cmd -match '--narrow' -or
        $cmd -notlike "*-screen-width $($extreme.Width) -screen-height $($extreme.Height)*" -or
        $program.GetField('rates',$flags).GetValue($restored)[3] -ne 20){throw "Bad restored close-up launch: $cmd"}
    $win=$program.GetField('win',$flags).GetValue($restored)
    $select.Invoke($restored,@([int]3))
    $select.Invoke($restored,@([int]0))
    $save.Invoke($restored,@($file))
    $back=New-ReviewLauncher
    $load.Invoke($back,@($file))
    if ($arguments.Invoke($back,$null) -notmatch '--mode quality .* --narrow' -or
        $program.GetField('rates',$flags).GetValue($back)[3] -ne 20 -or
        $program.GetField('outputs',$flags).GetValue($back)[3] -ne 60){throw 'Switching back lost settings'}
    [IO.File]::WriteAllText("$root/Launcher.extreme141",'extreme,999,10')
    $fallback=New-ReviewLauncher
    $load.Invoke($fallback,@($file))
    if ($arguments.Invoke($fallback,$null) -notmatch '--mode quality .* --narrow' -or
        $program.GetField('rates',$flags).GetValue($fallback)[3] -ne 30){throw 'Invalid sidecar damaged legacy settings'}
    'PASS launcher migration, independent rates, fixed extreme width, restored narrow preference and malformed settings fallback'
} finally {
    $actual=(Resolve-Path -LiteralPath $root).ProviderPath
    if ($actual -eq [IO.Path]::GetFullPath((Join-Path $parent $testName)) -and
        [IO.Path]::GetFileName($actual) -eq $testName) {
        Remove-Item -LiteralPath $actual -Recurse -Force
    }
}
