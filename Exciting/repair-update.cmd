@echo off
rem Automatic repair for LocalExile (the EX-citing Build) when update-all.cmd gets stuck on git errors.
rem Safe to double-click anywhere: finds your install folder, aligns build files, keeps saves/Client/settings, then runs update-all.
if not exist "%~dp0repair-update.ps1" goto fetch
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0repair-update.ps1" %*
goto end
:fetch
powershell -NoProfile -ExecutionPolicy Bypass -Command "$f = Join-Path $env:TEMP 'localexile-repair-update.ps1'; [Net.ServicePointManager]::SecurityProtocol = 'Tls12'; Invoke-WebRequest -UseBasicParsing 'https://raw.githubusercontent.com/marshmellion/LocalExile/EXile-Release/Exciting/repair-update.ps1' -OutFile $f; & $f %*"
:end
pause
