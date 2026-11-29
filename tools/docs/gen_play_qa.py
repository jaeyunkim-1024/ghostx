"""1부(1차 · 원작 한국판) 플레이 QA 진행표 HTML 생성.

    python -I -X utf8 tools/docs/gen_play_qa.py

입력
  - 상태 원본(메인이 고침): <작업폴더>/01.Rebuild/00.설계/QA_3-1/play_qa_state.json  (단위 id → status doing/todo/done · memo, now = 지금 할 것)
  - QA 목록(읽기만): 01.Rebuild/00.설계/QA_3-1/QA_목록.md  (# · 영역 · 내용 · 상태 → 단위에 자동 연결, 애매한 것은 아래 QA_MANUAL)
  - 개발 진행표 생성기 gen_dev_progress.py 의 데이터 부분(「기본·공통 (손으로 적음)」 앞까지)을 그대로 실행해
    1차 영역 순서(지역 · 미션을 퀘스트 레벨 순) · 영역별 퀘스트 · 미션 · 맵을 재사용 — 07 진행표와 순서가 같다.
  - data/quests.csv(story · 수락/완료 NPC) · quest_objectives.csv(목표 줄) · missions.csv · mission_maps.csv · maps.csv
    · spawns.csv · monsters.csv · npcs.csv · map_routes.csv · quest_fx_scenes.csv · items.csv, Shared CityZones.cs(시티맵 지역 단추)
  - 튜토리얼 단계 = 01.Rebuild/00.설계/11-튜토리얼_시작_스토리.md §0 · §1-3 (아래 TUTORIAL_STEPS 에 손으로 옮김)
출력: <작업폴더>/01.Rebuild/00.설계/08-1부_플레이QA_진행.html (더블클릭으로 열림 — 외부 CDN 없음, 글꼴은 리포의 도현체 · Pretendard 로컬 경로)
체크 상태는 브라우저 localStorage 에만 저장(접근 실패해도 페이지는 정상), 맨 위 [내보내기(복사)] 로 텍스트 보고.
"""
import csv, html, json, os, re, sys
from collections import defaultdict
from datetime import datetime

sys.stdout.reconfigure(encoding="utf-8", errors="replace")

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.normpath(os.path.join(HERE, "..", ".."))
WS = os.path.normpath(os.path.join(REPO, "..", ".."))
DESIGN = os.path.join(WS, "01.Rebuild", "00.설계")
STATE = os.path.join(DESIGN, "QA_3-1", "play_qa_state.json")
QA_MD = os.path.join(DESIGN, "QA_3-1", "QA_목록.md")
OUT = os.path.join(DESIGN, "08-1부_플레이QA_진행.html")
GEN = os.path.join(HERE, "gen_dev_progress.py")
CITYZONES = os.path.join(REPO, "server", "src", "GhostX.Shared", "Data", "CityZones.cs")
FONT_DIR = os.path.join(REPO, "client", "GhostXClient", "Assets", "_Project", "Fonts", "Resources", "GhostXFonts")

# ---------------------------------------------------------------- gen_dev_progress 데이터 부분 재사용
MARK = "# ---------------------------------------------------------------- 기본·공통 (손으로 적음)"
_src = open(GEN, encoding="utf-8").read()
_cut = _src.find(MARK)
if _cut < 0:
    raise SystemExit(f"오류: gen_dev_progress.py 에서 구분 줄 「{MARK}」 을 못 찾음 — 생성기 구조가 바뀌었으면 gen_play_qa.py 의 MARK 를 맞출 것")
G = {"__file__": GEN, "__name__": "gen_dev_progress_data"}
exec(compile(_src[:_cut], GEN, "exec"), G)

ival = G["ival"]
load_data = G["load_data"]
_npc_name_g = G["npc_name"]
# 미션 NPC = 미션×10000 + 복제×1000 + 기본 (mission_npcs.csv 이름) — gen_dev_progress 의 npc_name 은 복제 번호를 못 읽음
_MNPC = {ival(r["id"]): (r["name"], ival(r["mission"])) for r in load_data("mission_npcs.csv")}
def npc_name(i):
    if i in G["npcs"]:
        return G["npcs"][i]["ko_name"]
    if i in _MNPC:
        return f"{_MNPC[i][0]}(미션 {_MNPC[i][1]})"
    return _npc_name_g(i)
missions_m = G["missions"]            # master mission.csv (id → row)
region_maps = G["region_maps"]
mission_quests_m = G["mission_quests"]
general_quests = G["general_quests"]
region_level = G["region_level"]
done_maps = G["done_maps"]
mapsrc = G["mapsrc"]
is_cn = G["is_cn"]
MANUAL_MAP = G["MANUAL"]
E = html.escape

# ---------------------------------------------------------------- 리메이크 data
Q = {ival(r["id"]): r for r in load_data("quests.csv")}
QOBJ = defaultdict(list)
for r in load_data("quest_objectives.csv"):
    QOBJ[ival(r["quest"])].append(r)
MIS = {ival(r["id"]): r for r in load_data("missions.csv")}
MMAPS = defaultdict(list)
MMAP_NAME = {}
for r in load_data("mission_maps.csv"):
    MMAPS[ival(r["mission_id"])].append(r)
    MMAP_NAME[ival(r["map_id"])] = r["name"]
MAPS = {ival(r["id"]): r for r in load_data("maps.csv")}
MONS = {ival(r["id"]): r for r in load_data("monsters.csv")}
SPAWN_BY_MAP = defaultdict(list)
for r in load_data("spawns.csv"):
    SPAWN_BY_MAP[ival(r["map_id"])].append(ival(r["monster_id"]))
NPCS = load_data("npcs.csv")
ROUTES = load_data("map_routes.csv")
FX = load_data("quest_fx_scenes.csv")
ITEMS = {ival(r["id"]): r["name"] for r in load_data("items.csv")}
SCENE_LINE = {k: v["first_line_ko"] for k, v in G["scenes"].items()}

def mname(i):
    if i in MAPS:
        return MAPS[i]["name"]
    if i in MMAP_NAME:
        return MMAP_NAME[i]
    if i in mapsrc:
        return mapsrc[i]["ko_name"]
    return f"맵 {i}"

def strip_tags(s):
    return re.sub(r"\s+", " ", re.sub(r"\[/?[a-z]+\]", "", s or "")).strip()

# 시티맵 지역 단추 (Shared CityZones.cs — 원작 zone_seoul · zone_tibet)
_cz = open(CITYZONES, encoding="utf-8").read()
CITY_FIELDS = {}   # 맵 → (지역, 단추 이름)
for zone, block in (("서울", "SeoulFields"), ("티벳", "TibetFields")):
    m = re.search(block + r"\s*=\s*new\[\]\s*\{(.*?)\};", _cz, re.S)
    if not m:
        raise SystemExit(f"오류: CityZones.cs 에서 {block} 표를 못 찾음")
    for f in re.finditer(r'new Field\(\d+, "([^"]+)", FieldKind\.Map, (\d+)\)', m.group(1)):
        CITY_FIELDS[int(f.group(2))] = (zone, f.group(1))
_fare = re.search(r"FlightFare\s*=\s*(\d+)", _cz)
FARE = int(_fare.group(1)) if _fare else None

# ---------------------------------------------------------------- 상태 원본
if not os.path.exists(STATE):
    raise SystemExit(f"오류: 상태 원본이 없음 — {STATE}")
STATE_J = json.load(open(STATE, encoding="utf-8"))
ST_UNITS = STATE_J.get("units", {})
ST_LABEL = {"doing": "진행 중", "todo": "대기", "done": "완료 · 사용자 확인"}
for k, v in ST_UNITS.items():
    if v.get("status", "todo") not in ST_LABEL:
        raise SystemExit(f"오류: play_qa_state.json 단위 {k} 의 status 「{v.get('status')}」 — doing / todo / done 중 하나")

# ---------------------------------------------------------------- QA 목록 (읽기만)
QA = {}
for line in open(QA_MD, encoding="utf-8"):
    if not line.startswith("|"):
        continue
    parts = line.rstrip("\n").split("|")
    if len(parts) < 7 or not parts[1].strip().isdigit():
        continue
    no = int(parts[1].strip())
    area = parts[3].strip()
    status_raw = parts[-2].strip()
    content = "|".join(parts[4:-2]).strip()
    s = status_raw.replace("*", "").strip()
    st = "완료" if s.startswith("완료") else "처리 중" if s.startswith("처리") else "접수" if s.startswith("접수") else (s.split()[0] if s else "?")
    c = re.sub(r"\s+", " ", re.sub(r"\*\*|`", "", content))
    first = re.split(r"(?<=[.。])\s", c)[0]
    if len(first) > 95:
        first = first[:95].rstrip() + "…"
    QA[no] = {"no": no, "area": area, "st": st, "unverified": ("미검증" in s), "sum": first,
              "full": c, "status_full": re.sub(r"\*\*|`", "", status_raw)}

# 영역 열로 못 정하는 것은 손으로 (단위 id → QA 번호)
QA_MANUAL = {
    "tutorial": [3, 6, 7, 8, 9, 10, 11, 13, 14, 15, 16, 20, 28, 29, 30, 33],
    "m1": [33, 34],                 # 33 = 튜토리얼 끝 → 미션 1 시작 방 · 퀘스트 1, 34 = 기지 ↔ 쇼핑타운 이동 페이드
    "r-쇼핑타운": [34],
    "r-한강": [18],                  # 한강 필드 몬스터 캡슐
}
QA_COMMON_ALSO = {18, 34}          # 단위에 붙어도 공통 칸에도 보임 (어디서나 나는 것)
QA_SKIP_AREA = re.compile(r"런처|전시")   # 1부 콘텐츠 플레이와 무관 (런처 · 전시 페이지)

# ---------------------------------------------------------------- 튜토리얼 (문서 11 §0 · §1-3)
TUTORIAL_STEPS = [
    ("새 캐릭터 → 맵 11 돌연변이 1관 시작, 장면 es1(폭발 사고) — 그림이 화면을 꽉 채움(빈 회색 · 다른 개체 비침 없음) · 장면 중 HUD 숨김 · Esc 건너뛰기", [9, 10]),
    ("안내 「오른쪽으로~ (이동:방향키, 점프:S)」 → 오른쪽으로 걸어감 (안내 창 = 남색 판 · 청록 선 · 키 빨강 깜빡임)", [15]),
    ("턱: 「S를 눌러 점프하세요.」 — 캐릭터 키만 한 턱은 걸어서 통과 안 됨, S 점프로만 올라섬 · 건물 안으로 못 들어감", [7, 8]),
    ("사다리: 「사다리로 올라오세요.」 → 위층 건물 왼쪽 면 사다리 앞으로 걸어가면 잡힘(사다리 쪽을 봄) → ↑ 로 오름", [3]),
    ("꼭대기: 「오른쪽(→)으로 사다리에서 내리세요.」 → 올라서는 동작 → 위층(보라 바닥)에 섬 · 다시 매달리지 않음", [6, 11]),
    ("위층 오른쪽으로 → 전기문 열림(소리) → 출구 2014 에서 D → 맵 14 통제구역", []),
    ("맵 14 장면 es2(말하는 요괴병기 셋) — 요괴병기가 한 벌만(두 겹 겹침 없음)", [13]),
    ("「요괴병기 가까이 가서 고르세요.」 → 셋(비류 · 모비딕 · 용아) 중 하나 앞에서 D 「데려간다」 → 첫 요괴병기", [14, 16]),
    ("「여기서 나가요.」 → 아래쪽 출구 1127 에서 D → 맵 11 (전기문 닫힘)", []),
    ("맵 11 오른쪽 끝(「오른쪽으로...」) → 출구 2012 에서 D → 맵 12 돌연변이 2관", []),
    ("맵 12 장면 es3(요괴병기와 계약) → 「TAB키를 누르세요.」 → Tab 합체", []),
    ("장면 es4(요괴 등장) — 캐릭터 · 몬스터 배우가 보임(요괴병기만 보이면 QA 28), 배우가 전부 주인공 모델이면 QA 29", [28, 29]),
    ("「A키를 눌러 공격하세요.」 → 블러디 탕 20마리 처치 — 이름표 「Lv 1. 블러디 탕」 · 몇 대에 처치(HP 10) → 「다 처리된거 같아요.」", [20]),
    ("「이제 옥상으로 나가요.」 → 오른쪽 끝 출구 2013 에서 D → 맵 13 옥상", []),
    ("맵 13 옥상 — 사이렌 · 헬기 소리(반복), 「빨리 오른쪽으로 달려요.」 → 끝까지 달림", []),
    ("장면 es5(퀴샤크 · 루나 · 트위너) — 배경 맵 · 배우가 그려짐(회색 바탕만이면 QA 30) → 끝 「일단 우리와 함께 가요.」", [29, 30]),
    ("튜토리얼 끝 → 미션 1 시작 방 10122 루나의 방으로 바로 입장 · 루나에게 퀘스트 1 (마을로 가거나 받을 퀘스트가 없으면 QA 33 재발)", [33]),
]
TUTORIAL_SCENES = [1, 2, 3, 4, 5]

# ---------------------------------------------------------------- 단위 목록 (gen_dev_progress build_section("p1") 와 같은 순서)
def p1_order():
    units = []
    regs = sorted({r for (s, r) in region_maps if s == "p1"} | {r for (s, r) in general_quests if s == "p1"})
    for r in regs:
        if r == "기타 맵 (용도 확인)":
            continue
        lv = 0 if r == "쇼핑타운" else (50 if r.startswith("사막도시") else region_level[("p1", r)])
        units.append((lv, 0, r, ("region", r)))
    for k, ms in missions_m.items():
        if not is_cn(ms["source"]):
            units.append((ival(ms["level"]), 1, k, ("mission", k)))
    units.sort(key=lambda u: (u[0], u[1], str(u[2])))
    out = []
    for lv, _, _, ref in units:
        out.append((lv, ref))
        if ref == ("region", "요계섬"):
            break                     # 1부 = 요계섬까지 (뒤는 기타 맵 · 부록 영역)
    return out

# ---------------------------------------------------------------- 항목 만들기
def quest_giver(q):
    a = ival(q["accept_npc"])
    who = npc_name(a) if a else "자동"
    if ival(q["accept_phone"]):
        who += " (전화)"
    return f"{who} @ {mname(ival(q['activate_map']))}"

def quest_finisher(q):
    if ival(q["finish_auto"]):
        return "달성 즉시 완료"
    f = ival(q["finish_npc"])
    who = npc_name(f) if f else "—"
    return who + (" (휴대폰 보고)" if ival(q["finish_phone"]) else "")

def quest_obj(qid):
    lines = []
    for o in QOBJ.get(qid, []):
        t = strip_tags(o["order_text"])
        if t and t not in lines:
            lines.append(t)
    if lines:
        return " / ".join(lines)
    return "목표 줄 없음(대화 · 전달)"

def quest_item(uid, q, main=True):
    qid = ival(q["id"])
    tag = '<span class="ms">메인스토리</span>' if q.get("story") == "1" else ""
    label = f"Q{qid} {q['title']}"
    sub = f"Lv{q['req_level']} · 받기: {quest_giver(q)} · 목표: {quest_obj(qid)} · 완료: {quest_finisher(q)}"
    return {"k": f"{uid}:q{qid}", "label": label, "html": f"{tag}<b>Q{qid} {E(q['title'])}</b>", "sub": sub}

def chain_order(qids, start):
    """start 부터 link_quest 를 따라간 순서 + 나머지 번호순."""
    seen, out = set(), []
    cur = start
    while cur and cur in qids and cur not in seen:
        seen.add(cur); out.append(cur)
        cur = ival(Q[cur]["link_quest"]) if cur in Q else 0
    out += sorted(set(qids) - seen)
    return out

def scene_items(uid, mission_id, qids):
    whenl = {"accept": "수락 뒤", "finish": "완료 뒤", "trigger": "조사 성공"}
    out = []
    for r in FX:
        w, key, sc = r["when"], ival(r["key"]), ival(r["scene"])
        if w == "mission" and key == mission_id:
            who = "미션 클리어 뒤(보상 상자 창 닫을 때)"
        elif w != "mission" and key in qids:
            who = f"Q{key} {whenl.get(w, w)}"
        else:
            continue
        line = SCENE_LINE.get(sc, "")
        out.append({"k": f"{uid}:sc{sc}-{w}{key}", "label": f"장면 es{sc} ({who})",
                    "html": f"<b>장면 es{sc}</b> · {E(who)}", "sub": (f"첫 대사: {line} · " if line else "") + "Esc 건너뛰기 · 장면 중 HUD 숨김 · 배우 · 배경 보임"})
    return out

def boss_items(uid, map_ids):
    seen, out = {}, []
    for mp in map_ids:
        for mid in SPAWN_BY_MAP.get(mp, []):
            m = MONS.get(mid)
            if m and m["boss"] == "1" and mid not in seen:
                seen[mid] = mp
    for mid, mp in seen.items():
        m = MONS[mid]
        out.append({"k": f"{uid}:boss{mid}", "label": f"보스 {m['name']} Lv{m['level']} @ {mname(mp)}",
                    "html": f"<b>보스 {E(m['name'])}</b> Lv{m['level']} · {E(mname(mp))} ({mp})",
                    "sub": "보스 정보 HUD · 패턴 · 처치 · 드롭"})
    return out

def mission_unit(k, lv):
    ms = MIS[k]
    uid = f"m{k}"
    kind = "미션" if k < 1000 else "던전"
    groups = []
    # 입장
    ent = []
    if k == 1:
        ent.append({"k": f"{uid}:enter", "label": "입장: 튜토리얼 끝 → 10122 루나의 방",
                    "html": "<b>입장</b> · 튜토리얼 끝(es5 뒤) → 바로 <b>10122 루나의 방</b>", "sub": "문서 11 T9. 튜토리얼을 끝낸 캐릭터는 시티맵 출구 D → 지역 선택 → 미션 정보 창 → [시작]"})
    else:
        lq = ival(ms["limit_quest"])
        cond = ""
        if lq and lq in Q:
            cond = f"입장 조건: Q{lq} 「{Q[lq]['title']}」 완료 (받기: {quest_giver(Q[lq])}) · "
        need = [ITEMS.get(ival(x), f"아이템 {x}") for x in re.split(r"[; ]+", ms["need_items"]) if ival(x)]
        ent.append({"k": f"{uid}:enter", "label": f"입장: 시티맵 D → 「{ms['title']}」 [시작]",
                    "html": f"<b>입장</b> · 시티맵 출구 D → 지역 선택 → 미션 정보 창 「{E(ms['title'])}」 → [시작]",
                    "sub": cond + (f"필요 아이템: {', '.join(need)} · " if need else "") + f"시작 맵 {ival(ms['start_map'])} {mname(ival(ms['start_map']))}"})
        if lq and lq in Q:
            ent.insert(0, quest_item(uid, Q[lq]))
            ent[0]["html"] = "<span class='tg'>입장 퀘스트</span>" + ent[0]["html"]
    groups.append(("입장", ent))
    # 퀘스트 줄기
    qids = [ival(q["id"]) for q in mission_quests_m.get(k, []) if ival(q["id"]) in Q and Q[ival(q["id"])]["phase"] == "1"]
    order = chain_order(qids, ival(ms["start_quest"]))
    main = [quest_item(uid, Q[i]) for i in order if Q[i]["story"] == "1"]
    side = [quest_item(uid, Q[i]) for i in order if Q[i]["story"] != "1"]
    groups.append((f"퀘스트 줄기 · 메인스토리 {len(main)}개 (시작 Q{ms['start_quest']} → 클리어 Q{ms['ok_quest']})", main))
    # 보스 · 클리어
    map_ids = [ival(r["map_id"]) for r in MMAPS.get(k, [])]
    bc = boss_items(uid, map_ids)
    okq = ival(ms["ok_quest"])
    clear = {"k": f"{uid}:clear", "label": f"클리어 조건 Q{okq}", "html": f"<b>클리어</b> · Q{okq} 「{E(Q[okq]['title']) if okq in Q else ''}」",
             "sub": quest_obj(okq) if okq in Q else ""}
    if not bc:
        clear["sub"] = "보스 몬스터 없음(원작 boss 0) — " + clear["sub"]
    groups.append(("보스 · 클리어", bc + [clear]))
    # 이벤트 장면
    sc = scene_items(uid, k, set(qids) | ({ival(ms['limit_quest'])} if ival(ms['limit_quest']) else set()))
    if sc:
        groups.append(("이벤트 장면", sc))
    # 결과 창 · 귀환
    perf = []
    if ival(ms["perfect_score"]):
        perf.append(f"점수 {ival(ms['perfect_score']):,} 이상")
    if ival(ms["perfect_time"]):
        perf.append(f"{ival(ms['perfect_time'])}초 안")
    if ival(ms["perfect_nodeath"]):
        perf.append("노데스")
    rew = []
    for tok in [t for t in ms["rewards"].split(";") if t.strip()]:
        iid = ival(tok.split()[0])
        rew.append(ITEMS.get(iid, f"아이템 {iid}"))
    sub = "완료 · 실패(전원 사망 · ESC [미션포기]) · 퍼펙트(" + (" · ".join(perf) or "조건 없음") + ")"
    if rew:
        sub += " → 퍼펙트 보상 " + ", ".join(rew)
    if ms["reward_title"]:
        sub += f" · 칭호 「{ms['reward_title']}」"
    okm = ival(ms["ok_map"])
    groups.append(("결과 창 · 귀환", [{"k": f"{uid}:result", "label": f"결과 창 → 귀환 {mname(okm)}",
                                    "html": f"<b>결과 창</b> → 귀환 <b>{okm} {E(mname(okm))}</b>", "sub": sub + " · 결과 EXP · 점수 표시"}]))
    title = f"{kind} {k} {ms['title']}"
    return {"uid": uid, "title": title, "lv": f"Lv{ms['level']}", "groups": groups, "side": side,
            "info": f"맵 {len(map_ids)}개: " + " → ".join(f"{m} {mname(m)}" for m in map_ids[:12]) + (" …" if len(map_ids) > 12 else "")}

def region_unit(reg, lv):
    uid = f"r-{reg}"
    rows = sorted(region_maps.get(("p1", reg), []), key=lambda m: ival(m["id"]))
    excl = {k[1] for k, v in MANUAL_MAP.items() if k[0] == "map" and v[1].startswith("제외")}
    ids = [ival(m["id"]) for m in rows if ival(m["id"]) in done_maps and ival(m["id"]) not in excl]
    idset = set(ids)
    groups = []
    # 이동
    ent, how = [], []
    for mp in ids:
        if mp in CITY_FIELDS:
            z, n = CITY_FIELDS[mp]
            how.append(f"시티맵 출구 D → {z} 지역 선택 → 「{n}」 ({mp})")
    if 700 in idset:
        how.append("시티맵 「비행장」 → 월드맵 「요괴왕의 섬」" + (f"(항공 요금 {FARE:,}원)" if FARE else "") + " → 700 요계섬입구")
    for r in ROUTES:
        a, b = ival(r["map"]), ival(r["tomap"])
        if b in idset and a not in idset and a in done_maps and a < 10000:
            t = f"{a} {mname(a)} 출구 → {b} {mname(b)}"
            if t not in how:
                how.append(t)
    if not how:
        how.append("들어가는 길 자료 없음 — 시티맵 · 출구 확인")
    ent.append({"k": f"{uid}:enter", "label": f"이동: {how[0]}", "html": f"<b>이동</b> · {E(how[0])}",
                "sub": " / ".join(how[1:6]) + (" …" if len(how) > 6 else "") if len(how) > 1 else "맵 이동 페이드(마을↔마을 · 마을↔필드)"})
    ent.append({"k": f"{uid}:maps", "label": "맵 둘러보기 (바닥 · 출구 · 깜빡임 · 발 잠김)",
                "html": f"<b>맵 {len(ids)}개 둘러보기</b>", "sub": " · ".join(f"{m} {mname(m)}" for m in ids) + " — 바닥 · 출구 D · 겹친 면 깜빡임 · 높은 곳 오르기"})
    groups.append(("이동 · 맵", ent))
    # NPC
    npc_it = []
    for n in NPCS:
        if ival(n["map"]) in idset and n["origin"] == "KR":
            fn = n["comment"] if re.search(r"[가-힣]", n.get("comment", "")) else ""
            npc_it.append({"k": f"{uid}:npc{n['id']}", "label": f"NPC {n['name']}" + (f" — {fn}" if fn else ""),
                           "html": f"<b>NPC {E(n['name'])}</b>" + (f" · {E(fn)}" if fn else ""), "sub": f"@ {mname(ival(n['map']))} · D 대화(얼굴 카메라)" + (" · 기능 창" if fn else "")})
    if npc_it:
        groups.append((f"NPC {len(npc_it)}명", npc_it))
    # 퀘스트
    gq = [Q[ival(q["id"])] for q in general_quests.get(("p1", reg), []) if ival(q["id"]) in Q and Q[ival(q["id"])]["phase"] == "1"]
    gq.sort(key=lambda q: (ival(q["req_level"]), ival(q["id"])))
    main = [quest_item(uid, q) for q in gq if q["story"] == "1"]
    side = [quest_item(uid, q) for q in gq if q["story"] != "1"]
    if main:
        groups.append((f"필드 메인스토리 퀘스트 {len(main)}개", main))
    sc = scene_items(uid, -1, {ival(q["id"]) for q in gq})
    if sc:
        groups.append(("이벤트 장면", sc))
    mobs = {}
    for mp in ids:
        for mid in SPAWN_BY_MAP.get(mp, []):
            if mid in MONS:
                mobs[mid] = MONS[mid]
    info = ""
    if mobs:
        ms_ = sorted(mobs.values(), key=lambda m: (ival(m["level"]), m["name"]))
        info = "필드 몬스터: " + ", ".join(f"{m['name']} Lv{m['level']}" + (" (보스)" if m["boss"] == "1" else "") for m in ms_[:14]) + (f" 외 {len(ms_) - 14}" if len(ms_) > 14 else "")
    title = reg if reg != "쇼핑타운" else "쇼핑타운 권역 (시작 거점 · 화이트오로라 기지)"
    return {"uid": uid, "title": title, "lv": f"퀘스트 Lv{lv}~", "groups": groups, "side": side, "info": info}

def tutorial_unit():
    uid = "tutorial"
    steps = [{"k": f"{uid}:s{i + 1}", "label": f"{i + 1}. {t}", "html": f"<b>{i + 1}.</b> {E(t)}", "sub": "", "qa": qa}
             for i, (t, qa) in enumerate(TUTORIAL_STEPS)]
    info = "장면: " + " · ".join(f"es{s} 「{SCENE_LINE.get(s, '')}」" for s in TUTORIAL_SCENES)
    return {"uid": uid, "title": "튜토리얼 · 시작 스토리 (X파크 맵 11 → 14 → 11 → 12 → 13 → 미션 1)", "lv": "Lv1",
            "groups": [("단계별 확인 (문서 11)", steps)], "side": [], "info": info}

UNITS = [tutorial_unit()]
for lv, (kind, key) in p1_order():
    UNITS.append(region_unit(key, lv) if kind == "region" else mission_unit(key, lv))

_uids = [u["uid"] for u in UNITS]
if len(set(_uids)) != len(_uids):
    raise SystemExit("오류: 단위 id 가 겹침")
_unknown = set(ST_UNITS) - set(_uids)
if _unknown:
    raise SystemExit(f"오류: play_qa_state.json 에 없는 단위 id: {sorted(_unknown)} — HTML 단위 제목 옆 id 와 맞출 것")

# QA 연결
QA_OF = defaultdict(list)
_region_names = {u["uid"][2:]: u["uid"] for u in UNITS if u["uid"].startswith("r-")}
assigned = set()
for no, qa in QA.items():
    hits = set()
    if "튜토리얼" in qa["area"]:
        hits.add("tutorial")
    for m in re.finditer(r"미션 (\d+)", qa["area"]):
        if f"m{m.group(1)}" in _uids:
            hits.add(f"m{m.group(1)}")
    for rn, uid in _region_names.items():
        if rn in qa["area"]:
            hits.add(uid)
    for uid, nos in QA_MANUAL.items():
        if no in nos:
            hits.add(uid)
    for uid in hits:
        QA_OF[uid].append(no)
    if hits:
        assigned.add(no)
for uid in QA_OF:
    QA_OF[uid].sort()
COMMON_QA = sorted(no for no, qa in QA.items() if (no not in assigned or no in QA_COMMON_ALSO) and not QA_SKIP_AREA.search(qa["area"]))
SKIPPED_QA = sorted(no for no, qa in QA.items() if QA_SKIP_AREA.search(qa["area"]))

# ---------------------------------------------------------------- HTML
def qa_badge(qa):
    cls = {"완료": "q-done", "접수": "q-open", "처리 중": "q-wip"}.get(qa["st"], "q-wip")
    t = qa["st"] + (" · Play 미검증" if qa["st"] == "완료" and qa["unverified"] else "")
    return f'<span class="qb {cls}">{E(t)}</span>'

def qa_list(nos):
    if not nos:
        return '<p class="none">연결된 QA 없음</p>'
    lis = []
    for no in nos:
        qa = QA[no]
        lis.append(f'<li class="{"open" if qa["st"] != "완료" else ""}"><details><summary>{qa_badge(qa)}<b>QA {no}</b> <span class="qa-area">{E(qa["area"])}</span> {E(qa["sum"])}</summary>'
                   f'<div class="qa-full"><p>{E(qa["full"])}</p><p class="qa-st"><b>상태</b> {E(qa["status_full"])}</p></div></details></li>')
    return '<ul class="qal">' + "".join(lis) + "</ul>"

def item_html(it):
    qa = ""
    if it.get("qa"):
        qa = " " + " ".join(f'<span class="qref {"open" if QA.get(n, {}).get("st") != "완료" else ""}" title="{E(QA[n]["sum"]) if n in QA else ""}">QA {n}</span>' for n in it["qa"] if n in QA)
    sub = f'<span class="sub">{E(it["sub"])}</span>' if it.get("sub") else ""
    return (f'<li><label class="ck"><input type="checkbox" data-k="{E(it["k"])}" data-l="{E(it["label"])}">'
            f'<span class="tx"><span class="hd">{it["html"]}{qa}</span>{sub}</span></label></li>')

parts = []
cnt = {"doing": 0, "todo": 0, "done": 0}
for idx, u in enumerate(UNITS):
    st = ST_UNITS.get(u["uid"], {}).get("status", "todo")
    memo = ST_UNITS.get(u["uid"], {}).get("memo", "")
    cnt[st] += 1
    nos = QA_OF.get(u["uid"], [])
    n_open = sum(1 for n in nos if QA[n]["st"] != "완료")
    total = sum(len(g[1]) for g in u["groups"])
    body = []
    if memo:
        body.append(f'<p class="memo-main"><b>메인 메모</b> {E(memo)}</p>')
    if u["info"]:
        body.append(f'<p class="info">{E(u["info"])}</p>')
    for gt, items in u["groups"]:
        if not items:
            continue
        body.append(f'<h4>{E(gt)}</h4><ul class="cl">' + "".join(item_html(it) for it in items) + "</ul>")
    if u["side"]:
        body.append(f'<details class="opt"><summary>일반 퀘스트 (선택) {len(u["side"])}개 <span class="opt-n" data-optn="{E(u["uid"])}"></span></summary><ul class="cl">'
                    + "".join(item_html(it) for it in u["side"]) + "</ul></details>")
    body.append(f'<h4>연결된 QA {len(nos)}건' + (f' · <span class="warn">안 고친 것 {n_open}</span>' if n_open else "") + "</h4>" + qa_list(nos))
    body.append(f'<textarea class="memo" data-memo="{E(u["uid"])}" rows="2" placeholder="내 메모 — 막힌 곳 · 버그 (브라우저에 저장, 내보내기에 같이 들어감)"></textarea>')
    parts.append(
        f'<details class="unit st-{st}" id="u-{E(u["uid"])}" data-uid="{E(u["uid"])}" data-st="{st}" data-title="{E(u["title"])}" data-total="{total}"{" open" if st == "doing" else ""}>'
        f'<summary><span class="no">{idx:02d}</span><span class="ut">{E(u["title"])}<span class="uid">{E(u["uid"])}</span></span>'
        f'<span class="lv">{E(u["lv"])}</span>'
        + (f'<span class="qchip" title="연결된 QA 중 안 고친 것">QA {n_open}</span>' if n_open else "")
        + f'<span class="pg"><i style="width:0"></i></span><span class="pc" data-pc="{E(u["uid"])}">0/{total}</span>'
        f'<span class="b s-{st}">{ST_LABEL[st]}</span><span class="ar">▶</span></summary>'
        f'<div class="ub">{"".join(body)}</div></details>')

doing_titles = [u["title"].split(" (")[0] for u in UNITS if ST_UNITS.get(u["uid"], {}).get("status") == "doing"]
NOW = STATE_J.get("now") or ("진행 중: " + " → ".join(doing_titles) if doing_titles else "진행 중인 단위 없음")

def font_face(fam, fn):
    p = os.path.join(FONT_DIR, fn)
    if not os.path.exists(p):
        print(f"알림: 글꼴 {fn} 없음 — 시스템 글꼴로 표시")
        return ""
    rel = os.path.relpath(p, os.path.dirname(OUT)).replace(os.sep, "/")
    return f'@font-face{{font-family:"{fam}";src:url("{rel}");font-display:swap}}\n'
FONTS = font_face("GxDoHyeon", "DoHyeon-Regular.ttf") + font_face("GxPretendard", "Pretendard-Regular.otf") + font_face("GxPretendardB", "Pretendard-Bold.otf")

CSS = FONTS + """
:root{color-scheme:light;
  --bg:#f5f7fa; --card:#fff; --ink:#0b1018; --ink2:#384250; --sub:#59636f; --line:#d3dae3; --line2:#e8ecf1; --head:#eef2f6;
  --accent:#00708c; --accent-bg:#e3f1f5; --lime:#467000; --lime-bg:#eef6e0; --mag:#b01284; --mag-bg:#fbe7f5;
  --orange:#b34700; --orange-bg:#fdeee3; --done:#1f7a46; --done-bg:#e3f4ea; --todo:#59636f; --todo-bg:#eceef1; --hover:#f1f4f7}
*{box-sizing:border-box}
html{-webkit-text-size-adjust:100%}
body{margin:0;background:var(--bg);color:var(--ink);font-family:"GxPretendard","Malgun Gothic","Apple SD Gothic Neo",sans-serif;font-size:14px;line-height:1.55}
b,strong{font-family:"GxPretendardB","GxPretendard","Malgun Gothic",sans-serif;font-weight:700}
h1,h2,h3,h4,.ut,.no,.b,.v,.k,.now,.tools button,.qchip,.lv{font-family:"GxDoHyeon","GxPretendard","Malgun Gothic",sans-serif;font-weight:400}
main{max-width:1040px;margin:0 auto;padding:26px 16px 70px}
h1{font-size:28px;margin:0 0 4px;letter-spacing:-.2px}
h1 .tag{font-size:15px;color:var(--accent);vertical-align:middle;margin-left:8px;border:1px solid var(--accent);padding:1px 8px;border-radius:99px}
.lead{margin:0 0 16px;color:var(--ink2)}
.muted{color:var(--sub);font-size:12.5px}
code{font-size:12px;background:var(--head);padding:1px 5px;border-radius:4px;word-break:break-all}
.now{background:var(--card);border:2px solid var(--accent);border-radius:12px;padding:12px 16px;margin:0 0 12px;font-size:17px;color:var(--ink)}
.now .k{color:var(--accent);margin-right:8px}
.sum{display:grid;grid-template-columns:repeat(5,minmax(0,1fr));gap:10px;margin-bottom:12px}
.sum .c{background:var(--card);border:1px solid var(--line);border-radius:10px;padding:12px 14px;min-width:0}
.sum .k{font-size:14px;color:var(--sub)}
.sum .v{font-size:26px;margin-top:2px;line-height:1.2}
.sum .c.doing .v{color:var(--orange)} .sum .c.done .v{color:var(--done)} .sum .c.chk .v{color:var(--accent)}
.tools{display:flex;gap:8px;align-items:center;flex-wrap:wrap;margin:0 0 14px}
.tools button{font-size:15px;padding:6px 12px;border-radius:8px;border:1px solid var(--line);background:var(--card);color:var(--ink);cursor:pointer}
.tools button:hover{background:var(--hover)}
.tools button.pri{background:var(--accent);border-color:var(--accent);color:#fff}
.tools button.pri:hover{background:#005a71}
.tools label{font-size:13px;color:var(--ink2);display:flex;align-items:center;gap:5px;cursor:pointer}
.panel{background:var(--card);border:1px solid var(--line);border-radius:10px;margin:0 0 14px;overflow:hidden}
.panel>summary{list-style:none;cursor:pointer;padding:11px 14px;font-family:"GxDoHyeon",sans-serif;font-size:16px;display:flex;gap:8px;align-items:center;flex-wrap:wrap}
.panel>summary::-webkit-details-marker{display:none}
.panel>div{padding:2px 14px 12px;border-top:1px solid var(--line2)}
details.unit{background:var(--card);border:1px solid var(--line);border-radius:10px;margin:0 0 8px;overflow:hidden}
details.unit.st-doing{border:2px solid var(--orange);box-shadow:0 2px 10px rgba(179,71,0,.08)}
details.unit.st-done{border-color:#a8d8bb}
details.unit>summary{list-style:none;cursor:pointer;display:flex;gap:10px;align-items:center;padding:11px 14px;flex-wrap:wrap}
details.unit>summary::-webkit-details-marker{display:none}
details.unit>summary:hover{background:var(--hover)}
details.unit[open]>summary{border-bottom:1px solid var(--line2);background:var(--head)}
.no{color:var(--accent);font-size:15px;min-width:22px}
.ut{flex:1;font-size:17px;min-width:200px}
.uid{font-family:"GxPretendard",sans-serif;font-size:11px;color:var(--sub);margin-left:8px;background:var(--head);border-radius:4px;padding:0 5px;white-space:nowrap}
details.unit[open] .uid{background:#fff}
.lv{font-size:13px;color:var(--sub);white-space:nowrap}
.qchip{font-size:12px;color:var(--orange);background:var(--orange-bg);border-radius:99px;padding:1px 8px;white-space:nowrap}
.pg{width:80px;height:6px;background:var(--line2);border-radius:3px;overflow:hidden;flex:none}
.pg i{display:block;height:100%;background:var(--accent);transition:width .2s}
.pc{font-size:12px;color:var(--sub);min-width:44px;text-align:right;white-space:nowrap}
.b{display:inline-block;padding:2px 10px;border-radius:99px;font-size:13px;white-space:nowrap;flex:none;text-align:center}
.s-doing{color:var(--orange);background:var(--orange-bg)}
.s-todo{color:var(--todo);background:var(--todo-bg)}
.s-done{color:var(--done);background:var(--done-bg)}
.ar{width:10px;color:var(--sub);transition:transform .15s;flex:none;font-size:11px}
details[open]>summary>.ar{transform:rotate(90deg)}
.ub{padding:6px 16px 14px}
.ub h4{font-size:15px;margin:14px 0 4px;color:var(--accent);border-left:4px solid var(--accent);padding-left:8px}
.ub h4 .warn{color:var(--orange)}
.memo-main{background:var(--orange-bg);border-radius:8px;padding:8px 12px;margin:8px 0 0;color:var(--ink)}
.info{color:var(--ink2);font-size:13px;margin:8px 0 0;background:var(--head);border-radius:8px;padding:7px 12px}
ul.cl{list-style:none;margin:0;padding:0}
ul.cl>li{border-bottom:1px dashed var(--line2)}
ul.cl>li:last-child{border-bottom:none}
label.ck{display:flex;gap:10px;align-items:flex-start;padding:7px 4px;cursor:pointer;border-radius:6px}
label.ck:hover{background:var(--hover)}
label.ck input{width:18px;height:18px;margin:2px 0 0;flex:none;accent-color:var(--accent);cursor:pointer}
.tx{display:flex;flex-direction:column;min-width:0;overflow-wrap:anywhere}
.hd{color:var(--ink)}
.sub{color:var(--sub);font-size:12.5px;margin-top:1px}
label.ck input:checked+.tx .hd{color:var(--sub);text-decoration:line-through;text-decoration-color:rgba(89,99,111,.5)}
.ms{display:inline-block;font-family:"GxDoHyeon",sans-serif;font-size:11.5px;color:var(--mag);background:var(--mag-bg);border-radius:4px;padding:0 6px;margin-right:6px;vertical-align:1px}
.tg{display:inline-block;font-family:"GxDoHyeon",sans-serif;font-size:11.5px;color:var(--lime);background:var(--lime-bg);border-radius:4px;padding:0 6px;margin-right:6px;vertical-align:1px}
.qref{display:inline-block;font-size:11px;color:var(--done);background:var(--done-bg);border-radius:4px;padding:0 5px;margin-left:4px;vertical-align:1px;white-space:nowrap}
.qref.open{color:var(--orange);background:var(--orange-bg)}
details.opt{margin:12px 0 0;border:1px solid var(--line2);border-radius:8px}
details.opt>summary{cursor:pointer;padding:7px 12px;font-family:"GxDoHyeon",sans-serif;font-size:14px;color:var(--ink2)}
details.opt>ul{padding:0 10px 6px}
.opt-n{font-family:"GxPretendard",sans-serif;font-size:12px;color:var(--sub);margin-left:6px}
ul.qal{list-style:none;margin:0;padding:0}
ul.qal li{border-bottom:1px dashed var(--line2);padding:5px 2px}
ul.qal li:last-child{border-bottom:none}
ul.qal summary{cursor:pointer;list-style:none;font-size:13.5px;overflow-wrap:anywhere}
ul.qal summary::-webkit-details-marker{display:none}
.qa-area{color:var(--sub);font-size:12px}
.qa-full{font-size:12.5px;color:var(--ink2);background:var(--head);border-radius:6px;padding:6px 10px;margin:6px 0 2px;overflow-wrap:anywhere}
.qa-full p{margin:3px 0}
.qb{display:inline-block;font-family:"GxDoHyeon",sans-serif;font-size:12px;border-radius:99px;padding:0 8px;margin-right:6px;white-space:nowrap}
.q-done{color:var(--done);background:var(--done-bg)} .q-open{color:#c4122f;background:#fde8ec} .q-wip{color:var(--orange);background:var(--orange-bg)}
.none{color:var(--sub);font-size:13px;margin:4px 0}
textarea.memo{width:100%;margin-top:12px;font:inherit;font-size:13px;border:1px solid var(--line);border-radius:8px;padding:7px 10px;resize:vertical;background:#fcfdfe;color:var(--ink)}
textarea.memo:focus{outline:2px solid var(--accent-bg);border-color:var(--accent)}
body.only-doing details.unit:not(.st-doing){display:none}
.modal{position:fixed;inset:0;background:rgba(11,16,24,.45);display:none;align-items:center;justify-content:center;padding:16px;z-index:9}
.modal.on{display:flex}
.modal .box{background:#fff;border-radius:12px;max-width:760px;width:100%;padding:16px;box-shadow:0 10px 40px rgba(0,0,0,.25)}
.modal h3{margin:0 0 6px;font-size:19px}
.modal textarea{width:100%;height:46vh;font:12.5px/1.5 Consolas,"GxPretendard",monospace;border:1px solid var(--line);border-radius:8px;padding:8px}
.modal .row{display:flex;gap:8px;justify-content:flex-end;margin-top:8px;flex-wrap:wrap;align-items:center}
.modal .row span{flex:1;font-size:13px;color:var(--done)}
.modal button{font-family:"GxDoHyeon",sans-serif;font-size:15px;padding:6px 14px;border-radius:8px;border:1px solid var(--line);background:#fff;cursor:pointer}
.modal button.pri{background:var(--accent);color:#fff;border-color:var(--accent)}
.foot{margin-top:28px;font-size:12.5px;color:var(--sub)}
.foot li{margin:3px 0}
@media (max-width:720px){
  .sum{grid-template-columns:repeat(2,minmax(0,1fr))}
  .sum .c.chk{grid-column:span 2}
  main{padding:18px 12px 60px}
  h1{font-size:23px}
  .ut{min-width:0;flex-basis:calc(100% - 40px);font-size:16px}
  .pg{width:60px}
  .ub{padding:4px 10px 12px}
  details.unit>summary{gap:6px 8px;padding:10px 12px}
}
"""

JS = r"""
(function(){
  var KC='gx.playqa.check.v1', KM='gx.playqa.memo.v1';
  function load(k){ try{ var s=window.localStorage.getItem(k); return s?JSON.parse(s):{}; }catch(e){ return {}; } }
  function save(k,v){ try{ window.localStorage.setItem(k, JSON.stringify(v)); return true; }catch(e){ return false; } }
  var C=load(KC), M=load(KM);
  var boxes=document.querySelectorAll('input[type=checkbox][data-k]');
  for(var i=0;i<boxes.length;i++){ var b=boxes[i]; if(C[b.getAttribute('data-k')]) b.checked=true;
    b.addEventListener('change', function(){ var k=this.getAttribute('data-k'); if(this.checked) C[k]=1; else delete C[k];
      if(!save(KC,C)) note('브라우저 저장 실패 — 체크는 이 창을 닫으면 사라집니다. [내보내기]로 복사해 두세요.'); refresh(); }); }
  var memos=document.querySelectorAll('textarea[data-memo]');
  for(var j=0;j<memos.length;j++){ var t=memos[j]; var id=t.getAttribute('data-memo'); if(M[id]) t.value=M[id];
    t.addEventListener('input', function(){ var id=this.getAttribute('data-memo'); var v=this.value; if(v.trim()) M[id]=v; else delete M[id]; save(KM,M); }); }
  function note(msg){ var n=document.getElementById('note'); if(n){ n.textContent=msg; n.style.display='block'; } }
  function refresh(){
    var units=document.querySelectorAll('details.unit'), all=0, on=0;
    for(var i=0;i<units.length;i++){ var u=units[i], bx=u.querySelectorAll('.ub > ul.cl input[type=checkbox]'), c=0;
      for(var j=0;j<bx.length;j++) if(bx[j].checked) c++;
      all+=bx.length; on+=c;
      var pc=u.querySelector('.pc'); if(pc) pc.textContent=c+'/'+bx.length;
      var pg=u.querySelector('.pg i'); if(pg) pg.style.width=(bx.length?Math.round(c*100/bx.length):0)+'%';
      var ob=u.querySelectorAll('details.opt input[type=checkbox]'), oc=0; for(var k=0;k<ob.length;k++) if(ob[k].checked) oc++;
      var on_=u.querySelector('.opt-n'); if(on_) on_.textContent=oc?('체크 '+oc):'';
    }
    var el=document.getElementById('chk'); if(el) el.textContent=on+' / '+all;
  }
  refresh();
  window.gxToggle=function(open){ var u=document.querySelectorAll('details.unit'); for(var i=0;i<u.length;i++) u[i].open=open; };
  window.gxOnlyDoing=function(on){ document.body.classList.toggle('only-doing', on); };
  window.gxReset=function(){ if(!confirm('체크 · 내 메모를 모두 지울까요? (이 브라우저에 저장된 것만)')) return;
    C={}; M={}; save(KC,C); save(KM,M); for(var i=0;i<boxes.length;i++) boxes[i].checked=false; for(var j=0;j<memos.length;j++) memos[j].value=''; refresh(); };
  function exportText(){
    var d=new Date(), p=function(n){return (n<10?'0':'')+n;};
    var out=['GhostX 1부 플레이 QA 체크 — '+d.getFullYear()+'-'+p(d.getMonth()+1)+'-'+p(d.getDate())+' '+p(d.getHours())+':'+p(d.getMinutes()),
             '지금 할 것: '+document.getElementById('nowtxt').textContent, ''];
    var units=document.querySelectorAll('details.unit'), any=false;
    for(var i=0;i<units.length;i++){ var u=units[i], uid=u.getAttribute('data-uid'), st=u.getAttribute('data-st');
      var bx=u.querySelectorAll('input[type=checkbox][data-k]'), c=0; for(var j=0;j<bx.length;j++) if(bx[j].checked) c++;
      var memo=(M[uid]||'').trim();
      if(!c && !memo && st!=='doing') continue;
      any=true;
      var main=u.querySelectorAll('.ub > ul.cl input[type=checkbox]'), mc=0; for(var j2=0;j2<main.length;j2++) if(main[j2].checked) mc++;
      out.push('■ '+u.getAttribute('data-title')+' ['+uid+' · '+u.querySelector('summary .b').textContent+'] 필수 '+mc+'/'+main.length);
      for(var k=0;k<main.length;k++) out.push('  '+(main[k].checked?'[x] ':'[ ] ')+main[k].getAttribute('data-l'));
      var opt=u.querySelectorAll('details.opt input[type=checkbox]');
      for(var m=0;m<opt.length;m++) if(opt[m].checked) out.push('  [x] (일반) '+opt[m].getAttribute('data-l'));
      if(memo) out.push('  메모: '+memo.replace(/\n/g,' / '));
      out.push('');
    }
    if(!any) out.push('(체크한 것 · 메모 없음)');
    return out.join('\n');
  }
  window.gxExport=function(){
    var txt=exportText(), m=document.getElementById('modal'), ta=document.getElementById('extxt'), msg=document.getElementById('exmsg');
    ta.value=txt; m.classList.add('on'); ta.focus(); ta.select();
    function fallback(){ try{ ta.select(); var ok=document.execCommand('copy'); msg.textContent=ok?'클립보드에 복사했어요 — Claude 에게 붙여넣으세요.':'자동 복사가 안 됐어요 — Ctrl+C 로 복사하세요.'; }catch(e){ msg.textContent='자동 복사가 안 됐어요 — Ctrl+C 로 복사하세요.'; } }
    try{ if(navigator.clipboard && navigator.clipboard.writeText){ navigator.clipboard.writeText(txt).then(function(){ msg.textContent='클립보드에 복사했어요 — Claude 에게 붙여넣으세요.'; }, fallback); } else fallback(); }catch(e){ fallback(); }
  };
  window.gxClose=function(){ document.getElementById('modal').classList.remove('on'); };
  document.addEventListener('keydown', function(e){ if(e.key==='Escape') window.gxClose(); });
})();
"""

n_units = len(UNITS)
common_html = qa_list(COMMON_QA)
gen_time = datetime.now().strftime("%Y-%m-%d %H:%M")
page = f"""<!doctype html>
<html lang="ko"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<title>1부 플레이 QA</title>
<!-- 생성물: 03.Dev/ghostx/tools/docs/gen_play_qa.py — 손으로 고치지 말 것. 상태는 01.Rebuild/00.설계/QA_3-1/play_qa_state.json -->
<style>{CSS}</style></head>
<body><main>
<h1>GhostX 1부 플레이 QA 진행<span class="tag">1차 · 원작 한국판</span></h1>
<p class="lead">실제로 플레이하며 확인하는 순서표. 위에서 아래가 플레이 순서(레벨 · 메인스토리 순, 07 개발 진행표 1차 영역 순서와 같음). 단위를 누르면 화면에서 확인할 것 · 연결된 QA 가 나오고, 확인한 줄은 체크(이 브라우저에 저장). 다 보면 <b>[내보내기(복사)]</b> → Claude 에게 붙여넣기.</p>
<div class="now"><span class="k">지금 할 것</span><span id="nowtxt">{E(NOW)}</span></div>
<div class="sum">
<div class="c"><div class="k">전체 단위</div><div class="v">{n_units}</div></div>
<div class="c doing"><div class="k">진행 중</div><div class="v">{cnt['doing']}</div></div>
<div class="c done"><div class="k">완료 · 사용자 확인</div><div class="v">{cnt['done']}</div></div>
<div class="c"><div class="k">대기</div><div class="v">{cnt['todo']}</div></div>
<div class="c chk"><div class="k">필수 체크 (이 브라우저)</div><div class="v" id="chk">0 / 0</div></div>
</div>
<div class="tools"><button class="pri" onclick="gxExport()">내보내기(복사)</button><button onclick="gxToggle(true)">모두 펼치기</button><button onclick="gxToggle(false)">모두 접기</button>
<label><input type="checkbox" onchange="gxOnlyDoing(this.checked)"> 진행 중만 보기</label><button onclick="gxReset()">체크 초기화</button></div>
<p id="note" class="memo-main" style="display:none"></p>
<details class="panel"><summary>공통 QA — 어느 단위에서나 확인 ({len(COMMON_QA)}건 · 안 고친 것 {sum(1 for n in COMMON_QA if QA[n]['st'] != '완료')})</summary><div>{common_html}</div></details>
{''.join(parts)}
<div class="foot"><ul>
<li>상태(진행 중 · 대기 · 완료) 원본 = <code>01.Rebuild/00.설계/QA_3-1/play_qa_state.json</code> (메인이 고침) → <code>python -I -X utf8 tools/docs/gen_play_qa.py</code> 로 다시 만듦. 체크 · 내 메모는 이 브라우저에만 저장(다시 만들어도 남음).</li>
<li>퀘스트 · 맵 · 보스 · 장면 = 리메이크 data(quests · quest_objectives · missions · mission_maps · spawns · monsters · quest_fx_scenes) 자동. 일반 퀘스트(반복 · 이벤트 · 히든)는 「선택」으로 접어 둠 — 체크 진행 막대에 안 셈.</li>
<li>QA 연결 = QA_목록.md 의 영역 열(튜토리얼 · 미션 N · 지역 이름) + 생성기 수동 표. 런처 · 전시 페이지 QA {len(SKIPPED_QA)}건(#{', #'.join(map(str, SKIPPED_QA))})은 1부 플레이와 무관해 뺌.</li>
<li>생성 {gen_time} · 상태 갱신 {E(str(STATE_J.get('updated', '')))}</li>
</ul></div>
</main>
<div class="modal" id="modal" onclick="if(event.target===this)gxClose()"><div class="box"><h3>내보내기 — 체크 상태</h3>
<textarea id="extxt" readonly></textarea><div class="row"><span id="exmsg"></span><button class="pri" onclick="document.getElementById('extxt').select();document.execCommand('copy');document.getElementById('exmsg').textContent='복사했어요.'">다시 복사</button><button onclick="gxClose()">닫기</button></div></div></div>
<script>{JS}</script></body></html>"""

with open(OUT, "w", encoding="utf-8") as f:
    f.write(page)

print(f"단위 {n_units}개 (진행 중 {cnt['doing']} · 대기 {cnt['todo']} · 완료 {cnt['done']}) · 첫 {UNITS[1]['title']} … 끝 {UNITS[-1]['title']}")
print(f"QA {len(QA)}건 — 단위 연결 {len(assigned)} · 공통 {len(COMMON_QA)} · 뺌(런처 · 전시) {len(SKIPPED_QA)}")
print(f"필수 체크 항목 {sum(sum(len(g[1]) for g in u['groups']) for u in UNITS)} · 일반 퀘스트(선택) {sum(len(u['side']) for u in UNITS)}")
print("출력:", OUT, f"({os.path.getsize(OUT) // 1024} KB)")
