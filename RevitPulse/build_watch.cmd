@echo off
rem Compile RevitWatch.exe (pure ASCII + CRLF).
setlocal
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
set "SRC=%~dp0src\RevitWatch.cs"
set "SRC2=%~dp0src\Evidence.cs"
set "OUT=%~dp0..\RevitWatch.exe"
set "LOG=%~dp0build_watch.log"

echo === BUILD WATCH %DATE% %TIME% === > "%LOG%"
"%CSC%" /nologo /codepage:65001 /target:winexe /optimize+ /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Core.dll /out:"%OUT%" "%SRC%" "%SRC2%" >> "%LOG%" 2>&1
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
