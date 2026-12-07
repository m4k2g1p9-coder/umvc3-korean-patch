@echo off
rem ULTIMATE MARVEL VS. CAPCOM 3 Korean patch: install
if not exist "%~dp0install.ps1" (
  echo install.ps1 not found. Extract the whole ZIP file first, then run this file from the extracted folder.
  echo.
  pause
  exit /b 1
)
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0install.ps1" -Action Install %*
set "rc=%errorlevel%"
echo.
pause
exit /b %rc%
