@echo off
rem Uninstall RevitPulse heartbeat add-in for Revit 2018/2019/2020 (pure ASCII + CRLF).
rem Removes only RevitPulse.addin and the RevitPulse subfolder. Restart Revit afterwards.
rem Pass -q to skip the final pause (silent/non-interactive uninstall).
setlocal
set "RC=0"
net session >nul 2>&1
if errorlevel 1 (
  echo [ERROR] Administrator privileges required - right-click uninstall.cmd and run as administrator.
  set "RC=1"
  goto done
)
for %%Y in (2018 2019 2020) do call :uninst %%Y
:done
if "%RC%"=="0" echo UNINSTALL_RESULT: OK - restart Revit to unload RevitPulse.
if not "%RC%"=="0" echo UNINSTALL_RESULT: FAILED - check messages above.
if /i not "%~1"=="-q" pause
exit /b %RC%

:uninst
set "Y=%~1"
set "DIR=%ProgramData%\Autodesk\Revit\Addins\%Y%"
if exist "%DIR%\RevitPulse.addin" (
  del /q "%DIR%\RevitPulse.addin"
  if errorlevel 1 (echo [ERROR] failed to delete %DIR%\RevitPulse.addin & set "RC=1")
)
if exist "%DIR%\RevitPulse\RevitPulse.dll" (
  del /q "%DIR%\RevitPulse\RevitPulse.dll"
  if errorlevel 1 (echo [ERROR] failed to delete %DIR%\RevitPulse\RevitPulse.dll & set "RC=1")
)
if exist "%DIR%\RevitPulse" (
  rd /s /q "%DIR%\RevitPulse"
  if errorlevel 1 (echo [ERROR] failed to remove %DIR%\RevitPulse & set "RC=1")
)
echo [OK] %Y% processed
exit /b 0
