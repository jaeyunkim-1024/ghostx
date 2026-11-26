# 개발 계정 테스트 키트 지급 (다시 실행해도 됨).
# - 개발 계정(client/GhostXClient/Automation/config.json 의 email)의 첫 캐릭터에
#   세검·이도·대검·너클 요괴병기를 가방에 넣고, 데리고 다니는 3칸을 맞춘다 (2026-11-27 사용자 결정):
#     활성 = 레비아탄 30021 (대검) · 대기1 = 켈베로스 20003 (이도) · 대기2 = 이프리트 50016 (너클)
#   파천의 칼날 30069 (대검, 중국판 출신) 은 가방에 둔다. 예전 활성 마사무네 10010·대기2 해태 20017 은 가방으로 내려감.
# - 접속 중이면 먼저 ACCOUNT_KICK (게임 서버가 저장하면서 덮어쓰지 않게).
# - DB 비밀번호는 deploy/dev-env.ps1 에서 읽고 출력하지 않는다. MySQL 은 docker 컨테이너 gx-mysql.
# 쓰는 법 (03.Dev/ghostx 에서):  powershell -NoProfile -ExecutionPolicy Bypass -File tools/dev/grant_test_kit.ps1
#   -Forge : 큐브·슈퍼큐브 연성 결과 요괴병기 중 새 스킬 동작을 모두 덮는 9종도 가방에 넣음 (2026-11-26 ARM40, 17-연성_요괴병기_스킬.md)
#            (그중 켈베로스·이프리트는 2026-11-27 부터 기본 키트에 들어감 — 겹치면 하나만)
#   -PetMenu : 요괴병기 메뉴 4탭 시험용 (2026-11-26 PETMENU, 01.Rebuild/03.원작_동작_분석/18-요괴병기_메뉴.md)
#              캐릭터를 루나 연구소(124) 제노바 앞으로 · 소지금 20만원 이상 (창고 확장 3번 = 1500 + 2만 + 10만)
#              요괴병기 창고(처음 2칸) = 타이거샤크 + 비룡 (합성하면 로렐라이) → 창고가 가득이라 연성·생성 "창고 가득" 도 바로 확인
#              가방 = 비류 GX-Seed 1 + 비류 생성 재료 전부 (모레의 낡은 철판조각 5 · 드라크의 날개가죽 2 · X시리즈 요력엔진 1 · 순도 1% 요혼 3)
#              시험 순서: 시드 오른쪽 클릭 "도감에 등록" → [요괴병기창고] 로 칸 늘리기 → 생성 탭 비류 생성 → 합성 탭 → 관리 탭 옮기기·환원·이름
param([switch]$Forge, [switch]$PetMenu)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
Set-Location $root
. "$root/deploy/dev-env.ps1" | Out-Null

$cs = $env:ConnectionStrings__GhostX
$u = ($cs -split ';' | Where-Object { $_ -like 'User ID=*' }) -replace 'User ID=', ''
$p = ($cs -split ';' | Where-Object { $_ -like 'Password=*' }) -replace 'Password=', ''
$cfg = Get-Content "$root/client/GhostXClient/Automation/config.json" -Raw | ConvertFrom-Json
$email = $cfg.email

function Sql([string]$q) {
    $out = docker exec -e MYSQL_PWD=$p gx-mysql mysql -u $u ghostx --default-character-set=utf8mb4 -N -B -e $q 2>&1
    if ($LASTEXITCODE -ne 0) { throw "SQL 실패: $out" }
    return $out
}

# 세검 · 이도 · 대검 · 너클 (원작 번호). 10001·20001·30001 등 기존 + 테스트 키트 추가분 (data/items.csv)
#   2026-11-27: 켈베로스 20003 · 파천의 칼날 30069 · 이프리트 50016 추가 (켈베로스·이프리트는 -Forge 에도 있음 — 이미 있으면 건너뜀)
$kit = @(10001, 10002, 10010, 10011, 20001, 20002, 20003, 20017, 20018, 30001, 30002, 30021, 30025, 30069, 50016)
$active = 30021; $wait1 = 20003; $wait2 = 50016   # 레비아탄(활성, 대검) · 켈베로스(대기1, 이도) · 이프리트(대기2, 너클) — 2026-11-27 사용자 결정 ("파천 빼고 이프리트")

$acc = Sql "SELECT account_id FROM account WHERE email='$email';"
if (-not $acc) { throw "개발 계정이 DB 에 없음: $email" }
$char = Sql "SELECT char_id FROM ``character`` WHERE account_id=$acc AND deleted_at IS NULL ORDER BY slot LIMIT 1;"
if (-not $char) { throw "개발 계정에 캐릭터가 없음 (게임에서 먼저 만드세요)" }
Write-Host "개발 캐릭터 char_id=$char"

Sql "INSERT INTO server_command(type, account_id) VALUES ('ACCOUNT_KICK', $acc);" | Out-Null
Write-Host "접속 끊기 요청 → 7초 대기 (게임 서버가 켜져 있으면 처리됨)"
Start-Sleep -Seconds 7

Sql "UPDATE ``character`` SET level = GREATEST(level, 10) WHERE char_id=$char;" | Out-Null   # 설계 최고 레벨 10 (스킬 레벨 제한은 개발 설정으로 무시)

# 가진 요괴병기
$owned = @{}
foreach ($line in (Sql "SELECT item_uid, item_id, container, slot FROM character_item WHERE char_id=$char;")) {
    $c = "$line" -split "`t"; if ($c.Count -lt 4) { continue }
    $owned["$($c[0])"] = @{ uid = [long]$c[0]; id = [int]$c[1]; con = [int]$c[2]; slot = [int]$c[3] }
}
function FreeBagSlot {
    $used = @($owned.Values | Where-Object { $_.con -eq 0 } | ForEach-Object { $_.slot })
    for ($s = 0; $s -lt 30; $s++) { if ($used -notcontains $s) { return $s } }
    throw "가방이 가득 참"
}
foreach ($id in $kit) {
    if (-not ($owned.Values | Where-Object { $_.id -eq $id })) {
        $s = FreeBagSlot
        Sql "INSERT INTO character_item (char_id, item_id, container, slot, count) VALUES ($char, $id, 0, $s, 1);" | Out-Null
        $uid = [long](Sql "SELECT item_uid FROM character_item WHERE char_id=$char AND container=0 AND slot=$s;")
        $owned["$uid"] = @{ uid = $uid; id = $id; con = 0; slot = $s }
        Write-Host "  지급: $id → 가방 $s"
    }
}

# 부활의 생령 (원작 150000001) — 사망 창 [예] 확인용. 없으면 5개
if (-not ($owned.Values | Where-Object { $_.id -eq 150000001 })) {
    $s = FreeBagSlot
    Sql "INSERT INTO character_item (char_id, item_id, container, slot, count) VALUES ($char, 150000001, 0, $s, 5);" | Out-Null
    $uid = [long](Sql "SELECT item_uid FROM character_item WHERE char_id=$char AND container=0 AND slot=$s;")
    $owned["$uid"] = @{ uid = $uid; id = 150000001; con = 0; slot = $s }
    Write-Host "  지급: 부활의 생령 5개 → 가방 $s"
}

# 큐브·요혼 연성 확인용 (CUBE 2026-11-26, 14-큐브_요혼.md) — 가방에 없을 때만:
#   부서진 큐브 = 요혼 267 가득(바로 연성 가능) · 견고한 큐브 = 빈 것(942, 충전 확인) · 요혼 1% ×100 · 10% ×20 · 100% ×1(순도 낮추기 확인)
#   원작 요혼은 제노바 상점에서 사는 아이템 — 리메이크엔 상점이 아직 없어 여기서만 지급
$cubeKit = @(@(120000001, 1, 267, '부서진 큐브(가득)'), @(120000002, 1, 0, '견고한 큐브(빈 것)'), @(122000101, 1, 1500, '슈퍼큐브 1(가득)'),
             @(130000001, 100, 0, '순도 1% 요혼'), @(130000100, 20, 0, '순도 10% 요혼'), @(130010000, 1, 0, '순도 100% 요혼'))
foreach ($k in $cubeKit) {
    $id = $k[0]; $n = $k[1]; $soul = $k[2]; $label = $k[3]
    if ($owned.Values | Where-Object { $_.id -eq $id }) { continue }
    $s = FreeBagSlot
    Sql "INSERT INTO character_item (char_id, item_id, container, slot, count, soul) VALUES ($char, $id, 0, $s, $n, $soul);" | Out-Null
    $uid = [long](Sql "SELECT item_uid FROM character_item WHERE char_id=$char AND container=0 AND slot=$s;")
    $owned["$uid"] = @{ uid = $uid; id = $id; con = 0; slot = $s }
    Write-Host "  지급: $label ×$n → 가방 $s"
}

# -Forge: 연성 결과 요괴병기 40종 중 새로 들어간 스킬 동작(건곤검·소닉블레이드·쌍월아·선풍비 정정분·너클 10종)을 모두 쓰는 9종
#   마르스·권왕·화랑MK1·마사무네(眞)·켈베로스·무사시(改)·플루토·기타맨·이프리트 (가방이 차면 멈춤 — 오류로 알림)
if ($Forge) {
    foreach ($id in @(50014, 50008, 50020, 10017, 20003, 20004, 50021, 10013, 50016)) {
        if ($owned.Values | Where-Object { $_.id -eq $id }) { continue }
        $s = FreeBagSlot
        Sql "INSERT INTO character_item (char_id, item_id, container, slot, count) VALUES ($char, $id, 0, $s, 1);" | Out-Null
        $uid = [long](Sql "SELECT item_uid FROM character_item WHERE char_id=$char AND container=0 AND slot=$s;")
        $owned["$uid"] = @{ uid = $uid; id = $id; con = 0; slot = $s }
        Write-Host "  지급(연성 요괴병기): $id → 가방 $s"
    }
}

# -PetMenu: 요괴병기 메뉴 시험 (migration 008 이 적용된 DB — 서버를 새 버전으로 한 번 켜야 함)
if ($PetMenu) {
    $hasCol = Sql "SELECT COUNT(*) FROM information_schema.columns WHERE table_schema='ghostx' AND table_name='character' AND column_name='arm_bank_slots';"
    if ("$hasCol".Trim() -ne '1') { throw "DB 에 요괴병기 창고 칸(arm_bank_slots)이 없음 → 게임 서버(또는 API)를 새 버전으로 한 번 켜서 마이그레이션 008 을 적용한 뒤 다시" }
    # 제노바 앞 (NPC 10, 루나 연구소 124 — 걷는 칸 끝, 제노바와 1.6 m) · 소지금
    Sql "UPDATE ``character`` SET map_id=124, pos_x=-18.27, pos_z=-18.0, gold=GREATEST(gold, 200000) WHERE char_id=$char;" | Out-Null
    Write-Host "  위치: 루나 연구소(124) 제노바 앞 · 소지금 20만원 이상"
    # 요괴병기 창고 (container 3): 타이거샤크(30002)·비룡(50009) — 빈 열린 칸에만
    $slots = [int](Sql "SELECT arm_bank_slots FROM ``character`` WHERE char_id=$char;")
    foreach ($id in @(30002, 50009)) {
        if ($owned.Values | Where-Object { $_.id -eq $id -and $_.con -eq 3 }) { continue }
        $used = @($owned.Values | Where-Object { $_.con -eq 3 } | ForEach-Object { $_.slot })
        $s = -1; for ($k = 0; $k -lt $slots; $k++) { if ($used -notcontains $k) { $s = $k; break } }
        if ($s -lt 0) { Write-Host "  창고 열린 칸이 가득 — $id 는 안 넣음"; continue }
        Sql "INSERT INTO character_item (char_id, item_id, container, slot, count) VALUES ($char, $id, 3, $s, 1);" | Out-Null
        $uid = [long](Sql "SELECT item_uid FROM character_item WHERE char_id=$char AND container=3 AND slot=$s;")
        $owned["$uid"] = @{ uid = $uid; id = $id; con = 3; slot = $s }
        Write-Host "  창고 칸 $s ← $id"
    }
    # 비류 GX-Seed + 생성 재료 (data/arm_create.csv 10002 — 원작 list_arm item·itemcnt)
    $mats = @(@(160000001, 1, '비류 GX-Seed'), @(170021002, 5, '모레의 낡은 철판조각'), @(170031001, 2, '드라크의 날개가죽'), @(170013005, 1, 'X시리즈 요력엔진'), @(130000001, 3, '순도 1% 요혼'))
    foreach ($m in $mats) {
        $id = $m[0]; $n = $m[1]
        $have = $owned.Values | Where-Object { $_.id -eq $id -and $_.con -eq 0 } | Select-Object -First 1
        if ($have) {
            if ($id -eq 130000001) { continue }   # 요혼은 연성 키트에서 이미 100개
            Sql "UPDATE character_item SET count=GREATEST(count, $n) WHERE item_uid=$($have.uid);" | Out-Null
            continue
        }
        $s = FreeBagSlot
        Sql "INSERT INTO character_item (char_id, item_id, container, slot, count) VALUES ($char, $id, 0, $s, $n);" | Out-Null
        $uid = [long](Sql "SELECT item_uid FROM character_item WHERE char_id=$char AND container=0 AND slot=$s;")
        $owned["$uid"] = @{ uid = $uid; id = $id; con = 0; slot = $s }
        Write-Host "  지급: $($m[2]) ×$n → 가방 $s"
    }
    Write-Host "  창고 열린 칸 $slots (처음 2 — 제노바 [요괴병기창고] 로 5까지). 도감 등록 수: $(Sql "SELECT COUNT(*) FROM character_arm_dogam WHERE char_id=$char;")"
}

# 3칸 배치: 원하는 무기를 활성(0)·대기(3·4)로. 들어올 무기를 먼저 임시 칸(-1..-3)으로 빼고,
# 그 자리에 있던 무기는 들어올 무기가 있던 자리(가방 칸 등)로 맞바꿈 — 가방이 가득 차 있어도 됨 (2026-11-27)
$want = @(@(0, $active), @(3, $wait1), @(4, $wait2))
$tmp = -1
foreach ($w in $want) {
    $slot = $w[0]; $id = $w[1]
    $cur = $owned.Values | Where-Object { $_.con -eq 1 -and $_.slot -eq $slot } | Select-Object -First 1
    if ($cur -and $cur.id -eq $id) { continue }
    # 들어올 무기: 이미 데리고 다니는 칸(1) → 가방(0) → 창고(3) 순으로 고름
    $it = $owned.Values | Where-Object { $_.id -eq $id } | Sort-Object { if ($_.con -eq 1) { 0 } elseif ($_.con -eq 0) { 1 } else { 2 } } | Select-Object -First 1
    if (-not $it) { throw "배치할 요괴병기 $id 가 없음 (키트 지급 실패)" }
    $fromCon = $it.con; $fromSlot = $it.slot
    Sql "UPDATE character_item SET container=1, slot=$tmp WHERE item_uid=$($it.uid);" | Out-Null
    if ($cur) {   # 그 자리에 있던 것은 들어온 무기가 있던 자리로
        Sql "UPDATE character_item SET container=$fromCon, slot=$fromSlot WHERE item_uid=$($cur.uid);" | Out-Null
        $cur.con = $fromCon; $cur.slot = $fromSlot
        Write-Host "  내림: $($cur.id) → 칸(container $fromCon, slot $fromSlot)"
    }
    Sql "UPDATE character_item SET slot=$slot WHERE item_uid=$($it.uid);" | Out-Null
    $it.con = 1; $it.slot = $slot; $tmp--
    Write-Host "  배치: $id → 장비 칸 $slot"
}

Write-Host "결과:"
Sql "SELECT c.level, i.item_id, i.container, i.slot FROM character_item i JOIN ``character`` c ON c.char_id=i.char_id WHERE i.char_id=$char AND (i.container IN (1, 3) OR i.item_id>=10000) ORDER BY i.container DESC, i.slot;" | ForEach-Object { Write-Host "  $_" }
