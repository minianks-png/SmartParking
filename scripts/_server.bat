@echo off
cd /d "%~dp0.."
rem Dung lai server neu dang chay; neu chua thi build roi mo trong cua so rieng. Tham so "lan" = cho may khac ket noi.
call scripts\_env.bat
set "LANFLAG="
set "LANARG="
if /i "%~1"=="lan" set "LANFLAG=-Lan"
if /i "%~1"=="lan" set "LANARG=--lan"
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\_health.ps1 %LANFLAG%
if errorlevel 2 exit /b 1
if not errorlevel 1 exit /b 0
call scripts\_dotnet.bat
if errorlevel 1 exit /b 1
echo Dang build server...
dotnet build "src\Server\SmartParking.LocalServer\SmartParking.LocalServer.csproj" -c Release --nologo -v q
if errorlevel 1 exit /b 1
start "SmartParking Server" /D "%CD%" cmd /k call scripts\server.bat %LANARG%
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\_health.ps1 -Wait %LANFLAG%
exit /b %ERRORLEVEL%
