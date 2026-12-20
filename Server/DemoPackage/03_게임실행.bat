@echo off
setlocal
if not exist "%~dp0Game\NOA.exe" (
    echo ERROR: Game\NOA.exe is missing. Extract the complete package.
    pause
    exit /b 1
)
start "" /D "%~dp0Game" "%~dp0Game\NOA.exe"
