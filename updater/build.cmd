@echo off
rem Builds JunaUpdater.exe with the C# compiler that is part of Windows.
cd /d "%~dp0"
if not exist build mkdir build
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /warnaserror /optimize+ /target:winexe /platform:anycpu /out:build\JunaUpdater.exe /win32manifest:app.manifest /win32icon:icon.ico /resource:firmware\juna.bin,juna.bin /resource:firmware\juna-babble.bin,juna-babble.bin /resource:firmware\yuna-1.0.0-rebuilt.bin,yuna-1.0.0-rebuilt.bin src\*.cs
