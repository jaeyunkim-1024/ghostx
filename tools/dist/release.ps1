<#
GhostX 배포 한 번에 (LAUNCH 2026-11-29 · DEPLOY 2026-11-30 SemVer · 서버 배포 연결) — 사용자가 Unity 배포 빌드를 한 뒤 이것 하나만 실행

  ※ 외부 게시(GitHub Releases + 운영 서버 교체)다 — 사용자 확인 뒤 실행.

  사용 (리포 루트, Windows PowerShell):
    powershell -ExecutionPolicy Bypass -File tools/dist/release.ps1 -Version 0.0.2-beta [-NotesFile <노트.md>] [-Notes "바뀐 점"] [-ApiBase https://<서버>] [-Draft] [-SkipServer] [-AllowDirty]

  -Version (필수, 기본값 없음): SemVer — 태그 v<버전>, 런처 · 게임 manifest · release.json 버전 문자열이 모두 같은 값.
           '-' 접미사(0.0.2-beta 등)가 있으면 GitHub Pre-release. 번호는 사용자가 정한다(스크립트가 지어내지 않음).
  -NotesFile (이슈 #8): 여러 줄 릴리스 노트 md(UTF-8) — `## 고친 점` · `- 항목` 한 줄씩 · 빈 줄. publish_release.ps1 로 그대로 넘김(-Notes 와 같이 쓰면 파일 다음에 붙음).
  순서:
    1. 확인 — 버전 형식 · 같은 태그 릴리스가 이미 있는지 · release.config.json 의 apiBase(운영 API, -ApiBase 로 덮어씀, 127.0.0.1 거부)
       · gh 로그인 · 지금 HEAD 가 origin/main 에 push 됐는지 · server/ data/ deploy/ client/ launcher/ 에 커밋 안 한 변경이 없는지(-AllowDirty 로 무시)
       → 게임(로컬 Unity 빌드) · 서버(VM 이 GitHub 에서 받는 커밋)가 같은 커밋에서 나오게.
    2. make_release.ps1 -Source github -Version — Unity 빌드 확인 · 게임 zip 조각 · game_manifest.json · 런처 exe · release.json → build/dist/
    3. publish_release.ps1 -Target <HEAD 커밋> — 태그 v<버전> 릴리스를 그 커밋에 만들고 파일 올림(2GB 조각 · 해시 확인)
    4. 서버 배포 — deploy/deploy-server.ps1 -Ref v<버전> (VM 이 그 태그를 받아 VM 안에서 이미지 빌드 → DB 백업 → 교체 → /health · 7777 확인, 실패 시 되돌림)
       -SkipServer 면 건너뜀(서버는 나중에 deploy/deploy-server.ps1 -Ref v<버전>).
  친구들 런처: 켤 때 GitHub 에서 최신 릴리스(사전 릴리스 포함 최고 SemVer) release.json 확인 → 새 런처면 받아서 바꾸고 다시 열림 → 로그인 뒤 새 게임 조각 받기.
  서버를 먼저 올리든 게임을 먼저 올리든 런처가 막힘 없이 안내한다(서버 프로토콜 ≠ 게임 → [게임 시작] 대신 안내 · [다시 확인]).
#>
param(
    [string]$Version = '',
    [string]$ApiBase = '',
    [string]$Notes = '',
    [string]$NotesFile = '',
    [switch]$Draft,
    [switch]$SkipServer,
    [switch]$AllowDirty
)
# Continue: Windows PowerShell 5.1 은 네이티브(git · gh) stderr 를 오류로 바꿔 Stop 이면 멈춤 → 종료 코드로 직접 판단
$ErrorActionPreference = 'Continue'
function Fail([string]$m) {
    Write-Host "[오류] $m" -ForegroundColor Red
    exit 1
}
function Step([string]$m) { Write-Host ''; Write-Host "##### $m" -ForegroundColor Magenta }

$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
# 노트 파일(이슈 #8): 리포로 옮기기 전에 실행한 곳 기준으로 절대 경로로 — 없으면 빌드 · 게시 전에 멈춤
if ($NotesFile) {
    if (-not (Test-Path -LiteralPath $NotesFile -PathType Leaf)) { Fail "노트 파일이 없습니다: $NotesFile" }
    $NotesFile = (Resolve-Path -LiteralPath $NotesFile).Path
}
Set-Location $repo
$cfgPath = Join-Path $PSScriptRoot 'release.config.json'

# ---------------------------------------------------------------- 1. 확인
Step '1/4 확인'
$Version = $Version.Trim() -replace '^[vV]', ''
if (-not $Version) { Fail '-Version 이 필요합니다 (SemVer, 예: -Version 0.0.2-beta). 기본값은 없습니다 — 릴리스 번호는 사용자가 정합니다.' }
if ($Version -notmatch '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(-[0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*)?$') { Fail "버전이 SemVer 형식이 아닙니다: '$Version' (예: 0.0.2-beta · 0.1.0)" }
$tag = "v$Version"
if (-not (Test-Path $cfgPath)) { Fail "설정 파일이 없습니다: $cfgPath" }
$cfg = Get-Content $cfgPath -Raw -Encoding UTF8 | ConvertFrom-Json
if (-not $ApiBase) { $ApiBase = [string]$cfg.apiBase }
if (-not $ApiBase) { Fail "운영 API 주소가 비어 있습니다 — $cfgPath 의 apiBase 를 채우거나 -ApiBase https://<서버>." }
if ($ApiBase -notmatch '^https?://') { Fail "apiBase 가 주소 형식이 아닙니다: $ApiBase" }
if ($ApiBase -match '127\.0\.0\.1|localhost') { Fail "apiBase 가 이 PC 주소입니다 ($ApiBase) — 친구 PC 에서 접속할 수 없습니다." }
$partMB = if ($cfg.partSizeMB) { [int]$cfg.partSizeMB } else { 1900 }
if (-not (Get-Command gh -ErrorAction SilentlyContinue)) { Fail 'GitHub CLI(gh)가 없습니다.' }
& gh auth status *> $null
if ($LASTEXITCODE -ne 0) { Fail 'gh 로그인이 필요합니다 (gh auth login).' }

& git fetch --quiet origin --tags
if ($LASTEXITCODE -ne 0) { Fail 'git fetch origin 실패' }
$head = (& git rev-parse HEAD).Trim()
& git merge-base --is-ancestor $head origin/main
if ($LASTEXITCODE -ne 0) { Fail "지금 HEAD($($head.Substring(0,12)))가 origin/main 에 없습니다 — 먼저 커밋 · push (서버는 GitHub 의 커밋을 받아 빌드)." }
$dirty = @(& git status --porcelain --untracked-files=no -- server data deploy client launcher)
if ($dirty.Count -gt 0 -and -not $AllowDirty) {
    $dirty | Select-Object -First 10 | ForEach-Object { Write-Host "    $_" }
    Fail "커밋 안 한 변경이 $($dirty.Count)개 있습니다 — 게임(로컬 빌드)과 서버(커밋)가 달라질 수 있음. 커밋 · push 하거나 -AllowDirty."
}
$remoteTag = (& git ls-remote --tags origin "refs/tags/$tag")
if ($remoteTag) {
    $tagCommit = (& git rev-parse "$tag^{commit}" 2>$null)
    if ($tagCommit -and $tagCommit.Trim() -ne $head) { Fail "태그 $tag 가 이미 다른 커밋($($tagCommit.Trim().Substring(0,12)))에 있습니다 — 새 버전 번호를 쓰세요." }
    Write-Host "  [주의] 태그 $tag 가 이미 있음(같은 커밋) → 같은 릴리스에 파일을 덮어 올립니다." -ForegroundColor Yellow
}
Write-Host "  버전 $Version (태그 $tag$(if ($Version.Contains('-')) { ', Pre-release' })) · 커밋 $($head.Substring(0,12)) · 운영 API $ApiBase · 조각 $partMB MB"

# ---------------------------------------------------------------- 2. 배포 파일 만들기
Step '2/4 배포 파일 만들기 (make_release -Source github)'
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'make_release.ps1') -Source github -Version $Version -ApiBase $ApiBase -PartSizeMB $partMB
if ($LASTEXITCODE -ne 0) { Fail 'make_release.ps1 실패 — 위 오류를 확인하세요.' }

# ---------------------------------------------------------------- 3. GitHub Releases
Step '3/4 GitHub Releases 에 올리기 (publish_release)'
$pubArgs = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $PSScriptRoot 'publish_release.ps1'), '-Target', $head)
if ($Notes) { $pubArgs += @('-Notes', $Notes) }
if ($NotesFile) { $pubArgs += @('-NotesFile', $NotesFile) }
if ($Draft) { $pubArgs += '-Draft' }
& powershell @pubArgs
if ($LASTEXITCODE -ne 0) { Fail 'publish_release.ps1 실패 — 위 오류를 확인하세요. (이미 올라간 파일은 다시 실행하면 덮어씀)' }

# ---------------------------------------------------------------- 4. 서버 배포 (3-3)
function Deploy-Server {
    # 로컬 스크립트 CI/CD: VM 의 SSH 는 집 IP 전용이라 GitHub Actions 대신 이 PC 에서 ssh 로 VM 배포 스크립트를 부른다.
    # 순서는 자유 — 서버가 실패해도 GitHub 릴리스는 남고, 런처는 서버 프로토콜과 게임이 다르면 안내 · [다시 확인].
    if ($SkipServer) { Write-Host "  -SkipServer — 건너뜀. 나중에: powershell -ExecutionPolicy Bypass -File deploy/deploy-server.ps1 -Ref $tag" -ForegroundColor Yellow; return $true }
    if ($Draft) { Write-Host "  -Draft — 초안 릴리스는 태그가 아직 없을 수 있어 서버 배포를 건너뜀. 게시 뒤: deploy/deploy-server.ps1 -Ref $tag" -ForegroundColor Yellow; return $true }
    & git fetch --quiet origin --tags | Out-Host
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $repo 'deploy\deploy-server.ps1') -Ref $tag -Only game,api | Out-Host
    return ($LASTEXITCODE -eq 0)
}
Step "4/4 서버 배포 (deploy/deploy-server.ps1 -Ref $tag)"
$serverOk = Deploy-Server

$rel = Get-Content (Join-Path $repo 'build\dist\release.json') -Raw -Encoding UTF8 | ConvertFrom-Json
Write-Host ''
Write-Host "GitHub: v$($rel.version) (게임 빌드 $($rel.build) · 프로토콜 $($rel.protocol)) 올림$(if ($Version.Contains('-')) { ' — Pre-release' })." -ForegroundColor Green
if (-not $serverOk) { Fail "서버 배포 실패 — 위 VM 로그 확인 후 다시: deploy/deploy-server.ps1 -Ref $tag (상태: -Status, 되돌리기: -Rollback)" }
Write-Host '친구들은 런처를 켜면 자동으로 런처 · 게임 업데이트를 받습니다.'
