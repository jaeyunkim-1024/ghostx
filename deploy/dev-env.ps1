# 로컬 개발용: deploy/.env 의 DB 계정으로 이 PowerShell 세션에 연결 문자열을 넣는다.
# 사용 (리포 루트에서):  . deploy/dev-env.ps1   ← 앞의 점(.) 필수 (현재 세션에 적용)
# 그다음: dotnet run --project server/src/GhostX.Api            (시작 시 마이그레이션 적용)
#        dotnet run --project server/src/GhostX.Api -- --migrate (적용만 하고 끝)
$envFile = Join-Path $PSScriptRoot ".env"
if (-not (Test-Path $envFile)) { Write-Error "deploy/.env 가 없습니다. .env.example 을 복사해 비밀번호를 정하세요."; return }

$vals = @{}
foreach ($line in Get-Content $envFile) {
    if ($line -match '^\s*#' -or $line -notmatch '=') { continue }
    $k, $v = $line -split '=', 2
    $vals[$k.Trim()] = $v.Trim()
}
$user = $vals['MYSQL_USER']; $pw = $vals['MYSQL_PASSWORD']
if (-not $user -or -not $pw) { Write-Error "deploy/.env 에 MYSQL_USER / MYSQL_PASSWORD 가 필요합니다."; return }

$env:ConnectionStrings__GhostX = "Server=127.0.0.1;Port=3306;Database=ghostx;User ID=$user;Password=$pw;SslMode=None;AllowPublicKeyRetrieval=True;CharSet=utf8mb4"
Write-Host "ConnectionStrings__GhostX 설정됨 (user=$user, db=ghostx @127.0.0.1:3306)"
