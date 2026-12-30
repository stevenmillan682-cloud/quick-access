@echo off
rem Self-test: runs every module and plugin in a temp data folder. Report: build\selftest.txt
rem Usage: selftest.cmd [plugins-folder]
if "%~1"=="" (
  powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1" -SelfTestOnly
) else (
  powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1" -SelfTestOnly -Plugins "%~1"
)
set RC=%ERRORLEVEL%
if "%~2"=="" pause
exit /b %RC%
