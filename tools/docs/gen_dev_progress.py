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
    ("map", 10010001): ("todo", "악마의 발톱 미궁 구간 — 원작은 방을 이어 붙이는 구조, 아직 재현 못 함."),
    ("map", 10010002): ("todo", "악마의 발톱 미궁 구간."),
    ("map", 10010003): ("todo", "악마의 발톱 미궁 구간."),
    ("map", 10010004): ("done", "보스 방. 원작 xml 그대로 조립, 미궁의 미글·앨리오·드라크·보스 모스키."),
    ("map", 126): ("todo", "원작 모델이 일부만 있음 — 확인 필요."),
    ("map", 415): ("todo", "원작 모델이 일부만 있음 — 보강 필요."),
    ("npc", 10): ("done", "요괴병기 메뉴(생성·합성·관리·창고) · 요혼 상점 · 대화. 원작 분석 15-NPC_제노바.md."),
}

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
    scs = [s for q in qs for s in scene_of_quest.get(ival(q["id"]), [])]
    if scs:
        lines = "".join(f"<li>장면 {s}: {E(scenes[s]['first_line_ko'])} ({scenes[s]['lines']}줄 · {scenes[s]['scenetime']}초)</li>" for s in scs if s in scenes)
        tasks.append({"t": f"시나리오 · 이벤트 장면 {len(scs)}개", "s": "todo", "d": "퀘스트 완료 때 재생되는 원작 이벤트 장면(대사 · 카메라 cam*.xml)." + f"<ul>{lines}</ul>"})
    tasks.append({"t": f"퀘스트 {len(qs)}개 (시작 퀘스트 {ms['startquest']})", "s": "todo",
                  "d": "원작 퀘스트 그대로: 대화 · 목표 · 보상 · 다음 퀘스트 연결. 퀘스트 시스템(공통) 위에 데이터로 올림." + quest_list(qs)})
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
            tasks.append({"t": f"{E(npc_name(n))} 퀘스트 {len(qs)}개 (미션 밖)", "s": "todo", "d": "일반 · 반복 · 수련 퀘스트." + quest_list(sorted(qs, key=lambda q: ival(q['id'])), 60)})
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
        dn = sum(1 for m in ms if ival(m["id"]) in done_mobs)
        st = "done" if dn == len(ms) else ("doing" if dn else "todo")
        lst = ", ".join(f"{E(m['ko_name'])}" + (f" Lv{m['level']}" if m["level"] else "") + (" (보스)" if m["boss"] == "1" else "") for m in ms)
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
  T("메인스토리 · 일반 미션 구분 (사용자 결정)", "doing", "STORY(11-29, 재시작으로 멈춤): 판정 규칙 · 문서 10(01.Rebuild/00.설계/10-메인스토리_미션_구분.md, 작성 중) · gen_quests.py story 열 + quests.csv 재생성(1차 405 · 2차 188) 까지. 남은 것: 『n/N』 (미션퀘) 갈래 보정 · Shared QuestDef.Story · 클라 [메인스토리] 표시 · 빌드 · Shared --no-incremental."),
  T("미션 4자리 보스 맵 규칙 (1007 · 1002 · 1011 · 1003 …)", "done", "C2(11-29): 원작 미션 출구가 번호 규칙 밖 4자리 맵(보스 맵)으로 이어짐 → gen_missions.py 가 출구 목적지 + master mission_name 'MISSION N' 인 4자리 맵을 그 미션 맵으로(mission_maps.csv +18줄), GameData.MissionOfMap = 미션 맵 표, ValidateMissions · OnMissionExit · 클라 MissionNextRoom · 진행창 미션 필터 같은 판정. Shared 94 · Mission/Exit 15 통과, 클라 컴파일 · Play 미확인. 1차 콘텐츠 Lv10~15(C2)는 '2단계 진행' 대기."),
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
    "평판 (reputation)": ("done", "평판 = 명예칭호: 원작 창(reputation.xml · N 키 · NPC [명예칭호]) + 서버(titles.csv 306 = 1차 64 · 목록/대기열 · 장착 능력치 · 정식/삭제 · 도감 칭호 · 미션 퍼펙트 보상칭호 rewardTitle) (Play 미확인). 목록 수 · 기한 결정 필요"),
    "아이템 도감 (itemdic)": ("done", "제외 — 원작 클라가 열지 않는 창(EQUIP 절 확인, 원작 우선)이라 구현 안 함. 필요하면 사용자 요청 시 추가"),
    "도움말 · 가이드 (ghelp_1~21 · guide)": ("done", "OPTHELP: 원작 도움말 21쪽(ghelp_1~21 그림) · 1쪽 목차 10칸 · 이전/다음/처음 · 21쪽 확인, F1(원작 key_help) · ESC 메뉴 [키정보]로 열림, 끌어 옮긴 자리 쪽 넘김에도 유지 (Play 미확인). guide = D 안내 판(이미 사용 중, 도움말과 원작 연결 없음)"),
    "플레이어 거래 · 마켓 (deal · market*)": ("done", "대상 메뉴(오른쪽 클릭) · 거래 창(끌어 놓기 · Ctrl+클릭 대기 취소) · 마켓 4창(목록 · 구입 · 판매 현황 · 판매) · NPC [마켓]·[마켓등록] (Play 미확인). 판매 칸 3 · 필터 없음은 결정 필요(26 문서 §8)"),
    "친구 · 쪽지 · 귓속말 (addfriend · phone_message · chatwisp)": ("done", "휴대폰 창(O · 메뉴 PHONE) 친구 · 그룹 · 쪽지 탭(I) · 첨부 끌어 놓기 · 귓속말 /[ /] · 친구 접속 알림 (Play 미확인). 채팅 보기 탭 귓속말 · 크루는 아직 숨김"),
    "크루 (길드) (phone_crew* · chatguild)": ("done", "트위너 [크루창설] 4단계 · [크루정보] · 크루 탭 · 관리(진급 · 강등 · 추방 · 위임) · 초대 · /g 크루 채팅 (Play 미확인). 크루 50명 · 크루장 탈퇴 규칙 결정 필요"),
    "퀘스트 시스템": ("done", "서버(수락 · 처치/드롭/맵/조사 · 완료 · 보상 · 선택 보상 · 시간 제한 · 포기 · 휴대폰 전화 · 자동 완료) + 클라(NPC [퀘스트]/[퀘스트완료] 줄 · dlg.xml 대화 · 보상 칸 · 알림 · NPC 머리 위 표시 · D 조사) (Play 미확인 · 통합 전체 테스트 통과). NPC 이름 = npc_names.csv(번호 % 1000). 2150 보상 결정 필요"),
    "퀘스트 트리거 연출 (trigger_cfg)": ("done", "조사 지점 표시(trigger_0/2) · ready(개체 투명도 · 이펙트) · 성공(입력 잠금 · 경로 카메라 · 이펙트 · 소리 · 흔들림 · 개체 OBJ_ON) · 미션 안내 화살표 guide.xml · 가까이 간 개체 파랑 강조 · playtrans 화면 전환 4·18 · 꺼진(알파 0) 개체도 z-fighting 분리·검사 (Play 미확인 — 맵 일괄 조립 다시 필요). 건너뛰기 결정 대기(27 문서 §4·§5)"),
    "이벤트 장면 재생기 (EventScene cam*.xml)": ("done", "장면 177개 재생(배우 · 동작 · 대사 · 이펙트 · 소리 · cam 경로) · 수락/완료/조사/미션 입장 장면 연결 · 장면 몹·NPC 모델 반입 · 개발 창 GhostX/Dev/퀘스트 연출 시험 (Play 미확인). CHAINFO 외형 · 건너뛰기 결정 필요(27 문서 §5)"),
    "미션 진행 (방 이어 가기 · 입장 조건 · 결과 · 귀환)": ("done", "미션 시작(limit 퀘스트 원작대로 — 800 은 조립된 122 에서 가능) · 원작 시작 방 10010001 → 미궁 10010002 → 10010003 → 보스 방 10010004 · 클리어 = okquest 완료(없으면 보스 처치) · 미션 맵 NPC(mission_npcs.csv) · 801→802→결과 전체 흐름 테스트 통과 · 귀환 ok_map 122 (Play 미확인). 미션 점수 · 결과 EXP 결정 대기"),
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
    ("region", "고스트 코퍼레이션"): {"top": T("C3 현황", "todo", "C3(11-29): 대기 — 사용자 '2단계 진행' 지시 뒤 시작. 미션 · 던전 먼저(메인 지시), 필드 맵은 walk json · map_batch · spawns · maps.csv(kind=field) 준비만(필드 시스템 C7). 분석만 함: 맵 목록 · 미션 맵 대부분 자기 xml 없음(원작 map_(id%1000) 규칙 — C5 가 도구에 넣음).")},
    ("mission", 7): {"top": T("C3 현황", "todo", "C3(11-29): 대기 — 콘텐츠 작업 시작 전(데이터 변경 없음).")},
    # C4 (Lv25~30): GX 크루져 · 던전 1009 · 미션 13 · 극장 · 던전 1006 · 미션 14 · 15 · 던전 1010 · 빼마사원 · 던전 1007 · 1008
    ("region", "GX 크루져"): {"top": T("C4 현황", "todo", "C4(11-29): 대기 — 사용자 '2단계 진행' 지시 때 시작. 조사만 끝(원작 배치 · xml 유무 · map_batch 35맵). 필드 맵은 준비만, 필드 시스템은 C7.")},
    ("mission", 1009): {"top": T("C4 현황", "todo", "C4(11-29): 대기 — 사용자 '2단계 진행' 지시 때 시작. 미션 맵 xml = map_<id%1000>.xml 대체 규칙(C5) 필요. 그 전에 공통 인프라 2건(바닥 판정 규칙 · 다중 보스 미션 클리어 판정) 담당 — 분석만 끝, 재시작으로 멈춤(HANDOFF C4 절).")},
    ("mission", 13): {"top": T("C4 현황", "todo", "C4(11-29): 던전 1009 다음 차례.")},
    ("region", "극장"): {"top": T("C4 현황", "todo", "C4(11-29): 차례 대기 (필드 = 준비만).")},
    ("mission", 1006): {"top": T("C4 현황", "todo", "C4(11-29): 차례 대기.")},
    ("mission", 14): {"top": T("C4 현황", "todo", "C4(11-29): 차례 대기.")},
    ("mission", 15): {"top": T("C4 현황", "todo", "C4(11-29): 차례 대기.")},
    ("mission", 1010): {"top": T("C4 현황", "todo", "C4(11-29): 차례 대기.")},
    ("region", "빼마사원"): {"top": T("C4 현황", "todo", "C4(11-29): 차례 대기 (마을 맵 210~213 · 236 + 필드 214~219 준비).")},
    ("mission", 1007): {"top": T("C4 현황", "todo", "C4(11-29): 차례 대기.")},
    ("mission", 1008): {"top": T("C4 현황", "todo", "C4(11-29): 차례 대기.")},
}

def apply_area_status(kind, key, a):
    st = AREA_STATUS.get((kind, key))
    if not st:
        return
    for t in a["tasks"]:
        for pre, (s, note) in st.get("tasks", {}).items():
            if t["t"].startswith(pre):
                t["s"] = s
                if note:
                    t["d"] = f"<b>{E(note)}</b> " + t["d"]
    if "top" in st:
        a["tasks"].insert(0, st["top"])

# C7(2026-11-29 1차 2단계 콘텐츠 작업자 C7): 기타 맵 · 섬 · 필드 몬스터 · 요괴병기 한국판 — 영역 맨 위 현황 줄
C7 = {
    "etc": T("C7 현황 · 기타 맵 용도 확인", "todo", "C7(11-29): 대기 — 사용자 '2단계 진행' 지시 뒤 시작. 아직 손대지 않음."),
    "field": T("C7 현황 · 필드 몬스터", "todo", "C7(11-29): 대기 — 2단계 진행 지시 뒤. 필드 맵 시스템(공통)은 끝 — 원작 list_mapmoblist 필드 배치 · 리스폰 20초 확인함(C7 문서 §1)."),
    "arm": T("C7 현황 · 요괴병기 한국판 37종", "todo", "C7(11-29): 대기 — 2단계 진행 지시 뒤. 조사만: 37종 items 행 값(원작 list_arm 이름 · 공격 가운데 · 방어) 계산, 시험 실행(scratch)에서 gen_weapon_skills 가 원작 동작 표(ANIM)에 없는 스킬(110030019 등)에서 멈춤 → 중국판 exe 0x424c49 로 동작 찾기가 먼저. 리포 데이터는 안 바꿈."),
}

p1 = build_section("p1")
for _a in p1:   # C1 11-29: 사용자 최우선 지시 — 쇼핑타운 권역 맨 앞에
    if _a["title"].startswith("쇼핑타운 권역"):
        _a["tasks"].insert(0, T("튜토리얼 · 시작 스토리 (사용자 지시 — 2단계 최우선)", "doing", "C1 11-29: 원작 조사 중 끊김(재시작) — 문서 01.Rebuild/00.설계/11-튜토리얼_시작_스토리.md 아직 안 씀, 구현은 사용자 '2단계 진행' 뒤. 찾은 근거: 튜토리얼 맵 11 돌연변이 1관 · 12 돌연변이 2관 · 13 옥상 · 14 통제구역(X파크, 원작 xml · 출구 route · guide.xml 안내 화살표 condition 1/2), 튜토리얼 안내 문구 s_02116~s_02128(얼티 텍스트), 첫 퀘스트 1 「요괴보다 무서운『1/9』」(미션 1 · 10122 루나 10011 · limit 없음). 다음: exe 에서 s_02116~02128 참조 코드(push \"s_021xx\" + call [0x8383d8]) · openscene.xml 사용처(0x44ae58) 확인 → 문서. HANDOFF C1 절."))
p1.append({"title": "섬 · 요괴왕의 탑 (사용자 결정 2026-11-28: 1차)", "tasks": [
    T("월드맵 섬(WORLD3) 이동 · 도착 맵", "todo", "C7 차례(11-29). 원작 월드맵 worldzone 의 세 번째 지역(23 문서). 도착 맵 · 섬 지역 맵 목록 원작 확인 필요(요계섬 700~704 와 같은지)."),
    T("요괴왕의 탑", "todo", "C7 차례(11-29). 원작 시티맵 패킷 0x5ef(23 문서, 용도 미확인). 층 구성 · 입장 조건 · 티켓(타워키퍼 다이나미스 '티켓 상점') 원작 분석부터.")]})
p1.append({"title": "필드 몬스터 (공통 + 한국판, 미션 밖)", "tasks": [C7["field"]] + field_mob_area("p1")})
p1.append({"title": "요괴병기 한국판 (공통 + 한국판)", "tasks": [C7["arm"]] + weapon_area("KR")})
p1.append({"title": "1차 통합 검증", "tasks": [
    T("여러 명 동시 플레이", "todo", "빌드 exe 2~4개로 파티 · 미션 · 드롭 분배 · 채팅 · 재접속."),
    T("Lv1 → 49 통으로 플레이", "todo", "새 캐릭터로 미션 1 ~ 29 막힘 없이 (퀘스트 연결 · 레벨 곡선 · 보상)."),
    T("버그 수정", "todo", "검증에서 나온 것.")]})
p1.append({"title": "1차 배포 구축 (1차 개발이 끝난 뒤)", "tasks": [
    T("Oracle 인스턴스 · 도메인", "doing", "가입 완료, SSH 키 ~/.ssh/ghostx_oci. A1.Flex 2 OCPU/12GB · Ubuntu 24.04 · DuckDNS."),
    T("VM 설치 (MySQL · Redis · API · 게임 · 관리자 · Caddy · 방화벽)", "todo", "deploy/ 파일 준비됨."),
    T("운영 기본 (백업 · 로그 · 자동 재시작)", "todo", "일일 mysqldump · 복구 시험."),
    T("Windows 실행 파일 빌드", "todo", "원작 에셋 · StreamingAssets 포함 확인, 서버 주소."),
    T("가입 · 로그인 웹페이지 · 런처 · 업데이트 받기", "todo", "런처가 --gx-token 으로 실행."),
    T("비공개 배포 · 실서버 리허설", "todo", "친구만 받는 링크, 1명과 접속 시험.")]})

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
