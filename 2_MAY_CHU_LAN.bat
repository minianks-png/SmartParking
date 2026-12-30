@echo off
title SmartParking - May chu LAN
rem May nay lam server cho cac may khac trong cung mang, dong thoi mo day du cac app.
cd /d "%~dp0"
netsh advfirewall firewall show rule name="SmartParking LAN" >nul 2>nul
if errorlevel 1 (
    echo Lan dau can mo tuong lua cho cong 8080 va 1883. Hay bam Yes khi Windows hoi.
    powershell -NoProfile -Command "try { Start-Process -FilePath '%~dp0scripts\firewall.bat' -Verb RunAs -Wait } catch { }"
)
call scripts\_server.bat lan
if errorlevel 1 (
    pause
    exit /b 1
)
call scripts\_apps.bat
echo.
echo Cua so "SmartParking Server" dang hien DIA CHI va MA KET NOI cho may khac.
echo Tren may khac, chay 3_MAY_KHAC_KET_NOI.bat hoac mo trinh duyet.
pause
