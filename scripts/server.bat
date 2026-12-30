@echo off
cd /d "%~dp0.."
call scripts\_dotnet.bat
if errorlevel 1 (
    pause
    exit /b 1
)
call scripts\_env.bat
dotnet run --project "src\Server\SmartParking.LocalServer\SmartParking.LocalServer.csproj" -c Release --no-launch-profile -- %*
if errorlevel 1 pause
