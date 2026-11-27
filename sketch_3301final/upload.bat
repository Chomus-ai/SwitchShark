@echo off
rem Double-click to compile and upload sketch_3301final.ino to the Arduino (no Arduino IDE needed).
rem Close Unity first. See upload.ps1 for details.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0upload.ps1" %*
echo.
pause
