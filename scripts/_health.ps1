param([switch]$Wait,[switch]$Lan)
# Ma thoat: 0 = san sang, 1 = chua chay, 2 = cong bi chuong trinh khac chiem, 3 = dang chay nhung khong o che do LAN.
$ErrorActionPreference='Stop'
$p=[IO.Path]::GetFullPath($env:SP_WPF_DB).ToLowerInvariant()
$sha=[Security.Cryptography.SHA256]::Create()
try { $expected=[BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($p))).Replace('-','').ToLowerInvariant() }
finally { $sha.Dispose() }
$deadline=if($Wait){(Get-Date).AddSeconds(60)}else{Get-Date}
do {
    try {
        $h=Invoke-RestMethod -Uri ($env:SMARTPARKING_API_BASE+'/api/health') -TimeoutSec 2
        if($h.mode -ne 'linked' -or $h.runtime -notlike 'C#*' -or $h.mqtt_port -ne [int]$env:SP_MQTT_PORT -or $h.database_id -ne $expected){
            Write-Host 'Cong dang duoc server khac su dung. Hay dong cua so server do roi chay lai.'
            exit 2
        }
        if($Lan -and -not $h.lan){
            Write-Host 'Server dang chay o che do mot may. Hay dong cua so "SmartParking Server" roi chay lai.'
            exit 3
        }
        exit 0
    } catch { if(-not $Wait){exit 1}; Start-Sleep -Milliseconds 400 }
} while((Get-Date) -lt $deadline)
Write-Host 'Server khong khoi dong duoc. Xem loi trong cua so "SmartParking Server".'
exit 1
