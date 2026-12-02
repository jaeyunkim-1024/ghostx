<#
배포 단계별 소요 시간 기록 (2026-12-03 사용자 요청 「그동안 걸린 시간 측정해서 … 사용자들에게 알림」).
release.ps1 · local_update.ps1 이 점(.)으로 불러 씀. 기록 파일 = build/release_timings.json (리포의 /build/ 는 .gitignore — 커밋 안 됨).

  Add-GxTiming -Kind release|local_update -Label <버전 등> -Stages ([ordered]@{ upload = 812.4; ... }) -Ok $true
  Get-GxDeployEstimateMinutes  → 지난 성공한 release 기록(최근 5번)의 「GitHub 업로드 + 서버 이미지 빌드」 평균(분, 올림). 기록 없으면 $null
    = 업로드 시작 알림 「약 N분 뒤 서버 배포로 잠시 접속이 끊깁니다」의 N (끊기는 때 = 서버 이미지 빌드 끝 → 종료 안내 10초)

  단계 이름 (초):
    release      check(1/4 확인) · package(2/4 배포 파일 · Unity 빌드 확인) · upload(3/4 GitHub 업로드) ·
                 server_build(4/4 서버 이미지 미리 빌드) · shutdown(종료 안내 → 저장 · 끊기 완료 대기) · server_swap(4/4 서버 교체)
    local_update unity_build(1. Unity 빌드) · package(2. 패키징) · install(3. 설치본 반영)
#>

function Get-GxTimingPath {
    $root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
    return (Join-Path $root 'build\release_timings.json')
}

function Read-GxTimings {
    $path = Get-GxTimingPath
    if (-not (Test-Path $path)) { return @() }
    try {
        $raw = [IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)
        if (-not $raw.Trim()) { return @() }
        $o = ConvertFrom-Json $raw   # Windows PowerShell 5.1: JSON 배열이 객체 하나(배열)로 나옴 → 풀어서 돌려줌
        return @($o | ForEach-Object { $_ })
    } catch {
        Write-Host "  [경고] 시간 기록 파일을 읽지 못함 ($path): $($_.Exception.Message) — 이번 기록부터 새로 씀" -ForegroundColor Yellow
        return @()
    }
}

function Add-GxTiming([string]$Kind, [string]$Label, $Stages, [bool]$Ok) {
    $path = Get-GxTimingPath
    $list = New-Object System.Collections.ArrayList
    foreach ($r in (Read-GxTimings)) { [void]$list.Add($r) }
    $st = [ordered]@{}
    $total = 0.0
    foreach ($k in $Stages.Keys) { $v = [math]::Round([double]$Stages[$k], 1); $st[$k] = $v; $total += $v }
    [void]$list.Add([pscustomobject]@{
        kind   = $Kind
        label  = $Label
        at     = (Get-Date).ToString('yyyy-MM-ddTHH:mm:ssK')
        ok     = $Ok
        total  = [math]::Round($total, 1)
        stages = [pscustomobject]$st
    })
    while ($list.Count -gt 50) { $list.RemoveAt(0) }   # 최근 50번만
    try {
        New-Item -ItemType Directory -Force (Split-Path $path) | Out-Null
        $json = ConvertTo-Json -InputObject @($list.ToArray()) -Depth 6
        [IO.File]::WriteAllText($path, $json, (New-Object System.Text.UTF8Encoding($false)))
        $parts = @($st.Keys | ForEach-Object { "$_ $([math]::Round($st[$_] / 60, 1))분" }) -join ' · '
        Write-Host "  시간 기록 ($Kind $Label, $(if ($Ok) { '성공' } else { '실패' })): $parts → $path"
    } catch {
        Write-Host "  [경고] 시간 기록을 쓰지 못함 ($path): $($_.Exception.Message)" -ForegroundColor Yellow
    }
}

function Get-GxDeployEstimateMinutes {
    $rows = @(Read-GxTimings | Where-Object { $_.kind -eq 'release' -and $_.ok -and $_.stages -and $null -ne $_.stages.upload -and $null -ne $_.stages.server_build })
    if ($rows.Count -eq 0) { return $null }
    $recent = @($rows | Select-Object -Last 5)
    $sum = 0.0
    foreach ($r in $recent) { $sum += [double]$r.stages.upload + [double]$r.stages.server_build }
    return [int][math]::Max(1, [math]::Ceiling($sum / $recent.Count / 60))
}
