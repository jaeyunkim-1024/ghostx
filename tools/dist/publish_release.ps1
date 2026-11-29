<#
GhostX 설치 파일을 GitHub Releases 에 올리기 (3-1 내부테스트, LAUNCH 2026-11-29)

  ※ 외부 게시다 — 사용자 확인 뒤 메인 작업자가 실행한다. (작업자 LAUNCH 는 만들기만 하고 실행하지 않음)

  사용 (리포 루트):
    powershell -ExecutionPolicy Bypass -File tools/dist/publish_release.ps1 [-Draft] [-Notes <추가 메모>]

  입력: build/dist/GhostX_Setup.exe + build/dist/release.json (tools/dist/make_setup.ps1 결과)
  동작: 태그 v0.3.<빌드> 릴리스가 없으면 gh release create(대상 main), 있으면 같은 이름 파일을 덮어 올림(--clobber).
  전시 페이지(README.md)의 다운로드 링크: https://github.com/<owner>/<repo>/releases/latest/download/GhostX_Setup.exe
  GitHub 제한: 릴리스 첨부 파일당 2GB 미만.
#>
param(
    [switch]$Draft,
    [string]$Notes = ''
)
$ErrorActionPreference = 'Stop'
function Fail([string]$m) {
    Write-Host "[오류] $m" -ForegroundColor Red
    exit 1
}

$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
Set-Location $repo
$dist = Join-Path $repo 'build\dist'
$relPath = Join-Path $dist 'release.json'
$file = Join-Path $dist 'GhostX_Setup.exe'

if (-not (Get-Command gh -ErrorAction SilentlyContinue)) { Fail 'GitHub CLI(gh)가 없습니다.' }
if (-not (Test-Path $relPath)) { Fail "release.json 이 없습니다: $relPath — 먼저 tools/dist/make_setup.ps1 을 실행하세요." }
if (-not (Test-Path $file)) { Fail "설치 파일이 없습니다: $file" }
$rel = Get-Content $relPath -Raw -Encoding UTF8 | ConvertFrom-Json

$size = (Get-Item $file).Length
if ($size -ge 2GB) { Fail "설치 파일이 2GB 이상입니다 ($([math]::Round($size / 1MB)) MB) — GitHub 릴리스 첨부 제한. 페이로드를 줄이거나 다른 배포 경로가 필요합니다." }
$sha = (Get-FileHash $file -Algorithm SHA256).Hash.ToLowerInvariant()
if ($sha -ne $rel.sha256) { Fail "release.json 의 SHA256 과 파일이 다릅니다 — make_setup.ps1 을 다시 실행하세요." }

& gh auth status *> $null
if ($LASTEXITCODE -ne 0) { Fail 'gh 로그인이 필요합니다 (gh auth login).' }

$tag = $rel.tag
$title = "GhostX 내부테스트 빌드 $($rel.build)"
$body = @"
GhostX 리메이크 내부테스트 3-1 · 빌드 $($rel.build) (프로토콜 $($rel.protocol))

설치
1. 아래 GhostX_Setup.exe 를 받아 실행 (관리자 권한 필요 없음, 기본 위치 %LOCALAPPDATA%\Programs\GhostX)
2. 바탕화면 GhostX → 런처에서 회원가입(이메일 인증) · 로그인 → [게임 시작]
3. 새 빌드가 나오면 새 설치 파일로 덮어 설치 (로그인 정보 유지)

SHA256: $($rel.sha256)
API: $($rel.apiBase)
$Notes
"@
$notesFile = Join-Path $dist 'release_notes.md'
[IO.File]::WriteAllText($notesFile, $body, (New-Object System.Text.UTF8Encoding($false)))

& gh release view $tag *> $null
if ($LASTEXITCODE -eq 0) {
    Write-Host "릴리스 $tag 가 이미 있음 → 파일 덮어 올리기"
    & gh release upload $tag $file --clobber
    if ($LASTEXITCODE -ne 0) { Fail "gh release upload 실패 ($tag)" }
} else {
    # --prerelease 는 쓰지 않음: releases/latest 링크가 사전 릴리스를 건너뛰기 때문 (README 다운로드 링크가 깨짐)
    $ghArgs = @('release', 'create', $tag, $file, '--title', $title, '--notes-file', $notesFile, '--target', 'main')
    if ($Draft) { $ghArgs += '--draft' }
    & gh @ghArgs
    if ($LASTEXITCODE -ne 0) { Fail "gh release create 실패 ($tag)" }
}
Write-Host "완료: 릴리스 $tag 에 GhostX_Setup.exe ($([math]::Round($size / 1MB)) MB)" -ForegroundColor Green
