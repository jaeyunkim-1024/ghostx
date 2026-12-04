"""원작 몬스터 → data/monsters.csv 생성 (공통-6 몬스터 변환기, 2026-11-28 CONV).

근거: 01.Rebuild/03.원작_동작_분석/24-몬스터_아이템_드롭_데이터.md §1·§4
  - 원작 정의 = master mob.csv (한국판 list_mob.xml + 중국판 list_mob.xml 를 합친 확정 표). id = 리메이크 번호
    (한국판 번호 유지, 중국판 충돌 = id_remap.csv 새 번호 900130~, 원래 번호 orig_cn_id). 미션 몬스터 = 미션 번호 × 10000 + 기본 몬스터 번호.
  - 원작 클라에 있는 것: 이름 · 보스 여부(list_mob boss) · 레벨(중국판 list_mob level, 한국판은 서버 기준 도감 levels = master level) ·
    크기(중국판 list_mob size) · 다시 나오는 시간(중국판 list_mapmoblist mobregentime — 배치마다 다름, 여기선 그 몬스터의 최빈값).
    모델 = master model_guess (기본 몬스터 번호 m 모델 — 추정 규칙, 1001~1004 와 같음).
  - 원작 클라에 없는 것 (서버 DB): HP · 공격 · 방어 · 경험치 · 골드 · 공격 간격·사거리 · 인식 거리 · 이동 속도.
    → FIX-5 (2026-11-26, 03-몬스터_전투_UI.md §1-3) 의 Lv10 악마의 발톱 값 = 유지 행 1001~1004 를 기준으로 레벨에 따라 늘림 (추정, note 열에 "추정"):
      일반 Lv L:  def = 기준def × 캐릭터DEF(L)/캐릭터DEF(10)
                  hp  = 기준hp × [캐릭터ATK(L)/(100+def(L))] / [캐릭터ATK(10)/(100+def(10))]     (같은 레벨 캐릭터가 몇 대에 잡나 유지)
                  atk = 기준atk × [캐릭터HP(L)·(100+캐릭터DEF(L))] / [캐릭터HP(10)·(100+캐릭터DEF(10))] (한 대가 캐릭터 HP 의 몇 % 인지 유지)
                  exp = 기준exp × 필요경험치(L)/필요경험치(10)                                  (레벨업에 잡는 수 유지)
                  gold = 기준골드 × L/10
      기준 = 유지 행 일반 3종(미글·앨리오·드라크) 평균, 공격 간격·사거리·인식·이동 = 3종 가운데 값.
      보스 = 같은 레벨 일반 값 × (모스키 1004 값 / Lv12 일반 값) — hp·atk·def·exp·gold 각각, 공격 간격 등은 모스키 값.
      BP = B안 공식 (2026-11-25 사용자 결정): 일반 min = max(1, ⌊L/10⌋), max = max(2, ⌈L/5⌉) · 보스 ×10.
      캐릭터 ATK·DEF·HP = data/player.csv, 필요 경험치 = data/exp.csv (없는 레벨은 마지막 값).
  - 레벨이 원작 표에 없으면: 중국판 list_mob (같은 몬스터일 때) → 미션 몬스터면 그 미션 진입 레벨(master mission.csv, 추정) → 기본 몬스터 레벨(추정).
  - 유지 목록 (KEEP): 1001~1004 (악마의 발톱, 테스트·스폰이 씀) 은 id·값 그대로. 원작 번호 10010008·10010026·10010007·10010060 은 이 4행으로 대신함
    (같은 몬스터를 두 번 넣지 않음).
  - 스폰(spawns.csv)은 건드리지 않음 — 배치는 지역 작업 때.
  - 경험치 배수 k (data/tuning.csv exp.k = 15, 사용자 결정 2026-11-28 PROPOSE → 2026-11-30 피드백 19 = 25, --exp-k-only 로 exp 열만 바꿈): 처치 exp = 위 식 × k (exp.csv 도 같은 k — gen_exp.py).
    → 11-30 피드백 19 B: 몬스터는 따로 exp.mob_k 15 → **B안 2026-12-04 적용 mob_k 4** (exp.csv 는 Lv13+ × L/12 곡선 — gen_exp.py). 처치 exp = 위 식 × mob_k.
  - **주의 (2026-11-28 PROPOSE 발견)**: EQUIP 작업으로 player.csv atk_per_lv = 0 이 된 뒤 이 스크립트를 다시 돌리면 hp 식(캐릭터ATK(L) 비례)이
    레벨이 올라도 거의 안 늘어남(Lv59 일반 hp 94). 지금 monsters.csv = 그 전 생성값 + exp × 15 만 바꾼 것. hp 식을 스탯 포인트 기준으로 고치기 전엔 다시 돌리지 말 것 (결정 필요).
  - **밸런스 (피드백 9, 2026-11-30)**: hp · atk 는 이 스크립트 값 위에 tools/data/balance_monsters.py 가 레벨별로 다시 맞춤
    (같은 레벨 일반 몬스터 = 기준 캐릭터 기본 공격 6대 · 한 대 = 캐릭터 HP 5%). 이 스크립트를 돌렸으면 반드시 balance_monsters.py 도 돌릴 것.
  - **#12 (2026-12-02 사용자 확정)**: hp 목표 = 고른 배분 캐릭터(패시브 없음) 기본 공격 2타 + 요괴병기 스킬 0.5회 (기본 공격 basic.dmg_pct · 스킬 요력 몫 반영,
    balance_monsters.py 머리 주석). 이 스크립트로 전체 재생성했으면 balance_monsters.py --with-atk (atk 도 피드백 9 목표로), 평소엔 hp 만.
쓰는 법: python -I tools/data/gen_monsters.py --models-only  (2026-11-29 C7: 모델 파일 없는 몬스터의 model·note 만 기본 몬스터 모델로 — 능력치 그대로)
        python -I tools/data/gen_monsters.py --exp-k-only 15  (2026-11-30 피드백 19: tuning.csv exp.k 를 바꾼 뒤 exp 열만 예전 k 15 → 새 k — 다른 열 그대로, gen_exp.py 다음에)
        python -I tools/data/gen_monsters.py  (전체 재생성 — 위 주의 때문에 지금은 쓰지 말 것) → 그 다음 python -I tools/data/gen_drops.py → DataTool validate
손으로 고치지 말 것 — 이 스크립트를 고친 뒤 다시 생성.
"""
import csv, json, math, os, re, sys
from collections import Counter

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))       # 03.Dev/ghostx
WS = os.path.dirname(os.path.dirname(ROOT))
DATA = os.path.join(ROOT, "data")
MASTER = os.path.join(WS, "02.Content", "02.중국판_컨텐츠", "master")
CN_IF = os.path.join(WS, "02.Content", "00.Blender", "02.중국판원본모델", "raw", "interface")
KR_IF = os.path.join(WS, "02.Content", "00.Blender", "00.원본모델", "raw", "interface")
DOGAM = os.path.join(WS, "02.Content", "99.Etc", "01.GhostX_Encyclopedia", "data.js")

COLS = ["id", "name", "level", "hp", "atk", "def", "attack_interval", "attack_range", "aggro_range", "move_speed", "exp",
        "gold_min", "gold_max", "bp_min", "bp_max", "respawn", "boss", "skill", "model",
        "size", "origin", "orig_id", "phase", "note"]

# ---------------------------------------------------------------- 유지 목록 (2026-11-28 직전 monsters.csv 그대로)
KEEP_HEADER = """# ---- 유지 목록: 악마의 발톱 (설계 06 §6-3, 던전 1) — 손으로 정한 FIX-5 값. 테스트·spawns.csv 가 씀 (아래 주석은 원래 파일 그대로)
# 보스 HP 는 파티 인원 n 일 때 × (1 + 0.6(n-1)) — 규칙(코드)으로 처리
# skill = 기본 공격 외 패턴 스킬(skills.csv, 없으면 0)
# 이름·model = 원작 악마의 발톱 몬스터 (2026-11-25). 원작 id 10010008 미글·10010026 앨리오·10010007 드라크·10010060 모스키 (list_mob.xml),
#   모델 = 미션번호×10000+기본 몬스터 번호 규칙으로 기본 몬스터 모델 (추정). 레벨·능력치는 아래 FIX-5 줄 참고
# bp_min~bp_max = 처치 BP (균등 랜덤, 파티원 각자 굴림). 2026-11-25 사용자 결정: PvP 없음 → BP 는 사냥으로. 관리자 대시보드 운영값 bp.{몬스터}.min/max·bp.mult 가 덮어씀
#   초기값 공식 = B안 (2026-11-25 사용자 결정, 02.Content/02.중국판_컨텐츠/16-BP_사냥_밸런스.md): 일반 min = max(1, ⌊Lv/10⌋), max = max(2, ⌈Lv/5⌉) · 보스 ×10.
#   상점 가격도 ×20 (시드 Lv×100 BP). 목표: 자기 레벨대 시드 1개 ≈ 45~50분 사냥 (추정)
# 레벨 = 원작: 미글·앨리오·드라크 **Lv11**, 보스 모스키 Lv12 — 2026-11-30 QA-43 바로잡음: 중국판 list_mob.xml level="11"/"12" · 한국판 도감(서버 복원) levels [11]/[12]
#   · master mob.csv 11/12 가 일치. 예전 Lv10 은 참고 영상 이름표 "Lv 10. 미궁의 미글"(0:31) 근거였는데, 그 영상은 다른 개발자의 구형 클라 · 테스트 서버라 서버 값은 원작 아님.
#   bp 도 B안 공식 그대로 Lv11 → 1~3. hp·atk·def·exp·gold 는 원작 자료 없음(아래) — 손 값 그대로 (아래 원작 생성 몬스터들의 기준값이기도 함, REF_LV 10 은 그 손 값을 정한 기준 캐릭터 레벨).
#   퀘스트 800 "잊혀진 미궁" 진입 Lv10 (03-몬스터_전투_UI.md). 이름 "미궁의 ○○" 도 원작(퀘스트 801/802 목표).
# hp·atk·def·exp 는 원작 클라 자료 없음(서버 DB) → Lv10 캐릭터(HP 280·DEF 18.5·ATK 37+무기 12) 기준 재산정 (추정):
#   기본 공격 몇 대에 죽나: 미글 ≈3 · 앨리오 ≈2 · 드라크 ≈4 (원작 영상은 Lv12 캐릭터 한 방에 대부분 처치 — 같은 레벨이라 2~4대)
#   한 대 맞을 때 캐릭터 HP 의 몇 %: 미글 ≈8% · 앨리오 ≈9% · 드라크 ≈10% · 보스 ≈20%
#   exp = 보스 방 1회(미글 9·앨리오 4·드라크 6·보스 1) ≈ 1,755 (설계 §6-3 던전 1회 목표)가 되게 이전 비율 ×1.43
#   gold·속도·사거리는 그대로 (원작 자료 없음). bp = B안 공식 (Lv11 → 1~3, 보스 Lv12 → 1·3 ×10 = 10~30)
# 2026-11-27 캐릭터 HP 변경(Lv10 280 → 1535, player.csv) 뒤: 위 "%" 줄은 옛 HP 기준. 지금 Lv10 한 대 = 미글 ≈1.4% · 앨리오 ≈1.6% · 드라크 ≈1.9% · 보스 ≈3.6% (한 타 계수 1.0, 치명 없음).
#   atk 는 그대로 (추정 유지): 원작 몬스터 공격·데미지 식은 서버 값이라 클라 자료·exe 에 없고, 사용자 제공 영상 두 개는 서로 안 맞음
#   (kFnlcPcfxOk Lv10 이 지하수로 Lv5 몹에게 1, xcsyicgiPtw Lv14 가 같은 지역 Lv5 몹에게 45~68 — 개발 중 서버라 신뢰도 낮음, 19-캐릭터_HP_GP_레벨.md §0·§2)
# respawn = 원작 (2026-11-26): 보스 방 10010004 일반 몬스터 45초, 보스 다시 안 나옴 (확인: list_mapmoblist.xml mobregentime — 05-던전_입장_흐름.md §3).
#   이전 임시값 20·25·60초에서 바꿈"""
# 열: id..model (19칸) | 원작 번호
KEEP = [
    ("1001,미궁의 미글,11,130,26,10,1.6,1.5,8,3.0,17,3,6,1,3,45,0,0,m00008", 10010008),     # 레벨 11 · bp 1~3 = 원작 (QA-43 2026-11-30)
    ("1002,미궁의 앨리오,11,90,30,8,2.0,7,10,2.5,36,6,10,1,3,45,0,0,m00026", 10010026),
    ("1003,미궁의 드라크,11,170,34,14,1.8,2,10,3.5,100,15,25,1,3,45,0,0,m00007", 10010007),
    ("1004,미궁의 모스키,12,2000,60,20,2.2,3,15,3.0,860,150,200,10,30,0,1,3901,m00060", 10010060),
]
REF_LV = 10              # 기준 레벨 (유지 일반 3종 = Lv10)
DEFAULT_RESPAWN = 20     # 중국판 list_mapmoblist 에 없는 일반 몬스터 = 중국판 전체 최빈값 20000ms (추정)
NO_RESPAWN_SEC = 1000    # 원작 mobregentime 이 이 이상(1,000,000ms ~)이면 사실상 다시 안 나옴 → 0 (보스 방 모스키와 같은 처리)


def read_csv(path):
    with open(path, encoding="utf-8-sig") as f:
        return list(csv.DictReader(l for l in f if not l.startswith("#")))


def exp_k():
    """캐릭터 경험치 배수 k (data/tuning.csv exp.k — 사용자 결정 2026-11-28 = 15, 원작 표 없음 · 퀘스트 EXP 규모 맞춤).
    exp.csv(gen_exp.py)와 같은 k 를 처치 경험치에 곱함 — 기준(유지 행 FIX-5 값 · 보스 배율)은 k 곱하기 전 값으로 계산"""
    # 2026-11-30 피드백 19 사용자 결정 B: 몬스터 처치 경험치는 레벨 표(exp.k 25)와 따로 exp.mob_k(15) — 사냥은 느려지게
    for r in read_csv(os.path.join(DATA, "tuning.csv")):
        if r["key"] == "exp.mob_k":
            return int(r["value"])
    raise SystemExit("tuning.csv 에 exp.mob_k 가 없음")


def xml_rows(path, tag, enc):
    t = open(path, "rb").read().decode(enc, "replace")
    return [dict(re.findall(r'(\w+)="([^"]*)"', m)) for m in re.findall(rf"<{tag}\s([^>]*)/?>", t)]


def num(s):
    return float(s) if "." in s else int(s)


# ---------------------------------------------------------------- 모델 파일 없는 몬스터 → 기본 몬스터 모델 (2026-11-29 C7, 메인 결정)
# 원작: 모델 번호는 클라 표에 없고 서버가 몬스터 등장 패킷에 몬스터 번호와 따로 보냄 (중국판 exe 0x592d31 → 구조 +0x14 → 0x5178d0 [ebp+0x1c]
#   → 몬스터 생성 0x521d80 +0x598 → "m%05d" 0x83db08). 클라 표 mobsmdtosap.xml 은 모델 → 동작(sap)·이펙트 대응만 (0x5171bc), 몬스터 → 모델 표는 없음 (확인).
# → 원작 숫자가 없으므로 이름 앞 「미궁의 · 수련의 · 밤 · 진」을 뗀(띄어쓰기 무시) 기본 몬스터의 모델을 씀 (추정). 같은 이름이 여럿이면
#   원작 아이콘(list_mob png)이 같은 쪽 → 번호 작은 쪽. 짝이 없으면 "모델 파일 없음" 그대로 두고 목록을 출력 (클라가 Error 로그 — 몰래 다른 모델 안 씀)
MODEL_PREFIX = ("미궁의 ", "수련의 ", "밤 ", "진 ")


def model_fallback(rows, png_of):
    """rows: dict(id, name, model, note, orig_id) 목록 — 제자리에서 model·note 를 고침. 반환 (짝 지은 수, 짝 없는 [(id, name)])"""
    norm = lambda s: s.strip().strip('"').replace(" ", "")
    has = [r for r in rows if "모델 파일 없음" not in r["note"]]
    paired, missing = 0, []
    for r in rows:
        if "모델 파일 없음" not in r["note"]:
            continue
        base = r["name"].strip().strip('"')
        changed = True
        while changed:
            changed = False
            for p in MODEL_PREFIX:
                if base.startswith(p):
                    base, changed = base[len(p):], True
        cands = [o for o in has if norm(o["name"]) == norm(base) and o is not r]
        if not cands:
            missing.append((r["id"], r["name"]))
            continue
        mine = png_of(r["orig_id"])
        same = [o for o in cands if mine and png_of(o["orig_id"]) == mine]
        pick = min(same or cands, key=lambda o: int(o["id"]))
        r["model"] = pick["model"]
        why = "원작 아이콘 같음" if same else "원작 아이콘 다름/없음"
        r["note"] = r["note"].replace("모델 파일 없음", f"모델 = 기본 몬스터 {pick['id']} {norm(pick['name'])} {pick['model']}(추정: 접두 뗀 이름 같음 · {why})")
        paired += 1
    return paired, missing


# (2026-11-29 FIN-B, 메인 결정) 원작 sap 에 공격 동작이 아예 없는 모델(수레바퀴 · 빼마 대포 · 피망치 로기통 — gen_monster_attacks.py 가
#   monster_attacks.csv 머리 주석에 적는 목록)에 번호 규칙(id % 1000)으로 잡혔는데, 원작 list_mob 이름 · 아이콘(png)이 둘 다 같은 다른 몬스터가
#   있으면 그 몬스터의 모델을 씀 (추정: 이름 · 아이콘 같음 = 같은 몸). 예: 10119 침입자 잭 m00119(수레바퀴) → 10019 침입자 잭 m00019.
def nomotion_models():
    try:
        with open(os.path.join(DATA, "monster_attacks.csv"), encoding="utf-8") as f:
            for l in f:
                if l.startswith("# 원작 sap 에 공격 동작"):
                    return set(re.findall(r"m\d{5}", l))
    except FileNotFoundError:
        pass
    return set()


def nomotion_fallback(rows, png_of, nomotion):
    """rows 제자리 수정 — 공격 동작 없는 모델인데 이름 · 아이콘 같은 다른 몬스터가 있으면 그 모델. 반환 [(id, name, 옛 모델, 새 모델)]"""
    norm = lambda s: s.strip().strip('"').replace(" ", "")
    out = []
    for r in rows:
        if r["model"] not in nomotion:
            continue
        mine = png_of(r["orig_id"])
        if not mine:
            continue
        cands = [o for o in rows if o is not r and o["model"] and o["model"] not in nomotion
                 and norm(o["name"]) == norm(r["name"]) and png_of(o["orig_id"]) == mine]
        if not cands:
            continue
        pick = min(cands, key=lambda o: int(o["id"]))
        out.append((r["id"], r["name"], r["model"], pick["model"]))
        r["model"] = pick["model"]
        r["note"] = r["note"] + f" · 모델 = {pick['id']} {norm(pick['name'])} {pick['model']}(추정: 원작 이름 · 아이콘 같음, 번호 규칙 모델은 공격 동작 없음)"
    return out


def png_lookup():
    cn = {r["id"]: r.get("png", "") for r in xml_rows(os.path.join(CN_IF, "list_mob.xml"), "mob", "utf-8") if "id" in r}
    kr = {r["id"]: r.get("png", "") for r in xml_rows(os.path.join(KR_IF, "list_mob.xml"), "mob", "cp949") if "id" in r}
    return lambda oid: kr.get(str(oid)) or cn.get(str(oid)) or ""


def models_only():
    """--models-only: 지금 monsters.csv 에서 "모델 파일 없음" 줄의 model·note 만 고침 (다른 값·줄은 바이트 그대로 —
    전체 재생성은 능력치가 바뀌어 금지, 머리 주석 PROPOSE 참고)"""
    path = os.path.join(DATA, "monsters.csv")
    lines = open(path, encoding="utf-8").read().split("\n")
    head = None
    rows = []
    for i, l in enumerate(lines):
        if not l or l.startswith("#"):
            continue
        cells = next(csv.reader([l]))
        if head is None:
            head = cells
            continue
        d = dict(zip(head, cells))
        d["_i"] = i
        rows.append(d)
    before = {r["_i"]: (r["model"], r["note"]) for r in rows}
    paired, missing = model_fallback(rows, png_lookup())
    swapped = nomotion_fallback(rows, png_lookup(), nomotion_models())   # FIN-B: 공격 동작 없는 모델 → 이름 · 아이콘 같은 몬스터 모델
    print("공격 동작 없는 모델 교체: " + (", ".join(f"{i} {nm} {a}→{b}" for i, nm, a, b in swapped) or "없음"))
    q = lambda s: '"' + s.replace('"', '""') + '"' if ("," in s or '"' in s) else s
    n = 0
    for r in rows:
        if before[r["_i"]] != (r["model"], r["note"]):
            lines[r["_i"]] = ",".join(q(r[c]) for c in head)
            n += 1
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(lines))
    print(f"monsters.csv model 만 고침: {n}줄 (짝 {paired}) · 짝 없음 {len(missing)}: " + ", ".join(f"{i} {nm}" for i, nm in missing))


def exp_k_only(old_k):
    """--exp-k-only OLD: 지금 monsters.csv 의 exp 열만 tuning.csv exp.mob_k 로 바꿈 (11-30 B: 25 → 15 되돌림) (exp = 식 값 × k 라 exp ÷ OLD × k, 2026-11-30 피드백 19 k 15 → 25).
    hp · atk(balance_monsters.py 가 맞춘 값) · 다른 열 · 줄은 바이트 그대로 — 전체 재생성은 머리 주석 PROPOSE 때문에 금지.
    exp 가 OLD 로 나눠떨어지지 않는 줄이 있으면 (OLD 가 틀림) 아무것도 안 쓰고 멈춤"""
    k = exp_k()
    path = os.path.join(DATA, "monsters.csv")
    lines = open(path, encoding="utf-8").read().split("\n")
    head = None
    bad, n = [], 0
    q = lambda s: '"' + s.replace('"', '""') + '"' if ("," in s or '"' in s) else s
    for i, l in enumerate(lines):
        if l.startswith(f"#   exp = 위 식 값 × k = {old_k} "):
            lines[i] = (f"#   exp = 위 식 값 × k = {k} (data/tuning.csv exp.mob_k — 레벨 표 exp.k 와 따로, B안 2026-12-04 적용 15 → 4: 레벨 표 Lv13+ × L/12 와 함께 · "
                        "원작 표 없음 · 퀘스트 EXP 규모 맞춤, 미션별_적정_레벨.md §5). 유지 행 exp 도 × k")
            continue
        if not l or l.startswith("#"):
            continue
        cells = next(csv.reader([l]))
        if head is None:
            head = cells
            continue
        e = int(cells[head.index("exp")])
        if e % old_k != 0:
            bad.append(f"{cells[0]} exp {e}")
            continue
        cells[head.index("exp")] = str(e // old_k * k)
        lines[i] = ",".join(q(c) for c in cells)
        n += 1
    if bad:
        raise SystemExit(f"exp 가 {old_k} 로 나눠떨어지지 않는 줄 {len(bad)}개 — 예전 k 가 {old_k} 가 아님, 안 씀: " + ", ".join(bad[:10]))
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(lines))
    print(f"monsters.csv exp 만 k {old_k} → {k}: {n}줄")


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    if "--models-only" in sys.argv:
        models_only()
        return
    if "--exp-k-only" in sys.argv:
        exp_k_only(int(sys.argv[sys.argv.index("--exp-k-only") + 1]))
        return
    errors = []
    mobs = read_csv(os.path.join(MASTER, "mob.csv"))
    missions = {r["id"]: r for r in read_csv(os.path.join(MASTER, "mission.csv"))}
    cn_list = {r["id"]: r for r in xml_rows(os.path.join(CN_IF, "list_mob.xml"), "mob", "utf-8") if "id" in r}
    kr_list = {r["id"]: r for r in xml_rows(os.path.join(KR_IF, "list_mob.xml"), "mob", "cp949") if "id" in r}
    regen, spawn_maps = {}, {}
    for r in xml_rows(os.path.join(CN_IF, "list_mapmoblist.xml"), "id", "utf-8"):
        regen.setdefault(r["mobkey"], Counter())[int(r["mobregentime"])] += 1
        spawn_maps.setdefault(r["mobkey"], set()).add(int(r["map"]))
    t = open(DOGAM, encoding="utf-8").read()
    dogam = {str(m["id"]): m for m in json.loads(t[t.index("{"):t.rindex("}") + 1])["mobs"] if m["mod"] is None}   # 한국판 서버 기준 (개조 mod 제외)
    player = read_csv(os.path.join(DATA, "player.csv"))[0]
    need = {int(r["level"]): int(r["need"]) for r in read_csv(os.path.join(DATA, "exp.csv"))}
    K = exp_k()   # exp.csv 도 같은 k (gen_exp.py) — 아래 pneed 비율은 k 와 상관없음

    P = {k: float(player[k]) for k in ("atk_base", "atk_per_lv", "def_base", "def_per_lv", "hp_base", "hp_per_lv")}
    patk = lambda L: P["atk_base"] + P["atk_per_lv"] * (L - 1)
    pdef = lambda L: P["def_base"] + P["def_per_lv"] * (L - 1)
    php = lambda L: P["hp_base"] + P["hp_per_lv"] * (L - 1)
    pneed = lambda L: need.get(L, need[max(need)] if L > max(need) else need[min(need)])

    # 기준값 = 유지 행
    keep = [dict(zip(COLS[:19], line.split(","))) for line, _ in KEEP]
    normal = [k for k in keep if k["boss"] == "0"]
    boss = [k for k in keep if k["boss"] == "1"][0]
    mean = lambda col: sum(float(k[col]) for k in normal) / len(normal)
    med = lambda col: sorted(float(k[col]) for k in normal)[len(normal) // 2]
    REF = {c: mean(c) for c in ("hp", "atk", "def", "exp", "gold_min", "gold_max")}
    MOVE = {c: med(c) for c in ("attack_interval", "attack_range", "aggro_range", "move_speed")}

    def normal_stats(L):
        d = REF["def"] * pdef(L) / pdef(REF_LV)
        d10 = REF["def"]
        hp = REF["hp"] * (patk(L) / (100 + d)) / (patk(REF_LV) / (100 + d10))
        atk = REF["atk"] * (php(L) * (100 + pdef(L))) / (php(REF_LV) * (100 + pdef(REF_LV)))
        exp = REF["exp"] * pneed(L) / pneed(REF_LV)
        return {"hp": hp, "atk": atk, "def": d, "exp": exp,
                "gold_min": REF["gold_min"] * L / REF_LV, "gold_max": REF["gold_max"] * L / REF_LV}

    bl = int(boss["level"])
    nb = normal_stats(bl)
    BOSS_MUL = {c: float(boss[c]) / nb[c] for c in nb}

    def stats(L, is_boss):
        s = normal_stats(L)
        if is_boss:
            s = {c: s[c] * BOSS_MUL[c] for c in s}
        out = {c: max(1, int(round(s[c]))) for c in ("hp", "atk", "def", "exp")}
        out["exp"] = max(1, int(round(s["exp"]))) * K   # 경험치 배수 k (exp_k)
        gmin = max(1, int(round(s["gold_min"])))
        out["gold_min"], out["gold_max"] = gmin, max(gmin, int(round(s["gold_max"])))
        bmin, bmax = max(1, L // 10), max(2, math.ceil(L / 5))
        if is_boss:
            bmin, bmax = bmin * 10, bmax * 10
        out["bp_min"], out["bp_max"] = bmin, bmax
        src = boss if is_boss else MOVE
        for c in ("attack_interval", "attack_range", "aggro_range", "move_speed"):
            v = float(src[c])
            out[c] = int(v) if v == int(v) and c in ("attack_range", "aggro_range") else v
        return out

    keep_orig = {o for _, o in KEEP}
    by_id = {r["id"]: r for r in mobs}
    lv_by_name = {}
    for r in mobs:
        if r["level"].strip():
            lv_by_name.setdefault(r["ko_name"].strip(), []).append(int(r["level"]))
    for m in dogam.values():
        if m["levels"]:
            lv_by_name.setdefault(m["ko"].strip(), []).extend(m["levels"])

    def mission_of_map(mp):
        # 맵 번호 = 미션 번호 × 10000 + 방 번호 (12010132 → 1201, 300416 → 30)
        return str(mp // 10000)
    rows, notes_count, unused = [], Counter(), []
    for r in mobs:
        rid = r["id"]
        if int(rid) in keep_orig:
            continue
        o = {"둘다": "KR", "한국판": "KR", "중국판": "CN"}[r["source"]]
        orig = (r.get("orig_cn_id") or "").strip() or rid
        same_in_cn = o == "CN" or (r["source"] == "둘다" and r.get("kr_cn_status") != "cn_remapped")
        cn = cn_list.get(orig) if same_in_cn else None
        # 99 + 기본 몬스터 4자리 + 변형 2자리 (한국판 보스 변형 99003001 = 뮈르 30 의 01~09)
        variant = str((int(orig) // 100) % 10000) if len(orig) == 8 and orig.startswith("99") else ""
        kr = kr_list.get(orig) if o == "KR" else None
        note = []
        # 레벨
        lv, lvsrc = None, ""
        if r["level"].strip():
            lv, lvsrc = int(r["level"]), "원작"
        elif o == "KR" and orig in dogam and dogam[orig]["levels"]:
            lv, lvsrc = min(dogam[orig]["levels"]), "원작(도감 서버 기준)"
        elif cn and cn.get("level"):
            lv, lvsrc = int(cn["level"]), "원작(중국판 list_mob)"
        elif o == "CN" and orig not in regen:
            unused.append(f"{rid} {r['ko_name']}")     # 중국판 list_mob 에 레벨도 배치도 없음 (이름 자리표시 l_03053 등) = 원작 미사용
            continue
        else:
            mid = str(int(rid) // 10000) if int(rid) >= 10000 and not variant else ""
            base = variant or (str(int(orig) % 10000) if int(orig) >= 10000 else "")
            sm = sorted({int(missions[mission_of_map(mp)]["level"]) for mp in spawn_maps.get(orig, ()) if same_in_cn
                         and mission_of_map(mp) in missions and missions[mission_of_map(mp)]["level"].strip()})
            if mid and mid in missions and missions[mid]["level"].strip():
                lv, lvsrc = int(missions[mid]["level"]), "추정(미션 진입 레벨)"
            elif sm:
                lv, lvsrc = sm[0], "추정(배치된 미션 진입 레벨)"
            elif base and base in by_id and by_id[base]["level"].strip():
                lv, lvsrc = int(by_id[base]["level"]), "추정(기본 몬스터 레벨)"
            elif base and base in cn_list and cn_list[base].get("level"):
                lv, lvsrc = int(cn_list[base]["level"]), "추정(기본 몬스터 레벨)"
            elif r["ko_name"].strip() in lv_by_name:
                lv, lvsrc = min(lv_by_name[r["ko_name"].strip()]), "추정(같은 이름 몬스터 최저 레벨)"
        if lv is None:
            errors.append(f"몬스터 {rid} {r['ko_name']}: 레벨 근거 없음")
            continue
        note.append("lv " + lvsrc)
        notes_count[lvsrc] += 1
        # 보스
        # 원작 boss 값: 0 일반 · 1 보스 (중국판엔 2~11 도 한 마리씩 — 보스 종류 번호로 보고 보스로 취급, 24 문서 §1)
        if r["boss"].strip():
            is_boss = r["boss"].strip() != "0"
        elif cn is not None:
            is_boss = cn.get("boss", "0") != "0"
        elif kr is not None:
            is_boss = kr.get("boss", "0") != "0"
        else:
            is_boss = False
        # 크기 (중국판 list_mob size, 같은 몬스터일 때)
        size = float(cn["size"]) if cn and cn.get("size") else 1.0
        # 다시 나오는 시간
        rc = regen.get(orig) if same_in_cn else None
        if rc:
            sec = rc.most_common(1)[0][0] / 1000.0
            respawn = 0 if sec >= NO_RESPAWN_SEC else (int(sec) if sec == int(sec) else sec)
            note.append("respawn 원작 최빈값")
        else:
            respawn = 0 if is_boss else DEFAULT_RESPAWN
            note.append("respawn 추정")
        note.append("능력치 추정(FIX-5 확장)")
        model = (r.get("model_guess(추정)") or "").strip() or f"m{int(orig) % 10000:05d}"
        if variant:
            model = f"m{int(variant):05d}"     # master model_guess 는 끝 두 자리로 잡혀 있음 → 기본 몬스터 모델 (추정)
        if r.get("model_available", "").strip() != "Y":
            note.append("모델 파일 없음")
        name = r["ko_name"].strip()
        if "," in name or '"' in name:
            name = '"' + name.replace('"', '""') + '"'
        row = {"id": rid, "name": name, "level": lv, "respawn": respawn, "boss": 1 if is_boss else 0, "skill": 0, "model": model,
               "size": int(size) if size == int(size) else size, "origin": o, "orig_id": orig, "phase": 2 if o == "CN" else 1,
               "note": " · ".join(note)}
        row.update(stats(lv, is_boss))
        rows.append(row)

    if errors:
        print("오류 — 생성 안 함:\n  " + "\n  ".join(errors))
        sys.exit(1)

    rows.sort(key=lambda x: int(x["id"]))
    _p, _miss = model_fallback(rows, png_lookup())   # 모델 파일 없는 몬스터 → 기본 몬스터 모델 (위 설명, 추정)
    if _miss:
        print("모델 짝 없음 (모델 파일 없음 그대로): " + ", ".join(f"{i} {nm}" for i, nm in _miss))
    nomotion_fallback(rows, png_lookup(), nomotion_models())   # FIN-B 11-29: 공격 동작 없는 모델 → 이름 · 아이콘 같은 몬스터 모델 (위 설명, 추정)
    with open(os.path.join(DATA, "monsters.csv"), "w", encoding="utf-8", newline="\n") as f:
        f.write("# 몬스터 (설계 06 §6-3). tools/data/gen_monsters.py 로 생성 — 손으로 고치지 말 것 (근거 01.Rebuild/03.원작_동작_분석/24-몬스터_아이템_드롭_데이터.md)\n")
        f.write("# respawn = 리스폰(초), 0 = 리스폰 없음 · skill = 기본 공격 외 패턴 스킬(skills.csv, 없으면 0) · model = 원작 m 모델 (기본 몬스터 번호, 추정 규칙)\n")
        f.write("# size = 원작 크기 배율 (중국판 list_mob size, 없으면 1) · origin·orig_id = 원작 출처 판·번호 (리메이크 id → 출처 → 원작 id) · phase = 1 (1차 공통·한국판) / 2 (2차 중국판 전용)\n")
        f.write("# 원작 클라에 있는 값: 이름·레벨·보스·크기·다시 나오는 시간(중국판 배치표 최빈값 — 실제 배치는 spawns.csv 작업 때 배치별 값). note 열이 값마다 근거를 적음\n")
        f.write("# 원작 클라에 없는 값(서버 DB): hp·atk·def·exp·gold·공격 간격·사거리·인식·이동 → 유지 행(FIX-5 악마의 발톱) 기준 레벨 비례 (추정, 식은 gen_monsters.py 머리 주석)\n")
        f.write(f"#   일반 기준 Lv{REF_LV}: hp {REF['hp']:.1f} · atk {REF['atk']:.1f} · def {REF['def']:.2f} · exp {REF['exp']:.1f} · 골드 {REF['gold_min']:.2f}~{REF['gold_max']:.2f} (유지 일반 3종 평균)."
                f" 보스 배율(모스키 Lv{bl} ÷ 같은 레벨 일반): hp ×{BOSS_MUL['hp']:.2f} · atk ×{BOSS_MUL['atk']:.2f} · def ×{BOSS_MUL['def']:.2f} · exp ×{BOSS_MUL['exp']:.2f} · 골드 ×{BOSS_MUL['gold_min']:.2f}\n")
        f.write("#   bp = B안 공식 (일반 max(1,⌊Lv/10⌋)~max(2,⌈Lv/5⌉), 보스 ×10)\n")
        f.write(",".join(COLS) + "\n")
        f.write(KEEP_HEADER + "\n")
        for line, o in KEEP:
            cells = line.split(",")
            cells[COLS.index("exp")] = str(int(cells[COLS.index("exp")]) * K)   # 경험치 배수 k (FIX-5 손 값 × k)
            f.write(",".join(cells) + f",1,KR,{o},1,유지 (FIX-5 손 값 · exp × {K})\n")
        f.write("# ---- 원작 몬스터 전부 (master mob.csv) — 1차 = 둘다·한국판, 2차 = 중국판\n")
        for r in rows:
            f.write(",".join(str(r[c]) for c in COLS) + "\n")
    p1 = sum(1 for r in rows if r["phase"] == 1)
    print(f"monsters.csv: {len(rows) + len(KEEP)}행 (유지 {len(KEEP)} + 원작 생성 {len(rows)} = 1차 {p1} · 2차 {len(rows) - p1}, 보스 {sum(r['boss'] for r in rows)})")
    print(f"  뺀 원작 행: 유지와 같은 번호 {len(keep_orig)} · 중국판 미사용(레벨·배치 없음) {len(unused)}")
    print("  레벨 근거: " + " · ".join(f"{k} {v}" for k, v in notes_count.most_common()))
    print(f"  기준 Lv{REF_LV} hp {REF['hp']:.1f} atk {REF['atk']:.1f} def {REF['def']:.2f} exp {REF['exp']:.1f} · 보스 배율 hp ×{BOSS_MUL['hp']:.2f} atk ×{BOSS_MUL['atk']:.2f} exp ×{BOSS_MUL['exp']:.2f}")
    for L in (1, 10, 20, 30, 40, 50, 59):
        s, b = stats(L, False), stats(L, True)
        print(f"  Lv{L:2d} 일반 hp {s['hp']:6d} atk {s['atk']:4d} def {s['def']:3d} exp {s['exp']:5d} 골드 {s['gold_min']}~{s['gold_max']}  | 보스 hp {b['hp']:7d} atk {b['atk']:4d} exp {b['exp']:6d}")


if __name__ == "__main__":
    main()
