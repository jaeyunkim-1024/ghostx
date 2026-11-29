# GhostX 로컬 빌드 · 설치 정리 (사용자 도구, 2026-11-29)
# 바탕화면 "GhostX 정리.bat" 이 이 스크립트를 부른다. 지우는 것:
#   1) 설치된 런처 · 게임   %LOCALAPPDATA%\Programs\GhostX  + 바탕화면/시작 메뉴 바로가기 + 제어판 제거 항목(HKCU)
#   2) 런처 사용자 데이터     %LOCALAPPDATA%\GhostX  (로그 · 로그인 유지 정보)
#   3) 패키징 결과           <리포>\build\dist
#   4) Unity Windows 빌드     <리포>\client\GhostXClient\Build\Windows
# 소스 · data · Unity 프로젝트(Assets) · 서버 · DB 는 건드리지 않는다.
param([switch]$Yes)

$ErrorActionPreference = 'Continue'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$local = [Environment]::GetFolderPath('LocalApplicationData')
$targets = @(
    @{ Name = '설치된 런처 · 게임';  Path = Join-Path $local 'Programs\GhostX' },
    @{ Name = '런처 사용자 데이터';  Path = Join-Path $local 'GhostX' },
    @{ Name = '패키징 결과';        Path = Join-Path $repo 'build\dist' },
    @{ Name = 'Unity Windows 빌드'; Path = Join-Path $repo 'client\GhostXClient\Build\Windows' }
)
$links = @(
    (Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'GhostX.lnk'),
    (Join-Path ([Environment]::GetFolderPath('Programs')) 'GhostX')
)
$regKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\GhostX'

Write-Host ''
Write-Host '=== GhostX 로컬 빌드 · 설치 정리 ===' -ForegroundColor Cyan
foreach ($t in $targets) {
    $state = if (Test-Path $t.Path) { '있음' } else { '없음' }
    Write-Host (" - {0}: {1}  [{2}]" -f $t.Name, $t.Path, $state)
}
Write-Host ' - 바로가기(바탕화면 · 시작 메뉴) · 제어판 제거 항목'
Write-Host ''

if (-not $Yes) {
    $a = Read-Host '위 항목을 모두 지울까요? (Y 입력 후 Enter)'
    if ($a -notmatch '^[Yy]$') { Write-Host '취소했습니다.'; return }
}

# 실행 중인 런처 · 게임 종료 (파일 잠김 방지)
$procs = Get-Process -ErrorAction SilentlyContinue | Where-Object {
    ($_.Name -in @('GhostXLauncher', 'GhostX')) -or ($_.Name -like 'GhostX_Uninstall_*')
}
foreach ($p in $procs) {
    Write-Host ("실행 중인 {0} (PID {1}) 종료" -f $p.Name, $p.Id)
    try { Stop-Process -Id $p.Id -Force -ErrorAction Stop } catch { Write-Host ("  종료 실패: {0}" -f $_.Exception.Message) -ForegroundColor Yellow }
}
if ($procs) { Start-Sleep -Milliseconds 800 }

$fail = 0
foreach ($l in $links) {
    if (Test-Path $l) {
        try { Remove-Item $l -Recurse -Force -ErrorAction Stop; Write-Host "지움: $l" }
        catch { $fail++; Write-Host ("지우기 실패: {0} — {1}" -f $l, $_.Exception.Message) -ForegroundColor Red }
    }
}
if (Test-Path $regKey) {
    try { Remove-Item $regKey -Recurse -Force -ErrorAction Stop; Write-Host '지움: 제어판 제거 항목 (HKCU …\Uninstall\GhostX)' }
    catch { $fail++; Write-Host ("지우기 실패: 제어판 제거 항목 — {0}" -f $_.Exception.Message) -ForegroundColor Red }
}
foreach ($t in $targets) {
    if (-not (Test-Path $t.Path)) { continue }
    try { Remove-Item $t.Path -Recurse -Force -ErrorAction Stop; Write-Host ("지움: {0} ({1})" -f $t.Name, $t.Path) }
    catch { $fail++; Write-Host ("지우기 실패: {0} — {1}" -f $t.Path, $_.Exception.Message) -ForegroundColor Red }
}

Write-Host ''
if ($fail -eq 0) { Write-Host '정리 끝 — 남은 항목 없음.' -ForegroundColor Green }
else { Write-Host ("정리 끝 — 실패 {0}개 (Unity 가 빌드 폴더를 잡고 있거나 파일이 열려 있으면 닫고 다시 실행)" -f $fail) -ForegroundColor Yellow }
