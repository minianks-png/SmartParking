@echo off
rem Build roi mo mot app WPF. Tham so: %1 = ten app, %2 = duong dan file csproj.
cd /d "%~dp0.."
set "APP_EXE=%~dp2bin\Release\net10.0-windows\%~1.exe"
tasklist /FI "IMAGENAME eq %~1.exe" /NH /FO CSV 2>nul | find /I "%~1.exe" >nul
if not errorlevel 1 if exist "%APP_EXE%" (
    echo %~1 dang mo san, bo qua buoc build.
    goto open
)
echo Dang build %~1...
dotnet build "%~2" -c Release --nologo -v q
if errorlevel 1 (
    echo Build %~1 bi loi. Xem dong bao loi o tren.
    pause
    exit /b 1
)
:open
start "" /D "%CD%" "%APP_EXE%"
exit /b 0
