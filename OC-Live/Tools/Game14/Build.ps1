$ErrorActionPreference = 'Stop'
$out=Join-Path (Split-Path (Split-Path $PSScriptRoot)) 'diagnostics\v14'
[void][IO.Directory]::CreateDirectory($out)
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $compiler /nologo /target:exe /platform:x64 /optimize+ /unsafe "/out:$out\Game14.exe" "/resource:$PSScriptRoot\Course.hlsl,Course.hlsl" "$PSScriptRoot\Game14.cs" "$PSScriptRoot\Renderer.cs"
if($LASTEXITCODE) {throw "C# build failed ($LASTEXITCODE)"}
Write-Output "$out\Game14.exe"
