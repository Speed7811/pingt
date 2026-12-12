@echo off
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Release.ps1" %*
set ExitCode=%errorlevel%
pause
exit /b %ExitCode%
