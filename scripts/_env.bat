@echo off
rem Bien moi truong cho cac app chay ngay tren may server.
if not defined SP_WPF_DB set "SP_WPF_DB=%CD%\data\shared.sqlite3"
if not defined SP_HTTP_PORT set "SP_HTTP_PORT=8080"
if not defined SP_MQTT_PORT set "SP_MQTT_PORT=1883"
set "SMARTPARKING_API_BASE=http://127.0.0.1:%SP_HTTP_PORT%"
set "SMARTPARKING_MQTT_HOST=127.0.0.1"
set "SMARTPARKING_MQTT_PORT=%SP_MQTT_PORT%"

