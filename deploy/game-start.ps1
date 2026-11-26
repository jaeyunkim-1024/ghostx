# 게임 서버 컨테이너(gx-game) 켜기. 이미지가 없으면 빌드부터. MySQL·Redis 가 꺼져 있으면 같이 켬.
#   .\deploy\game-start.ps1            켜기 (이미 켜져 있으면 그대로)
#   .\deploy\game-start.ps1 -Restart   다시 시작 — data/*.csv·maps json 을 고친 뒤 (이미지 다시 빌드 안 함)
# 서버 코드를 고쳤으면 game-rebuild.ps1. 호스트 dotnet run 으로 돌리려면 먼저 game-stop.ps1.
param([switch] $Restart)
. (Join-Path $PSScriptRoot 'game-common.ps1')

Assert-GxDocker
Assert-GxEnv
$running = (docker inspect -f '{{.State.Running}}' gx-game 2>$null) -eq 'true'
if (-not $running) { Assert-GxNoHostGameServer }

if ($Restart -and $running) {
    Write-Host 'gx-game 다시 시작 (정상 종료 → 저장 → 시작)...'
    Invoke-GxCompose restart game
} else {
    Invoke-GxCompose up -d game
}
Wait-GxHealthy
docker logs --tail 15 gx-game
