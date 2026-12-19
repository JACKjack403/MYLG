@echo off
cd /d "%~dp0" || exit /b 1
echo Starting the local webcam for MYLG. Press Ctrl+C to stop.
if /i "%MYLG_CAPTURE_BACKEND%"=="python" goto python
if "%MYLG_CAPTURE_COMPAT%"=="1" goto python
if "%MYLG_COMPACT_FACE%"=="0" goto python
if "%MYLG_COMPACT_FACE%"=="1" goto python
if not exist "%SystemRoot%\System32\MFPlat.dll" goto python
if not exist "%SystemRoot%\System32\MFReadWrite.dll" goto python
if not exist "Tools\MYLG Capture.exe" goto python
"Tools\MYLG Capture.exe" --camera 0 --studio
if "%errorlevel%"=="0" exit /b 0
if "%errorlevel%"=="-1073741510" exit /b 0
echo Switching to Python capture.
:python
".venv\Scripts\python.exe" "Tools\capture.py" --camera 0 --studio
if errorlevel 1 pause
