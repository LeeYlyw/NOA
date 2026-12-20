@echo off
setlocal
echo Close the game room first. This removes only NOA's automatic external connection settings.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Server\HomeNetwork.ps1" -Mode Release
set "RELEASE_EXIT=%ERRORLEVEL%"
pause
exit /b %RELEASE_EXIT%
