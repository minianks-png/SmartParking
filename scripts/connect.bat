@echo off
cd /d "%~dp0.."
rem Hoi dia chi va ma ket noi, luu vao client_connection.bat roi mo app.
echo Nhap thong tin dang hien tren cua so "SmartParking Server" cua may chu.
set "SP_IP="
set "SP_KEY="
set /p "SP_IP=Dia chi server (vi du 192.168.1.10): "
set /p "SP_KEY=Ma ket noi: "
if not defined SP_IP goto missing
if not defined SP_KEY goto missing
(
    echo @echo off
    echo set "SMARTPARKING_API_BASE=http://%SP_IP%:8080"
    echo set "SMARTPARKING_MQTT_HOST=%SP_IP%"
    echo set "SMARTPARKING_MQTT_PORT=1883"
    echo set "SP_MQTT_USER=smartparking"
    echo set "SP_MQTT_PASSWORD=%SP_KEY%"
    echo set "SP_API_TOKEN=%SP_KEY%"
) > client_connection.bat
call scripts\client.bat
exit /b %ERRORLEVEL%
:missing
echo Can nhap ca dia chi va ma ket noi.
pause
exit /b 1
