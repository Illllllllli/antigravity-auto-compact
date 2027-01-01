@echo off
setlocal

:: Auto-elevate via UAC if not already running as Administrator.
:: The current user name is passed along so the task targets *your* session,
:: even if a different admin account approves the UAC prompt.
net session >nul 2>&1
if errorlevel 1 (
    echo Requesting Administrator privileges...
    powershell -NoProfile -Command "Start-Process -FilePath '%~f0' -ArgumentList '%USERNAME%' -Verb RunAs"
    exit /b
)

set "TARGET_USER=%~1"
if "%TARGET_USER%"=="" set "TARGET_USER=%USERNAME%"

powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0install.ps1" -User "%TARGET_USER%"
echo.
pause
endlocal
