# Claude 에디터 브리지 헬퍼 — 열린 Unity 에디터에 명령을 보내고 결과를 기다린다 (Windows PowerShell 5.1).
# 사용법은 같은 폴더 README.md.
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools/unity/uc.ps1 apply "GhostX/Client/씬 만들기"
#   ... uc.ps1 status | refresh | play | stop | shot | log [errors] [줄수] | test <시나리오> | menu "<메뉴>" | wait <초> | open "<씬>" [save|discard]
param(
    [Parameter(Position = 0)][string]$Command = "status",
    [Parameter(Position = 1)][string]$Arg = "",
    [Parameter(Position = 2)][string]$Arg2 = "",
    [double]$Num = 0,
    [int]$Timeout = 0,
    [switch]$NoPlay,
    [switch]$Raw
)

$ErrorActionPreference = "Stop"
$root = Resolve-Path (Join-Path $PSScriptRoot "..\..\client\GhostXClient")
$auto = Join-Path $root "Automation"
$inbox = Join-Path $auto "inbox"
$outbox = Join-Path $auto "outbox"
foreach ($d in @($inbox, $outbox)) { if (-not (Test-Path $d)) { New-Item -ItemType Directory -Force $d | Out-Null } }

# 브리지가 살아 있는지 (heartbeat 가 30초 안)
$beat = Join-Path $auto "heartbeat.json"
if (-not (Test-Path $beat)) {
    Write-Output "브리지 응답 없음: $beat 가 없습니다. Unity 를 열고 컴파일이 끝났는지 확인하세요 (Assets/_Project/Editor/Automation/ClaudeBridge.cs)."
    exit 2
}
$age = ((Get-Date) - (Get-Item $beat).LastWriteTime).TotalSeconds
if ($age -gt 30) { Write-Output ("경고: heartbeat 가 {0:N0}초 전 — Unity 가 멈췄거나 뒤에서 느리게 돌고 있을 수 있습니다." -f $age) }

$map = @{ "shot" = "screenshot"; "test" = "runTest"; "open" = "openScene"; "clear" = "clearLog" }
$cmd = if ($map.ContainsKey($Command)) { $map[$Command] } else { $Command }

$num = $Num
if ($cmd -eq "wait" -and $num -eq 0 -and $Arg) { $num = [double]$Arg; $Arg = "" }
if ($cmd -eq "log") {
    if ($Arg -match '^\d+$') { $num = [double]$Arg; $Arg = "" }
    if ($Arg2 -match '^\d+$') { $num = [double]$Arg2 }
}
if ($cmd -eq "apply" -and $NoPlay) { $Arg2 = "noplay" }

$id = (Get-Date -Format "yyyyMMdd_HHmmss_fff") + "_" + $cmd
$obj = [ordered]@{ id = $id; cmd = $cmd; arg = $Arg; arg2 = $Arg2; num = $num; w = 0; h = 0 }
$json = $obj | ConvertTo-Json -Compress
$tmp = Join-Path $inbox ($id + ".tmp")
[IO.File]::WriteAllText($tmp, $json, (New-Object Text.UTF8Encoding($false)))
Move-Item $tmp (Join-Path $inbox ($id + ".json"))

$limit = if ($Timeout -gt 0) { $Timeout } else {
    switch ($cmd) { "apply" { 1200 } "menu" { 900 } "refresh" { 600 } "runTest" { 360 } "play" { 200 } default { 60 } }
}
$out = Join-Path $outbox ($id + ".json")
$sw = [Diagnostics.Stopwatch]::StartNew()
$lastNote = ""
while (-not (Test-Path $out)) {
    if ($sw.Elapsed.TotalSeconds -gt $limit) {
        Write-Output "시간 초과 ($limit 초): 결과 $out 가 없습니다. heartbeat: $(Get-Content $beat -Raw -Encoding UTF8)"
        exit 3
    }
    Start-Sleep -Milliseconds 400
    try {
        $b = Get-Content $beat -Raw -Encoding UTF8 | ConvertFrom-Json
        if ($b.pending -and $b.pending -ne $lastNote) { $lastNote = $b.pending; Write-Output ("… " + $b.pending) }
    } catch { }
}
Start-Sleep -Milliseconds 100
$text = Get-Content $out -Raw -Encoding UTF8
if ($Raw) { Write-Output $text; exit 0 }
$r = $text | ConvertFrom-Json
Write-Output ("[{0}] {1} — {2} ({3:N1}s)" -f $r.status, $r.cmd, $r.message, $r.seconds)
if ($r.errors -and $r.errors.Count -gt 0) { foreach ($e in $r.errors) { Write-Output ("  {0}:{1}: {2}" -f $e.file, $e.line, $e.message) } }
if ($r.shot) { Write-Output ("스크린샷: " + $r.shot) }
if ($r.data) { Write-Output $r.data }
if ($r.status -ne "ok") { exit 1 }
