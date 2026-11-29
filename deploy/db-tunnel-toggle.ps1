# 클라우드 DB 터널 켜기/끄기 토글 (바탕화면 "GhostX DB 터널.bat" 에서 실행)
#   꺼져 있으면 → db-tunnel.ps1 을 숨김 창으로 실행하고 3306 포트가 열릴 때까지 확인
#   켜져 있으면 → 터널 루프(powershell)와 ssh 를 종료
$ErrorActionPreference = 'Stop'
$deployDir = if ($env:GX_DEPLOY_DIR) { $env:GX_DEPLOY_DIR } else { $PSScriptRoot }
$tunnelScript = Join-Path $deployDir 'db-tunnel.ps1'

function Get-TunnelProcs {
    Get-CimInstance Win32_Process | Where-Object {
        ($_.Name -eq 'powershell.exe' -and $_.CommandLine -like '*db-tunnel.ps1*') -or
        ($_.Name -eq 'ssh.exe' -and $_.CommandLine -like '*ghostx_oci*')
    }
}

function Stop-Tunnel {
    foreach ($p in Get-TunnelProcs) {
        try { Stop-Process -Id $p.ProcessId -Force -ErrorAction Stop } catch {}
    }
}

$running = @(Get-TunnelProcs)
if ($running.Count -gt 0) {
    Stop-Tunnel
    Write-Host '[DB 터널] 꺼짐' -ForegroundColor Yellow
    Start-Sleep -Seconds 2
    exit 0
}

# 켜기 전: 포트를 다른 프로그램(로컬 docker 컨테이너 등)이 쓰고 있는지 확인
foreach ($port in 3306, 6379) {
    if (Get-NetTCPConnection -State Listen -LocalPort $port -ErrorAction SilentlyContinue) {
        Write-Host "[DB 터널] 실패: 로컬 $port 포트를 이미 다른 프로그램이 쓰고 있습니다." -ForegroundColor Red
        Write-Host "  로컬 컨테이너라면 'docker stop gx-mysql gx-redis' 후 다시 실행하세요."
        Read-Host '엔터를 누르면 닫힙니다'
        exit 1
    }
}

Start-Process powershell -WindowStyle Hidden -ArgumentList @(
    '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$tunnelScript`""
)

Write-Host '[DB 터널] 연결 중...'
for ($i = 0; $i -lt 15; $i++) {
    Start-Sleep -Seconds 1
    $mysql = Get-NetTCPConnection -State Listen -LocalPort 3306 -ErrorAction SilentlyContinue
    $redis = Get-NetTCPConnection -State Listen -LocalPort 6379 -ErrorAction SilentlyContinue
    if ($mysql -and $redis) {
        Write-Host '[DB 터널] 켜짐  (MySQL 127.0.0.1:3306 · Redis 127.0.0.1:6379)' -ForegroundColor Green
        Write-Host '  끄려면 바탕화면 아이콘을 다시 더블클릭하세요.'
        Start-Sleep -Seconds 2
        exit 0
    }
}

# 15초 안에 포트가 안 열림 → 숨은 재연결 루프가 남지 않게 정리하고 원인 안내
Stop-Tunnel
Write-Host '[DB 터널] 실패: 15초 안에 연결되지 않았습니다. 터널을 정리했습니다.' -ForegroundColor Red
Write-Host '  - 인터넷 연결 확인'
Write-Host '  - 집 IP 가 바뀌었다면 오라클 보안 목록의 22번 포트 소스 IP 수정 필요'
Write-Host "  - 직접 확인: powershell -ExecutionPolicy Bypass -File `"$tunnelScript`""
Read-Host '엔터를 누르면 닫힙니다'
exit 1
