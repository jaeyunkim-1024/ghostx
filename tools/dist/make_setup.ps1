<#
GhostX 설치 파일 만들기 (3-1 내부테스트, LAUNCH 2026-11-29)

  사용 (리포 루트, Windows PowerShell):
    powershell -ExecutionPolicy Bypass -File tools/dist/make_setup.ps1 [-Build <번호>] [-ApiBase <주소>]

  입력:  client/GhostXClient/Build/Windows   ← Unity 메뉴 'GhostX/Build/Windows 배포 빌드' 결과 (없으면 오류로 멈춤)
         launcher/GhostX.Launcher · launcher/GhostX.Setup  ← self-contained 단일 exe 로 publish
  출력:  build/dist/GhostX_Setup.exe   (gitignore — GitHub Releases 첨부는 tools/dist/publish_release.ps1)
         build/dist/release.json       (빌드 번호 · 태그 · 프로토콜 · SHA256)

  GhostX_Setup.exe = 설치 프로그램 스텁 + zip 페이로드 + 꼬리표 16바이트([길이 int64 LE]["GXPAYLD1"]) — launcher/GhostX.Setup/Payload.cs
  페이로드 zip 루트: GhostXLauncher.exe · launcher.json · version.json · Game\ (Unity 빌드)
  빌드 번호: -Build 를 안 주면 build/dist/build_number.txt + 1. 버전 = 0.3.<번호> (3단계), 태그 = v0.3.<번호>
#>
param(
    [int]$Build = 0,
    [string]$ApiBase = '',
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

$repo   = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$unity  = if ($UnityBuild) { [IO.Path]::GetFullPath($UnityBuild) } else { Join-Path $repo 'client\GhostXClient\Build\Windows' }
$dist   = if ($OutDir) { [IO.Path]::GetFullPath($OutDir) } else { Join-Path $repo 'build\dist' }
$work   = Join-Path $dist 'work'
$stage  = Join-Path $work 'stage'
$zip    = Join-Path $work 'payload.zip'
$out    = Join-Path $dist 'GhostX_Setup.exe'
Set-Location $repo   # global.json(SDK 고정)이 리포 루트에 있음

# ---------------------------------------------------------------- 1. Unity 빌드 확인
Step 'Unity 빌드 확인'
$gameExe = Join-Path $unity 'GhostX.exe'
if (-not (Test-Path $gameExe)) {
    Fail "Unity 빌드가 없습니다: $gameExe`n  Unity 에서 메뉴 'GhostX/Build/Windows 배포 빌드' 를 먼저 실행하세요."
}
$infoPath = Join-Path $unity 'build_info.json'
if (-not (Test-Path $infoPath)) { Fail "build_info.json 이 없습니다 (Unity 메뉴로 만든 빌드가 아님?): $infoPath" }
$info = Get-Content $infoPath -Raw -Encoding UTF8 | ConvertFrom-Json
$verSrc = Get-Content (Join-Path $repo 'server\src\GhostX.Shared\Version.cs') -Raw -Encoding UTF8
if ($verSrc -notmatch 'Protocol\s*=\s*(\d+)') { Fail 'server/src/GhostX.Shared/Version.cs 에서 GxVersion.Protocol 을 찾지 못했습니다.' }
$srcProtocol = [int]$Matches[1]
if ([int]$info.protocol -ne $srcProtocol) {
    Fail "Unity 빌드의 프로토콜($($info.protocol))이 현재 소스($srcProtocol)와 다릅니다. Unity 에서 다시 빌드하세요."
}
if (Test-Path (Join-Path $unity 'Automation')) { Fail "Unity 빌드 폴더에 Automation(개발 계정) 폴더가 있습니다 — 배포 금지: $unity\Automation" }
if (-not (Test-Path (Join-Path $unity 'GhostX_Data\StreamingAssets\data'))) { Fail "Unity 빌드에 StreamingAssets\data 가 없습니다: $unity" }
Write-Host "  프로토콜 $($info.protocol) · 빌드 시각 $($info.builtAt) · 씬 $($info.scenes)개 · data $($info.dataFiles)개"

# ---------------------------------------------------------------- 2. 빌드 번호
New-Item -ItemType Directory -Force $dist | Out-Null
$numFile = Join-Path $dist 'build_number.txt'
if ($Build -le 0) {
    $Build = 1
    if (Test-Path $numFile) { $Build = [int](Get-Content $numFile -Raw).Trim() + 1 }
}
$version = "0.3.$Build"
$tag = "v$version"
Write-Host "  빌드 $Build (버전 $version, 태그 $tag)"

# ---------------------------------------------------------------- 3. 런처 · 설치 프로그램 publish
Step '런처 · 설치 프로그램 publish (self-contained 단일 exe)'
if (Test-Path $work) { Remove-Item -Recurse -Force $work }
New-Item -ItemType Directory -Force $work | Out-Null
$art = Join-Path $work 'art'
foreach ($p in @(@{ proj = 'launcher\GhostX.Launcher\GhostX.Launcher.csproj'; out = 'launcher' },
                 @{ proj = 'launcher\GhostX.Setup\GhostX.Setup.csproj';       out = 'setup' })) {
    & dotnet publish (Join-Path $repo $p.proj) -c Release -r win-x64 --artifacts-path $art -o (Join-Path $work $p.out) -p:Version=$version --nologo -v q
    if ($LASTEXITCODE -ne 0) { Fail "dotnet publish 실패: $($p.proj)" }
}
$launcherExe = Join-Path $work 'launcher\GhostXLauncher.exe'
$setupStub   = Join-Path $work 'setup\GhostX.Setup.exe'
if (-not (Test-Path $launcherExe)) { Fail "런처 publish 결과가 없습니다: $launcherExe" }
if (-not (Test-Path $setupStub))   { Fail "설치 프로그램 publish 결과가 없습니다: $setupStub" }

# ---------------------------------------------------------------- 4. 페이로드 모으기
Step '페이로드 모으기'
New-Item -ItemType Directory -Force $stage | Out-Null
Copy-Item $launcherExe $stage
$cfg = Get-Content (Join-Path $work 'launcher\launcher.json') -Raw -Encoding UTF8 | ConvertFrom-Json
if ($ApiBase) { $cfg.apiBase = $ApiBase.TrimEnd('/') }
$utf8 = New-Object System.Text.UTF8Encoding($false)
[IO.File]::WriteAllText((Join-Path $stage 'launcher.json'), ($cfg | ConvertTo-Json), $utf8)
$ver = [ordered]@{ build = $Build; version = $version; protocol = $srcProtocol; builtAt = (Get-Date -Format 'yyyy-MM-dd HH:mm:ss') }
[IO.File]::WriteAllText((Join-Path $stage 'version.json'), ($ver | ConvertTo-Json), $utf8)
Write-Host "  launcher.json apiBase = $($cfg.apiBase) · siteUrl = $($cfg.siteUrl)"

# Unity 빌드 → Game\ (Burst 디버그 정보 *_DoNotShip 제외)
& robocopy $unity (Join-Path $stage 'Game') /E /XD '*_DoNotShip' /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { Fail "Unity 빌드 복사 실패 (robocopy 코드 $LASTEXITCODE)" }
$global:LASTEXITCODE = 0

# ---------------------------------------------------------------- 5. zip + 설치 exe
Step 'zip 압축 (몇 분 걸릴 수 있음)'
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($stage, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)

Step 'GhostX_Setup.exe 만들기'
if (Test-Path $out) { Remove-Item -Force $out }
$fsOut = [IO.File]::Open($out, 'CreateNew', 'Write')
try {
    foreach ($f in @($setupStub, $zip)) {
        $fsIn = [IO.File]::OpenRead($f)
        try { $fsIn.CopyTo($fsOut, 1MB) } finally { $fsIn.Dispose() }
    }
    $len = (Get-Item $zip).Length
    $trailer = New-Object byte[] 16
    [BitConverter]::GetBytes([long]$len).CopyTo($trailer, 0)
    [Text.Encoding]::ASCII.GetBytes('GXPAYLD1').CopyTo($trailer, 8)
    $fsOut.Write($trailer, 0, 16)
} finally { $fsOut.Dispose() }

$size = (Get-Item $out).Length
$sha = (Get-FileHash $out -Algorithm SHA256).Hash.ToLowerInvariant()
Set-Content -Path $numFile -Value $Build -Encoding ASCII
$rel = [ordered]@{ build = $Build; version = $version; tag = $tag; protocol = $srcProtocol; file = 'GhostX_Setup.exe'; size = $size; sha256 = $sha; apiBase = $cfg.apiBase; createdAt = $ver.builtAt }
[IO.File]::WriteAllText((Join-Path $dist 'release.json'), ($rel | ConvertTo-Json), $utf8)

# 중간 산출물(수 GB) 정리 — publish 결과만 남김
Remove-Item -Recurse -Force $stage
Remove-Item -Force $zip

Write-Host ''
Write-Host "완료: $out ($([math]::Round($size / 1MB)) MB)" -ForegroundColor Green
Write-Host "  빌드 $Build · 프로토콜 $srcProtocol · SHA256 $sha"
if ($size -ge 2GB) {
    Write-Host "[주의] 2GB 이상입니다 — GitHub Releases 첨부는 파일당 2GB 까지라 publish_release.ps1 이 거부합니다." -ForegroundColor Yellow
}
Write-Host '다음: GitHub 릴리스에 올리기 = tools/dist/publish_release.ps1 (외부 게시 — 사용자 확인 뒤)'
