# 게임 서버 컨테이너(gx-game) 로그 보기 (UTF-8 한글 그대로). 시각은 docker 기록 시각(UTC, Z)
#   .\deploy\game-logs.ps1              마지막 200줄 + 계속 따라감 (Ctrl+C 로 나감 — 서버는 안 꺼짐)
#   .\deploy\game-logs.ps1 -Tail 50 -NoFollow
param([int] $Tail = 200, [switch] $NoFollow)
. (Join-Path $PSScriptRoot 'game-common.ps1')

Assert-GxDocker
$a = @('logs', '--timestamps', '--tail', "$Tail")
if (-not $NoFollow) { $a += '--follow' }
& docker @a gx-game
