@rem Adds Game Tuner to the Start menu app list so it can be pinned. Per-user, no admin needed.
@echo off
set "DIR=%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -Command "$s=(New-Object -ComObject WScript.Shell).CreateShortcut((Join-Path ([Environment]::GetFolderPath('Programs')) 'Game Tuner.lnk')); $s.TargetPath=$env:DIR+'GameTuner.exe'; $s.WorkingDirectory=$env:DIR.TrimEnd('\'); $s.IconLocation=$env:DIR+'GameTuner.ico'; $s.Description='Gaming tweaks for this laptop'; $s.Save()"
echo.
echo Game Tuner is now in the Start menu.
echo Open Start, type "Game Tuner", then right-click it - Pin to Start (or Pin to taskbar).
