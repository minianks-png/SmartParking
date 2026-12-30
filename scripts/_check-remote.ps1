# Kiem tra HTTP, ma ket noi va cong MQTT truoc khi mo app tren may khac.
$ErrorActionPreference='Stop'
$base=$env:SMARTPARKING_API_BASE
try { $h=Invoke-RestMethod -Uri "$base/api/health" -TimeoutSec 5 }
catch { Write-Host "Khong ket noi duoc $base. Kiem tra: 2_MAY_CHU_LAN.bat dang chay, hai may cung mang, tuong lua da mo (scripts\firewall.bat)."; exit 1 }
if($h.mode -ne 'linked'){ Write-Host 'Server khong chay o che do linked.'; exit 1 }
try { Invoke-RestMethod -Uri "$base/api/dashboard" -Headers @{Authorization="Bearer $env:SP_API_TOKEN"} -TimeoutSec 5 | Out-Null }
catch { Write-Host 'Ma ket noi khong dung.'; exit 1 }
$tcp=New-Object Net.Sockets.TcpClient
try { if(-not $tcp.ConnectAsync($env:SMARTPARKING_MQTT_HOST,[int]$env:SMARTPARKING_MQTT_PORT).Wait(5000)){ throw 'timeout' } }
catch { Write-Host "Web da thong nhung cong MQTT $env:SMARTPARKING_MQTT_PORT bi chan. Hay chay scripts\firewall.bat tren may server."; exit 1 }
finally { $tcp.Dispose() }
Write-Host "Da ket noi server $base"
exit 0
