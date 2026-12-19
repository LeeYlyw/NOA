@echo off
setlocal
if not exist "%~dp0Game\NOA.exe" (
    echo ERROR: Game\NOA.exe is missing. Copy the complete demo folder.
    pause
    exit /b 1
)
start "" /D "%~dp0Game" "%~dp0Game\NOA.exe"
