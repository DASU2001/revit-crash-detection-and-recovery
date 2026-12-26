@echo off
rem Install RevitPulse heartbeat add-in for Revit 2018/2019/2020 (pure ASCII + CRLF).
rem Copies the three DLLs and .addin files to ProgramData. Restart Revit afterwards.
setlocal
set "BASE=%~dp0"
set "RC=0"
for %%Y in (2018 2019 2020) do call :inst %%Y
if "%RC%"=="0" echo INSTALL_RESULT: OK - restart Revit to load RevitPulse.
if not "%RC%"=="0" echo INSTALL_RESULT: FAILED - check messages above.
pause
exit /b %RC%

:inst
set "Y=%~1"
set "DIR=%ProgramData%\Autodesk\Revit\Addins\%Y%"
if not exist "%BASE%RevitPulse\%Y%\RevitPulse.dll" (echo [ERROR] missing RevitPulse\%Y%\RevitPulse.dll & set "RC=1" & exit /b 0)
if not exist "%BASE%addin\RevitPulse_%Y%.addin" (echo [ERROR] missing addin\RevitPulse_%Y%.addin & set "RC=1" & exit /b 0)
if not exist "%DIR%" mkdir "%DIR%"
if not exist "%DIR%\RevitPulse" mkdir "%DIR%\RevitPulse"
copy /Y "%BASE%RevitPulse\%Y%\RevitPulse.dll" "%DIR%\RevitPulse\RevitPulse.dll" >nul
copy /Y "%BASE%addin\RevitPulse_%Y%.addin" "%DIR%\RevitPulse.addin" >nul
if errorlevel 1 (echo [ERROR] copy failed for %Y% - run as administrator? & set "RC=1" & exit /b 0)
echo [OK] %Y% installed to %DIR%
exit /b 0
