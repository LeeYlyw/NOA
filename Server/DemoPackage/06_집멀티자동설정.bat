@echo off
setlocal
echo Setting up TCP 7777 using the home router UPnP feature. Approve the administrator prompt.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Server\HomeNetwork.ps1" -Mode Prepare
set "SETUP_EXIT=%ERRORLEVEL%"
pause
exit /b %SETUP_EXIT%
