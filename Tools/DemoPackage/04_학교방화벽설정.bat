@echo off
setlocal
echo Allow NOA server TCP 7777 from the local subnet.
echo Run this file as Administrator on the server notebook only.
powershell.exe -NoProfile -File "%~dp0Server\ConfigureServerFirewall.ps1"
set "FIREWALL_EXIT=%ERRORLEVEL%"
pause
exit /b %FIREWALL_EXIT%
