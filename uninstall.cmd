@rem Removes the Start menu shortcut. The app itself (and its backups) stay put.
@echo off
powershell -NoProfile -ExecutionPolicy Bypass -Command "Remove-Item (Join-Path ([Environment]::GetFolderPath('Programs')) 'Game Tuner.lnk') -ErrorAction SilentlyContinue"
echo Removed Game Tuner from the Start menu.
