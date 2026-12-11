@echo off
rem Starts the servers and the game (the same as LocalExile's own scripts\dev\live.ps1).
cd /d "%~dp0.."
if not defined LECE_DISABLE_OVERLAY set LECE_DISABLE_OVERLAY=1
rem Makes the Body Auras from your client once the first start has made the game data (does nothing after that).
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0client-art.ps1" -IfMissing
if exist "Client\Game.patched.exe" powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0patch-custom-item-names.ps1" >nul 2>&1
powershell -NoProfile -ExecutionPolicy Bypass -File "scripts\dev\live.ps1" %*
pause
