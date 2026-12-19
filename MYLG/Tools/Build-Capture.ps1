# Windows x64. Pass the LLVM-MinGW clang++ path if it isn't staged locally.
[CmdletBinding()]
param([string]$Compiler, [string]$Output)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
if (!$Compiler) { $Compiler=Join-Path $root 'diagnostics\toolchain\bin\clang++.exe' }
if (!$Output) { $Output=Join-Path $PSScriptRoot 'MYLG Capture.exe' }
$files='Detector','Capture','Mapping','Video' | ForEach-Object {Join-Path $root "native\$_.cpp"}
& $Compiler -std=c++20 -O2 -static -municode -DNOMINMAX -DUNICODE -D_UNICODE -ffp-contract=off -Wall -Wextra -Wpedantic -Wl',--no-insert-timestamp' -s @files -lbcrypt -lws2_32 -lole32 -loleaut32 -lstrmiids -luuid -lwindowscodecs -lcrypt32 -lmfplat -lmfreadwrite -lmfuuid -o $Output
if ($LASTEXITCODE) { throw "Native build failed ($LASTEXITCODE)" }
& $Output --help
if ($LASTEXITCODE) { throw 'Native sender failed to start' }
Get-FileHash -LiteralPath $Output
