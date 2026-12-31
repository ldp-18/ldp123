@echo off
setlocal EnableExtensions DisableDelayedExpansion
chcp 65001 >nul
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo Windows .NET Framework 4.8 is required.
    goto failed
)
set "ATTEMPTS=0"
:staging
set /a ATTEMPTS+=1 >nul
if %ATTEMPTS% GTR 5 goto failed
set "STAGE=%TEMP%\LdpBuild-%RANDOM%-%RANDOM%-%RANDOM%"
mkdir "%STAGE%" 2>nul || goto staging
pushd "%~dp0" || goto failed
set "FLAGS=/nologo /codepage:65001 /optimize+ /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll"
set "SRC=src\Program.cs src\Store.cs src\Setup.cs src\Desktop.cs src\Library.cs src\Turns.cs src\PrivateSync.cs src\Connections.cs src\Management.cs"
echo Building LDP Public...
"%CSC%" %FLAGS% /target:exe /main:LdpPublic.Program "/out:%STAGE%\LdpPublic.exe" %SRC% || goto cleanupError
"%CSC%" %FLAGS% /target:winexe /main:LdpPublic.Window "/out:%STAGE%\Library.exe" %SRC% || goto cleanupError
"%STAGE%\LdpPublic.exe" install "%~dp0." || goto cleanupError
popd
del /q "%STAGE%\LdpPublic.exe" "%STAGE%\Library.exe"
rd "%STAGE%"
exit /b 0
:cleanupError
popd
if exist "%STAGE%\LdpPublic.exe" del /q "%STAGE%\LdpPublic.exe"
if exist "%STAGE%\Library.exe" del /q "%STAGE%\Library.exe"
rd "%STAGE%"
:failed
echo Installation did not finish. Check the message above.
if not defined LDP_PUBLIC_SANDBOX pause
exit /b 1
