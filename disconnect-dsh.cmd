@echo off
setlocal EnableExtensions DisableDelayedExpansion
chcp 65001 >nul
if defined LDP_PUBLIC_SANDBOX exit /b 2
echo Close the DeepSeek Harness desktop app first.
if not exist "%LOCALAPPDATA%\LdpPublic\LdpPublic.exe" (
    echo Run install.cmd first.
    pause
    exit /b 1
)
"%LOCALAPPDATA%\LdpPublic\LdpPublic.exe" disconnect-dsh
set "RESULT=%ERRORLEVEL%"
pause
exit /b %RESULT%
