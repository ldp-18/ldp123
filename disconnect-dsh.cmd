@echo off
setlocal EnableExtensions DisableDelayedExpansion
if defined LDP_PUBLIC_SANDBOX exit /b 2
echo Close the DeepSeek Harness desktop app first.
if not exist "%LOCALAPPDATA%\LdpPublic\dsh-plugin\package.json" (
    echo Run install.cmd first.
    pause
    exit /b 1
)
where dsh >nul 2>nul
if errorlevel 1 (
    echo The dsh command was not found. See dsh-plugin\README.md.
    pause
    exit /b 1
)
call dsh plugin --profile desktop remove @local/ldp-public
set "RESULT=%ERRORLEVEL%"
pause
exit /b %RESULT%
