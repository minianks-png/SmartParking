@echo off
cd /d "%~dp0.."
call scripts\_server.bat
if errorlevel 1 (
    pause
    exit /b 1
)
start "" "%SMARTPARKING_API_BASE%/"
