@echo off
setlocal
set "NOA_DEMO_SERVER=%~dp0Server\GameServer.exe"
powershell.exe -NoProfile -Command "$path=[IO.Path]::GetFullPath($env:NOA_DEMO_SERVER); $servers=@(Get-Process GameServer -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $path }); if ($servers.Count -eq 0) { Write-Host 'No server from this demo folder is running.'; exit 0 }; $servers | Stop-Process -ErrorAction Stop -PassThru | ForEach-Object { Write-Host ('Stopped NOA server PID ' + $_.Id) }"
set "STOP_EXIT=%ERRORLEVEL%"
pause
exit /b %STOP_EXIT%
