@echo off
setlocal
cd /d "%~dp0" || exit /b 1
set "MYLG_CAPTURE_BACKEND=python"
start "" "%~dp0MYLG Launcher.exe"
endlocal
