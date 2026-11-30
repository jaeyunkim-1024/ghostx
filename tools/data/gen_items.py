"""원작 아이템 → data/items.csv 생성 (공통-6 아이템 변환기, 2026-11-28 CONV).

근거: 01.Rebuild/03.원작_동작_분석/24-몬스터_아이템_드롭_데이터.md §2
  - 원작 정의 = master item.csv (한국판 list_item.gml + 중국판 list_item.xml 를 합친 확정 표, 출처 둘다·한국판·중국판)
    + master cashitem.csv 에만 있는 것 (한국판 520 계열 6종 · 중국판 100 계열 2종 — 큐브는 아래 이유로 뺌).
    master 의 id 는 이미 리메이크 번호 (한국판 번호 유지, 중국판 충돌 = id_remap.csv 새 번호, 원래 번호는 orig_cn_id).
  - 1차 = 출처 둘다·한국판, 2차 = 중국판 (phase 열). origin = 원작 출처 판 (둘다·한국판 → KR, 중국판 → CN, 리메이크 전용 → RM).
  - 원작 종류(kind 열) = 도감 data.js item_kinds 번호 (1 모자·헤어 · 2 상의 · 3 하의 · 4 장갑 · 5 신발 · 6 반지 · 7 목걸이 · 9 장신구 ·
    10 소비 · 11 강화 · 12 큐브 · 13 요혼 · 15 부활 · 16 요괴병기 씨앗 · 17 재료 · 18 보석(옥) · 19 소마(진) · 20 소마(인) · 21 특수 ·
    22 천연석 · 23 봉인의 궤적 · 24 캐시 사용 · 25 촉매 · 26 계약 · 52 서비스 · 53 패키지). 한국판 도감에 없는 중국판 전용 분류는
    아이템 번호 앞 세 자리 (예 270 촉매 · 310 경험치 알 · 380 선물상자).
  - 리메이크 type: costume(원작 의상 1~5) · gear(반지·목걸이·장신구·소마 6·7·9·19·20) · consumable(HP·GP 회복 음식, attr "0 재사용초 회복량") ·
    material(재료 17 · 천연석 22) · seed(16) · etc(그 밖 — 리메이크에 아직 그 기능이 없는 원작 아이템, kind 로 구분).
    costume·gear 는 리메이크 장비 칸(weapon/armor/accessory)에 안 들어감 — 원작 장비 체계가 생길 때 kind·attr 로 씀.
  - 값: stack = 원작 max (빈 칸 = 1), price = 원작 price (NPC 판매가), level = lvlimit 또는 장비 attr 첫 값, gender = 의상 attr 둘째 값,
    set = 원작 세트 번호, png = 원작 아이콘 "열 행" 첫 칸 (icon_item 시트, 46px · 11행마다 다음 시트 — cubes.csv 와 같은 규칙),
    attr = 원작 attr 원문 (종류별 뜻은 24 문서 §2-3).
  - 유지 목록 (KEEP): 지금 테스트·DB·다른 표가 쓰는 행은 id·값을 그대로 둠 (요괴병기 · 큐브 · 요혼 · 부활의 생령 …).
    유지 행의 새 열(origin·orig_id·kind·png …)만 원작 표에서 채움.
  - 뺀 것: arm_items.csv 에 이미 있는 생성 재료·GX-Seed (tools/data/gen_arm_menu.py 소관, 같은 번호를 두 표에 두지 않음),
    유지 목록 밖 큐브 (cubes.csv 연성 정의·후보 요괴병기가 있어야 함 — 큐브 작업 소관), 요괴병기 (list_arm — weapon_levels·weapon_skills 소관).
쓰는 법: python -I tools/data/gen_items.py   (원작 표에 없는 값은 지어내지 않음 — 칸을 0/빈 칸으로 두고 attr 원문을 남김)
그 다음: python -I tools/data/gen_drops.py (드롭표가 items.csv 를 참조) → dotnet run --project server/src/GhostX.DataTool -- validate
손으로 고치지 말 것 — 이 스크립트를 고친 뒤 다시 생성.
"""
import csv, json, os, re, sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))       # 03.Dev/ghostx
WS = os.path.dirname(os.path.dirname(ROOT))
DATA = os.path.join(ROOT, "data")
MASTER = os.path.join(WS, "02.Content", "02.중국판_컨텐츠", "master")
# 원작 도감 (BP상점 품목 = items[].src t "bp" — gen_npcs.py 가 npc_shops.csv BP 줄을 만드는 같은 출처)
DOGAM = os.path.join(WS, "02.Content", "99.Etc", "01.GhostX_Encyclopedia", "data.js")
SOMA_STACK = 99   # 피드백 14 — 소마의 진 · 인 겹침 개수
# 2026-11-30 사용자: 겹치는 일반 아이템도 최대 99개 — 원작 묶음(음식 20 · 10 등)이 99 보다 작으면 99 로 올림. 이미 더 큰 것(재료 250 · 100)은 그대로
#   (운영 DB 에 99 넘게 쌓인 칸이 있어 줄이지 않음). 안 겹치는 것(1)은 그대로
STACK_MIN = 99


def stack_up(n):
    n = int(n)
    return STACK_MIN if 1 < n < STACK_MIN else n

COLS = ["id", "name", "type", "family", "stack", "hp", "mp", "atk", "def", "crit", "cooldown",
        "kind", "price", "level", "gender", "set", "origin", "orig_id", "phase", "png", "attr",
        "grade", "opts"]   # grade·opts = 원작 고유(named) 장비 고정 옵션 fixattr (2026-11-28 EQUIP, 28-장비_능력치_평판_도감.md §3)

# ---------------------------------------------------------------- 원작 고유 장비 고정 옵션 (EQUIP 2026-11-28)
# 원작 list_item `named="1" fixattr="등급 종류 값 종류 값 …"` — 한국판 list_item.gml(0xE2 XOR, cp949) · 중국판 list_item.xml(utf-8).
# 장비 분류(반지 6 · 목걸이 7 · 장신구 9 · 소마 19·20 · 의상 1~5)만 — 보석 18 의 fixattr(usefix=1)는 다른 뜻이라 안 씀.
RAW_KR = os.path.join(WS, "02.Content", "00.Blender", "00.원본모델", "raw", "interface", "list_item.gml")
RAW_CN = os.path.join(WS, "02.Content", "00.Blender", "02.중국판원본모델", "raw", "interface", "list_item.xml")
FIX_KINDS = {1, 2, 3, 4, 5, 6, 7, 9, 19, 20}


def read_fixattr(path, xor):
    """원작 번호 → (등급, "종류:값;…"). named 이고 fixattr 가 있는 줄만"""
    b = open(path, "rb").read()
    t = bytes(x ^ 0xE2 for x in b).decode("cp949", "replace") if xor else b.decode("utf-8", "replace")
    out = {}
    for tag in re.findall(r"<item [^>]*>", t):
        mid = re.search(r'\bid="(\d+)"', tag)
        fx = re.search(r'\bfixattr="([^"]*)"', tag)
        if not mid or not fx or 'named="1"' not in tag:
            continue
        nums = [int(x) for x in fx.group(1).split() if x.lstrip("-").isdigit()]
        if len(nums) < 3 or (len(nums) - 1) % 2:
            continue
        pairs = [(nums[i], nums[i + 1]) for i in range(1, len(nums), 2) if nums[i] != 0]
        out[mid.group(1)] = (nums[0], ";".join(f"{k}:{v}" for k, v in pairs))
    return out

# 리메이크 전용 아이템 → 겉모습(아이콘·바닥 모델)을 빌리는 원작 아이템 (클라 DropBoxFx.ToOriginalId 와 같게 유지)
# QA-43 (2026-11-30 결정, 원작 우선): 리메이크 물약 2001 체력 물약(소) · 2002 마력 물약(소) 폐기 → 원작 삼각김밥 100010001 · 소다수 100020001 로 합침
#   (원작 묶음 20 · 회복량 · 재사용 그대로 — 원작 표 행을 그대로 씀. 시작 지급 player.csv · 드롭 gen_drops.py · 기존 캐릭터 = 마이그레이션 026)
RM_LOOK = {
           # 2026-11-29: 아이콘 없던 리메이크 전용 시험 아이템도 같은 종류 원작 아이템 겉모습 (원작 종류 2 상의 · 6 반지 · 170 재료, 가장 낮은 레벨)
           "2201": "20013004", "2202": "20013009",   # 방어구 T1 = 귀 T셔츠 · T2 = Y 셔츠
           "2301": "60110146",                       # 장신구 T2 = 잡동사니 반지
           "2901": "170011087"}                      # 재료 A = 바쿠이의 티타늄바퀴

# ---------------------------------------------------------------- 유지 목록 (2026-11-28 직전 items.csv 그대로 — 테스트·DB·다른 표가 씀)
# 열: id,name,type,family,stack,hp,mp,atk,def,crit,cooldown. '#' 줄은 주석으로 그대로 옮김
KEEP = """
# 2001·2002 리메이크 물약은 2026-11-30 폐기 (QA-43, 원작 우선) — HP·GP 회복 = 원작 삼각김밥 100010001 · 소다수 100020001 (아래 원작 음식 행, 묶음 20)
# 요괴병기 atk·def = 원작 list_arm.xml attack="a b"·defence 그대로 (2026-11-26, arm_assets.csv 출처 판·원작 ID 경유). 원작 attack 은 두 값(범위)인데 열이 하나라
#   가운데 값(반올림)을 씀 — 범위 안 흔들림은 리메이크 공식의 ±10% 편차가 맡음. 검사: python -I tools/data/check_arm_assets.py (공격·방어 대조 포함)
#   원작 힘/기/체/속/인·요괴병기 레벨은 리메이크에 아직 해당 능력치가 없어 안 넣음 (01.Rebuild/03.원작_동작_분석/17-연성_요괴병기_스킬.md)
10001,로렐라이,weapon,1,1,0,0,79,0,0,0
10002,비류,weapon,1,1,0,0,83,0,0,0
20001,무사시,weapon,2,1,0,0,89,0,0,0
20002,레드윙,weapon,2,1,0,0,93,0,0,0
30001,모비딕,weapon,3,1,0,0,93,0,0,0
30002,타이거샤크,weapon,3,1,0,0,95,0,0,0
# 개발·테스트 키트 (2026-11-26): 아직 안 들어간 원작 스킬 동작을 가진 요괴병기. 이름 = 한국판 list_arm.xml code
10010,마사무네,weapon,1,1,0,0,95,0,0,0
10011,블루나이트,weapon,1,1,0,0,91,0,0,0
20017,해태,weapon,2,1,0,0,102,0,0,0
20018,흑선풍,weapon,2,1,0,0,103,0,0,0
30021,레비아탄,weapon,3,1,0,0,104,0,0,0
30025,두억시니,weapon,3,1,0,0,110,0,0,0
40001,메카울프,weapon,4,1,0,0,50,0,0,0
40002,레오파드,weapon,4,1,0,0,50,0,0,0
50001,용아,weapon,5,1,0,0,86,1,0,0
50002,썬더볼트,weapon,5,1,0,0,91,0,0,0
# 설계 06 §6-5 MVP 장비·재료 (리메이크 전용, 악마의 발톱 드롭표 1001~1004 가 씀)
2201,방어구 T1,armor,0,1,20,0,0,3,0,0
2202,방어구 T2,armor,0,1,50,0,0,7,0,0
2301,장신구 T2,accessory,0,1,0,0,0,0,0.03,0
2901,재료 A,material,0,99,0,0,0,0,0,0
# 부활 아이템 (원작 한국판 list_cashitem 150000001 "부활의 생령", 번호·이름 그대로). 쓰러졌을 때 사망 창 [예] 로 씀. 묶음 99 는 임시 (원작 max 100)
150000001,부활의 생령,revive,0,99,0,0,0,0,0,0
# 큐브 (원작 한국판 list_cube.xml — 번호·이름 그대로, 묶음 1 = 원작 max). 연성 창에서 요혼을 채워 요괴병기로 바꿈 → cubes.csv. 근거 01.Rebuild/03.원작_동작_분석/14-큐브_요혼.md
120000001,부서진 큐브,cube,0,1,0,0,0,0,0,0
120000002,견고한 큐브,cube,0,1,0,0,0,0,0,0
120000003,큐브 : 프로토타입,cube,0,1,0,0,0,0,0,0
120000004,큐브 : 모델 1,cube,0,1,0,0,0,0,0,0
120000005,큐브 : 모델 2,cube,0,1,0,0,0,0,0,0
# 이벤트 큐브 (원작 한국판 삼립·육개장 판촉판 — 내용·채울 양은 기본 큐브와 같음, seal=1) · 슈퍼큐브 1~7 (원작 캐시 → BP 상점 결정, cubes.csv bp_price)
121000101,삼립 부서진 큐브,cube,0,1,0,0,0,0,0,0
121000102,삼립 견고한 큐브,cube,0,1,0,0,0,0,0,0
121000103,삼립 큐브 : 프로토타입,cube,0,1,0,0,0,0,0,0
121000104,육개장 부서진 큐브,cube,0,1,0,0,0,0,0,0
121000105,육개장 견고한 큐브,cube,0,1,0,0,0,0,0,0
121000106,육개장 큐브 : 프로토타입,cube,0,1,0,0,0,0,0,0
122000101,슈퍼큐브 1,cube,0,1,0,0,0,0,0,0
122000102,슈퍼큐브 2,cube,0,1,0,0,0,0,0,0
122000103,슈퍼큐브 3,cube,0,1,0,0,0,0,0,0
122000104,슈퍼큐브 4,cube,0,1,0,0,0,0,0,0
122000105,슈퍼큐브 5,cube,0,1,0,0,0,0,0,0
122000106,슈퍼큐브 6,cube,0,1,0,0,0,0,0,0
122000107,슈퍼큐브 7,cube,0,1,0,0,0,0,0,0
# 요혼 (원작 item 130000001·130000100·130010000, 이름·묶음 100 그대로). 1개가 큐브에 넣는 양 → souls.csv
130000001,순도 1% 요혼,soul,0,100,0,0,0,0,0,0
130000100,순도 10% 요혼,soul,0,100,0,0,0,0,0,0
130010000,순도 100% 요혼,soul,0,100,0,0,0,0,0,0
# 큐브 연성 결과 요괴병기 (2026-11-26 CUBE): 기본 큐브 5종의 후보 중 아직 없던 20종. 이름 = 한국판 list_arm.xml code 의 이름 부분.
#   스킬 슬롯·스킬 행·동작 = weapon_skills.csv·skills.csv (tools/data/gen_weapon_skills.py, 2026-11-26 ARM40)
10003,블루문,weapon,1,1,0,0,87,0,0,0
10004,뢰절(雷切),weapon,1,1,0,0,88,1,0,0
10005,옥토퍼스,weapon,1,1,0,0,81,0,0,0
10006,소드피쉬,weapon,1,1,0,0,90,0,0,0
10009,섬뢰(閃雷),weapon,1,1,0,0,85,0,0,0
10017,마사무네(眞),weapon,1,1,0,0,99,0,0,0
20003,켈베로스,weapon,2,1,0,0,96,0,0,0
20004,무사시(改),weapon,2,1,0,0,91,0,0,0
20006,트윈브레이커,weapon,2,1,0,0,94,0,0,0
20008,듀얼세이버,weapon,2,1,0,0,98,0,0,0
30005,캐논드라이버,weapon,3,1,0,0,94,0,0,0
30006,잭나이프,weapon,3,1,0,0,99,0,0,0
30007,베오울프,weapon,3,1,0,0,97,0,0,0
30011,티르빙,weapon,3,1,0,0,97,0,0,0
50006,풀꽃이,weapon,5,1,0,0,88,0,0,0
50007,제트윙,weapon,5,1,0,0,94,0,0,0
50008,권왕(拳王),weapon,5,1,0,0,91,2,0,0
50009,비룡(飛龍),weapon,5,1,0,0,88,1,0,0
50013,염마왕,weapon,5,1,0,0,98,0,0,0
50021,플루토,weapon,5,1,0,0,99,0,0,0
# 슈퍼큐브 1~7 후보 중 아직 없던 20종 (같은 규칙: 이름 = 한국판 list_arm code 이름 부분, 스킬·공격·방어도 같은 규칙)
10007,블라디미르,weapon,1,1,0,0,91,2,0,0
10013,기타맨,weapon,1,1,0,0,84,0,0,0
10015,백기사,weapon,1,1,0,0,92,1,0,0
10022,라이트세이버,weapon,1,1,0,0,93,0,0,0
20005,스콜피온,weapon,2,1,0,0,98,0,0,0
20007,하늬바람,weapon,2,1,0,0,91,0,0,0
20014,헌터킬러,weapon,2,1,0,0,97,0,0,0
20015,포이즌,weapon,2,1,0,0,96,0,0,0
30009,익스큐서너,weapon,3,1,0,0,104,0,0,0
30014,본드래건,weapon,3,1,0,0,98,1,0,0
30015,자하크,weapon,3,1,0,0,99,0,0,0
30016,건블레이드캅,weapon,3,1,0,0,95,0,0,0
30018,토르,weapon,3,1,0,0,107,0,0,0
30022,체인블레이더,weapon,3,1,0,0,105,0,0,0
50011,기가클로,weapon,5,1,0,0,96,0,0,0
50012,블루크리스탈,weapon,5,1,0,0,96,0,0,0
50014,마르스,weapon,5,1,0,0,94,2,0,0
50016,이프리트,weapon,5,1,0,0,93,0,0,0
50020,화랑MK1,weapon,5,1,0,0,97,2,0,0
50024,들꽃이,weapon,5,1,0,0,94,0,0,0
# 진화 결과 요괴병기 중 아직 없던 9종 (2026-11-26 PETEXP — 원작 진화 표: 도감 evolve_to, 16-요괴병기_경험치_레벨.md).
#   같은 규칙: 이름 = 원작 list_arm code 이름 부분, 공격 = attack 가운데 값, 방어 = defence (arm_assets.csv 출처 판·원작 ID 경유)
10016,분뢰(分雷),weapon,1,1,0,0,87,0,0,0
10018,마사무네(改),weapon,1,1,0,0,97,0,0,0
10021,락스타,weapon,1,1,0,0,90,0,0,0
20013,산들바람,weapon,2,1,0,0,92,0,0,0
30017,블랙샤크,weapon,3,1,0,0,96,0,0,0
30026,캐논드라이버II,weapon,3,1,0,0,99,0,0,0
40003,더스트,weapon,4,1,0,0,56,2,0,0
50005,블레이드,weapon,5,1,0,0,93,0,0,0
50015,철권(鐵拳),weapon,5,1,0,0,89,1,0,0
# 중국판 출신 (2026-11-27, 사용자: 테스트 키트 대기2). 같은 규칙 — 공격·방어 = 중국판 list_arm 30069 attack "110 116" 가운데 · defence 0 (arm_assets.csv 경유).
#   획득 = 원작 진화 (현소의 칼날 30068 → Lv59, 04-요괴병기_획득루트_결정 · 도감) — 경로(현소의 칼날)는 아직 없음. 스킬 슬롯은 도감 자료 (gen_weapon_skills.py 참고)
30069,파천의 칼날,weapon,3,1,0,0,113,0,0,0
# 한국판 요괴병기 나머지 37종 (2026-11-29 C7, 1차 2단계). 원작 경로(BP상점 시드 · 드랍 · 퀘스트 · 진화 · 합성 · 큐브)가 있는 종류라 04 결정 97종 표엔 없음.
#   같은 규칙: 이름 = 한국판 list_arm code 이름 부분, 공격 = attack 가운데 값, 방어 = defence (arm_assets.csv 출처 KR · 원작 ID 경유). 스킬 = gen_weapon_skills.py
10008,청월,weapon,1,1,0,0,90,0,0,0
10012,적월,weapon,1,1,0,0,89,0,0,0
10014,거북이,weapon,1,1,0,0,88,3,0,0
10019,악어거북,weapon,1,1,0,0,92,3,0,0
10020,칠지도,weapon,1,1,0,0,94,0,0,0
10023,데빌블레이드,weapon,1,1,0,0,91,0,0,0
10024,암야(暗夜),weapon,1,1,0,0,100,2,0,0
10025,서큐버스,weapon,1,1,0,0,102,0,0,0
10026,바이퍼,weapon,1,1,0,0,101,2,0,0
20009,언월,weapon,2,1,0,0,100,0,0,0
20010,적각궁,weapon,2,1,0,0,98,0,0,0
20011,블루윙,weapon,2,1,0,0,99,0,0,0
20012,아그니,weapon,2,1,0,0,99,0,0,0
20016,블랙나이트,weapon,2,1,0,0,101,0,0,0
20019,섀도폭스,weapon,2,1,0,0,103,0,0,0
20020,쿠니시게,weapon,2,1,0,0,103,0,0,0
30003,프로토,weapon,3,1,0,0,94,0,0,0
30004,매그넘,weapon,3,1,0,0,89,0,0,0
30008,베히모스,weapon,3,1,0,0,101,0,0,0
30010,개틀링,weapon,3,1,0,0,92,0,0,0
30012,스톰블링거,weapon,3,1,0,0,99,1,0,0
30013,파군성(破軍星),weapon,3,1,0,0,101,1,0,0
30019,바하무트,weapon,3,1,0,0,101,0,0,0
30020,치우,weapon,3,1,0,0,106,0,0,0
30023,그레네이더,weapon,3,1,0,0,101,0,0,0
30024,하이랜더,weapon,3,1,0,0,107,0,0,0
40004,화이트타이거,weapon,4,1,0,0,50,2,0,0
50003,워터캐논,weapon,5,1,0,0,94,0,0,0
50004,불카누스,weapon,5,1,0,0,89,0,0,0
50010,금강(金剛),weapon,5,1,0,0,94,2,0,0
50017,빅보스,weapon,5,1,0,0,100,0,0,0
50018,금강야차,weapon,5,1,0,0,97,2,0,0
50019,펜릴,weapon,5,1,0,0,95,0,0,0
50022,빅보스(改),weapon,5,1,0,0,105,0,0,0
50023,화랑Mk2,weapon,5,1,0,0,102,3,0,0
50025,적룡왕(赤龍王),weapon,5,1,0,0,101,0,0,0
50026,트리플너클,weapon,5,1,0,0,102,0,0,0
"""

# 원작 종류 → 리메이크 type (유지 목록 밖 행)
GEAR_KINDS = {6, 7, 9, 19, 20}
COSTUME_KINDS = {1, 2, 3, 4, 5}


def read_csv(path):
    with open(path, encoding="utf-8-sig") as f:
        return list(csv.DictReader(l for l in f if not l.startswith("#")))


def origin_of(source):
    return {"둘다": "KR", "한국판": "KR", "중국판": "CN", "리메이크": "RM"}[source]


def kind_of(iid):
    """원작 종류 번호 (도감 item_kinds). 한국판 도감에 없는 중국판 전용 분류 = 번호 앞 세 자리"""
    s = str(iid)
    if len(s) == 8:
        k = int(s[0])
        return {1: 1, 2: 2, 3: 3, 4: 4, 5: 5, 6: 6, 7: 7, 9: 9}.get(k, int(s[:2]))
    p = int(s[:3])
    table = {100: 10, 101: 10, 110: 11, 120: 12, 121: 12, 122: 12, 130: 13, 150: 15, 160: 16, 170: 17, 180: 18,
             190: 19, 200: 20, 210: 21, 220: 22, 221: 22, 230: 23, 240: 24, 250: 25, 260: 26, 261: 26, 520: 52, 530: 53}
    return table.get(p, p)


def first_png(png):
    nums = (png or "").split()
    return f"{nums[0]} {nums[1]}" if len(nums) >= 2 else ""


def ints(attr):
    out = []
    for x in (attr or "").split():
        try:
            out.append(int(x))
        except ValueError:
            return []
    return out


def classify(iid, kind, attr):
    """(type, hp, mp, cooldown) — 원작 attr 뜻이 확인된 것만 효과로 옮김 (24 문서 §2-3)"""
    a = ints(attr)
    if kind in COSTUME_KINDS:
        return "costume", 0, 0, 0
    if kind in GEAR_KINDS:
        return "gear", 0, 0, 0
    if kind == 10:
        sub = str(iid)[:5]
        # 10001 = HP 음식 "0 재사용초 HP", 10002 = GP 음료 "0 재사용초 GP" (원작 삼각김밥·소다수 — 19 문서 §5 와 같은 해석)
        if sub == "10001" and len(a) == 3 and a[2] > 0:
            return "consumable", a[2], 0, a[1]
        if sub == "10002" and len(a) == 3 and a[2] > 0:
            return "consumable", 0, a[2], a[1]
        return "etc", 0, 0, 0     # 10003·10103 동시 회복 "0 재사용 a b" — 값 단위(절대·비율) 미확인 → 결정 필요 (24 문서 §2-3)
    if kind == 16:
        return "seed", 0, 0, 0
    if kind in (17, 22):
        return "material", 0, 0, 0
    return "etc", 0, 0, 0


def level_of(kind, attr, lvlimit):
    if (lvlimit or "").strip().isdigit():
        return int(lvlimit)
    a = ints(attr)
    if (kind in COSTUME_KINDS or kind in GEAR_KINDS) and a:
        return a[0]
    return 0


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    errors = []
    master = {r["id"]: r for r in read_csv(os.path.join(MASTER, "item.csv"))}
    cash = {r["id"]: r for r in read_csv(os.path.join(MASTER, "cashitem.csv"))}
    cubes_master = {r["id"] for r in read_csv(os.path.join(MASTER, "cube.csv"))}
    arm_items = {r["id"] for r in read_csv(os.path.join(DATA, "arm_items.csv"))}
    assets = {r["remake_id"]: r for r in read_csv(os.path.join(DATA, "arm_assets.csv"))}
    cubes = {r["id"]: r for r in read_csv(os.path.join(DATA, "cubes.csv"))}
    souls = {r["item_id"]: r for r in read_csv(os.path.join(DATA, "souls.csv"))}
    fix_kr = read_fixattr(RAW_KR, True)
    fix_cn = read_fixattr(RAW_CN, False)

    # ------------------------------------------------ 유지 목록 행 + 새 열
    out_lines, keep_ids = [], set()
    for line in KEEP.strip("\n").split("\n"):
        if line.startswith("#"):
            out_lines.append(line)
            continue
        cells = line.split(",")
        row = dict(zip(COLS[:11], cells))
        iid = row["id"]
        keep_ids.add(iid)
        m = master.get(iid) or cash.get(iid)
        if row["type"] == "weapon":
            a = assets.get(iid)
            if not a:
                errors.append(f"유지 무기 {iid}: arm_assets.csv 에 없음")
                continue
            row.update(kind=0, price=0, level=0, gender=0, set=0, origin=a["origin"], orig_id=a["orig_id"],
                       phase=1 if a["origin"] == "KR" else 2, png="", attr="")
        elif iid in cubes:
            c = cubes[iid]
            row.update(kind=12, price=0, level=0, gender=0, set=0, origin=c["origin"], orig_id=c["orig_id"],
                       phase=1 if c["origin"] == "KR" else 2, png="", attr="")      # 아이콘 = cubes.csv png
        elif m:
            o = origin_of(m["source"])
            row.update(kind=kind_of(int(iid)), price=int(m.get("price") or 0), level=0, gender=0, set=0, origin=o,
                       orig_id=m.get("orig_cn_id") or iid, phase=2 if o == "CN" else 1,
                       png="" if iid in souls else first_png(m.get("png")), attr=(m.get("attr") or "").strip())
        else:   # 리메이크 전용 (설계 06 MVP 물약·장비·재료)
            # 물약은 원작 같은 역할 아이템의 아이콘 칸을 씀 — 바닥 모델(DropBoxFx.ToOriginalId)과 같은 대응표 (리메이크 id → 원작 id)
            look = master.get(RM_LOOK.get(iid, ""))
            row.update(kind=0, price=0, level=0, gender=0, set=0, origin="RM", orig_id=0, phase=1,
                       png=first_png(look.get("png")) if look else "", attr="")
            if iid in RM_LOOK and not row["png"]:
                errors.append(f"리메이크 물약 {iid}: 원작 {RM_LOOK[iid]} 의 png 가 master item.csv 에 없음")
        row["stack"] = stack_up(row["stack"])   # 겹치는 아이템 최소 99 (2026-11-30)
        row.setdefault("grade", 0)   # 유지 목록 = 요괴병기·물약·큐브 … — 고정 옵션 없음
        row.setdefault("opts", "")
        out_lines.append(",".join(str(row[c]) for c in COLS))

    # ------------------------------------------------ 원작 아이템 전부 (유지·arm_items·큐브 제외)
    src = dict(master)
    for iid, r in cash.items():
        if iid not in src and iid not in cubes_master and not iid.startswith(("120", "121", "122")):
            src[iid] = {"id": iid, "ko_name": r["ko_name"], "source": r["source"], "price": "", "attr": "", "max": "",
                        "set": "", "lvlimit": "", "png": r["png"], "orig_cn_id": r.get("orig_cn_id", "")}
    gen = {}
    skipped = {"유지": 0, "arm_items": 0, "큐브": 0}
    for iid, m in src.items():
        if iid in keep_ids:
            skipped["유지"] += 1; continue
        if iid in arm_items:
            skipped["arm_items"] += 1; continue
        kind = kind_of(int(iid))
        if kind == 12:
            skipped["큐브"] += 1; continue
        o = origin_of(m["source"])
        attr = (m.get("attr") or "").strip()
        typ, hp, mp, cd = classify(int(iid), kind, attr)
        png = first_png(m.get("png"))
        if o in ("KR", "CN") and not png:
            errors.append(f"아이템 {iid} {m['ko_name']}: 아이콘 칸 없음")
        name = m["ko_name"].strip()
        if not name:
            errors.append(f"아이템 {iid}: 이름 없음"); continue
        if "," in name or '"' in name:
            name = '"' + name.replace('"', '""') + '"'
        a = ints(attr)
        gen[int(iid)] = {
            "id": iid, "name": name, "type": typ, "family": 0, "stack": int(m.get("max") or 1) or 1,
            "hp": hp, "mp": mp, "atk": 0, "def": 0, "crit": 0, "cooldown": cd,
            "kind": kind, "price": int(m.get("price") or 0), "level": level_of(kind, attr, m.get("lvlimit")),
            "gender": a[1] if kind in COSTUME_KINDS and len(a) >= 2 else 0,
            "set": int(m.get("set") or 0) if (m.get("set") or "").strip().isdigit() else 0,
            "origin": o, "orig_id": (m.get("orig_cn_id") or "").strip() or iid if o != "RM" else 0,
            "phase": 2 if o == "CN" else 1, "png": png, "attr": attr,
            "grade": 0, "opts": "",
        }
        if kind in FIX_KINDS:
            # 한국판(둘다·한국판) = 한국판 번호 그대로, 중국판 = 원래 중국판 번호(orig_cn_id) 로 중국판 표에서
            fx = fix_cn.get((m.get("orig_cn_id") or "").strip() or iid) if o == "CN" else fix_kr.get(iid)
            if fx:
                gen[int(iid)]["grade"], gen[int(iid)]["opts"] = fx

    # 피드백 14 (2026-11-30 사용자 결정): 소마의 진 · 인(분류 19 · 20)은 같은 칸에 개수로 겹침 — 원작 list_item 소마 행에 max 가 없어 1 이었음(QA 56 은 유지로 결정했었음).
    # 강화 · 옵션이 붙은 칸은 서버가 겹치지 않음(GameWorld.Items NoMerge). 개수 상한 99 (리메이크)
    for iid, row in gen.items():
        if row["kind"] in (19, 20) and row["stack"] <= 1:
            row["stack"] = SOMA_STACK
        row["stack"] = stack_up(row["stack"])   # 겹치는 일반 아이템 최소 99 (2026-11-30 사용자)

    # 피드백 7 (2026-11-30 사용자 결정): BP상점 품목은 착용 레벨 제한 없음 — 그 아이템 자체 level = 0 (원 상점 · 드롭으로 얻어도 같음).
    # 대상 = 도감 src t "bp"(mod 없는 줄) 인 아이템 중 원작 레벨이 있는 것 (의상 30 · 장비 10 = 40, 2026-11-30). attr 원문(첫 값 = 원작 레벨)은 그대로 둠
    js = open(DOGAM, encoding="utf-8").read()
    dogam = json.loads(js[js.index("{"):js.rindex("}") + 1])
    bp_items = {int(it["id"]) for it in dogam["items"] for src in it.get("src", []) if src.get("t") == "bp" and not src.get("mod")}
    bp_free = 0
    for iid in sorted(bp_items):
        if iid in gen and gen[iid]["level"]:
            gen[iid]["level"] = 0
            bp_free += 1
    print(f"BP상점 품목 착용 레벨 제한 없앰: {bp_free}개 (피드백 7)")

    if errors:
        print("오류 — 생성 안 함:\n  " + "\n  ".join(errors))
        sys.exit(1)

    SECTION = {
        "consumable": "소비 — HP·GP 회복 음식 (원작 attr \"0 재사용초 회복량\", 10001 = HP · 10002 = GP)",
        "costume": "의상 — 원작 모자·헤어·상의·하의·장갑·신발 (kind 1~5, gender 1 남 · 2 여, level = 착용 레벨). 리메이크 장비 칸에는 아직 안 들어감",
        "gear": "원작 장비 — 반지 6 · 목걸이 7 · 장신구 9 · 소마(진) 19 · 소마(인) 20 (level = 착용 레벨, 능력치 = attr 원문 — 24 문서 §2-3). 리메이크 장비 칸에는 아직 안 들어감",
        "material": "재료 17 · 천연석 22 (원작 교환·생성 재료)",
        "seed": "GX-Seed (arm_items.csv 에 없는 것 — 리메이크에 그 요괴병기가 아직 없음)",
        "etc": "그 밖 원작 아이템 — 강화·보석(옥)·특수·봉인의 궤적·캐시 사용·촉매·계약·패키지·동시 회복 음식 등. 리메이크에 그 기능이 아직 없음 (kind 로 구분)",
    }
    n_by = {}
    with open(os.path.join(DATA, "items.csv"), "w", encoding="utf-8", newline="\n") as f:
        f.write("# 아이템 (설계 06 §6-5). tools/data/gen_items.py 로 생성 — 손으로 고치지 말 것 (근거 01.Rebuild/03.원작_동작_분석/24-몬스터_아이템_드롭_데이터.md)\n")
        f.write("# type: consumable / weapon / armor / accessory / material / revive(부활) / cube(cubes.csv) / soul(souls.csv) / seed(GX-Seed) /\n")
        f.write("#   costume(원작 의상) / gear(원작 반지·목걸이·장신구·소마) / etc(리메이크에 기능이 아직 없는 원작 아이템)\n")
        f.write("# 효과 열은 해당 없으면 0. crit 은 비율(0.03 = 3%). cooldown 은 소비 아이템 재사용 대기(초)\n")
        f.write("# family = 무기 계열(families.csv, 무기만. 그 외 0). 무기 = 원작 요괴병기 (번호·이름 그대로, 첫 자리 = 계열).\n")
        f.write("# kind = 원작 종류 (도감 item_kinds 1~53, 중국판 전용 분류는 번호 앞 세 자리) · price = 원작 판매가 · level = 원작 착용·사용 레벨(BP상점 품목은 0 — 피드백 7, 2026-11-30 사용자 결정) · gender = 의상 성별(1 남 · 2 여)\n")
        f.write("# set = 원작 세트 번호 (master set.csv) · origin·orig_id = 원작 출처 판·번호 (KR/CN, 리메이크 전용 RM · 리메이크 id → 출처 → 원작 id) ·\n")
        f.write("#   phase = 1 (1차: 공통·한국판·리메이크 전용) / 2 (2차: 중국판 전용) · png = 원작 아이콘 \"열 행\" (icon_item 시트, 46px, 행 11마다 다음 시트, 출처 판 시트)\n")
        f.write("# attr = 원작 attr 원문 (종류별 뜻 24 문서 §2-3). 원작 의상·장비 능력치는 리메이크 장비 체계가 생길 때 이 원문으로 옮김 (지금 hp~crit 은 0)\n")
        f.write("# grade·opts = 원작 고유(named) 장비의 고정 옵션 fixattr (등급 1~5 · \"종류:값;…\", 종류 1~14 = 28 문서 §2). 없으면 0·빈 칸 (옵션은 character_item_option)\n")
        f.write("# ---- 유지 목록 (테스트·DB·다른 표가 쓰는 행 — id·값 그대로, 새 열만 원작 표에서 채움)\n")
        f.write(",".join(COLS) + "\n")
        for l in out_lines:
            f.write(l + "\n")
        for typ in ["consumable", "costume", "gear", "material", "seed", "etc"]:
            rows = [gen[k] for k in sorted(gen) if gen[k]["type"] == typ]
            if not rows:
                continue
            n_by[typ] = (len(rows), sum(1 for r in rows if r["phase"] == 1), sum(1 for r in rows if r["phase"] == 2))
            f.write(f"# ---- {SECTION[typ]} — {len(rows)}종\n")
            for r in rows:
                f.write(",".join(str(r[c]) for c in COLS) + "\n")
    total = len(keep_ids) + len(gen)
    p1 = sum(1 for r in gen.values() if r["phase"] == 1)
    print(f"items.csv: {total}행 (유지 {len(keep_ids)} + 원작 생성 {len(gen)} = 1차 {p1} · 2차 {len(gen) - p1})")
    for k, v in n_by.items():
        print(f"  {k}: {v[0]} (1차 {v[1]} · 2차 {v[2]})")
    print(f"  뺀 원작 행: 유지와 같은 번호 {skipped['유지']} · arm_items.csv {skipped['arm_items']} · 유지 밖 큐브 {skipped['큐브']}")


if __name__ == "__main__":
    main()
