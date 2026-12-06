@echo off
REM Baut Builds\QuestFPV-fpvN.apk headless und kopiert sie (falls per USB verbunden)
REM in den Download-Ordner der Quest. Details: build_apk.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build_apk.ps1"
pause
