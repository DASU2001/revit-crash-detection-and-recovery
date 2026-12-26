@echo off
rem Compile Setup.exe (single-file installer with embedded resources; pure ASCII + CRLF).
rem Runs RevitWatch.exe -SelfTest before packaging; aborts on failure.
setlocal
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
set "SRC=%~dp0src\Setup.cs"
set "MAN=%~dp0src\setup.manifest"
for %%I in ("%~dp0..") do set "ROOT=%%~fI"
set "OUT=%ROOT%\Setup.exe"
set "LOG=%~dp0build_setup.log"
set "SELFTEST=%ROOT%\selftest.log"

echo === BUILD SETUP %DATE% %TIME% === > "%LOG%"

for %%F in ("%ROOT%\RevitWatch.exe" "%ROOT%\lang\zh.txt" "%ROOT%\lang\en.txt" "%ROOT%\RevitPulse\2018\RevitPulse.dll" "%ROOT%\RevitPulse\2019\RevitPulse.dll" "%ROOT%\RevitPulse\2020\RevitPulse.dll" "%SRC%" "%MAN%") do (
  if not exist "%%~F" (
    echo [FAIL] Missing input: %%~F >> "%LOG%"
    echo [FAIL] Missing input: %%~F
    goto fail
  )
)

echo Running self-test... >> "%LOG%"
if exist "%SELFTEST%" del /q "%SELFTEST%" >nul 2>&1
"%ROOT%\RevitWatch.exe" -SelfTest >> "%LOG%" 2>&1
if errorlevel 1 goto selftest_fail
if not exist "%SELFTEST%" goto selftest_fail
findstr /C:"RESULT=PASS" "%SELFTEST%" >nul
if errorlevel 1 goto selftest_fail
echo SelfTest: PASS >> "%LOG%"

"%CSC%" /nologo /codepage:65001 /target:winexe /optimize+ /win32manifest:"%MAN%" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Core.dll /resource:"%ROOT%\RevitWatch.exe",RevitWatch.exe /resource:"%ROOT%\lang\zh.txt",lang.zh.txt /resource:"%ROOT%\lang\en.txt",lang.en.txt /resource:"%ROOT%\RevitPulse\2018\RevitPulse.dll",RevitPulse.2018.dll /resource:"%ROOT%\RevitPulse\2019\RevitPulse.dll",RevitPulse.2019.dll /resource:"%ROOT%\RevitPulse\2020\RevitPulse.dll",RevitPulse.2020.dll /out:"%OUT%" "%SRC%" >> "%LOG%" 2>&1
if errorlevel 1 goto fail
echo BUILD_OK >> "%LOG%"
echo BUILD_OK
pause
exit /b 0

:selftest_fail
echo [FAIL] SelfTest did not pass; Setup.exe not built. >> "%LOG%"
echo [FAIL] SelfTest did not pass; Setup.exe not built. See %LOG%
pause
exit /b 1

:fail
echo BUILD_FAILED >> "%LOG%"
echo BUILD_FAILED
echo Log: %LOG%
pause
exit /b 1
