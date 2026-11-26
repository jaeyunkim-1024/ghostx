# 서버 코드(server/src/GhostX.GameServer·Server.Core·Shared, deploy/db/migrations)를 고친 뒤: 이미지 다시 빌드 + 컨테이너 교체.
# 옛 컨테이너는 정상 종료(저장) 후 새 이미지로 바뀜. data/ 만 고쳤으면 game-start.ps1 -Restart 로 충분.
. (Join-Path $PSScriptRoot 'game-common.ps1')

Assert-GxDocker
Assert-GxEnv
$running = (docker inspect -f '{{.State.Running}}' gx-game 2>$null) -eq 'true'
if (-not $running) { Assert-GxNoHostGameServer }

Invoke-GxCompose build game
# MySQL·Redis 는 꺼져 있을 때만 켬(이미 켜져 있으면 손대지 않음). game 만 새 이미지로 강제 교체 (--no-deps: DB·Redis 재생성 방지)
Invoke-GxCompose up -d --wait mysql redis
Invoke-GxCompose up -d --no-deps --force-recreate game
Wait-GxHealthy
docker logs --tail 15 gx-game
