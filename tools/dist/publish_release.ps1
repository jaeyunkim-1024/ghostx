<#
GhostX 배포 파일을 GitHub Releases 에 올리기 (LAUNCH 2026-11-29)

  ※ 외부 게시다 — 사용자 확인 뒤 메인 작업자가 실행한다. (작업자 LAUNCH 는 만들기만 하고 실행하지 않음)

  사용 (리포 루트):
    보통은 tools/dist/release.ps1 이 make_release(-Source github) 다음에 이것을 부른다. 따로 쓸 때:
    powershell -ExecutionPolicy Bypass -File tools/dist/publish_release.ps1 [-Target <커밋>] [-Draft] [-Notes <추가 메모>] [-NotesFile <노트.md>]

  노트 (이슈 #8, 2026-12-02): -NotesFile = 여러 줄 마크다운 파일(UTF-8). `## 고친 점` 소제목 · `- 항목` 한 줄씩 · 빈 줄 → 런처 「릴리즈 노트」가 그대로 나눠 보여 줌.
        -Notes(한 줄 문자열)도 그대로 됨. 둘 다 주면 파일 내용 다음에 -Notes 를 빈 줄 하나 띄워 붙임.
        릴리스가 이미 있으면 노트는 바꾸지 않음(파일만 덮어 올림) — 노트만 고치려면 gh release edit v<버전> --notes-file build/dist/release_notes.md.

  입력: build/dist/release.json + 그 files (GhostXLauncher.exe · game_manifest.json · GhostX_Game_b<N>.zip.001 …)
        → 런처는 releaseSource(…/releases/latest/download/release.json)를 ReleaseLocator 로 풀어 새 런처(자기 업데이트) · 새 게임(조각)을 받는다.
  동작: 태그 v<버전>(SemVer, make_release -Version) 릴리스가 없으면 gh release create(대상 -Target, 기본 main — release.ps1 은 지금 HEAD 커밋을 넘김),
        있으면 같은 이름 파일을 덮어 올림(--clobber).
        버전에 '-' 접미사(0.0.2-beta 등)가 있으면 GitHub Pre-release 로 (사용자 결정, DEPLOY 11-30).
        GitHub 의 releases/latest 는 사전 릴리스를 건너뛰므로 런처는 GitHub API 로 사전 릴리스까지 포함한 최고 SemVer 판을 찾는다(launcher/ReleaseLocator.cs).
  README 다운로드 링크: 정식 릴리스가 없는 동안 releases/latest/download/GhostXLauncher.exe 는 404 → 릴리스 목록 페이지
        https://github.com/<owner>/<repo>/releases 로 안내(맨 위 = 최신, 사전 릴리스 포함).
  거부 조건: 런처의 releaseSource 가 로컬 경로(3-1 로컬용으로 만든 런처) · 파일당 2GB 이상(GitHub 한도) · 해시 불일치 · 버전이 SemVer 아님.
#>
param(
    [string]$Target = 'main',
    [switch]$Draft,
    [string]$Notes = '',
    [string]$NotesFile = ''
)
$ErrorActionPreference = 'Stop'
function Fail([string]$m) {
    Write-Host "[오류] $m" -ForegroundColor Red
    exit 1
}

# 노트 파일은 리포로 옮기기 전에(상대 경로 = 실행한 곳 기준) 읽음. 없거나 비면 멈춤(몰래 빈 노트로 올리지 않음).
$notesText = ''
if ($NotesFile) {
    if (-not (Test-Path -LiteralPath $NotesFile -PathType Leaf)) { Fail "노트 파일이 없습니다: $NotesFile" }
    $notesText = [IO.File]::ReadAllText((Resolve-Path -LiteralPath $NotesFile).Path, [Text.Encoding]::UTF8).Replace("`r`n", "`n").Trim()
    if (-not $notesText) { Fail "노트 파일이 비어 있습니다: $NotesFile" }
}
if ($Notes) { $notesText = if ($notesText) { "$notesText`n`n$($Notes.Trim())" } else { $Notes.Trim() } }

$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
Set-Location $repo
$dist = Join-Path $repo 'build\dist'
$relPath = Join-Path $dist 'release.json'

if (-not (Get-Command gh -ErrorAction SilentlyContinue)) { Fail 'GitHub CLI(gh)가 없습니다.' }
if (-not (Test-Path $relPath)) { Fail "release.json 이 없습니다: $relPath — 먼저 tools/dist/release.ps1 -Version <SemVer> (또는 make_release.ps1 -Source github -Version <SemVer>) 를 실행하세요." }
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

$tag = [string]$rel.tag
if ([string]$rel.version -notmatch '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(-[0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*)?$' -or $tag -ne "v$($rel.version)") {
    Fail "release.json 의 version/tag 가 SemVer(v<버전>) 형식이 아닙니다 (version=$($rel.version), tag=$tag) — make_release.ps1 -Version 으로 다시 만드세요."
}
$prerelease = ([string]$rel.version).Contains('-')
$title = "GhostX v$($rel.version)"
$body = @"
GhostX 리메이크 · v$($rel.version)$(if ($prerelease) { ' (베타 — 사전 릴리스)' }) · 게임 빌드 $($rel.build) · 프로토콜 $($rel.protocol)

받는 파일은 **GhostXLauncher.exe 하나**입니다.
1. GhostXLauncher.exe 를 받아 실행 → [설치] (관리자 권한 필요 없음, 기본 위치 %LOCALAPPDATA%\Programs\GhostX)
2. 런처에서 회원가입(이메일 인증) · 로그인 → 게임 파일을 런처가 받아 설치 → [게임 시작]
3. 새 빌드가 나오면 런처를 켤 때 런처 · 게임 모두 알아서 업데이트됩니다.

나머지 파일(release.json · game_manifest.json · GhostX_Game_*.zip.*)은 런처가 쓰는 업데이트 파일입니다 — 직접 받을 필요 없음.

$notesText
"@
$notesFile = Join-Path $dist 'release_notes.md'
[IO.File]::WriteAllText($notesFile, $body, (New-Object System.Text.UTF8Encoding($false)))

# 릴리스가 없으면 gh 가 stderr 로 "release not found" → Windows PowerShell 5.1 의 Stop 에선 그 자체가 예외라 여기서만 Continue
$prevEap = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
& gh release view $tag 2>&1 | Out-Null
$exists = ($LASTEXITCODE -eq 0)
$ErrorActionPreference = $prevEap
if ($exists) {
    Write-Host "릴리스 $tag 가 이미 있음 → 파일 덮어 올리기"
    & gh release upload $tag @paths --clobber
    if ($LASTEXITCODE -ne 0) { Fail "gh release upload 실패 ($tag)" }
} else {
    $ghArgs = @('release', 'create', $tag) + $paths + @('--title', $title, '--notes-file', $notesFile, '--target', $Target)
    if ($prerelease) { $ghArgs += '--prerelease' }
    if ($Draft) { $ghArgs += '--draft' }
    Write-Host "새 릴리스 $tag (대상 $Target$(if ($prerelease) { ', Pre-release' }))"
    & gh @ghArgs
    if ($LASTEXITCODE -ne 0) { Fail "gh release create 실패 ($tag)" }
}
Write-Host "완료: 릴리스 $tag 에 파일 $($paths.Count)개" -ForegroundColor Green
