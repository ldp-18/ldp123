@echo off
setlocal EnableExtensions DisableDelayedExpansion
chcp 65001 >nul
set "ROOT=%LOCALAPPDATA%\LdpPublic"
if defined LDP_PUBLIC_SANDBOX set "ROOT=%LDP_PUBLIC_SANDBOX%\LdpPublic"
if not exist "%ROOT%\LdpPublic.exe" (
    echo Run install.cmd first.
    if not defined LDP_PUBLIC_SANDBOX pause
    exit /b 1
)
"%ROOT%\LdpPublic.exe" disconnect
set "RESULT=%ERRORLEVEL%"
if not defined LDP_PUBLIC_SANDBOX pause
exit /b %RESULT%
