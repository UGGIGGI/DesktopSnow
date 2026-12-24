@echo off
rem Builds DesktopSnow.exe with the C# compiler that ships with Windows (no SDK needed).
setlocal
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
"%CSC%" /nologo /target:winexe /platform:x64 /optimize+ /unsafe /codepage:65001 /win32icon:snow.ico /out:DesktopSnow.exe src\*.cs
if errorlevel 1 exit /b 1
echo OK: DesktopSnow.exe
