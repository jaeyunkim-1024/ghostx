# 게임 서버 컨테이너 스크립트 공용 (game-start/stop/rebuild/logs.ps1 이 점-소싱). 직접 실행하지 말 것
# ($ErrorActionPreference='Stop' 는 쓰지 않음 — PowerShell 5.1 은 docker 의 stderr 출력만으로도 멈춤. 실패는 종료 코드로 throw)
$script:GxCompose = Join-Path $PSScriptRoot 'docker-compose.yml'
$script:GxEnvFile = Join-Path $PSScriptRoot '.env'
# docker 출력(컨테이너 로그 = UTF-8)이 PowerShell 5.1 에서 깨지지 않게
try { [Console]::OutputEncoding = [System.Text.Encoding]::UTF8; $OutputEncoding = [System.Text.Encoding]::UTF8 } catch { }

function Assert-GxDocker {
    docker info --format '{{.ServerVersion}}' *> $null
    if ($LASTEXITCODE -ne 0) { throw 'Docker Desktop 이 실행 중이 아닙니다. 먼저 Docker Desktop 을 켜세요.' }
}

function Assert-GxEnv {
    if (-not (Test-Path $GxEnvFile)) { throw 'deploy/.env 가 없습니다. .env.example 을 복사해 값을 넣으세요.' }
    $keys = Get-Content $GxEnvFile -Encoding UTF8 | Where-Object { $_ -match '^\s*([A-Z_]+)\s*=\s*\S' } | ForEach-Object { $Matches[1] }
    foreach ($k in 'MYSQL_USER', 'MYSQL_PASSWORD', 'JWT_KEY') {
        if ($keys -notcontains $k) { throw "deploy/.env 에 $k 값이 없습니다. (JWT_KEY 는 '. deploy/dev-env.ps1' 한 번 실행하면 생성)" }
    }
}

# 호스트에서 dotnet run 으로 띄운 게임 서버가 7777 을 잡고 있으면 컨테이너와 충돌
function Assert-GxNoHostGameServer {
    $owners = Get-NetTCPConnection -State Listen -LocalPort 7777 -ErrorAction SilentlyContinue |
        ForEach-Object { Get-Process -Id $_.OwningProcess -ErrorAction SilentlyContinue } |
        Where-Object { $_.ProcessName -notmatch '^(com\.docker|docker|vpnkit|wslrelay|wsl)' }
    if ($owners) {
        throw ("호스트 프로세스가 7777 을 쓰고 있습니다: " + (($owners | ForEach-Object { "$($_.ProcessName)($($_.Id))" }) -join ', ') +
               " — dotnet run 게임 서버를 먼저 끄세요 (Ctrl+C).")
    }
}

# 단순 함수($args) — [Parameter] 를 붙이면 -d 가 공용 매개변수 -Debug 로 먹혀 docker 에 안 넘어감
function Invoke-GxCompose {
    $a = @($args)
    & docker compose -f $GxCompose --profile game @a
    if ($LASTEXITCODE -ne 0) { throw "docker compose $($a -join ' ') 실패 (종료 코드 $LASTEXITCODE)" }
}

function Wait-GxHealthy([int] $TimeoutSec = 90) {
    $end = (Get-Date).AddSeconds($TimeoutSec)
    while ((Get-Date) -lt $end) {
        $st = docker inspect -f '{{.State.Status}} {{if .State.Health}}{{.State.Health.Status}}{{end}}' gx-game 2>$null
        if ($st -match '^running healthy') { Write-Host "gx-game 정상 (TCP 7777 응답)"; return }
        if ($st -match '^(exited|dead)') { break }
        Start-Sleep -Seconds 2
    }
    docker logs --tail 40 gx-game
    throw "gx-game 이 ${TimeoutSec}초 안에 정상 상태가 되지 않았습니다 (위 로그 확인). 상태: $st"
}
