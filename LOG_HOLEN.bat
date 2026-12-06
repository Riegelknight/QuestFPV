@echo off
REM Holt das neueste Fehler-Log der Quest (USB, ohne ADB/Entwicklermodus) nach Game-Logs\
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Tools\FetchLogFromQuest.ps1"
pause
