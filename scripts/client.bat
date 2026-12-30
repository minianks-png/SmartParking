@echo off
cd /d "%~dp0.."
rem Mo app tren may khac bang thong tin da luu.
call client_connection.bat
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\_check-remote.ps1
if errorlevel 1 (
    echo Neu dia chi hoac ma da doi, chay lai 3_MAY_KHAC_KET_NOI.bat va go M.
    pause
    exit /b 1
)
call scripts\_dotnet.bat
if errorlevel 1 (
    echo Chua co .NET SDK, chi mo trang web. Nhap ma ket noi o lan mo dau tien.
    start "" "%SMARTPARKING_API_BASE%/"
    pause
    exit /b 0
)
call scripts\_apps.bat
