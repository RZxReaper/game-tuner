@rem Builds GameTuner.exe with the C# compiler that ships with Windows (.NET Framework 4).
@cd /d "%~dp0"
@"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /win32manifest:app.manifest /win32icon:GameTuner.ico /r:System.Management.dll /out:GameTuner.exe GameTuner.cs
