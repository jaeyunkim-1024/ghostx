# 서버 코드(server/src/GhostX.GameServer·Server.Core·Shared, deploy/db/migrations)를 고친 뒤: 이미지 다시 빌드 + 컨테이너 교체.
# 옛 컨테이너는 정상 종료(저장) 후 새 이미지로 바뀜. data/ 만 고쳤으면 game-start.ps1 -Restart 로 충분.
. (Join-Path $PSScriptRoot 'game-common.ps1')

Assert-GxDocker
Assert-GxEnv
$running = (docker inspect -f '{{.State.Running}}' gx-game 2>$null) -eq 'true'
if (-not $running) { Assert-GxNoHostGameServer }

Invoke-GxCompose build game
# 2026-11-29~ MySQL·Redis = 오라클 클라우드(SSH 터널 deploy/db-tunnel.ps1 → 127.0.0.1:3306/6379). 로컬 mysql·redis 컨테이너는 켜지 않음(포트 충돌).
foreach ($p in 3306, 6379) {
    if (-not (Get-NetTCPConnection -State Listen -LocalPort $p -ErrorAction SilentlyContinue)) {
        throw "127.0.0.1:$p 가 열려 있지 않습니다 — 클라우드 DB 터널을 먼저 켜세요: powershell -ExecutionPolicy Bypass -File deploy/db-tunnel.ps1"
    }
}
# game 만 새 이미지로 강제 교체 (--no-deps)
Invoke-GxCompose up -d --no-deps --force-recreate game
Wait-GxHealthy
docker logs --tail 15 gx-game
