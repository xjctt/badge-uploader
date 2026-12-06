@echo off
rem Builds "Badge Uploader.exe" with the compiler that comes with Windows.
rem address.txt holds the receiver's address (made by "set up receiver.cmd").
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1
pause
