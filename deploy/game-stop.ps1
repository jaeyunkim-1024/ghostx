# 게임 서버 컨테이너(gx-game) 끄기 — SIGTERM → Ctrl+C 와 같은 정상 종료(접속자 Kick, 남은 캐릭터 저장). 최대 40초 기다림.
# MySQL·Redis 는 그대로 둠. 끈 뒤에는 호스트에서 dotnet run --project server/src/GhostX.GameServer 로 돌려도 됨.
# (restart: unless-stopped 라도 여기서 끈 컨테이너는 Docker 재시작 때 다시 켜지지 않음)
. (Join-Path $PSScriptRoot 'game-common.ps1')

Assert-GxDocker
Invoke-GxCompose stop game
docker logs --tail 8 gx-game
Write-Host 'gx-game 꺼짐.'
