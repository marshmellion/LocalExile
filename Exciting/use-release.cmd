@echo off
rem Switches back to EXile Release (branch EXile-Release). Your characters, accounts and settings stay.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0setup.ps1" -Branch EXile-Release %*
pause
