@echo off
setlocal
echo Preparing the NOA server for a classroom LAN. Approve the administrator prompt.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Server\ClassroomNetwork.ps1" -Mode Prepare
set "SETUP_EXIT=%ERRORLEVEL%"
pause
exit /b %SETUP_EXIT%
