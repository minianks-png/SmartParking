@echo off
cd /d "%~dp0.."
call scripts\_server.bat
if errorlevel 1 (
    pause
    exit /b 1
)
call scripts\_app.bat SmartParking.IotSimulator "%CD%\src\Device\SmartParking.IotSimulator\SmartParking.IotSimulator.csproj"
