@echo off
rem Uninstall RevitPulse heartbeat add-in for Revit 2018/2019/2020 (pure ASCII + CRLF).
rem Removes only RevitPulse.addin and the RevitPulse subfolder. Restart Revit afterwards.
setlocal
for %%Y in (2018 2019 2020) do call :uninst %%Y
echo UNINSTALL_RESULT: OK - restart Revit to unload RevitPulse.
pause
exit /b 0

:uninst
set "Y=%~1"
set "DIR=%ProgramData%\Autodesk\Revit\Addins\%Y%"
if exist "%DIR%\RevitPulse.addin" del /q "%DIR%\RevitPulse.addin"
if exist "%DIR%\RevitPulse\RevitPulse.dll" del /q "%DIR%\RevitPulse\RevitPulse.dll"
if exist "%DIR%\RevitPulse" rd /s /q "%DIR%\RevitPulse"
echo [OK] %Y% removed
exit /b 0
