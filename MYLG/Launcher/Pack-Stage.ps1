# Both the shipping launcher and the isolated benchmark host embed this data.
$ErrorActionPreference='Stop'
Push-Location (Split-Path $PSScriptRoot)
try {
    $fx=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    $dir='Build\Launcher'
    [void][IO.Directory]::CreateDirectory((Join-Path $PWD $dir))
    & "$fx\csc.exe" /nologo /codepage:65001 /optimize+ "/out:$dir\PackStage.exe" /platform:x64 "/lib:$fx\WPF" /r:PresentationCore.dll,WindowsBase.dll,System.Xaml.dll Launcher\StageFrames.cs Launcher\Build\PackStage.cs | Out-Host
    if ($LASTEXITCODE) { throw 'Stage packer compile failed' }
    & ".\$dir\PackStage.exe" $dir
    if ($LASTEXITCODE) { throw 'Stage packing failed' }
    foreach($n in 0..14){ "/resource:$dir\stage$n.bin,stage$n" }
} finally { Pop-Location }
