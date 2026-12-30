@echo off
dotnet --list-sdks 2>nul | findstr /B "10." >nul
if errorlevel 1 (
    echo Can cai .NET 10 SDK: https://dotnet.microsoft.com/download/dotnet/10.0
    exit /b 1
)
exit /b 0
