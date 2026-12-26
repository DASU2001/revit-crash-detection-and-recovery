@echo off
rem One-shot build for RevitPulse (3 versions), RevitWatch and Setup.exe (pure ASCII + CRLF).
call "%~dp0build.cmd" < nul
if errorlevel 1 goto fail
call "%~dp0build_watch.cmd" < nul
if errorlevel 1 goto fail
call "%~dp0..\Setup\build_setup.cmd" < nul
if errorlevel 1 goto fail
findstr /C:"RESULT=PASS" "%~dp0..\selftest.log" >nul
if errorlevel 1 goto fail
echo ALL_BUILD_OK
pause
exit /b 0
:fail
echo ALL_BUILD_FAILED
pause
exit /b 1
