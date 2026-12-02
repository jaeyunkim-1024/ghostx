<#
GhostX 바탕화면 원클릭 업데이트 (ONECLICK 2026-11-29) — 바탕화면 "GhostX 업데이트.bat" 이 부른다.
사용자 흐름: Claude 에게 소스 수정 · push 를 시킴 → 끝났다는 보고 → 바탕화면 bat 더블클릭 → 이 PC 의 런처 · 게임에 반영.

  순서 (단계마다 진행 · 소요 시간 · 실패 이유를 한글로, 실패하면 거기서 멈추고 로그 경로 표시 — 몰래 대체 없음):
    1) Unity Windows 배포 빌드 — 메뉴 'GhostX/Build/Windows 배포 빌드' 와 같은 함수(WindowsReleaseBuild.Run, 모델 반입 검사 포함, 창만 없음)
       · Unity 에디터가 이 프로젝트를 열고 있으면(Temp/UnityLockfile 잠김) batchmode 를 못 씀 → 요청 파일
         client/GhostXClient/Logs/ExternalBuild/request.json → 열린 에디터의 Editor/ExternalBuildRequest.cs 가 소스 반영 · 컴파일 · 빌드 → result.json
       · 닫혀 있으면 Unity.exe -batchmode -quit -executeMethod GhostX.EditorTools.ExternalBuildRequest.BatchBuild
    2) tools/dist/make_release.ps1 -Source local (build/dist — 런처 exe · 게임 zip 조각 · manifest · release.json)
    3) 설치된 런처 업데이트(없으면 설치): build/dist/GhostXLauncher.exe --silent-install (설치 폴더 = 제어판 등록 위치 또는 %LOCALAPPDATA%\Programs\GhostX,
       바탕화면 · 시작 메뉴 바로가기 다시 만듦) → 설치된 런처 --update-game (게임 파일 받기 · 설치)
    4) 런처 실행

  옵션 (바탕화면 bat 은 옵션 없음 = 빌드 → 패키징 → 업데이트):
    -SkipBuild            Unity 빌드 건너뛰고 지금 Build/Windows 로 패키징 · 업데이트만
    -Maps "11 12"         빌드 전에 맵 일괄 조립(목록 문법 = 메뉴 '맵 일괄 조립' 과 같음: 번호 · a-b · mN · kr · cn · game) — 맵을 바꿨을 때. 씬 만들기도 같이 함
    -Scenes               빌드 전에 씬 만들기 (GhostX/Client/씬 만들기)
    -NoLaunch             끝나고 런처를 띄우지 않음
    -BuildTimeoutMin 120  Unity 단계 시간 제한(분)
  시험용: -InstallDir <폴더> -NoShortcut -NoRegister -UnityBuild <가짜 빌드> -OutDir <패키징 출력> -LogRoot <로그 폴더> -ProjectPath <Unity 프로젝트> -UnityExe <경로>

  서버(gx-game · API)는 건드리지 않는다 — 서버 코드가 바뀌었으면 서버 반영은 따로(메인 / game-rebuild). API · DB 터널이 꺼져 있으면 경고만.
  로그: build/local_update/<시각>/ (이 스크립트 전체 · Unity · make_release · 런처)
#>
param(
    [switch]$SkipBuild,
    [string]$Maps = '',
    [switch]$Scenes,
    [switch]$NoLaunch,
    [int]$BuildTimeoutMin = 120,
    # 시험용 덮어쓰기
    [string]$InstallDir = '',
    [switch]$NoShortcut,
    [switch]$NoRegister,
    [string]$UnityBuild = '',
    [string]$OutDir = '',
    [string]$LogRoot = '',
    [string]$ProjectPath = '',
    [string]$UnityExe = 'C:\Program Files\Unity\Hub\Editor\6000.3.29f1\Editor\Unity.exe'
)
$ErrorActionPreference = 'Stop'

$repo    = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$project = if ($ProjectPath) { [IO.Path]::GetFullPath($ProjectPath) } else { Join-Path $repo 'client\GhostXClient' }
$extDir  = Join-Path $project 'Logs\ExternalBuild'
$dist    = if ($OutDir) { [IO.Path]::GetFullPath($OutDir) } else { Join-Path $repo 'build\dist' }
$stamp   = Get-Date -Format 'yyyyMMdd_HHmmss'
$logDir  = if ($LogRoot) { Join-Path ([IO.Path]::GetFullPath($LogRoot)) $stamp } else { Join-Path $repo "build\local_update\$stamp" }
New-Item -ItemType Directory -Force $logDir | Out-Null
$mainLog = Join-Path $logDir 'local_update.log'
$utf8 = New-Object System.Text.UTF8Encoding($false)
$warnings = New-Object System.Collections.Generic.List[string]
$total = [Diagnostics.Stopwatch]::StartNew()
. (Join-Path $PSScriptRoot 'release_timings.ps1')   # 단계별 소요 시간 기록 (2026-12-03)
$timings = [ordered]@{}
$timingOk = $false

class StepFailed : System.Exception { StepFailed([string]$m) : base($m) {} }

function Say([string]$m, [string]$color = 'Gray') { Write-Host $m -ForegroundColor $color }
function Step([string]$m) { Write-Host ''; Write-Host ("[{0}] == {1}" -f (Get-Date -Format 'HH:mm:ss'), $m) -ForegroundColor Cyan }
function Elapsed([Diagnostics.Stopwatch]$sw) { '{0:00}:{1:00}' -f [math]::Floor($sw.Elapsed.TotalMinutes), $sw.Elapsed.Seconds }
function StepOk([string]$m, [Diagnostics.Stopwatch]$sw) { Say ("   완료 ({0}) — {1}" -f (Elapsed $sw), $m) 'Green' }
function Fail([string]$m, [string[]]$logs = @()) {
    Say ''
    Say "[실패] $m" 'Red'
    foreach ($l in $logs) { if ($l) { Say "   로그: $l" 'Yellow' } }
    throw [StepFailed]::new($m)
}

# 파일 끝 몇 줄 (실패 때 이유 보이기)
function Show-Tail([string]$path, [int]$n = 25) {
    if (-not $path -or -not (Test-Path $path)) { return }
    Say "   --- $([IO.Path]::GetFileName($path)) 마지막 $n 줄 ---" 'DarkGray'
    Get-Content $path -Tail $n -Encoding UTF8 -ErrorAction SilentlyContinue | ForEach-Object { Say "   $_" 'DarkGray' }
}

# 다른 프로세스가 쓰는 중인 로그에서 새 줄만 (공유 읽기)
function New-Tail([string]$path, [bool]$fromEnd) {
    $off = 0L
    if ($fromEnd -and (Test-Path $path)) { $off = (Get-Item $path).Length }
    return @{ Path = $path; Offset = $off }
}
function Read-Tail($t) {
    $lines = @()
    if (-not (Test-Path $t.Path)) { return $lines }
    try {
        $fs = [IO.File]::Open($t.Path, 'Open', 'Read', 'ReadWrite,Delete')
        try {
            if ($fs.Length -lt $t.Offset) { $t.Offset = 0 }
            $fs.Position = $t.Offset
            $sr = New-Object IO.StreamReader($fs, [Text.Encoding]::UTF8)
            $text = $sr.ReadToEnd()
            $t.Offset = $fs.Position
            $lines = $text -split "`r?`n" | Where-Object { $_.Length -gt 0 }
        } finally { $fs.Dispose() }
    } catch { }
    return $lines
}

function Read-Json([string]$path) {
    try { if (Test-Path $path) { return (Get-Content $path -Raw -Encoding UTF8 | ConvertFrom-Json) } } catch { }
    return $null
}

function Write-Atomic([string]$path, [string]$text) {
    $tmp = "$path.tmp"
    [IO.File]::WriteAllText($tmp, $text, $utf8)
    Move-Item -Force $tmp $path
}

# 이 프로젝트를 Unity 에디터가 열고 있나 — 열려 있으면 Temp/UnityLockfile 을 독점으로 잡고 있음
function Test-UnityOpen([string]$proj) {
    $lf = Join-Path $proj 'Temp\UnityLockfile'
    if (-not (Test-Path $lf)) { return $false }
    try { $fs = [IO.File]::Open($lf, 'Open', 'ReadWrite', 'None'); $fs.Dispose(); return $false }
    catch { return $true }
}

function Test-Port([int]$port) {
    $c = New-Object Net.Sockets.TcpClient
    try { return $c.ConnectAsync('127.0.0.1', $port).Wait(700) -and $c.Connected } catch { return $false } finally { $c.Dispose() }
}

function Quote([string]$s) { if ($s -match '[\s"]') { '"' + ($s -replace '"', '\"') + '"' } else { $s } }

# Unity 로그에서 보여 줄 줄 (우리 로그 · 컴파일 오류 · 빌드 끝)
function Show-UnityLines($lines) {
    foreach ($l in $lines) {
        if ($l -match '\[GhostX\]|error CS\d+|Build Finished|Build completed|Exiting batchmode|Aborting batchmode|Scripts have compiler errors') {
            $s = $l.Trim()
            if ($s.Length -gt 220) { $s = $s.Substring(0, 220) + ' …' }
            $color = 'DarkGray'
            if ($s -match 'error CS|오류|실패|Error') { $color = 'Yellow' }
            Say "   | $s" $color
        }
    }
}

# ======================================================================== 1. Unity 빌드
function Invoke-UnityBuild {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $id = "u$stamp"
    $doScenes = [bool]$Scenes
    if ($Maps.Trim()) {
        $doScenes = $true
        Say "   맵 일괄 조립: $Maps → 씬 만들기도 같이 합니다 (맵 프리팹이 바뀌면 씬을 다시 만들어야 함)"
    }
    New-Item -ItemType Directory -Force $extDir | Out-Null
    foreach ($f in 'result.json', 'status.json') { $p = Join-Path $extDir $f; if (Test-Path $p) { Remove-Item -Force $p } }
    $resultPath = Join-Path $extDir 'result.json'
    $deadline = (Get-Date).AddMinutes($BuildTimeoutMin)

    if (Test-UnityOpen $project) {
        # ---------------- 열린 에디터에 요청
        Say '   Unity 에디터가 이 프로젝트를 열고 있음 → 열린 에디터에 빌드 요청 (에디터 창은 그대로 두세요)'
        $beatPath = Join-Path $extDir 'editor_heartbeat.json'
        $beatAge = 9999
        if (Test-Path $beatPath) { $beatAge = ((Get-Date).ToUniversalTime() - (Get-Item $beatPath).LastWriteTimeUtc).TotalSeconds }
        if ($beatAge -gt 15) {
            $when = '기록 없음'
            if ($beatAge -lt 9999) { $when = "$([int]$beatAge)초 전" }
            Say "   (에디터 감시 스크립트 마지막 응답: $when — 에디터가 바쁘거나 아직 ExternalBuildRequest 가 컴파일되지 않았을 수 있음, 90초 기다려 봄)" 'Yellow'
        }
        $editorLog = Join-Path $env:LOCALAPPDATA 'Unity\Editor\Editor.log'
        $tail = New-Tail $editorLog $true
        $req = [ordered]@{ id = $id; maps = $Maps.Trim(); scenes = $doScenes; createdUtc = (Get-Date).ToUniversalTime().ToString('o') }
        Write-Atomic (Join-Path $extDir 'request.json') ($req | ConvertTo-Json)
        Say "   요청 $id 보냄 → $extDir\request.json"
        $lastStage = ''
        $lastNote = [Diagnostics.Stopwatch]::StartNew()
        $picked = $false
        while ($true) {
            Start-Sleep -Seconds 2
            Show-UnityLines (Read-Tail $tail)
            $res = Read-Json $resultPath
            if ($res -and $res.id -eq $id) { break }
            $st = Read-Json (Join-Path $extDir 'status.json')
            if ($st -and $st.id -eq $id) {
                $picked = $true
                if ($st.stage -ne $lastStage) {
                    Say ("   [{0}] {1} — {2}" -f (Elapsed $sw), $st.stage, $st.message)
                    $lastStage = $st.stage
                    $lastNote.Restart()
                }
            }
            if (-not $picked -and $sw.Elapsed.TotalSeconds -gt 90) {
                $rq = Join-Path $extDir 'request.json'
                if (Test-Path $rq) { Remove-Item -Force $rq }
                Fail ('열린 Unity 에디터가 90초 안에 빌드 요청을 받지 않았습니다. 처음이면 Unity 창을 한 번 눌러(포커스) 스크립트 컴파일이 끝나게 한 뒤 다시 실행하세요. ' +
                      '(Editor/ExternalBuildRequest.cs 가 컴파일돼야 요청을 받음 · Play 중이거나 창(대화상자)이 떠 있으면 그것부터 닫기)') @($editorLog, $mainLog)
            }
            if (-not (Test-UnityOpen $project)) {
                Start-Sleep -Seconds 1
                $res = Read-Json $resultPath
                if ($res -and $res.id -eq $id) { break }
                Fail 'Unity 에디터가 빌드 도중 닫혔습니다.' @($editorLog, $mainLog)
            }
            if ((Get-Date) -gt $deadline) {
                $rq = Join-Path $extDir 'request.json'
                if (Test-Path $rq) { Remove-Item -Force $rq }
                Fail "Unity 단계가 $BuildTimeoutMin 분 안에 끝나지 않았습니다 (마지막 단계: $lastStage). Unity Console 을 확인하세요. 더 길게: -BuildTimeoutMin" @($editorLog, $mainLog)
            }
            if ($lastNote.Elapsed.TotalSeconds -ge 30) {
                $busy = ''
                if (Test-Path $beatPath) {
                    $age = ((Get-Date).ToUniversalTime() - (Get-Item $beatPath).LastWriteTimeUtc).TotalSeconds
                    if ($age -gt 10) { $busy = ' · Unity 가 빌드로 바쁨(정상)' }
                }
                $stageText = $lastStage
                if (-not $stageText) { $stageText = '에디터 응답 기다림' }
                Say ("   … {0} 경과 ({1}{2})" -f (Elapsed $sw), $stageText, $busy) 'DarkGray'
                $lastNote.Restart()
            }
        }
        $res = Read-Json $resultPath
        if (-not $res.ok) { Fail "Unity 빌드 실패: $($res.message)" @($editorLog, $mainLog) }
        StepOk "열린 에디터에서 빌드 — $($res.message)" $sw
        return
    }

    # ---------------- 닫힌 에디터: batchmode
    if (-not (Test-Path $UnityExe)) { Fail "Unity 에디터 실행 파일이 없습니다: $UnityExe (Unity 6000.3.29f1 설치 확인, 다른 경로면 -UnityExe)" @($mainLog) }
    $unityLog = Join-Path $logDir 'unity_batch.log'
    Say '   Unity 에디터가 닫혀 있음 → batchmode 로 빌드 (창 없이, 처음엔 자료 가져오기로 오래 걸릴 수 있음)'
    $argList = @('-batchmode', '-quit', '-projectPath', (Quote $project), '-executeMethod', 'GhostX.EditorTools.ExternalBuildRequest.BatchBuild',
                 '-logFile', (Quote $unityLog), '-gxId', $id)
    if ($Maps.Trim()) { $argList += @('-gxMaps', (Quote $Maps.Trim())) }
    if ($doScenes) { $argList += '-gxScenes' }
    $p = Start-Process -FilePath $UnityExe -ArgumentList ($argList -join ' ') -PassThru -WindowStyle Hidden
    $null = $p.Handle   # 종료 코드를 읽으려면 핸들을 잡아 둠
    Say "   Unity batchmode 시작 (pid $($p.Id)) — 로그 $unityLog"
    $tail = New-Tail $unityLog $false
    $lastNote = [Diagnostics.Stopwatch]::StartNew()
    while (-not $p.HasExited) {
        Start-Sleep -Seconds 2
        Show-UnityLines (Read-Tail $tail)
        $st = Read-Json (Join-Path $extDir 'status.json')
        if ($lastNote.Elapsed.TotalSeconds -ge 30) {
            $stage = ''
            if ($st -and $st.id -eq $id) { $stage = " · $($st.stage)" }
            Say ("   … {0} 경과{1}" -f (Elapsed $sw), $stage) 'DarkGray'
            $lastNote.Restart()
        }
        if ((Get-Date) -gt $deadline) {
            try { $p.Kill() } catch { }
            Fail "Unity batchmode 가 $BuildTimeoutMin 분 안에 끝나지 않아 멈췄습니다. 더 길게: -BuildTimeoutMin" @($unityLog, $mainLog)
        }
    }
    $p.WaitForExit()
    Show-UnityLines (Read-Tail $tail)
    $code = $p.ExitCode
    $res = Read-Json $resultPath
    if (-not $res -or $res.id -ne $id) {
        Show-Tail $unityLog 30
        $why = '결과 파일을 남기지 못했습니다'
        if (-not (Test-Path $unityLog)) { $why = 'Unity 가 로그도 남기지 못하고 끝났습니다 (실행 파일 · 프로젝트 경로 확인)' }
        elseif (Select-String -Path $unityLog -Pattern 'error CS\d+' -Quiet) { $why = '스크립트 컴파일 오류 (로그의 error CS 줄)' }
        elseif (Select-String -Path $unityLog -Pattern 'another Unity instance|It looks like another Unity' -Quiet) { $why = '다른 Unity 가 이 프로젝트를 열고 있음' }
        elseif (Select-String -Path $unityLog -Pattern 'licen[cs]e' -Quiet) { $why = '라이선스 문제일 수 있음 (Unity Hub 로그인 확인)' }
        Fail "Unity batchmode 종료 코드 $code — $why" @($unityLog, $mainLog)
    }
    if (-not $res.ok) { Fail "Unity 빌드 실패: $($res.message)" @($unityLog, $mainLog) }
    StepOk "batchmode 빌드 — $($res.message)" $sw
}

# ======================================================================== 2. 패키징
function Invoke-MakeRelease {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $mk = Join-Path $PSScriptRoot 'make_release.ps1'
    $mkLog = Join-Path $logDir 'make_release.log'
    $a = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $mk, '-Source', 'local')
    if ($UnityBuild) { $a += @('-UnityBuild', $UnityBuild) }
    if ($OutDir) { $a += @('-OutDir', $dist) }
    $w = New-Object IO.StreamWriter($mkLog, $false, $utf8)
    # 자식 PowerShell 의 stderr 줄(2>&1)이 Stop 이면 여기서 예외가 됨 → 줄로만 보여 주고 성패는 종료 코드로 판단
    $ErrorActionPreference = 'Continue'
    try {
        & powershell.exe @a 2>&1 | ForEach-Object {
            $line = "$_"
            $w.WriteLine($line)
            $color = 'Gray'
            if ($line -match '^\[오류\]|error') { $color = 'Yellow' }
            Say "   | $line" $color
        }
        $code = $LASTEXITCODE
    } finally { $w.Dispose(); $ErrorActionPreference = 'Stop' }
    if ($code -ne 0) { Fail "make_release.ps1 실패 (종료 코드 $code) — 위 [오류] 줄 확인" @($mkLog, $mainLog) }
    $rel = Read-Json (Join-Path $dist 'release.json')
    if (-not $rel) { Fail "make_release 는 끝났지만 release.json 이 없습니다: $dist" @($mkLog) }
    StepOk "빌드 $($rel.build) · 런처 v$($rel.version) · 프로토콜 $($rel.protocol) → $dist" $sw
    return $rel
}

# ======================================================================== 3. 런처 · 게임 반영
function Get-InstallDir {
    if ($InstallDir) { return [IO.Path]::GetFullPath($InstallDir).TrimEnd('\') }
    try {
        $loc = (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\GhostX' -ErrorAction Stop).InstallLocation
        if ($loc -and (Test-Path (Join-Path $loc 'ghostx_install.json'))) { return $loc.TrimEnd('\') }
    } catch { }
    return (Join-Path $env:LOCALAPPDATA 'Programs\GhostX')
}

function Get-RunningIn([string]$dir, [string]$name) {
    $prefix = $dir.TrimEnd('\') + '\'
    @(Get-Process -Name $name -ErrorAction SilentlyContinue | Where-Object {
        $path = $null
        try { $path = $_.Path } catch { }
        $path -and $path.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)
    })
}

function Invoke-Launcher([string]$exe, [string[]]$launcherArgs, [string]$what, [string]$launcherLog) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $tail = New-Tail $launcherLog $true
    $p = Start-Process -FilePath $exe -ArgumentList (($launcherArgs | ForEach-Object { Quote $_ }) -join ' ') -PassThru
    $null = $p.Handle
    $lastNote = [Diagnostics.Stopwatch]::StartNew()
    while (-not $p.HasExited) {
        Start-Sleep -Milliseconds 700
        foreach ($l in (Read-Tail $tail)) { Say "   | $l" 'DarkGray' }
        if ($lastNote.Elapsed.TotalSeconds -ge 20) { Say ("   … {0} {1} 중" -f (Elapsed $sw), $what) 'DarkGray'; $lastNote.Restart() }
    }
    $p.WaitForExit()
    foreach ($l in (Read-Tail $tail)) { Say "   | $l" 'DarkGray' }
    return $p.ExitCode
}

function Update-Installed($rel) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $newExe = Join-Path $dist 'GhostXLauncher.exe'
    if (-not (Test-Path $newExe)) { Fail "새 런처가 없습니다: $newExe" @($mainLog) }
    $dir = Get-InstallDir
    $installedExe = Join-Path $dir 'GhostXLauncher.exe'
    $launcherLog = Join-Path $logDir 'launcher.log'
    $before = '없음 (새로 설치)'
    if (Test-Path $installedExe) { $before = 'v' + ((Get-Item $installedExe).VersionInfo.ProductVersion -split '\+')[0] }
    Say "   설치 폴더: $dir (지금 런처 $before → v$($rel.version))"

    $games = Get-RunningIn $dir 'GhostX'
    if ($games.Count -gt 0) { Fail "설치된 게임(GhostX.exe, pid $($games[0].Id))이 실행 중입니다 — 게임을 닫고 다시 실행하세요." @($mainLog) }
    $launchers = Get-RunningIn $dir 'GhostXLauncher'
    foreach ($l in $launchers) {
        Say "   실행 중인 런처(pid $($l.Id))를 닫습니다 (업데이트 뒤 다시 띄움)"
        try { $null = $l.CloseMainWindow() } catch { }
        if (-not $l.WaitForExit(8000)) {
            try { Stop-Process -Id $l.Id -Force -ErrorAction Stop } catch { Fail "실행 중인 런처(pid $($l.Id))를 닫지 못했습니다: $($_.Exception.Message)" @($mainLog) }
        }
    }

    Say '   (1/2) 런처 설치 · 업데이트 (--silent-install)'
    $a = @('--silent-install', '--install-dir', $dir, '--log', $launcherLog)
    if ($NoShortcut) { $a += '--no-shortcut' }
    if ($NoRegister) { $a += '--no-register' }
    $code = Invoke-Launcher $newExe $a '런처 설치' $launcherLog
    if ($code -ne 0) { Show-Tail $launcherLog; Fail "런처 무인 설치 실패 (종료 코드 $code)" @($launcherLog, $mainLog) }
    if (-not (Test-Path $installedExe)) { Fail "설치 뒤에도 런처가 없습니다: $installedExe" @($launcherLog) }
    $after = ((Get-Item $installedExe).VersionInfo.ProductVersion -split '\+')[0]
    if ($after -ne $rel.version) { Fail "설치된 런처 버전이 v$after 입니다 (기대 v$($rel.version))" @($launcherLog) }
    if (-not $NoShortcut) {
        $lnk = Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'GhostX.lnk'
        if (Test-Path $lnk) { Say "   바탕화면 바로가기: $lnk" } else { $warnings.Add("바탕화면 바로가기가 보이지 않습니다: $lnk (런처 로그 확인)") }
    }

    Say '   (2/2) 게임 파일 받기 · 설치 (--update-game, 로컬 build/dist 에서 — 1~3분)'
    $code = Invoke-Launcher $installedExe @('--update-game', '--log', $launcherLog) '게임 받기 · 설치' $launcherLog
    if ($code -ne 0) { Show-Tail $launcherLog; Fail "게임 받기 · 설치 실패 (종료 코드 $code) — 게임이 실행 중이거나 디스크 공간 부족일 수 있음" @($launcherLog, $mainLog) }
    $gm = Read-Json (Join-Path $dir 'Game\game_manifest.json')
    if (-not $gm -or [int]$gm.build -ne [int]$rel.build) { Fail "설치된 게임 빌드($($gm.build))가 새 빌드($($rel.build))와 다릅니다" @($launcherLog) }
    StepOk "런처 v$after · 게임 빌드 $($gm.build) (프로토콜 $($gm.protocol)) → $dir" $sw
    return $installedExe
}

# ======================================================================== 실행
$exitCode = 0
try { Start-Transcript -Path $mainLog -Append | Out-Null } catch { }
try {
    Say ''
    Say '=== GhostX 원클릭 업데이트 (Unity 빌드 → 패키징 → 설치된 런처 · 게임 반영 → 런처 실행) ===' 'Cyan'
    Say "   리포 $repo"
    Say "   로그 $logDir"

    Step '0. 확인'
    # 런처가 접속할 API = launcher.json 의 apiBase (DEPLOY 11-30 부터 운영 서버 https://129-225-183-134.sslip.io)
    $apiBase = 'http://127.0.0.1:5000'
    try { $apiBase = ([string](Get-Content (Join-Path $repo 'launcher\GhostX.Launcher\launcher.json') -Raw -Encoding UTF8 | ConvertFrom-Json).apiBase).TrimEnd('/') } catch { }
    if ($apiBase -match '127\.0\.0\.1|localhost') {
        if (-not (Test-Port 5000)) { $warnings.Add("API($apiBase)가 꺼져 있음 — 런처 로그인 · 게임 시작이 안 됨 (서버는 이 스크립트가 켜지 않음)") }
        if (-not (Test-Port 3306)) { $warnings.Add('DB 터널(127.0.0.1:3306)이 꺼져 있음 — deploy/db-tunnel.ps1 창부터 (서버가 DB 를 못 씀)') }
    } else {
        try { [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12; $null = Invoke-WebRequest -UseBasicParsing -TimeoutSec 8 "$apiBase/health" }
        catch { $warnings.Add("운영 API($apiBase)가 응답하지 않음 — 런처 로그인 · 게임 시작이 안 됨 (상태: deploy/deploy-server.ps1 -Status)") }
    }
    foreach ($w in $warnings) { Say "   [경고] $w" 'Yellow' }
    if ($warnings.Count -eq 0) { Say "   API($apiBase) 응답 있음" }

    if ($SkipBuild) {
        Step '1. Unity 빌드 — 건너뜀 (-SkipBuild, 지금 Build/Windows 그대로)'
    } else {
        Step '1. Unity Windows 배포 빌드 (모델 반입 검사 포함)'
        $stageSw = [Diagnostics.Stopwatch]::StartNew()
        Invoke-UnityBuild
        $timings['unity_build'] = $stageSw.Elapsed.TotalSeconds
    }

    Step '2. 패키징 (make_release -Source local)'
    $stageSw = [Diagnostics.Stopwatch]::StartNew()
    $rel = Invoke-MakeRelease
    $timings['package'] = $stageSw.Elapsed.TotalSeconds

    Step '3. 설치된 런처 · 게임 반영'
    $stageSw = [Diagnostics.Stopwatch]::StartNew()
    $installedExe = Update-Installed $rel
    $timings['install'] = $stageSw.Elapsed.TotalSeconds
    $timingOk = $true

    if ($NoLaunch) {
        Step '4. 런처 실행 — 건너뜀 (-NoLaunch)'
    } else {
        Step '4. 런처 실행'
        Start-Process -FilePath $installedExe -WorkingDirectory (Split-Path $installedExe)
        Say "   $installedExe"
    }

    Say ''
    Say ("=== 끝 ({0}) — 런처 v{1} · 게임 빌드 {2} ===" -f (Elapsed $total), $rel.version, $rel.build) 'Green'
    Say '   서버(gx-game · API)는 건드리지 않았습니다 — 서버 코드가 바뀐 업데이트면 서버 반영은 따로(메인 / game-rebuild).'
    Say '   런처가 "서버 업데이트를 기다리는 중" 이라고 하면 서버 프로토콜이 아직 옛 것 → 서버 반영 뒤 [다시 확인].'
} catch {
    $exitCode = 1
    if ($_.Exception -isnot [StepFailed]) {
        Say ''
        Say "[실패] 예상하지 못한 오류: $($_.Exception.Message)" 'Red'
        Say "   위치: $($_.InvocationInfo.PositionMessage)" 'DarkGray'
    }
    Say ''
    Say ("=== 멈춤 ({0}) — 위 [실패] 이유를 확인하세요. 전체 로그: {1} ===" -f (Elapsed $total), $mainLog) 'Red'
} finally {
    # 단계별 소요 시간 → build/release_timings.json (2026-12-03, tools/dist/release_timings.ps1 — 3단계 「게임 실행 중」 멈춤이면 Unity 빌드 시간만 실패 기록으로)
    if ($timings.Count -gt 0 -and -not $LogRoot) { try { Add-GxTiming 'local_update' $stamp $timings $timingOk } catch { Say "[경고] 시간 기록 실패: $($_.Exception.Message)" 'Yellow' } }
    if ($warnings.Count -gt 0) {
        Say ''
        foreach ($w in $warnings) { Say "[경고] $w" 'Yellow' }
    }
    try { Stop-Transcript | Out-Null } catch { }
}
exit $exitCode
