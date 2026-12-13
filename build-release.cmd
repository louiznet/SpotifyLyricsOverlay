@echo off
rem Double-click to build the release (passes any options through, e.g. -SelfContained).
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build-release.ps1" %*
echo.
pause
