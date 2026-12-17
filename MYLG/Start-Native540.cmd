@echo off
cd /d "%~dp0Build\Windows" || exit /b 1
start "" "MYLG.exe" --native-540
