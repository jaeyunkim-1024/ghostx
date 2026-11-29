<#
GhostX 배포 파일 만들기 (3-1 내부테스트, LAUNCH 2026-11-29) — 런처 exe 하나 + 게임 zip 조각 + manifest

  사용 (리포 루트, Windows PowerShell):
    powershell -ExecutionPolicy Bypass -File tools/dist/make_release.ps1 -Version <SemVer> [-Build <번호>] [-ApiBase <주소>] [-Source local|github|<주소·경로>]
    (배포 한 번에: tools/dist/release.ps1 -Version 0.0.2-beta — make_release -Source github · publish_release · 서버 배포)

  입력:  client/GhostXClient/Build/Windows   ← Unity 메뉴 'GhostX/Build/Windows 배포 빌드' 결과 (없으면 오류로 멈춤)
         launcher/GhostX.Launcher             ← self-contained 단일 exe 로 publish (launcher.json 을 채워 exe 안에 넣음)
         launcher/GhostX.Launcher/Showcase/showcase.json  ← 전시 데이터 (작업자 WEB, tools/site/gen_showcase.py — 없으면 멈춤)
  출력 (build/dist/, gitignore):
         GhostXLauncher.exe                   ← 사용자가 받는 유일한 파일 (첫 실행 때 스스로 설치)
         game_manifest.json                   ← 게임 빌드 · 프로토콜 · 조각 목록 · SHA256 (런처 GameUpdater 가 읽음)
         GhostX_Game_b<번호>.zip.001 …        ← 게임 zip 조각 (-PartSizeMB, 기본 1900MB — GitHub 릴리스 첨부 2GB 한도)
         release.json                         ← 최신 릴리스 정보 (버전 · 프로토콜 · 파일 · 해시) — 런처가 읽어 자기 업데이트 · 게임 업데이트, publish_release 도 씀
  -Source: 런처의 releaseSource(release.json 위치) — local(기본, 3-1) = 이 PC 의 build/dist/release.json 절대 경로,
           github = launcher/GhostX.Launcher/launcher.json 의 GitHub Releases latest 주소(3-3), 그 밖의 값 = 그대로.
  버전 (DEPLOY 2026-11-30, 사용자 결정 SemVer): -Version 0.0.2-beta → 런처 exe 버전 · release.json · game_manifest.json 의 version 이 모두 이 값,
           태그 = v<버전>, '-' 접미사가 있으면 프리릴리스(publish_release 가 GitHub Pre-release 로). 예전 0.3.<번호> 자동 번호는 없앰.
           -Source github(친구 배포)는 -Version 필수(번호를 지어내지 않음). -Source local(3-1 원클릭 local_update.ps1)만 생략 가능 → 0.0.0-local.<빌드 번호>
           (어떤 릴리스보다 낮은 개발 표시 — 이 PC 전용, GitHub 에 올리지 않음).
  빌드 번호: 버전과 별개인 게임 빌드 일련번호(game_manifest build · 조각 이름 GhostX_Game_b<번호>) — -Build 를 안 주면 build/dist/build_number.txt + 1.
#>
param(
    [string]$Version = '',
    [int]$Build = 0,
    [string]$ApiBase = '',
    [string]$Source = 'local',
    [int]$PartSizeMB = 1900,
    # 시험용 덮어쓰기 (기본 = 위 입력 · 출력 경로)
    [string]$UnityBuild = '',
    [string]$OutDir = ''
)
$ErrorActionPreference = 'Stop'

function Fail([string]$m) {
    Write-Host "[오류] $m" -ForegroundColor Red
    exit 1
}
function Step([string]$m) { Write-Host "== $m" -ForegroundColor Cyan }
function Sha([string]$p) { (Get-FileHash $p -Algorithm SHA256).Hash.ToLowerInvariant() }

$repo  = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$unity = if ($UnityBuild) { [IO.Path]::GetFullPath($UnityBuild) } else { Join-Path $repo 'client\GhostXClient\Build\Windows' }
$dist  = if ($OutDir) { [IO.Path]::GetFullPath($OutDir) } else { Join-Path $repo 'build\dist' }
$work  = Join-Path $dist 'work'
$launcherProj = Join-Path $repo 'launcher\GhostX.Launcher\GhostX.Launcher.csproj'
$showcase = Join-Path $repo 'launcher\GhostX.Launcher\Showcase\showcase.json'
$utf8 = New-Object System.Text.UTF8Encoding($false)
Set-Location $repo   # global.json(SDK 고정)이 리포 루트에 있음

# ---------------------------------------------------------------- 1. 입력 확인
Step '입력 확인'
$gameExe = Join-Path $unity 'GhostX.exe'
if (-not (Test-Path $gameExe)) { Fail "Unity 빌드가 없습니다: $gameExe`n  Unity 에서 메뉴 'GhostX/Build/Windows 배포 빌드' 를 먼저 실행하세요." }
$infoPath = Join-Path $unity 'build_info.json'
if (-not (Test-Path $infoPath)) { Fail "build_info.json 이 없습니다 (Unity 메뉴로 만든 빌드가 아님?): $infoPath" }
$info = Get-Content $infoPath -Raw -Encoding UTF8 | ConvertFrom-Json
$verSrc = Get-Content (Join-Path $repo 'server\src\GhostX.Shared\Version.cs') -Raw -Encoding UTF8
if ($verSrc -notmatch 'Protocol\s*=\s*(\d+)') { Fail 'server/src/GhostX.Shared/Version.cs 에서 GxVersion.Protocol 을 찾지 못했습니다.' }
$protocol = [int]$Matches[1]
if ([int]$info.protocol -ne $protocol) { Fail "Unity 빌드의 프로토콜($($info.protocol))이 현재 소스($protocol)와 다릅니다. Unity 에서 다시 빌드하세요." }
if (Test-Path (Join-Path $unity 'Automation')) { Fail "Unity 빌드 폴더에 Automation(개발 계정) 폴더가 있습니다 — 배포 금지: $unity\Automation" }
if (-not (Test-Path (Join-Path $unity 'GhostX_Data\StreamingAssets\data'))) { Fail "Unity 빌드에 StreamingAssets\data 가 없습니다: $unity" }
if (-not (Test-Path $showcase)) { Fail "전시 데이터가 없습니다: $showcase`n  python -I -X utf8 tools/site/gen_showcase.py 로 먼저 만드세요." }
Write-Host "  Unity 빌드: 프로토콜 $protocol · $($info.builtAt) · 씬 $($info.scenes)개 · data $($info.dataFiles)개"

New-Item -ItemType Directory -Force $dist | Out-Null
$numFile = Join-Path $dist 'build_number.txt'
if ($Build -le 0) {
    $Build = 1
    if (Test-Path $numFile) { $Build = [int](Get-Content $numFile -Raw).Trim() + 1 }
}
if (-not $Version) {
    if ($Source -ne 'local') { Fail "-Version 이 필요합니다 (SemVer, 예: -Version 0.0.2-beta → 태그 v0.0.2-beta). 친구에게 가는 릴리스 번호는 지어내지 않습니다." }
    $Version = "0.0.0-local.$Build"
}
$Version = $Version.Trim() -replace '^[vV]', ''
if ($Version -notmatch '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(-[0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*)?$') {
    Fail "버전이 SemVer 형식이 아닙니다: '$Version' (예: 0.0.2-beta · 0.1.0 · 1.0.0-rc.1, 앞의 v 는 빼도 됨)"
}
$version = $Version
$tag = "v$version"
$prerelease = $version.Contains('-')
Write-Host "  빌드 $Build (버전 $version, 태그 $tag$(if ($prerelease) { ', 프리릴리스' }))"

# ---------------------------------------------------------------- 2. 이전 산출물 정리
if (Test-Path $work) { Remove-Item -Recurse -Force $work }
New-Item -ItemType Directory -Force $work | Out-Null
Get-ChildItem $dist -File | Where-Object { $_.Name -like 'GhostX_Game_b*.zip.*' -or $_.Name -in @('game_manifest.json', 'GhostXLauncher.exe', 'release.json') } | Remove-Item -Force

# ---------------------------------------------------------------- 3. 게임 zip + 조각
Step '게임 파일 모으기'
$stage = Join-Path $work 'game'
& robocopy $unity $stage /E /XD '*_DoNotShip' /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { Fail "Unity 빌드 복사 실패 (robocopy 코드 $LASTEXITCODE)" }
$global:LASTEXITCODE = 0
$files = Get-ChildItem $stage -Recurse -File
$fileCount = $files.Count
$unpacked = ($files | Measure-Object Length -Sum).Sum
Write-Host "  파일 $fileCount 개 · $([math]::Round($unpacked / 1MB)) MB"

Step 'zip 압축 (몇 분 걸릴 수 있음)'
$zip = Join-Path $work 'game.zip'
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($stage, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)
$zipSize = (Get-Item $zip).Length
$zipSha = Sha $zip

Step "조각 나누기 (조각당 최대 $PartSizeMB MB)"
$partSize = [long]$PartSizeMB * 1MB
$parts = @()
$buf = New-Object byte[] (4MB)
$in = [IO.File]::OpenRead($zip)
try {
    $i = 0
    while ($in.Position -lt $in.Length) {
        $i++
        $name = 'GhostX_Game_b{0}.zip.{1:000}' -f $Build, $i
        $path = Join-Path $dist $name
        $out = [IO.File]::Open($path, 'CreateNew', 'Write')
        try {
            $left = [Math]::Min($partSize, $in.Length - $in.Position)
            while ($left -gt 0) {
                $n = $in.Read($buf, 0, [int][Math]::Min($buf.Length, $left))
                if ($n -le 0) { throw '조각을 쓰는 중 zip 끝에 일찍 닿음' }
                $out.Write($buf, 0, $n)
                $left -= $n
            }
        } finally { $out.Dispose() }
        $parts += [ordered]@{ file = $name; size = (Get-Item $path).Length; sha256 = (Sha $path) }
        Write-Host "  $name  $([math]::Round((Get-Item $path).Length / 1MB)) MB"
    }
} finally { $in.Dispose() }

$manifest = [ordered]@{
    build = $Build; version = $version; protocol = $protocol; builtAt = (Get-Date -Format 'yyyy-MM-dd HH:mm:ss')
    zipSize = $zipSize; zipSha256 = $zipSha; unpackedSize = $unpacked; fileCount = $fileCount; parts = $parts
}
$manifestPath = Join-Path $dist 'game_manifest.json'
[IO.File]::WriteAllText($manifestPath, ($manifest | ConvertTo-Json -Depth 5), $utf8)

# ---------------------------------------------------------------- 4. 런처 exe (설정을 채워 넣음)
Step '런처 publish (self-contained 단일 exe)'
$cfg = Get-Content (Join-Path $repo 'launcher\GhostX.Launcher\launcher.json') -Raw -Encoding UTF8 | ConvertFrom-Json
if ($ApiBase) { $cfg.apiBase = $ApiBase.TrimEnd('/') }
switch ($Source) {
    'local'  { $cfg.releaseSource = (Join-Path $dist 'release.json') }
    'github' { }   # launcher.json 의 GitHub Releases latest 주소 그대로
    default  { $cfg.releaseSource = $Source }
}
$cfgPath = Join-Path $work 'launcher.json'
[IO.File]::WriteAllText($cfgPath, ($cfg | ConvertTo-Json), $utf8)
Write-Host "  apiBase = $($cfg.apiBase)"
Write-Host "  releaseSource = $($cfg.releaseSource)"
& dotnet publish $launcherProj -c Release -r win-x64 --artifacts-path (Join-Path $work 'art') -o (Join-Path $work 'launcher') `
    "-p:Version=$version" "-p:LauncherConfigFile=$cfgPath" --nologo -v q
if ($LASTEXITCODE -ne 0) { Fail '런처 dotnet publish 실패' }
$launcherOut = Join-Path $work 'launcher\GhostXLauncher.exe'
if (-not (Test-Path $launcherOut)) { Fail "런처 publish 결과가 없습니다: $launcherOut" }
Copy-Item $launcherOut (Join-Path $dist 'GhostXLauncher.exe')

# ---------------------------------------------------------------- 5. release.json · 정리
$relFiles = @([ordered]@{ file = 'GhostXLauncher.exe'; size = (Get-Item (Join-Path $dist 'GhostXLauncher.exe')).Length; sha256 = (Sha (Join-Path $dist 'GhostXLauncher.exe')) },
              [ordered]@{ file = 'game_manifest.json'; size = (Get-Item $manifestPath).Length; sha256 = (Sha $manifestPath) }) + $parts
$rel = [ordered]@{ build = $Build; version = $version; tag = $tag; prerelease = $prerelease; protocol = $protocol; apiBase = $cfg.apiBase; releaseSource = $cfg.releaseSource
                   createdAt = $manifest.builtAt; files = $relFiles }
[IO.File]::WriteAllText((Join-Path $dist 'release.json'), ($rel | ConvertTo-Json -Depth 5), $utf8)
Set-Content -Path $numFile -Value $Build -Encoding ASCII
Remove-Item -Recurse -Force $stage
Remove-Item -Force $zip

Write-Host ''
Write-Host "완료: $dist" -ForegroundColor Green
Write-Host "  GhostXLauncher.exe · game_manifest.json · 조각 $($parts.Count)개 (zip $([math]::Round($zipSize / 1MB)) MB) · v$version · 빌드 $Build · 프로토콜 $protocol"
if ($Source -eq 'local') {
    Write-Host '  releaseSource = 이 PC 의 로컬 경로(3-1) — 이 런처는 GitHub 에 올리지 말 것 (올릴 때는 tools/dist/release.ps1).' -ForegroundColor Yellow
}
Write-Host '다음: build/dist/GhostXLauncher.exe 실행 → 설치 → 로그인 → 게임 받기 → 게임 시작'
