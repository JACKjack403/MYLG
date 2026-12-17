# Optional visual check, Windows PowerShell -STA. The launcher itself needs no FFmpeg.
param([Parameter(Mandatory=$true)][string]$Ffmpeg,[switch]$Stage)
$ErrorActionPreference='Stop'
Push-Location (Split-Path $PSScriptRoot)
try {
    $exe=if($Stage){'MYLG Launcher.next.exe'}else{'MYLG Launcher.exe'}
    Add-Type -AssemblyName PresentationFramework
    $asm=[Reflection.Assembly]::LoadFile((Resolve-Path -LiteralPath $exe).Path)
    $flags=[Reflection.BindingFlags]'Instance,NonPublic'
    $type=$asm.GetType('OCLive.Program')
    $ui=[Activator]::CreateInstance($type,$flags,$null,@($true),$null)
    $loop=$type.GetField('loop',$flags).GetValue($ui)
    $seq=$loop.GetType().GetField('sequence',[Reflection.BindingFlags]'Static,NonPublic').GetValue($null)
    $dir=[IO.Directory]::CreateDirectory((Join-Path $PWD 'diagnostics/v143/render')).FullName
    foreach($i in 0..14){
        $loop.Show([int]$i)
        $type.GetMethod('Shot',$flags).Invoke($ui,@("$dir\frame$i",[int]1120,[int]720))
    }
    $playlist=foreach($i in 0..($seq.GetLength(0)-1)){
        $n=$seq[$i,0]
        "file 'frame$n.png'"
        "duration "+($seq[$i,1]/1000.0).ToString('0.000',[Globalization.CultureInfo]::InvariantCulture)
    }
    $playlist+="file 'frame0.png'"
    $playlist | Set-Content "$dir/frames.txt" -Encoding Ascii
    & $Ffmpeg -loglevel error -y -f concat -safe 1 -i "$dir/frames.txt" -vf 'fps=30,format=yuv420p' -an -c:v libx264 -threads 2 -crf 15 -movflags +faststart 'diagnostics/v143/Stage.mp4'
    if($LASTEXITCODE){throw 'Video encoding failed'}
} finally {Pop-Location}
