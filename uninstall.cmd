@echo off
setlocal EnableExtensions DisableDelayedExpansion
chcp 65001 >nul
set "ROOT=%LOCALAPPDATA%\LdpPublic"
if defined LDP_PUBLIC_SANDBOX set "ROOT=%LDP_PUBLIC_SANDBOX%\LdpPublic"
if not exist "%ROOT%\LdpPublic.exe" exit /b 1
if not defined LDP_PUBLIC_SANDBOX (
    echo Close Library, Codex and DeepSeek Harness first. Your local data will be kept.
    choice /C YN /M "Remove LDP Public and its managed AI connections"
    if errorlevel 2 exit /b 0
)
set "STAGE=%TEMP%\LdpRemove-%RANDOM%-%RANDOM%-%RANDOM%"
mkdir "%STAGE%" || exit /b 1
copy /b "%ROOT%\LdpPublic.exe" "%STAGE%\LdpPublic.exe" >nul || exit /b 1
"%STAGE%\LdpPublic.exe" uninstall
set "RESULT=%ERRORLEVEL%"
del /q "%STAGE%\LdpPublic.exe"
rd "%STAGE%"
if not defined LDP_PUBLIC_SANDBOX pause
exit /b %RESULT%
