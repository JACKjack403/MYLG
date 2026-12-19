param([switch]$Session)
$ErrorActionPreference = 'Stop'
$out=Join-Path (Split-Path (Split-Path $PSScriptRoot)) 'diagnostics\v14'
[void][IO.Directory]::CreateDirectory($out)
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$name=if ($Session) {'Session147'} else {'Game14'}
$extra=if ($Session) {@('/main:Session147',"$PSScriptRoot\Session147.cs")} else {@()}
& $compiler /nologo /target:exe /platform:x64 /optimize+ /unsafe "/out:$out\$name.exe" "/resource:$PSScriptRoot\Course.hlsl,Course.hlsl" "$PSScriptRoot\Game14.cs" "$PSScriptRoot\Renderer.cs" @extra
if($LASTEXITCODE) {throw "C# build failed ($LASTEXITCODE)"}
Write-Output "$out\$name.exe"
