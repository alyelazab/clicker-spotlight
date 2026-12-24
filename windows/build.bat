@echo off
rem Builds "Clicker Spotlight.exe" with the compiler that ships inside Windows 10 and 11.
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:anycpu /optimize+ /win32manifest:app.manifest /out:"Clicker Spotlight.exe" ClickerSpotlight.cs
