@echo off
cd /d "%~dp0"
echo Starting the local webcam for MYLG. Press Ctrl+C to stop.
".venv\Scripts\python.exe" "Tools\capture.py" --camera 0 --studio
if errorlevel 1 pause
