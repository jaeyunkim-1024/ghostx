<#
GhostX 배포 파일을 GitHub Releases 에 올리기 (LAUNCH 2026-11-29)

  ※ 외부 게시다 — 사용자 확인 뒤 메인 작업자가 실행한다. (작업자 LAUNCH 는 만들기만 하고 실행하지 않음)

  사용 (리포 루트):
    보통은 tools/dist/release.ps1 이 make_release(-Source github) 다음에 이것을 부른다. 따로 쓸 때:
    powershell -ExecutionPolicy Bypass -File tools/dist/publish_release.ps1 [-Draft] [-Notes <추가 메모>]

  입력: build/dist/release.json + 그 files (GhostXLauncher.exe · game_manifest.json · GhostX_Game_b<N>.zip.001 …)
        → 런처는 releases/latest/download/release.json 을 읽어 새 런처(자기 업데이트) · 새 게임(조각)을 받는다.
  동작: 태그 v0.3.<빌드> 릴리스가 없으면 gh release create(대상 main), 있으면 같은 이름 파일을 덮어 올림(--clobber).
        사전 릴리스로 만들지 않음 — README 다운로드 링크 · 런처 gameSource 가 releases/latest 를 쓰는데 latest 는 사전 릴리스를 건너뜀.
  README 다운로드 링크: https://github.com/<owner>/<repo>/releases/latest/download/GhostXLauncher.exe
  거부 조건: 런처의 releaseSource 가 로컬 경로(3-1 로컬용으로 만든 런처) · 파일당 2GB 이상(GitHub 한도) · 해시 불일치.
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

if (-not (Get-Command gh -ErrorAction SilentlyContinue)) { Fail 'GitHub CLI(gh)가 없습니다.' }
if (-not (Test-Path $relPath)) { Fail "release.json 이 없습니다: $relPath — 먼저 tools/dist/make_release.ps1 -GameSource github 를 실행하세요." }
$rel = Get-Content $relPath -Raw -Encoding UTF8 | ConvertFrom-Json
if ($rel.releaseSource -notmatch '^https?://') {
    Fail "이 런처의 releaseSource 가 로컬 경로입니다 ($($rel.releaseSource)). 친구 PC 에서 업데이트를 못 받습니다 — tools/dist/release.ps1 (make_release -Source github) 로 다시 만드세요."
}

# release.json 자체도 올림 — 런처가 releases/latest/download/release.json 으로 최신 버전을 확인
$paths = @($relPath)
foreach ($f in $rel.files) {
    $p = Join-Path $dist $f.file
    if (-not (Test-Path $p)) { Fail "파일이 없습니다: $p" }
    $size = (Get-Item $p).Length
    if ($size -ge 2GB) { Fail "$($f.file) 이(가) 2GB 이상입니다 — GitHub 릴리스 첨부 한도. make_release.ps1 -PartSizeMB 를 줄이세요." }
    if ((Get-FileHash $p -Algorithm SHA256).Hash.ToLowerInvariant() -ne $f.sha256) { Fail "$($f.file) 해시가 release.json 과 다릅니다 — make_release.ps1 을 다시 실행하세요." }
    $paths += $p
}

& gh auth status *> $null
if ($LASTEXITCODE -ne 0) { Fail 'gh 로그인이 필요합니다 (gh auth login).' }

$tag = $rel.tag
$title = "GhostX 내부테스트 빌드 $($rel.build)"
$body = @"
GhostX 리메이크 · 빌드 $($rel.build) (프로토콜 $($rel.protocol))

받는 파일은 **GhostXLauncher.exe 하나**입니다.
1. GhostXLauncher.exe 를 받아 실행 → [설치] (관리자 권한 필요 없음, 기본 위치 %LOCALAPPDATA%\Programs\GhostX)
2. 런처에서 회원가입(이메일 인증) · 로그인 → 게임 파일을 런처가 받아 설치 → [게임 시작]
3. 새 빌드가 나오면 런처를 켤 때 런처 · 게임 모두 알아서 업데이트됩니다.

나머지 파일(release.json · game_manifest.json · GhostX_Game_*.zip.*)은 런처가 쓰는 업데이트 파일입니다 — 직접 받을 필요 없음.
API: $($rel.apiBase)
$Notes
"@
$notesFile = Join-Path $dist 'release_notes.md'
[IO.File]::WriteAllText($notesFile, $body, (New-Object System.Text.UTF8Encoding($false)))

& gh release view $tag *> $null
if ($LASTEXITCODE -eq 0) {
    Write-Host "릴리스 $tag 가 이미 있음 → 파일 덮어 올리기"
    & gh release upload $tag @paths --clobber
    if ($LASTEXITCODE -ne 0) { Fail "gh release upload 실패 ($tag)" }
} else {
    $ghArgs = @('release', 'create', $tag) + $paths + @('--title', $title, '--notes-file', $notesFile, '--target', 'main')
    if ($Draft) { $ghArgs += '--draft' }
    & gh @ghArgs
    if ($LASTEXITCODE -ne 0) { Fail "gh release create 실패 ($tag)" }
}
Write-Host "완료: 릴리스 $tag 에 파일 $($paths.Count)개" -ForegroundColor Green
