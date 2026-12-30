@echo off
title SmartParking
rem Mo server + DesktopApp + IoT Simulator + trang web tren cung mot may.
cd /d "%~dp0"
call scripts\_server.bat
if errorlevel 1 (
    pause
    exit /b 1
)
call scripts\_apps.bat
