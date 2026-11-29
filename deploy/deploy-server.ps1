<#
GhostX 서버 배포 (내 PC → 오라클 오사카 VM) — DEPLOY 2026-11-30. 로컬 스크립트 CI/CD.
  GitHub Actions 를 쓰지 않는 이유: VM 의 SSH(22)는 오라클 보안 목록에서 집 IP/32 만 열려 있어 GitHub 러너가 접속할 수 없음.
  그래서 이 PC 에서 ssh 로 VM 의 배포 스크립트(/opt/ghostx/bin/gx-deploy = deploy/vm/gx-deploy.sh)를 부른다.
  VM 은 공개 GitHub 리포에서 그 커밋을 받아 VM 안에서 arm64 이미지를 빌드 → compose 프로젝트 ghostx-app(game · api · admin) 교체 기동
  → /health · 7777 확인, 실패하면 이전 릴리스로 되돌림. DB(ghostx-db: gx-mysql · gx-redis)는 건드리지 않고 배포 전에 mysqldump 백업만.

  사용 (리포 루트, Windows PowerShell):
    powershell -ExecutionPolicy Bypass -File deploy/deploy-server.ps1 -Ref main            # origin/main 최신 커밋 배포 (먼저 push) — 대상 전부
    powershell -ExecutionPolicy Bypass -File deploy/deploy-server.ps1 -Ref v0.0.2-beta     # 태그 배포
    ... -Ref main -Only admin [-Icons]   관리자 서버 + 대시보드만 (game · api 컨테이너 재시작 없음 · 마이그레이션 · DB 백업 없음)  ← A6 2026-11-30
    ... -Ref <태그> -Only game,api       게임 서버 + API 만 (관리자 그대로). release.ps1 ④ 는 이렇게 불러야 함
    ... -Ref main -Only game | -Only api   하나만 (새 커밋 프로토콜이 다른 쪽과 다르면 VM 이 빌드 전에 멈춤 → game,api 같이)
    ... -Ref <커밋> -BuildOnly [-Only ..]  VM 에서 이미지 빌드만 (기동 없음 — 시험)
    ... -Rollback [-Only admin|game|api]  그 대상만 바로 전 버전으로 되돌림 (-Only 없으면 전부)
    ... -Status                     대상별 지금 · 전 버전(커밋), 컨테이너, /health, 관리자 그림
    ... -Logs game|api|admin|adminweb [-Tail 200]
    ... -Icons                      관리자 화면 그림(build/admin_icons — tools/admin/gen_admin_icons.py 생성, 원작 에셋이라 리포 밖)을 VM /opt/ghostx/admin-icons 로 올림.
                                    -Ref 와 같이 쓰면 배포 전에 올림, 혼자 쓰면 올린 뒤 관리자 서버 컨테이너만 재시작(그림 목록을 기동 때 읽음)
    ... -UpdateScripts              이 PC 의 deploy/vm/gx-deploy.sh · gx-setup.sh 를 VM /opt/ghostx/bin 에 설치 (대상별 배포를 모르는 옛 gx-deploy 를 바꿀 때 — -Only 가 자동으로 부름)
  처음 한 번 (2단계):
    ... -Setup                      VM 기초 준비(gx-setup base: caddy · buildx · iptables 80/443/7777 · /opt/ghostx/app · 스크립트) — 이 PC 의 deploy/vm 파일을 올려서 실행
    ... -InitSecrets [-Force]       VM 에 /etc/ghostx/app.env 만들기(root 600). DB 계정은 VM 의 /opt/ghostx/db/.env 에서, JWT 키는 VM 에서 새로 생성,
                                    Gmail · 관리자 첫 비밀번호는 이 PC 의 deploy/.env 에서 ssh 표준입력으로 보냄(명령줄 · 화면 · 로그에 값 없음)
    ... -ApplyCaddy [-FromLocal]    Caddyfile 적용(https://129-225-183-134.sslip.io → API, https://admin.… → 관리자 대시보드). 기본 = VM 체크아웃(마지막 배포 커밋)의 deploy/Caddyfile
    ... -AdminIp auto|<IPv4>        관리자 대시보드(https://admin.129-225-183-134.sslip.io) 허용 IP 바꾸기 — auto = 지금 SSH 로 붙은 이 PC 의 공인 IP.
                                    집 IP 가 바뀌면: 오라클 콘솔 보안 목록 22번 소스 IP 를 먼저 고치고(안 그러면 SSH 도 막힘) → -AdminIp auto
#>
param(
    [string]$Ref = '',
    # 배포 · 되돌림 대상: game · api · admin (쉼표로 여럿, 예 game,api). 비우면 전부
    [string]$Only = '',
    [switch]$Icons,
    [switch]$UpdateScripts,
    [switch]$BuildOnly,
    [switch]$Rollback,
    [switch]$Status,
    [ValidateSet('', 'game', 'api', 'admin', 'adminweb')][string]$Logs = '',
    [int]$Tail = 200,
    [switch]$Setup,
    [switch]$InitSecrets,
    [switch]$ApplyCaddy,
    [switch]$FromLocal,
    [string]$AdminIp = '',
    [switch]$Force,
    [string]$VmHost = '129.225.183.134',
    [string]$Domain = '129-225-183-134.sslip.io',
    [string]$Key = (Join-Path $HOME '.ssh\ghostx_oci'),
    [string]$User = 'ubuntu'
)
# Continue: Windows PowerShell 5.1 은 네이티브(ssh · git) stderr 를 오류로 바꿔 Stop 이면 멈춤 → 종료 코드로 직접 판단
$ErrorActionPreference = 'Continue'
try { [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false) } catch { }
$OutputEncoding = New-Object System.Text.UTF8Encoding($false)

function Fail([string]$m) { Write-Host "[오류] $m" -ForegroundColor Red; exit 1 }
function Step([string]$m) { Write-Host ''; Write-Host "##### $m" -ForegroundColor Magenta }

$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if (-not (Test-Path $Key)) { Fail "SSH 키가 없습니다: $Key" }
if (-not (Get-Command ssh -ErrorAction SilentlyContinue)) { Fail 'ssh 가 없습니다 (Windows 설정 → 선택적 기능 → OpenSSH 클라이언트).' }
$sshOpts = @('-i', $Key, '-o', 'BatchMode=yes', '-o', 'ConnectTimeout=15', '-o', 'StrictHostKeyChecking=accept-new', '-o', 'ServerAliveInterval=30')
$target = "$User@$VmHost"

function Invoke-Vm([string]$cmd, $stdin = $null) {
    # 출력은 바로 화면으로(Out-Host) — 함수 반환값에는 종료 코드만. 보낼 입력이 없으면 ssh -n (콘솔 입력을 기다리지 않게)
    if ($null -ne $stdin) { ([string]$stdin + "`n") | & ssh @sshOpts $target $cmd | Out-Host } else { & ssh -n @sshOpts $target $cmd | Out-Host }
    return $LASTEXITCODE
}
function Send-LocalScripts {
    # 이 PC 의 deploy/vm/*.sh · deploy/Caddyfile 을 VM /tmp/gx-src 로 (아직 push 안 한 스크립트로 준비할 때)
    $code = Invoke-Vm 'rm -rf /tmp/gx-src && mkdir -p /tmp/gx-src/vm'
    if ($code -ne 0) { Fail "VM 접속 실패 (ssh 종료 코드 $code) — 집 IP 가 바뀌었으면 오라클 보안 목록 22번 소스 IP 확인" }
    $files = @((Join-Path $repo 'deploy\vm\gx-deploy.sh'), (Join-Path $repo 'deploy\vm\gx-setup.sh'), (Join-Path $repo 'deploy\vm\docker-compose.app.yml'))
    & scp @sshOpts -q @files "${target}:/tmp/gx-src/vm/"
    if ($LASTEXITCODE -ne 0) { Fail 'scp 실패 (deploy/vm)' }
    & scp @sshOpts -q (Join-Path $repo 'deploy\Caddyfile') "${target}:/tmp/gx-src/"
    if ($LASTEXITCODE -ne 0) { Fail 'scp 실패 (Caddyfile)' }
    # 윈도우 체크아웃이 CRLF 여도 VM 에선 LF 로
    $null = Invoke-Vm "sed -i 's/\r$//' /tmp/gx-src/vm/*.sh /tmp/gx-src/Caddyfile"
}
function Get-OnlyArg {
    # -Only "game,api" (powershell -File 로 부르면 쉼표 목록이 문자열 하나로 옴) → 검사 후 gx-deploy 인자 " --only game,api"
    if (-not $Only) { return '' }
    $list = @($Only -split '[,\s]+' | Where-Object { $_ } | ForEach-Object { $_.ToLowerInvariant() })
    foreach ($t in $list) { if ($t -notin @('game', 'api', 'admin', 'server')) { Fail "-Only 대상 '$t' 를 모름 — game · api · admin (쉼표로 여럿, 예 -Only game,api)" } }
    return ' --only ' + (($list | Select-Object -Unique) -join ',')
}
function Install-VmScripts {
    Step 'VM 배포 스크립트 설치 (이 PC 의 deploy/vm/gx-deploy.sh · gx-setup.sh → /opt/ghostx/bin)'
    Send-LocalScripts
    $code = Invoke-Vm 'sudo install -m 755 /tmp/gx-src/vm/gx-deploy.sh /opt/ghostx/bin/gx-deploy && sudo install -m 755 /tmp/gx-src/vm/gx-setup.sh /opt/ghostx/bin/gx-setup && rm -rf /tmp/gx-src'
    if ($code -ne 0) { Fail "스크립트 설치 실패 (종료 코드 $code)" }
}
function Assert-VmTargets {
    # 옛 gx-deploy 는 --only 를 몰라 조용히 전부 배포함 → 대상별 배포 전에 표시(GX_DEPLOY_TARGETS_V1) 확인, 없으면 이 PC 의 스크립트를 설치
    $code = Invoke-Vm 'grep -q GX_DEPLOY_TARGETS_V1 /opt/ghostx/bin/gx-deploy'
    if ($code -ne 0) {
        Write-Host '  VM 의 gx-deploy 가 대상별 배포(-Only)를 모름 → 이 PC 의 deploy/vm 스크립트로 바꿉니다.' -ForegroundColor Yellow
        Install-VmScripts
        $code = Invoke-Vm 'grep -q GX_DEPLOY_TARGETS_V1 /opt/ghostx/bin/gx-deploy'
        if ($code -ne 0) { Fail 'gx-deploy 를 바꿨는데도 대상별 배포 표시가 없음 — deploy/vm/gx-deploy.sh 확인' }
    }
}
function Send-Icons {
    # 관리자 화면 그림 (원작 에셋 가공물 — 공개 리포에 넣지 않음). build/admin_icons → VM /opt/ghostx/admin-icons (통째로 바꿈)
    $src = Join-Path $repo 'build\admin_icons'
    if (-not (Test-Path (Join-Path $src 'index.json'))) { Fail "관리자 그림이 없습니다: $src — 먼저 python -I -X utf8 tools/admin/gen_admin_icons.py" }
    Step "관리자 그림 올리기 ($src → /opt/ghostx/admin-icons)"
    $tgz = Join-Path $env:TEMP 'gx_admin_icons.tgz'
    if (Test-Path $tgz) { Remove-Item $tgz -Force }
    & tar -czf $tgz -C $src .
    if ($LASTEXITCODE -ne 0) { Fail 'tar 묶기 실패' }
    Write-Host "  묶음 $([math]::Round((Get-Item $tgz).Length / 1MB, 1)) MB"
    & scp @sshOpts -q $tgz "${target}:/tmp/gx_admin_icons.tgz"
    if ($LASTEXITCODE -ne 0) { Fail 'scp 실패 (관리자 그림)' }
    Remove-Item $tgz -Force
    # 새 폴더에 풀고 바꿔 끼움 · 관리자 컨테이너(uid 1655)가 읽게 644/755
    $cmd = 'set -e; sudo rm -rf /opt/ghostx/admin-icons.new; sudo mkdir -p /opt/ghostx/admin-icons.new; sudo tar -xzf /tmp/gx_admin_icons.tgz -C /opt/ghostx/admin-icons.new; ' +
        'sudo chown -R root:root /opt/ghostx/admin-icons.new; sudo find /opt/ghostx/admin-icons.new -type d -exec chmod 755 {} +; sudo find /opt/ghostx/admin-icons.new -type f -exec chmod 644 {} +; ' +
        'sudo rm -rf /opt/ghostx/admin-icons.old; if [ -d /opt/ghostx/admin-icons ]; then sudo mv /opt/ghostx/admin-icons /opt/ghostx/admin-icons.old; fi; sudo mv /opt/ghostx/admin-icons.new /opt/ghostx/admin-icons; ' +
        'sudo rm -rf /opt/ghostx/admin-icons.old; rm -f /tmp/gx_admin_icons.tgz; echo "   VM 그림 $(sudo du -sh /opt/ghostx/admin-icons | cut -f1)"'
    $code = Invoke-Vm $cmd
    if ($code -ne 0) { Fail "VM 에서 그림 풀기 실패 (종료 코드 $code)" }
}
function Test-Public {
    Step "이 PC 에서 공개 주소 확인 (https://$Domain · $Domain`:7777)"
    try {
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        $r = Invoke-WebRequest -UseBasicParsing -TimeoutSec 15 "https://$Domain/health"
        Write-Host "  /health $($r.StatusCode): $($r.Content)" -ForegroundColor Green
    } catch { Write-Host "  [경고] https://$Domain/health 실패: $($_.Exception.Message) — Caddy 적용(-ApplyCaddy) · 인증서 발급 · iptables 443 확인" -ForegroundColor Yellow }
    $c = New-Object Net.Sockets.TcpClient
    try {
        $ok = $c.ConnectAsync($Domain, 7777).Wait(5000) -and $c.Connected
        if ($ok) { Write-Host "  게임 $Domain`:7777 접속 ok" -ForegroundColor Green } else { Write-Host "  [경고] 게임 $Domain`:7777 접속 실패 (5초)" -ForegroundColor Yellow }
    } catch { Write-Host "  [경고] 게임 $Domain`:7777 접속 실패: $($_.Exception.Message)" -ForegroundColor Yellow }
    finally { $c.Dispose() }
    # 관리자 대시보드: 허용 IP(이 PC)면 200/3xx, 아니면 403
    try {
        $r = Invoke-WebRequest -UseBasicParsing -TimeoutSec 15 -MaximumRedirection 0 "https://admin.$Domain/login" -ErrorAction Stop
        Write-Host "  관리자 대시보드 https://admin.$Domain $($r.StatusCode) (이 PC 허용됨)" -ForegroundColor Green
    } catch {
        $code = $null; try { $code = [int]$_.Exception.Response.StatusCode } catch { }
        if ($code -ge 300 -and $code -lt 400) { Write-Host "  관리자 대시보드 https://admin.$Domain $code (이 PC 허용됨)" -ForegroundColor Green }
        elseif ($code -eq 403) { Write-Host "  [경고] 관리자 대시보드 403 — 이 PC IP 가 허용 목록에 없음: deploy/deploy-server.ps1 -AdminIp auto" -ForegroundColor Yellow }
        else { Write-Host "  [경고] 관리자 대시보드 확인 실패: $($_.Exception.Message)" -ForegroundColor Yellow }
    }
}

# ---------------------------------------------------------------- 갈래
if ($Setup) {
    Step 'VM 기초 준비 (gx-setup base) — DB 컨테이너는 건드리지 않음'
    Send-LocalScripts
    $code = Invoke-Vm 'sudo bash /tmp/gx-src/vm/gx-setup.sh base --from /tmp/gx-src/vm'
    $null = Invoke-Vm 'rm -rf /tmp/gx-src'
    if ($code -ne 0) { Fail "gx-setup base 실패 (종료 코드 $code) — 위 로그 확인" }
    exit 0
}
if ($InitSecrets) {
    Step 'VM 운영 비밀값 /etc/ghostx/app.env 만들기 (값은 화면에 안 찍음)'
    $envPath = Join-Path $repo 'deploy\.env'
    $lines = @()
    if (Test-Path $envPath) {
        foreach ($l in Get-Content $envPath -Encoding UTF8) {
            if ($l -match '^(GMAIL_USER|GMAIL_APP_PASSWORD|ADMIN_INITIAL_PASSWORD)=(.+)$') { $lines += $l }
        }
    }
    Write-Host "  이 PC 의 deploy/.env 에서 보낼 키: $(@($lines | ForEach-Object { ($_ -split '=', 2)[0] }) -join ', ')"
    $cmd = 'sudo /opt/ghostx/bin/gx-setup secrets' + $(if ($Force) { ' --force' } else { '' })
    $code = Invoke-Vm $cmd ($lines -join "`n")
    $lines = $null
    if ($code -ne 0) { Fail "gx-setup secrets 실패 (종료 코드 $code)" }
    exit 0
}
if ($ApplyCaddy) {
    Step "Caddy 적용 (https://$Domain → API 127.0.0.1:5000)"
    if ($FromLocal) { Send-LocalScripts; $code = Invoke-Vm 'sudo bash /tmp/gx-src/vm/gx-setup.sh caddy --from /tmp/gx-src/vm' }
    else { $code = Invoke-Vm 'sudo /opt/ghostx/bin/gx-setup caddy' }
    if ($code -ne 0) { Fail "gx-setup caddy 실패 (종료 코드 $code)" }
    exit 0
}
if ($AdminIp) {
    Step "관리자 대시보드 허용 IP 바꾸기 ($AdminIp)"
    if ($AdminIp -eq 'auto') {
        # VM 의 SSH_CLIENT = 이 PC 의 공인 IP (sudo 가 환경을 지우기 전에 ubuntu 셸에서 펼침)
        $code = Invoke-Vm 'sudo /opt/ghostx/bin/gx-setup admin-ip "${SSH_CLIENT%% *}"'
    } elseif ($AdminIp -match '^\d{1,3}(\.\d{1,3}){3}(/\d{1,2})?$') {
        $code = Invoke-Vm "sudo /opt/ghostx/bin/gx-setup admin-ip $AdminIp"
    } else { Fail "-AdminIp 는 auto 또는 IPv4(예 1.2.3.4, 1.2.3.0/24)" }
    if ($code -ne 0) { Fail "허용 IP 바꾸기 실패 (종료 코드 $code)" }
    exit 0
}
if ($UpdateScripts) { Install-VmScripts; exit 0 }
if ($Status) { exit (Invoke-Vm 'sudo /opt/ghostx/bin/gx-deploy --status') }
if ($Logs) { exit (Invoke-Vm "sudo /opt/ghostx/bin/gx-deploy --logs $Logs $Tail") }
$onlyArg = Get-OnlyArg
if ($Rollback) {
    Step "바로 전 버전으로 되돌리기$(if ($Only) { " (대상 $Only)" } else { ' (전부)' })"
    Assert-VmTargets
    $code = Invoke-Vm ('sudo /opt/ghostx/bin/gx-deploy --rollback' + $onlyArg)
    if ($code -ne 0) { Fail "되돌리기 실패 (종료 코드 $code)" }
    Test-Public
    exit 0
}
if ($Icons -and -not $Ref) {
    Send-Icons
    Step '관리자 서버 컨테이너만 재시작 (그림 목록을 기동 때 읽음 — game · api 는 그대로)'
    $code = Invoke-Vm 'sudo docker restart gx-app-admin >/dev/null && echo "   gx-app-admin 재시작"'
    if ($code -ne 0) { Fail "gx-app-admin 재시작 실패 (종료 코드 $code) — 관리자 컨테이너가 없으면 -Ref main -Only admin 으로 배포" }
    exit 0
}

# ---------------------------------------------------------------- 배포
if (-not $Ref) { Fail '-Ref 가 필요합니다 (main · 태그 v0.0.2-beta · 커밋 해시). 대상만: -Only admin | game,api. 다른 갈래: -Status -Logs -Rollback -Icons -UpdateScripts -Setup -InitSecrets -ApplyCaddy' }
if ($Ref -notmatch '^[A-Za-z0-9._/-]+$') { Fail "Ref 형식이 이상합니다: $Ref" }

Step "배포 대상 확인 ($Ref)"
Push-Location $repo
try {
    & git fetch --quiet origin --tags
    if ($LASTEXITCODE -ne 0) { Fail 'git fetch origin 실패 — 네트워크 · GitHub 확인' }
    if ($Ref -eq 'main') {
        $local = (& git rev-parse HEAD).Trim()
        $remote = (& git rev-parse origin/main).Trim()
        if ($local -ne $remote) {
            & git merge-base --is-ancestor $local $remote
            if ($LASTEXITCODE -ne 0) { Write-Host "  [경고] 이 PC 의 HEAD($($local.Substring(0,12)))가 아직 push 되지 않았습니다 — VM 은 origin/main($($remote.Substring(0,12)))을 배포합니다." -ForegroundColor Yellow }
        }
        Write-Host "  origin/main = $($remote.Substring(0,12)) $((& git log -1 --format=%s $remote))"
    } else {
        $remoteTag = & git ls-remote --tags origin "refs/tags/$Ref"
        if ($remoteTag) { Write-Host "  원격 태그 $Ref 있음" }
        elseif ($Ref -match '^[0-9a-f]{7,40}$') { Write-Host "  커밋 $Ref (VM 이 origin 에서 찾음 — push 된 커밋이어야 함)" }
        else { Fail "원격(origin)에 태그 $Ref 가 없습니다 — push 했는지 확인 (git push origin $Ref)" }
    }
} finally { Pop-Location }

# 새 compose(대상별 GX_TAG_GAME · _API · _ADMIN)는 새 gx-deploy 가 있어야 채워짐 → -Only 가 없어도 항상 확인
Assert-VmTargets
if ($Icons) { Send-Icons }

Step "VM 배포 실행 ($target, gx-deploy $Ref$onlyArg$(if ($BuildOnly) { ' --build-only' }))"
$started = Get-Date
$cmd = "sudo /opt/ghostx/bin/gx-deploy $Ref$onlyArg" + $(if ($BuildOnly) { ' --build-only' } else { '' })
$code = Invoke-Vm $cmd
$mins = [math]::Round(((Get-Date) - $started).TotalMinutes, 1)
if ($code -ne 0) { Fail "VM 배포 실패 (종료 코드 $code, $mins 분) — 위 VM 로그 확인. 상태: deploy/deploy-server.ps1 -Status" }
if (-not $BuildOnly) { Test-Public }
Write-Host ''
$what = if ($Only) { "대상 $Only" } else { '전부(game · api · admin)' }
Write-Host "완료 ($mins 분): $Ref $what $(if ($BuildOnly) { '빌드만' } else { "배포 — API https://$Domain · 게임 $Domain`:7777 · 상태: -Status" })" -ForegroundColor Green
exit 0
