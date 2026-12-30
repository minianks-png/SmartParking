@echo off
cd /d "%~dp0.."
rem Mo hai app WPF va trang web, dung cac bien moi truong da dat truoc do.
call scripts\_app.bat SmartParking.DesktopApp "%CD%\src\App\SmartParking.DesktopApp\SmartParking.DesktopApp.csproj"
call scripts\_app.bat SmartParking.IotSimulator "%CD%\src\Device\SmartParking.IotSimulator\SmartParking.IotSimulator.csproj"
start "" "%SMARTPARKING_API_BASE%/"
