@echo off
setlocal
cd /d "%~dp0"
if not exist "Server\GameServer.exe" (
    echo ERROR: Server\GameServer.exe is missing.
    pause
    exit /b 1
)

echo NOA dedicated server - TCP 7777
powershell.exe -NoProfile -Command "if ([Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners() | Where-Object Port -eq 7777) { Write-Host 'TCP 7777 is already in use. Stop the existing server first.'; exit 1 }"
if errorlevel 1 (
    pause
    exit /b 1
)

echo.
echo Connect on this PC: 127.0.0.1
echo Other PCs: use the IPv4 address of this server notebook below.
echo The server prints a Lobby join code. Share it privately with the players.
ipconfig
echo.
echo Keep this window open. Ctrl+C or the stop batch file stops the server.
pushd "Server"
"GameServer.exe"
set "SERVER_EXIT=%ERRORLEVEL%"
popd
echo Server exited with code %SERVER_EXIT%.
pause
exit /b %SERVER_EXIT%
