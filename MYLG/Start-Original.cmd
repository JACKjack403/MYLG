@echo off
setlocal
cd /d "%~dp0"
set "MYLG_ORIGINAL_RENDER=1"
start "" "%~dp0MYLG Launcher.exe"
endlocal
