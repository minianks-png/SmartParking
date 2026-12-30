@echo off
cd /d "%~dp0.."
call scripts\_server.bat
if errorlevel 1 (
    pause
    exit /b 1
)
call scripts\_app.bat SmartParking.DesktopApp "%CD%\src\App\SmartParking.DesktopApp\SmartParking.DesktopApp.csproj"
