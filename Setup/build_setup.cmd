@echo off
rem Compile Setup.exe (single-file installer with embedded resources; pure ASCII + CRLF).
setlocal
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
set "SRC=%~dp0src\Setup.cs"
set "MAN=%~dp0src\setup.manifest"
set "ROOT=%~dp0.."
set "OUT=%ROOT%\Setup.exe"
set "LOG=%~dp0build_setup.log"

echo === BUILD SETUP %DATE% %TIME% === > "%LOG%"
"%CSC%" /nologo /codepage:65001 /target:winexe /optimize+ /win32manifest:"%MAN%" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Core.dll /resource:"%ROOT%\RevitWatch.exe",RevitWatch.exe /resource:"%ROOT%\lang\zh.txt",lang.zh.txt /resource:"%ROOT%\lang\en.txt",lang.en.txt /resource:"%ROOT%\RevitPulse\2018\RevitPulse.dll",RevitPulse.2018.dll /resource:"%ROOT%\RevitPulse\2019\RevitPulse.dll",RevitPulse.2019.dll /resource:"%ROOT%\RevitPulse\2020\RevitPulse.dll",RevitPulse.2020.dll /out:"%OUT%" "%SRC%" >> "%LOG%" 2>&1
if errorlevel 1 goto fail
echo BUILD_OK >> "%LOG%"
echo BUILD_OK
pause
exit /b 0

:fail
echo BUILD_FAILED >> "%LOG%"
echo BUILD_FAILED
pause
exit /b 1
