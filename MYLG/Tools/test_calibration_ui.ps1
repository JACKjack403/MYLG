# Run in an STA PowerShell process after Build-Launcher.ps1 -Stage.
$ErrorActionPreference='Stop'
Set-Location (Split-Path $PSScriptRoot)
if(Get-Process 'MYLG' -ErrorAction SilentlyContinue) {throw 'Close character first'}
Add-Type -AssemblyName PresentationFramework
$asm=[Reflection.Assembly]::LoadFile((Resolve-Path '.\MYLG Launcher.next.exe').Path)
$flags=[Reflection.BindingFlags]'Instance, NonPublic'
$type=$asm.GetType('OCLive.Program')
$launcher=[Activator]::CreateInstance($type,$flags,$null,@($true),$null)
$win=$type.GetField('win',$flags).GetValue($launcher)
$profile=$type.GetField('profilePath',$flags).GetValue($launcher)
if ($profile -ne (Join-Path $PWD 'diagnostics\v12\review-camera.json') -or (Test-Path $profile)) {throw 'Requires unused test profile'}
$env:OC_LIVE_CALIBRATION_TEST='1'
$type.GetMethod('SelectMode',$flags).Invoke($launcher,@([int]2))
$click=[Windows.RoutedEventArgs]::new([Windows.Controls.Button]::ClickEvent)
function Click-Control([string]$name){
    $item=$win.FindName($name)
    if(!$item.IsEnabled){throw "Disabled $name"}
    $item.RaiseEvent($click)
}
function Save-Review([string]$name) {
    $content=$win.Content
    $content.Measure([Windows.Size]::new(1120,720))
    $content.Arrange([Windows.Rect]::new(0,0,1120,720))
    $content.UpdateLayout()
    $bmp=[Windows.Media.Imaging.RenderTargetBitmap]::new(1120,720,96,96,[Windows.Media.PixelFormats]::Pbgra32)
    $bmp.Render($content)
    $png=[Windows.Media.Imaging.PngBitmapEncoder]::new()
    $png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bmp))
    $stream=[IO.File]::Create((Join-Path $PWD "diagnostics\v143\cal-$name.png"))
    try {$png.Save($stream)} finally {$stream.Dispose()}
}
function Wait-Calibration([string]$state,[int]$seconds) {
    $sw=[Diagnostics.Stopwatch]::StartNew()
    $seen=''
    while($sw.Elapsed.TotalSeconds -lt $seconds){
        $win.Dispatcher.Invoke([Windows.Threading.DispatcherPriority]::Background,[Action]{})
        $title=$win.FindName('CalTitle').Text
        $current=$type.GetField('calState',$flags).GetValue($launcher)
        if($seen -ne $title){
            Write-Host $title $current $win.FindName('CalStep').Text
            $seen=$title
        }
        if($type.GetField('step',$flags).GetValue($launcher) -eq 4 -and $win.FindName('CalSeconds').Text.StartsWith('2')){
            if(!$script:imageSaved){Save-Review speech; $script:imageSaved=$true}
        }
        if($current -eq $state){return}
        Start-Sleep -Milliseconds 50
    }
    throw "Timeout awaiting $state / $title / $($win.FindName('Status').Text)"
}
try {
    Click-Control Calibrate
    Save-Review start
    Click-Control CalStart
    Wait-Calibration saved 39
    Save-Review saved
    $savedBytes=[Convert]::ToBase64String([IO.File]::ReadAllBytes($profile))
    $results=foreach($amount in @(0,4,8,4)){
        $win.FindName('Mouth').Value=$amount
        for($j=0;$j -lt 10;$j++){
            [void]$win.Dispatcher.Invoke([Windows.Threading.DispatcherPriority]::Background,[Action]{})
            Start-Sleep -Milliseconds 50
        }
        [double]$type.GetField('levels',$flags).GetValue($launcher)[2].Value
    }
    if($results.Count -ne 4 -or $results[0] -ge $results[1] -or $results[1] -ge $results[2] -or $results[1] -ne $results[3]){throw "Slider failed: $results"}
    Write-Host "PASS live mouth response: $results"
    $camera=$win.FindName('Camera')
    $camera.IsChecked=$false
    Click-Control Camera
    for($i=0;$i -lt 100 -and !$camera.IsEnabled;$i++){
        $win.Dispatcher.Invoke([Windows.Threading.DispatcherPriority]::Background,[Action]{})
        Start-Sleep -Milliseconds 50
    }
    $camera.IsChecked=$true
    Click-Control Camera
    Wait-Calibration loaded 10
    Click-Control CalStart
    Wait-Calibration running 4
    Click-Control CalStart
    Wait-Calibration cancelled 4
    if($savedBytes -cne [Convert]::ToBase64String([IO.File]::ReadAllBytes($profile))){throw 'Cancelled calibration changed the profile'}
    [void]$type.GetMethod('CalibrationCommand',$flags).Invoke($launcher,@([char]'R'))
    Wait-Calibration reset 4
    if(Test-Path $profile){throw 'Reset failed'}
    Write-Host 'PASS WPF -> Python -> Unity feedback, save, process restart, cancel and reset'
} finally {
    $actor=$type.GetField('player',$flags).GetValue($launcher)
    if($actor -and !$actor.HasExited){Click-Control Start; [void]$actor.WaitForExit(5500)}
    Remove-Item Env:OC_LIVE_CALIBRATION_TEST -ErrorAction SilentlyContinue
}
