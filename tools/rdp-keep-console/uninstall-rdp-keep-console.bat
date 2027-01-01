@echo off
setlocal

net session >nul 2>&1
if errorlevel 1 (
    echo Requesting Administrator privileges...
    powershell -NoProfile -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
    exit /b
)

set "TASK_NAME=Antigravity-RDP-KeepConsole"
schtasks /Delete /TN "%TASK_NAME%" /F
if errorlevel 1 (
    echo [INFO] Task "%TASK_NAME%" was not found or could not be removed.
) else (
    echo [OK] Removed Scheduled Task "%TASK_NAME%".
)
echo.
pause
endlocal
