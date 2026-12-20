@echo off
setlocal
echo Open the host room first, then paste the new invite here.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Server\ClassroomNetwork.ps1" -Mode CheckInvite
set "CHECK_EXIT=%ERRORLEVEL%"
pause
exit /b %CHECK_EXIT%
