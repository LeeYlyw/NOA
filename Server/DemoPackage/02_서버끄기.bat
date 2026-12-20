@echo off
setlocal
set "NOA_PACKAGE_ROOT=%~dp0"
powershell.exe -NoProfile -Command "$root=$env:NOA_PACKAGE_ROOT; $paths=@([IO.Path]::GetFullPath((Join-Path $root 'Server\GameServer.exe')), [IO.Path]::GetFullPath((Join-Path $root 'Game\Server\GameServer.exe'))); $servers=@(Get-Process GameServer -ErrorAction SilentlyContinue | Where-Object { $_.Path -in $paths }); if ($servers.Count -eq 0) { Write-Host 'No NOA server from this package is running.'; exit 0 }; $servers | Stop-Process -ErrorAction Stop -PassThru | ForEach-Object { Write-Host ('Stopped NOA server PID ' + $_.Id) }"
set "STOP_EXIT=%ERRORLEVEL%"
pause
exit /b %STOP_EXIT%
