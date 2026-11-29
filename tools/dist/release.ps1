<#
GhostX 배포 한 번에 (LAUNCH 2026-11-29) — 사용자가 Unity 배포 빌드를 한 뒤 이것 하나만 실행

  ※ 외부 게시(GitHub Releases)다 — 사용자 확인 뒤 실행. (작업자 LAUNCH 는 만들기만 하고 실행하지 않음)

  사용 (리포 루트, Windows PowerShell):
    powershell -ExecutionPolicy Bypass -File tools/dist/release.ps1 [-ApiBase https://<서버>] [-Notes "바뀐 점"] [-Draft]

  순서:
    1. 설정 확인 — tools/dist/release.config.json 의 apiBase(운영 API 주소, -ApiBase 로 덮어씀). 비어 있으면 멈춤
       (127.0.0.1 런처를 친구들에게 올리지 않게). gh 로그인 확인.
    2. make_release.ps1 -Source github — 빌드 번호 +1(버전 0.3.N, 태그 v0.3.N) · Unity 빌드 확인 · 게임 zip 조각 · game_manifest.json
       · 런처 exe(releaseSource = GitHub releases/latest/download/release.json) · release.json → build/dist/
    3. publish_release.ps1 — release.json · 런처 · manifest · 조각을 GitHub Releases 에 올림(2GB 조각 · 해시 확인)
    4. 서버 배포 — 3-3 에서 Deploy-Server 에 붙일 자리 (지금은 안내만)
  친구들 런처: 켤 때 release.json 확인 → 새 런처면 받아서 바꾸고 다시 열림 → 로그인 뒤 새 게임 조각 받기.
  서버를 먼저 올리든 게임을 먼저 올리든 런처가 막힘 없이 안내한다(서버 프로토콜 ≠ 게임 → [게임 시작] 대신 안내 · [다시 확인]).
#>
param(
    [string]$ApiBase = '',
    [string]$Notes = '',
    [switch]$Draft
)
$ErrorActionPreference = 'Stop'
function Fail([string]$m) {
    Write-Host "[오류] $m" -ForegroundColor Red
    exit 1
}
function Step([string]$m) { Write-Host ''; Write-Host "##### $m" -ForegroundColor Magenta }

$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
Set-Location $repo
$cfgPath = Join-Path $PSScriptRoot 'release.config.json'

# ---------------------------------------------------------------- 1. 설정
Step '1/4 설정 확인'
if (-not (Test-Path $cfgPath)) { Fail "설정 파일이 없습니다: $cfgPath" }
$cfg = Get-Content $cfgPath -Raw -Encoding UTF8 | ConvertFrom-Json
if (-not $ApiBase) { $ApiBase = [string]$cfg.apiBase }
if (-not $ApiBase) { Fail "운영 API 주소가 비어 있습니다 — $cfgPath 의 apiBase 를 채우거나 -ApiBase https://<서버> (3-3 서버 배포 뒤)." }
if ($ApiBase -notmatch '^https?://') { Fail "apiBase 가 주소 형식이 아닙니다: $ApiBase" }
if ($ApiBase -match '127\.0\.0\.1|localhost') { Fail "apiBase 가 이 PC 주소입니다 ($ApiBase) — 친구 PC 에서 접속할 수 없습니다." }
$partMB = if ($cfg.partSizeMB) { [int]$cfg.partSizeMB } else { 1900 }
if (-not (Get-Command gh -ErrorAction SilentlyContinue)) { Fail 'GitHub CLI(gh)가 없습니다.' }
& gh auth status *> $null
if ($LASTEXITCODE -ne 0) { Fail 'gh 로그인이 필요합니다 (gh auth login).' }
Write-Host "  운영 API: $ApiBase · 조각 $partMB MB"

# ---------------------------------------------------------------- 2. 배포 파일 만들기
Step '2/4 배포 파일 만들기 (make_release -Source github)'
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'make_release.ps1') -Source github -ApiBase $ApiBase -PartSizeMB $partMB
if ($LASTEXITCODE -ne 0) { Fail 'make_release.ps1 실패 — 위 오류를 확인하세요.' }

# ---------------------------------------------------------------- 3. GitHub Releases
Step '3/4 GitHub Releases 에 올리기 (publish_release)'
$pubArgs = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $PSScriptRoot 'publish_release.ps1'))
if ($Notes) { $pubArgs += @('-Notes', $Notes) }
if ($Draft) { $pubArgs += '-Draft' }
& powershell @pubArgs
if ($LASTEXITCODE -ne 0) { Fail 'publish_release.ps1 실패 — 위 오류를 확인하세요. (이미 올라간 파일은 다시 실행하면 덮어씀)' }

# ---------------------------------------------------------------- 4. 서버 배포 (3-3)
function Deploy-Server {
    # 3-3 CI/CD 에서 붙일 자리: 오라클 VM 으로 API · 게임 서버 배포(GitHub Actions 또는 deploy/ 스크립트).
    # 순서는 자유 — 서버를 먼저 올리면 런처가 "새 게임 파일이 아직 올라오지 않았습니다", 게임을 먼저 올리면
    # "서버 업데이트를 기다리는 중" 으로 안내하고, 둘 다 끝나면 [다시 확인] 으로 바로 이어진다.
    Write-Host '  (3-3 전) 서버 배포 단계는 아직 없음 — 서버는 따로 배포하세요.' -ForegroundColor Yellow
}
Step '4/4 서버 배포'
Deploy-Server

$rel = Get-Content (Join-Path $repo 'build\dist\release.json') -Raw -Encoding UTF8 | ConvertFrom-Json
Write-Host ''
Write-Host "완료: v$($rel.version) (빌드 $($rel.build) · 프로토콜 $($rel.protocol)) 를 GitHub Releases 에 올렸습니다." -ForegroundColor Green
Write-Host '친구들은 런처를 켜면 자동으로 런처 · 게임 업데이트를 받습니다.'
