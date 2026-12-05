"""개발 진행표 HTML 생성 (기본·공통 / 1차 / 2차).

    python -I tools/docs/gen_dev_progress.py

입력
  - 원작 콘텐츠 master 표: <작업폴더>/02.Content/02.중국판_컨텐츠/master/*.csv (출처 둘다·한국판 = 1차, 중국판 = 2차)
  - 원작 자료: 02.Content/00.Blender/00.원본모델/raw (한국판), 02.중국판원본모델/raw (중국판)
      interface/list_npc.xml (NPC 기능), list_mapnpclist.xml (NPC 배치 — 중국판 파일만 있음, 같은 번호),
      Quest/*.xml (퀘스트 목표 이름), Quest/trigger_cfg.xml (퀘스트 → 이벤트 장면)
  - 리메이크 현재 상태: data/maps.csv · npcs.csv · monsters.csv(주석의 원작 번호) · items.csv · arm_assets.csv
  - 손으로 적는 상태: 아래 COMMON (시스템·UI·도구), MANUAL (맵·NPC·미션 개별 상태 덮어쓰기)
출력: <작업폴더>/01.Rebuild/00.설계/07-1차_개발완료_남은작업.html

원작 클라엔 몬스터 배치표가 없다(서버 자료). 미션 몬스터 = 원작 몬스터 번호 앞자리(미션 번호), 필드 몬스터 = 퀘스트 목표로 추정.
"""
import csv, glob, html, json, os, re, sys
from collections import defaultdict

sys.stdout.reconfigure(encoding="utf-8", errors="replace")

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.normpath(os.path.join(HERE, "..", ".."))
WS = os.path.normpath(os.path.join(REPO, "..", ".."))
MASTER = os.path.join(WS, "02.Content", "02.중국판_컨텐츠", "master")
RAW_KR = os.path.join(WS, "02.Content", "00.Blender", "00.원본모델", "raw")
RAW_CN = os.path.join(WS, "02.Content", "00.Blender", "02.중국판원본모델", "raw")
OUT = os.path.join(WS, "01.Rebuild", "00.설계", "07-1차_개발완료_남은작업.html")
DATA = os.path.join(REPO, "data")

def load(path):
    with open(path, encoding="utf-8-sig", newline="") as f:
        return list(csv.DictReader(f))

def load_data(name):
    with open(os.path.join(DATA, name), encoding="utf-8-sig") as f:
        lines = [l for l in f if not l.startswith("#") and l.strip()]
    return list(csv.DictReader(lines))

def read_text(path):
    b = open(path, "rb").read()
    for enc in ("utf-8", "cp949", "gbk"):
        try:
            return b.decode(enc)
        except UnicodeDecodeError:
            pass
    return b.decode("cp949", "replace")

def ival(v, d=0):
    try:
        return int(float(v))
    except (TypeError, ValueError):
        return d

def is_cn(src):
    return src == "중국판"

# ---------------------------------------------------------------- 원작 자료
missions = {ival(m["id"]): m for m in load(os.path.join(MASTER, "mission.csv"))}
quests = [q for q in load(os.path.join(MASTER, "quest.csv")) if ival(q["id"]) > 0]
mobs = {ival(m["id"]): m for m in load(os.path.join(MASTER, "mob.csv"))}
npcs = {ival(n["id"]): n for n in load(os.path.join(MASTER, "npc.csv"))}
mmap = load(os.path.join(MASTER, "map_minimap.csv"))
scenes = {ival(s["id"]): s for s in load(os.path.join(MASTER, "eventscene.csv"))}

npc_comment = {}
for p in (os.path.join(RAW_CN, "interface", "list_npc.xml"), os.path.join(RAW_KR, "interface", "list_npc.xml")):
    if os.path.exists(p):
        for m in re.finditer(r'<npc id="(\d+)"[^>]*?comment="([^"]*)"', read_text(p)):
            if re.search(r"[가-힣]", m.group(2)) or int(m.group(1)) not in npc_comment:
                npc_comment[int(m.group(1))] = m.group(2)

npc_maps = defaultdict(list)
p = os.path.join(RAW_CN, "interface", "list_mapnpclist.xml")
for m in re.finditer(r'<id map="(\d+)" npc="(\d+)"', read_text(p)):
    npc_maps[int(m.group(2))].append(int(m.group(1)))

quest_obj = {}   # (dir, file) → [(type, code, count, name)]
quest_msg = {}
def parse_quest_dir(d, tag):
    for f in glob.glob(os.path.join(d, "Quest", "*.xml")):
        t = read_text(f)
        objs = []
        for m in re.finditer(r"<obj_\d><type>(\d+)</type><code>(\d+)</code><prob>\d+</prob><count>(\d+)</count><name>([^<]*)</name>", t):
            if m.group(1) != "0":
                objs.append((int(m.group(1)), int(m.group(2)), int(m.group(3)), m.group(4)))
        quest_obj[(tag, os.path.basename(f))] = objs
parse_quest_dir(RAW_KR, "kr")
parse_quest_dir(RAW_CN, "cn")

scene_of_quest = defaultdict(list)
for d in (RAW_KR, RAW_CN):
    p = os.path.join(d, "Quest", "trigger_cfg.xml")
    if os.path.exists(p):
        for m in re.finditer(r'<trigger quest="(\d+)">(.*?)</trigger>', read_text(p), re.S):
            for s in re.finditer(r'<escene index="(\d+)"', m.group(2)):
                if int(s.group(1)) not in scene_of_quest[int(m.group(1))]:
                    scene_of_quest[int(m.group(1))].append(int(s.group(1)))

# ---------------------------------------------------------------- 리메이크 현재 상태
done_maps = {ival(r["id"]) for r in load_data("maps.csv")}
# NPC 49명은 전부 npcs.csv 에 있음(gen_npcs.py) — "완료" = 원작 배치 맵이 조립돼 게임에 나타나는 NPC (리메이크 id = master id)
done_npcs = {ival(r["id"]) for r in load_data("npcs.csv") if ival(r["map"]) in done_maps}
# 메인 11-29: 조립된 맵에 서 있는 NPC 전부(마을 NPC + 미션 NPC) — 일반 퀘스트 줄 상태용
placed_npcs = done_npcs | {ival(r["id"]) for r in load_data("mission_npcs.csv") if ival(r["map"]) in done_maps}
# 메인 11-29: 퀘스트 정적 검사 — 데이터만으로 확인할 수 있는 막힘(목표 몬스터 미배치 · 대화 NPC 미배치 · 조사 지점 없음 · 지정 맵 미조립).
#   막힘이 없으면 남은 건 Play 확인뿐 → 사용자 지시(11-29)로 남은 일에서 뺌(done).
#   목표 몬스터 맞춤 = 서버 QuestRules.MonsterMatches 와 같게: code == 몬스터 id 또는 (code == orig_id 이고 몬스터 origin == 퀘스트 origin)
_mrow = {ival(r["id"]): r for r in load_data("monsters.csv")}
placed_mobs = set()
for _r in load_data("spawns.csv"):
    if ival(_r["map_id"]) in done_maps:
        _m = _mrow.get(ival(_r["monster_id"]))
        placed_mobs.add(ival(_r["monster_id"]))
        if _m and ival(_m["orig_id"]):
            placed_mobs.add((ival(_m["orig_id"]), _m["origin"]))
_qorigin = {ival(r["id"]): r["origin"] for r in load_data("quests.csv")}
_trig = defaultdict(list)
for _r in load_data("quest_trigger_points.csv"):
    _trig[ival(_r["quest"])].append(_r)
_qobj = defaultdict(list)
for _r in load_data("quest_objectives.csv"):
    _qobj[ival(_r["quest"])].append(_r)
# FIN-A 11-29: 원작 판정 보정 — ① phase 2(중국판 전용) 퀘스트는 1차 막힘 아님 ② 휴대폰 수락(accept_phone) · 휴대폰/자동 완료(finish_phone · finish_auto) 면
#   그 NPC 는 전화 상대라 배치가 필요 없음(원작 Quest xml activate/finish <phone>1 — 39 제노바(미션 2) · 115 의류 상인(미션 6) · 292 모야군 · 1175 트위너(미션 27) 모두 list_mapnpclist 배치 없음)
#   ③ 원작 자료에도 없는 목표(QUEST_ORIG_NONE) = 막힘 대신 사유를 진행표 줄에 적음(아래 _add_tasks)
_qrow = {ival(r["id"]): r for r in load_data("quests.csv")}
QUEST_ORIG_NONE = {
    841: "조사 지점 code 0 「크리스마스 트리」 — 한국판 시즌 이벤트(840 → 841). 원작 list_maptriggerlist · 맵 xml 어디에도 트리 · 지점 없음(원작 서버 시즌 이벤트) → 원작 자료 없음",
    1988: "841 과 같은 퀘스트의 다른 번호(1987 → 1988, 목표 count 1) — 원작 조사 지점 자료 없음",
}
def quest_blockers(q):
    qid = ival(q["id"]); out = []
    _qr = _qrow.get(qid, {})
    if _qr.get("phase") == "2" or qid in QUEST_ORIG_NONE:
        return out
    for x, phone in ((ival(q["startNPC"]), ival(_qr.get("accept_phone"))), (ival(q["endNPC"]), ival(_qr.get("finish_phone")) or ival(_qr.get("finish_auto")))):
        if x and x not in placed_npcs and not phone:
            out.append(f"NPC {npc_name(x)} 미배치")
    for o in _qobj.get(qid, []):
        t, c = ival(o["type"]), ival(o["code"])
        if t in (1, 2, 11) and c not in placed_mobs and (c, _qorigin.get(qid, "")) not in placed_mobs:
            out.append(f"목표 몬스터 {c} 미배치")
        elif t == 3 and c and c not in placed_npcs:
            out.append(f"대화 NPC {npc_name(c)} 미배치")
        elif t == 6 and c not in done_maps:
            out.append(f"지정 맵 {c} 미조립")
        elif t == 4:
            pts = [p for p in _trig.get(qid, []) if ival(p["code"]) == c]
            if not pts or not any(ival(p["has_pos"]) and ival(p["map"]) in done_maps for p in pts):
                out.append(f"조사 지점 {c} 없음/미조립 맵")
    return out
done_mobs = set()
with open(os.path.join(DATA, "monsters.csv"), encoding="utf-8-sig") as f:
    for l in f:
        if l.startswith("#"):
            done_mobs |= {int(x) for x in re.findall(r"\b(1\d{7})\b", l)}
# 2026-11-29 C3: 조립된 맵에 원작 배치(spawns.csv)로 서 있는 몬스터도 완료 (리메이크 id → monsters.csv orig_id)
_mob_orig = {ival(r["id"]): ival(r["orig_id"]) for r in load_data("monsters.csv")}
done_mobs |= {_mob_orig.get(ival(r["monster_id"]), 0) for r in load_data("spawns.csv") if ival(r["map_id"]) in done_maps}
arm_assets = load_data("arm_assets.csv")
item_ids = {ival(r["id"]) for r in load_data("items.csv")}
mapsrc = {ival(m["id"]): m for m in mmap}

# 손으로 덮어쓰는 개별 상태: (종류, 원작 id) → (상태, 설명 추가)
MANUAL = {
    ("map", 10010001): ("done", "입구 (비샤포 · 퀘스트 801) — MAPUI 11-28 조립. 문 2001 → 10010002 (원작 route)."),
    ("map", 10010002): ("done", "미궁 방 — 중국판 맵 판(xml_source.csv), 원작 몬스터 106곳. 끝 문 → 10010003 (미궁 규칙 출구 = seq 다음 방, C2 11-29)."),
    ("map", 10010003): ("done", "비샤포 10011016 (801 완료 · 802 수락) — 문 2001 → 보스 방 10010004 (원작 route)."),
    ("map", 10010004): ("done", "보스 방. 원작 xml 그대로 조립, 미궁의 미글·앨리오·드라크·보스 모스키."),
    ("map", 126): ("done", "제외(원작 미사용) — C1 11-29: 원작 route · 출구 · 퀘스트 · NPC 어디에도 없음."),
    ("map", 1106): ("done", "제외(원작 미사용) — C2 11-29: 미션 1 출구로 닿지 않는 중국판 창고(gen_missions 에서 뺌)."),
    ("map", 102): ("done", "제외(원작 미사용) — C7 11-29: xml 없음 · 들어오는 출구 없음."),
    ("map", 104): ("done", "제외(원작 미사용) — C7 11-29: 원작에 들어오는 출구 없음."),
    ("map", 167): ("done", "제외(원작 미사용) — C7 11-29: 원작에 들어오는 출구 없음."),
    ("map", 109): ("done", "제외(원작 미사용) — FIN-B 11-29: 들어오는 route 없음(103 의 출구 2109 는 원작 route 없음 — 104 와 같은 규칙)."),
    ("map", 111): ("done", "제외(원작 미사용) — FIN-B 11-29: 들어오는 출구 · route 없음."),
    ("map", 240): ("done", "제외(1차 원작 미사용) — FIN-A 11-29: 원작 배치 메라 170105 1곳뿐, 들어오는 길 = 237 · 241 의 route 없는 출구 1240(원작 route 없음) · 맵에 출구 0. 메라 목표 퀘스트 중 한국판 417 · 432 는 미션 17 의 170236 배치로 깸, 240 을 쓰는 건 중국판 1961 「몰래 잠입」 · 2000(phase 2) 뿐 → 2차. 미션 24 의 240240(같은 xml) 은 별개 미션 방(C6 조립 · C2 흐름 이동)."),
    ("map", 1001): ("done", "FIN-A 11-29: field 조립 + 원작 배치 캐체트 14 ×12(respawn 30). 들어오는 길 = 원작 route 121 기지 event 1 → 119 · 1001 두 줄(한국판) → 퀘스트 108 「그건 내 거라니까」(히파히파, 캐체트 ×50 — 원작 배치 1001 에만) 진행 중이면 1001(서버 GameWorld.QuestRoute, 추정). 나가는 출구 1127 = 중국판 route → 121. 119 와 같은 방(xml 출구 코드만 다름)."),
    ("map", 1008): ("done", "FIN-A 11-29: field 조립 + 원작 배치 므흣 마리오 32 ×13(respawn 15). 원작 route 120 event 1 → 1008(쇼핑타운 출구 2001). 1006 미션 1 창고와 같은 방(출구 없음) → 퀘스트 82 「결정! 창고 대 방출」 진행 중일 때만 들어가고 달성 3초 뒤 120 으로(추정, GameWorld.QuestRoute)."),
    ("map", 415): ("todo", "원작 모델이 일부만 있음 — 보강 필요."),
    ("npc", 10): ("done", "요괴병기 메뉴(생성·합성·관리·창고) · 요혼 상점 · 대화. 원작 분석 15-NPC_제노바.md."),
}

# FIN-B 11-29: 필드 몬스터 줄 판정 재료
#  ① 공격 순서 = monster_attacks.csv 에 그 모델 행이 있거나, 원작 sap 에 공격 동작이 아예 없는 모델(생성기 머리 주석 목록 — gen_monster_attacks.py)
#  ② 원작 1차 필드 배치 = 중국판 list_mapmoblist 에서 1차 맵(master 출처 공통·한국판 · 조립된 맵)에 놓인 몬스터.
#     빼는 것: 제외 맵(MANUAL "제외(원작 미사용)") · 쇼핑타운 120 의 시험 목록(mobregentime 360000000 = 100시간 · 한 자리에 모아 둔 보스들 — 실제 필드 배치 아님)
#     → 원작 1차 필드 배치가 없는 몬스터는 할 일이 없음(원작에서 1차 필드에 안 나옴), 있으면 spawns.csv 로 조립된 맵에 서야 끝
FINB_ATK_MODELS = {r["model"] for r in load_data("monster_attacks.csv")}
FINB_NO_MOTION = set()
with open(os.path.join(DATA, "monster_attacks.csv"), encoding="utf-8-sig") as f:
    for l in f:
        if l.startswith("# 원작 sap 에 공격 동작"):
            FINB_NO_MOTION |= set(re.findall(r"m\d{5}", l))
FINB_MODEL_OF = {ival(r["orig_id"]): r["model"] for r in load_data("monsters.csv")}
_finb_excl = {k[1] for k, v in MANUAL.items() if k[0] == "map" and v[1].startswith("제외")}
FINB_P1_PLACED = defaultdict(set)    # 원작 몬스터 번호 → 1차 맵들
for _m in re.finditer(r'<id map="(\d+)"[^>]*?mobkey="(\d+)"[^>]*?mobregentime="(\d+)"', read_text(os.path.join(RAW_CN, "interface", "list_mapmoblist.xml"))):
    _mp, _key, _rt = int(_m.group(1)), int(_m.group(2)), int(_m.group(3))
    if _mp in _finb_excl or (_mp == 120 and _rt >= 360000000):
        continue
    if _mp in done_maps or (_mp in mapsrc and not is_cn(mapsrc[_mp]["source"])):
        FINB_P1_PLACED[_key].add(_mp)
# FIN-B 11-29: 이벤트 장면 연결 = data/quest_fx_scenes.csv (원작 exe 하드코딩 수락 · 완료 · 미션 입장 표 + trigger_cfg escene, gen_quest_fx.py)
#   장면 데이터 = event_scenes.csv(cam 키 > 0) + event_scene_actions.csv, 재생 = 클라 QuestFxRunner/EventScenePlayer (27 문서 §4)
#   조사 성공(trigger) 장면은 그 퀘스트 조사 지점 맵이 조립돼 있어야 재생됨
FINB_SCENE_LINKS = load_data("quest_fx_scenes.csv")
_finb_act = {ival(r["scene"]) for r in load_data("event_scene_actions.csv")}
FINB_SCENE_OK = {ival(r["scene"]) for r in load_data("event_scenes.csv") if ival(r["camera_keys"]) > 0 and ival(r["scene"]) in _finb_act}
FINB_TRIG_MAPS = defaultdict(set)
for _r in load_data("quest_trigger_points.csv"):
    if ival(_r["has_pos"]):
        FINB_TRIG_MAPS[ival(_r["quest"])].add(ival(_r["map"]))

# NPC 기능 작업(K)이 끝나기 전엔 npcs.csv 에 행이 있어도 "진행중"으로 (끝나면 False)
NPC_FN_RUNNING = False   # 2026-11-28 NPCFN 재개 끝 (창 연결 · Play 미확인)

# ---------------------------------------------------------------- 맵 → 미션·지역
FIELD_SKIP = re.compile(r"대전|아지트")
def map_owner(m):
    mid = ival(m["id"]); mn = m["mission_name"].strip()
    if mn.startswith("MISSION "):
        return ("mission", ival(mn.split()[1]))
    if not mn:
        xml = ival(m["map_xml_id"])          # 중국판 2012xxxx 등 = 같은 맵 xml 의 다른 번호 → 그 맵의 지역
        if xml != mid and xml in mapsrc and mapsrc[xml]["mission_name"].strip():
            return map_owner(mapsrc[xml])
        if 700 <= mid <= 704:
            return ("region", "요계섬")
        if mid // 10000 == 2012:             # 중국판 사막도시 권역 마을·필드 (2012xxxx)
            return ("region", "사막도시 권역 마을 · 필드")
    if mid >= 10000000 and mid // 10000 in missions:
        return ("mission", mid // 10000)
    if mn and not any(mn.replace(" ", "") == ms["ko_name"].replace(" ", "") for ms in missions.values()):
        return ("region", mn)
    if mn:   # 미션 이름과 같은 지역 이름 = 그 미션 맵 (예: 중국판 '공원의 균열')
        for k, ms in missions.items():
            if mn.replace(" ", "") == ms["ko_name"].replace(" ", ""):
                return ("mission", k)
    return ("region", "기타 맵 (용도 확인)")

region_maps = defaultdict(list)    # (section, region) → [map rows]
mission_maps = defaultdict(list)
excluded_maps = []
map_region = {}
for m in mmap:
    if FIELD_SKIP.search(m["ko_name"]):
        excluded_maps.append(m); continue
    kind, key = map_owner(m)
    sec = "p2" if is_cn(m["source"]) else "p1"
    if kind == "mission":
        mission_maps[key].append(m)
    else:
        region_maps[(sec, key)].append(m); map_region[ival(m["id"])] = key

def mission_of_code(code):
    if code >= 10000:
        k = code // 10000
        return k if k in missions else None
    return None

# 몬스터 → 미션 / 필드
mission_mobs = defaultdict(list)
field_mobs = {}
for mid, mb in mobs.items():
    k = mission_of_code(mid)
    if k is not None:
        mission_mobs[k].append(mb)
    else:
        field_mobs[mid] = mb

# 퀘스트 → 미션 / 지역(NPC)
def qkey(q):
    return ("cn" if is_cn(q["source"]) else "kr", q["file"])

mission_quests = defaultdict(list)
general_quests = defaultdict(list)    # (section, region) → [quests]
region_level = defaultdict(lambda: 999)
field_mob_region = defaultdict(set)
for q in quests:
    mc = ival(q["missioncode"]); lv = ival(q["reqLevel"])
    am = ival(q["activateMap"])
    reg = map_region.get(am) or map_region.get(am % 10000 if am >= 10000 else am)
    if reg:
        sec = "p2" if is_cn(q["source"]) else "p1"
        region_level[(sec, reg)] = min(region_level[(sec, reg)], lv)
    for o in (quest_obj.get(qkey(q)) or []):
        if o[1] in field_mobs and reg:
            field_mob_region[o[1]].add(reg)
    if mc in missions:
        mission_quests[mc].append(q)
    else:
        sec = "p2" if is_cn(q["source"]) else "p1"
        general_quests[(sec, reg or "기타 맵 (용도 확인)")].append(q)

for mid in missions:
    mission_quests[mid].sort(key=lambda q: ival(q["id"]))

# ---------------------------------------------------------------- 작업 만들기
E = html.escape
def npc_name(i):
    n = npcs.get(i)
    if n:
        return n["ko_name"]
    if i >= 10000 and i % 10000 in npcs:      # 미션 안 NPC = 미션 번호 × 10000 + NPC 번호
        return f"{npcs[i % 10000]['ko_name']}(미션 {i // 10000})"
    return f"NPC {i}"

def obj_text(q):
    objs = quest_obj.get(qkey(q))
    out = []
    cn = is_cn(q["source"])
    if objs:
        for t, code, cnt, name in objs:
            if name == "비어있음" or (cn and not re.search(r"[가-힣]", name)):
                name = ""
            if t == 3:
                out.append(f"{E(npc_name(code)) if (code in npcs or code >= 10000 or not name) else E(name)} 대화")
            else:
                nm = (mobs[code]["ko_name"] if code in mobs else "") if (cn or not name) else name
                out.append(f"{E(nm) or '(목표 이름 없음)'}" + (f" ×{cnt}" if cnt > 1 else ""))
    return ", ".join(out) or "—"

def quest_list(qs, limit=None):
    rows = []
    for q in qs[:limit] if limit else qs:
        sc = scene_of_quest.get(ival(q["id"]))
        rows.append(f"<li>Q{q['id']} <b>{E(q['ko_title'])}</b> · Lv{q['reqLevel']} · {E(npc_name(ival(q['startNPC'])))} → {E(npc_name(ival(q['endNPC'])))} · 목표: {obj_text(q)}"
                    + (f" · 이벤트 장면 {', '.join(map(str, sc))}" if sc else "") + "</li>")
    more = f"<li class='muted'>… 외 {len(qs) - limit}개</li>" if limit and len(qs) > limit else ""
    return "<ul>" + "".join(rows) + more + "</ul>"

def map_task(m):
    mid = ival(m["id"])
    st, note = MANUAL.get(("map", mid), ("done" if mid in done_maps else "todo", ""))
    model = {"Y": "원작 모델 있음", "N": "원작 모델 없음", "부분": "원작 모델 일부만"}.get(m["model_available"], m["model_available"])
    npcs_here = [n for n, ms in npc_maps.items() if mid in ms and n in npcs]
    d = f"원작 맵 {mid} · {model}. 할 일: 원작 배치 그대로 조립, 이동 판정(rangelist·keepout) json, 출구 연결, z-fighting 검사."
    if npcs_here:
        d += " NPC: " + ", ".join(E(npc_name(n)) for n in npcs_here) + "."
    if note:
        d += f" <b>{E(note)}</b>"
    return {"t": f"맵 {mid} {E(m['ko_name'])}", "s": st, "d": d}

def npc_task(i, region_quests):
    n = npcs[i]
    st, note = MANUAL.get(("npc", i), ("done" if i in done_npcs else "todo", ""))
    if st == "done" and ("npc", i) not in MANUAL and NPC_FN_RUNNING:
        st, note = "doing", "배치 · 대화 데이터는 들어감, NPC 기능 창 연결은 하위 작업자 K 가 이어서 구현 중."
    func = npc_comment.get(i, "")
    func = func if re.search(r"[가-힣]", func) else ""
    gives = [q for q in quests if ival(q["startNPC"]) == i]
    where = ", ".join(f"{mid} {E(mapsrc[mid]['ko_name'])}" if mid in mapsrc else str(mid) for mid in npc_maps.get(i, [])) or "배치 자료 없음"
    d = f"위치: {where}. 기능: {E(func) if func else '퀘스트·대화'}. 원작 모델 {n['model_npcface']}. 주는 퀘스트 {len(gives)}개."
    d += " 할 일: 배치 · 대화 · " + ("상점/기능 구현" if func else "퀘스트 연결") + "."
    if note:
        d += f" <b>{E(note)}</b>"
    return {"t": f"NPC {E(n['ko_name'])}" + (f" — {E(func)}" if func else ""), "s": st, "d": d}

def mission_area(k, sec):
    ms = missions[k]
    tasks = []
    qs = mission_quests[k]
    # FIN-B 11-29: 원작 장면 연결(quest_fx_scenes.csv — 미션 입장 · 퀘스트 수락/완료 · 조사 성공 escene) 기준, 장면 데이터 + (조사면) 지점 맵 조립 = done
    _qids = {ival(q["id"]) for q in qs}
    _when = {"mission": "미션 입장", "accept": "수락", "finish": "완료", "trigger": "조사 성공"}
    links = [(r["when"], ival(r["key"]), ival(r["scene"])) for r in FINB_SCENE_LINKS
             if (r["when"] == "mission" and ival(r["key"]) == k) or (r["when"] != "mission" and ival(r["key"]) in _qids)]
    links += [("trigger", ival(q["id"]), s) for q in qs for s in scene_of_quest.get(ival(q["id"]), [])
              if ("trigger", ival(q["id"]), s) not in links]   # trigger_cfg 에 있는데 연결 표에 없음 → 아래에서 막힘
    if links:
        lis, bad = [], []
        for w, key, s in links:
            why = []
            if s not in FINB_SCENE_OK:
                why.append("장면 데이터 없음(event_scenes · cam · actions)")
            if not any(r["when"] == w and ival(r["key"]) == key and ival(r["scene"]) == s for r in FINB_SCENE_LINKS):
                why.append("연결 표(quest_fx_scenes.csv) 없음")
            if w == "trigger" and not (FINB_TRIG_MAPS.get(key, set()) & done_maps):
                why.append("조사 지점 맵 미조립")
            if why:
                bad.append(s)
            sc = scenes.get(s)
            who = f"미션 {key} 입장" if w == "mission" else f"Q{key} {_when.get(w, w)}"
            lis.append(f"<li>장면 {s} ({who}): " + (f"{E(sc['first_line_ko'])} ({sc['lines']}줄 · {sc['scenetime']}초)" if sc else "")
                       + (f" — <b>막힘: {' · '.join(why)}</b>" if why else "") + "</li>")
        st = "done" if not bad else "todo"
        tasks.append({"t": f"시나리오 · 이벤트 장면 {len(links)}개", "s": st,
                      "d": ("" if bad else "<b>FIN-B 11-29: 원작 연결 · 장면 데이터 · 재생기(QuestFxRunner · EventScenePlayer, Esc 건너뛰기) 모두 있음 — Play 미검증.</b> ")
                      + "원작 이벤트 장면(대사 · 카메라 cam*.xml) — 미션 입장 · 퀘스트 수락/완료 · 조사 성공 때 재생." + f"<ul>{''.join(lis)}</ul>"})
    tasks.append({"t": f"퀘스트 {len(qs)}개 (시작 퀘스트 {ms['startquest']})", "s": "todo",
                  "d": "원작 퀘스트 그대로: 대화 · 목표 · 보상 · 다음 퀘스트 연결. 퀘스트 시스템(공통) 위에 데이터로 올림." + quest_list(qs),
                  "_blk": [(ival(q["id"]), b) for q in qs for b in quest_blockers(q)] if sec == "p1" else []})
    for m in sorted(mission_maps[k], key=lambda m: ival(m["id"])):
        tasks.append(map_task(m))
    mb = sorted(mission_mobs[k], key=lambda m: ival(m["level"]))
    normal = [m for m in mb if m["boss"] != "1"]
    boss = [m for m in mb if m["boss"] == "1"]
    if normal:
        dn = sum(1 for m in normal if ival(m["id"]) in done_mobs)
        st = "done" if dn == len(normal) else ("doing" if dn else "todo")
        lst = ", ".join(f"{E(m['ko_name'])} Lv{m['level']}" for m in normal)
        tasks.append({"t": f"몬스터 젠 {len(normal)}종", "s": st, "d": f"미션 맵 몬스터 배치 · 능력치 · 공격 순서 · 드롭. 원작 클라에 배치표가 없어 원작 몬스터 번호 앞자리(미션 {k}) 기준. {lst}"})
    for m in boss:
        st = "done" if ival(m["id"]) in done_mobs else "todo"
        tasks.append({"t": f"보스 {E(m['ko_name'])} Lv{m['level']}", "s": st, "d": f"원작 몬스터 {m['id']} · 모델 {E(m['model_guess(추정)'])}. 패턴 · 예고 · 보스 HP 막대 · 처치 연출."})
    tasks.append({"t": "미션 진행 · 결과", "s": "todo", "d": f"입장(시작 퀘스트 {ms['startquest']}) → 미션 맵 진행 → 결과창(완료 · 실패 · 퍼펙트) → 귀환 맵 {ms['okmap']}."})
    if k == 1001:
        tasks[-1] = {"t": "미션 진행 · 결과", "s": "doing", "d": "보스 방 입장 · 사냥 · 리스폰은 됨. 미궁 구간 · 결과창 · 귀환 남음. 보스 모스키 Lv12 근거(영상) 재확인 필요."}
    kind = "미션" if k < 1000 else "던전"
    return {"title": f"{kind} {k} {E(ms['ko_name'])} · Lv{ms['level']}", "tasks": tasks}

def region_area(sec, reg):
    tasks = []
    maps = sorted(region_maps[(sec, reg)], key=lambda m: ival(m["id"]))
    ids = {ival(m["id"]) for m in maps}
    for m in maps:
        tasks.append(map_task(m))
    for i in sorted(npcs):
        if (is_cn(npcs[i]["source"]) == (sec == "p2")) and any(x in ids for x in npc_maps.get(i, [])):
            tasks.append(npc_task(i, None))
    gq = general_quests.get((sec, reg), [])
    if gq:
        by = defaultdict(list)
        for q in gq:
            by[ival(q["startNPC"])].append(q)
        for n, qs in sorted(by.items(), key=lambda kv: -len(kv[1])):
            # 메인 11-29: 정적 검사(quest_blockers) 막힘 0 이면 done(남은 건 Play 확인뿐 — 사용자 지시로 남은 일에서 뺌), 막힘이 있으면 퀘스트별로 적고 todo
            blk = [(ival(q["id"]), b) for q in qs for b in quest_blockers(q)]
            if sec != "p1":
                st, note = "todo", ""
            elif blk:
                st, note = "todo", "막힘 — " + " · ".join(f"Q{i} {E(b)}" for i, b in blk[:12]) + (f" 외 {len(blk) - 12}" if len(blk) > 12 else "") + ". "
            else:
                st, note = "done", "데이터 검사 막힘 0(수락/완료 NPC · 목표 몬스터 · 조사 지점 · 지정 맵 전부 조립된 맵에 있음). Play 확인 항목은 남은 일에서 뺌. "
            tasks.append({"t": f"{E(npc_name(n))} 퀘스트 {len(qs)}개 (미션 밖)", "s": st, "d": f"<b>{note}</b>일반 · 반복 · 수련 퀘스트." + quest_list(sorted(qs, key=lambda q: ival(q['id'])), 60)})
    title = reg if reg != "쇼핑타운" else "쇼핑타운 권역 (시작 거점 · 화이트오로라 기지)"
    return {"title": E(title), "tasks": tasks}

def field_mob_area(sec):
    """미션 번호가 안 붙은 몬스터(필드 몬스터). 원작 배치표가 없어 레벨 구간으로만 묶음."""
    bands = defaultdict(list)
    for mid, m in field_mobs.items():
        if is_cn(m["source"]) != (sec == "p2") or not m["ko_name"].strip():
            continue
        lv = ival(m["level"], -1)
        key = "레벨 없음" if lv < 0 else f"Lv{(max(lv, 1) - 1) // 10 * 10 + 1}~{(max(lv, 1) - 1) // 10 * 10 + 10}"
        bands[key].append(m)
    tasks = []
    def order(k):
        return 999 if k == "레벨 없음" else ival(k[2:].split("~")[0])
    for k in sorted(bands, key=order):
        ms = sorted(bands[k], key=lambda m: (ival(m["level"]), ival(m["id"])))
        lst = ", ".join(f"{E(m['ko_name'])}" + (f" Lv{m['level']}" if m["level"] else "") + (" (보스)" if m["boss"] == "1" else "") for m in ms)
        if sec == "p1":
            # FIN-B 11-29: 배치 = 원작 1차 필드 배치가 있으면 조립된 맵에 서 있어야(done_mobs), 없으면 할 일 없음 / 공격 순서 = monster_attacks.csv (위 FINB_ 설명)
            nm = lambda m: f"{E(m['ko_name'])}({m['id']})"
            no_place = [m for m in ms if ival(m["id"]) not in FINB_P1_PLACED and ival(m["id"]) not in done_mobs]
            wait = [m for m in ms if ival(m["id"]) in FINB_P1_PLACED and ival(m["id"]) not in done_mobs]
            no_atk = [m for m in ms if m not in no_place and FINB_MODEL_OF.get(ival(m["id"]), "") not in FINB_ATK_MODELS | FINB_NO_MOTION]   # 1차 필드에 나오는 몬스터만
            no_motion = [m for m in ms if FINB_MODEL_OF.get(ival(m["id"]), "") in FINB_NO_MOTION]
            left = len({ival(m["id"]) for m in wait + no_atk})
            st = "done" if left == 0 else ("doing" if left < len(ms) else "todo")
            note = ""
            if wait:
                note += "남음 — 원작 1차 배치 맵 미조립: " + ", ".join(f"{nm(m)} @" + "·".join(map(str, sorted(FINB_P1_PLACED[ival(m['id'])]))) for m in wait) + ". "
            if no_atk:
                note += "남음 — 공격 순서 없음: " + ", ".join(nm(m) for m in no_atk) + ". "
            if no_place:
                note += f"원작 1차 필드 배치 없음(할 일 없음 — 중국판 list_mapmoblist 에 1차 맵 배치가 없거나 2차 맵 · 제외 맵 · 쇼핑타운 시험 목록뿐) {len(no_place)}종: " + ", ".join(nm(m) for m in no_place[:40]) + (f" 외 {len(no_place) - 40}" if len(no_place) > 40 else "") + ". "
            if no_motion:
                note += "원작 sap 에 공격 동작 없음(공격 순서 없음이 원작 그대로): " + ", ".join(nm(m) for m in no_motion) + ". "
            tasks.append({"t": f"필드 몬스터 {k} · {len(ms)}종", "s": st,
                          "d": f"<b>{note}</b>능력치 · 공격 순서(monster_attacks.csv) · 드롭 · 배치(원작 list_mapmoblist → spawns.csv). {lst}"})
            continue
        dn = sum(1 for m in ms if ival(m["id"]) in done_mobs)
        st = "done" if dn == len(ms) else ("doing" if dn else "todo")
        tasks.append({"t": f"필드 몬스터 {k} · {len(ms)}종", "s": st,
                      "d": f"능력치 · 공격 순서 · 드롭 · 배치. 원작 클라엔 배치표가 없음 → 필드 지역 배치는 퀘스트 목표 · 원작 영상으로 정함. {lst}"})
    return tasks

def weapon_area(origin):
    tasks = []
    for a in arm_assets:
        if a["origin"] != origin:
            continue
        rid = ival(a["remake_id"])
        st = "done" if rid in item_ids else "todo"
        tasks.append({"t": f"{E(a['name'])}", "s": st, "d": f"리메이크 {rid} ← {a['origin']} 원작 {a['orig_id']}. 모델 {a['xp']}/{a['xa']}, 부착 · 초상 매핑 끝. "
                      + ("스킬 · 동작 · 이펙트 · 부착 완료." if st == "done" else "할 일: 아이템 행 · 스킬 5개 · 동작 · 이펙트 · 부착 검사 · 획득 루트.")})
    return tasks

# ---------------------------------------------------------------- 기본·공통 (손으로 적음)
def T(t, s, d):
    return {"t": t, "s": s, "d": d}

COMMON = [
 {"title": "서버 · 클라 기반", "tasks": [
  T("설계 · 원작 에셋 변환 · 텍스처 업스케일 · 룩뎁", "done", "설계 06, KR+CN 팩 추출 · glb 변환 · 업스케일, 렌더 프로파일."),
  T("가입 · 로그인 · 캐릭터 API", "done", "이메일 인증 · JWT · 캐릭터 생성/삭제 · 입장 티켓. 게임 안 로그인 UI 없음(런처)."),
  T("게임 서버 (월드 · 마을 · 이동 · 채팅 · 파티 · 던전 인스턴스)", "done", "20Hz, 원작 맵 판정 공유, Redis 채팅, 파티 4명, 인스턴스."),
  T("저장 · 운영 명령 · 관리자 서버/대시보드 · Docker", "done", "주기 · 이벤트 저장, server_command · live_override, Kotlin 관리자 + Next.js."),
  T("원작 맵 조립 방식 · z-fighting 린트", "done", "원작 배치 그대로 조립 메뉴, 판정 json, z-fighting 검사."),
 ]},
 {"title": "캐릭터 조작 · 전투 · 타격", "tasks": [
  T("이동 · 점프 · 원작 카메라", "done", "원작 점프, 측면 고정 · 던전 · 합체 경로 카메라, 카메라 모드 0→1→2. "
    "JUMP2(11-28): 원작 2단 점프(공중 S · 1단 오름 중 또는 낙하 0.15초 안) · 원작 높이(1단 2.30m · 2단 +2.0m) · 중력 6.8 · 공중 속도 · 탑승 _4 동작 · 점프/착지 이펙트 · 카메라 높이 따라감, MoveState.Jump2 (33 문서, Play 미확인). 점프 남발(계수 +4/점프 · 초당 −1 · 40 초과) → 요괴병기 말풍선 원작 문장 2종. "
    "MOVE360(11-28, 사용자 개편): 몸 회전 보간 · 가속/감속 · 대기↔달리기 섞기 · 회전 기울기, 패드 왼쪽 스틱 360도 + 기울기 속도(D패드 = 방향키), 남의 캐릭터 · 몬스터 회전 보간 · 요괴병기 동작 섞기. 원작 카메라 · 공격/공중/잠금 규칙 그대로, 수치는 Move360Settings 에셋 한 곳 (35 문서, Play 미확인). 사용자 결정 J1 공중 속도 = 원작 비율 유지 · 낙하 = 땅 속도(추정 1.0), J2 점프 공격 뒤 FALL2 (33 §11)."),
  T("기본 공격 콤보 (A 연타)", "done", "합체 후에만 공격, 원작 콤보 타이밍 · 대기 복귀 보간."),
  T("타격 판정 · 타격감 (타격 테스트)", "done", "타격 연출 · 히트 플래시 · 데미지 숫자 · 콤보 카운터 (영상 기준)."),
  T("피격 · 슈퍼아머 · 넉백", "done", "스킬 중 피격 = 원작 슈퍼아머, 스킬 넉백 표."),
  T("몬스터 AI · 원작 공격 순서", "done", "어그로 · 추적 · 공격 순서 · 리시 · 리스폰."),
  T("사망 · 부활 팝업", "done", "원작 사망 흐름."),
  T("레벨업 · HP · GP · 만렙", "done", "원작 HUD 값, 캐릭터 HP·GP."),
  T("드롭 · 줍기 · 화폐(원 · BP)", "done", "바닥 드롭 상자, BP = 몬스터별 min~max."),
  T("반경 자동 줍기 (사용자 지정)", "done", "원작(거의 닿아야 하나씩, 0.8m) 대신 반경 2.5m 안 착지한 상자를 전부 한 번에, 캐릭터 기준 가까운 순. 서버 GameWorld.AutoPickupRange 하나로 조정. 테스트 통과, Play 미검증."),
 ]},
 {"title": "요괴병기", "tasks": [
  T("장착 3칸 · 교체 (Space)", "done", "합체 중 교체 막힘(원작)."),
  T("합체 · 해제 (Tab) 연출", "done", "합체 연출 · 경로 카메라 · 이펙트."),
  T("요괴병기 스킬 (Q W E R Z)", "done", "무기별 원작 스킬 5개 · 이펙트 · 소리."),
  T("경험치 · 레벨(최고 59) · 녹색 구슬", "done", "원작 공격 배율 (14L+86)/100."),
  T("진화 (원작 장면 8888)", "done", "진화 사슬 · 진화 장면."),
  T("생성 (GX-Seed · 재료)", "done", "요괴병기 메뉴 생성 탭."),
  T("합성", "done", "요괴병기 메뉴 합성 탭 (arm_combine)."),
  T("요괴병기 창고 (petbank)", "done", "원작 창고."),
  T("큐브 연성 · 요혼", "done", "큐브 충전 · 연성 · 순도, 요혼."),
  T("부품 부착 위치", "done", "66종 × 남녀 234 부품 원작 대조 (불일치 0)."),
  T("요괴병기 정보창 (G)", "done", "LV · NEXT · 공격력 · 스킬 칸."),
  T("요괴병기 스킬 트리 (petskilltree)", "done", "21 문서. 포인트 = 요괴병기 레벨 ÷ 4, 2Lv·3Lv = 별도 스킬로 칸 교체, 속성 창 [스킬트리] 창 · 초기화(재계약). 3Lv 는 캐릭터 무기형태 최종 마스터리 필요 → 캐릭터 패시브 트리(작업자 I)와 연결 중. 초기화 아이템 「요괴병기 스킬의 재계약」 = 제노바 BP상점 6,000 BP (2026-11-28 PROPOSE, data/tuning.csv). 테스트 Shared 52 · Api 12 · GameServer 통과, Play 미검증."),
  T("요괴병기 패시브 효과", "done", "원작 틀(조건 · 습득 Lv · 재사용) + 리메이크 수치 data/arm_passives.csv (2026-11-28 PROPOSE): 냉정한눈빛 · 선풍연격 · 호신강기/반탄강기/금강벽 · 열혈 · 치유의빛 · 중독 · 초열 서버 전투 적용. 타오르는 염화(영역 버프 키)·버프 이펙트 패킷은 아직. Play 미검증."),
 ]},
 {"title": "사용자 UI (원작 창 단위)", "tasks": [
  T("시작 화면 · 캐릭터 선택 · 생성 (mainpage · char_select · char_create)", "done", "원작 로비 맞춤. CSEL(11-28): 접속 때 카메라가 물러나는 끝 화면에 빈 바닥이 보이던 것 → 원작 바닥 p_Ghostx_05 거울 사본 5장으로 확장(이음매 없음 · z-fighting 0 · 씬 만들기로 재현, 07 문서 §8) — Play 미확인."),
  T("출구 · 대화 · 조사 키 안내 (guide · info.png)", "done", "DKEY(11-28): 「D 들어간다」 등 5종 = 원작 info.png 연두 입체 키캡(업스케일) + 흰 반투명 판 + 도현체, 원작 칸 200×85 비율 (34 문서) — Play 미확인. 키캡 2프레임 까딱임은 근거 없어 꺼 둠."),
  T("상태바 · 퀵슬롯 · 메뉴 단추 (userbar · quick · phone_menu)", "done", "원작 HUD 배치."),
  T("채팅 (chat · 전체 · 파티)", "done", "귓속말(chatwisp)은 아직 — 친구 시스템과 같이."),
  T("NPC 대화 · 상점 (dlg · shop)", "done", "제노바에서 사용 중. NPCCAM(11-28): NPC 앞 상자 안 = 「D 대화한다」 안내 → D 로 대화창 + 원작 NPC 모델별 얼굴 카메라(0 → 1.5 → 2.6초), 닫으면 바로 복귀, 대화 중 이동 잠금, 자동 대화 안 함(사용자 결정), NPC 방향 원작 dir 0 (32 문서) — Play 미확인."),
  T("가방 · 장비 · 아이템 나누기 (inven · item_divide)", "doing", "가방 · 3부위 장비 있음. 원작 장비 부위 전부 · 세트 표시 남음. "
    "BAG(11-28): 가방 창 = 원작 inven.xml 그대로(5열 × 6줄 30칸 · 원작 아이콘 · 설명창 tooltip.xml · 끌어 옮기기/나누기/합치기/창 밖 버리기 = 원작 0x2397 → C2S_BagMove), "
    "장비 칸은 가방에서 빼고 캐릭터 정보 창(Y · 메뉴 INFO = phone_info + phone_infoequip 10칸)으로 — 서버 칸 연결은 상의 · 악세서리 2칸뿐(장비 10칸 서버 = H 남음). 31 문서."),
  T("요괴병기 메뉴 (pet_menu · petmake · petcombine · petbank · pet_name · pet_skill)", "done", "생성 · 합성 · 관리 · 창고."),
  T("큐브 창 (list_cube)", "done", "큐브 연성 창."),
  T("콤보 · 적 HP 바 · 이름표 (combo · enemybar)", "done", "그림 글꼴 숫자 · 머리 위 HP 막대."),
  T("보스 정보 · HP 경고 · 시스템 메시지 (bossinfo · hpwarn · sysmsg)", "todo", "보스 HP 막대 · 위험 경고 · 시스템 알림 줄(반복 알림은 띄우지 않음). gamelog 는 원작 클라가 읽지 않는 창이라 뺌(23 문서)."),
  T("퀘스트 진행창 (progressquest)", "doing", "창 틀만 있음. 퀘스트 시스템과 연결."),
  T("퀘스트 목록 · 상세 (phone_quest · phone_questdetail)", "todo", "받은 퀘스트 · 목표 · 보상 보기."),
  T("미니맵 (phone_minimap)", "doing", "창 틀만 있음. 맵별 그림 · 내 위치 · 출구."),
  T("시티맵 지역 선택 · 월드맵 (worldzone · zone_seoul · zone_tibet)", "todo", "쇼핑타운 시티맵 출구(4000)에서 D → 원작 레이더 지역 선택 화면 → 미션 · 지역 고르면 이동 (바로 던전 가던 테스트 경로는 제거됨). 아직 안 열린 목적지는 숨김 (원작 영상 확인). 오른쪽 위 '던전 바로가기' 버튼은 남겨서 누르면 바로 던전 (원작엔 없는 테스트용)."),
  T("맵 이동 페이드 전환 (사용자 지정)", "todo", "원작의 깜빡 전환 대신: 페이드아웃 → 새 맵 진입이 다 끝난 시점부터 페이드인. 출구 D · 시티맵 · 던전 입장/귀환 · 바로가기 등 모든 맵 이동 공용."),
  T("미션 창 · 결과 (mission · list_mission · mission_result · missionscene_complete/fail/perfect · mission_title)", "todo", "미션 선택 · 입장 · 결과 연출."),
  T("캐릭터 정보 · 능력치 · 장비 10칸 (phone_info · phone_infoequip)", "todo", "Y 키. 레벨 · HP · GP · 힘기체속인 · 공격/방어 · 스탯 포인트, 장비 10칸. char_stat 은 캐릭터 생성 화면 창이라 범위 밖(23 문서)."),
  T("캐릭터 패시브 트리 (passive_skill_tree · passiveskill · passiveskillmap)", "todo", "U 키 · 정보 창 [스킬트리]. 스킬 목록 phoneskill(T)은 중국판 전용 → 2차."),
  T("스킬트리 초기화 단추 (사용자 요청)", "done", "정보 창 [스킬트리] 옆 [스킬트리초기화] + 남은 횟수N회 — [능력치초기화]와 같은 조건(처음 1회 + 10레벨마다 1회, 운영값 stat.passive_reset_first · passive_reset_every_levels), 쓴 횟수 migration 023. 「스킬의 재계약」 아이템은 횟수 안 씀. GameServer 테스트 통과, Play 미확인."),
  T("파티 (party · partymatching · party_rebirth)", "doing", "파티 초대 · 파티 채팅 있음. 파티 찾기 · 파티 부활 남음."),
  T("설정 (option)", "todo", "카메라 3모드 선택 · 소리 · 해상도 · 키."),
  T("창고 · 가방 확장 (bank)", "todo", "NPC 히파히파 · 꾼상."),
  T("아이템 강화 (itemenchant)", "todo", "NPC 랲어랲어 · 데끼."),
  T("소마 장착 · 분리 (itemsoma · itemsomawear)", "todo", "NPC 의류 상인 · X-1."),
  T("보석 제작 (makejewel · list_jewel)", "todo", "원작 보석 36종."),
  T("교환 (list_exchange)", "todo", "아이템 교환 NPC."),
  T("평판 (reputation)", "todo", "원작 평판 (1차는 공통 · 한국판분)."),
  T("아이템 도감 (itemdic)", "todo", "원작 아이템 도감."),
  T("도움말 · 가이드 (ghelp_1~21 · guide)", "doing", "가이드 창 사용 중, 도움말 21장 남음."),
  T("플레이어 거래 · 마켓 (deal · market*)", "todo", "원작 개인 거래 · 거래소."),
  T("친구 · 쪽지 · 귓속말 (addfriend · phone_message · chatwisp)", "todo", "원작 친구."),
  T("크루 (길드) (phone_crew* · chatguild)", "todo", "원작 크루. 7명 규모라 우선순위 낮음."),
  T("창 마우스 끌어 옮기기 (사용자 결정 B4)", "done", "WINDRAG(11-28, 원작에 없는 리메이크 추가): 원작 xml 창 전부(가방 · 정보 · 스킬트리 · 패시브 · 명예칭호 · 상점 · NPC 기능 · 휴대폰 · 마켓 · 거래 · 퀘스트 · 미션 · 요괴병기 메뉴 · 큐브 · 시티맵/월드맵 · 확인 상자)를 창 위쪽(원작 TOP 그림 · 닫기 단추 줄 · 제목 줄)을 눌러 끌 때만 이동. OriginalPanel 한 곳, 원작 자리 기본 · 세션 동안 기억(WinDragPersist 한 줄로 영구) · 제목줄 화면 안 제한 · 끌면 맨 앞 (23 문서 §9) — Play 미확인."),
 ]},
 {"title": "원작 게임 시스템 (서버 · 규칙)", "tasks": [
  T("퀘스트 시스템", "todo", "수락 · 진행 · 완료 · 보상 · 다음 퀘스트 연결 · NPC 대화 · 목표 종류(처치 · 수집 · 대화 · 조사 · 이동). 1차 퀘스트 1,084개가 이 위에 올라감."),
  T("퀘스트 트리거 연출 (trigger_cfg)", "todo", "퀘스트 준비 · 완료 때 카메라 · 이펙트 · 흔들림 · 맵 오브젝트 표시."),
  T("이벤트 장면 재생기 (EventScene cam*.xml)", "todo", "원작 대사 · 카메라 장면 재생."),
  T("미션 진행 (방 이어 가기 · 입장 조건 · 결과 · 귀환)", "doing", "보스 방 하나만 됨."),
  T("장면 · 대화 · 진화 중 몬스터 상호작용 없음 (사용자 지정 11-30)", "todo", "퀘스트 대화 · 이벤트 장면 · 요괴병기 진화 중 맞아 죽지 않게."),
  T("미션 중 접속 끊김 → 다시 접속 (사용자 11-30 「쇼핑타운으로 감」)", "todo", "미션 중 게임을 끄고 다시 들어오면 마을(쇼핑타운)에서 시작하던 것."),
  T("장비 부위 · 세트 효과", "doing", "지금 3부위."),
  T("캐릭터 패시브 트리", "todo", "원작 분석부터."),
  T("아이템 강화 · 소마 · 보석 · 교환 규칙", "todo", "NPC 기능 서버 규칙."),
  T("치유 NPC · 창고 · 가방 확장", "todo", "오버귀 · 셰랍(치유), 히파히파 · 꾼상(창고)."),
  T("플레이어 거래 · 마켓 · 친구", "todo", "원작 분석 후."),
 ]},
 {"title": "콘텐츠 반입 도구", "tasks": [
  T("맵 일괄 조립 + 출구 · 판정 · z-fighting 검사", "done", "tools/maps/map_batch.py(번호 · --range · --mission · --all-kr · --all-cn) + Unity 메뉴 GhostX/Map/맵 일괄 조립. 1차 244맵 검사: 통과 68 · 경고만 73 · 실패 103(바닥 99 — 1차 맵 넣을 때 맵별로 맞춤, 모델 없음 126 · 904, z-fighting 152 · 927). Unity 메뉴 실행 미검증."),
  T("몬스터 변환기 (list_mob → monsters.csv · 공격 순서)", "done", "tools/data/gen_monsters.py · gen_monster_attacks.py — 원작 953종(1차 699 + 유지 4 · 2차 254), 공격 동작 119모델. 서버 스탯은 FIX-5 기준 추정 (24 문서)."),
  T("퀘스트 변환기 (Quest/*.xml → 퀘스트 데이터)", "todo", "대화 · 목표 · 보상 · 연결."),
  T("NPC · 상점 변환기", "doing", "제노바 때 만든 대화 생성기를 전체로."),
  T("아이템 · 드롭표 변환기", "done", "tools/data/gen_items.py · gen_drops.py — 아이템 3,321행(원작 1차 1,364 · 2차 1,863), 드롭 713몬스터 (24 문서). 리메이크 물약 2001·2002 아이콘 = 원작 삼각김밥 · 소다수(RM_LOOK, 바닥 모델과 같은 대응)."),
  T("게임 맵 추가 조립 (122 루나의 방 · 미궁 1001 입구/방)", "done", "MAPUI(11-28): 122 루나의 방(퀘스트 800) · 10010001~0003 + 보스 방 10010004, 미궁은 원작 배치표에 맞는 중국판 맵 판(data/maps/xml_source.csv) — 몬스터 106/106 · 미션 NPC 전원 칸 안, z-fighting 0 · 바닥 0. 홍염 등 다음 미궁도 xml_source 에 추가 필요. Unity 조립 · Play 미확인."),
  T("필드 맵 시스템 MapKind.Field (C7 2026-11-29)", "done", "maps.csv kind = field → 서버 상시 공유 룸(마을처럼) + spawns.csv 몬스터 + 리스폰(monsters.csv 원작 최빈값) · 드롭 · 경험치 · BP · 사망(후송 = 기본 마을) = 던전 코드 재사용. 출구 마을↔필드 · 필드↔필드(원작 route), 시티맵 · 월드맵도 필드 목적지, 위치 저장. 클라 씬 Field_<id>(NetPump.FieldSceneFor) · 마을↔필드 페이드 · 출구/시티맵 CanGo. 근거 C7-필드맵_섬_기타맵.md §1(원작 list_mapmoblist 필드 리스폰 20초 확인 · 공유 = 추정). 테스트 FieldMapTests 통과 · GameServer 19/19 · Shared 94/94, 클라 · 에디터 컴파일 오류 0, Play 미확인. 프로토콜 · 마이그레이션 변경 없음."),
  T("클라 씬 목록 = data/maps.csv (C3 2026-11-29)", "done", "씬 만들기 · 실내 마을 조립 · 미션/던전 방 조립 메뉴가 하드코딩 목록 대신 maps.csv 행을 읽음(Editor/MapSceneList.cs): town → Town_<id> · dungeon → Dungeon_<id> · field → Field_<id>(C7 필드, 마을과 같은 구성), 120 · 10010004 는 기본 Town · Dungeon. 조립 프리팹 없는 맵은 Error 목록. NetPump.*SceneFor 와 같은 이름 규칙. 클라 · 에디터 컴파일 오류 0, Unity 메뉴 실행 미확인."),
  T("바닥 판정 규칙 — 반투명 바닥 판 · 계단/경사로 이어 받기 · 판재 (C4 2026-11-29)", "done", "tools/maps/floor_check.py extend_walk = Editor/MapAssembler.AddWalkGroundColliders(LinkWalkTris · AddSheetColliders) 같은 규칙: 받아들인 바닥에서 이웃(0.15m) · 한 번에 ≤ 0.35m 오르내리는 불투명 윗면을 이어 받음(계단 · 경사로 · 판재), 아래에 바닥 없는 반투명 판(수평 · 경사)에 얇은 상자(그림자 · 무늬 제외), 눈 지형 출발점, keepout 높이(3D 상자 — 몸 높이와 겹치는 사각형만 막음, 190 · 198 · 240220 · 211148 · 1007 걷기 가능). 1차 244맵: 실패 102 → 16 · 2mm 넘는 점 54,065 → 29, 나빠진 맵 0 · 게임 맵 · 튜토리얼 11~14 전부 0. 남은 16맵 = 원작 판 자체(면 없는 사각형 끝 등, HANDOFF C4 절). 에디터 컴파일 오류 0, Unity 조립 미확인."),
  T("다중 보스 미션 클리어 판정 (C4 2026-11-29)", "done", "서버 GameWorld.MissionBoss.cs: okquest 진행자 있으면 okquest 완료가 클리어(원작), 없으면 okquest 처치 목표인 보스(원작 마지막 보스 — 미션 14 플리전드 · 15 유클라이 · 1001 모스키)로 클리어, okquest 목표에 보스가 없으면 조립된 미션 맵 보스 전부. 앞 보스(14 아스타로 · 하이잭, 15 첫 유클라이, 1001 아스타로)로 미리 클리어 안 됨. MissionTests + CombatTests 23/23, Play 미확인."),
  T("미션 맵 xml 대체 규칙 map_<id%1000>.xml (C5 2026-11-29)", "done", "원작 exe 0x553290: 자기 xml 이 없는 맵(미션 맵 대부분, 예 160220 · 10110923)은 원래 맵 xml 을 씀. tools/maps/map_source.find_map_xml(판 예외 xml_source.csv → 각 판에서 자기 xml → id%1000) 하나를 zfight_lint.asset_path(→ floor_check · map_batch) · export_map_walk · Unity MapAssembler.FindSource 가 같이 씀, map_batch --mission · Unity 일괄 조립 mN 은 data/mission_maps.csv 미션 맵 포함 · master 행은 그 xml 행. walk json · 프리팹 이름 = 게임 맵 id. 기존 게임 맵 walk json 결과 같음 확인, 에디터 컴파일 오류 0, Unity 메뉴 실행 미확인."),
 ]},
 {"title": "공통 통합 확인 (Unity Play — 공통 1~6 끝난 뒤 한 번에)", "tasks": [
  T("통합 빌드 · 서버 재시작 · 전체 테스트", "done", "11-28 메인: 프로토콜 21, Shared --no-incremental · 서버 빌드 오류 0, 전체 테스트 Shared 90 · GameServer 134 · Api 13 통과, 커밋 6f7edea · 태그 v0.1-common-2026-11-28, gx-game 재빌드(protocol 21). 원작 이벤트 장면 모델 리포 제외."),
  T("결정 답변 반영 · 커밋 0057faa (11-28~29)", "done", "스탯 운영값 DB · 대시보드 [캐릭터 스탯] · 능력치 초기화 1+L/10 · 중국판 칭호 제거 · 장비 창 요괴병기 3칸 · 가방/창고 90칸 · 오른쪽 클릭 바로 사용 · 창 드래그 · 미션 점수/결과 EXP/퍼펙트 보상 · 추천 수치(강화 · 증폭옥 · 요괴병기 패시브 · BP상점 재계약/촉매). 프로토콜 22."),
  T("Play 피드백 11-29 ① 이동 · 점프", "done", "점프 높이 0.55배(1단 약 1.27m) · 이동 방향 입력 즉시(가속은 속력에만, ReverseKeep 0.3) · 몸 회전 1080°/s · 점프 중 스킬 금지(서버 InAir) — Move360Settings 에셋에서 조정 (Play 미확인)."),
  T("Play 피드백 11-29 ② 리메이크 시험 아이템 아이콘", "done", "2201 · 2202 · 2301 · 2901 = 같은 종류 원작 아이템 겉모습(gen_items RM_LOOK · DropBoxFx) — 아이콘 없음 Error 해소 (Play 미확인)."),
  T("Play 피드백 11-29 ③ 퀘스트 전화 반복 · 대사 앞 마침표", "done", "전화는 퀘스트마다 한 번(character_quest 상태 2 저장), 거절해도 휴대폰 퀘스트 창 '전화 온 퀘스트' · NPC 대화로 다시 받기, '(이름), 나 루나야' 이름 채움 (QuestTests 통과, Play 미확인)."),
  T("Play 피드백 11-29 ④ 벽 너머 몬스터 상태바", "done", "원작 이름표 = 깊이 판정(벽에 가려짐) → 카메라→이름표 가림 판정으로 숨김(몬스터 · 플레이어 · NPC, 내 것 제외), 판정 콜라이더는 맵 조립 때 프리팹에 (맵 일괄 조립 다시 필요, Play 미확인)."),
  T("1차/2차 콘텐츠 단계 content.phase", "done", "운영값 content.phase(기본 1, 관리 화면 운영값에서 1·2) — 단계 1 이면 중국판 전용 퀘스트(전화 · NPC 목록 · 수락 · 휴대폰 창) · 미션(입장 · 시티맵) · 드롭(2차 아이템 줄 굴림 제외) · 도감 명예칭호가 안 열림, 이미 받은 퀘스트는 진행 유지 (Play 미확인)."),
  T("경험치 배수 k = 15 (사용자 결정)", "done", "원작 레벨 표 · 몬스터 EXP 는 서버 값이라 없음 → 지금 표 × 15 · 몬스터 처치 EXP × 15(tuning.csv exp.k), 기존 캐릭터 레벨 유지(migration 022), 요괴병기 경험치 속도는 그대로(처치 몫 = 캐릭터 ÷ k). 테스트 경험치 기대값은 표(exp.csv · monsters.csv · exp.k)에서 계산하게 고침 — GameServer 전체 통과. Play 미검증. 주의: 몬스터 능력치 추정식이 atk_per_lv 0 이라 생성기 재실행 시 고레벨 HP 가 안 늘어남 — 재생성 전 식 수정 필요."),
  T("Play 피드백 11-29 ⑤ 착지 직후 A 딜레이 · 2단 점프 백덤블링", "done", "착지 직후 A 딜레이 = 공중 마지막 타 대기 시간이 착지 뒤에도 남던 것 → 착지 후 첫 A 는 바로 (메인 완료, 클라). 2단 점프 백덤블링: 원작 동작이 계열마다 다름 — 세검 · 이도 · 너클(남녀) CA_JUMP2 = 앞뒤 한 바퀴 뒤집힘, 대검 c10003/c20003 = 뒤집히지 않고 가로 313° 회전, 탑승 합체 _4 = 회전 없음. 시험 캐릭터의 활성 요괴병기가 30021 대검이라 원작대로 가로 회전이 나온 것(코드 버그 아님, 33 문서 §6-1) — 세검 · 이도 · 너클로 바꿔 Play 확인 필요."),
  T("D 안내 판이 이름표 · HP 막대보다 뒤에 그려짐", "done", "메인 11-29: 원작 HUD 층(orig-hud)은 이름표 층 아래라 안내 판도 묻혔음 → 안내 판(guide)만 맨 위 별도 층 orig-guide 로 (OriginalHud, 클라만 · 컴파일 오류 0, Play 미확인)."),
  T("인게임 팝업 창 가독성 개편 (사용자 2026-11-29)", "done", "UIBIG: 원작 xml 창 공용(OriginalPanel)에서 창 ×1.25 · 글자 +2 · 도현체 · 외곽선/그림자 · 칸 넘침 자동 축소 · 같은 줄 단추 앞까지. 원작 그림에 박혀 업스케일로 뭉개진 검은 알약 단추 글자 104개는 도현체로 다시 씀. 가방 원 · BP 는 원작도 숫자만(그림 확인) → 숫자 앞 '원' · 'BP' 표시 + 쉼표, 거래 창 상대 금액 'N만 N원'. 넘침 검사(메뉴 GhostX/UI/팝업 창 글자 넘침 검사 = tools/ui/check_uibig_text_fit.py): 넘침 0 · 겹침 0 · 단추 침범 0. 값 = UibigSettings 에셋. HUD 는 그대로. 클라만 · 컴파일 오류 0, Play 미확인."),
  T("정보 창 단추 여백 · 라벨/수치 글씨 통일 (사용자 2026-11-29)", "done", "UIBIG 후속: 다시 쓴 단추 글자에 좌우 단추 폭 11% · 위아래 높이 20% 여백, 안 들어가면 자동 축소. 값 글씨 · 단추 글자 · 원/BP 를 원작 창 틀 그림 라벨(굵은 흰 글자 + 어두운 테두리, 획 높이 약 12~13px)에 맞춰 도현체 굵게(SDF 굵기 0.75 · 굵게 간격 0.02em) + 외곽선 · 그림자 — 팝업 창 전부 공통(UibigSettings ValueBold · CaptionPadX/Y). 창 코드가 직접 만든 단추도 OriginalPanel.AddButtonCaption 으로 같은 규칙. 넘침 검사 0 · 겹침 0 · 단추 침범 0. 클라만 · 컴파일 오류 0, Play 미확인."),
  T("11-27 작업 Play 확인", "done", "사용자 Play 확인 완료 (2026-11-29). 파천의 칼날 30069 · 요괴병기 최고 레벨 59 · 부품 부착 위치(ATTACH2: 켈베로스 날개 등 뒤 · 칼 양손 · 탑승 점프)."),
  T("합체 전 2단 점프 = 세검 동작 (사용자 결정 2026-11-29)", "done", "합체 안 한 상태(요괴병기가 옆에 떠 있음)의 2단 점프 · 낙하 · 착지는 장착 계열과 상관없이 세검(계열 1) 세트 = 백덤블링. 대검 가로 회전 2단은 합체 중일 때만(대검이 무거워 못 뒤집는 고증). CharacterView.Picks — 클라만 · 컴파일 오류 0, Play 미확인."),
  T("메인스토리 · 일반 미션 구분 (사용자 결정)", "done", "STORY(11-29 밤 2단계): 문서 10(01.Rebuild/00.설계/10-메인스토리_미션_구분.md) 확정 · quests.csv story 열(1차 409 · 2차 188, 미션 차례 갈래 66 · 96 · 115 · 736 포함) · Shared QuestDef.Story · 클라 StoryQuestLabel [메인스토리] #FF5CD6 — 대화창 · 진행창 · 휴대폰 목록/상세 · NPC [퀘스트] 줄 · 수락/완료 채팅 · 미션 정보 창. 넘침 0 · 서버/Shared/클라 컴파일 오류 0 · Shared 95 통과. Play 미확인."),
  T("미션 4자리 보스 맵 규칙 (1007 · 1002 · 1011 · 1003 …)", "done", "C2(11-29): 원작 미션 출구가 번호 규칙 밖 4자리 맵(보스 맵)으로 이어짐 → gen_missions.py 가 출구 목적지 + master mission_name 'MISSION N' 인 4자리 맵을 그 미션 맵으로(mission_maps.csv +18줄), GameData.MissionOfMap = 미션 맵 표, ValidateMissions · OnMissionExit · 클라 MissionNextRoom · 진행창 미션 필터 같은 판정. Shared 94 · Mission/Exit 15 통과, 클라 컴파일 · Play 미확인. 1차 콘텐츠 Lv10~15(C2)는 '2단계 진행' 대기."),
  T("미션 출구 규칙 · 막다른/끊긴 방 이어 가기 (C2 2026-11-29 밤, 메인 결정 1)", "done", "route 없는 미션 출구 = 미션×10000 + 원래 맵 접두 규칙(미궁 = seq 다음 방) → gen_missions.py 가 mission_maps.csv exits 에 넣음(rule_exits 열). 출구 없는 방 · 끊긴 방 · 「미궁」 방 = 퀘스트 흐름 이동(수락 · 달성 · 완료 때 다음에 필요한 방이 출구로 안 닿으면 3초 뒤 그 방으로 — 원작 자료 없음, 추정, Shared MissionFlowRules · 서버 GameWorld.MissionFlow). map_batch 규칙 출구 판정. 분석 C2-미션_출구_방이어가기.md. Shared 95 · Mission/Exit/Quest 23 통과, Play 미확인."),
  T("공통 신규 기능 Play 확인", "done", "사용자 Play 확인 완료 (2026-11-29, 로컬 개발이라 파티 · 거래 등 여러 계정 항목은 배포 뒤 확인).스킬 트리 · NPC 기능 · 거래 · 친구 · UI 창 · 퀘스트 · 미션 등 이번에 들어간 것 전부 — 확인 순서는 HANDOFF 통합 절."),
 ]},
]

# 2026-11-28 동시 작업을 사용자 지시로 중단(rea 도입 결정) — 중단 시점 상태. (상태, 메모). 이어서 할 때 HANDOFF 각 절 참고.
SRV = "서버 · Shared · 테스트까지, 클라 화면 없음 (중단)"
HALTED = {
    "가방 · 장비 · 아이템 나누기 (inven · item_divide)": ("done", "원작 가방 창(BAG) + 장비 10칸 서버(EQUIP 재개: 칸 = 원작 + 10 · 레벨 · 성별 · 반지 A/B, migration 010) · 정보 창 칸 연결 (Play 미확인)"),
    "보스 정보 · HP 경고 · 시스템 메시지 (bossinfo · hpwarn · sysmsg)": ("done", "원작 bossinfo(내가 때린 보스 · 7초 · HP 줄 수 · 잔상 · DANGER · 초상) · hpwarn(25%/10% 깜빡임 · c_danger 2.4초) · sysmsg 색 (Play 미확인). 잔상 속도는 원작 단위 못 찾아 추정"),
    "퀘스트 진행창 (progressquest)": ("done", "원작 규칙(제목 (달성/수) · 색 4종 · 목표 줄 · 보고/연락 · 시간 초과 · 미션 필터 · 받을 수 있는 퀘스트 안내) + 시간 제한 시계 quest_time (Play 미확인). 미션 안내 줄은 미션 기록 필요"),
    "퀘스트 목록 · 상세 (phone_quest · phone_questdetail)": ("done", "휴대폰 퀘스트 창(L) 목록 · 목표 · 보상 · 남은 시간 · 포기 · [전화보고] + 원작 단추 그림으로 용도 확인(PARTYQ 11-29, 22 문서 §13): [진행창] = 퀘스트 진행창 켜고 끄기 · [다시듣기] = 고른 퀘스트 수락 전 대사를 상세 창(phone_questdetail, [이전]·[확인])으로 (Play 미확인)"),
    "미니맵 (phone_minimap)": ("done", "원작 그림 · bbox 좌표식 · 내 위치 8방향 화살표 · NPC · 파티원 · 출구 칸 · lock 맵 NOMAP · M 키 (Play 미확인). 퀘스트 !·? · 보스 · 이벤트 점은 조건 못 찾음"),
    "시티맵 지역 선택 · 월드맵 (worldzone · zone_seoul · zone_tibet)": ("done", "시티맵 출구 D → 원작 레이더(열린 것만) → 미션 정보 창(mission.xml) → [시작] → 던전, 지역 단추 이동, 월드맵 창 · 항공 요금 (Play 미확인). 열린 곳 = 조립된 맵만(지금 쇼핑타운 · 악마의 발톱). 미션 입장 조건 = 원작 유지(사용자 결정), 퀘스트 800 은 122 조립으로 가능"),
    "맵 이동 페이드 전환 (사용자 지정)": ("done", "마을↔마을 이동에만 페이드, 첫 입장 · 던전은 바로 전환 (메인 정정, Play 미확인)"),
    "미션 창 · 결과 (mission · list_mission · mission_result · missionscene_complete/fail/perfect · mission_title)": ("done", "미션 정보 창(MAPUI) · 미션 제목 2.2초 · 결과 연출(실패 · 클리어 · 퍼펙트) · 결과 창(0.5초 오름 · EXP 그림 숫자) · 랭킹 · 랭킹2 (Play 미확인). 미션 점수 · 결과 EXP 원작 숫자 없음 → 0, 결정 필요(30 문서 §12)"),
    "캐릭터 정보 · 능력치 · 장비 10칸 (phone_info · phone_infoequip)": ("done", "Y 창: 스탯 5줄 · 능력치 6칸 · 스탯 포인트 + 단추 · 능력치 초기화 · 칭호 이름 · 장비 10칸 = 서버 S2C_CharSheet (Play 미확인). 레벨당 포인트 · 계수 · 단위는 원작 숫자 없음 → char_stats.csv 제안값, 결정 필요(28 문서 §5-2)"),
    "캐릭터 패시브 트리 (passive_skill_tree · passiveskill · passiveskillmap)": ("done", "원작 창(U · 정보 창 [스킬트리]) · 찍기 · 결과 문구 · 초기화(스킬의 재계약) (Play 미확인). 레벨당 포인트는 원작 숫자 없음 → 레벨 ÷ 2 로 둠, 결정 필요(29 문서 §4)"),
    "파티 (party · partymatching · party_rebirth)": ("done", "파티원 부활 = 부활의 생령 (파티) 가방 · 퀵바 사용 → party_rebirth 창, 파티 창 쓰러진 파티원 칸 누름 → 바로 부활 (서버 0xc89). 파티 찾기 = 원작 「파티매칭 시스템」(한국판에도 있음, 36 문서): 진행창 단추 → 미션 파티 · 미궁 파티 창 → [신청] → 「미션 N 파티 매칭 신청 중」 · [매칭신청 취소] → 4명 모이면 한 파티 「파티 모집이 완료되었습니다.」 (PARTYQ 11-29, 서버 테스트 통과 · Play 미확인). 모집 인원 4 = 원작 숫자 없음, 결정 필요"),
    "설정 (option)": ("done", "OPTHELP: ESC 시스템 메뉴(gstar_syspop — 종료 · 미션포기 · 캐릭터변경 · 키정보 · 옵션) → 원작 설정 창 option.xml 전 항목(화면 품질 · 그림자 · 시야거리 · 해상도 · 화면 최대화 · 텍스쳐 품질 · 실루엣 · 배경음/효과음 막대 · 대상 정보바) + 카메라 모드 줄(리메이크 추가). PlayerPrefs 저장 · 바로 미리 반영 · [취소] 되돌림, 그래픽은 룩뎁 기준 낮추기만 (Play 미확인). 대상 정보바 기본값 · 화면 품질 문구는 결정 필요(23 문서 §7)"),
    "창고 · 가방 확장 (bank)": ("done", "원작 bank.xml 창 · 계약 · 넣기/빼기 · 확장 (Play 미확인). 창고 칸 수 · 가방 확장은 결정 필요(25 문서 §5)"),
    "아이템 강화 (itemenchant)": ("done", "창 · 추출 · 리매 강화(data/tuning.csv 추천 확률표 · 내구력 migration 020, 2026-11-28 PROPOSE) (Play 미확인)"),
    "소마 장착 · 분리 (itemsoma · itemsomawear)": ("done", "분리 창 · 가방 결합 (Play 미확인). 분리 비용 기준 · 소마 효과 스탯 반영은 결정 필요"),
    "보석 제작 (makejewel · list_jewel)": ("done", "증폭옥 창 · 생성 동작 · 등급 확률(촉매 = 바닥 등급) · 0원 (data/tuning.csv, 2026-11-28 PROPOSE) (Play 미확인)"),
    "교환 (list_exchange)": ("done", "대화창 [아이템교환] 줄 · 수락 → 교환 (Play 미확인). 재료 · 보상이 items.csv 에 없는 줄은 아이템 변환기 대기"),
    "평판 (reputation)": ("done", "평판 = 명예칭호: 원작 창(reputation.xml · N 키 · NPC [명예칭호]) + 서버(titles.csv 306 = 1차 64 · 목록/대기열 · 장착 능력치 · 정식/삭제 · 도감 칭호 · 미션 퍼펙트 보상칭호 rewardTitle) (Play 미확인). 목록 수 · 기한 결정 필요. 11-30 GM 칭호(원작 50216) 운영자 지급용 예외 추가 · 밤새서배포함 에 지급(DB) — 다음 클라 릴리스 때부터 보임. 관리자 [캐릭터] 명예칭호 지급 · 장착 · 해제 · 회수(접속 중 즉시 반영). NPC 원작 높이 배치(히파히파 등 29명 파묻힘 수정)"),
    "아이템 도감 (itemdic)": ("done", "제외 — 원작 클라가 열지 않는 창(EQUIP 절 확인, 원작 우선)이라 구현 안 함. 필요하면 사용자 요청 시 추가"),
    "도움말 · 가이드 (ghelp_1~21 · guide)": ("done", "OPTHELP: 원작 도움말 21쪽(ghelp_1~21 그림) · 1쪽 목차 10칸 · 이전/다음/처음 · 21쪽 확인, F1(원작 key_help) · ESC 메뉴 [키정보]로 열림, 끌어 옮긴 자리 쪽 넘김에도 유지 (Play 미확인). guide = D 안내 판(이미 사용 중, 도움말과 원작 연결 없음)"),
    "플레이어 거래 · 마켓 (deal · market*)": ("done", "대상 메뉴(오른쪽 클릭) · 거래 창(끌어 놓기 · Ctrl+클릭 대기 취소) · 마켓 4창(목록 · 구입 · 판매 현황 · 판매) · NPC [마켓]·[마켓등록] (Play 미확인). 판매 칸 3 · 필터 없음은 결정 필요(26 문서 §8)"),
    "친구 · 쪽지 · 귓속말 (addfriend · phone_message · chatwisp)": ("done", "휴대폰 창(O · 메뉴 PHONE) 친구 · 그룹 · 쪽지 탭(I) · 첨부 끌어 놓기 · 귓속말 /[ /] · 친구 접속 알림 (Play 미확인). 채팅 보기 탭 귓속말 · 크루는 아직 숨김"),
    "크루 (길드) (phone_crew* · chatguild)": ("done", "트위너 [크루창설] 4단계 · [크루정보] · 크루 탭 · 관리(진급 · 강등 · 추방 · 위임) · 초대 · /g 크루 채팅 (Play 미확인). 크루 50명 · 크루장 탈퇴 규칙 결정 필요"),
    "퀘스트 시스템": ("done", "서버(수락 · 처치/드롭/맵/조사 · 완료 · 보상 · 선택 보상 · 시간 제한 · 포기 · 휴대폰 전화 · 자동 완료) + 클라(NPC [퀘스트]/[퀘스트완료] 줄 · dlg.xml 대화 · 보상 칸 · 알림 · NPC 머리 위 표시 · D 조사) (Play 미확인 · 통합 전체 테스트 통과). NPC 이름 = npc_names.csv(번호 % 1000). 2150 보상 결정 필요"),
    "퀘스트 트리거 연출 (trigger_cfg)": ("done", "조사 지점 표시(trigger_0/2) · ready(개체 투명도 · 이펙트) · 성공(입력 잠금 · 경로 카메라 · 이펙트 · 소리 · 흔들림 · 개체 OBJ_ON) · 미션 안내 화살표 guide.xml · 가까이 간 개체 파랑 강조 · playtrans 화면 전환 4·18 · 꺼진(알파 0) 개체도 z-fighting 분리·검사 (Play 미확인 — 맵 일괄 조립 다시 필요). 건너뛰기 결정 대기(27 문서 §4·§5)"),
    "이벤트 장면 재생기 (EventScene cam*.xml)": ("done", "장면 177개 재생(배우 · 동작 · 대사 · 이펙트 · 소리 · cam 경로) · 수락/완료/조사/미션 입장 장면 연결 · 장면 몹·NPC 모델 반입 · 개발 창 GhostX/Dev/퀘스트 연출 시험 (Play 미확인). CHAINFO 외형 · 건너뛰기 결정 필요(27 문서 §5)"),
    "미션 진행 (방 이어 가기 · 입장 조건 · 결과 · 귀환)": ("done", "미션 시작(limit 퀘스트 원작대로 — 800 은 조립된 122 에서 가능) · 원작 시작 방 10010001 → 미궁 10010002 → 10010003 → 보스 방 10010004 · 클리어 = okquest 완료(없으면 보스 처치) · 미션 맵 NPC(mission_npcs.csv) · 801→802→결과 전체 흐름 테스트 통과 · 귀환 ok_map 122 (Play 미확인). 미션 점수 · 결과 EXP 결정 대기. 11-30 피드백: 클리어 후 원작 클리어 맵으로 자동 이동(미션 1·28) · 창고 갇힘 수정, 스킬 누른 방향키로 취소되던 것 수정, 시드 이름 시리얼 제거. 출구 없는 나머지 미션도 클리어 후 자동 귀환(결과 12초 · 랭킹 6초 자동 닫힘, 서버 120초 보증, 나가는 동안 몬스터·피해·입력 잠금) · 시드 이름 `비류(GX-101W)` + 말줄임 · 관리자 피드백 상태(요청/진행 중/처리 완료/거절+사유 댓글, 런처 칩, 마이그레이션 028). 오브젝트 파묻힘 재현 정보 대기. 11-30 밤: 미션 실패 뒤 메인 퀘스트 이어가기 = 진행창 원작 미션 안내 「미션! 강행돌파!」(MissionRules.GuideListed, 30 문서 §13) — 컴파일만, Play 미검증"),
    "장면 · 대화 · 진화 중 몬스터 상호작용 없음 (사용자 지정 11-30)": ("done", "서버 Player.Safe(GameWorld.SafeState.cs · C2S_SafeState 0x010F · 프로토콜 33): NPC/퀘스트 대화 세션(거리 · 180초) · 이벤트 장면(서버 계기 뒤 30초 · 3개 · 최대 77초) · 장면 잠금 · 요괴병기 진화(서버 판정 순간부터 26초) · 조사(서버) · 튜토리얼 잠금 — 몬스터 대상 · 피해 · 내 공격 없음. 표 = 27 문서. 컴파일 · Shared 117 통과, Play 미검증"),
    "미션 중 접속 끊김 → 다시 접속 (사용자 11-30 「쇼핑타운으로 감」)": ("done", "서버만(GameWorld.MissionRejoin.cs, 프로토콜 · data 변경 없음): 살아 있는 채 끊기면 5분 유예 = 같은 진행 · 방 · 끊긴 자리로 복귀(혼자면 몬스터 · 미션 시간 멈춤, 파티원 남으면 계속), 지나면 저장 맵(미션 방도 위치 저장)의 미션을 시작 맵부터(퀘스트 진행 유지 — 원작 s_02555 「끊으면 진행 자동 저장」 · 0x582). 클리어 · 실패 확정 때 나갈 맵 저장, 쓰러진 채 끊김 = 마을. 30 문서 §14. 빌드 · Shared 117 통과, Play 미검증"),
    "장비 부위 · 세트 효과": ("done", "원작 10칸 · 고정 옵션 fixattr · 세트 누적(sets.csv 158) · 반지 물방 · 목걸이 요방 · 결합 소마 · 노란 옵션 · 방어율 전투 반영 (Shared 90 · GameServer EquipTests 6 통과). 스탯 포인트 첫 5 · 레벨당 5 = 사용자 결정"),
    "캐릭터 패시브 트리": ("done", "서버 찍기 · 초기화 · 효과(물리공격 · 계열 공격 · GP 소비 · 쿨타임 · 요괴병기 경험치 · 치명 · 요력흡수) + 요괴병기 3Lv 마스터리 연결, 테스트 Shared 6 · GameServer 3 통과. 효과 1 · 4~6 · 8~10 · 12 · 13 은 그 능력치 · 전투 동작이 생기면 (29 문서 §5)"),
    "아이템 강화 · 소마 · 보석 · 교환 규칙": ("done", "서버 · 클라 연결 끝, 강화 · 증폭옥 확률 = data/tuning.csv 추천안 (2026-11-28 PROPOSE, 09-결정_적용_수치.md)"),
    "치유 NPC · 창고 · 가방 확장": ("done", "치유 · 창고 · 확장 서버 + 창 (Play 미확인). 가방 확장은 리메이크 30칸 ≥ 원작 최대 25 라 막힘 — 결정 필요"),
    "플레이어 거래 · 마켓 · 친구": ("done", "서버(거래 원자성 · 쪽지 오프라인 저장 · 마켓 계약/정산 · 크루) + 클라 창 연결 (통합 전체 테스트 통과, Play 미확인)"),
    "퀘스트 변환기 (Quest/*.xml → 퀘스트 데이터)": ("done", "gen_quests.py — 1,449개(1차 1,080 · 2차 369). 없는 보상 아이템 = 2150 의 100030304 하나(원작 중국판에도 없는 번호)"),
    "NPC · 상점 변환기": ("done", "gen_npcs.py · gen_npc_functions.py — NPC 49 · 상점 642줄, 조립된 맵 NPC 11명"),
}
# 재개(2026-11-28, rea 취소) — 이 작업자들이 다시 이어서 구현 중. 끝나면 보고대로 위 목록 · HALTED 를 고치고 여기서 뺀다
WORKER = {t: w for w, ts in {
}.items() for t in ts}
for _a in COMMON:
    for _t in _a["tasks"]:
        _h = HALTED.get(_t["t"])
        _w = WORKER.get(_t["t"])
        if _h and _w and _h[0] != "done":
            _t["s"] = "doing"
            _t["d"] = f"<b>이어서 구현 중 — 하위 작업자 {_w}. 지금까지: {_h[1].replace(' (중단)', '')}</b> " + _t["d"]
        elif _h:
            _t["s"] = _h[0]
            _t["d"] = f"<b>{_h[1]}</b> " + _t["d"]
_unknown = set(WORKER) - {t["t"] for a in COMMON for t in a["tasks"]}
if _unknown:
    raise SystemExit(f"WORKER 에 목록에 없는 작업 이름: {_unknown}")
_unknown = set(HALTED) - {t["t"] for a in COMMON for t in a["tasks"]}
if _unknown:
    raise SystemExit(f"HALTED 에 목록에 없는 작업 이름: {_unknown}")

# ---------------------------------------------------------------- 1차 / 2차 순서
def build_section(sec):
    units = []
    regs = sorted({r for (s, r) in region_maps if s == sec} | {r for (s, r) in general_quests if s == sec})
    for r in regs:
        if r == "기타 맵 (용도 확인)":
            continue
        lv = 0 if r == "쇼핑타운" else (50 if r.startswith("사막도시") else region_level[(sec, r)])
        units.append((lv, 0, r, ("region", r)))
    for k, ms in missions.items():
        if is_cn(ms["source"]) == (sec == "p2"):
            units.append((ival(ms["level"]), 1, k, ("mission", k)))
    units.sort(key=lambda u: (u[0], u[1], str(u[2])))
    areas = []
    for lv, _, _, (kind, key) in units:
        a = region_area(sec, key) if kind == "region" else mission_area(key, sec)
        if kind == "region" and lv < 999:
            a["title"] += f" · 퀘스트 Lv{lv}~"
        apply_area_status(kind, key, a)
        if a["tasks"]:
            areas.append(a)
    if (sec, "기타 맵 (용도 확인)") in region_maps:
        a = region_area(sec, "기타 맵 (용도 확인)")
        if sec == "p1" and "etc" in C7:
            a["tasks"].insert(0, C7["etc"])
        areas.append(a)
    return areas

# 1차 2단계 콘텐츠 작업자 영역 상태 (2026-11-29 C3 추가, 누구나 자기 영역 줄만 추가):
#   (종류 "region"/"mission", 지역 이름/미션 번호) → {"top": 영역 맨 위 현황 줄, "tasks": {작업 제목 앞부분: (상태, 덧붙일 설명)}}
#   맵 줄은 maps.csv(조립) · 몬스터 줄은 monsters.csv 로 자동 — 여기선 퀘스트 · 미션 진행 · 시나리오처럼 자동이 아닌 줄만.
AREA_STATUS = {
    # C3 (Lv17~24): 고스트 코퍼레이션 · 미션 7 · 8 · 9 · 10 · 11 · 12 · 던전 1004 · 1005
    ("region", "고스트 코퍼레이션"): {"top": T("C3 현황", "done", "C3(11-29 2단계): 필드 150~159 maps.csv(kind=field) · 원작 배치 215곳 spawns.csv(전부 칸 안) · map_152 z-fighting(그림자 판) 분리 규칙 보강으로 0. 남음: 155 구름다리 바닥(g_beam 판) 맵별 판단 · Play 미검증.")},
    ("mission", 8): {"top": T("C3 현황", "done", "C3(11-29 2단계): 방 8개(1004 · 1014 보스 맵 포함) · 원작 배치 141곳 · 퀘스트 158~168 정적 흐름 확인. 빙의된 세에르 원작 자리가 칸 밖 3m → 칸 끝(추정). 남음: 1004 · 80103 · 80110 바닥 몇 점 · Play 미검증."),
                     "tasks": {"퀘스트 ": ("done", "C3: 목표 · NPC · 몬스터 · 조사 지점 전부 조립된 방 안(끊긴 방 80110 · 1014 → C2 퀘스트 흐름 이동). Play 미검증."), "미션 진행": ("done", "C3: 80103 → 80109 → 1014 / 80107 → 80108 → 80104 → 1004 빙의된 세에르(okquest 168). Play 미검증.")}},
    ("mission", 1004): {"top": T("C3 현황", "done", "C3(11-29 2단계): 입구 · 북풍의 언덕(중국판 xml) · 「미궁」(map_904 판 그림만) · 원작 배치 99곳 · 퀘스트 807 · 808. Play 미검증."),
                        "tasks": {"퀘스트 ": ("done", "C3: 807 미궁 몬스터 처치 · 808 미궁의 GX-0(10040904). Play 미검증."), "미션 진행": ("done", "C3: 10040909 → 10040910 / 10040904. Play 미검증.")}},
    ("mission", 9): {"top": T("C3 현황", "done", "C3(11-29 2단계): 방 11개(1005 보스 맵 포함) · 원작 배치 393곳 · 퀘스트 184~195 정적 흐름 확인. 남음: 90155 구름다리 바닥 · Play 미검증."),
                     "tasks": {"퀘스트 ": ("done", "C3: 조사 지점 · 몬스터 · NPC 전부 조립된 방 안. Play 미검증."), "미션 진행": ("done", "C3: 90156 → 90155 → 90153 → … → 90145 → 90149 → 1005 펜리(okquest 195). Play 미검증.")}},
    ("mission", 10): {"top": T("C3 현황", "done", "C3(11-29 2단계): 방 6개(요계천랑 3 · 망자의 길 = 중국판 xml) · 원작 배치 464곳 · 퀘스트 212~215. Play 미검증."),
                      "tasks": {"퀘스트 ": ("done", "C3: 212~215 처치 목표 몬스터 전부 배치. Play 미검증."), "미션 진행": ("done", "C3: 100901 → 요계천랑 3방 / 100906 → 100903 스포커(okquest 215). Play 미검증.")}},
    ("mission", 11): {"top": T("C3 현황", "done", "C3(11-29 2단계): 방 12개(망령의 기억 = 중국판 xml · 「망령의 기억」 904 판 그림만) · 원작 배치 201곳 · 퀘스트 220~230. 남음: 110012 · 110013 바닥 · Play 미검증."),
                      "tasks": {"퀘스트 ": ("done", "C3: 목표 몬스터 · NPC · 조사 지점 전부 조립된 방 안. Play 미검증."), "미션 진행": ("done", "C3: 110323 → 110907 → 110908 → 110905 / 110906 → 110904 뮈르 / 111908 → 111904 / 110011 → 110012 → 110013(okquest 230). Play 미검증.")}},
    ("mission", 1005): {"top": T("C3 현황", "done", "C3(11-29 2단계): 입구 · 메두사의 머리(중국판 xml) · 「미궁」(map_904) · 원작 배치 101곳 · 퀘스트 810 · 811. 남음: 10050911 바닥 콜라이더 몇 점 · Play 미검증."),
                        "tasks": {"퀘스트 ": ("done", "C3: 810 처치 · 811 미궁의 펜리(10050904). Play 미검증."), "미션 진행": ("done", "C3: 10050909 → 10050911 / 10050904. Play 미검증.")}},
    ("mission", 12): {"top": T("C3 현황", "done", "C3(11-29 2단계): 방 9개(1013 보스 맵 포함) · 원작 배치 307곳 · 퀘스트 247~258. Play 미검증."),
                      "tasks": {"퀘스트 ": ("done", "C3: 목표 몬스터 · NPC · 조사 지점 전부 조립된 방 안. Play 미검증."), "미션 진행": ("done", "C3: 120161 → 121162/120160 → 120170 → 120171 → 120173 / 1013 마왕의 그림자(okquest 258). Play 미검증.")}},
    # C1 (Lv0~8): 미션 1 (튜토리얼 끝 목적지)
    ("mission", 2): {"top": T("C1 현황", "done", "C1(11-29 2단계): 맵 7개(20131 · 20132 · 20133 · 20135 · 20136 · 20137 · 1009) maps.csv(입장 위치 통일 규칙) · 원작 배치 330곳 spawns.csv(걷는 칸 안) · 퀘스트 23~32 정적 흐름 막힘 없음. C4 새 바닥 규칙 뒤 20135 · 20136 통과. Play 미검증."),
                     "tasks": {"퀘스트 ": ("done", "C1: 수락 · 완료 NPC · 처치/드롭 몬스터 전부 조립된 방 안(정적 확인). Play 미검증."), "미션 진행": ("done", "C1: 20131 → … → 1009 → okquest → 귀환. Play 미검증.")}},
    ("mission", 1003): {"top": T("C1 현황", "done", "C1(11-29 2단계): 맵 3개 maps.csv · 10030002 · 0003 = 중국판 xml(xml_source.csv) · 배치 21곳 · 퀘스트 914 · 915 정적 확인. Play 미검증."),
                        "tasks": {"퀘스트 ": ("done", "C1: 914 · 915 정적 확인. Play 미검증."), "미션 진행": ("done", "C1: 입구 → 훈련장 두 방. Play 미검증.")}},
    ("region", "쇼핑타운"): {"tasks": {"맵 126": ("done", "제외(원작 미사용) — C1 11-29: 원작 route(list_minimap_cfg) · 다른 맵 출구 · 퀘스트 activate_map · 미션 start/ok_map · NPC 배치 · 조사 지점 어디에도 126 이 없음 + 원작 모델 일부만 있음 → 안 넣음 (메인 결정)."),
                                       "맵 119": ("done", "C1 11-29: field(몬스터 0, 번호가 120 보다 작아 town 이면 기본 마을이 바뀜) 조립."),
                                       "맵 123": ("done", "C1 11-29: town 조립 · NPC 9 오버귀."),
                                       "맵 127": ("done", "C1 11-29: field 조립 · 원작 배치 58곳.")}},
    ("region", "지하수로"): {"top": T("C1 현황", "done", "C1(11-29 2단계): 131 · 132 · 133 field 조립 · 원작 배치 234곳 · map_batch 통과/경고. 남음: Play 미검증.")},
    ("mission", 1): {"top": T("C1 현황", "done", "C1(11-29 2단계): 맵 7개(10122 · 10121 · 10120 · 10127 · 1006 · 10128 · 10129) maps.csv · 원작 배치 114곳 spawns.csv(걷는 칸 안 114/114) · map_batch 실패 0 · 튜토리얼 끝 → 10122 입장 · 퀘스트 1→2→4→5→6→7→8→9→10 정적 흐름 확인(수락/완료 NPC 전부 조립된 방 · 처치/드롭 몬스터 배치 있음 · 5 조사 지점 10120 · 10 = 1006 처치). Play 미검증."),
                     "tasks": {"퀘스트 ": ("done", "C1: 정적 흐름 확인(막힘 없음). Play 미검증."), "미션 진행": ("done", "C1: 10122 → … → 1006 우크 → 결과 → 귀환. Play 미검증.")}},
    ("mission", 7): {"top": T("C3 현황", "done", "C3(11-29 2단계): 맵 8개 maps.csv · 원작 배치 231곳 spawns.csv · 퀘스트 134~142 정적 흐름 확인 · 미션 방 4xxx 출구가 시티맵을 열던 클라 막힘 고침 · map_batch 8/8 통과. Play 미검증."),
                     "tasks": {"퀘스트 ": ("done", "C3: 조립된 맵 안에서 목표 · NPC · 몬스터 전부 있음(139 완료 NPC 70145 = C2 퀘스트 흐름 이동). Play 미검증."),
                               "미션 진행": ("done", "C3: 시작 70133 → 70157 → 70151 → 1012/70152 → 70154 · 70145 → 71151 GX-0(okquest 142). Play 미검증.")}},
    # C4 (Lv25~30): GX 크루져 · 던전 1009 · 미션 13 · 극장 · 던전 1006 · 미션 14 · 15 · 던전 1010 · 빼마사원 · 던전 1007 · 1008
    ("region", "GX 크루져"): {"top": T("C4 현황", "done", "C4(11-29 2단계): 175~179 field · 180 town · 원작 배치 85곳. 일반 퀘스트 5개 흐름은 Play 로 확인. Play 미검증.")},
    ("mission", 1009): {"top": T("C4 현황", "done", "C4(11-29 2단계): 입구 · 수수께끼(중국판 xml) · 「미궁」 904(판 그림만) · 원작 배치 102곳 · 퀘스트 816 · 817(미궁의 Mr.임두, okquest). Play 미검증.")},
    ("mission", 13): {"top": T("C4 현황", "done", "C4(11-29 2단계): 방 10개 · 원작 배치 236곳 · 퀘스트 279~284 정적 흐름(목표 몬스터 · NPC 전부 조립된 방). 남음: 130135/130136 물가 · 130146 면 없는 몇 점. Play 미검증.")},
    ("region", "극장"): {"top": T("C4 현황", "done", "C4(11-29 2단계): 192 · 193 · 197 · 198 · 202 · 203 field · 190 · 191 · 196 · 201 town · 원작 배치 218곳(203 단 위 12곳 칸 끝으로 — 추정). keepout 높이 규칙으로 190 · 198 걷기 가능. Play 미검증.")},
    ("mission", 1006): {"top": T("C4 현황", "done", "C4(11-29 2단계): 입구 · 사이클론(중국판 xml) · 「미궁」 904 · 원작 배치 97곳 · 퀘스트 813 · 814. Play 미검증.")},
    ("mission", 14): {"top": T("C4 현황", "done", "C4(11-29 2단계): 방 10개(1015 · 1016 보스 맵) · 원작 배치 255곳 · 퀘스트 294~304 · 다중 보스(아스타로 · 하이잭 → 플리전드 okquest 304) 판정. Play 미검증.")},
    ("mission", 15): {"top": T("C4 현황", "done", "C4(11-29 2단계): 방 12개 · 원작 배치 292곳 · 퀘스트 320~329 · 다중 보스(첫 유클라이 → 151196 유클라이 okquest 329). Play 미검증.")},
    ("mission", 1010): {"top": T("C4 현황", "done", "C4(11-29 2단계): 입구 · 소용돌이(중국판 xml) · 「미궁」 904 · 원작 배치 131곳 · 퀘스트 819 · 820. Play 미검증.")},
    ("region", "빼마사원"): {"top": T("C4 현황", "done", "C4(11-29 2단계): 마을 210~213 · 236 town(NPC 9명 자동) · 필드 214~219 · 원작 배치 248곳. 일반 퀘스트 수백 개는 Play 로 확인. Play 미검증.")},
    ("mission", 1007): {"top": T("C4 현황", "done", "C4(11-29 2단계): 방 5개(13/14 중국판 xml · 「미궁」 904) · 원작 배치 289곳 · 퀘스트 357~360(끊긴 방 10070914 = C2 퀘스트 흐름 이동). Play 미검증.")},
    ("mission", 1008): {"top": T("C4 현황", "done", "C4(11-29 2단계): 방 6개(16/17 중국판 xml · 「미궁」 904) · 원작 배치 313곳 · 퀘스트 361~364. Play 미검증.")},
    # C2 (Lv10~15): 던전 1001 · 알섬호수 · 미션 4 · 5 · 던전 1002 홍염 · 미션 6
    ("mission", 1001): {"top": T("C2 현황", "done", "C2(11-29 밤, 2단계): 입구 · 미궁 · 비샤포 · 보스 방 4방 조립(MAPUI) + 아스타로 10010065 원작 배치(메인 결정 2) + 미궁 끝 문 = 규칙 출구(seq 다음 방). 퀘스트 800 → 801 → 802 → 결과 → 122 흐름은 MissionTests 로 확인. Play 미확인."),
                        "tasks": {"퀘스트 ": ("done", "C2: 800(루나의 방) · 801 · 802 서버 흐름 확인 (MissionTests)."),
                                  "미션 진행 · 결과": ("done", "C2: 입구 → 미궁 → 비샤포 → 보스 방 → 802(휴대폰 완료) = 클리어 → 결과 → ok_map 122 (MissionTests).")}},
    ("region", "알섬호수"): {"top": T("C2 현황", "done", "C2(11-29 밤): 필드 160~165 maps.csv kind=field + 원작 배치 141곳(spawns, respawn 원작) · map_batch 실패 0. 164 · 165 밤 몬스터 121~123 은 원작 모델 파일 없음(결정 필요). NPC 원작 배치 없음. Play 미확인.")},
    ("region", "마천루 거리"): {"top": T("C2 현황", "done", "C2(11-29 밤, C1 영역 나눔): 135~137 · 144~149 field 9맵 + 원작 배치 465곳(respawn 원작) · 시티맵 마천루 거리(144) 열림. 지역 퀘스트 = 기지 · 루나의 방 등 조립된 NPC 가 주고 목표 몬스터 다 있음(의료실 123 NPC 9 퀘스트는 123 미조립 — C1 쇼핑타운). map_batch: 135 · 136 · 146 · 148 · 149 바닥 콜라이더 빠짐 일부(C4 공통 규칙 처리 중). Play 미확인.")},
    ("region", "시민의 숲"): {"top": T("C2 현황", "done", "C2(11-29 밤, C1 영역 나눔): 140 야외공연장 town(노인 15) · 141~143 field + 원작 배치 59곳 · 시티맵 시민의 숲(141) 열림. 퀘스트 33 · 36 · 37 · 57 · 76 · 99 · 918 수락/완료 NPC 전부 조립된 맵, 목표 몬스터 있음. map_batch 실패 0. Play 미확인.")},
    ("mission", 4): {"top": T("C2 현황", "done", "C2(11-29 밤): 7방 조립 · 원작 배치 85곳 · 출구(route + 규칙) · 퀘스트 64~72 흐름 모의 막힘 없음(72 = 1007 에서 달성 → 40143 완료 NPC 쪽, 보스 둘 = C4 다중 보스 규칙). map_batch: 40143 바닥 −41mm 한 점(결정 필요). Play 미확인."),
                     "tasks": {"퀘스트 ": ("done", "C2: 서버 흐름 모의(c2/sim.py) — 막힘 없음."), "미션 진행 · 결과": ("done", "C2: 시작 40140 → … → 보스 1007 → okquest 72 → ok_map 122.")}},
    ("mission", 5): {"top": T("C2 현황", "done", "C2(11-29 밤): 7방 조립 · 원작 배치 121곳 · 퀘스트 91~98 모의 막힘 없음. map_batch: 50101 · 50103 · 51103 · 1002 바닥 콜라이더 빠짐 일부(C4 새 규칙 뒤 남은 것 — 결정 필요). Play 미확인."),
                     "tasks": {"퀘스트 ": ("done", "C2: 서버 흐름 모의 — 막힘 없음."), "미션 진행 · 결과": ("done", "C2: 50101 → … → 험비 1002 → okquest 98 → ok_map 122.")}},
    ("mission", 1002): {"top": T("C2 현황", "done", "C2(11-29 밤): 4방 조립(10020002~0004 중국판 xml) · 원작 배치 173곳(보스 방 뮈르 + 험비 30초) · 미궁 끝 문 = 규칙 출구. 퀘스트 803(루나) → 804 → 805 → ok_map 122. Play 미확인."),
                        "tasks": {"퀘스트 ": ("done", "C2: 1001 과 같은 흐름."), "미션 진행 · 결과": ("done", "C2: 입구 → 미궁 → 비샤포 → 보스 방 → 805 → 결과 → 122.")}},
    ("mission", 6): {"top": T("C2 현황", "done", "C2(11-29 밤): 8방 조립 · 원작 배치 248곳 · 1011(출구 없음) → 60110 = 퀘스트 120 달성 때 흐름 이동, 1003 → 60110 = 규칙 출구. 퀘스트 112~122 모의 막힘 없음. map_batch: 60101 · 60103 · 60110 바닥 콜라이더 빠짐 일부(결정 필요). Play 미확인."),
                     "tasks": {"퀘스트 ": ("done", "C2: 서버 흐름 모의 — 막힘 없음."), "미션 진행 · 결과": ("done", "C2: 60133 → … → 1011 → (흐름 이동) 60110 → 세에르 1003 → okquest 122 → ok_map 122.")}},
    # C6 (Lv41~50): 던전 1014 · 미션 23 · 던전 1015 · 미션 24 · 25 · 26 · 던전 1016 · 미션 27 · 28 · 29 · 요계섬
    # C6 공통 설명: 방 전부 maps.csv + walk json · 원작 배치 spawns.csv(respawn 원작) · 막다른/미궁 방 = C2 퀘스트 흐름 이동. Play 미검증
    ("mission", 1014): {"top": T("C6 현황", "done", "C6(11-29 2단계): 방 3 조립 · 배치 95(925 = 중국판 xml) · 830(쇼핑타운 히파히파) → 831 → 925 달성 시 입구로 이동 → 832 보스 915. 바닥 검사는 HANDOFF C6 절. Play 미검증."),
                         "tasks": {"퀘스트": ("done", "C6: 흐름 막힘 없음(서버 규칙 · Play 미검증)"), "미션 진행": ("done", "C6: 조립 · 배치 끝, Play 미검증")}},
    ("mission", 23): {"top": T("C6 현황", "done", "C6(11-29 2단계): 방 13 조립 · 배치 164 · 654(루나 → 트위너) → 655~667, 233325/230327 달성 시 기지로 이동, 보스 제니아 = 230120. Play 미검증."),
                       "tasks": {"퀘스트": ("done", "C6: 흐름 막힘 없음(Play 미검증)"), "미션 진행": ("done", "C6: Play 미검증")}},
    ("mission", 1015): {"top": T("C6 현황", "done", "C6(11-29 2단계): 방 3 · 배치 95(926 = 중국판 xml) · 833(히파히파) → 834 → 835 보스 915. Play 미검증."),
                         "tasks": {"퀘스트": ("done", "C6: Play 미검증"), "미션 진행": ("done", "C6: Play 미검증")}},
    ("mission", 24): {"top": T("C6 현황", "done", "C6(11-29 2단계): 방 10 · 배치 200. 입장 조건 732(꾼상 210 → 루나 212) = C4 빼마 마을 조립으로 받을 수 있음. 240240 → 240237 = C2 퀘스트 흐름 이동. Play 미검증."), "tasks": {"퀘스트": ("done", "C6: Play 미검증"), "미션 진행": ("done", "C6: Play 미검증")}},
    ("mission", 25): {"top": T("C6 현황", "done", "C6(11-29 2단계): 방 12 · 배치 188. 입장 조건 756(루나 212). Play 미검증."), "tasks": {"퀘스트": ("done", "C6: Play 미검증"), "미션 진행": ("done", "C6: Play 미검증")}},
    ("mission", 26): {"top": T("C6 현황", "done", "C6(11-29 2단계): 방 10 · 배치 154. Play 미검증."), "tasks": {"퀘스트": ("done", "C6: Play 미검증"), "미션 진행": ("done", "C6: Play 미검증")}},
    ("mission", 1016): {"top": T("C6 현황", "done", "C6(11-29 2단계): 방 3 · 배치 76 · 입장 조건 836(셰랍 213) 받을 수 있음. 몬스터 진 아후라 · 진 나무아 = 기본 몬스터 모델 m00095 · m00089(C7, 추정) · 입구 927 z-fighting 0 · 바닥 통과(C4 새 규칙). Play 미검증."),
                        "tasks": {"퀘스트": ("done", "C6: 837 · 838 흐름 막힘 없음(Play 미검증)"), "미션 진행": ("done", "C6: Play 미검증")}},
    ("mission", 27): {"top": T("C6 현황", "done", "C6(11-29 2단계): 방 13(보스 1019 포함) · 배치 169. Play 미검증."), "tasks": {"퀘스트": ("done", "C6: Play 미검증"), "미션 진행": ("done", "C6: Play 미검증")}},
    ("mission", 28): {"top": T("C6 현황", "done", "C6(11-29 2단계): 방 9(보스 1020) · 배치 162(베일 원작 자리 칸 밖 2m → 칸 끝, 추정). 눈 지형 바닥 실패(HANDOFF). Play 미검증."), "tasks": {"퀘스트": ("done", "C6: Play 미검증"), "미션 진행": ("done", "C6: Play 미검증")}},
    ("mission", 29): {"top": T("C6 현황", "done", "C6(11-29 2단계): 방 13(보스 1021) · 배치 219. 눈 지형 바닥 실패(HANDOFF). Play 미검증."), "tasks": {"퀘스트": ("done", "C6: Play 미검증"), "미션 진행": ("done", "C6: Play 미검증")}},
    ("region", "요계섬"): {"top": T("C6 현황", "done", "C6(11-29 2단계): 맵 700~704 field · 비샤포 16 = 700(fieldquest.xml 확인, 좌표 추정) · 몬스터 292곳 추정(한국판 전용 Lv51~55) · 1248 조사 지점 701 추정(메인 결정) · 1247→1248→1249 서버 흐름 테스트 통과. Play 미검증. 보스 135~141 · PvP 없음."),
                         "tasks": {"비샤포": ("done", "C6: 700 (추정 좌표)")}},
    # C5 (Lv31~40): 빼마거리 · 미션 16 · 던전 1011 · 미션 17 · 수련의 방 · 던전 1012 · 남겔고성 · 미션 18 · 던전 1013 · 미션 19 · 히말라야 · 미션 20 · 21 · 22
    **{("mission", _k): {"top": T("C5 현황", "done", f"C5(11-29 2단계): 방 전부 maps.csv · 원작 배치 전부 spawns.csv(배치별 리스폰) · 걷는 칸 검사 통과 · 퀘스트 목표 몹 · NPC · 맵 정적 확인. Play 미검증.{_n}"),
                          "tasks": {"퀘스트 ": ("done", "C5: 목표 몬스터 · 대화 NPC · 조사 지점이 조립된 방에 다 있음(정적 확인). Play 미검증."),
                                    "미션 진행": ("done", "C5: 시작 방 → 출구/퀘스트 흐름 이동(C2) → 보스 → okquest → ok_map. Play 미검증.")}}
       for _k, _n in {16: " 보스 피망치 로기통 160116 = 원작 모델 파일 없음(캡슐) — 결정 필요.", 17: "", 18: " 181226 · 181225 = map_226 · 225.xml 대체.", 19: "",
                      20: " 200230 = 원작 route 로 안 닿음 → 521 달성 때 C2 퀘스트 흐름 이동.",
                      21: " 558 완료 · 559 수락 NPC 212011(루나) = 원작 배치표에 없음 → 메인 결정으로 211145 루나 자리(−78, −41.7)에 추가(추정, gen_mission_npcs) · 558 → 흐름 이동 → 559 수락 MissionTests 확인.",
                      22: " 220167 · 220171 · 220190 = route 로 안 닿음 → 587 · 591 달성 때 C2 퀘스트 흐름 이동.",
                      1011: " 사냥 방 10110921 = 중국판 xml. 「미궁」 보스 방 10110904 = 판 그림 맵(map_904).",
                      1012: " 사냥 방 10120922 = 중국판 xml. 「미궁」 보스 방 10120904 = 판 그림 맵(map_904).",
                      1013: " 사냥 방 10130924 = 중국판 xml. 「미궁」 보스 방 10130904 = 판 그림 맵(map_904)."}.items()},
    **{("region", _r): {"top": T("C5 현황", "done", f"C5(11-29 2단계): 필드 맵(kind=field) 전부 maps.csv · 원작 배치 전부 spawns.csv(배치별 리스폰) · 걷는 칸 검사 통과. 이 지역 퀘스트 수락/완료 NPC 대부분은 빼마사원 210~213(C4 영역) — 그쪽 조립 뒤 흐름 이어짐. Play 미검증.{_n}")}
       for _r, _n in {"빼마거리": " 241 비밀통로1 → C7 238 · 239 로 이어짐. 221 나무 한 점 바닥 차이(+0.3m).",
                      "수련의 방": " 181 입구 NPC 30 · 수련 퀘스트 1001~1007 = 맵 182~188 처치 목표.",
                      "남겔고성": " 226 · 228 · 231 = 돌 · 벽 몇 점 바닥 차이(맵별 판단 남음).",
                      "히말라야": " 233 · 245 · 246 눈 지형 바닥 0.5m 차이 · 콜라이더 없는 점(C4 남은 31맵 — 결정 필요), 232 몇 점.",
                      "한강": " (메인 추가 배정 — C1 영역 나눔) 170~174 map_batch 통과. 퀘스트 232(블러디 탕 ×18 @170 · 174) · 52(30170 → 루나의 방)."}.items()},
    ("mission", 3): {"top": T("C5 현황", "done", "C5(11-29 2단계, 메인 추가 배정 — C1 영역 나눔): 7방(30141 · 30142 · 30143 · 30170 · 30171 · 30174 · 보스 맵 1010) maps.csv · 원작 배치 전부 spawns.csv · map_batch 실패 0 · 걷는 칸 검사 통과. 퀘스트 41~51 목표 몹 · NPC · 조사 지점 정적 확인, 출구로 다 닿음. Play 미검증."),
                     "tasks": {"퀘스트 ": ("done", "C5: 41 히파히파 → 42~45 트위너(30142) → 46~50 루나(30170) · 노인(30171) → 51 유람선 1010 보스(okquest). 정적 확인, Play 미검증."),
                               "미션 진행": ("done", "C5: 30141 히파히파 앞 시작 → 30142 → 30143 → 30170 → 30171/30174 → 1010 → 결과 → 121 귀환. Play 미검증.")}},
}

# 메인 11-29 현행화: 작업자 최종 보고를 기존 줄에 덧붙임(현황 줄은 그대로, 작업 줄만 추가)
def _add_tasks(key, tasks):
    AREA_STATUS.setdefault(key, {}).setdefault("tasks", {}).update(tasks)
for _k in (1009, 13, 1006, 14, 15, 1010, 1007, 1008):   # C4: 미션 흐름 정적 확인 · 다중 보스 판정(GameWorld.MissionBoss)
    _add_tasks(("mission", _k), {"퀘스트 ": ("done", "C4: 목표 몬스터 · NPC 전부 조립된 방 안(정적 확인). Play 미검증."),
                                  "미션 진행": ("done", "C4: 시작 → 방 이어 가기(출구 · C2 흐름 이동) → 보스(다중 보스 = okquest 기준) → 결과 → 귀환. Play 미검증.")})
_add_tasks(("mission", 1), {"보스 침입자 우크": ("done", "제외(원작 흐름 밖) — 메인 11-29: 원작 배치표에 우크 10097 은 1106 중국판 창고에만 있음. 1106 은 미션 1 출구로 닿지 않아 뺀 맵이고, 마지막 퀘스트 10 목표는 1006 의 침입자 베미 · 잭 · 불꽃의 잭.")})
_add_tasks(("mission", 23), {"보스 제니아": ("done", "메인 11-29: 원작 배치표의 제니아는 230110(230120 방) — 배치됨. 이 줄의 다른 번호 제니아는 원작 배치 없음.")})
_add_tasks(("region", "쇼핑타운"), {"맵 1001": ("done", "FIN-A 11-29: 조립 끝(퀘스트 108 맵 — 121 기지 문에서 퀘스트 진행 중일 때 들어감). Play 미검증.")})
# FIN-A 11-29: 미션 몬스터 젠 — 빠진 몬스터는 원작 배치표(중국판 list_mapmoblist)에 아예 없음 · 퀘스트 목표 아님(list_mob · 드롭 표에만 이름) → 원작 미사용
for _k, _why in ((4, "홀린 뱀피 40025 · 홀린 드라크 40031"), (20, "변이 지아기언 200042 · 변이 지아브 200057"), (26, "암석 타리아 260047 · 암석 아후라 260095")):
    _add_tasks(("mission", _k), {"몬스터 젠": ("done", f"FIN-A 11-29: 나머지는 조립된 방 원작 배치대로 서 있음. 빠진 {_why} = 원작 list_mapmoblist(중국판) 배치 0 · 한국판/중국판 퀘스트 목표 0 · 이벤트 장면 0(한국판 · 중국판 list_mob 과 드롭 표에만 있음) → 원작에서도 나오지 않는 몬스터라 배치 안 함.")})
_add_tasks(("region", "쇼핑타운"), {"의류 상인 퀘스트 19개": ("done","FIN-A 11-29: 정적 검사 막힘 0(Q76 · Q110 강남역 FIN-B · Q82 창고 1008 FIN-A). Q841 · Q1988 「크리스마스 트리를 밝혀라」 = 한국판 시즌 이벤트, 조사 지점 code 0 의 원작 위치 자료 없음(list_maptriggerlist · 맵 xml 에 트리 없음) — 원작 서버 이벤트라 깰 수 없음(원작 자료 없음). Play 미검증.")})

def apply_area_status(kind, key, a):
    st = AREA_STATUS.get((kind, key))
    # 메인 11-29: 미션 퀘스트 줄은 정적 검사 막힘이 있으면 작업자 상태와 상관없이 todo (아래 return 전에도 적용)
    def _enforce():
        for t in a["tasks"]:
            blk = t.pop("_blk", None)
            if blk:
                t["s"] = "todo"
                t["d"] = "<b>막힘 — " + " · ".join(f"Q{i} {E(b)}" for i, b in blk[:12]) + (f" 외 {len(blk) - 12}" if len(blk) > 12 else "") + ".</b> " + t["d"]
    if not st:
        _enforce()
        return
    for t in a["tasks"]:
        for pre, (s, note) in st.get("tasks", {}).items():
            if t["t"].startswith(pre):
                t["s"] = s
                if note:
                    t["d"] = f"<b>{E(note)}</b> " + t["d"]
    _enforce()
    if "top" in st:
        a["tasks"].insert(0, st["top"])

# C7(2026-11-29 1차 2단계 콘텐츠 작업자 C7): 기타 맵 · 섬 · 필드 몬스터 · 요괴병기 한국판 — 영역 맨 위 현황 줄
C7 = {
    "etc": T("C7 현황 · 기타 맵 용도 확인", "done", "C7(11-29 2단계): 용도 확인 끝(C7 문서 §3 — 원작 출구 · route 로 들어오는 곳 전수). 11~14 = 튜토리얼(C1). 238 비밀통로2 · 239 비밀통로3 = 241 비밀통로1(빼마거리)에서 이어지는 필드 → maps.csv field + 원작 배치 43곳(map_batch 경고만 · 칸 밖 0). 102(xml 없음) · 104 · 167 = 원작에 들어오는 출구 없음 → 안 넣음. 240 회관 내부(메라 보스 1곳) = 출구 없음 → 보류(결정 필요). Play 미확인."),
    "field": T("C7 현황 · 필드 몬스터", "done", "C7(11-29 2단계): spawns.csv 배치별 리스폰 열 respawn(원작 mobregentime ÷ 1000, 빈 칸 · 생략 = 몬스터 최빈값) — Shared 로더 · 서버 KillMonster. 원작 필드 배치 몬스터 150종 모두 monsters.csv 에 있음. 모델 파일 없던 몬스터 140종 중 138종 = 접두(진 · 밤 · 수련의 · 미궁의) 뗀 기본 몬스터 모델(원작 모델 번호는 서버가 보냄 — 클라 표 없음 확인, 추정 · 원작 아이콘 모두 같음, gen_monsters --models-only), 짝 없음 2(피망치 로기통 · 잃어버린 슬라임 — 클라 Error 로그). 공격 순서 없음 24종 → FIN-B 11-29 끝: 원작 모델 → 동작 대응표 mobsmdtosap.xml(중국판 exe 0x517a1a — 표에 있으면 그 sap) 로 66모델 공격 순서 추가(gen_monster_attacks), 원작 sap 에 공격 동작이 아예 없는 5모델(수레바퀴 m00083 · m00118 · m00119, 빼마 대포 m00117, 피망치 로기통 m00116)은 행 없음이 원작 그대로. 지역 필드 배치는 각 지역 담당."),
    "arm": T("C7 현황 · 요괴병기 한국판 37종", "done", "C7(11-29 2단계): 37종 items(gen_items KEEP) · 스킬 슬롯 221 · 새 스킬 9(식신:아귀 W_SCALE2 · 식신:백귀소환 W_SCALE = 중국판 exe 0x424c49, 유탄포 · 굉뢰 · 용권풍 트리 전용에서 이동, 절대중력결계 · 붉은혜성 = 동작 없는 공격 스킬 — 원작 특수 연출 91002/91001 이펙트 2개 + 소리, X 키, 원형 5m · 타격 시각 원작 숫자 없음(즉시 1회 추정)) · 레벨/진화 37 · 생성 37 · 합성 +31. 획득 = 원작 경로 그대로(시드 BP상점 · 드랍 · 퀘스트 보상 · NPC 교환 · 미션 보상 화이트타이거 · 진화 · 합성 — 데이터 이미 연결). check_arm_assets 불일치 0 · DataTool 검증 통과. Unity 무기 모델 반입 필요(glb 70), Play 미확인."),
}

p1 = build_section("p1")
for _a in p1:   # C1 11-29: 사용자 최우선 지시 — 쇼핑타운 권역 맨 앞에
    if _a["title"].startswith("쇼핑타운 권역"):
        _a["tasks"].insert(0, T("튜토리얼 · 시작 스토리 (사용자 지시 — 2단계 최우선)", "done", "C1 11-29 밤(2단계): 문서 11 + 구현 완료 (Play 미검증). 새 캐릭터 시작 맵 11 → 14 요괴병기 고르기(비류 · 모비딕 · 용아) → 11 → 12 Tab · A 몬스터 62 ×20 → 13 옥상 → 장면 es5 → 미션 1 시작 방 10122. 원작 중국판 exe 이벤트 표 0x885258 그대로(서버 GameWorld.Tutorial · 클라 TownController.Tutorial · Shared TutorialRules). 메인 결정 반영: 원작 사다리 구현(개체 131 · exe 0x422be0) · 안내 3~5 = 중국판 tyro.png 옮김 · 사이렌 · 헬기 반복. 남음: 맵 12 · 13 바닥 2mm(C4) · 오르기 속도 3.0 추정. HANDOFF C1 절."))
p1.append({"title": "섬 · 요괴왕의 탑 (사용자 결정 2026-11-28: 1차)", "tasks": [
    T("월드맵 섬(WORLD3) 이동 · 도착 맵", "done", "C7(11-29 2단계): 도착 맵 = 700 요계섬입구(CityZones.WorldArrival, 추정 — 클라 자료 중 유일한 섬 7xx), 요계섬 700~704 는 C6 이 field 로 넣음 → 월드맵 섬 단추 열림(조립 규칙). ExitTests 의 '섬 아직 조립 안 됨' 확인 줄 정리. C7 문서 §2. Play 미확인."),
    T("요괴왕의 탑", "done", "C7(11-29 2단계): 원작에서도 열리지 않은 콘텐츠 — 퀘스트 910 완료 대사 「아직 요괴왕의 탑은 열리지 않은 것 같지만요…」(중국판 같은 문장), 탑 맵 · 층 자료 클라에 없음, 타워키퍼 다이나미스 배치 없음 → 넣지 않음 · 시티맵 탑 단추 숨김 유지(원작 그대로). C7 문서 §2.")]})
# FIN-B 11-29: 강남역 필드 — 원작 시티맵 zone_seoul FIELD4 「강남역」(→ 101). master mission_name 이 중국판 미션 1204 「지하철역사」와 같아 위 분류에서 2차 미션 맵으로 묶였던 1차 필드
p1.append({"title": "강남역 · 지하철 역사 (시티맵 필드, 공통)", "tasks": [T("FIN-B 현황", "done", "FIN-B(11-29): 101 지하철 역사 → 103 승강장 → 107 · 108 객실 field 조립(maps.csv) + 원작 배치 86곳(spawns.csv, respawn 20 · 걷는 칸 86/86). 시티맵 강남역 단추 = 조립 규칙으로 열림. 109 · 111 지옥객실 = 들어오는 route 없음 → 제외. map_batch: 101 · 103 = 같은 판 미션 방(50101 · 50103)과 같은 C4 바닥 결과(콜라이더 없는 점 672 · 6), 107 통과, 108 경고. Play 미검증.")]
           + [map_task(mapsrc[_i]) for _i in (101, 103, 107, 108, 109, 111) if _i in mapsrc]})
p1.append({"title": "필드 몬스터 (공통 + 한국판, 미션 밖)", "tasks": [C7["field"]] + field_mob_area("p1")})
p1.append({"title": "요괴병기 한국판 (공통 + 한국판)", "tasks": [C7["arm"]] + weapon_area("KR")})
p1.append({"title": "1차 통합 검증", "tasks": [
    T("Play 확인 (사용자 몫 — 남은 일에서 뺌, 11-29 사용자 지시)", "done", "Lv1 → 49 통으로 플레이 · 여러 명 동시 플레이(배포 뒤) · 거기서 나온 버그 수정은 사용자 Play 피드백으로 진행. 데이터로 확인 가능한 막힘은 각 영역 퀘스트 줄의 정적 검사로 표시.")]})
# 3단계 배포 (사용자 계획 2026-11-29): 배포 = 서버 배포 + 사용자 공급(설치 exe). 가입 · 로그인 = 런처 창(사용자 선택).
DEPLOY_STATUS = {   # 작업 제목 → (상태, 설명) — 작업자는 자기 줄만 고침
    "전시 홈페이지": ("done", "WEB(11-29): 런처 안 전시 페이지 데이터 + README = 런처 다운로드. launcher/GhostX.Launcher/Showcase/showcase.json(대문 문구 · 원작과 다른 점 · 1차/2차 · 합성 45 · 생성 101 · 스토리 5장, 그림은 docs/showcase/ 경로 — 형식 HANDOFF WEB 절, UI 는 LAUNCH) ← tools/site/gen_showcase.py, 그림(런처 대문 키 아트 · 타일 · README 배너 · 버튼) ← tools/site/render_banners.py. README = 배너 + [런처 다운로드] + 3줄 설치. 사용자: 원작 그림 커밋 여부 · 친구 리포 초대."),
    "런처 · 설치 exe": ("done", "LAUNCH(11-29 최종 설계): 받는 파일 = GhostXLauncher.exe 하나 — 첫 실행 자기 설치(%LOCALAPPDATA%\\Programs\\GhostX · 바로가기 · 앱 및 기능 제거 --uninstall, 설치 프로그램 프로젝트 삭제 · ghostx:// 뺌) · 왼쪽 전시(홈 · 원작과 다른 점 · 요괴병기 합성표 검색/계열 필터/합성·생성 · 스토리, WEB showcase.json) · 로그인/가입 → 게임 받기/업데이트(game_manifest.json · 1.9GB 조각 · 이어받기 · SHA256, 출처 gameSource = 3-1 로컬 build/dist · 3-3 GitHub Releases) → 게임 시작(--gx-token -api). Unity 메뉴 GhostX/Build/Windows 배포 빌드 · tools/dist/make_release.ps1 · publish_release.ps1(메인이 실행). 빌드 오류 0, scratch 무인 설치 · 게임 받기(로컬 · HTTP · 이어받기 · 해시 불일치 재받기) · 제거 OK. 미검증: 실제 Unity 빌드 · 로그인 뒤 받기 화면 · 등록/바로가기."),
    "홈페이지 · 런처로 게임 업데이트": ("done", "LAUNCH(11-29): 런처가 켤 때 GitHub releases/latest/download/release.json 확인 → 새 런처면 받기(SHA256) → 실행 중 exe 이름 바꿔 교체 → 다시 열림(설치 폴더 · 바로가기 · 제거 항목 · 로그인 유지 그대로) → 로그인 뒤 같은 릴리스 game_manifest.json 으로 게임 조각 받기. 서버 먼저/게임 먼저 배포 둘 다 안내(서버 프로토콜 ≠ 게임 → 시작 막고 [다시 확인]). 받기 실패는 HTTP 404(안 올림 · 비공개 레포)/403 이유 표시. 사용자 배포 명령 하나 tools/dist/release.ps1(빌드 번호 → make_release -Source github → publish_release, 서버 배포는 3-3 자리 · 운영 API = release.config.json apiBase, 비면 멈춤). 가짜 GitHub(로컬 http) 시험: 404 이유 · 게임 A → 런처 901→902 자기 업데이트 → 다시 실행 → 게임 B → 최신 확인 OK. 미검증: 실제 GitHub 업로드(실행 안 함) · 창 화면 업데이트 띠."),
}
DEPLOY_STATUS.update({   # DEPLOY(11-30) — 3-3 클라우드 서버 배포
    "Oracle 인스턴스 · 도메인": ("done", "DEPLOY(11-30): VM ghostx-server 오사카 A1 2 OCPU/12GB · Ubuntu 24.04.5 aarch64 · 고정 IP 129.225.183.134 · 디스크 96G 중 5% · 메모리 10G 여유. 도메인 = 129-225-183-134.sslip.io(가입 없음, DNS 확인) — Caddy 2.11 로 Let's Encrypt 인증서 발급 확인(https → API, 80 → 443)."),
    "VM 설치 (MySQL · Redis · API · 게임 · 관리자 · Caddy · 방화벽)": ("doing", "DEPLOY(11-30) 1단계 끝: MySQL · Redis(11-29, 건드리지 않음) · Caddy 적용(API + admin.도메인 허용 IP 만 · 나머지 403, 인증서 둘 다) · docker-buildx · git · iptables 80/443/7777(rules.v4 영구, 22 외 REJECT 유지) · docker.io/containerd/runc hold · rpcbind 끔 · journald 상한 · /opt/ghostx/app clone · gx-deploy/gx-setup 설치 · app.env(InitSecrets, 관리자 첫 비밀번호 = 로컬 값 일치). game · api · admin · adminweb 이미지 VM arm64 빌드 시험 성공(기동 안 함). DB = 개발도 운영 ghostx 직접(사용자 결정). 2단계 남음: 첫 배포 → admin 1건 확인."),
    "운영 기본 (백업 · 로그 · 자동 재시작)": ("doing", "DEPLOY(11-30): 일일 mysqldump(11-29 cron 05:00 · 7일) + 배포 전 백업(predeploy 10개) · docker 로그 10MB×5 · journald 500MB · restart unless-stopped · 실패 시 이전 릴리스로 되돌림. 남음: 복구 시험 · Object Storage 복사(선택)."),
    "CI/CD (GitHub Actions 또는 로컬 스크립트 → 오라클)": ("doing", "DEPLOY(11-30) 1단계 끝: 로컬 스크립트 CI/CD(VM 22 가 집 IP 전용이라 Actions 안 씀) — deploy/deploy-server.ps1 -Ref main|태그 → VM gx-deploy(fetch · 빌드 · 백업 · 교체 · /health · 7777 · 되돌림). release.ps1 -Version(SemVer 필수, '-' → Pre-release) ④ 에 연결, 런처 SemVer 비교 · 사전 릴리스 찾기. 2단계: 메인 커밋 · push 뒤 실제 배포."),
})
def _ds(t, default_s, default_d):
    s, d = DEPLOY_STATUS.get(t, (default_s, default_d))
    return T(t, s, d)
p1.append({"title": "3-1 내부테스트 (서버 배포 없이 로컬)", "tasks": [
    _ds("전시 홈페이지", "todo", "index.html — 원작과 다른 점 · 요괴병기 합성표 · 대략적 스토리 · 게임 시작/다운로드 버튼."),
    _ds("런처 · 설치 exe", "todo", "런처 창 로그인 · 가입 → 게임 실행, 상용 게임처럼 설치."),
    _ds("홈페이지로 게임 실행 · 전체 플레이 · QA 피드백", "todo", "사용자 Play — 로컬 서버(gx-game · API) 기준."),
    _ds("Unity 맵 조립 z-fighting 25맵 (ZFIX)", "done", "ZFIX(11-29): 원인 = 두 도구 차이 3가지(스킨 메시 크기 빠짐 · 크기 0 축 · 분리 결과가 정확히 1.000mm 라 float/double 갈림) → MapZFight.cs · zfight_lint.py 공통 규칙 블록(FIX_TOL 1.25mm · ZERO_SCALE 1e-4 · 스킨 = 뼈 × bindpose) + MapAssembler.Parse. Python 446맵 분리 후 0(전 숫자 전부 같음) · float 흉내 0 · Editor 컴파일 오류 0. Unity game 재조립 실패 25 → 2(927 · 10150926 자기 쌍) → ZFIX 2: 분리 → 실제 메시 다시 검사 → 다시 분리 최대 3번 + 대각선 후보 정확히 되돌리기(두 도구 같은 규칙, Python 446맵 결과 같음). 사용자: Unity 에서 10150926 10160927 다시 조립(미검증).")]})
p1.append({"title": "3-2 QA 개선", "tasks": [
    _ds("QA 개선", "todo", "3-1 피드백 반영."),
    _ds("QA #1 · 2 · 5 런처 아이콘 · 실행 사양 · 홈 문구 (QA-L)", "done", "QA-L(11-29): ① 실행 아이콘 = 원작 클라이언트 아이콘(한국판 GhostX.exe 아이콘 116 = 중국판 hmzy.exe 116 과 같은 눈알, 고해상도 16~256 = 원작 중국판 설치본 unins000.exe MAINICON) — tools/dist/gen_icon.py 가 exe 리소스를 읽어 launcher/Art/ghostx.ico(런처 exe · 창 · 바로가기 · 제거 항목) + Unity Art/OriginalUI/AppIcon(배포 빌드 메뉴가 PlayerSettings 아이콘에 넣음). ② 전시 탭 「실행 사양」(리메이크 최소 · 권장 + 원작 클라 파일 근거, 근거 없는 값 「추정」, 저장 공간 = build/dist 실측). ③ 홈 소개 줄 · ABOUT 본문 삭제. 런처 빌드 오류 0 · 화면 캡처 확인 · Unity Editor scratch 오류 0. 사용자: Unity 배포 빌드 다시 → make_release → 새 런처 [업데이트](실제 바로가기 · 게임 exe 아이콘 미검증)."),
    _ds("QA #4 Alt+Tab 끊김 (QA-C)", "done", "QA-C(11-29): 원인 = Player 설정 runInBackground 0 → 포커스 잃으면 프레임 정지 → 하트비트(NetPump.Update) 멈춤 → 서버 무응답 30초 끊김. ProjectSettings runInBackground 1 + GxBackgroundRun(시작 때 코드로도 켬 · 포커스 잃은 동안 30fps) + 하트비트를 GameConnection 백그라운드 타이머로. 클라/에디터 컴파일 오류 0 · 서버 빌드 오류 0(서버 변경 없음). 사용자: Unity 빌드 다시 → make_release → 런처 → Alt+Tab(실행 미검증)."),
    _ds("QA #3 · 6 · 7 · 8 · 9 튜토리얼 사다리 · 판정 · 장면 (QA-T)", "done", "QA-T(11-29): 튜토리얼 keepout 예외 삭제 → 원작 keepout 높이 규칙(exe 0x68adc0, 발이 MinY−0.8~MaxY−0.3 이면 벽)을 Shared 로 서버 · 클라 같이(C2S_Move.Y — 프로토콜 바뀜, 원작 상자 keepouts3d). 사다리 = exe 0x5450f0 · 0x415d20 그대로(건물 왼쪽 면 · 270° · 1m/초 · HANG2JUMP). es1 그림 t_intro_01 cover. 서버 152/152 · Shared 96/96 · 클라/에디터 오류 0 · 게임 맵 446 walk 기존 키 같음. 사용자: 11~14 다시 조립 → 새 캐릭터 튜토리얼(Play 미검증)."),
    _ds("QA #10 · 13 · 14 · 15 · 16 · 20 튜토리얼 장면 · 문구 · UI · 몬스터 (QA-T2)", "done", "QA-T2(11-29): ① es1 그림 = 화각 바뀜에도 다시 계산 + 매 프레임 모서리 검사 · 판 보는 동안 다른 렌더러 끔 · 그림 ×2 업스케일(2048) ② 장면 중 HUD · 필드 개체 숨김(원작 exe 0x55242f — 모든 이벤트 장면) → 통제구역 요괴병기 두 겹 해결 ③ 안내 문구 「요괴병기 가까이 가서 고르세요.」(리포 그 단어 0) ④ 안내 창 = 인게임 HUD 계열(남색 판 · 청록 선 · 키 빨강 깜빡임) ⑤ 고르기 D 안내 「데려간다」(원작 이 자리 D 안내 없음 — 추정) · 튜토리얼 맵 카메라 바탕 = 원작 bgcolor ⑥ 맵 12 몬스터 = 62 모습 그대로 · 원작 HP 10(0x56f820) · Lv1(추정). 서버 빌드 0 · 테스트 Tutorial/Combat/Exit 23/23 · Shared 96/96 · 클라/에디터 오류 0 · UI 넘침 0. Play 미검증."),
    _ds("QA #11 · 17 사다리 못 내림 · 높은 곳 뛰어내리기 (QA-M)", "done", "QA-M(11-29): #11 원인 = 꼭대기 CA_HANG2JUMP 를 틀자마자 사다리를 놓아 올라선 자리(원작 x 30.78)가 잡기 상자 안 → → 누르면 다시 잡혀 허공에 매달림. 중국판 exe 대로 올라서는 동작(상태 0xa) 동안 이동 · 잡기 없음 → 끝에 앞으로 0.32m(0x41b3c0) = 31.10 에 섬. Shared LadderClimb(클라 · 서버 시험 공용) — 사다리 → 꼭대기 → → → 위층 → 문 2014 좌표 시뮬레이션 · 서버 C2S_Move.Y 통과. 사다리 메시 = xml 개체 15 와 프리팹 같음(옆 카메라엔 옆모습만 — 원작 배치). #17 = 기존 공통 규칙(걷는 사각형 + 원작 keepout 3D)으로 높은 곳 → 낮은 걷는 칸 낙하 · 걷는 칸 밖/난간 막힘 · 낙하 피해 없음(원작 착지 0x422760) 확인. 서버 빌드 오류 0 · GameServer 45/45(관련) · Shared 96/96 · 클라/에디터 오류 0 · walk json 446/446 같음. 프로토콜 변경 없음. 사용자: 새 캐릭터 튜토리얼 사다리(Play 미검증)."),
    _ds("QA #19 기본 공격 콤보 끝 딜레이 (QA-K)", "done", "QA-K(11-29): 원인 = 클라가 땅 마지막 타 뒤 클립 전체(세검 1.53초) A 막음 + 0.4초 예약 밖 입력 버림(원작 중국판 exe 0x41f690 도 마지막 타 클립 끝까지 A 버림). 서버 간격 · 스킬은 막지 않음(스킬 연타 중 언제든 = 원작). 사용자 개선: 마지막 타 휘두르기 끝(세검 0.30초)에 바로 1타 + 공격 중 누른 A 기억 + 착지 뒤 A 대기 지우기 고침. 서버 빌드 오류 0 · 전투 테스트 14/14(새 1) · 클라/에디터 오류 0. 프로토콜 변경 없음. 사용자: Play 에서 5계열 A 연타(Play 미검증)."),
    _ds("QA #12 · 18 던전 바로가기 제거 · 모델 반입 검사 (QA-H)", "done", "QA-H(11-29): #12 마을 '던전 바로가기' 버튼 · RequestDungeon 삭제(던전 안 '던전 나가기'만 남음), 서버 C2S_DungeonEnterReq 기본 거절(GameServer:DevDungeonShortcut — 테스트 픽스처만 켬), 자동 테스트는 미션 [시작]으로. #18 Editor/ModelImportGate — 몹(spawns) · NPC · 요괴병기 모델 · 스킬 이펙트 검사 → 빠진 것 같은 반입 함수로 자동 반입, 맵 일괄 조립 · 씬 만들기 · 배포 빌드 전(배포 빌드는 빠지면 멈춤 + 씬 카탈로그 연결 검사), 허용 m00116 · m00888, 몹 카탈로그 컴파일 뒤 자동 반입. 클라/에디터 오류 0 · 게임 서버 154/154. Play 미검증."),
    _ds("QA #21 낮은 칸 → 높은 칸 그냥 걸어 들어감 (QA-21)", "done", "QA-21(11-29): 원작 = 자리 설정 0x68b140 이 지금 사각형 안으로 자르고, 사각형 찾기 0x558e60 이 높이 조건(정수(발×100) ≥ 정수(바닥×100) − 32 · 탑승 −0.82)을 만족할 때만 다른 칸으로. Shared WalkArea 한 규칙(클라 Slide · 서버 PathWalkable): 다른 칸은 발 ≥ 원작 바닥 − 0.32, 낮은 칸은 늘(뛰어내리기 그대로), 점프로 발이 넘으면 올라섬 · 발밑 콜라이더 없을 때 30m 위 지붕으로 튀던 것 막음. 446맵: 0.6m 넘게 걸어 올라감 4,226 → 128 · 칸 경계 21쌍 → 2(계단) · 이어진 바닥 새로 막힘 8 · 대표 맵(120 · 121 · 175 · 216 · 218 · 11~14) 변화 0. 결정 필요: 예전 버그로만 닿던 높은 곳 7맵(147 · 156 · 184 원작 장치 없음 / 182 · 185 · 60110 점프 3.3~3.6m 필요). 빌드 0 · Shared 96 · LadderDrop/Tutorial 5/5 · 전체 131/157(실패 = 클라우드 DB 지연, 변경 전도 같음) · 클라 오류 0. Play 미검증."),
    _ds("QA #22 런처 전시 밝은 테마 · HTML 미리보기 (QA-22)", "done", "QA-22(11-29): 전시 탭 5개를 흰 바탕 · 진한 글자로(처음 HTML 전시 페이지 라이트 모드 계열) — 색은 App.xaml CS* 한 곳, 본문 · 강조색 흰 바탕 대비 4.5:1 이상(SInk 19.1 · SInk2 10.2 · SMuted 6.1 · 청록 5.7 · 라임 5.9 · 주황 5.5 · 마젠타 6.4), 표 · 카드 선 · 아이콘 칸 · 검색창 · 필터 칩 · 탭 밑줄 전부. 키 비주얼 · 합성표/스토리 머리 그림 · 원작 아이콘 그대로. 오른쪽 패널은 어두운 채 + 경계 1px, 마젠타→시안 그라데이션 → 전시 페이지 [런처 다운로드] 라임. 로컬 HTML 미리보기 01.Rebuild/00.설계/전시페이지_미리보기.html (gen_showcase.py 가 같이 생성). 런처 빌드 경고 0 · 오류 0, 런처 · HTML 탭별 캡처 비교. + 전시 피드백 W1~W5: 특징 카드 · 원작과 다른 점 탭 · [홈페이지] 버튼(siteUrl) · 지표 줄 삭제 → 카피라이트 한 줄, 글꼴 = 인게임 도현체 하나(Orbitron 제거, 배너 8장 다시 렌더), README 문장 · 카피라이트. 사용자: make_release → 런처 실행."),
    _ds("QA #26 높은 곳 원작 오르는 수단 — 경사로 · 사다리 · 점프 (QA-26)", "done", "QA-26(11-29): 원작(중국판 exe) tpglist 판정 개체 = 종류 1 상자 윗면 ±0.3(0x544f40) · 2 사다리(0x5450f0) · 3 경사로 대각선(0x544e00) + 낙하가 칸 바닥에서 멈춤(0x415b38) + 점프 4.30m(0x415460). walk json ladders 33 · stands(숨은) 1,429 · slopes 66 → 게임 맵 446 json 다시 냄(새 키만) · Shared TpgFloor/HiddenFloor/SupportFloor · LadderClimb 전 맵 · MapAssembler TpgJudge · TownController.Ladder.cs · JumpHeightScale 0.65→원작 1.0(결정 필요). 446맵 도달: 칸 3,990 중 못 닿음 12(따로 떨어진 방 = 원작도 못 감) · 출구 0 · 몬스터 11,680 · NPC 230 전부(예전 7맵 칸 14 · 몬스터 113). 빌드 0 · Shared 96 · 이동 관련 22/22 · 클라 오류 0. 사용자: game 전체 다시 조립 후 Play(미검증)."),
    _ds("QA #27 J 도감 창 · 채팅 크루/귓속말 탭 · 대쉬 공격 · 감정 말풍선 (QA-27)", "done", "QA-27(11-29): 37 문서 §6~§9. J = 원작 pet_view · pet_viewdetail(1차 101종 · 원작 줄 색 · 완성률 · 상세 + 얻는 법 arm_dogam.csv) + 속성 창 [도감] · 채팅 탭 4개(원작 글 · 색) + Ctrl+A/P/G/W · 대쉬 중 A = 세검 WINDMILL(서버 두 타) · 너클 잡기→잡고 치기/던지기, 이도 · 대검 원작도 무시(배율 · 잡는 시간 추정) · F5~F8 원작 bubble.png 말풍선 3초. 서버 빌드 0 · 테스트 26 통과 · Shared 96 · 클라/에디터 오류 0 · UI 넘침 0. 새 스킬 번호 3004~3007(메시지 모양 그대로) → 서버 재시작 필요. Play 미검증."),
    _ds("QA #25 조작법 키 중 안 되는 키 (QA-25)", "done", "QA-25(11-29): 도움말 1-1 · 1-2 조작법 키 전부 ↔ 클라 입력 대조(37 문서). 안 되던 키 = F11 스크린샷 · →→ 대쉬(MoveState.Dash, 서버 검증 ×2) · Insert/Home/PgUp/Del/End/PgDn 별칭 · Ctrl+L 진행창 · F5~F8 감정(C2S/S2C_Emote) · Enter 퀘스트 확인 · P 파티 수락 · Shift 자동 달리기 · Ctrl+Enter 채팅 모드 · Ctrl+↑↓ NPC 목록 → 원작(중국판 exe)대로 구현, 채팅 Ctrl+A/P · # @ ' 도. 결정 필요: J 도감 창 없음 · 채팅 Ctrl+G/W · 대쉬 공격 · 감정 말풍선. 서버 빌드 0 · 테스트 109 통과 · 클라/에디터 오류 0 · UI 넘침 0, Play 미검증."),
    _ds("QA #35 드롭 줍기 너무 느림 (QA-35)", "done", "QA-35(11-29): 원인 = ① 서버가 착지 뒤에만 주움(원작 중국판 exe 0x4ebdaa 상태 ≤ 2 = 튀어나오는 중에도 지금 위치 · 높이 0.5 로 주움) ② 날아오는 연출을 DB(오사카 클라우드 터널) 커밋 뒤에 보냄. → 원작 규칙 줍기(Shared DropPickupRules) + 줍기로 정한 순간 DropDespawn(가방 반영은 DB 뒤, 실패면 상자 다시 · 2초 재시도), 값 data/tuning.csv drop.* 한 곳(원작 지연 · 0.75 · 0.75 · 0.5, 반경 사용자 지정 2.5m). 몬스터 곁 처치 → 가방 약 0.8~1.3초(예전 1.6~2.0초 + DB). 서버 빌드 0 · DataTool 통과 · Shared 97 · Api 15 · 클라/에디터 오류 0. 서버 재시작 필요(데이터 버전). Play 미검증."),
    _ds("QA #28 · 29 · 30 이벤트 장면 배우 · 배경 (QA-SCENE)", "done", "QA-SCENE(11-29): 1차 41장면 원작 대조표(QA_3-1/이벤트장면_원작대조.md). #28 es3 「나」가 원작 높이(맵 12 시작 단 1.7) 대신 콜라이더 없는 바닥 0 에 묻힘 → 장면 좌표 = 원작 절대 좌표(0x4f36ff · petpos 0x4f4523). #29 CHAINFO 몸 = 원작 0x412800 · 0x412ec0(30003 트위너 n00003 + nx00003 동작 — 원작 변환기로 nx00003 · nx00011.glb, 29001 루나 옷 i29001 + 여자 동작), 장면 모델 반입 검사 추가, 없으면 Error. #30 es9 = 미션 1 클리어 장면 + 원작 무대 맵 120(0x553290) → 무대 맵에서 틈. 클라/에디터 오류 0 · 서버 빌드 0 · 데이터 검사 · Shared 95/97(실패 2 = QA-35 tuning.csv 작업 중). 결정 필요: 미션 10 · 29 무대 맵. Play 미검증."),
    _ds("QA #32 스킬창 Q~V 습득 전 칸 잠금 · GX_DEV_SKILL_ANY_LEVEL 끔 (QA-32)", "done", "QA-32(11-29): 원작(중국판 exe) = 요괴병기 레벨 기준(0x5aba3e), 습득 전 칸은 아이콘 없는 빈 칸(0x742be0 에 0), 그 키 = 빨강 s_01229 '스킬이 등록되지 않았습니다.', 레벨 닿으면 칸 채움 + 노랑 s_01542/3(0x484ea0). 클라 SkillOpenLevel · UpdateSkillLock · OriginalHud.SetSkillOpenLevel(교체 · 진화 · 스킬 트리 같은 규칙), 서버는 이미 NoSkill 거절. GX_DEV_SKILL_ANY_LEVEL 끔(compose · dev-env 주석, 클라 개발 계정 파일 조건 삭제). 빌드 0 · validate · Shared 97 · API 15 · 클라/에디터 0 · UI 넘침 0. gx-game 재생성 필요, Play 미검증."),
    _ds("QA #33 · 34 튜토리얼 후 첫 퀘스트 막힘 · 상인 인사 장면 · 페이드 (QA-FLOW)", "done", "QA-FLOW(11-29): 서버 로그 · 릴리스 Player.log · DB 로 실제 흐름 확인 — 튜토리얼 끝 → 미션 1 시작 방 10122 정상 입장. 원인 ① 클라 NPC 대화 상자 검사가 던전(미션 방)에서 꺼져 있어 루나(10011)에게 D 가 안 먹음 → 퀘스트 1 못 받음 ② 입장 때 튼 es9 = 원작 0x49b0e0 표 = 미션 1 클리어 장면(원작은 클리어 보상 상자 창 닫을 때 0x48b570) ③ #34 = 미션 방(kind dungeon) 이동이라 페이드 규칙 밖(코드 회귀 아님). 고침: 미션 방 NPC 대화 허용 · 클리어 결과 창 → 랭킹2 닫을 때 클리어 장면 · 같은 미션 안 방↔방 페이드. 기존 캐릭터 DB 조치 없음(시티맵 → 미션 1 [시작] → 루나 D). 서버 빌드 0 · 클라/에디터 오류 0 · 데이터 검사 통과. Play 미검증."),
    _ds("바탕화면 원클릭 업데이트 · QA #23 · 24 창모드 (ONECLICK)", "done", "ONECLICK(11-29): 바탕화면 'GhostX 업데이트.bat' → tools/dist/local_update.ps1 = ① Unity 배포 빌드(메뉴와 같은 WindowsReleaseBuild.Run · 모델 반입 검사 — 에디터가 열려 있으면 Logs/ExternalBuild 요청 파일을 Editor/ExternalBuildRequest 가 받아 소스 반영 · 컴파일 · 빌드, 닫혀 있으면 batchmode) ② make_release -Source local ③ 런처 --silent-install(바로가기 다시) · --update-game ④ 런처 실행, 단계마다 시간 · 실패 이유 · 로그(build/local_update). 옵션 -SkipBuild · -Maps · -Scenes. QA 23 런처 [창모드로 실행] + 창 크기(기본 1600×900, 기억) → -screen-fullscreen 0 인자(그 실행은 인자 우선). QA 24 설정 창 원작 「화면 최대화」 + Alt+Enter(GxDisplayMode, 저장 · Unity 기본 전환 끔). 런처 빌드 오류 0 · 클라/에디터 오류 0 · ps1 Parser 0 · scratch 가짜 빌드로 패키징 → 무인 설치 → 게임 받기 2회(설치 · 업데이트) · 열린 에디터 요청 흉내(성공 · 실패 · 무응답) · batchmode 실패 경로 통과. 실제 Unity 빌드 · 사용자 설치 반영 · 창모드 화면은 미검증."),
    _ds("전시 W6 글자 크기 · W7 피드백 게시판 · W8 재화/상점 · W9 도감 · W10 초대 코드 (BOARD)", "done", "BOARD(11-29): W6 전시 글자 전부 ×1.25(런처 FontScale · HTML FS 같은 값) · W7 피드백 게시판(마이그레이션 024 · API /feedback 글/댓글 CRUD, 작성자만 수정 · 삭제 403 · 런처 「피드백」 탭 · HTML 예시) · W8 「재화 · 상점」 탭(원 · BP · GP 안내 + 한국판 NPC 상점 14곳 654줄, csv 자동) · W9 「요괴병기 도감」 탭(1차 101종 능력치 · 스킬 · 진화 · 얻는 법, 합성표와 링크) · W10 초대 코드 가입(마이그레이션 025 · /auth 초대 코드 필수 · 런처 가입 첫 칸). 서버 빌드 오류 0 · Api 15/15 · 런처 빌드 경고 0 오류 0 · 런처/HTML 캡처 확인. 메인: API 재시작(024 · 025 적용) → 초대 코드 INSERT. 로그인 뒤 게시판 화면은 실제 서버로 미검증."),
    _ds("QA #42 NPC 대화 카메라 유지 · D 안내 · 머리 표시 숨김 (QA-42)", "done", "QA-42(11-30): 원인 = 카메라 · D 안내 조건 NpcUiOpen 이 퀘스트 대화창을 몰라 [퀘스트] 선택 순간 카메라 풀림 · 안내 다시 뜸. → NPC 대화 세션 하나(TownController.NpcSession.cs): 그 NPC 에서 이어 연 창(대화 · 퀘스트 대화 · 상점 · 요괴병기 메뉴 · 기능 창 · 마켓/크루/명예칭호, 답장에서 여는 창고 · 치유는 답장까지)이 다 닫힐 때까지 얼굴 카메라 유지 · D 안내 · 머리 위 퀘스트 표시 숨김 · 이동 잠금, 끝나면 0.6초 부드럽게 복귀(원작 즉시 — 사용자 지정). 미션 방 NPC 같음. 클라/에디터 오류 0. Play 미검증."),
    _ds("QA #40 · 48 퀘스트 1 앞 대화 누락 · 1차 장면 트리거 · 휴대폰 보고 막힘 (QA-40)", "done", "QA-40(11-30): #40 빠진 대화 = 이벤트 장면 es7(맵 10122 입장 스크립트 — 중국판 exe 0x5709c3 「4 0 · 7 3 7」) → quest_fx_scenes when map(3초 입력 잠금 뒤, 퀘스트 1 받았으면 안 틈). 대사 생성기 정상(원작 5,854쪽 = 데이터). 공통: 안 틀던 한국판 장면 110 = 보스 처치 표 0x5735b0 23개(결과 연출은 장면 뒤, 중간 보스 방도 서버가 알림) + 원작 서버 지정 86개(장면마다 무대 방 추정 — 원작 맵 xml 숨은 무대 세트 · 걷는 칸 · 몹 미션 · 번호 순서, 그 방 첫 입장 · 캐릭터별 1회: 마이그레이션 027 · 0x0608/09 · 프로토콜 29) → 한국판 152장면 전부 연결. #48 원인 = finish/phone 달성 때 원작 휴대폰 울림(0x48754e) 없음 → 달성 1초 뒤 보고 대화 자동(1차 152퀘스트), 몬스터 재생성은 원작 20초. 전수 막힘 점검 0(기존 조사 위치 없음 2 제외). 장면 전용 무대 맵(원작 0x553290): es26 → 1953 · 미션 10/29 클리어 → 906 · 26 · es39 → 90155 · es141 → 290229 를 장면 동안 Stage 씬으로 불러옴(없으면 Error + 지금 맵), 맵 일괄 조립 game/stage · 씬 만들기 Stage 씬, z-fighting 린트 0. QA 57 · 59: 크리스마스 시즌 퀘스트 839~843 · 1986~1990(두 벌 — 같은 제목 두 줄 원인) quests.csv event → CanAccept 로 전화 · 목록 · 표시에서 빠짐. QA 58: es902(캡슐 구출 획득 이벤트, 조건 없음) · es79(배우 모델 원작에 없음) 안 틈. validate 통과 · Shared 105/105 · 서버 빌드 0 · 클라/에디터 0. 서버 재시작 필요(027 · 프로토콜 29) · 사용자 맵 조립 stage → 씬 만들기 필요. Play 미검증."),
    _ds("QA #36 es1 그림 아래 잘림 · #37 공통 페이드 · #38 맵 12 몬스터 · #39 장면 합체 해제 (QA-36)", "done", "QA-36(11-30): #36 원인 = QA-T/T2 cover(판 ×1.57~1.6, 시뮬레이터로 사용자 로그 그대로 재현) → 판 원작 자리 · 크기 + 장면 화각 원작 58.06°(4:3 보다 좁은 창만 넓힘) → 원작 4:3 범위(15초 탑 밑 · 도시까지) 모든 비율에서 그대로, 판 밖 = 같은 그림 흐린 뒷판(가장자리 늘림 · 멀수록 어둡게). 6비율 × 3시각 시뮬레이터 캡처 확인. #37 맵 이동 페이드 기본(NetPump.FadeOnEnter — 예외 첫 입장 · 마을/필드→미션 입장) + 이벤트 장면 시작 · 끝 페이드(ScreenFade.Transition, 겹치면 한 번). #38 코드 결함 없음 — 서버 출구 2013 통과 = 20마리 처치됨, 몬스터는 원작대로 시작점 오른쪽 28~58m(장면 뒤 화면 밖), 회색 = 모비딕 원작 텍스처. #39 「나」 나오는 장면 시작 때 실제 합체 해제(서버도). 보강: 진화 장면 · 미션 결과 연출 · 캐릭터 변경도 같은 페이드, #53 게임 종료 페이드(ESC 종료 · 시작화면 종료 · 창 X · Alt+F4, 상한 1.5초). 클라/에디터 오류 0. Play 미검증."),
    _ds("QA #43 물약 두 칸 · 이름표 겹침 · 창 열림 D 안내 / #44 아이템 그림 전수 대조 (QA-43)", "done", "QA-43(11-30): #43① 겹치기 결함 아님 — 개발 DB(읽기) 칸 0 = 삼각김밥 100010001 ×10(퀘스트 2 보상) · 칸 8 = 체력 물약(소) 2001 ×9, 다른 아이템. 서버 모든 넣기 경로가 같은 번호 칸에 먼저 합침(원작 0x712900). #44 조회 결함 아님 — 전수 대조 3,393종 · 1,460칸 칸/출처/그림 불일치 0. 원인 = 리메이크 전용 2001 이 원작 삼각김밥 그림을 빌림(RM_LOOK) → 메인 결정(원작 우선): 2001 · 2002 폐기, 원작 삼각김밥 · 소다수로 합침(시작 지급 · 드롭 · 생성기 · 테스트 · 전시 재생성 · 마이그레이션 026 — 가방/창고 원작 칸 먼저 20 씩 → 빈 칸 → 쪽지, 쪽지 · 마켓 · 퀵슬롯 · item_log, 테스트 DB 에서 시험 · 개발 DB 미적용). 상점 창 아이콘 = InventoryPanel.ItemIcon 으로 통일. #43② 이름표 겹침 비키기 NplateSpreader(가까운 쪽 제자리 · 깜빡임 방지) ③ 일반 창 열림 때 대화/조사 안내 숨김(PromptWin). 클라/에디터 오류 0 · 서버 빌드 0 · 검증 통과 · Shared 103. 추가: 미궁 몬스터 1001~1004(원작 미글 · 앨리오 · 드라크 · 모스키, 1차 던전 1001 실제 배치)의 MVP 손 드롭표(물약 · 요괴병기 · 시험 아이템 2201/2202/2301/2901) → 원작 한국판 서버 드롭으로(gen_drops 유지 목록 비움), 시험 아이템은 관리자 지급용으로만 남김 · 160000247 시드 · 30060 신투【쥐】는 중국판 전용(2차)이라 그대로 · 미궁 3종 레벨 10 → 원작 11(중국판 list_mob · 도감), bp 1~3, hp 등은 원작 자료 없어 손 값 유지. API 테스트는 메인 통합 때. 서버 재시작 필요(026 · data). Play 미검증."),
    _ds("QA #56 소마의 진 · 인 겹침 (QA-43)", "done", "QA-43(11-30): 현재 유지 — 원작 한국판 · 중국판 list_item 소마 행에 max 없음(= 안 겹침, 겹치는 아이템만 max), 그리고 소마는 원작 아이템 강화 대상(0x761ec8 · s_00254)이라 칸마다 등급 · 옵션 · 내구력(character_item_option, item_uid 별)을 가짐 → 합치면 정보 손실. 코드 · data · 관리자 변경 없음, 배포 불필요."),
    _ds("QA #41 NPC 머리 위 퀘스트 표시 눈동자 쏠림 (QA-41)", "done", "QA-41(11-30): 원작 NPCRecog 시트 = 2×2 · 128px 정지 3칸(눈 · 글자 왼쪽 쏠림은 그림 자체, 자르기 정확). 중국판 exe 는 이 그림을 불러만 놓고 안 그림 — 실제 = 입체 글자 !/? (0x5379f0 · 0x537dc0, 초록 · 진행 중 회색, 머리 + 0.6, 5초마다 두 번 커짐/튐). 새 NpcQuestMark(가운데 입체 글자 · 원작 색 · 움직임 · GX_Toon). 클라/에디터 오류 0, Play 미검증. 결정 필요: 한국판이 그림을 썼는지 확인 불가."),
    _ds("QA #51 몬스터 맵에서 달릴 때 끊김 (QA-51)", "done", "QA-51(11-30): 원인(코드) ① 몬스터 · NPC 발 접지가 마리마다 매 프레임 몸 전체 BakeMesh → 보일 때만 0.1초마다 ② 이름표 left/top 매 프레임(달릴 때 전체 레이아웃) → translate · 숨김은 바뀔 때만 ③ 생성 · 리스폰 BakeMesh → 모델별 캐시 ④ 서 있는 몬스터 바닥 레이 생략 ⑤ 매 프레임 문자열 · 람다 할당 제거 + 메인 결정: 기본 수직동기 켬 · 설정 창 「수직동기」 체크(저장) · 백그라운드 30fps 뒤 설정값 복귀. 서버 변경 없음 · 클라/에디터 오류 0 · UI 넘침 0. Play · Profiler 미검증."),
    _ds("QA #45 드롭 즉시 줍기 · #46 기본 공격 범위 · #49 합체 무적 · #50 해제 소리 · #54 스킬 뒤 0.5초 (QA-4546)", "done", "QA-4546(11-30): ⑮ 드롭 = 이벤트 방식(처치 순간 DropSpawn + DropDespawn(막타) 한 번에 → 클라 0.5초 빨려 옴, 가방 DB 는 뒤에서 · 가득이면 바닥에 다시 + 실패 문구, tuning drop.instant_pick · suck_ms 500) ⑯ 기본 공격 = 앞 부채꼴 안 전부(원작 패킷 0xbcd 대상 목록 없음 · 범위 숫자는 원작 없음 → 계열 사거리 · 180° · 무제한, Shared BasicAttackRules, 대쉬 3004 · 3006 공통) ㊾ 합체 · 해제 동작(원작 sap 5계열 × 남녀) 동안 몬스터 피해 · 반응 없음(사용자 지정 — 원작 클라는 슈퍼아머, Shared ArmTransformRules) ㊿ 해제 소리 c_free(원작 0x432d69, 예전 분석 누락) 54 스킬 · 대쉬 공격 0.5초 뒤 행동 가능(tuning skill.after_ms, 원작은 동작 끝까지 0.67~3.33초) · 끊으면 남은 타격 서버 취소(기존 행동 패킷으로 판정, Shared SkillAfterRules). 메인 결정 반영: WINDMILL 둘레 360°. 55 타격 = 원작 sap 시각(basic.hit_at_pct 0) + 클라 타격 예측(TownController.HitPredict — 서버 왕복 없이 피격 동작 · 번쩍임 · 이펙트 · 소리, 숫자 · HP 는 서버, 중복 재생 없음, 스킬 · 대쉬 공통 — 13 문서 §7). Shared 105/105 · 클라 새 빌드 필요. 서버 빌드 0 · DataTool 통과 · Shared 101/101 · Api 공유 DB 경합으로 매번 다른 5~7개 실패(Api 미접촉) · 클라/에디터 오류 0. 프로토콜 변경 없음 · 서버 재시작 필요(데이터 버전). Play 미검증."),
    _ds("QA #47 ESC 메뉴 딤 · 멈춤 (QA-42)", "done", "QA-42(11-30): 원작(중국판 exe) ESC 메뉴 = 키 ESC 말고 버림(0x472b5f) · 다른 창 클릭 버림(0x47cb94), 딤 · 일시정지 · 서버 알림 없음. 리메이크(사용자 지정): TownController.EscPause.cs 딤(UibigSettings EscDimColor · 0.25초) + 입력 잠금(TypingSources 한 곳 · 카메라 키), 메뉴에서 연 창 동안 유지. 서버 GameWorld.Pause.cs + C2S_GamePause 0x010C(프로토콜 28): 나만 있는 인스턴스 방이면 몬스터 AI 정지 · 방 시각 미룸. 공용 맵은 못 멈춤(결정 필요). 서버 빌드 0 · Shared 101 · 클라/에디터 0. Play 미검증."),
    _ds("합체 중 Shift = 대쉬 (11-30 사용자 지정)", "done", "11-30: LocalPlayer.ShiftDash — 합체 중 Shift 누르는 순간 방향키 두 번 대쉬와 같은 동작(방향키 8방향 · 없으면 보는 방향), 합체 중엔 Shift 자동 달리기 없음. 클라 오류 0. Play 미검증."),
    _ds("겹치는 아이템 최대 99개 (11-30)", "done", "11-30 사용자: 같은 아이템 20개가 아니라 99개까지 → gen_items · gen_arm_menu: 묶음 2~98 → 99 (61종, 음식 20 · 10 등), 이미 더 큰 재료 250 · 100 은 그대로(운영 DB 에 99 넘는 칸 있음). Shared 112/112."),
    _ds("시티맵 미션 · 던전 — 선행 퀘스트 + 레벨 조건 맞는 것만 (11-30)", "done", "11-30 사용자: 조건 안 되는데 다 열림 → MissionRules.Open(limit 퀘스트 완료 + 레벨 ≥ 미션 레벨) — 시티맵 목록 · 서버 OnMissionStart(파티원 모두) 공용. Shared 112/112."),
    _ds("의상 외형 — 입은 의상이 캐릭터 모습에 (11-30)", "done", "11-30: 원작 부위 모델 i%d(아이템 % 100000, 0x412800) · 벗으면 기본 부위. CostumeModelImporter(1차 259) · CharacterView.SetCostumes · EntityInfo.Costumes · S2C_EntityCostume(프로토콜 31) · 장면/진화 장면 「나」. 문서 38. 로비는 기본 모습. Play 미검증."),
    _ds("피드백 후속 · 11~14 — 이름표 칭호 · 맵 바탕색 · 스킬 ×3 · 이름표 10m · 시티맵 레벨 · 도감 검색 · 상점 팔기 · 소마/시드 겹침 (11-30)", "done", "11-30 오후: 칭호 = 머리 위 이름표(프로토콜 30 · S2C_EntityTitle) · 원작 bgcolor 전 맵 · tuning skill.dmg_pct 300 · 설명창 능력치 줄 · 몬스터 이름표 10m · 시티맵 대표 레벨 −5 열림(서버도) · 도감 이름 검색 + 전체/등록/미등록 · 상점 팔기(상점가 ÷ 2, 오른쪽 클릭) · 소마 · 시드 stack 99(강화 · 옵션 칸은 안 겹침). validate · 서버 0 · Shared 111/111 · 클라/에디터 0. Play 미검증."),
    _ds("피드백 8 상점 설명창 · 레벨 · 성별 (11-30)", "done", "11-30: 원작 설명창 순서(0x7232c0~) 이름 → 성별(남자/여자, 다르면 빨강 · 장비 공통) → 분류 → 레벨%d(모자라면 빨강) — InventoryPanel.Describe(가방 · 장비 · 상점 공용) + ShopPanel 칸 마우스 올림 설명창. 클라 오류 0. Play 미검증."),
    _ds("피드백 9 밸런스 — 몬스터 hp · atk 레벨별 재조정 (11-30)", "done", "11-30: tools/data/balance_monsters.py — 같은 레벨 일반 몬스터 = 기준 캐릭터 기본 공격 6대 · 한 대 = 캐릭터 HP 5%(사용자 결정), 보스 배율 유지, 같은 레벨 일반끼리 차이 ±15%(사용자 — 레벨대 기준 범위: 같은 레벨 6대, 한 레벨 차이마다 0.5~1대씩). hp ×11~16 · atk ×3. 캐릭터 기본 HP 그대로(사용자 HP 3만 = GM 칭호). validate · 서버 빌드 0 · Shared 108/108. Play 미검증."),
    _ds("채팅 말풍선 — 이름표 · 체력바 위 (11-30 사용자 요청)", "done", "11-30: 원작 채팅 말풍선(0x482638 → 0x72c930, 감정 표현과 같은 칸 · 그림 · 3초) — TownController.ShowChatBubble: 전체 · 파티 · 크루 채팅을 보낸 캐릭터(나 포함)가 화면에 있으면 이름표 · HP 막대 위 말풍선(60자 넘으면 …), 귓속말 제외. 클라 오류 0. Play 미검증."),
    _ds("채팅창 최신 메시지 자동 스크롤 · 말풍선 = 채팅창과 같은 배경 · 글씨 (11-30 저녁)", "done", "11-30: 새 줄 배치 전에 스크롤하던 것 → 내용 크기 바뀐 뒤(GeometryChanged) 끝으로(TownHud.ChatScrollToEnd). 말풍선 배경 = 채팅 기록 배경 그림(chat.xml HISBACK, 검정 50%) · 글자 = 채팅 글꼴 · 14px × 채팅창 배율 · 채널 색, 꼬리 같은 색 삼각형. 클라 오류 0. Play 미검증."),
    _ds("피드백 17 제노바 요괴병기 생성 탭 모습 안 보임", "done", "11-30: 원작 = 3D 모델(중국판 exe 0x7a7b65 → 0x7a7bc4 → 0x7a7bd5: 창 그림 → 3D → 원형 테두리). 원인 = pet_create.xml 에서 3D 칸이 회색 원 바탕보다 앞 줄이라 바탕이 덮음 → ArmPet.PicUnderWindow 로 3D 칸을 테두리 바로 뒤로. GX-Seed 도감 창(pet_view.xml)도 같은 문제 같이 고침. 문서 39. 1·2차 103종 모델 누락 0(check_arm_menu_models.py). 클라 오류 0. Play 미검증."),
    _ds("피드백 16 · 18 설명창 — 소마 박은 능력치 · 퀘스트 보상 능력치", "done", "11-30: 원작 설명창(중국판 exe 0x7221b0~0x727b26, 문서 40) — 칸 +0x2a4 덩어리(옷 = 박힌 소마 · 반지 · 목걸이 · 율패 · 소마 = 자기) 등급 · 기본 방어(회색) · 노란 옵션 3줄(노랑 #FFFF64) · 세트(낀 수 · 효과) · 소마 부위, 옷은 박힌 소마 이름(등급 색) 또는 「소마진/소마인 장착가능」, 이름 = 등급 색 · 등급 이름, 성별/분류/레벨 한 줄. 칸 값은 서버에 물어 클라 ItemExtraCache(프로토콜 32: C2S_ItemOptionQuery.Tip · S2C_ItemOptions.Tip · SomaItemId). 서버: 소마 결합 = 소마 옵션 줄 → 옷 줄, 분리 = 옷 줄 → 빼낸 소마(빈 칸) — 전엔 박으면 옵션이 사라졌음, migration 029 로 예전 결합분 되살림. 칸 줄 있는 고유 장비 fixattr 두 번 더하던 합산 고침(EquipRules.Sum rowItemIds). 퀘스트 대화 · 휴대폰 보상 칸 · 미션 정보 창 아이템 칸 설명창 추가. 서버 빌드 0 · Shared 113/113 · 클라 오류 0. Play 미검증."),
    _ds("피드백 1 미션 10 진입 안 됨 · 19 경험치 속도", "done", "11-30: 1 = 버그 없음(11-29 당시 원작 limit 퀘스트 211 미완료로 서버 거절 추정 — 지금은 211 완료 + Lv21 이면 시티맵에 보임, 데이터 · 맵 · 씬 · 출구 · 퀘스트 흐름 끊긴 곳 없음) → 사용자가 나중에 직접 확인. 19 = 원작 경험치 표 없음 · 이중 지급 없음 → 사용자 결정 ②+③: ② 미션 결과 EXP 는 캐릭터마다 그 미션 첫 클리어만(character_mission.cleared, MissionRules.ExpFor — 반복 0, 원작 클리어 퀘스트 EXP 는 그대로) ③ exp.k 15 → 25(exp.csv 재생성 · monsters.csv exp 열만 gen_monsters.py --exp-k-only 15 · balance 다시 = 변화 없음, 기존 캐릭터 exp × 25/15 migration 030 — 레벨 · 진행 비율 유지). 사냥 레벨당 약 62마리 그대로 · 원작 퀘스트 EXP 비중만 0.6배. validate(dataVersion 76ddb13f…) · 서버 빌드 0 · Shared 113/113 · Api 4 통과(12 건너뜀) · 클라 오류 0. 배포 = 클라 릴리스와 같이 + 030 적용. Play 미검증. → 사용자 결정 B(11-30): 몬스터 처치 경험치는 예전 k 15 유지 — tuning exp.mob_k 15 새로 · 레벨 표만 exp.k 25 → 사냥 레벨당 약 62 → 103마리, 요괴병기 경험치 = 처치 ÷ mob_k(성장 속도 그대로). validate · Shared 113/113."),
    _ds("미션별 적정 레벨 — 퀘스트 · 경험치 분석 · 조정안 (EXPLV)", "done", "12-04 B안 구현 완료(GitHub #64, 배포 전 — 3-3 「B안 경험치 곡선 적용」 줄). EXPLV(11-30): 사용자 결정 B안(레벨 표 Lv13~ ×L/12 + mob_k 4) — v1.0.7-beta 뒤 적용. 01.Rebuild/00.설계/미션별_적정_레벨.md §4 — 미션 1~22 구간별 메인 · 일반 · 히든 퀘스트 EXP + 미션 결과 EXP(퍼펙트 첫) vs exp.csv 필요량, 운영 DB 4캐릭터 대조. 결론: 원작 퀘스트 EXP + 결과 EXP 는 k 25 표의 57~124%로 이미 맞음 — 너무 빠른 원인은 몬스터 처치 EXP(미션 한 판 84~464마리 + 퀘스트 처치 목표, 지금 설정에서 구간 필요량의 1~10배). 지금 설정(일반 포함)은 미션 5 클리어 Lv17.5(적정 14) · 미션 22 계산상 Lv62(적정 41, 만렙 60 초과). 조정안 A mob_k 15 → 3 · B(추천) Lv13부터 표 × L/12 + mob_k 4 · C 운영값 exp.mult 0.2(요괴병기 경험치도 같이 깎임). data · 코드 변경 없음(분석만). 사용자 결정 뒤 적용 · 클라 릴리스 · 기존 캐릭터 보정 마이그레이션."),
    _ds("피드백 22 미션 5 루나 구출 — 컷신 뒤 다음 방 못 감 · 루나/험비 없음", "done", "11-30: 원작 = 51103 문 107 → 보스 방 1002(route flag 0, 데이터 · 출구 정상) → 첫 입장 장면 es24(루나 · 험비) → 험비 처치 드롭 = 퀘스트 98 자동 완료 = 미션 클리어. 원인 = map_1002 원작 두 칸 사이 x 틈 3.8m(원작도 못 넘음)인데 maps.csv 입장 위치(C3 규칙 ③ 보스에서 가장 먼 칸을 맵 전체에서 고름)가 뒤 칸 구석 (−100, −7) → 험비 · 몬스터 있는 앞 칸에 못 감. 고침(서버만): Shared MissionArrivalRules + WalkArea.Groups, 서버 GameWorld.MissionArrival — 시작 때 미션 방 입장 위치가 내용 없는 칸 묶음이면 보스 묶음 · 보스에서 가장 먼 자리로 고쳐 쓰고 Error(1002 → (−29.8, −4.0)). 전수 = 1차 미션 방 중 1002 하나. 같이 찾음: 원작 z 틈 1.2m 넘기(0x558e60) 빠짐 → map_210(필드 210 · 160210 · 190210 · 250210 · 270210) · map_321(130321 · 230321) 갇힌 구역, 190210 은 미션 19 막힘 → WalkArea.GapStep · 클라 MapWalkArea.Slide · 서버 속도 검사 여유(클라 릴리스 필요). data 변경 없음 · 프로토콜 그대로. 서버 빌드 0 · Shared 119/119 · 클라 오류 0. Play 미검증."),
    _ds("최종훈련코스(1003) X-1Fs 2마리 뒤 리젠 안 됨 (T1003)", "done", "T1003(11-30, 사용자 정정 「모레-R2s 는 계속 젠, X-1Fs 는 2마리 뒤 안 나옴」): 표시 문제 아님(서버 12마리 배치 · 모델 m00103 카탈로그 있음). 원인 = 전투훈련장2(10030003) X-1Fs 2곳이 중국판 list_mapmoblist mobregentime 0(한 번만) 그대로 respawn 0 — 중국판 퀘스트 915 는 X-1Fs 2(boss=1)라 맞지만 1차 한국판 Quest/915 = 모레-R2s 15 · X-1Fs 15(미션 ok_quest) → 2마리 한 번만이면 915 · 미션 1003 클리어 불가. spawns.csv 1003000308 · 309 respawn 0 → 35(추정 — 같은 몬스터 10030002 원작 35000). 전수: 원작 mobregentime 0 = 13곳(보스 12 · 127 mobitemset 0 1), 퀘스트 처치 목표 대비 리젠 없는 배치 부족 = 미션 1003 만(다른 맵 0). validate 통과 · 서버 빌드 0 · Shared 119 · 클라 0. data 변경 → dataVersion 바뀜 = 클라 릴리스에 묶기. Play 미검증."),
    _ds("리젠 0 배치 전부 없앰 (11-30 사용자)", "done", "11-30: 리젠 0 60곳 → 운영 DB 운영값 respawn.{몬스터} 53개(보스 120초 · 그 밖 같은 몬스터/맵 가운데 값, 적용 완료) — spawns.csv 는 되돌림(클라 릴리스 불필요)."),
    _ds("채팅 기록 맵 이동에도 유지 · 미션 6 열림 조건은 원작 그대로(사용자) (11-30)", "done", "11-30: TownHud s_chatHistory · 조작 안내 한 번만. 미션 6 limit 11(히든퀘)은 사용자 결정으로 원작 유지(LIMIT_FIX 되돌림) → 시티맵 잠김 안내로 대신. Play 미검증."),
    _ds("퀘스트 드롭 배율이 원작 100% 목표에도 걸림 (11-30 백수의왕사자 101 잃어버린 기억)", "done", "11-30: quest.drop.mult 0.75 가 prob 10000(96개 목표 — 한 판 한 번 보스 드롭 등)도 75% 로 만들어 못 깸 → 10000 은 배율 제외(서버만). char 6 퀘스트 101 DB 로 달성 처리."),
    _ds("시티맵 잠긴 미션 · 던전 표시 + 열림 조건 안내 (11-30)", "done", "11-30 사용자 결정(미션 6 limit 11 히든퀘 원작 유지 → 시티맵에서 알려 줌): 원작 시티맵은 열린 미션만(23 §3-2, xml · 문자열 표에 잠김 표시 · 조건 문구 없음) → 사용자 지정 개선. 잠긴 미션도 막힘(어둡게 · 회색 글자)으로 보이고 올림 · 누름 = 원작 설명창 틀(ItemTip)에 필요 퀘스트 · 받는 곳(NPC / 전화 + delay초) · 선행 사슬 첫 단계 · 레벨. Shared MissionRules.LockOf(+ 테스트 2개), 클라 CityMapWindow · TownController.MapUi. 2차 · 미조립 미션은 그대로 숨김, 서버 거절 그대로. data · 프로토콜 변경 없음. 서버 빌드 0 · Shared 121 · 클라 0 · UIBIG 넘침 0. Play 미검증."),
    _ds("Enter 로 채팅창 포커스 — 숫자패드 Enter · 남은 입력 중 표시 해제 (11-30)", "done", "11-30 사용자: Enter 입력 시작은 있었으나 숫자패드 Enter 안 받음 + 포커스가 FocusOut 없이 빠지면 입력 중 표시가 남아 Enter 무시 → TownHud.Update 가 실제 포커스로 확인해 해제, BeginTyping 다음 프레임 한 번 더 포커스. 클라 오류 0. Play 미검증."),
    _ds("퀘스트 아이템 드롭 배율 운영값 quest.drop.mult (11-30)", "done", "11-30: 퀘스트 진행 중에만 나오는 아이템(목표 종류 2, 원작 prob 만분율)이 drop.mult 와 따로라 새 운영값 키 — 게임 서버 굴림 × 배율 · 관리자 서버 · 웹. data · 프로토콜 그대로 → 서버만 배포."),
    _ds("튜토리얼 첫 장면 탑 그림 — 끝에 원본 그림 전체 (es1 4번째)", "done", "11-30: 원작 4:3 범위(끝 31~112%)라 아래 잘림 · 위 판 밖 흰색 → EventScenePlayer.PictureCamera 판 정면 카메라: 원작 첫 화면(탑 꼭대기) → 서서히 줌아웃 → 끝 2초 원본 그림 전체, 흐린 뒷판 끔(좌우 검정). 사용자 지정 우선. 시뮬레이터 16:9 · 4:3 · 21:9 확인 · 클라 오류 0. Play 미검증."),
    _ds("런처 피드백 5 · 6 · 7 — 상태바 칭호 · 지하수로 흰 판 · 몬스터 계단 속 · BP상점 레벨 제한 (FB567)", "done", "FB567(11-30, 피드백 게시판 5~7 → 상태 「진행 중」): 5 = HUD 상태바 LV 줄 아래 장착 명예칭호 한 줄(금색 · 말줄임 160px, 원작 userbar 에 칸 없음 — 사용자 결정), CharSheet 받을 때 갱신. 6-① 흰 물체 = 원작 경사로 판정 개체 sch_slope_01(순백 16×32 자리표시, tpglist 종류 3, 132 · 20132 계단 w_wall_17 에 겹침) → 조립기 HideBlankSlopeJudges 가 보이는 계단 · 벽 면이 덮는 경사로만 렌더러를 끔(판정 · 바닥 그대로, 덮는 면 없는 216 · 160216 · 170216 은 원작처럼 그림), 이름표 시야 판정도 꺼진 렌더러 제외. 6-② 몬스터 · 남 캐릭터 높이가 바닥 콜라이더만 봐서 경사로 계단 속에 묻힘 → RemoteEntity 가 내 캐릭터와 같은 숨은 바닥(HiddenFloor) 규칙. 배치 365곳 · 걷는 칸 0.5m 전수 대조 — 그 밖 겹침 없음. 7 = BP상점 품목 중 레벨 있는 40개(의상 30 · 장비 10) items.csv level 0(gen_items.py, 원 상점 · 드롭도 같음 — 사용자 결정). validate 통과 · 서버 빌드 0 · Shared 108/108 · 클라/에디터 오류 0. 배포 = 다음 릴리스에 같이(items.csv → dataVersion 바뀜) · 맵 다시 조립 필요(sch_slope 26맵). Play 미검증."),
    _ds("QA #52 창고에서 못 나옴 (QA-42)", "done", "QA-42(11-30): 창고 창은 X · ESC 닫힘 정상(NPC 창 전부 닫는 길 있음). 원인 = 맵 1008 창고(원작 출구 0)에 퀘스트 82 중 들어가면 달성 전엔 나갈 길 없음 → 결정 (가): 출구 없는 퀘스트 맵 입장 위치에 「D 나간다」(Shared QuestMapExitRules · 서버 GameWorld.QuestExit · 클라 QuestReturnExit) — 1008 → 120 문 앞 · 1018 → 231. 들어가는 조건 · 달성 뒤 돌려보내기 · 처치 수 그대로. 빌드 0 · DataTool · Shared 103 · 클라 0. Play 미검증."),
    _ds("달리기 1~2프레임 끊김 · 경사에서 점프 안 됨 (RUNJUMP)", "done", "RUNJUMP(11-30, 사용자 영상 18-23-56): ① 달리기 클립 반복 이음 — 원작 sap 길이 n/30(CA_RUN 0.60초)인데 glb 마지막 키 (n-1)/30 이라 Unity 가 한 바퀴마다 끝 → 처음 한 칸(왼발 31° · 왼팔 25°)을 0초에 건너뜀 → 새 tools/anim/glb_loop_close.py(열린 반복만 닫음, 이미 닫힌 건 그대로): 캐릭터 남녀 32개 · 몬스터 · 요괴병기 본체 · NPC 327개(201파일, anim_fill 배율 간격 62 포함) · 룩뎁 13개 닫음, 이미 닫힘 439+24+16 그대로 — 822개 전수 닫힘 확인. 변환기 smd2gltf.py(원본 · 중국판)도 반복 클립을 닫게 고쳐 재발 방지. 백업 02.Content/00.Blender/99.백업/loopseam_2026-11-30(glb 413 · 변환기 2, 367MB). ② 영상 화면 전체 1프레임 늦음 6번(스크롤 6.8 → 20.5px, 합은 정상 = 위치 스냅 아님) — 원인 미확정, Profiler 필요. ③ 점프 누른 프레임엔 점프 높이 0 이라 오르막 · 계단에서 발밑이 조금만 올라가도 바로 착지 → CharacterView.ShiftHop 오르는 중 0.3m(원작 서기 여유) 안은 시작 높이로 이어 오름 — 전 맵 공통(경사로 판정 32맵 포함). 클라 오류 0. Play 미검증."),
    _ds("피드백 #27 지하수로 → 지하주차장 탈출 안 됨 (12-01 1묶음)", "done", "12-01: 원인 = 원작 route flag 0(133 → 157 주차장 B3, 닫힌 문)을 무시해 늘 열림 → 저레벨이 Lv16 주차장에 들어가 갇힘(157 돌아가는 출구 없음 = 원작 같음). 원작 확인(중국판 hmzy.exe 0x6cccd0 · 0x6ced10 · 0x475107, 문서 04 §7). Shared RouteGateRules — 157 목표 퀘스트(125 등) 진행 중에만 열림(여는 조건 추정) · 서버 OnUseExit 거절 · 클라 안내/표지 숨김 · QuestNeedsMap 조사(4) 포함. 나머지 flag 0 출구 26곳은 결정 필요(04 §7-3). data · 프로토콜 변경 없음. 서버 빌드 0 · Shared 124/124 · validate · 클라 컴파일 0. Play 미검증."),
    _ds("피드백 #18 퀘스트 보상 아이템 능력치 안 보임 (12-01 1묶음)", "done", "12-01: 보상 칸 설명창 자체는 b964f0c(11-30)로 이미 수정 · v1.0.5~1.0.7-beta 포함. 남은 빈틈: 한국판 list_quest_item.gml 고정 능력치 미사용(565 · 615 선택 보상 3칸 동일 · 옵션 없이 지급) → gen_quests.py · quest_rewards.csv fixattr 열(해석 추정, 문서 40 §7 · 22 §2-6) · Shared ParseFix · 서버 지급 때 character_item_option · 클라 ItemExtraCache.FromQuestReward. 미션 결과 창 퍼펙트 보상 칸 설명창 추가. data 변경 → dataVersion 바뀜 = 클라 릴리스에 묶기. 이미 받은 565/615 소급 안 함. 서버 빌드 0 · Shared 124/124 · 클라 컴파일 0. Play 미검증."),
    _ds("피드백 #25 메인 화면에서 옵션 안 들어가짐 (12-01 2묶음)", "done", "12-01: 원인 = 시작화면 BootUI [옵션] 이 「아직 만들지 않았습니다」 알림만 → 게임 안 원작 설정 창(OptionPanel, option.xml) 연결(ESC = 취소, 화면 바뀌면 저장 없이 닫음). 시작화면에선 저장된 카메라 모드 표시(OptHelpSettings.LiveCamera · FollowCamera.PendingOrCurrentMode). 배경음 · 효과음 막대 있음(#23 참고, 기본 1.0 그대로). data · 프로토콜 변경 없음. 클라 컴파일 0. Play 미검증."),
    _ds("피드백 #32 퀘스트 포기 언제든 가능 (12-01 2묶음)", "done", "12-01 사용자 결정(원작 = 실패(5) 퀘스트만 [포기]): 휴대폰 퀘스트 창 [포기] · 서버 OnQuestGiveUp 이 Shared QuestRules.CanGiveUp(진행 · 달성 · 실패) 공용, 확인 상자 s_00594 유지, 처리는 실패 포기와 같음. 미션 클리어 퀘스트 포기로 진행자 없어지면 잡은 보스로 클리어 재판정(RecheckMissionClearAfterGiveUp). ESC [미션포기]는 원래 언제든. 문서 22 §4-9 · 30 M7. Shared DLL 바뀜 → 클라 · 서버 함께 배포. 서버 빌드 0 · Shared 129/129 · 클라 컴파일 0. Play 미검증."),
    _ds("피드백 #34 타격 · 스킬 이펙트 크기 (12-01 3묶음)", "done", "12-01: 원작 확인(중국판 exe 0x41e620 · 0x52b950 크기 인자 없음) = pps·ppi 크기 그대로, 리메이크도 같음(버그 없음, 문서 13 §8). 사용자 결정: render_profile.json effects hitFxScale 1.3(atkd_5_4 · 내 치명 critical) · skillFxScale 1.3(요괴병기 스킬, 플레이어만) — 입자 크기만, 판정 · 데미지 그대로. 원작 크기 유지: 몬스터 공격 · 피격 critical · 휘두름 궤적 atk_*_sl(사용자 확인 필요) · mob_die. 같이 고침 CritBurst OnTop. csv · 프로토콜 변경 없음. 클라 · 에디터 컴파일 0. Play 미검증."),
    _ds("피드백 N1 제노바 요괴병기 칸 자물쇠 표시 (12-01 3묶음)", "done", "12-01: 원인 = 원작 xml 자물쇠 그림(TAKESLOT · BANKSLOT / TAKEBACK · SOURCEBACK · BANKBACK / EMPTYPIC)을 안 숨김. 원작(중국판 exe 0x78ad6d · 0x794021 · 0x790612) = 데리고 다니는 칸 · 재료 칸 · 연성 칸 자물쇠 늘 숨김, 창고는 열린 칸 밖만(PETLOCK 0x78c826, 한국판 적용 추정). ArmBankTab · ArmCombineTab · CubePanel. 문서 18 §7-1. csv · 프로토콜 · 서버 변경 없음. 클라 컴파일 0. Play 미검증."),
    _ds("v1.0.8-beta 배포 — 피드백 6건 (12-01)", "done", "12-01 21:14: GitHub Pre-release v1.0.8-beta(게임 빌드 24 · 프로토콜 33) · 서버 game · api = 83704fb. /health ok · dataVersion eba29d1b · 마이그레이션 29 · 7777 ok. 포함 #27 · #18 · #25 · #32 · #34 · N1. Play 미검증."),
    _ds("기본 공격 · 스킬 궤적 이펙트 크게 (12-01 사용자)", "done", "12-01 사용자 결정 「기본 공격 및 스킬 궤적 = 좀 키워」: render_profile.json effects trailFxScale 1.3 — 휘두름 atk_*_sl(땅 · 점프) · 대쉬 atk_1_21_sl, 플레이어만, 캐릭터 중심(루트 x·z + 골반 높이) 기준 위치 · 크기 · 속도 × k(OriginalFx.ScaleAroundCaster). 스킬 궤적 ask_*_sl 은 skillFxScale 로 이미 1.3. 룩뎁 패널 「이펙트 크기」 슬라이더 3개. 판정 · csv · 프로토콜 그대로. 문서 13 §8-3. 클라 · 에디터 · 룩뎁 컴파일 0. Play 미검증(점프 공격 궤적 높이 함께 확인)."),
    _ds("원작 닫힌 문(route flag 0) 26곳 전체 적용 (12-01 사용자)", "done", "12-01 사용자 결정: RouteGateRules 표 22문(120→1008 · 121→119/1001 · 133→157 · 145→148 · 160→164 · 181→182~188 · 220→223 · 224→241 · 226→227 · 231→1018). 도착 맵만 보면 1차 퀘스트 40여 개 · 휴대폰 16개가 막혀 여는 조건 = ① 문 너머 구역(그 문으로만 가는 맵 포함) 목표 퀘스트 진행 중 ② 그 구역 휴대폰 퀘스트 전화 전(추정, 문서 04 §7-4). 열림 유지(사용자 확인): 212→236 비밀사당 · 700→701 요천교(원작 비샤포 [입장] 유료 미구현). 1차 퀘스트 1080개 막힘 0(테스트). 11-30 stash 버림(사용자 「원작 따라가」). csv · 프로토콜 변경 없음, 클라 변경 → 함께 릴리스. 서버 빌드 0 · Shared 151/151 · validate · 클라 컴파일 0. Play 미검증."),
    _ds("요천교(700 → 701) BP 유료 입장 — 비샤포 [입장] (12-01 사용자)", "done", "12-01 사용자 결정 「BP 써서 유료 입장」: 원작 비샤포(16) 16.xml dlg_1 [입장] · 700→701 flag 0 · 쓰러지면 튕겨 다시 열어야 함(dlg_2). 비용 · 패킷 원작 자료 없음 → 운영값 yocheon.entry.bp 기본 500 BP(섬 몹 평균 8 BP × 약 60마리, 관리자 웹 변경). Shared RouteGateRules.TicketGates · 서버 GameWorld.GateTicket(BP 차감 · 검증, 701~704 후송 시 700 + 닫힘, 서버 메모리) · 클라 확인 창 → 표지 · D 안내. 프로토콜 34(0x0726~0x0728) → 클라 릴리스. 문서 04 §7-5 · 25 §4-8. 서버 빌드 0 · Shared 155 · 클라 0 · admin compileKotlin · tsc. 12-01 일괄 커밋. Play 미검증."),
    _ds("비밀사당(212 → 236) 닫힌 문 · 대화/보고 NPC 여는 조건 (12-01 사용자)", "done", "12-01 사용자 결정 「제안대로」: 212→236 QuestGates(열림 유지 목록 비움). 여는 조건 ③ 대화 목표 · 보고 NPC 가 문 너머(진행 · 달성) + ② 확장 받을 수 있는 퀘스트 수락 NPC 가 문 너머. 새로 여는 퀘스트 = 비밀사당 9개뿐, 나머지 21문 변화 0(테스트 고정). 1차 1080 퀘스트 막힘 0. 추정. 문서 04 §7-4 · §7-6. 12-01 일괄 커밋. Play 미검증."),
    _ds("피드백 #21 · #31 · #1 미션 흐름 (12-01 일괄)", "doing", "12-01: #21 버그 아님 — 원작 Quest/201 Lv21 · 선행 없음 → 203 · 204(미션 9 미션퀘), char 6 레벨이 미션보다 앞섬(경험치 B안 미적용), 22 문서 §16. #31(b) 고침 — 포기 후 다시 시작하면 막다른 1011 → Shared MissionFlowRules.ArrivalTarget · 서버 MissionFlowOnArrive 도착 3초 뒤 줄기 퀘스트 필요 방으로 이동(추정, C2 §2-3). #31(a) 미해결 — 60110 열차 지붕 3.84m, JumpHeightScale 0.77 = 발 최고 3.31m 로 못 오름(0.77 근거 계산 오류, 못 닿는 맵 8) → 0.90 권장, 사용자 결정 대기. #1 버그 없음(211 미완료) + 필드 21맵 [시작] 서버 거절(NearPortal 마을만) 고침. csv · 프로토콜 변경 없음. Shared 167 · 빌드 0. 12-01 일괄 커밋. Play 미검증."),
    _ds("피드백 #35 타격 판정 · #37 사다리 중 스킬 (12-01 일괄)", "done", "12-01: #35 원인 = 서버가 고른 대상이 죽었거나 사거리 밖이면 기본 공격 한 타 전체 거부 · 몸 겹침 1cm · 스킬 single = 가장 가까운 1마리(질풍도 3타 1~2마리). 원작(중국판 exe 스킬 패킷 0xc1f 대상 없음 · 최대 타격 수 칸 없음) → Shared SkillAreaRules(원 · 한 바퀴 이상 도는 11종 = 둘레 원 · single = 앞 반원 · line, 전부) + 겹침 1.0m, 서버 · 클라 예측 같은 수학(반원 · 겹침 · 폭은 추정). tuning.csv basic.overlap_cm · skill.max_targets → 클라 릴리스. 문서 38 §5. #37 원작(0x41f181 · 0x41f6c7) 사다리 중 스킬 · A 키 처리 없음 → 클라 무시 · 사다리 잡을 때 MoveState.Climb · 서버 SkillFailReason.Climbing 거절, 문서 08. Shared 167 · 빌드 0. 12-01 일괄 커밋. Play 미검증."),
    _ds("피드백 #20 컷씬 · 보스 사망 순간 음소거 · #23 소리 큼 (12-01 일괄)", "done", "12-01: #20 원인 = GxAudio 가 매 프레임 맵→곡을 다시 골라 장면 무대 맵 · 맵 꺼짐 때 곡을 끄고 처음부터 다시 틂 + 곡 표 7맵뿐(보스 맵 등 무음). 원작(중국판 exe 0x553290) 곡은 맵 불러올 때만 바뀜 · 장면/보스 처치는 안 건드림 · 장면 중 3D 소리 2D. tools/ui/extract_exe_sounds.py → map_bgm.txt(450맵). #23 원인 = 리메이크 3D 소리 카메라 기준 30m + 몬스터 음량 1.0(원작 0.5) → 원작 0x548dc0 규칙(내 캐릭터 기준 · 최대 거리 6 · 거리 감쇠) · mob_sound.txt(699줄), 남이 친 피격음 0.5(메인). 볼륨은 [확인] 때만 저장. 기본값 1.0 유지. 결정 필요: 좌우 위치 · 장면 중 옵션 볼륨 · 기본값. csv · 프로토콜 변경 없음. 클라 빌드 0. 12-01 일괄 커밋. Play 미검증."),
    _ds("피드백 #33 상점 의류 구매 개편 · #38 퀘스트 보상 경험치 아이콘 (12-01 일괄)", "done", "12-01: #33(사용자 결정, 원작에 없던 기능) 의상 파는 상점(7 · 21)만 shop.xml 원작 의류 탭(머리~신발 + 6번 「전체」) · 남/여 · 이름 검색 · 레벨 → 가격 정렬 · 입어보기 창 ShopCostumePreview(지금 옷 + 고른 옷, 회전, 성별 다름 빨강 · 레벨 부족 주황). 23 문서 §11, 시안 시안_상점_의류_2026-12-01.html. #38 원작 dlg.xml 보상 칸 = 실행 중 아이콘 → 한국판 list_item 110000040 「경험치」 · 110000030 「돈」 아이콘(끼우는 코드는 추정), 휴대폰 창은 원작대로 글만. csv · 프로토콜 · 서버 변경 없음. 클라 빌드 0 · UIBIG 0. 12-01 일괄 커밋. Play 미검증."),
    _ds("런처 피드백 #40 릴리즈 목록 · 공지사항(어드민 CRUD) · #42 피드백 메뉴 QA / 정보공유 (12-01)", "doing", "12-01 사용자 구두 → 게시판 #40 · #42(김버깅): 런처 릴리즈 노트 목록 · 공지사항(어드민 CRUD) · 피드백 QA / 정보공유 분류(기존 글 QA). DB 마이그레이션 · API · admin-server · admin-web · 런처. 작업자 진행 중."),
    _ds("런처 피드백 #41 NPC · 몬스터 도감 (12-01)", "done", "12-01: 런처 「요괴병기 도감」 탭 → 「도감」 + 칩 요괴병기 101 · NPC 20 · 몬스터 482(ShowcaseView.DogamNpcMob.cs, showcase.json npc_dogam · mob_dogam, gen_showcase.py, 1차만). NPC 인사말 · 있는 곳별 기능 · 퀘스트 · 상점 링크, 몬스터 레벨 · 보스 · BP(기본값) · 나오는 곳 · 드롭 이름. 그림 = 변환 모델 렌더 PNG 146장(원작 가공물 — 커밋 여부 사용자 결정, 기존 아이콘 440장과 같은 처지). 그림 없음 1(피망치 로기통). 런처 빌드 0/0. 런처 릴리스만. 12-01 일괄 커밋. 런처 화면 미검증."),
    _ds("피드백 N2(#39) 전화 대화창 · 요괴병기 진화 중 몬스터 데미지 (12-01 사용자 대화)", "done", "12-01: 기존 보호(Player.Safe) 중 전화만 빠짐 — 수락 · 공격 요청에서 보호 해제, 전화 대화창은 클라 공격 입력 안 막힘, 보고 전화 보호 없음. SafeKind.Phone(프로토콜 35): 울림 30초 → 대화창 닫힐 때까지(최대 180초), 서버가 건 전화만 · 전화 하나에 한 번, 대화창 중 공격 거절 · 클라 입력 잠금. 진화 = 기존 보호 정상, 장면 끝 알림 번호 확인 + 보호 중 패시브 지속 피해 취소. L 창에서 다시 연 전화 대화는 보호 안 함(결정 필요). 문서 27 · 22 §4-3. Shared 167 · 빌드 0. 12-01 일괄 커밋. Play 미검증."),
    _ds("사용자 결정 반영 — 점프 0.90 · 사운드 원작(pan 가운데) · 도감 그림 커밋 (12-01)", "done", "12-01: JumpHeightScale 0.77 → 0.90(445맵 · 조사 지점 새로 못 닿는 곳 0, 60110 지붕 여유 ≥0.17m, 서버 변경 없음). 사운드: pan 가운데(사용자 중요) · 장면 중 옵션 안 곱함 · intro 뒤 bgm_1 처음부터 · 230321 등 bgm_11 반복음 · m_atkd_3 · 33 음량 1.1. 도감 그림 146장 커밋. 클라 빌드 0. Play 미검증."),
    _ds("v1.0.9-beta 배포 — 피드백 일괄 · 런처 공지/릴리즈/도감/QA·정보공유 (12-01)", "done", "12-01 23:07: GitHub Pre-release v1.0.9-beta(게임 빌드 25 · 프로토콜 35) · 서버 game · api · admin = cffc602. /health ok · dataVersion 85738df4 · 마이그레이션 30(031 공지 · 피드백 분류) · 7777 ok · 관리자 ok. 게시판 #30 정보공유로 옮김. Play 미검증."),
    _ds("피드백 #43 상점 입어보기 캐릭터 크게 · #44 캐릭터 선택 화면 의상 미적용 (12-01)", "done", "12-01: #43 입어보기 창 220×510 · 3D 칸 200×410, 캐릭터 몸 높이(모자 포함)에 맞춰 칸을 채움(Refit · 정사영). #44 원작(hmzy.exe 0x581a87 · 0x4129d0) 로비도 입은 옷 → API /characters Costumes · LobbyStage.SetCostumes, 씬 만들기 다시 필요. 프로토콜 · DB 그대로. Api 19 · Shared 167 · 빌드 0. 백수의왕사자 Lv25 → 16(미션 6 적정 상한) · 경험치 0 · 스탯 10/90/10/10/10(CHAR_EDIT 143). Play 미검증."),
    _ds("피드백 #45 맵 이동 · 아이템 줍기 알림 = 관리자 알림 방식 일시 표시 (12-01)", "done", "12-01: TownHud.Toast(관리자 알림 Banner 와 같은 모양, 연달아 오면 아래로 쌓임 최대 5). 맵 이동 = 노랑 34px 2.5초(채팅에서 뺌), 조사 Euro 끝 숫자 · 괄호 처리(지하수로2로). 드롭 줍기 = 원작 s_01982 「○○ 아이템을 획득하였습니다.」 초록 24px 1.5초(콤보 밑 줄에서 옮김). 돈 · BP 새 알림 없음. 프로토콜 · 서버 그대로. 클라 빌드 0. Play 미검증."),
    _ds("피드백 #46 퀘스트 보상 칸과 아이콘 위치 어긋남 (12-01)", "done", "12-01: 원인 = 원작 dlg.xml 좌표 자체가 어긋남(돈 아이콘 180~230 vs 테두리 190~252 = 16px 왼쪽, 그 밖 1px). QuestDialogPanel.AlignRewardCells — 테두리 원작 그대로, 아이콘 한가운데 · 돈 글/값 테두리 가운데 · 개수 아이콘 오른쪽 아래. 휴대폰 아이템 칸도. 미션 창은 어긋남 없음. 22 문서. 클라 빌드 0 · UIBIG 0. Play 미검증."),
    _ds("피드백 #47 건물 오브젝트에 대고 누르면 걸음 느려짐 (12-01)", "done", "12-01: 원인 = LocalPlayer 가 Slide 뒤 실제 이동을 _vel 로 되먹여 가속 반복(60fps 1.41 · 144fps 0.59 m/s, 재생 배율 0.55 고정). 원작(중국판 0x68b140 · keepout 0x68adc0 · 0x68b620) 좌표만 막고 속도 그대로 → 되먹임 삭제(3.54 m/s · 배율 1), RemoteEntity 정면 막힘 배율 1. 35 §9. 프로토콜 · 서버 그대로. 클라 0 · Shared 167. Play 미검증."),
    _ds("피드백 #48 상점 이름 검색창 정렬 · 포커스 · 크기 · #49 평상시 Enter → 채팅창 포커스 (12-01)", "doing", "12-01 사용자 구두 → 게시판 #48 · #49(김버깅) = GitHub #6 · #7. #49 는 11-30 「Enter 로 채팅창 포커스」 수정 뒤에도 마우스 클릭이 필요하다는 재발. 12-02 작업자 진행 중."),
    _ds("피드백 #50 능력치(힘 · 기 · 체 · 속 · 인)가 공격 · 요괴병기 스킬 · 속도에 반영되는지 (12-01)", "done", "12-01 사용자 구두 → 게시판 #50: 원작 = 기 → 요력 → 요괴병기 스킬 공격력, 힘 → 기본 공격(+치명타?), 속 → 공격 속도, 체 · 인 → 관련 능력. 계열별 육성(대검 힘 · 이도 기 · 세검 속). 지금 계산 확인 · 원작 공식대로 조절. = GitHub #12 + #14(스킬 거리별 감소 끝 40). 12-02 구현: 힘 4(기본 공격만) · 기 25(스킬 요력 몫 elem_coef · elem_flat — skills.csv 새 열) · 속 치명 0.32%p(상한 100%) · 치명 배율 +0.008(상한 2.2) · basic.dmg_pct 400 · 패시브 안 B(근육 · 차크라 % · 계열 n×10%) · 몬스터 HP 재생성(고른 기본 2타 + 스킬 0.5회) · 스킬 범위 끝 40% 직선 감소. 빌드 · Shared 175 · DataTool 통과, 데이터 바뀜(클라 릴리스와 같이), Play 미확인."),
    _ds("피드백 #51 진화로 얻은 요괴병기 도감 · 생성 자동 등록 (12-01)", "done", "12-02 (GitHub #9, 사용자 지정 · 원작 근거 없음 — 원작 등록 경로는 GX-Seed 뿐): 요괴병기를 얻는 모든 경로 = 아이템 지급 공통 지점(InsertLog +줄)에서 character_arm_dogam INSERT IGNORE(GameWorld.ArmDogam.cs) → 진화 · 합성 · 연성 · 드롭 · 관리자 지급 · 상점 · 거래 · 쪽지 · 마켓 · 교환 · 퀘스트/미션 보상 · 튜토리얼 고르기. 커밋 뒤 메모리 도감 · 칭호 「N레벨에 M개 등록」 · 클라 S2C_ArmDogamAdded 0x034C(프로토콜 35 → 36) — 메뉴 다시 안 열어도 J 도감 · 생성 목록 갱신. 임시 시작 요괴병기 10001 은 제외. 마이그레이션 032 기존 캐릭터 보정(가진 것 + 진화 기록, 운영 DB 읽기: 새 20줄 · 6명). 18 문서 §7-2. 서버 빌드 0 · 클라/에디터 0 · Api 19/19 · validate 통과 · Shared 164/168(실패 4 = 다른 작업자 밸런스 진행 중 StatCalc/패시브). 서버 · 클라 같이 배포 필요. Play 미검증."),
    _ds("GitHub #2 클리어 미션 재도전 = 처음부터 · 미션 맵 자유 이동 · 최종장 도달 / #3 쇼핑타운 전화 안내 (12-02)", "done", "12-02: #2 클리어한 미션(okquest 완료)은 #31 이어 하기 이동 안 함 → 시작 맵부터, 끊긴 구역 · 막다른 방은 원작 첫 진행의 퀘스트 흐름 이동을 「목표 몬스터 처치 · 방 도착」 계기로 재사용(Shared MissionFlowRules.ReplayRoute, 서버 GameWorld.MissionReplay.cs — 추정 · 사용자 제안, C2 문서 §2-4). 1차 미션 · 미궁 전부 모든 조립된 방에 닿음(Shared 테스트). #3 전화 온 휴대폰 퀘스트 안내 = 원작 s_00563 「맵의 NPC에게 간다」(클라). 프로토콜 · data 변경 없음. 서버 sln · 클라/에디터 오류 0, Shared 175/175, DataTool 통과. Play 미검증."),
    _ds("GitHub #1 맵 이름 상자 제거 · #13 아이템 획득 알림 아이콘 + × N 개 (12-02)", "todo", "12-02 사용자 「추천대로」: #13 시안 2판 기본값(아이콘 44 · 수량 30 · 이름 18 파랑 · 문장 15 · 위 17%). UI 작업자 끝난 뒤 시작(TownHud 겹침)."),
    _ds("GitHub #8 릴리스 노트 플레이어용 · 런처 줄바꿈 · #10 머독 보스전 소리 리미터 (12-02)", "done", "12-02 작업자: #8 publish_release · release.ps1 -NotesFile(md) 추가, 런처 릴리즈 노트 ## 소제목 · - 글머리표(내어쓰기) · 빈 줄 간격 표시(런처 빌드 0). #10 원작 음량 그대로 + 최종 출력 리미터 GxAudioLimiter(−1 dBFS, 겹칠 때만 눌림 · 원작 Miles 64칸 근거 10 문서 §9-6), 클라 빌드 0. 미검증: Play(미션 7 머독) · 런처 화면."),
    _ds("게시판 #54 가방 정렬 — 종류별 · 수량 내림차순 (12-02, GitHub #15)", "done", "12-02 작업자: 원작 = 한국판 정렬 없음 · 중국판 [정리] CLEANUP 5666 → 패킷 0x241f(가방 전체 서버 정리, exe 0x71a932), 순서 규칙은 원작 자료 없음 → 사용자 사양 + 추천(31 문서 §9). Shared BagSortRules(회복 HP→GP · 시드 레벨 · 요괴병기 · 퀘스트(지금 해당 없음) · 의상 장비 칸 순 → 착용 레벨 · 재료 개수↓ · 기타 이름 → 개수↓ / 수량순 = 칸별 개수↓) · C2S_BagSort 0x0371 · InventoryReason.Sort 10(프로토콜 36 그대로) · 서버 한 트랜잭션 재배치 · 가방 창 아래 오른쪽 단추 2개(원작 알약 단추). 서버 0 · Shared 179/179 · validate 통과 · 클라/에디터 0 · UIBIG 넘침 0. data 변경 없음, 서버 · 클라 같이 배포. Play 미검증."),
    _ds("게시판 #55~#60 피드백 원인 분석 (12-02 오후, 백수의왕사자)", "doing", "12-02: #55 가방 → 요괴병기 증폭옥 칸 끌어 놓으면 버리기 확인 · #56 창고 아이템 설명 안 뜸 + 창고 정렬 요청 · #57 시간제한 퀘스트 타이머가 왼쪽 UI 와 겹침 · #58 미션 8 지하철 승강장 뒷배경 바닥 안 그려짐 · #59 캐릭이 너무 셈(몹 약함, v1.0.11 밸런스 뒤) · #60 NPC 퀘스트 여러 개 중 하나 수락하면 나머지 사라짐. 분석 끝(12-02 저녁): #55 증폭옥 장착 기능 없음 + 열린 창 위 놓기 = 버리기로 판정 · #56 창고 툴팁 = 런타임에 안 뜨는 tooltip 속성(소마 · 강화 창 · 교환 보상도), 정렬은 BagSortRules 재사용 + 새 패킷 · #57 quest_time.xml rect 만 있는 창을 (0,0) 에 놓음 → 원작 (395,126) · #58 원작 map_103 에 선로 바닥 없음 + 설정 창이 맵 bgcolor 를 룩뎁 회청색으로 덮어씀 · #59 과렙 테스터 = 유지(→ #16) · #60 동시 10개 꽉 차면 목록 조용히 숨김. 이슈 등록 · 수정 전."),
    _ds("용아(너클) 합체 뒤집힘 — Shift 공격 · 공격 중 방향 전환 · 스킬 뒤 (12-02 사용자 발견)", "done", "12-02 작업자: 원인 = 손 무기 XA_ARMS 를 WrapMode.Once 로 재생 → 끝나는 순간 Unity 가 첫 프레임 자세로 되돌림(용아 xa50001 Dummy02 90°, 너클 50010 · 50015 · 50016 · 50018 · 50020 은 170~180°). 너클 XA_ARMS 2.5초라 합체 잠금이 풀리는 3.17초(남) · 3.20초(여)에 바뀌어 액션 뒤 뒤집힘으로 보였음. 액션 · 360 이동과는 무관. 고침 CharacterView: XA_ARMS · XA_PET ClampForever, 연출 없이 합체(입장 · 남) · 무기 생성 땐 원작 쉬는 자세 XA_STAND(중국판 0x432124). 5계열 공통 코드(KR 무기 101종 중 ARMS 첫≠끝 20° 넘는 것 세검 10 · 이도 8 · 대검 11 · 탑승 3 · 너클 18), 남녀 차이 없음. 클라 빌드 0. Play 미검증."),
    _ds("미션 안에서만 권장 레벨 초과 능력치 제한 (12-02, GitHub #16 · 게시판 #59 파생)", "done", "12-02 작업자 구현(사용자 확정 · 원작에 없음): 미션 방(본편 · 미궁 MissionRun)만, 클리어 미션 재도전도 같게. 기준 cap_level = 미션별_적정_레벨.md §1 적정 최소(미션 3 = 8 · 8 = 19), 표에 없는 미션 · 미궁 = 진입 + 2 → gen_missions.py 가 missions.csv 새 열로(표 이름 · 진입 레벨 대조, 안 맞으면 멈춤). Shared MissionLevelCapRules: ① 레벨 차 보정 레벨 = min(레벨, cap) ② 피해 × (1 − 3% × 초과), 바닥 70% — tuning.csv mission.overlevel_pct · overlevel_min_pct + live_override(관리자 검사). 서버 GameWorld.DamageBalance.cs PlayerRoll · ArmDotRaw 한 곳(기본 · 스킬 · 대쉬 · 패시브 지속 피해). HP · 방어 · 받는 피해 · 경험치 · 드롭 그대로. 미션 시작(First) 때 노란 알림 「권장 레벨 초과 — 능력치가 제한됩니다」 1회(서버 판단 → 기존 S2C_SystemNotice 노랑, 클라는 그 문장을 맵 이동 알림과 같은 Toast 로 · 프로토콜 그대로). 추가(사용자 지정): 관리자 새 화면 「미션 보정」 미션마다 라디오 보정 있음(기본) / 없음 = 운영값 mission.overlevel.{미션} 0, 배포 없이 반영 · 보정 없음 미션은 ① ② · 안내 모두 없음. admin-web tsc · lint · build 0. 재계산: 같은 레벨 고른 배분 변화 0 · Lv25 기 몰빵 미션 8 일반 몹 스킬 175→116% · 기본 2.57→3.88타(합 ×0.66). 서버 0 · Shared 183/183 · validate(dataVersion d44aa01b…) · 클라/에디터 0 · admin 0. data 바뀜 → 클라 릴리스와 같이. Play 미검증."),
    _ds("GitHub #19 타이머 위치 · #20 선로 바닥 · 바탕색 · #21 퀘스트 목록 가득 (12-02, 게시판 #57 · #58 · #60)", "done", "12-02 작업자: #19 OriginalPanel = posoption · ptterm 없으면 partition rect 왼위가 위치(원작 엔진 규칙) → quest_time (395,126). 원작 UI xml 전수(한국판 406 · 중국판 522 · 반입 94) 중 반입된 해당 창은 quest_time 하나. #20 ② 설정 창 미리보기 · 취소 · 닫기 · 룩뎁 재적용 뒤 맵 안이면 원작 bgcolor 다시(TownController.ReapplyMapBackground). ① 사용자 결정 선로 바닥판: Editor/TrackPitFloor.cs — map_103 계열 5맵(103 · 50103 · 51103 · 60103 · 80103) 조립 때 x −155~25 · z −23.2~−3.5 · y −1.0 판 한 장, s_ffloor_03 맵 재질 × 0.35 · 윤곽선 끔, 콜라이더 없음. zfight_lint TRACK_FLOOR 같은 값 → 5맵 분리 후 0쌍(판 관련 쌍 0, 판 없을 때와 분리 결과 같음). #21 목록 꽉 참(−16)도 NPC 목록 · 머리 위 ! · 안내 · 휴대폰 목록에 보임 → 수락 때 s_01938, 전화 퀘스트는 서버가 퀘스트마다 접속 중 한 번 −16 → 클라 s_01961(추천, 22 문서 §17). 프로토콜 · data 변경 없음. 서버 0 · Shared 183/183 · validate 통과 · 클라/에디터 0. 사용자 Unity: 5맵 재조립 + 씬 만들기. Play 미검증."),
    _ds("시티맵 열린 미션에도 권장 레벨 안내 (12-02, GitHub #22)", "done", "12-02 작업자(사용자 요청 · 원작에 없음): 잠긴 미션 열림 조건 안내와 같은 창(원작 설명창 틀) · 같은 제목 · 같은 색 — 열린 미션 단추에 마우스를 올리면 「권장 레벨 Lv. 8~10 (지금 Lv. N)」, 누르면 원래대로 미션 정보 창(원작 「Lv. %d」 그대로). 범위 = missions.csv 새 열 rec_min · rec_max(gen_missions.py 가 미션별_적정_레벨.md §1 적정 범위로, 「40 이상」 = rec_max 0, 표에 없는 미션 · 미궁 = 진입 ~ 진입+2) · DataTool 검사. 서버 0 · Shared 195/195 · validate 통과 · 클라 0. data 바뀜 → #16 과 같은 클라 릴리스. Play 미검증."),
    _ds("GitHub #17 증폭옥 요괴병기 슬롯 장착 · 가방 놓기 판정 / #18 창고 설명창 · 정렬 (12-02, 게시판 #55 · #56)", "done", "12-02 작업자: #17 ① 가방 끌어 놓기 — 받을 수 없는 열린 창 위면 취소 + 안내, 게임 화면 위일 때만 버리기 확인. ② 증폭옥(원작 list_item 240줄 · G 창 PETEQUIP1~3) 장착 구현: 캐릭터 공용 3칸(container 4) · 같은 종류 한 칸 · 사용 레벨 attr 범위 · 효과 fixattr ‰(물공/요공 +20~100%, 물방/요방 +20~50%) · 내구도(물공 타격 · 요공 스킬 타격 · 방어 피격마다 1, 0 이면 사라짐) — 빈 값은 추천안(18 문서 §9, 추정). 가방 오른쪽/두 번 클릭 · 끌어 놓기 = 장착, 칸 오른쪽 클릭 = 해제, 설명창 줄. 쓴 증폭옥 거래 · 쪽지 · 마켓 거절. #18 창고 칸 · NPC 기능 창 칸 · 교환 보상 칸 설명창 = 가방 ItemTip, 창고 [종류별/수량순 정렬](BagSortRules 공용 · 서버 SortContainer). 프로토콜 37 · migration 033. 서버 0 · Shared 테스트 통과 · validate 통과 · 클라/에디터 0 · UIBIG 넘침 0. Play 미검증."),
    _ds("미궁 · 미션 방 출구 표지 — 비샤포 가는 문이 안 보임 (12-02, GitHub #24)", "done", "12-02 작업자: 악마의 발톱1(10010002) 801 달성 뒤 보고 비샤포(10011016)는 악마의 발톱2(10010003) — 미궁 끝 문(−20, −93)으로 감, D 안내 · 이동은 됐지만 화살표 · 이름이 없었음. 사용자 결정: 자동 이동 안 함(만들었던 변경 되돌림), 일반 맵처럼 표지만. 원인 ① PortalMarkers 가 원작 cfg route 로만 표지 → route 없는 미션 규칙 출구 117곳(미궁 3 · 본편 다수) 표지 없음 ② 미궁 6방(10010003 · 10020003 · 10070913/4 · 10080916/7) route 자리가 한국판 cfg 기준이라 중국판 맵 판 문에서 25~130m 어긋남. 고침 = 클라 PortalMarkers 만: 3m 넘게 어긋나면 출구 가운데, 미션 방 route 없는 쓸 수 있는 출구에 같은 화살표 + 도착 방 이름(추정). + DataTool 검사(미션 퀘스트 달성 방 → 보고 NPC 방 길 · 흐름 이동 없음 = 오류, 지금 0). data · 서버 동작 · 프로토콜 변경 없음 → 클라 릴리스. 04 문서 §8. Play 미검증."),
    _ds("데미지 랜덤 범위 플레이어 0.8~1.2 · 몬스터 0.8~1.0 + 정보창 공격력 최소~최대 (12-02, GitHub #25)", "done", "12-02 작업자(사용자 확정 · 원작 굴림은 서버라 자료 없음): Shared CombatFormula 공통 상수 0.9~1.1 없앰 → DamageVarianceRules(tuning.csv combat.player_var_min/max_pct 80 · 120 · combat.mob_var_min/max_pct 80 · 100 + live_override, 관리자 검사 · 짝 키 최소 ≤ 최대 · 관리자 웹 운영값 한글 이름). 서버: PlayerRoll(기본 · 대쉬 · 스킬 · 다단 한 타씩) · MonsterHit(일반 공격 · 보스 패턴 — 몬스터 피해 경로 전부) · 요괴병기 패시브 지속 피해 틱마다 굴림(예전 고정). Y 정보창 물리공격 · 요력공격 「최소~최대」(클라 tuning.csv 범위 — 운영값 전달 메시지 없어 운영값 변경은 화면에 안 보임, 프로토콜 그대로). 분포(미션 3~22 고른 배분 기본 공격): 2타 3.1→4.7% · 3타 60.6→59.0% · 4타 36.3→36.3% · 평균 3.33→3.32, 받는 피해 평균 −10%. 서버 0 · Shared 201/201(새 DamageVariance25Tests 6) · validate(dataVersion 0169ad7c…) · 클라/에디터 0 · UIBIG 넘침 0 · admin compileKotlin 0 · admin-web tsc 0. data 바뀜 → 클라 릴리스와 같이. Play 미검증."),
    _ds("맵 이동할 때마다 파열음 (12-02, GitHub #26)", "done", "12-02 작업자: 원인(확정 — 코드 · 로그 · 오프라인 시뮬) = #10 리미터를 씬 카메라 리스너마다 붙여 맵 이동(씬 로드)마다 리미터가 없어졌다 새로 생김 → 늦춘 3 ms 버림 + 새 리미터 3 ms 0 출력 = 곡 · 반복음이 「소리 → 0 → 소리」(표본 변화 곡 자체의 25배). 로그: 「dB 눌렀음」은 던전 전투 중만, 마을 이동 수십 번엔 0 → 누르는 것과 무관. 고침(클라만): GxAudio 영구 리스너 + 리미터 하나(씬 카메라 리스너 끔, 모든 소리 2D) · 리미터 장치 변경 때만 재준비 + 10 ms 올림 · 새 GxDeclick 으로 곡(0x548c00) · 맵 반복음 · 튜토리얼 반복음을 15 ms 줄인 뒤 Stop(새 곡 바로 처음부터 — 원작 흐름 · 음량 · pan 가운데 그대로). 시뮬: 교체 변화 0.30 → 없음, 곡 끊김 0.045 → 0.012(곡 자체 수준), 혼자 나는 소리 표본 그대로. 13~20 dB 누름 = 전투 중 같은 소리 여러 사본 동시(원작도 제한 없음) — 리미터가 맡는 정상 상황. 클라 0 · 에디터 기존 TrackPitFloor 2 만. data · 프로토콜 변경 없음. Play 미검증."),
    _ds("색 있는 안내 채팅 → 화면 위 알림 · 맵/퀘스트 이름 작은따옴표 · 보스 창 위 가운데 (12-02, GitHub #27)", "done", "12-02 작업자(사용자 지정 + 정정 「색 있는 안내만, 흰 줄은 채팅」): 「새로운 맵이 열렸습니다.」 · 「던전으로 이동합니다…」 · 비미션 던전 클리어(노랑) · 퀘스트 달성 · accept_sys · finish_sys(하늘) · 포기(빨강)를 채팅 대신 TownHud.Toast(맵 이동 알림 자리 · 쌓임 그대로, 퀘스트 줄 28px · 3초). 수락 · 완료 · 보상 · 조사 성공(흰) · 운영 공지 · 파티 · 귓속말 · 거래 · 오류는 채팅 유지. 맵 이름 「'○○'(으)로 이동하였습니다.」 · 퀘스트 이름 「'제목' 퀘스트 …」 · 서버 운영 이동 카운트다운 문구 따옴표(프로토콜 그대로). 보스 정보 창 원작 오른위 → 위 가운데(OriginalPanel.OverridePos 새로, 위 90px · BACK 가운데), 떠 있으면 위 알림이 그 아래로 비킴(TownHud.TopCenterReserve). 04 · 09 · 22 · 23 문서 · 체크리스트 F. 클라/에디터 0 · 서버 sln 0 · UIBIG 넘침 0. Play 미검증."),
    _ds("레드윙 · 매그넘 형태 변환(이도 활 · 대검 총) + 형태 전용 스킬 (12-02, GitHub #23 · 게시판 #61)", "done", "12-02 작업자: 원인 = 형태 전환 미구현 + 스킬 조건이 보통 스킬(form 0)만이라 서버가 형태 전환(210000000 · 310000000)과 형태 전용 스킬(섬전궁 · 머신건 등)을 모두 거절. 무사시는 원작에도 형태가 없어 정상. 원작(중국판 exe) 칸 규칙 0x73ff50 · 전환 함수 0x433240 · comb/sepr 이벤트 · 형태 동작 0x4181a0 그대로 구현: Shared WeaponFormRules · 서버 GameWorld.WeaponForm(맵 도착 Sync) · 클라 CharacterView.WeaponForm(동작 · 무기 · 소리 · awt/dis_awt · 이도 xb 다시 붙이기) · ComboTiming 형태 표 · 못 쓰는 칸 어둡게 + 「아직은 사용할 수 없습니다.」. 해당 13종(이도 7 · 대검 6). 프로토콜 · data 변경 없음. 빌드 · validate · 테스트 203 통과, Play 미검증."),
    _ds("런처 도감 아이템 드롭 찾기 · 몬스터 드롭 전부 · NPC 미션 맵 (12-02, GitHub #30)", "done", "12-02 작업자: 계기 = 「앨리오의 나무조각」 은 미션 5 징벌의 앨리오(Lv 13)만 드롭. 도감 칩 「아이템」 추가 — 아이템 · 몬스터 이름 검색 + 종류 칩 → 떨어뜨리는 몬스터(이름 · 레벨 · 나오는 곳, 누르면 몬스터 상세). 몬스터 상세 드롭 = 전부(예전 12개 자르기로 재료가 안 보였음) · 같은 이름 번호별 드롭이 다르면 레벨 · 나오는 곳별로 나눔. NPC 미션 만남 줄에 미션 안 맵 이름. 확률 숫자 없음(live_override). 데이터 = gen_showcase.py drop_items(249가지, 1차 · 배치된 몬스터만), 아이콘 새로 안 넣음. 런처 빌드 0 오류 · 화면 미확인(사용자 확인)."),
    _ds("관리자 몬스터별 드롭표 메뉴 — 아이템별 드롭률 변경 · 드롭 안 함 (12-02, GitHub #29)", "done", "12-02 작업자: 관리자 왼쪽 메뉴 「몬스터 드롭」(admin-web /drops) — 몬스터 목록(번호 · 이름 · 레벨, 이름/번호 검색, 20개씩) → 그룹별 표: 아이템 · 개수 · CSV 확률 · 지금 실제 확률(min(1, 그룹 chance × drop.mult) × weight 몫, 콘텐츠 단계로 빠지는 2차 아이템 반영) · 덮어씀 · 확률 % 저장 · 드롭 안 함 · 되돌리기. 저장 = 같은 그룹 다른 아이템 실제 확률 그대로 두게 그 아이템 weight · 그룹 chance 를 다시 계산(관리자 서버 DropTableController · DropMath, 그룹 합 100% 초과 · 그룹 chance 1 초과 한글 거절) + SETTINGS_RELOAD. 새 운영값 drop.{몬스터}.g{그룹}.w{아이템}(0 = 드롭 안 함): 게임 서버 RuntimeSettings 파싱(0~10억) · drops.csv 줄 검사(없으면 Error 로그) · 다시 읽기 로그 한글 · Shared DropRoller 실수 weight 굴림(덮어쓴 그룹만, 나머지는 예전 난수 순서 그대로). 관리자 OverrideController 키 검사 · 운영값 화면 한글 「드롭 weight — 몬스터 · 아이템」. 서버 sln 0 · Shared 208/208(새 DropItemWeight29Tests 5) · admin compileKotlin · compileTestKotlin 0 · DropMathTests 5/5 · admin-web tsc · eslint 0 · openapi → api-types 재생성. data · 클라 · 프로토콜 변경 없음 → game · admin · adminweb 배포만. 화면 · 게임 반영 미검증(로컬 실행 안 함)."),
    _ds("미션 9 「빌딩」 맵 렌더링 안 됨 = 빌딩 지붕 대신 건물 사이 아래 −19.85m 에 섬 (12-02, GitHub #28)", "done", "12-02 작업자: 테스터 캡처(방 「빌딩」 90149, 바닥 회녹색 · 벽 짙은 회색 · 위 검정) = 원작 맵 판 map_149 의 안개 그림 아랫부분. 프리팹 · 씬 · 빌드 등록 · 머티리얼 · 텍스처 · UV · 셰이더 11방 모두 정상(참조 누락 0). 원인(확정 — floor_check 모델): 서버는 x · z 만 보내고(EntityInfo 높이 없음) 클라 입장 높이가 0 기준 아래 레이 → 바닥 44m 지붕 칸(90149 입장 · 출구 2148 · 2156)에서 −19.85m(m_build_03 윗면)에 섬. 같은 원인 전수(maps.csv 446맵 입장 · 출구 도착 점): 149 · 148(빌딩1 −4.01) · 220/160220/240220/241220 출구 2223 · 176/140176/230176 · 179/140179 · 197/150197 · 202/150202/220202 · 203/150203/220203 · 250213 · 110908/111908 · 60110/80110 출구 2111 → 원작 칸 바닥 높이로. 고침(클라만): MapWalkArea.ArrivalFloor(그 자리 출구 칸, 없으면 rangelist 순서 첫 칸 바닥) · GroundHeight.SampleArrival → 내 입장 · 부활 · 남 캐릭터/몬스터 등장 · 보스 경고 · 출구 표지(route y = 칸 바닥 + 1.2, 71건 확인). 칸 바닥 0 이하 점은 예전과 같은 값(바닥 0~1.2 점 42 차이 0). 미니맵 = 원작 빌딩 그림(pic3 1·1) 정상. 프리팹 · data · 서버 · 프로토콜 변경 없음 · 재조립 불필요. 클라 scratch 컴파일 0 · zfight_lint 90149 · 149 · 148 분리 후 0. Play 미검증."),
    _ds("인게임 재료 설명 · 요괴병기 생성 재료에 얻는 곳(드롭 몬스터 · 맵) (12-02, GitHub #31)", "done", "12-02 작업자: 계기 = 「앨리오의 나무조각」 은 미션 5 징벌의 앨리오(Lv 13)만 드롭. Shared DropSourceRules(아이템 → 몬스터 → 맵 역조회, drops.csv chance · weight > 0 + spawns.csv 배치 있는 몬스터만, 아이템 · 몬스터 · 미션 phase 가 content.phase 밖이면 뺌, 같은 이름 + 레벨 번호만 묶음). 아이템 설명창(InventoryPanel.Describe — 가방 · 창고 · 상점 · 보상 칸 공용) 재료 아래 회색 「얻는 곳」 + 「징벌의 앨리오 Lv13 · 미션5 '루나 구출작전'」(맵 = '맵 이름', 미궁 = '미궁 이름'), 몬스터 3줄 · 곳 2개까지 + 외 N종 · 외 N곳, 드롭률 숫자 없음. 요괴병기 생성 창 재료 줄(ITEM1 · ITEM2) 마우스 올림 = 같은 설명창(원작 칸 배치 그대로), 재료 정의 없으면 Error 로그. data · 서버 · 프로토콜 변경 없음. 클라 scratch 컴파일 0 · Shared 213/213(새 DropSource31Tests 5). Play 미검증."),
    _ds("#11 몬스터 데미지 숫자 최종 확정안 (12-02)", "done", "12-02 사용자 최종 확정(시안 01.Rebuild/08-데미지_크기_시안.html, 공원 필드 실제 캡처): 몬스터 숫자만 — 도현체 13 → 50px(render_profile damageNumScale 3.8, 범위 0.5~5), 단색 + 얇은 어두운 외곽, 위로 갈수록 투명, 글자마다 살짝 기울기 · 겹침, 색 = 데미지 크기 5,000 미만 흰 · 20,000 미만 노랑(몬스터 이름색) · 이상 빨강 · MISS 흰, 천 단위 컴마. 자리 = 이름 글자 왼쪽 위 모서리 · 이름 뒤에서 살짝 겹쳐 시작(NamePlate.ShowBehindName), −20° 기울임, 0.8초 1.2em 상승 · 25%부터 흐려짐, 바꿔치기 유지. 캐릭터 빨강 · 초록 · GP 그대로. 1642c64(미확정 ×1.8 막대 위)를 대체. 이펙트 1.3배 그대로. csv · 프로토콜 · 서버 변경 없음 → 클라 릴리스(배포 12-03 예정). Client · Rendering · Lookdev 컴파일 0. Play 미검증."),
    _ds("v1.0.11-beta 배포 + 추천 결정 정리 HTML (12-02)", "done", "12-02: 이슈 12건 처리 · 커밋 bd6763d · 7c5ded6 · efc3597. 03시 첫 release 는 메모리 부족 중단 → 09:51 재실행으로 v1.0.11-beta(게임 빌드 30 · 프로토콜 36) Pre-release · game/api/admin 배포 · 마이그레이션 032 적용. 추천결정_정리_2026-12-02.html 배포 칸 채움 · 이슈 13건 close(#11 남김) · 게시판 #1 · #48~#54 처리완료. Play 미검증."),
    _ds("이슈 #34 조사 지점 · 출구 겹침 D 우선 (12-02)", "done", "12-02 사용자 확정: 진행 중(안 끝난) 조사 지점 3m 안이면 출구 안내 · 출구 D 를 빼고 「D 조사한다」 · 조사(대화 > 조사 순서는 그대로), 끝났거나 퀘스트 없으면 출구 그대로. 겹치는 곳 222 · 784 · 1173 · 1242(0m) · 27 · 112(1m) · 415(1.8) · 48 · 228(2) · 276(2.5). 248 처럼 목표 이름이 비면 조사 성공 채팅 이름 칸 생략. 출구 없는 방 입구 잠금 안 함. TownController.Exits · Quest 만 — data · 프로토콜 · 서버 변경 없음. 클라 컴파일 0. Play 미검증."),
    _ds("이슈 #32 미션 클리어 퀘스트 목표에 보스 없는 미션 — 보스 처치 가짜 클리어 금지 · 다시 돌기 클리어 (12-02)", "done", "12-02 사용자 확정(원작에 가깝게): 클리어 퀘스트 목표에 보스가 없는 미션 1 · 5 · 11 · 17 · 18 · 1003 은 보스 처치로 클리어 안 함(미션 11 224 · 226 뮈르 가짜 클리어 원인). 클리어 = 클리어 퀘스트 완료, 진행 안 전원이 클리어한 다시 돌기 = 클리어 퀘스트 목표 처치 합(미션 11 = 230 옥상 망령 12+12) → 옥상 110011~110013 까지 가서 234 달성 · 243 수락 가능. 나머지 1차 미션(클리어 퀘스트 = 보스) 동작 그대로. Shared MissionClearRules · 서버 GameWorld.MissionBoss.cs. data · 프로토콜 변경 없음. Shared 223/223 · sln 0 · 클라 scratch 0. Play 미검증."),
    _ds("이슈 #33 미션 9 펜리 클리어 뒤 204 조사 기회 — 조사 끝날 때까지 자동 퇴장 미룸 (12-02)", "done", "12-02 사용자 확정: 클리어 때 그 사람 지금 방에 끝나지 않은 조사 목표(type 4 · 지점 맵 = 그 방)가 있으면 그 사람만 결과 창 · 입력 잠금 · 자동 퇴장(서버 120초 보증 포함)을 조사 끝(또는 포기 · 방 이동)까지 미룸, 다른 사람 그대로. ESC · 끊김 = 기록 · 결과 EXP 만 저장(결과 창 안 보냄). 원작 근거 30 문서 §5(클리어 뒤에도 방에 남음). 서버 GameWorld.MissionClearDefer.cs · Shared MissionClearRules.PendingInvestigation. 프로토콜 · data 변경 없음 → 서버 배포만. Play 미검증."),
    _ds("이슈 #35 다음 퀘스트가 전화 수락이면 목적지 = 전화 오는 방 (12-02)", "done", "12-02 사용자 확정: MissionFlowRules.QuestTargets 완료 단계 — 다음 퀘스트가 AcceptPhone 이면 수락 NPC 맵을 빼고 activate_map 만(ArrivalTarget 과 같은 규칙). 미션 13 279 달성 뒤 재입장 130321 → 131325(280 전화), 미션 18 447 완료 뒤 180226 → 180231(448 전화, 되돌아가는 출구 없음 — 예전엔 막힘). 전화 수락 1차 미션 전수(3 · 4 · 5 · 6 · 8 · 9 · 12 · 13 · 15 · 18 · 19 · 21 · 22 · 25~28 · 미궁 1007 · 1008) 나머지 이동 그대로. data · 프로토콜 변경 없음. Play 미검증."),
    _ds("이슈 #38 미션 다시 돌기 다음 방 조건 안내 — 화면 가운데 위 알림 (12-02)", "done", "12-02 사용자 확정(추천안): 다시 돌기(ReplayRoute) 진행 중 방에 들어와 조건이 남았으면 그 사람에게 「[다시 돌기] 다음 방 '…' — 미글 3/15 · 지그리 0/15 처치」 · 「아직 안 들른 방: '…'」, 처치 묶음 하나 채움(묶음 여럿일 때만) · 다 채워 옮길 때 「'…'로 이동합니다」, 미션 9 공장 구역을 다 들르면 「모든 방을 들렀습니다 — '구름다리'로 가면 '거리'로 이동합니다」 한 번. 사냥마다 반복 안 함. Shared MissionReplayNotice(문장) · 서버 GameWorld.MissionReplay.cs · 클라 TownController.Mission.MissionReplayNoticeToast(머리 「[다시 돌기] 」 → TownHud.Toast, 옛 클라는 노랑 sysmsg 칸). 프로토콜 · data 변경 없음. Shared 테스트 Issue38And39MissionReplayTests. Play 미검증."),
    _ds("이슈 #39 미션 12 271 보스 방 처치 목표 — 클리어 자동 퇴장 미룸 확장 (12-02)", "done", "12-02 사용자 확정(추천안): #33 미룸을 처치 · 드롭 · 맵 처치 목표(1 · 2 · 6 · 11)로 넓힘 — 끝나지 않은 목표의 대상이 그 클리어 방에만 배치(다른 맵에 없음)되고 다시 나오거나 살아 있으면 그 사람만 결과 · 잠금 · 자동 퇴장을 미룸, 상한 180초(넘으면 원래 흐름). 미션 12 1013 · 271(1013 아무 몬스터 15). 규칙이 데이터 기반이라 다른 보스 방도 같이 적용(전수 테스트 출력: 미션 4 · 5 · 9 · 10 · 14 · 17 · 19~29 · 미궁 1002 · 1005 · 1009 보스 방의 해당 퀘스트). Shared MissionClearRules.PendingRoomKill · 서버 GameWorld.MissionClearDefer.cs. 서버만 · 프로토콜 · data 변경 없음. Play 미검증."),
    _ds("이슈 #36 미션 9~13 이벤트 장면 방 · 때 재배정 (12-02)", "done", "12-02 사용자 확정(추천안, 대사 · 배우 자리 기준): es42 비샤포 90156 → 100906 첫 입장 · es46 첫 뮈르 111904 → 110904 · es48 111904 단독(첫 입장) · es49 깨어남 110907 → 110011 · es51 → 퀘스트 228 수락 직후(110011 재입장이 없어 두 번째 입장 배정이면 안 나옴) · es53 양호실 트위너 → 미션 11 클리어 장면 es52 다음(무대 110323 불러옴 — Stage_110323 씬 필요) · es58 루나연구소 비밀통로 120161 → 130321(미션 13 첫 방, 번호 순 첫 입장 · es61 은 다음 입장). tools/data/quest_fx_server_scenes.csv(accept: · mission: 표기) → gen_quest_fx.py · 클라 QuestFxData.MissionFollowScenes · QuestFxRunner.MissionCleared. 커밋 0571c55. data 변경 → 서버+클라 같이. Shared 230/230 · validate(dataVersion a0d40fb8…) · sln · 클라 0. Play 미검증."),
    _ds("이슈 #37 미션 14 1016 기관실 입장 자리 = 보스 자리 (12-02)", "done", "12-02 사용자 확정(추천안): maps.csv 1016 spawn (2.25, 0) = 플리전드 101601 자리 → C2 §5 ③ 보스에서 가장 먼 칸 (14.0, 0) · dir 270(보스 쪽). floor_check 1016 결함 0. 회귀 Shared Issue36And37MissionSceneArrivalTests. 커밋 0571c55. data 변경 → 서버+클라 같이. Play 미검증."),
    _ds("이슈 #40 미션 9 90149 옥상 히든 200 트위너로 돌아갈 길 (12-02 → 12-05 복귀 칸)", "done", "【12-05 사용자 결정 · 구현(미배포)】 복귀 칸 추가 — 원작에 없는 리메이크 추가: 가운데 지붕 동쪽 끝(x −41 ~ −36.3, 난간 위 포함, 발 ≥ 37.8)에서 「D 이동한다」 → 페이드 → 같은 방 안 동쪽 지붕 (−9.5, −19.5)(트위너 3.6m 옆). Shared InMapHopRules · 서버 GameWorld.InMapHop(C2S_UseExit 9001 → 자리 · 발 높이 확인 → S2C_MoveCorrect) · 클라 TownController.Exits(안내 · 페이드 · 도착 높이 SampleArrival). NPC 자리 · 점프 0.90 그대로, 길바닥에서 올라오는 칸은 안 만듦. data · 프로토콜 · 씬 변경 없음. Issue40RoofHopTests. 예전 기록: 12-02 추천안 = Play 로 먼저 확인 → 막히면 발판. 작업자는 Play 금지라 계산만: 38.31 지붕 → 동쪽 난간 윗면 40.04(1단) → 2단 최대 ≈ 3.87m(1단 오름 0.355초 = 2.07 + 2단 1.8) vs 44 지붕까지 3.64m — 여유 0.23m · 2단 누를 틈 약 0.19초. 지붕 사이 틈(x −36.7 ~ −34.24)에 보이는 구조물이 없어 '보이는 구조물 위 발판'을 놓을 자리가 없음 → 데이터 안 바꿈. 사용자 Play 확인 뒤 대안(① 200 NPC 옮기기 · ② 지붕 복귀 칸 · ③ 그대로) 결정 필요."),
    _ds("스탯 포인트 레벨업 +5 → +2 (원작, 12-02 사용자 확정)", "done", "12-02: 원작 = 최초 5 · 레벨당 2. 운영 DB live_override stat.points_per_level 2 + 전 캐릭터 스탯 10 초기화(레벨 유지) · 접속자 킥 — 즉시 적용. char_stats.csv 2 · 테스트(커밋 4595111) = 다음 클라 릴리스와 같이. Shared 223/223."),
    _ds("스탯 포인트 2 반영 밸런스 재검토 (#12 · #16 · 권장 레벨)", "done", "12-02 사용자 확정 A안 = 포인트당 계수 ×2.5: str_atk 4→10 · spr_matk 25→62.5 · vit_hp 7→17.5 · dex_crit 0.0032→0.008 · dex_critmul 0.008→0.02 · pat_rate 0.001→0.0025 (crit_mul_max 2.2 그대로). 운영값 = live_override stat.* 6개 즉시 적용 · char_stats.csv 는 다음 릴리스(data 변경 → 서버+클라 같이). 고른 배분 화력 101~108% → monsters.csv hp · 권장 레벨 · #16 그대로. balance_monsters.py 포인트식 start_points + points_per_level×(L−1). Shared 223/223 · validate 통과(dataVersion ff6fea2b…) · sln 오류 0. Play 미검증."),
    _ds("머리 위 칭호 줄이 이름 · HP 막대를 머리 쪽으로 밀던 것 (12-02)", "done", "12-02: 플레이어 이름표 윗변 고정이라 칭호 줄만큼 아래로 밀림 → 칭호 높이만큼 위로(NamePlate.TitleHeight · TownHud). 커밋 e805ece. 클라 컴파일 0. Play 미검증."),
    _ds("#7 Enter 채팅 4차 — 커서 위치 꼬임 (12-02)", "done", "12-02: v1.0.12 Player.log ArgumentOutOfRange(TextEditingUtilities.DeleteSelection) 54회 = 채팅칸 커서가 글자 수보다 큼(Unity 6000.3 IME 버그 계열) → 열 때 · 글자 넣기 전(모든 입력칸) 커서 바로잡기, 비울 때 커서 0, Enter 안 열린 이유 로그. 커밋 17bb187. 클라 컴파일 0. Play 미검증."),
    _ds("런처 검색창 멈춤 — 디바운스 (12-02)", "done", "12-02 작업자: 원인 = 전시 검색창(ShowcaseView.cs SearchBox)이 글자 하나마다(한글은 조합 ㄱ→가→각 마다) 결과 목록 카드를 전부 새로 만듦 — 몬스터 도감 482장 · 상점 200줄 · 아이템 249줄 · 요괴병기 101장을 UI 스레드에서 매번. 고침 = 마지막 입력 뒤 220ms 한 번만 검색 · 엔터 즉시 · 탭 바꿀 때 기다리던 검색 바로 반영, 목록 카드 · 상점 줄은 처음 만든 것 재사용(검색 · 칩 바꿀 때 새로 안 만듦). 매칭 규칙 · 결과 · 화면 모양 그대로. dotnet build 오류 0 · 경고 0, 런처 실행 확인 미검증."),
    _ds("미니맵 다른 캐릭터 · 몬스터 · 보스 표시 (12-02)", "done", "12-02 작업자 (사용자 요청 리메이크 개선, 23 문서 §3-5): 원작 미니맵은 파티원만 그림 → 다른 캐릭터 = 원작 SPR_PVP 하늘색 점 7px · 일반 몬스터 = SPR_PVP 빨강 점 6px(살아 있는 것만) · 보스 = 빨간 해골 13px(코드로 만든 픽셀 그림, monsters.csv boss) · 파티원 원작 연두 8px 그대로. 그리기 순서 NPC · 출구 → 몬스터 → 캐릭터 → 파티원 → 보스 → 내 화살표, 겹치면 최대 8px 비킴(몬스터는 무리 한가운데면 숨김), 풀 재사용 · 그림 칸 밖 숨김. 클라 빌드 오류 0, Play 확인 미검증."),
    _ds("가방 종류별 정렬 — 소마의 진 · 인을 의상 앞으로 (12-03)", "done", "12-03 메인 (사용자 요청): 소마(원작 분류 19 진 · 20 인, 훈련 소마 진 포함)가 기타로 맨 뒤에 가던 것 → 묶음 순서 회복 · 시드 · 요괴병기 · 퀘스트 · 소마 · 의상 · 몬스터 드랍 · 기타. 소마 안: 진 → 인 → 결합 레벨 → 이름. 서버 · 클라 같은 규칙(BagSortRules), Shared 테스트 갱신 통과. 31 문서 §9. 미니맵 몬스터 처치 시 사라짐 · 재생성 시 다시 표시 · 다른 맵 간 캐릭터 안 보임 = 매 프레임 같은 맵 개체에서 다시 만듦(코드 확인)."),
    _ds("가방 정렬: 몬스터 드랍 같은 아이콘끼리 · 그 안 수량순 (12-03)", "done", "12-03 작업자 (사용자 요청): 종류별 정렬의 몬스터 드랍 묶음 = 같은 아이콘끼리 모음(아이콘 키 = 출처 + png \"열 행\", 클라 CubeAssets.Icon 과 같은 표 — Shared BagSortRules.IconKey) → 아이콘 묶음 안 개수 내림차순 → 이름. 아이콘 묶음끼리 = 그 묶음 최대 개수 내림차순 → 아이콘 키 순(추천). 예: 드라크의 날개가죽 · 미글의 어깨근육 = KR 7 11 / 그루의 뿌리조각 · 샛바라무의 나무조각 · 마리오의 나무팔 = KR 6 11. 수량순 · 다른 묶음 그대로, 창고 정렬도 같은 규칙. data · 프로토콜 변경 없음, 서버 · 클라 같이 배포. 서버 sln 오류 0 · Shared 263/263 · 클라 scratch 오류 0. 31 문서 §9. 미배포 · Play 미검증."),
    _ds("맵 도착 순간 D 안내음 2번 (12-02)", "doing", "12-02 작업자: 코드 전수 확인 = D 안내(KeyPrompt · TownHud.SetExitPrompt · OriginalHud.SetGuide · NPC 대화 · 조사)는 소리를 내지 않음(KeyPrompt.OnShown 구독 0, 처음부터). 모든 효과음이 지나는 GxAudio.Play 에 맵 도착 6초 동안 「소리 진단」 로그(소리 이름 · 도착 뒤 초 · 부른 곳) 추가 — 사용자 재현 로그로 실제 소리 특정 후 고침(추정 수정 금지). 클라 빌드 오류 0, Play 미검증."),
    _ds("보스 창 HP 막대 아래 남은 체력 숫자 (12-03)", "done", "12-03 작업자 (사용자 요청 리메이크 개선 — 원작 bossinfo.xml 에 HP 숫자 칸 없음, 23 문서 §1-1): 화면 위 가운데 보스 창 막대 아래 「이름 (Lv)」 줄과 같은 줄 왼쪽 끝(왼쪽 끝 = HP 막대 왼쪽 끝 x 3, 이름 줄은 원작 자리 그대로)에 「현재 / 최대」(쉼표 없음, 내 HP 표시와 같은 형식). 글자 크기 14 · 글꼴 · 외곽선 처리 = 보스 이름 줄과 같음, 색 = 머리 위 플레이어 이름 색(NamePlate.PlayerNameColor 흰색). 보스 352종 추정 폭으로 이름 줄과 안 겹침. 보스 HP 갱신마다 바뀌고 창과 함께 사라짐. 클라 빌드 오류 0, Play 미검증."),
    _ds("전화 퀘스트 거절 → 10분 뒤 다시 전화 · 거절 안내 (12-03 사용자)", "done", "12-03 구현(사용자 개선, 22 문서 §18): 모든 전화 퀘스트 — 전화로 온 수락 대화(NPC 0) [거절] · 닫기(X · ESC) → 서버가 600초 뒤 첫 전화와 같은 조건(그 방 activate_map + delay 초, 받을 수 있음)이면 다시 전화(추천 — 원작 전화와 가장 비슷, 「어디서든」 X). 실시간 UTC · 맵 이동 · 로그아웃 사이에도 흐름: 다시 걸 시각 = character_quest 상태 2 줄 deadline_at(스키마 · 마이그레이션 변경 없음). 휴대폰 창 [다시 받기] · NPC 받기 유지(받으면 예약 지움), 포기는 그대로 다시 전화 없음. 거절 순간 맵 이동 알림 자리(TownHud.Toast) 「10분 뒤 다시 전화가 걸려옵니다.」. #48 「전화를 기다린다」 줄은 아직 전화 안 온 퀘스트만이라 모순 없음(추가 표시 없음). 프로토콜 39 C2S_QuestPhoneDecline 0x090B. data 변경 없음. 서버 빌드 0 · Shared 239 · 클라 scratch 오류 0. 미배포 · Play 미검증."),
    _ds("HUD 오른쪽 위 KST 시계 (12-03 사용자)", "done", "12-03 구현(사용자 개선, 23 문서 §12-1): 오른쪽 위 1줄 = KST(UTC+9, PC 시간대 무관) 날짜 · 요일 · 시각 `yy-MM-dd (요일) HH:mm:ss` 24시간제(12-03 추가 요청 — 예 26-12-03 (목) 03:01:30, 요일 = KST 날짜 기준 한글 한 글자 직접 표), 아래 줄 = 기존 「닉네임 · 맵 이름」. 같은 글꼴 · 13 · Dim 색 · 오른쪽 맞춤, 장식 없음. 초가 바뀔 때만 글자 갱신(GC 없음). 클라 TownHud 만. 클라 scratch 오류 0. 미배포 · Play 미검증."),
    _ds("v1.0.12-beta 배포 — #7 · #16~#31 · 게시판 #55~#61 · #63 (12-02 21:42)", "done", "12-02: Unity 빌드 31/32(프로토콜 37) · release 대상 d5f56bb(다른 세션 #11 커밋 1642c64 는 미포함 — 빌드 코드 · data 비교 확인). game/api 21:38 · admin 21:42 교체, 마이그레이션 033_jewel_equip 적용, /health 200 · dataVersion 0169ad7c…. 이슈 17건 close(#11 남김) · 게시판 55~61 · 63 처리완료. Play 미검증."),
    _ds("v1.0.13-beta 배포 — #7 · #11 · #32~#39 · 게시판 #64 (12-03 01:3x)", "done", "12-03: local_update -Scenes 빌드 33(씬 453 재생성 · Stage_110323 추가, 커밋 146b0cc) → release 게임 빌드 34 · 프로토콜 37 · 대상 146b0cc. game/api 교체(admin 변경 없음), game healthy · dataVersion a0d40fb8… · /health 200. 이슈 10건 close, #40(90149 옥상) Play 확인 위해 열어 둠. 게시판 64 처리완료, 65~69 새 글 미처리. 포함: 스탯 포인트 2 + A안 · 칭호 이름표 · Enter 채팅 · 런처 검색 디바운스 · 도착 소리 진단 로그 · GO 2초 · 미니맵 캐릭터/몬스터/보스 · 보스 남은 체력 · 소마 정렬. Play 미검증."),
    _ds("v1.0.14-beta 배포 — #41~#46 · #48~#54 · 게시판 #65 · #67~#69 (12-03 03:46)", "done", "12-03: local_update -Scenes 빌드 35(31분, 씬 재생성 커밋 4f10aa1) → release 게임 빌드 36 · 프로토콜 42 · dataVersion 3ea40543…. game/api 교체(03:46) + admin/adminweb(03:49). game healthy · /health 200 · 마이그레이션 034/035 적용(player_resume_state). 접속자 안내 · 이어하기는 옛 서버가 명령을 몰라 이번엔 미적용(다음 배포부터). 이슈 14건 close(#47 수정 불필요), #40 · #55 열어 둠. 게시판 65·67·68·69 처리완료. Play 미검증."),
    _ds("v1.0.16-beta 배포 — #67 퀘스트 레벨 정리 · #65 진행창 외곽선 제거 · #66 리포트 제목 · 보호 · 빨간 칩 (12-04 22:50)", "done", "12-04: local_update 빌드 39 → release 게임 빌드 40 · 프로토콜 44 · dataVersion d089e586…(그대로). game/api 교체 22:50. 마이그레이션 038 적용, CHAR_QUEST_LEVEL_FIX 198~200 완료 — 밤새서배포함 완료 삭제 6 · 생령 1 회수, 백수의왕사자 완료 삭제 6(미궁 1014 · 1015), 모더니아 완료 삭제 19 · 진행 취소 201 · 생령 2 회수(큐브 1 건너뜀). 같은 날 관리자도 v1.0.15 로 따로 배포(사진 표시). #67 close. Play 미검증."),
    _ds("v1.0.15-beta 배포 —#64 경험치 B안 + 미션 23~37 · #65 진행창 미션-맵-몬스터 · #66 리포트 · 사진 첨부 (12-04 22:03)", "done", "12-04: local_update 빌드 37(Unity 1.8분 · 설치본 반영은 게임 실행 중이라 멈춤 — 정상) → release 게임 빌드 38 · 프로토콜 43 · dataVersion d089e586…. game/api 교체(22:03) + -ApplyCaddy(업로드 13MB). 마이그레이션 036 · 037 적용, 운영값 경험치×1, CHAR_LEVEL_ADJUST 193~195 완료(백수의왕사자 47→31 · 밤새서배포함 27→15 · 모더니아 22→13, 스탯 초기화). 접속자 안내 · 이어하기 동작(백수의왕사자 미션 15 이어하기). 이슈 #64~#66 close, 게시판 95 처리완료. Play 미검증."),
    _ds("v1.0.14 뒤 피드백 이슈 등록 #56~#62 (12-03, 구현 X)", "todo", "12-03 등록만(코드 수정 없음, 나중 일괄): #56 필드 202→203 출구 D 안 뜸(map_routes 첫 목적지 맵 1) · #57 팝업 축소 효과 제거 + 본문 21px(720p 이하도 고정) · 반환 팝업 넘침 · #58 켈베로스 미리보기(바인드 자세 기준 맞춤) · #59 탑승 요괴병기 동작(달리기·점프·2단) 동기화 + 탑승 속도 상향(폭 결정 대기) · #60 합성 시 옥 보존(재현 필요 · 슬롯 방식 결정 대기) · #61 HP/GP 막대 0.3초 슬라이드 + EXP(결정 완료) · #62 관리자 미션 목록 「미션 N」·「미궁 N」(결정 완료)."),
    _ds("맵 도착 「띠리릭」 소리 — 휴대폰 창 생성 때 탭 소리 (12-03)", "done", "12-03: Player.log 「소리 진단」 — 맵 도착마다 1~5초 뒤 ui_btn_01 이 PhonePanel 생성자의 SetTab(Tab.Friend) 에서 남(11건). 초기화는 무음 SetTab(..., sound: false). 다른 ui_* 는 사람 클릭·요괴병기 경험치 구슬·아이템 획득뿐, 생성자에서 소리 내는 다른 창 없음. 클라 scratch 컴파일 오류 0. Play 미검증, 다음 배포에 포함."),
    _ds("#49 미션 9 다시 돌기 GX-0' 방(90145) 못 감 — 「무엇이든 박사님」 (게시판 #69, 12-03)", "done", "12-03 등록만(GitHub #49): 209 목표 GX-0' = 90145 에만, 다시 돌기 이동 90155→90145 는 Once + 90156·90155·90153·90152·90151 다 들른 뒤(리메이크 추정 규칙, C2 §2-4). 글 올린 v1.0.12 에는 조건 안내 없음(#38 안내는 v1.0.13 배포). DB 캐릭터 6: 209 수락 22:36, 미션 9 클리어 23:00 판에서 GX-0'(곁길 -130,-16) 안 잡음, 203 은 완료 → 집계 정상. 원작 근거 없음(리메이크 규칙 탓). 12-03 구현(추천안): 그 방 사람 중 누가 진행 중 퀘스트 목표 한 칸이 이동 너머(ReplayMove.Beyond = 90145·90149·1005)에서만 되면 방문 조건 면제 → 90155 도착 3초 뒤 90145. 미션 줄기(다시 받은 195 포함)는 근거 아님, 면제면 「아직 안 들른 방」 안내 안 보냄. 일반 규칙(Shared MissionFlowRules.ReplayVisitWaiver), 전수 = 방문 조건 이동 1차 전체 2건(미션 9 → 면제 203·204·208·209 / 미션 27 270228→270231 면제 퀘스트 0). 서버 · Shared 만, 프로토콜 · data 변경 없음. Shared 233/233(새 Issue48And49Tests 3) · 서버 sln 오류 0. 미배포 · Play 미검증 · 이슈 댓글(안 닫음)."),
    _ds("미션 1~8 · 15~20 전수 검수 (12-03)", "done", "12-03 검수만(코드 · 데이터 · 배포 없음): 14 미션 · 퀘스트 231(줄기 137) · 방 112 전부 — 퀘스트마다 수락 → 목표 → 완료 → 클리어 → 다시 돌기를 데이터 · Shared 규칙(검수 도구)으로 따라감, 112 방 프리팹 · 씬 · 빌드 등록 112/112 · floor_check 결함 0 · zfight --fixed 0 쌍 · NPC 대화 칸 85 명. 결과: 정상 171 · 이슈 붙음 60. 새 이슈 #50(이야기 도중 보스 먼저 처치 → 클리어 / 다시 안 나오는 대상 먼저 처치 → 퀘스트 불가, DB 실제 사례 2) · #51(돌아올 수 없는 구역 먼저 들어가면 앞 퀘스트 못 감, 미션 8 1014 갇힘) · #52(미션 15 극장복도 트위너가 출구 칸 안 — 진행 막힘) · #53(150202 모야군 지붕 위 대화 불가 추정) · #54(180225 수레바퀴 es89 안 나옴). #48 에 같은 유형 전화 20 건 댓글. 원작도 그럼: 118 제한 300초 · 448 req 0 · 화살표 0 방 30 · 181226 미니맵 없음. 문서 01.Rebuild/00.설계/미션1-20_검수.md. Play 미검증."),
    _ds("#50 [미션 2~20] 이야기 도중 보스 먼저 처치 → 클리어 · 다시 안 나오는 대상 먼저 처치 → 퀘스트 불가 (12-03 검수)", "done", "12-03 구현(GitHub #50 · #51 추천안): 미션 방 원작 flag 0 문을 닫힌 문으로 — Shared MissionGateRules(일반 규칙, 미션별 하드코딩 없음): (가) 돌아올 수 없는 문 · (나) 너머에 다시 안 나오는 이야기 대상 · (다) 그 문들 때문에 막다른 곳이 되는 규칙 출구. 열림 = 이 미션 줄기 퀘스트 ① 목표가 너머에서만 ② 다음 차례 받는 자리 ③ 보고 NPC + 돌아올 수 없는 문 붙잡기(이쪽 할 일 먼저), 다시 돌기(진행 안 전원 클리어) 전부 열림. 서버 GameWorld.MissionGate(1초 판정 · S2C_MissionGates 0x0619 프로토콜 42 · OnMissionExit 거절 「아직 갈 수 없는 곳입니다.」) · 흐름 이동 · [BOSS] · 다시 돌기 이동은 문 무관. C4 보강: 첫 진행인 사람이 있으면 보스 처치로 클리어 안 함(okquest 완료가 클리어). 클라 닫힌 문 표지 · D 안내 없음. 1차 45 미션 닫힌 문 179개(04 문서 §9 표). Shared 증명: #50 559 → 0 · #51 1633 → 0 · 새 막힘 0. 운영 DB 읽기 7건 갇힘 0. data 변경 없음 · 프로토콜 42 → 클라 릴리스에 묶기. Play 미검증."),
    _ds("#51 [미션 2~16] 돌아올 수 없는 구역 먼저 들어가면 앞 퀘스트 방으로 못 감 — 미션 8 1014 갇힘 (12-03 검수)", "done", "12-03 구현(#50 과 한 묶음 — 닫힌 미션 문): 2 20132→20135 · 3 30143→30170 · 5 50101→50103 · 6 60133→60144 · 7 70157→70151 · 8 80103→80109 · 80109→1014 · 80108→80104 · 15 150191→150192 · 16 160220→160210 등 원작 flag 0 문은 이쪽 퀘스트를 끝내고 너머 퀘스트 차례가 돼야 열림(미션 8 80109 → 1014 = 161 진행 때만). 미션 22 220165 → 220202 붙잡기(587 먼저) · 미궁 1001/1002 규칙 출구(다)까지 전수. Shared 시뮬레이션 #51 1633 → 0, 남은 97건은 문과 무관한 원래 구조. Play 미검증."),
    _ds("#52 [미션 15] 극장복도 트위너가 출구 칸 안 — 322 보고 · 323 · 326 수락 불가 (12-03 검수)", "done", "12-03 구현(GitHub #52): 추천안대로 원작 route 없는 규칙 출구 150190 191 → 150191 을 뺌 + 맞은편 150191 190 → 150190 도 원작 route 없는 규칙 출구라 같이 뺌(하나만 빼면 150191 → 150190 한쪽 길 — #51 시뮬레이션으로 확인). 원작 길 = 150191 → 150192 → 150193 → 151193 → 유클라이 흐름 이동 → 150190(연결 없음 구역, 미션 9 와 같은 구조). gen_missions.py RULE_EXIT_DROP + 생성 때 「출구 때문에 대화 못 하는 NPC」 검사. 원작 D 순서(실행 키 0x474f2a~0x475176 = 안내 칸(출구) 먼저 → NPC)는 리메이크와 같아 일반 규칙(대화 먼저)은 안 씀. 전수 tools/maps/npc_talk_check.py --col: 1차 NPC 253(walk 없음 23 = 맵 0 · 415 · 491 안 세움) 중 출구 때문에 대화 불가 1 → 0, 출구 일부 겹침 13(대화 자리 따로 있음 · 원작 route 출구 8). data/mission_maps.csv 변경 → dataVersion 3ea40543… → 클라 릴리스에 묶기. Play 미검증."),
    _ds("#53 [미션 15] 150202 모야군 지붕 위(높이 6.59) — 히든 337 · 342 대화 불가 추정 (12-03 검수)", "done", "12-03 구현(GitHub #53): 원작 확인 — 대화 상자 높이 NPC y−1 ~ +4(중국판 0x538a4d~0x538af0 · NPC 높이 = 현재 자리 0x40aa50) · NPC 는 바닥에 안 내림. 모야군은 발코니 개체 20(윗면 6.60, tpglist 1 = 설 수 있음)에 섬 → 원작은 현관 단 22(0.15) → 2단 점프 4.30m 로 차양 141(4.58) → 발코니로 올라가 말을 검. 리메이크는 그 면에 콜라이더가 없고 점프 0.90(≈3.87m)이라 못 오름 → 추천안: NPC 원작 높이에 설 바닥(콜라이더 · 칸 바닥 · 숨은 바닥 ±0.3)이 없을 때만 상자 아래 끝을 발밑 걷는 바닥 −1 까지(Shared NpcTalkRules · 클라 TownController.NpcCam). 전수: 대화 불가 1 → 0, 넓어지는 NPC = 모야군 · 히파히파(카운터, 이미 대화 됨) 2명, 140179 트위너 8.33(콜라이더 + 사다리) · 셰랍 9.0 은 그대로. 클라 · Shared 만, data · 프로토콜 변경 없음. Play 미검증."),
    _ds("#54 [미션 18] 180225 수호의 수레바퀴 부숴도 보스 처치 장면 es89 안 나옴 (12-03 검수)", "done", "12-03 구현(GitHub #54): 추천안대로 Shared RoomBossNoticeRules(180225 → 180118 장면 배우 몹) + 서버 GameWorld.Scene OnSceneActorKilled → NoticeRoomBossDown 대상 = boss 1 · 표. 능력치 · boss 표시 · 클리어 판정 그대로. 클라 OnMissionBossCleared 가 이미 클리어한 미션이면 생략(3dbdc37 규칙 그대로). gen_quest_fx.py 에 보스 처치 장면 방 알림 대상 검사(조립된 미션 방 20곳 정상) + Shared 테스트 가드. 같은 유형 2곳(233325 es111 · 10081915 es77 — 원작 서버 조건 모름) → GitHub #55 등록. 서버 · Shared 만, data · 프로토콜 변경 없음. Play 미검증."),
    _ds("#55 [미션 23 · 미궁 1008] 233325 es111 · 10081915 es77 보스 처치 장면 안 나옴 (#54 같은 유형, 12-03)", "done", "【12-05 둘 다 구현】 233325 es111 = 퀘스트 661 달성 알림(bc943f9) · 10081915 es77 = 퀘스트 365 달성 알림 + 12-03 생략 규칙 예외(AlwaysPlayRooms — 사용자 결정, 원작 0x57374f~0x573861 조건 없이 틂, 365 반복 불가라 캐릭터당 한 번). 예전 기록: 12-03 등록(GitHub #55): 두 방 다 boss 1 없음 · 클리어 방 아님 → 서버 알림 없음. 233325 배우 몹 없음 · 10081915 배우 몹은 30초마다 다시 나옴. 원작 서버가 보낸 때는 클라 자료에 없음. 추천안(추정, 사용자 확정 대기) = 퀘스트 661 「여자 목소리?」 · 365 「적혼의 관문」 처치 목표를 그 방에서 채운 순간 알림. gen_quest_fx.py BOSS_CLEAR_NOTICE_PENDING · Shared 테스트 PendingRooms 로 표시."),
    _ds("#48 미션 5 5/8 전화(95) 놓쳐 7/8 · 8/8 안 나옴 (게시판 #67, 12-03)", "done","12-03 등록만(GitHub #48): DB 캐릭터 8 = 91~94 · 96 완료, 95 기록(전화 온 상태 2 포함) 없음 → 서버가 전화 안 걺. 95 = 50107 '지하철 객실1' 들어와 3초(94 완료 뒤), 97 선행 95 · 98 선행 97, 96(6/8)은 선행 94 곁가지라 「6 뒤로 안 나옴」으로 보임. 데이터는 원작 95~97.xml 과 같음, 원작 진행창 안내도 미션 밖만 → 원작도 같은 함정 가능(추정). 추천 = 미션 안 진행창에도 줄기 전화 퀘스트 「'…'에서 전화를 기다린다」(s_00562) 한 줄. 12-03 구현: 미션 안 진행창 아래 「퀘스트는 나의 힘」 + 「- '지하철 객실1'에서 전화를 기다린다.」 — 일반 규칙(전화 오는 방이 지금 미션 안 · 아직 전화 안 옴 · 받을 수 있음, 같은 방 한 줄), 1차 59건(미션 1~29 · 1007 · 1008 · 1013, 표 22 §7-1). 클라 TownController.Quest.AddMissionPhoneLines 만, 프로토콜 · data 변경 없음. 클라 빌드 오류 0. 미배포 · Play 미검증 · 이슈 댓글(안 닫음)."),
    _ds("#47 미션 9 중 쇼핑타운 전화로 미션 15 「빼마」 퀘스트(340) — 원작 동일 (게시판 #65, 12-03)", "todo", "12-03 등록만(GitHub #47): 340 = req_quest 0 · Lv30 · 전화 @120 delay 5(원작 한국판 340.xml 같음) → 341 (미션퀘, fm 15 유클라이). 캐릭터 6 Lv34 · 미션 1~11 클리어, 341 수락 22:26 = 글 1분 전. 레벨이 이야기보다 앞선 것(22 §16 · 피드백 #21 과 같음). 추천 = 수정 없음(원작 그대로) + 답변, 경험치 B안이 간극 줄임. 코드 · data 변경 없음."),
    _ds("#46 창고 등 카메라 앞뒤로 안 따라감 — 앞 맵 z 막이 넘어옴 (12-03 피드백)", "done", "12-03 구현(GitHub #46): FollowCamera z 막이를 정적 s_minZOrig → 카메라 값 _minZOrig 로, 맵 들어오면(Parse) 원작 카메라 생성자 기본값 −1000(막이 없음)으로 풀고 그 맵 caminfo 칸에 들어설 때부터 원작대로 막음(입장 칸에 caminfo 있으면 바로 그 값). 전수 재계산: 맵×앞 맵 513 경로 중 고치기 전 114 경로(90맵) 멈춤 → 고친 뒤 0, 입장 칸 자체 caminfo 로 카메라 뒤 생기는 곳 0. 06-카메라.md §8. 클라만 · data 변경 없음. 클라 빌드 오류 0. Play 미검증."),
    _ds("#45 요괴병기 스킬 설명 없음 — 게시판 68 (12-03 피드백)", "done", "12-03 구현(GitHub #45, 이슈 열어 둠 — 배포 때 닫음): 생성기 gen_weapon_skills.skill_desc → skills.csv · skills_tree.csv desc 열 = 원작 한국판 list_skill.gml comment 그대로(출처 → 원작 ID 경유, 없으면 중국판 list_skill.xml → l_string_table Korean, 둘 다 없으면 생성 오류). 원작 플레이어 스킬 289개(82 + 207) 전부 채움 · 빈 칸 0(GameDataValidator 가 잡음). SkillDef.Desc. 스킬 트리 말풍선 마지막 줄 = 설명(원작 0x6b15a7), HUD 스킬 칸 말풍선 이름 아래 설명(폭 230 줄바꿈 · 윗줄은 칸 위로). dataVersion 4054f5b7 → 클라 릴리스와 같이 배포. 빌드 0 · Shared 233 · DataTool 통과 · 클라 컴파일 오류 0. Play 미검증."),
    _ds("#44 퀘스트창 스크롤 맵 이동 뒤 유지 (12-03 피드백)", "done", "12-03 구현(GitHub #44, 이슈 열어 둠 — 배포 때 닫음): OriginalHud 정적 필드로 게임 켜 둔 동안 진행창 스크롤 위치 · 진행창 켜짐/꺼짐 · 미니맵 켜짐/꺼짐 기억. 저장 = 사용자 휠 · 누름 뒤 값만(다시 채우는 동안 · 숨김 순간 무시), DrawQuestProgress 가 Begin/EndQuestRefill → 새 줄 배치 끝(GeometryChangedEvent)에 복원 · 최대값 클램프, 같은 맵 갱신 · 창 다시 열기도 유지, 새 퀘스트 자동 스크롤 없음. 클라만(dataVersion 영향 없음). 클라 컴파일 오류 0. Play 미검증."),
    _ds("#66 게시판 사진 첨부 · 인게임 [리포트] 단추 (12-04 사용자)", "done", "12-04 구현(GitHub #66, 미배포): 사진 = DB feedback_image MEDIUMBLOB(마이그레이션 037, 글 삭제 시 같이 삭제) · 글 하나 4장 · 한 장 3MB · PNG/JPEG/GIF 머리 바이트 판별 · Caddy max_size 13MB. API POST /feedback/form · /feedback/{id}/images · GET·DELETE /feedback/images/{iid}. 런처 글쓰기·수정 [사진 추가](3MB·2560px 넘으면 1920px JPEG 85) · 글 보기 사진. 관리자 웹 글 상세 사진. 인게임 [리포트] = 채팅창과 물약 칸 사이, 누른 프레임 스크린샷(1920px JPEG) → 본문 창 [보내기]/[취소] → 게임 서버가 새 API 토큰(C2S_ApiTokenReq 0x0115, 프로토콜 43) → QA 글. 제목 = Shared ReportRules(미션 안 「미션 - 맵(id)」 · 밖 「진행 중 미션 - 맵(id)」 · 없으면 「맵(id)」), 본문 = 글 + 진단 + 최근 로그(토큰·URL·IP·이메일 가림, 4000자). 결과 = 가운데 위 알림, 실패 Error 로그. 서버 빌드 0 · Shared 273 · API 20 · admin-server 16 · admin-web build · 런처 빌드 0 · 클라 scratch 오류 0. Play 미검증 · 미배포."),
    _ds("#65 진행창 제목 옆 {미션} - {맵} - {몬스터} · 안내 글자 외곽선 (12-04 사용자)", "done", "12-04 사용자 「제목 옆에 {미션} - {맵} - {몬스터} 표기하라고 했던 거」 → 12-03 지시 원문은 {미션} - {맵이름}, 구현 9360734(v1.0.14) 에 몬스터 없었음 · 스크린샷 (0/0) = 진행 퀘스트 없어 표기 없음 · 안내 줄 [blue] 는 밝은 맵에서 대비 1.2:1. 구현: Shared QuestPlaceRules.TargetName — 처치·수집 = 목표 몬스터 번호가 실제 배치(count>0)된 맵의 그 몬스터(같은 이름 다른 번호 안 섞음, 앨리오 26 ≠ 징벌의 앨리오 50026) · 지정 맵 = 그 맵 몬스터(2개 넘으면 「외 N종」) · NPC 대화 · 달성 = NPC · 조사 = 맵까지만, 못 정하면 Error 로그. 표기 70% 폭 넘으면 줄바꿈. 진행창 글자 검은 외곽선 1px. 1차 2337 단계 전수: 대상 2028 · 못 정함 0 · 같은 이름 다른 번호 71 (표 22-부록_진행창_대상표기_전수.md). 빌드 0 · Shared 268 · 클라 scratch 오류 0. data 변경 없음. Play 미검증 · 미배포."),
    _ds("진행창 퀘스트 제목 뒤 미션·맵 표기 (12-03 사용자)", "done", "12-03: 진행창 제목 줄 끝 같은 줄에 「 - 미션 N - '맵'」(미션 밖 「 - '맵'」), 덧붙인 부분만 노랑 #EBC738 · 같은 글꼴 12pt. 맵 = 지금 단계 목표 맵(Shared QuestPlaceRules: 처치·드롭 스폰 맵 · 지정 맵 · NPC 맵 · 조사 지점 맵, 달성 = 완료 NPC 맵, 여럿이면 지금 맵 → 퀘스트 미션 → 필드 순), 미션 1~999 = 「미션 N」 · 1000 이상 = 이름. 폭 넘으면 제목 쪽만 「…」. 1차 1080 퀘스트 · 2337 단계 전수: 맵 표기 2138 · 장소 없음 198(휴대폰 보고 · 자동 완료) · 못 정함 0(시즌 이벤트 1988 원작 결손 1 — Error 로그). 클라 컴파일 오류 0 · Shared 테스트. Play 미검증."),
    _ds("#43 채팅 Enter 포커스 늦게 보임 · 타이핑 「...」 말풍선 · 채팅 말풍선 +1.5초 (12-03 피드백)", "done", "12-03 구현(GitHub #43, 이슈는 배포 때 close): A 원인 미확정 — 추정 수정: 입력칸 커서 색 = 밝은 글자색(ClientTheme.tss --unity-cursor-color) · 포커스 순간 다시 그림 + Enter→포커스→커서 그린 프레임→첫 글자 ms 진단 로그(채팅 열 때만 1줄) · Alt+Enter 로 채팅 안 열림. B 입력 중 내 머리 위 「...」 + 같은 맵 다른 사람에게도 — 프로토콜 38, C2S/S2C_ChatTyping 0x0112·0x0113(서버 같은 방 중계 · 보낸 사람 제외 · 연타 제한 클라 0.3초/서버 250ms · 방 떠나면 끔), 실제 말 오면 그 말, 끝나고 아직 입력 중이면 다시 「...」. C 채팅 말풍선만 4.5초(감정 3초 유지). data 변경 없음. 빌드 0 · Shared 235 · 클라 scratch 오류 0. Play 미검증."),
    _ds("#42 키보드로 시점 바뀜 — 시점 키 제거 (12-03 피드백)", "done", "12-03 구현(GitHub #42): ` 키 카메라 모드 순환 제거(사용자 지정, 원작 key_camera) → 모드는 설정 창 카메라 줄에서만, F9 룩뎁 시점은 #if UNITY_EDITOR 에디터 전용, 마을 도움말 문구의 ` 카메라 안내 뺌. 마우스 휠 줌(모드 1·2) · 전투 자동 거리 유지(원작). 06-카메라.md §9-3 · 37 문서. 클라만. 클라 빌드 오류 0. Play 미검증."),
    _ds("보스 데미지 숫자 = 타격 지점 (12-03 사용자)", "done", "12-03 사용자: 보스는 커서 숫자가 안 보임 → 위치만 타격 지점으로(보스만 · monsters.csv boss). 접점이 패킷에 없어 규칙 = 보스 발 + 1m(히트 이펙트 높이) · 보스 중심 → 공격자 방향 몸 반지름(CharacterView.Radius) 표면, 공격자 모름 → 보스 정면 표면 + Warn 보스마다 1회. 숫자 가운데 x · 기준선 +0.04em = 타격 지점, 화면 레이어에 같은 모양(−20° · 상승 · 흐려짐 · 54px · 색 그대로) · 보스 이동 따라감. 일반 몬스터 그대로. TownHud.ShowMonsterNumber(hitPoint) · TownController.Combat.BossHitPoint. 클라 컴파일 오류 0. Play 미검증."),
    _ds("몬스터 데미지 숫자 +4px (12-03 사용자)", "done", "12-03 사용자 요청(시안 없이 바로): 몬스터 데미지 숫자만 50px → 54px. 최종 px = round(16 × 1.02/1.25 × damageNumScale) → render_profile.json(data + StreamingAssets) effects.damageNumScale 3.8 → 4.15 (상한 5 안). 위치 · 상승 · 외곽선은 size 비례라 그대로 비례. 색 · 기울임 · 애니메이션 · 캐릭터 숫자 손 안 댐. 코드 변경 없음(서버 dataVersion 무관). Play 미검증."),
    _ds("데미지 숫자 쌓임(최대 6) 시안 (12-03, 확정 · 구현)", "done", "12-03 사용자 확정(「데미지 시안 굿. 적용하샘」) → 구현: 몬스터 숫자만 C 바꿔치기 대신 대상별 쌓임 — 새 숫자 = 맨 아래 기본 자리 · 100% · 겹침 맨 위, 이전 숫자 한 칸 0.45em(≈24px)씩 위로 0.12초 부드럽게 · 칸별 불투명도 100/85/70/55/40/27% · 최대 6개(7번째 때 가장 오래된 것 한 칸 더 올라가며 0.15초에 사라짐) · 수명 1.2초(0.4초 유지 뒤 0.9em 떠오르며 투명). 시안 01.Rebuild/08-2-데미지_쌓임_시안.html. 보스 스택 기준점 = 최신 타격 지점(시안 한 줄 쌓임과 같게). TownHud.ShowMonsterNumber · TickMonStacks(풀 재사용) · NamePlate.NumberAnchor. 03 문서 §3-1. 클라 컴파일 0. Play 미검증."),
    _ds("#41 던전맵 몬스터 레벨 범위 표시 (12-03 요청)", "done", "12-03 구현(GitHub #41, 이슈는 배포 때 close): 시티맵 지역 단추에 마우스 올리면 #22 미션 권장 레벨과 같은 설명창으로 「몬스터 레벨 Lv. 12~14 (지금 Lv. N)」(같으면 「Lv. 3」), 누르면 바로 이동. Shared CityZones.RegionLevelRange(spawns × monsters level, 보스 뺌) + 수련의 방 182~188(Lv. 33~51) 덧붙임. 알섬공원 164~165 · 지하수로 북 135~137 은 안 넣음(추천으로 정함 — 지역 원래 묶음). 배치 없는 지역은 Error 로그. data 변경 없음. Shared 테스트 지역별 값. Play 미검증."),
    _ds("미션 상세창 BOSS 단추 — 클리어 미션 보스 방 바로 입장 (12-03)", "done", "12-03 구현(사용자 요청 리메이크 개선, 30 §11-9 · 23 §4-1): 클리어한 미션(okquest 완료 = 다시 돌기 판정)만 [시작] 오른쪽에 [BOSS](같은 m_1 알약 · 크기 · 글꼴 · 색 — OriginalPanel.CloneButton, 보일 때 [시작] x 308 · 설명 글 높이 46). C2S_MissionStart.Boss(프로토콜 40) → 서버 검증 뒤 보스 방부터 다시 돌기. 보스 방 = Shared MissionBossEntryRules(okquest 보스 방 · 없으면 보스 배치 마지막 방, 여럿이면 최종 보스 — 추천으로 정함), 1차 42미션 정해짐 · 1 · 18 · 1003 은 보스 배치 없어 숨김(Error). 입장 자리 = 앞 방 문(없으면 maps.csv), 42방 걷는 칸 안 · 보스와 떨어짐 · floor_check 결함 0. 점수 · 퍼펙트 · High Score · 랭킹 기록 안 함(추천으로 정함). data 변경 없음. Shared 247 통과 · 클라 컴파일 오류 0. Play 미검증."),
    _ds("요괴병기 창고 전부 풀기 — 새 캐릭터도 8칸 (다음 배포)", "done", "12-03 사용자 확정: 프리서버라 요괴병기 창고 8칸 다 품. 지금 캐릭터 6명은 운영 DB arm_bank_slots 8 로 처리 완료(게시판 66 처리완료 · 댓글). 12-03 구현: ArmMenuRules.BankSlotsStart = 8(원작 2 · 사용자 결정 주석), API 캐릭터 생성이 8 을 넣음, migration 034(기본값 2→8 · 8 미만 줄 8 로). 창고 NPC 확장 = 원작 「더이상 확장이 불가능합니다.」(s_01557) 그대로 동작. NPC 대사 q_08019 「2개까지」는 원작 그대로. Shared 테스트 갱신. 다음 배포 때 서버 시작 시 034 적용."),
    _ds("v1.0.10-beta 배포 — #43 · #44 · #45 · #46 · #47 (12-02 00:06)", "done", "12-02: Unity 빌드 27(씬 만들기 포함, 씬 커밋 66ebb10) · GitHub Pre-release v1.0.10-beta · 서버 game · api = 66ebb10. /health ok · 프로토콜 35 · dataVersion 85738df4 · 마이그레이션 30 · 7777 ok. admin 그대로. Play 미검증."),
    _ds("1부 플레이 QA 진행표 HTML (PLAYQA)", "done", "PLAYQA(11-29): 01.Rebuild/00.설계/08-1부_플레이QA_진행.html ← tools/docs/gen_play_qa.py (이 생성기 데이터 부분 재사용 · 1차 영역 순서 그대로 + 튜토리얼 = 61단위, 단위마다 상태 · 플레이 체크리스트 · 연결 QA · 메모, 체크는 브라우저 저장 · [내보내기(복사)]). 상태 원본 QA_3-1/play_qa_state.json(메인이 고침, 지금 튜토리얼 · 미션 1 진행 중). 헤드리스 Chrome 캡처 · JS 시험 확인."),
    _ds("2차 플레이", "todo", "사용자 Play.")]})
p1.append({"title": "3-3 CI/CD 구축 · 오라클 클라우드", "tasks": [
    _ds("홈페이지 · 런처로 게임 업데이트", "todo", "main 에 올린 업데이트를 사용자가 런처/홈페이지로 받음."),
    _ds("구버전 게임 실행 막기 · 업데이트 유도", "todo", "인게임에서도 버전이 다르면 업데이트로 안내."),
    _ds("Oracle 인스턴스 · 도메인", "doing", "가입 완료, SSH 키 ~/.ssh/ghostx_oci. A1.Flex 2 OCPU/12GB · Ubuntu 24.04 · DuckDNS."),
    _ds("VM 설치 (MySQL · Redis · API · 게임 · 관리자 · Caddy · 방화벽)", "todo", "deploy/ 파일 준비됨."),
    _ds("운영 기본 (백업 · 로그 · 자동 재시작)", "todo", "일일 mysqldump · 복구 시험."),
    _ds("CI/CD (GitHub Actions 또는 로컬 스크립트 → 오라클)", "todo", "로컬에서 클라우드로."),
    _ds("관리자 화면 피드백 A1~A8 · 대상별 배포 (ADMIN)", "done", "ADMIN(11-30, 어드민_피드백.md): A8 아이템 · 몬스터 고르기 = 팝업(검색 · 실제 분류 탭 · 그림 카드 · 페이징, 지급 · 우편 · 회수 · 운영값 공통, 분류 한글) ·A1 맵 번호 → 이름(모든 화면) · A2 아이템 = 원작 아이콘 1:1 카드 6×4 + 페이징 · 위치 탭 + 카드 정보, 「?」 = 관리자 서버가 arm_items.csv(재료 · 시드) 안 읽던 것 고침 · A3 몬스터 나열 문단 삭제 → 몬스터 검색으로 키 자동 · A4 몬스터 BP 카드(변환 모델 렌더) · A5 설명 항목별 · 표 줄바꿈 · 한글 이름 · A6 deploy-server.ps1 -Only admin|game|api · -Icons · -UpdateScripts, gx-deploy 대상별 빌드 · --no-deps · 버전 · 백업 · 되돌림, 관리자만이면 마이그레이션 · 백업 없음 · A7 초대 코드 · 필드/던전 이동 · 캐릭터/계정 삭제 · 복구 · 아이템 회수 · 강화 · 우편 · 값 수정 · 드롭/리스폰 카드(게임 서버 명령 5개 추가 → 게임 서버 배포 필요, 프로토콜 · 마이그레이션 변경 없음). 그림 = build/admin_icons(리포 밖, 아이템 3,494 · 몬스터 955/957). admin-server 테스트 9/9 · admin-web lint · tsc · build 0 · 서버 빌드 0 · Shared 103 · 가짜 API 화면 18장 1440 폭 확인(넘침 · 콘솔 오류 0) · 미리보기 HTML 새로. 배포 대기(메인)."),
    _ds("관리자 캐릭터 상세 — 현재 위치 기본값 · 미션/맵 2단 콤보 (12-03)", "done", "12-03 어드민 A9: 이동 칸 기본 선택 = DB character.map_id(마을 · 필드면 필드 칸, 미션 맵이면 필드 칸 첫 맵 + 「지금 위치 … 마을 · 필드 아님」 작은 글 · 미션 칸에 그 미션 · 그 방). 미션 이동 = ① 미션 ② 그 미션 안 맵(mission_maps.csv seq 순 중 maps.csv 조립 던전 맵, GET /admin/meta missions[].maps · enterMaps, 「이름 · 번호」), 조립 방 없는 미션은 단추 꺼짐. 게임 서버 CHAR_MISSION {missionId, mapId?}: 미션 맵 · 조립 검사, 밖 = 그 방 새 인스턴스(진행 시작) · 같은 미션 진행 안 = MoveInMission 으로 그 방 · 다른 미션 안 · 끝난 진행 = 실패. 관리자 gradle bootJar · test(DB 테스트 건너뜀) · admin-web tsc · lint · build 0 · dotnet build 0 · Shared 247/247. 배포 대기 — 관리자(admin · adminweb) + 게임 서버 같이."),
    _ds("배포 안내 알림 · 10초 종료 · 접속 이어하기 (12-03)", "done", "12-03 사용자 요청: release 3/4 업로드 시작 직전 server_command NOTICE_ALL 「서버 업데이트를 올리는 중입니다. 약 N분 뒤 서버 배포로 잠시 접속이 끊깁니다.」(N = build/release_timings.json 지난 업로드 + 서버 이미지 빌드 평균) → 4/4 이미지 미리 빌드(-BuildOnly) → SHUTDOWN_NOTICE 「잠시 후 서버 배포로 인해 10초 뒤 강제 종료됩니다.」 → 10초 뒤 전원 저장 · 접속 끊기(첫 화면 사유) · 새 접속 막음 → 처리 완료 확인 뒤 교체. 안내 = 맵 이동 알림 자리(화면 가운데 위, 채팅 X, 프로토콜 변경 없음 — 머리 「[서버] 」). 이어하기 = player_resume_state(migration 035) JSON: 미션 진행(방 · 몬스터 HP/죽음/리스폰 · 바닥 상자 · 처치/콤보 · 보스 · 다시 돌기 · 경과 시간) + 사람별 방 · 자리(24시간 유예 → 같은 진행 · 같은 방) · 시간 제한 퀘스트 남은 시간(꺼진 시간 제외) · 입장권 문 · 요괴병기 패시브 버프. 서버 SIGTERM 도 저장(ResumeStopHook). 24시간 넘음 · 정의 바뀜 = Warn/Error 후 원래 규칙. 옛 서버가 모르는 명령이면 경고만. deploy/server-notice.ps1 · release.ps1 -NoNotice · 시간 기록(release · local_update). dotnet build 0 · Shared 247/247(새 5) · 클라 scratch 오류 0. 이번 배포는 운영 서버가 옛 버전이라 알림 · 이어하기 안 됨(다음 배포부터). Play · 운영 시험 미검증."),
    _ds("클리어한 미션 보스 처치 후 컷신 생략 (12-03)", "done", "12-03 사용자 「최소 1번 깬 미션은 보스 잡은 이후에 컷신 안 나오게」(+ 「2번째 깨는 미션인데 영상 나와서 불편」 — 로그 근거: 미션 2 다시 클리어(최초 False) 뒤 es16 이 나왔음). 이번 진행 전에 이미 클리어한 미션(서버 DB character_mission.cleared — 미션 방 입장 때 S2C_MissionRecords 로 받아 둠, 다시 돌기 · BOSS 단추 포함)이면 보스 처치 장면 bossclear(23줄, 실제 해당 22) · 미션 클리어 장면(30줄 + 뒤따르는 es53 · 무대 맵 장면) 안 틂, 첫 클리어는 그대로. 장면 끝에 걸린 로직 없음 → 결과 창 · 자동 나가기는 기다림 없이 바로, 퀘스트 · 아이템 · 클리어 판정은 서버라 무관. 영상 파일 재생은 시작 화면뿐(미션 무관). 기록 못 받으면 Error + 원작대로(클리어 장면은 FirstClear). 프로토콜 · data 변경 없음(클라만). dotnet build 0 · Shared 247/247 · 클라 scratch 오류 0. Play 미검증 · 다음 배포에 포함."),
    _ds("ESC 메뉴 [쇼핑타운] 단추 · 미션포기 활성 · 메뉴 뒤 이름표 비침 (12-03)", "done", "12-03 사용자: 미션포기 아래(원작 빈 칸 = 숨긴 채널이동 자리) [쇼핑타운] — 미션포기와 같은 m_1 알약 · 크기 · 단추 글자(syspop 6단추도 같은 도현체 #00FFFF 로). Shared TownReturnRules: 본편 미션(273맵) = 포기 O · 쇼핑타운 X / 좌측 상단 추가 던전 1001~1016(55맵) = 포기 X · 쇼핑타운 O / 그 외 마을 · 필드(113) = 포기 X · 쇼핑타운 O / 쇼핑타운 · 튜토리얼 = 둘 다 X(추천). 불가능 = 흐림(원작 0x6bef40) + 누르면 안내 상자. C2S_TownReturn 0x0114(프로토콜 41) → 서버 재판정 + 쓰러짐 · 거래 · 대화/장면 · 자동 나가기 거절 → 120 입장 위치(페이드), 파티 유지 · 혼자 이동, 확인 창 없음. 서버 미션포기도 추가 던전에선 거절(클리어 뒤 자동 나가기는 통과). 이름표 비침 = 순서 아님 · 원작 틀 반투명 → 틀 뒤 불투명 판. dotnet build 0 · Shared 테스트(새 TownReturn1203) · 클라 scratch 오류 0 · UIBIG 넘침 0. Play 미검증."),
    _ds("미션 안 진행창에 일반 퀘스트도 표시 (12-03)", "done", "12-03 사용자 「미션에 들어가면 미션퀘만 보이고 일반퀘가 안 보이더라. 이거 고쳐.」 원인 = 원작 규칙 그대로(22 §7-1 0x70c491: 미션 안 = missioncode ≠ 0 · fieldmission = 지금 미션만) → 사용자 개선: 미션 안에서도 미션퀘(원작이 보이던 것) 먼저 · 그 아래 일반 퀘스트(번호 순, 추천). 제목 숫자 · 노란 미션·맵 표기 · #48 전화 대기 줄(맨 아래) · #44 스크롤 유지 그대로. 미션 밖은 원작대로. 클라만(TownController.Quest.ProgressOrder), 프로토콜 · data 변경 없음. 클라 scratch 오류 0. Play 미검증."),
    _ds("경험치 과속 원인 분석 — 백수의왕사자 미션 16 Lv47 (12-04)", "done", "12-04 분석만(코드 · data · DB 변경 없음): 01.Rebuild/00.설계/경험치_과속_원인분석_2026-12-04.md. 1순위 = 11-30 확정 B안(레벨 표 Lv13~ ×L/12 · mob_k 4) 미적용(gen_exp.py · exp.csv · tuning mob_k 15 · 배포본 dataVersion 3ea405439315 모두 옛 값), 운영 exp.mult 0.475 임시 유지(요괴병기 성장도 ×0.475). 지금 곡선 = 일반 플레이어 미션 16 클리어 Lv38.5(적정 31~32), 처치 EXP 50~68%. 테스터 +9 = 미궁 10개 첫 클리어 결과(2.63백만) · 미션 반복 · 필드 사냥. 퀘스트 EXP 원작 그대로(표본 7개 xml 일치) · 중복 · 숨은 배수 없음. 추천 = B안 + exp.mult 1.0(사용자 착수 신호 필요), 선택 = 결과 EXP 60→30%."),
    _ds("B안 경험치 곡선 적용 · 앞선 캐릭터 레벨 조정 — GitHub #64 · 게시판 95 (12-04)", "done", "12-04 사용자 결정 구현(배포 전 · 클라 릴리스와 같이): exp.csv Lv13~ × L/12 (gen_exp.py, Lv20 457,917 · Lv30 1,424,375) · tuning exp.mob_k 15→4 · monsters.csv exp ÷15×4 · mission.exp_perfect_pct 60→30. migration 036 = Lv13+ exp × L/12 · 운영값 exp.mult 줄 지움(0.475→1.0) · 세 캐릭터 server_command CHAR_LEVEL_ADJUST(백수의왕사자 47→31 · 밤새서배포함 26→15 · 모더니아 22→13). 새 규칙 Shared LevelAdjustRules + GameWorld.LevelAdjust.cs: 분배 스탯 · 스킬트리가 새 레벨 포인트를 넘으면 초기화(요괴병기 마스터리 단계 되돌림), 초기화 남은 횟수 유지. 새 시뮬레이션 일반 포함 · 메인만 모두 적정 22/22(미션 16 클리어 Lv31.7 · 22 Lv40.9). 장착 장비 레벨 제한 걸림 없음 · 요괴병기 데리고 다니는 칸 제한(Lv+5) 넘는 것 그대로 둠(결정 필요). 미션별_적정_레벨.md §5. dotnet build 0 · DataTool validate 통과 · Shared 266/266 · API 4 통과(DB 15 건너뜀). 마이그레이션 · 명령은 운영 DB 미실행(SELECT · EXPLAIN 미리보기만) — 배포 때 검증. dataVersion 바뀜."),
    _ds("레벨 내린 캐릭터의 퀘스트 되돌리기 + 보상 아이템 회수 — GitHub #67 · migration 038 (12-04)", "done", "12-04 사용자 지시 구현(배포 전 · 서버 단독 배포 가능 — data · 프로토콜 그대로): Shared QuestLevelFixRules + GameWorld.QuestLevelFix.cs 새 명령 CHAR_QUEST_LEVEL_FIX — 수락 레벨 > 지금 레벨 + 선행 · 진행 조건 연쇄 → 진행 줄 지움 · 완료 비트 끔 · 보상 아이템 회수(item_log 70 기준, 71 기록, 장착 · 손댄 장비는 회수 안 하고 결정 필요 로그, 없으면 건너뜀) · EXP · 원 회수 안 함 · 이벤트 퀘스트 제외. CHAR_LEVEL_ADJUST 도 같은 트랜잭션에서 함께. migration 038 = 세 캐릭터 명령. 운영 DB SELECT 미리 계산: 백수의왕사자 완료 삭제 6(미궁 830~835) · 밤새서배포함 완료 삭제 6(133 · 201 · 202 · 806~808) + 부활의 생령 1 회수 · 모더니아 완료 삭제 19(109~117 · 133~142) + 진행 취소 1(201) + 부활의 생령 2 회수 · 견고한 큐브 1 건너뜀(사용함). 연쇄 추가 0 · 장착 회수 보류 0. character_mission · 칭호 · 도감 · 장면 그대로. 미션별_적정_레벨.md §7. build 0 · validate 통과 · Shared 277/277 · API 4(16 건너뜀). 명령 실제 실행은 배포 때."),
    _ds("미션 23~37 원작 권고 레벨 적용 — Lv50~59 표 ×1.7 · 23~37 권장 레벨 — #64 (12-04)", "done", "12-04 범위 변경 뒤 적용(배포 전 · B안과 같은 릴리스): exp.csv Lv50~59 만 × 1.7 더(gen_exp.py, Lv50 10,122,083 · Lv59 16,089,792, Lv49 이하 그대로) · §1 표에 23~37 행 → missions.csv cap_level · rec_min · rec_max 15줄(예 23 「Lv. 42~43」 · 31 「Lv. 51~52」) · migration 036 Lv50~59 exp × L × 17/120 (세 캐릭터 목표 31 · 15 · 13 그대로). 재시뮬레이션 1~37: 1차 1~22 22/22 · 23~29 7/7, 2차(혼자 기준) 1~22 22/22 · 23~37 15/15(전 11/15), 최대 +0.8. dotnet build 0 · validate 통과(dataVersion d089e586…) · Shared 273/273 · API 4 통과(16 건너뜀). 30~37 미션 몬스터는 spawns 없어 원작 배치표로 계산 — 2차 배치 뒤 재확인. 분석 기록: 사용자 정리 표(2012 Ultimate 영상 지역별 구간)를 미션별_적정_레벨.md §1-2 · §6 으로 기록. 진입 레벨 15개 전부 원작 list_mission 과 같음(23~29 한국판 = 1차 · 30~37 중국판, 29 는 한국판 49 · 중국판 50) → 24~30 「확인」으로 올림. 시뮬레이션(§6, scratchpad explv\\sim4.py): 1차 미션 1~29 = 1~22 22/22 + 23~29 7/7(일반 포함 · 메인만, 최대 +0.8) → 1차 B안 고칠 것 없음. 2차 23~37 = 메인만 15/15 · 일반 포함 11/15(미션 32~35 +1.1~+3.0, 미션 35 에서 만렙 — 원작 중국판 사막 도시 퀘스트 EXP 가 큼). 30~37 미션 몬스터는 spawns.csv 없어 원작 배치표로 대신. → Lv50~59 ×1.7 로 적용(위). 1차 진행 결과 변화 없음(Lv49 이하 그대로)."),
    _ds("#66 후속 — 리포트 창 동안 몬스터 상호작용 · 공격 없음 + [리포트] 단추 빨간 칩 (12-04 사용자)", "done", "12-04 구현(미배포 · 서버 · 클라 함께 — 프로토콜 43 → 44): SafeKind.Report(4) — 단추 누른 순간 C2S_SafeState(Report) → 창이 닫힐 때까지(보내기 완료 · 취소 · Esc · 실패 후 닫기 · 찍기 실패) 서버 Player.Safe = 몬스터가 노리지 않음 · 피해 0 · 내 공격 · 스킬 거절, 클라도 공격 입력 잠금. 상한 180초(ReportMaxSeconds = NPC 대화와 같음, 다시 알려도 안 늘어남) · 쓰러짐 · 맵 이동 · 끊김이면 풀림, 로그 한글. 27 문서 보호 표에 줄 추가. 단추 = 빨간 칩 #D62E2E(호버 #EB4242) + 흰 글자 · 둥근 모서리, 남색 바탕 · 청록 줄 제거, 자리 · 크기 그대로. 서버 빌드 0 · Shared 280/280 · 클라 scratch 오류 0. Play 미검증."),
    _ds("요괴병기 레벨 하향 + 요괴병기 경험치 = 캐릭터와 같은 양 · 같은 표 — GitHub #68 · migration 039 (12-05)", "done", "12-05 사용자 결정. ① 세 캐릭터 요괴병기 레벨을 운영 DB 에 직접 적용(백업 04.DB_백업/20261205-요괴병기레벨, 트랜잭션 · 재조회 확인): 밤새서배포함 제트윙 22→19 · 파군성 28→19, 백수의왕사자 블랙나이트 42→35 · 적룡왕 46→35, 모더니아 풀꽃이 29→20 · 매그넘 22→16 (경험치 0, 창고 그대로, 스킬트리 변화 없음). 규칙 Shared WeaponLevelAdjustRules = min(지금, max(캐릭터, 원작 기본 레벨)), 데리고 다니는 칸이면 캐릭터 + 4 이하, 스킬트리는 넘으면 초기화. 새 명령 CHAR_ARM_LEVEL_ADJUST + CHAR_LEVEL_ADJUST 도 요괴병기 같이. ② 원인 = 요괴병기 처치 몫 ÷ mob_k · 따로 표라 B안 뒤 미션 15 에 요괴병기 Lv59 → weapon_exp.csv = exp.csv · 처치 몫 = 캐릭터 몫 그대로(원작 16 문서, 12-04 「속도 그대로」 폐기). 시뮬레이션: 요괴병기가 캐릭터보다 메인만 1~2.6 · 일반 포함 2~5 아래. migration 039 = arm_exp 새 표 비율 보정 + 세 캐릭터 재확인 명령. 미션별_적정_레벨.md §8. build 0 · validate 통과(dataVersion 41ff02de…) · Shared 283/283. data 바뀜 → 클라 릴리스와 같이 배포. 명령 · 마이그레이션 실제 실행 미검증."),
    _ds("#55 미션 23 제한시설(233325) es111 보스 처치 장면 — 퀘스트 661 달성 때 방 알림 (12-05)", "done", "12-05 작업자(메인 지정 — #56 은 사용자 지시로 취소 · 되돌림, #40 은 Play 확인 · 사용자 결정 대기라 건너뜀). 원인 = 233325 에 boss = 1 · 장면 배우 몹이 없어 서버가 S2C_DungeonClear 를 안 보냄. 추천안대로 Shared RoomBossNoticeRules.QuestRooms [233325] = 661 · 서버 QuestOnKill → OnSceneQuestAchieved(그 방 type 6 목표로 달성한 순간, 미션 진행 중) → NoticeRoomBossDown(한 번 · 장면 보호). 미션퀘 710 으로는 안 틂. 10081915 es77 은 퀘스트 365 가 클리어 퀘스트 364 뒤에만 받아져 12-03 「클리어한 미션 장면 생략」에 늘 걸림 → 사용자 결정 대기(#55 열어 둠). gen_quest_fx.py 검사 21곳 정상 · Issue55 테스트 추가. data · 프로토콜 변경 없음(서버 단독 배포 가능). build 0 · Shared 통과. Play 미검증."),
    _ds("#69 (진단 틀림 → 되돌림) 전화를 거절 · 놓친 채 미션을 나갔다 들어오면 시작 방 문이 안 열림 — 커밋 88deb28 (게시판 #97 · #85, 12-05)", "done", "【진단 틀림 → 되돌림 12-05】 사용자 확인: 진짜 원인 = 실패한 미션 상태(미션 포기하니 2건 다 정상). 88deb28 은 git revert(테스트 포함) — 아래 「#69 미션 실패 자동 포기」 줄 참고. 예전 기록: 12-05 작업자(메인 지정 — 미션 진행 피드백 1건). 원인(틀림) = 미션 방 닫힌 문(#50 · #51) 여는 조건 ② 가 전화가 이미 온(Offered) 휴대폰 줄기 퀘스트를 근거에서 뺌 → 거절 전화는 그 방(activate_map)에서만 10분 뒤 다시 오는데 문이 닫혀 못 감. 미션 5 95(50107) · 미션 3 45(30143) 계산 재현. 수정 = Shared MissionGateRules.MemberReason ② 에서 Offered 제외 줄 삭제(붙잡기 HoldHere 는 그대로). 1차 줄기 휴대폰 퀘스트 38건 × 문 211번: 전화 옴 · 안 옴 열림 같음(고치기 전 다름 여러 건) → #50 · #51 첫 진행 증명 그대로. Issue69MissionGatePhoneTests 3개. 서버(Shared)만 — 클라 · 프로토콜 · data 변경 없음(서버 단독 배포 가능). build 0 · Shared 289/289. Play 미검증."),
    _ds("#59 탑승(합체) 중 탈것 동작 없음(미끄러짐) + 탑승 달리기 속도 (12-05)", "done", "12-05 작업자. 원작 중국판 exe 재확인: 합체 + 계열 4 면 탈것에 XA 를 같이 틂 — 대기 XA_STAND · 달리기 XA_RUN · 점프 XA_JUMP1/2 · 낙하 XA_FALL1/2 · 착지 XA_LANDING1/2 · 사다리 XA_CLIMBUP/DOWN · XA_HANG2JUMP · 피격(1~4 모두 XA_ATKD_1) · KO · 기절 · 일어남 · 방어 · 감정 표현, 공격 · 스킬은 안 틂(0x4181a0 · 0x421c10 · 0x423600 등, 02 문서 표). 원인 = 탈것이 손 무기 부품처럼 XA_STAND/XA_ARMS ClampForever 로 굳음. 고침 = 클라 CharacterView.Mount.cs(캐릭터가 새로 튼 동작 → 짝 XA 같은 보간 · 반복은 위상/배율 따라감, 내 캐릭터 · 남 공용, 클립 없으면 Error). 속도 = 원작 0x421dad 땅 속도 × 1.6(합체 중만) → Shared MountRules: 탑승 합체 중 move_speed 5 × 1.6 = 8.0 m/s(예전 6.5), 서버 이동 검사 · 클라 같은 값. data · 프로토콜 변경 없음 — 서버 · 클라 같이 배포. build 0 · Shared 289/289(Issue59MountRunTests 2 포함) · 클라 scratch 0. Play 미검증."),
    _ds("#69 미션 실패 자동 포기 — 실패(시간 초과)한 퀘스트에 막혀 미션 5 지하철 역사 → 승강장 못 감 (게시판 #97 · #85, 12-05)", "done", "12-05 작업자(진짜 원인 = 사용자 확인: 실패한 미션 상태, 포기하니 2건 다 정상). 88deb28(전화 온 퀘스트 문 판정) 진단 틀림 → git revert 1a789b0. 리메이크 실패 경로 = ① 시간 제한 퀘스트 초과 → 상태 5(character_quest 저장 — 원작도 5 로 남겨 [포기]로만 지움, 22 §4-5 · §4-9) ② 미션 M6 전원 사망 · 나가기 · 유예 지남(진행만 끝, 퀘스트 · 기록 안 바뀜). 남는 건 ① 뿐: 실패한 95(미션 5, 600초)는 닫힌 문 ①(진행 3) · ②(받을 수 있음) 어디에도 안 걸려 50101 → 50103 이 안 열림 + 완료 · 다시 받기 · 다른 시간 제한 퀘스트(동시 1개)도 막힘. 고침 = 서버 CheckQuestDeadlines: 상태 5 → 곧바로 [포기] 단추와 같은 경로 GiveUpQuest(새로 뽑아 OnQuestGiveUp 공용 — 휴대폰 퀘스트는 상태 2 로 남아 휴대폰 창에서 다시 받기), 접속 뒤(Ready) 남아 있던 상태 5 줄도 자동 포기. 클라 s_01555 「시간 제한 퀘스트를 실패하였습니다.」 = 화면 가운데 위 알림(채팅 X) → 포기 알림 s_01611 빨강. 운영 DB 상태 5 줄 0건(SELECT, 12-05) → 마이그레이션 없음. 프로토콜 · data 변경 없음 — 서버 · 클라 같이 배포(서버만 올려도 동작, 알림 자리만 예전). build 0 · Shared 286/286 · 클라 scratch 0. Play 미검증."),
    _ds("#70 대검 총 형태(건슬링거) 기본 공격 총소리 안 남 — 커밋 688cc32 (12-05)", "done", "12-05 작업자. 원인 = 원작 총소리는 공격 시작이 아니라 동작 이벤트 atk(타격 프레임) 처리 0x41c8ac~0x41d0ee 가 냄(클립 CA_X_B_ATK_1~5 → atk_3_9 0x41d05e, 5타 ask_3_0_2 추가 0x41d076~) — 리메이크는 sap footprint 만 처리해서 안 남. 시작 소리 atk_3_21~25 는 원작 Sound 에도 없음(무음 유지). 고침 = tools/ui/import_sounds.py 가 sap atk 시각을 남 c10003 · 여 c20003 따로 anim_atk.txt(10줄)로 뽑고, GxAnimSound.AtkEvent 가 그 시각을 지날 때 음량 1.0 · 내 캐릭터 2D · 남 3D 6m · 좌우 가운데, 표 누락은 Error. 대상 6종 30004 · 30005 · 30010 · 30016 · 30023 · 30026 × 남녀. 10-사운드 §5 · 02 문서 정정. 클라만(코드 + 소리 표) — 서버 · data · 프로토콜 · 씬 변경 없음. build 0 · Shared 288/288 · 클라 scratch 0. Play 미검증."),
    _ds("#59 후속 — 탑승 합체 대쉬 · 공중 전진 속도 원작대로, 커밋 ed6aa00 (12-05 사용자 결정)", "done", "12-05 작업자. 사용자 결정: ① 탑승 장착 · 합체 안 함 move_mul 1.30 그대로 유지(원작 ×1.0 과 다름, 02 문서 「리메이크 결정」 기록) ② 합체 중 대쉬 = 원작 0x421e70 땅 속도 × 2(1.6 배 안 붙음) → 서버 이동 검사 상한 16 → 10 m/s (원작 · 클라는 탑승 대쉬 자체 없음 그대로) ③ 합체 중 공중 수평 = 원작 고정값(exe 재확인 0x41568c 3.6 · 0x4157de 3.0 · 0x415906 3.6) → 8.0 · 6.67 · 8.0 → 3.6 · 3.0 · 3.6 m/s (J1 땅 속도 비율은 탑승 합체에만 안 씀, 33 §14). Shared MountRules.DashSpeed · AirSpeed 를 서버 GameWorld.OnMove · 클라 ClientData.DashSpeed → StartDash · LocalPlayer 공중 속도가 같이 씀. 다른 계열 · 합체 전 · 남녀 변경 없음. data · 프로토콜 변경 없음. build 0 · Shared 288/288 · 클라 scratch 0. Play 미검증 · 미배포."),
    _ds("피드백 목록 · 미션퀘스트 우선순위 정리 (12-05, 읽기 전용)", "done", "12-05 작업자. 게시판(처리완료 아닌 QA 29 · 정보 2) + 이슈 열림 7 + QA 문서 대조 → 워크스페이스 피드백_목록_2026-12-05.html 하나(사용자 정정으로 두 HTML 합침 — F-01 ~ F-32 우선순위 순, 중복 4쌍 합침, 항목마다 컨펌 칸; 사용자 지적으로 재조사 — 새 [리포트] 글 #104 ~ #108 · HANDOFF 미등록 2건 추가): P0 3 = #56 석양1→2 출구 + 그 때문에 막힌 메인스토리 348 + 미궁 홍염 804 보고 불가 · P1 7(미궁 1014/1015 보스 · 미션 12 비샤포 출구 칸 · 수레바퀴 이동 · 패시브 · 합성 옥 · 높이 피격 · 시드 겹침) · P2 16 · P3 3. 게시판만 남은 것 #74 · #98 · #96. 코드 · data · DB 쓰기 · 이슈 · 게시판 상태 변경 없음 — 사용자 컨펌 뒤 수정."),
    _ds("v1.0.20-beta 배포 — 피드백 F-01~F-12 · F-30 + 경험치 항목별 운영값 (12-05 19:14)", "done", "12-05 메인(하위 agent 없이 하나씩): 03322b6 F-01(#56) · 27e17cc F-30 · d26aaee F-03 · fab60c5 F-04 · 8c4cae2 F-05 · fe42da3 F-06 · 66116c5 F-09 · 7fadc1b F-10 · 41c2878 운영값 quest.exp.mult · mission.exp.mult · arm.exp.mult · cd0962b F-07(닫힌 미션 문 12m 안 GO 끔) · F-11(봉인의 궤 OBJ_ON 상태 쌍 모델 끝 자세 유지) · F-12(es67 무대 140175 → 기관실 1016). local_update 빌드 47 → release 빌드 48 · 프로토콜 44 · dataVersion 503b75c3…, game · api 교체 + -Only admin(admin · adminweb). /health 200 · game healthy · 이어하기 1명. 게시판 15건 처리완료, 이슈 #56 close. Play 미검증."),
    _ds("친구 배포 · 실서버 리허설", "todo", "친구 6~7명, 1명과 접속 시험 먼저.")]})

p2 = build_section("p2")
p2.append({"title": "필드 몬스터 (중국판 전용, 미션 밖)", "tasks": field_mob_area("p2")})
p2.append({"title": "요괴병기 중국판 전용", "tasks": weapon_area("CN")})
p2.append({"title": "2차 검증 · 업데이트 배포", "tasks": [
    T("Lv50 → 59 통으로 플레이", "todo", "사막도시 권역."),
    T("캐릭터 레벨 상한 50 → 60", "todo", "원작 중국판 기준."),
    T("업데이트 배포", "todo", "1차 갱신 스크립트 · 런처로.")]})

SECTIONS = [
    {"id": "c", "title": "기본 · 공통", "desc": "1차 · 2차 모두가 쓰는 인게임 시스템 · UI · 도구. 여기서 한 번 만들면 2차도 그대로 씀.", "days": [16.5, 30.5], "areas": COMMON},
    {"id": "p1", "title": "1차 — 원작 한국판 콘텐츠", "desc": "master 표 출처 공통 + 한국판. 미션 45개 · Lv1~49, 거점 쇼핑타운 · 빼마사원. 지역 · 미션을 퀘스트 레벨 순으로 정렬.", "days": [28.5, 52.5], "areas": p1},
    {"id": "p2", "title": "2차 — 중국판 전용 콘텐츠", "desc": "master 표 출처 중국판. 저레벨 추가 던전 + 사막도시 권역 Lv50~59.", "days": [12, 24], "areas": p2},
]

excluded = sorted({f"{m['ko_name']} {m['id']}" for m in excluded_maps})

# ---------------------------------------------------------------- HTML
CSS = open(os.path.join(HERE, "dev_progress.css"), encoding="utf-8").read()
JS = open(os.path.join(HERE, "dev_progress.js"), encoding="utf-8").read()
page = f"""<!doctype html>
<html lang="ko"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<title>GhostX 개발 진행표</title><style>{CSS}</style></head>
<body><main>
<h1>GhostX 개발 진행표</h1>
<p class="lead">목표 = 서버에 올려 친구들과 같이 플레이. <b>1차 = 원작 한국판 콘텐츠</b>(미션 45 · Lv1~49) → <b>2차 = 중국판 전용</b>(미션 24 · Lv50~59 포함). 배포 구축은 1차 개발이 끝난 뒤. 위에서 아래가 작업 순서. 영역 제목을 누르면 작업, 작업을 누르면 내용.<br>
<span class="muted">생성: <code>python -I tools/docs/gen_dev_progress.py</code> (원작 master 표 · 원작 퀘스트/NPC xml · 리메이크 data 로 자동). 원작 클라엔 몬스터 배치표가 없어 미션 몬스터는 원작 번호 앞자리, 필드 몬스터는 퀘스트 목표 기준.</span></p>
<div class="sum" id="sum"></div>
<p class="legend">일수 = 섹션 단위 어림값(Claude 구현 + 사용자 Unity 확인 하루 단위, 최근 속도 기준 — 편차 큼). 막대 = 작업 개수 기준 완료(초록) · 진행중(노랑).</p>
<div class="tools"><button onclick="toggleAreas(true)">영역 모두 펼치기</button><button onclick="toggleAreas(false)">모두 접기</button>
<label><input type="checkbox" id="hideDone" onchange="hideDone(this.checked)"> 완료 숨기기</label></div>
<div id="root"></div>
<div class="sec"><h2>범위 밖</h2><div class="out"><ul>
<li>PvP 맵 (공식대전 · 연습대전) · 아지트 — {E(', '.join(excluded))}</li>
<li>메인 스토리 1·2부 재구성 — 퀘스트는 원작 흐름 그대로 · 뇌신 — 보류</li></ul></div></div>
</main>
<script>const SECTIONS = {json.dumps(SECTIONS, ensure_ascii=False)};
{JS}</script></body></html>"""
with open(OUT, "w", encoding="utf-8") as f:
    f.write(page)

def stat(areas):
    c = {"done": 0, "doing": 0, "todo": 0}
    for a in areas:
        for t in a["tasks"]:
            c[t["s"]] += 1
    return c
for s in SECTIONS:
    print(f"{s['title']}: 영역 {len(s['areas'])}개 · {stat(s['areas'])}")
print("출력:", OUT)
