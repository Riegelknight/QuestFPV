@echo off
REM Einmal starten und offen lassen: Claude kann dann Builds anstossen (nur build_apk.ps1).
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Tools\BuildWatcher.ps1"
pause
