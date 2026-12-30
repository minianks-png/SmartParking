@echo off
cd /d "%~dp0.."
if exist client_connection.bat (call client_connection.bat) else call scripts\_env.bat
dotnet run --project "src\Server\SmartParking.LocalServer\SmartParking.LocalServer.csproj" -c Release --no-launch-profile -- simulate %*
pause
