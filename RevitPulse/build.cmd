@echo off
rem Compile RevitPulse for Revit 2018 / 2019 / 2020 (pure ASCII + CRLF).
rem All output is also written to build.log next to this script.
setlocal
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
set "SRC=%~dp0src\RevitPulse.cs"
set "LOG=%~dp0build.log"

echo === BUILD START %DATE% %TIME% === > "%LOG%"
echo Compiler: %CSC% >> "%LOG%"
echo Source: %SRC% >> "%LOG%"
if exist "%CSC%" (echo CompilerExists: YES >> "%LOG%") else (echo CompilerExists: NO >> "%LOG%")
if exist "%SRC%" (echo SourceExists: YES >> "%LOG%") else (echo SourceExists: NO >> "%LOG%")
echo. >> "%LOG%"

echo [2018] >> "%LOG%"
"%CSC%" /nologo /target:library /optimize+ /define:REVIT_YEAR_2018 /r:"D:\WORK\REVIT\2018\Revit 2018\RevitAPI.dll" /r:"D:\WORK\REVIT\2018\Revit 2018\RevitAPIUI.dll" /r:System.Core.dll /r:System.Windows.Forms.dll /out:"%~dp02018\RevitPulse.dll" "%SRC%" >> "%LOG%" 2>&1
if errorlevel 1 goto fail

echo [2019] >> "%LOG%"
"%CSC%" /nologo /target:library /optimize+ /define:REVIT_YEAR_2019 /r:"D:\WORK\REVIT\2019\Revit 2019\RevitAPI.dll" /r:"D:\WORK\REVIT\2019\Revit 2019\RevitAPIUI.dll" /r:System.Core.dll /r:System.Windows.Forms.dll /out:"%~dp02019\RevitPulse.dll" "%SRC%" >> "%LOG%" 2>&1
if errorlevel 1 goto fail

echo [2020] >> "%LOG%"
"%CSC%" /nologo /target:library /optimize+ /define:REVIT_YEAR_2020 /r:"D:\WORK\REVIT\2020\Revit 2020\RevitAPI.dll" /r:"D:\WORK\REVIT\2020\Revit 2020\RevitAPIUI.dll" /r:System.Core.dll /r:System.Windows.Forms.dll /out:"%~dp02020\RevitPulse.dll" "%SRC%" >> "%LOG%" 2>&1
if errorlevel 1 goto fail

echo BUILD_OK >> "%LOG%"
echo BUILD_OK
echo Log: %LOG%
pause
exit /b 0

:fail
echo BUILD_FAILED >> "%LOG%"
echo BUILD_FAILED
echo Log: %LOG%
pause
exit /b 1
