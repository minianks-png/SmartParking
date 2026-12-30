param([switch]$Remove)
# Tao shortcut tren Desktop (hoac xoa voi -Remove). Neu chuyen thu muc du an, hay chay lai.
$ErrorActionPreference='Stop'
$root=Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$icons=Join-Path $root 'src\Shared\SmartParking.Ui\Icons'
$desktop=[Environment]::GetFolderPath('DesktopDirectory')
Add-Type -AssemblyName Microsoft.VisualBasic

function Move-ToRecycleBin([string]$name){
    $link=Join-Path $desktop ($name+'.lnk')
    if(-not (Test-Path -LiteralPath $link)){ return }
    [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteFile($link,'OnlyErrorDialogs','SendToRecycleBin')
    Write-Host "Da dua vao Thung rac: $name"
}

# Ten shortcut, file chay, icon
$items=@(
    @('SmartParking','1_CHAY_TREN_MAY_NAY.bat','SmartParking.ico'),
    @('SmartParking - May chu LAN','2_MAY_CHU_LAN.bat','Server.ico'),
    @('SmartParking - Ket noi may chu','3_MAY_KHAC_KET_NOI.bat','Connect.ico'),
    @('SmartParking - Desktop App','scripts\desktop.bat','DesktopApp.ico'),
    @('SmartParking - IoT Simulator','scripts\iot.bat','IotSimulator.ico')
)
# Shortcut do cac ban truoc cua du an tao ra
$old=@(
    'SmartParking - Full System','SmartParking - Local Server','SmartParking - LAN Server',
    'SmartParking - Traffic Simulator','SmartParking - Client (may khac)','SmartParking - Chay tren may nay'
)

$old | ForEach-Object { Move-ToRecycleBin $_ }
if($Remove){ $items | ForEach-Object { Move-ToRecycleBin $_[0] }; exit 0 }

$shell=New-Object -ComObject WScript.Shell
foreach($item in $items){
    $target=Join-Path $root $item[1]
    $icon=Join-Path $icons $item[2]
    foreach($file in $target,$icon){ if(-not (Test-Path -LiteralPath $file)){ throw "Thieu file $file" } }
    $s=$shell.CreateShortcut((Join-Path $desktop ($item[0]+'.lnk')))
    $s.TargetPath=$target
    $s.Arguments=''
    $s.WorkingDirectory=$root
    $s.IconLocation="$icon,0"
    $s.Save()
    Write-Host "Da tao: $($item[0])"
}

# Bao Windows ve lai icon
$refresh=Join-Path $env:SystemRoot 'System32\ie4uinit.exe'
if(Test-Path -LiteralPath $refresh){ & $refresh -show }
Write-Host 'Xong. Neu icon cu van hien, bam F5 tren Desktop.'
