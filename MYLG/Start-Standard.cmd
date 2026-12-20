@echo off
setlocal
cd /d "%~dp0" || exit /b 1
set "MYLG_GAME_PRIORITY=0"
start "" "%~dp0MYLG Launcher.exe"
endlocal
