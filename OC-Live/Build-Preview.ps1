param([string]$Blender='D:\application_addition\Blender\blender-5.2.5-windows-x64\blender.exe')
$ErrorActionPreference='Stop'
$dest=Join-Path $PSScriptRoot 'Build\Preview'
& $Blender --background --factory-startup --disable-autoexec --python-exit-code 1 -P "$PSScriptRoot\Tools\preview_mesh.py"
if ($LASTEXITCODE) { throw 'FBX packaging failed' }
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ "/out:$dest\MYLGPreview.exe" /reference:System.Drawing.dll /reference:System.Windows.Forms.dll "$PSScriptRoot\Assets\OCLive\EcoReceiver.cs" "$PSScriptRoot\Tools\Preview.cs"
if ($LASTEXITCODE) { throw 'Preview build failed' }
