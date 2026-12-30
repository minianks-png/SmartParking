$ErrorActionPreference = "Stop"

# Dong goi DesktopApp thanh file chay san, may nhan vien khong can cai .NET.
# DesktopApp van can may chu dang chay (2_MAY_CHU_LAN.bat).
$Root = Split-Path -Parent $PSScriptRoot
$Project = Join-Path $Root "src\App\SmartParking.DesktopApp\SmartParking.DesktopApp.csproj"
$Folder = Join-Path $Root "publish\SmartParking"
$Zip = Join-Path $Root "publish\SmartParking-Windows-x64.zip"

if (Get-Process SmartParking.DesktopApp -ErrorAction SilentlyContinue) {
    throw "DesktopApp dang mo. Hay dong lai roi chay lenh nay lan nua."
}
foreach ($Old in $Folder, $Zip) {
    if (Test-Path $Old) { Remove-Item $Old -Recurse -Force }
}

dotnet publish $Project -c Release -r win-x64 --self-contained true -p:DebugType=None -o "$Folder\app"
if ($LASTEXITCODE -ne 0) { throw "Dong goi that bai." }

# Hoi dia chi may chu o lan dau, cac lan sau mo thang app.
Set-Content -Path (Join-Path $Folder "MO_SMARTPARKING.bat") -Encoding Ascii -Value @'
@echo off
cd /d "%~dp0"
if exist ket_noi.bat goto open
echo Nhap thong tin dang hien tren cua so "SmartParking Server" cua may chu.
set /p "SP_IP=Dia chi server (vi du 192.168.1.10): "
set /p "SP_KEY=Ma ket noi: "
(
    echo set "SMARTPARKING_API_BASE=http://%SP_IP%:8080"
    echo set "SMARTPARKING_MQTT_HOST=%SP_IP%"
    echo set "SMARTPARKING_MQTT_PORT=1883"
    echo set "SP_MQTT_USER=smartparking"
    echo set "SP_MQTT_PASSWORD=%SP_KEY%"
    echo set "SP_API_TOKEN=%SP_KEY%"
) > ket_noi.bat
:open
call ket_noi.bat
start "" "app\SmartParking.DesktopApp.exe"
'@

Compress-Archive -Path "$Folder\*" -DestinationPath $Zip -Force
Write-Host ""
Write-Host "Da dong goi: $Zip"
Write-Host "Chep sang may khac, giai nen roi mo MO_SMARTPARKING.bat. Doi may chu thi xoa file ket_noi.bat."
