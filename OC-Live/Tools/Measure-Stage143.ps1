param([switch]$Stage)
$ErrorActionPreference='Stop'
Push-Location (Split-Path $PSScriptRoot)
try {
    $exe=if($Stage){'MYLG Launcher.next.exe'}else{'MYLG Launcher.exe'}
    $launcher=(Resolve-Path -LiteralPath $exe).Path
    $fx=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    $dir=(Resolve-Path diagnostics/v143).Path
    & "$fx\csc.exe" /nologo /codepage:65001 /target:winexe /platform:x64 /optimize+ "/lib:$fx\WPF" /r:PresentationFramework.dll,PresentationCore.dll,WindowsBase.dll,System.Xaml.dll /out:diagnostics\v143\Measure.exe Tools\Measure-Stage143.cs
    if ($LASTEXITCODE) {throw 'Measurement compile failed'}
    & ./Tools/Start-IsolatedDesktop13.ps1 -FilePath "$dir\Measure.exe" -Arguments ('"'+$launcher+'"') -WorkingDirectory $dir -TimeoutSeconds 60
    Get-Content "$dir/idle.csv"
    if ($LASTEXITCODE) {Get-Content "$dir/idle-result.log"; throw 'Measurement failed'}
} finally {Pop-Location}
