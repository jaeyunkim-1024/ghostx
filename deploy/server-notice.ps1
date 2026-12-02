<#
운영 게임 서버에 배포 안내 · 배포 종료 명령 넣기 (2026-12-03 사용자 요청 — release.ps1 이 부름, 손으로도 가능).
  server_command 대기열(설계 06 §4-8)에 한 줄 → 게임 서버가 5초마다 읽어 실행 → status 1(완료) · 2(실패) 를 기다림.
  DB 는 VM 의 gx-mysql 컨테이너에 ssh + docker exec 로(비밀번호는 컨테이너 환경변수 MYSQL_ROOT_PASSWORD — 이 스크립트 · 화면 · 명령줄에 값 없음).

  사용 (리포 루트, Windows PowerShell):
    powershell -ExecutionPolicy Bypass -File deploy/server-notice.ps1 -Type NOTICE_ALL -Text "서버 업데이트를 올리는 중입니다."
    powershell -ExecutionPolicy Bypass -File deploy/server-notice.ps1 -Type SHUTDOWN_NOTICE      # 「잠시 후 서버 배포로 인해 10초 뒤 강제 종료됩니다.」 → 10초 뒤 저장 · 접속 종료
  NOTICE_ALL      접속자 전원에게 화면 가운데 위 알림 (채팅 X). 문장은 100자까지.
  SHUTDOWN_NOTICE 전원에게 종료 안내 + 새 접속 막음 → 10초 뒤 모든 캐릭터 저장(이어하기 포함) · 접속 끊기 → 이어하기 DB 기록이 끝나면 완료.
                  서버가 10분 안에 바뀌지 않으면(배포 실패) 서버가 스스로 접속을 다시 받음.
  종료 코드: 0 완료 · 2 서버가 실패로 처리(옛 서버라 명령을 모름 등 — 결과 문구 출력) · 3 시간 안에 처리 안 됨(넣은 줄은 취소해 둠 — 새 서버가 나중에 읽지 않게) · 1 접속 · DB 오류
  payload.issuedAt = DB 시각(UNIX_TIMESTAMP()) — 서버는 60초보다 오래된 명령은 실행하지 않음(취소 못 한 줄을 새 서버가 읽는 일 방지).
#>
param(
    [ValidateSet('NOTICE_ALL', 'SHUTDOWN_NOTICE')][string]$Type = 'NOTICE_ALL',
    [string]$Text = '',
    [int]$TimeoutSec = 0,
    [string]$Db = 'ghostx',
    [string]$VmHost = '129.225.183.134',
    [string]$Key = (Join-Path $HOME '.ssh\ghostx_oci'),
    [string]$User = 'ubuntu'
)
$ErrorActionPreference = 'Continue'
try { [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false) } catch { }
$OutputEncoding = New-Object System.Text.UTF8Encoding($false)

function Say([string]$m, [string]$c = 'Gray') { Write-Host "  $m" -ForegroundColor $c }

if (-not (Test-Path $Key)) { Say "[오류] SSH 키가 없습니다: $Key" 'Red'; exit 1 }
if ($Db -notmatch '^[A-Za-z0-9_]+$') { Say "[오류] DB 이름 형식이 이상합니다: $Db" 'Red'; exit 1 }
$Text = $Text.Trim()
if ($Type -eq 'NOTICE_ALL') {
    if (-not $Text) { Say '[오류] NOTICE_ALL 은 -Text 가 필요합니다.' 'Red'; exit 1 }
    if ($Text.Length -gt 100) { Say "[오류] 알림 문장이 너무 깁니다 ($($Text.Length)자, 100자까지)." 'Red'; exit 1 }
}
if ($TimeoutSec -le 0) { $TimeoutSec = if ($Type -eq 'SHUTDOWN_NOTICE') { 75 } else { 25 } }   # 폴링 5초 + (종료: 10초 대기 + 저장)

$sshOpts = @('-i', $Key, '-o', 'BatchMode=yes', '-o', 'ConnectTimeout=15', '-o', 'StrictHostKeyChecking=accept-new')
$target = "$User@$VmHost"
# 큰따옴표 없이(Windows PowerShell 5.1 이 네이티브 인자 속 큰따옴표를 지움) — 비밀번호는 컨테이너 안에서 펼침
$mysql = "docker exec -i gx-mysql sh -c 'MYSQL_PWD=`$MYSQL_ROOT_PASSWORD exec mysql -uroot --default-character-set=utf8mb4 -N -B $Db'"

function Invoke-Sql([string]$sql) {
    $out = ($sql + "`n") | & ssh @sshOpts $target $mysql 2>&1
    return @{ Code = $LASTEXITCODE; Out = @($out | ForEach-Object { "$_" } | Where-Object { $_ -notmatch '^\s*$' }) }
}
function Sq([string]$s) { "'" + ($s -replace '\\', '\\' -replace "'", "''") + "'" }   # 정규식 \ 하나 → 글자 \\ (MySQL 문자열 안 역슬래시) · ' → ''

$payload = if ($Type -eq 'NOTICE_ALL') { "JSON_OBJECT('text', $(Sq $Text), 'issuedAt', UNIX_TIMESTAMP())" } else { "JSON_OBJECT('issuedAt', UNIX_TIMESTAMP())" }
$r = Invoke-Sql "INSERT INTO server_command (type, payload) VALUES ('$Type', $payload); SELECT LAST_INSERT_ID();"
$id = 0
if ($r.Code -eq 0) { $last = @($r.Out | Where-Object { $_ -match '^\d+$' }) | Select-Object -Last 1; if ($last) { $id = [long]$last } }
if ($id -le 0) {
    Say "[오류] server_command 넣기 실패 (ssh 종료 코드 $($r.Code)): $($r.Out -join ' / ')" 'Red'
    exit 1
}
$shown = if ($Text) { " · '$Text'" } else { '' }
Say "운영 명령 $Type 넣음 (cmd_id $id$shown) — 게임 서버 처리 대기 (최대 $TimeoutSec 초)"

$sw = [Diagnostics.Stopwatch]::StartNew()
while ($sw.Elapsed.TotalSeconds -lt $TimeoutSec) {
    Start-Sleep -Seconds 2
    $q = Invoke-Sql "SELECT status, IFNULL(result, '') FROM server_command WHERE cmd_id = $id;"
    if ($q.Code -ne 0 -or $q.Out.Count -eq 0) { continue }
    $cols = $q.Out[-1] -split "`t", 2
    $status = [int]$cols[0]
    $result = if ($cols.Count -gt 1) { $cols[1] } else { '' }
    if ($status -eq 1) { Say "게임 서버 처리 완료 ($([math]::Round($sw.Elapsed.TotalSeconds))초): $result" 'Green'; exit 0 }
    if ($status -eq 2) {
        $why = if ($result -match '알 수 없는 명령') { ' — 지금 돌고 있는 서버가 이 명령을 모르는 옛 버전' } else { '' }
        Say "[경고] 게임 서버가 실패로 처리: $result$why" 'Yellow'
        exit 2
    }
}
# 시간 초과: 아직 대기(0)면 취소 — 다음에 뜨는 서버가 지난 명령을 읽지 않게 (서버도 60초 넘은 명령은 실행 안 함)
$c = Invoke-Sql "UPDATE server_command SET status = 2, result = '배포 스크립트가 취소 (처리 시간 초과)', processed_at = NOW() WHERE cmd_id = $id AND status = 0; SELECT ROW_COUNT();"
$cancelled = ($c.Code -eq 0 -and ($c.Out | Select-Object -Last 1) -eq '1')
Say "[경고] $TimeoutSec 초 안에 게임 서버가 처리하지 않음 (서버가 꺼져 있거나 명령 폴링이 멈춤)$(if ($cancelled) { ' — 넣은 줄은 취소함' } else { ' — 그사이 처리됐거나 취소 실패, server_command 확인' })" 'Yellow'
exit 3
