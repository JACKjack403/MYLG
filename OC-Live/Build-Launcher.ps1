param([switch]$Stage)
$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try {
    $fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    & powershell.exe -NoProfile -Sta -ExecutionPolicy Bypass -File .\Launcher\Build-Icon.ps1
    if ($LASTEXITCODE) { throw 'Launcher icon build failed' }
    $resources = @('/win32icon:Launcher\Live.ico','/resource:Launcher\Window.xaml,ui','/resource:MYLG-Modes.json,obs')
    $resources += '/resource:Launcher\Stage\Aurora.png,aurora'
    foreach ($n in 0..14) { $resources += "/resource:Launcher\Stage\Stage-$n.png,frame$n" }
    $output = if ($Stage) { '.\MYLG Launcher.next.exe' } else { '.\MYLG Launcher.exe' }
    & "$fx\csc.exe" /nologo /codepage:65001 /target:winexe /optimize+ "/out:$output" /platform:x64 /lib:"$fx\WPF" /r:PresentationFramework.dll,PresentationCore.dll,WindowsBase.dll,System.Xaml.dll,System.Web.Extensions.dll,Microsoft.CSharp.dll,System.Drawing.dll,System.Windows.Forms.dll @resources Launcher\*.cs Assets\OCLive\PerformanceMode.cs
    if ($LASTEXITCODE) { throw 'Launcher compile failed' }
    & $output --review | Out-Null
    if ($LASTEXITCODE) { Get-Content launcher-review.log -TotalCount 12; throw 'Launcher review failed' }
    Get-Item $output | Select-Object Name,Length,LastWriteTime
} finally { Pop-Location }
