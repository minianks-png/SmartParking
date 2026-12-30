@echo off
rem Can quyen Administrator. Chi mo cho cac may cung mang LAN (LocalSubnet).
net session >nul 2>nul
if errorlevel 1 (
    echo Hay bam chuot phai vao file nay va chon "Run as administrator".
    pause
    exit /b 1
)
netsh advfirewall firewall delete rule name="SmartParking LAN" >nul 2>nul
if /i "%~1"=="remove" (
    echo Da dong cong cua SmartParking.
    pause
    exit /b 0
)
netsh advfirewall firewall add rule name="SmartParking LAN" dir=in action=allow protocol=TCP localport=8080,1883 remoteip=localsubnet
exit /b %ERRORLEVEL%
