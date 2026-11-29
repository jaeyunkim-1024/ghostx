# 클라우드 DB(오라클 오사카 VM 의 MySQL + Redis) 로 가는 SSH 터널. 2026-11-29~ 개발 DB·Redis 는 클라우드가 원본.
# 사용 (리포 루트에서):  powershell -ExecutionPolicy Bypass -File deploy/db-tunnel.ps1
#   → 이 창을 켜 두는 동안 127.0.0.1:3306 = 클라우드 MySQL, 127.0.0.1:6379 = 클라우드 Redis (끊기면 5초 뒤 자동 재연결)
#   → dev-env.ps1 · 관리자 서버 · 테스트의 접속 문자열(127.0.0.1:3306 계정 gx / 127.0.0.1:6379)은 그대로 사용
# 로컬 컨테이너가 같은 포트를 쓰고 있으면 먼저 끄기:  docker stop gx-mysql gx-redis   (데이터는 볼륨에 남음)
# 클라우드 MySQL·Redis 는 VM 안 127.0.0.1 에만 열려 있음 → 인터넷에서 직접 못 붙고 이 터널(22번, 키 전용, 집 IP 만)로만 접속
param(
    [int]$MysqlPort = 3306,
    [int]$RedisPort = 6379,
    [string]$VmHost = "129.225.183.134",
    [string]$Key = (Join-Path $HOME ".ssh\ghostx_oci")
)

if (-not (Test-Path $Key)) { Write-Error "SSH 키가 없습니다: $Key"; exit 1 }

foreach ($p in @($MysqlPort, $RedisPort)) {
    if (Get-NetTCPConnection -State Listen -LocalPort $p -ErrorAction SilentlyContinue) {
        Write-Error "로컬 $p 포트를 이미 쓰는 프로그램이 있습니다(로컬 gx-mysql / gx-redis 컨테이너일 가능성). 'docker stop gx-mysql gx-redis' 후 다시 실행하세요."
        exit 1
    }
}

Write-Host "클라우드 터널 시작: MySQL 127.0.0.1:$MysqlPort · Redis 127.0.0.1:$RedisPort → $VmHost (Ctrl+C 로 종료)"
while ($true) {
    & ssh -i $Key -N `
        -o ExitOnForwardFailure=yes `
        -o ServerAliveInterval=30 -o ServerAliveCountMax=3 `
        -o StrictHostKeyChecking=accept-new `
        -L "127.0.0.1:${MysqlPort}:127.0.0.1:3306" `
        -L "127.0.0.1:${RedisPort}:127.0.0.1:6379" "ubuntu@$VmHost"
    Write-Host "터널이 끊겼습니다(종료 코드 $LASTEXITCODE). 5초 뒤 다시 연결합니다. 집 IP 가 바뀌었다면 오라클 보안 목록의 22번 소스 IP 를 고쳐야 합니다."
    Start-Sleep -Seconds 5
}
