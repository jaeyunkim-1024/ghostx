# 로컬 개발용: deploy/.env 값을 이 PowerShell 세션의 환경변수로 넣는다 (값은 화면에 출력하지 않음).
# 사용 (리포 루트에서):  . deploy/dev-env.ps1   ← 앞의 점(.) 필수 (현재 세션에 적용)
# 그다음: dotnet run --project server/src/GhostX.Api            (시작 시 마이그레이션 적용, http://127.0.0.1:5000)
#        dotnet run --project server/src/GhostX.Api -- --migrate (적용만 하고 끝)
#
#   .env 키                → 환경변수
#   MYSQL_USER/PASSWORD    → ConnectionStrings__GhostX
#   JWT_KEY                → Jwt__Key            (없으면 무작위로 만들어 .env 에 추가)
#   GMAIL_USER             → Mail__GmailUser     (비어 있으면 API 는 개발 모드: 인증 코드를 로그에 출력)
#   GMAIL_APP_PASSWORD     → Mail__GmailAppPassword
$envFile = Join-Path $PSScriptRoot ".env"
if (-not (Test-Path $envFile)) { Write-Error "deploy/.env 가 없습니다. .env.example 을 복사해 비밀번호를 정하세요."; return }

function Read-GxEnv {
    $vals = @{}
    foreach ($line in Get-Content $envFile -Encoding UTF8) {
        if ($line -match '^\s*#' -or $line -notmatch '=') { continue }
        $k, $v = $line -split '=', 2
        $vals[$k.Trim()] = $v.Trim()
    }
    return $vals
}
$vals = Read-GxEnv

$user = $vals['MYSQL_USER']; $pw = $vals['MYSQL_PASSWORD']
if (-not $user -or -not $pw) { Write-Error "deploy/.env 에 MYSQL_USER / MYSQL_PASSWORD 가 필요합니다."; return }
# DB = 운영 DB ghostx 직접 (사용자 결정 2026-11-30: 로컬 · 개발계 DB 없음, 개발도 클라우드 ghostx 에 직접 연결)
$env:ConnectionStrings__GhostX = "Server=127.0.0.1;Port=3306;Database=ghostx;User ID=$user;Password=$pw;SslMode=None;AllowPublicKeyRetrieval=True;CharSet=utf8mb4"
# API 통합 테스트용 별도 DB (테스트가 테이블을 비우므로 개발 DB 와 분리). 없으면 DB 테스트는 건너뜀
$env:GX_TEST_DB = "Server=127.0.0.1;Port=3306;Database=ghostx_test;User ID=$user;Password=$pw;SslMode=None;AllowPublicKeyRetrieval=True;CharSet=utf8mb4"

if (-not $vals['JWT_KEY']) {
    $bytes = New-Object byte[] 48
    [System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
    $key = [Convert]::ToBase64String($bytes)
    Add-Content -Path $envFile -Encoding UTF8 -Value "`n# API·게임 서버 공용 JWT 서명 키 (dev-env.ps1 이 자동 생성). 바꾸면 기존 로그인 토큰이 모두 무효`nJWT_KEY=$key"
    $vals['JWT_KEY'] = $key
    Write-Host "JWT_KEY 를 새로 만들어 deploy/.env 에 추가했습니다."
}
$env:Jwt__Key = $vals['JWT_KEY']

# 채팅 Redis (docker compose 의 gx-redis, 127.0.0.1 전용·비밀번호 없음). 게임 서버 테스트도 같은 Redis 의 테스트 전용 채널 사용
$env:Redis__Connection = "127.0.0.1:6379"
$env:GX_TEST_REDIS = "127.0.0.1:6379"
# 요괴병기 스킬 습득 레벨 = 운영과 같게 지킴 (QA 32, 2026-11-29 — 사용자가 실사용자처럼 테스트). 개발용 습득 레벨 무시는 꺼 둠.
# 다시 켜려면(개발 확인용만, 운영 배포 금지) 아래 줄 주석을 풀고 docker-compose.yml game 의 같은 줄도 풀기.
# 클라(에디터 · 개발 빌드)는 Unity 를 띄운 셸에 같은 환경변수가 있을 때만 따라감 (TownController.Combat DevSkillAnyLevel)
# $env:GX_DEV_SKILL_ANY_LEVEL = "1"
# 이 셸에 예전 값이 남아 있으면 지움 (같은 셸에서 dev-env 를 다시 불러도 운영과 같게)
Remove-Item Env:GX_DEV_SKILL_ANY_LEVEL -ErrorAction SilentlyContinue

$env:Mail__GmailUser = $vals['GMAIL_USER']
$env:Mail__GmailAppPassword = $vals['GMAIL_APP_PASSWORD']
$mail = if ($vals['GMAIL_USER'] -and $vals['GMAIL_APP_PASSWORD']) { "Gmail SMTP" } else { "개발 모드(코드를 로그에 출력)" }

# 관리자 서버 (admin-server, Spring Boot): 같은 DB 계정. 관리자 테스트는 ghostx_test_admin DB 를 씀
$env:SPRING_DATASOURCE_USERNAME = $user
$env:SPRING_DATASOURCE_PASSWORD = $pw
# .env 의 ADMIN_INITIAL_PASSWORD (10자 이상) → admin_account 가 비어 있을 때만 'admin' 생성에 쓰임. 없으면 생성 안 함
$env:GX_ADMIN_INITIAL_PASSWORD = $vals['ADMIN_INITIAL_PASSWORD']

Write-Host "환경변수 설정됨: DB(user=$user, ghostx @127.0.0.1:3306) · JWT 키 · 메일 $mail"
