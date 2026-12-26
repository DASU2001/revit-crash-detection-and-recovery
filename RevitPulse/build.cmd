@echo off
rem Compile RevitPulse for Revit 2018 / 2019 / 2020 (pure ASCII + CRLF).
rem API root: %REVIT_API_ROOT% or %ProgramFiles%\Autodesk\Revit\{year}\
rem At least one version must succeed for BUILD_OK; missing versions are skipped.
setlocal
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
set "SRC=%~dp0src\RevitPulse.cs"
set "LOG=%~dp0build.log"
set "BUILT=0"
set "SKIPPED="

echo === BUILD START %DATE% %TIME% === > "%LOG%"
echo Compiler: %CSC% >> "%LOG%"
echo Source: %SRC% >> "%LOG%"
if defined REVIT_API_ROOT echo REVIT_API_ROOT: %REVIT_API_ROOT% >> "%LOG%"
if exist "%CSC%" (echo CompilerExists: YES >> "%LOG%") else (echo CompilerExists: NO >> "%LOG%")
if exist "%SRC%" (echo SourceExists: YES >> "%LOG%") else (echo SourceExists: NO >> "%LOG%")
echo. >> "%LOG%"

if not exist "%CSC%" goto fail
if not exist "%SRC%" goto fail

echo [2018] >> "%LOG%"
call :build_year 2018
if errorlevel 2 goto fail

echo [2019] >> "%LOG%"
call :build_year 2019
if errorlevel 2 goto fail

echo [2020] >> "%LOG%"
call :build_year 2020
if errorlevel 2 goto fail

if "%BUILT%"=="0" goto fail
if defined SKIPPED (
  echo [WARN] Skipped years:%SKIPPED% >> "%LOG%"
  echo [WARN] Skipped years:%SKIPPED%
)

echo BUILD_OK >> "%LOG%"
echo BUILD_OK
echo Log: %LOG%
pause
exit /b 0

:build_year
set "Y=%~1"
set "API="
if defined REVIT_API_ROOT (
  call :try_api "%REVIT_API_ROOT%\%Y%\Revit %Y%"
  call :try_api "%REVIT_API_ROOT%\%Y%"
  call :try_api "%REVIT_API_ROOT%\Revit %Y%"
  call :try_api "%REVIT_API_ROOT%"
)
call :try_api "%ProgramFiles%\Autodesk\Revit\%Y%"
call :try_api "%ProgramFiles(x86)%\Autodesk\Revit\%Y%"
call :try_api "%ProgramFiles%\Autodesk\Revit %Y%"
if not defined API (
  echo [WARN] Revit %Y% API not found - RevitAPI.dll / RevitAPIUI.dll. >> "%LOG%"
  echo [WARN] Revit %Y% API not found.
  set "SKIPPED=%SKIPPED% %Y%"
  exit /b 1
)
echo API: %API% >> "%LOG%"
"%CSC%" /nologo /target:library /optimize+ /define:REVIT_YEAR_%Y% /r:"%API%\RevitAPI.dll" /r:"%API%\RevitAPIUI.dll" /r:System.Core.dll /r:System.Windows.Forms.dll /out:"%~dp0%Y%\RevitPulse.dll" "%SRC%" >> "%LOG%" 2>&1
if errorlevel 1 (
  echo [FAIL] Compile Revit %Y% failed. >> "%LOG%"
  echo [FAIL] Compile Revit %Y% failed. See %LOG%
  exit /b 2
)
echo [OK] Revit %Y% >> "%LOG%"
set "BUILT=1"
exit /b 0

:try_api
if defined API exit /b 0
if not exist "%~1\RevitAPI.dll" exit /b 1
if not exist "%~1\RevitAPIUI.dll" exit /b 1
set "API=%~1"
exit /b 0

:fail
echo BUILD_FAILED >> "%LOG%"
echo BUILD_FAILED
echo Log: %LOG%
pause
exit /b 1
