@echo off
rem One-shot build for RevitPulse (3 versions) and RevitWatch (pure ASCII + CRLF).
call "%~dp0build.cmd" < nul
if errorlevel 1 goto fail
call "%~dp0build_watch.cmd" < nul
if errorlevel 1 goto fail
"%~dp0..\RevitWatch.exe" -SelfTest
echo ALL_BUILD_OK
pause
exit /b 0
:fail
echo ALL_BUILD_FAILED
pause
exit /b 1
