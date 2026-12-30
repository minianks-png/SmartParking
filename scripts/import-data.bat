@echo off
cd /d "%~dp0.."
echo Dong server va app truoc khi nhap. Lenh nay khong ghi de: neu data\shared.sqlite3 da co, hay doi ten file do truoc.
call scripts\_env.bat
set "SOURCE="
set /p "SOURCE=Thu muc du an cu hoac file shared.sqlite3: "
if not defined SOURCE exit /b 1
set "SOURCE=%SOURCE:"=%"
dotnet run --project "src\Server\SmartParking.LocalServer\SmartParking.LocalServer.csproj" -c Release --no-launch-profile -- import "%SOURCE%"
pause
