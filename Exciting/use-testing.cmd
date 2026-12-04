@echo off
rem Switches to EXile Testing Grounds (branch EXile-Testing-Grounds): changes being tried before they are released.
rem Back to EXile Release: use-release.cmd. Your characters, accounts and settings stay.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0setup.ps1" -Branch EXile-Testing-Grounds %*
pause
