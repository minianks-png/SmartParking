@echo off
rem Chay het:      scripts\test.bat
rem Chay mot phan: scripts\test.bat Money
cd /d "%~dp0.."
call scripts\_dotnet.bat
if errorlevel 1 (
    pause
    exit /b 1
)
dotnet run --project "tests\SmartParking.Tests\SmartParking.Tests.csproj" -- %*
pause
