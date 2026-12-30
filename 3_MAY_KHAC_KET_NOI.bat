@echo off
title SmartParking - Ket noi den may chu
cd /d "%~dp0"
if not exist client_connection.bat goto new
call client_connection.bat
echo May chu da luu: %SMARTPARKING_API_BASE%
set "ANSWER="
set /p "ANSWER=Nhan Enter de dung lai, hoac go M roi Enter de nhap may chu moi: "
if /i "%ANSWER%"=="M" goto new
call scripts\client.bat
exit /b
:new
call scripts\connect.bat
