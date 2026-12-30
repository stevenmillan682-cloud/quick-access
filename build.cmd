@echo off
rem Build QuickAccess with the C# compiler that ships with Windows (.NET Framework 4).
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1"
set RC=%ERRORLEVEL%
if "%~1"=="" pause
exit /b %RC%
