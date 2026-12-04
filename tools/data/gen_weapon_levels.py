"""요괴병기 레벨·성장 표 → data/weapon_levels.csv + data/weapon_exp.csv 생성.

근거: 01.Rebuild/03.원작_동작_분석/16-요괴병기_경험치_레벨.md
  - base_level (얻었을 때 레벨) = 원작 list_arm.xml level — 판·원작 ID 는 data/arm_assets.csv 를 거침
    (한국판 출신 = 한국판 list_arm, 중국판 출신 = 중국판 list_arm). 한국판·중국판이 다르면 한국판 (메모리 규칙: KR 값 우선)
  - stat / statplus (힘 기 체 속 인): 한국판 출신 = 한국판 list_arm.xml stat (한국판엔 statplus 가 없음 → "0 0 0 0 0", 2026-11-27 KR 우선),
    중국판 전용 = 중국판 list_arm.xml stat·statplus.
    원작 엔진 식: 값 = stat + (요괴병기 레벨 − 1) × statplus (중국판 exe 0x6fc12b~0x6fc1e9). 둘 다 없으면 빈 칸
  - evolve_to / evolve_level = 도감 data.js nanobots.arms[].evolve_to (원작 진화 루트, 확정 자료) — 진화 기능은 아직 없음(표만)
  - weapon_exp.csv = 요괴병기 레벨 L → L+1 필요 경험치. 원작 표는 서버에 있어 클라에 없음(추정) →
    **캐릭터 exp.csv 와 같은 표** (12-05 사용자 결정 — 원작 16 문서 「캐릭터와 같은 양 · 같은 식」, B안 곡선 · k 그대로 따라감.
    예전 50 × L^1.8 (k 없음) + 처치 몫 ÷ mob_k 는 B안 뒤 요괴병기가 캐릭터보다 훨씬 빨라 폐기 — 미션별_적정_레벨.md §8).
    exp.csv 를 먼저 만든 뒤(gen_exp.py) 이걸 돌릴 것. 1~58 까지. 최고 레벨 59 (2026-11-27 — 중국판 얼티밋 최고 level·진화 사슬.
    원작 NEXT 칸이 52 부터 "-" 인 것(exe 0x6fc2f2)은 표시 규칙일 뿐 상한 아님)
쓰는 법: python -I tools/data/gen_weapon_levels.py   (만들 때 원작 list_arm level ↔ 도감 level 을 대조, 다르면 멈춤.
  빠진 무기·표 범위는 서버 데이터 검사(GameDataValidator → DataTool validate)가 봄)
표에 없거나 원작 항목이 없으면 오류로 멈춤 (다른 병기·판으로 대신하지 않음).
"""
import csv, json, os, re, sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))       # 03.Dev/ghostx
WS = os.path.dirname(os.path.dirname(ROOT))
DATA = os.path.join(ROOT, "data")
ARMXML = {"KR": (os.path.join(WS, "02.Content", "00.Blender", "00.원본모델", "raw", "interface", "list_arm.xml"), "cp949"),
          "CN": (os.path.join(WS, "02.Content", "00.Blender", "02.중국판원본모델", "raw", "interface", "list_arm.xml"), "utf-8")}
DOGAM = os.path.join(WS, "02.Content", "99.Etc", "01.GhostX_Encyclopedia", "data.js")
MAX_LEVEL = 59   # 2026-11-27: 중국판 얼티밋 최고 요괴병기 level·진화 사슬 59 (GameData.WeaponMaxLevel 와 같아야 함, 16 문서 §1-1)


def read_csv(path):
    with open(path, encoding="utf-8-sig") as f:
        return list(csv.DictReader(l for l in f if not l.startswith("#")))


def arm_attrs(text):
    out = {}
    for m in re.finditer(r'<arm\s([^>]*)/?>', text):
        attrs = dict(re.findall(r'(\w+)="([^"]*)"', m.group(1)))
        if "id" in attrs:
            out[attrs["id"]] = attrs
    return out


_EXP = None


def need(level):
    """캐릭터 exp.csv 의 같은 레벨 필요량 (12-05 — 요괴병기 = 캐릭터와 같은 표). 없으면 멈춤"""
    global _EXP
    if _EXP is None:
        _EXP = {int(r["level"]): int(r["need"]) for r in read_csv(os.path.join(DATA, "exp.csv"))}
    if level not in _EXP:
        raise SystemExit(f"exp.csv 에 레벨 {level} 이 없음 — gen_exp.py 먼저")
    return _EXP[level]


def main():
    weapons = [r for r in read_csv(os.path.join(DATA, "items.csv")) if r["type"] == "weapon"]
    assets = {r["remake_id"]: r for r in read_csv(os.path.join(DATA, "arm_assets.csv"))}
    arms = {o: arm_attrs(open(p, "rb").read().decode(enc, "replace")) for o, (p, enc) in ARMXML.items()}
    t = open(DOGAM, encoding="utf-8").read()
    dogam = {str(a["id"]): a for a in json.loads(t[t.index("{"):t.rstrip().rstrip(";").rindex("}") + 1])["nanobots"]["arms"]}

    cap_text = open(os.path.join(WS, "02.Content", "00.Blender", "00.원본모델", "raw", "interface", "pet_caption.xml"), "rb").read().decode("cp949", "replace")
    captions = {m.group(1): (m.group(2), m.group(3)) for m in
                re.finditer(r'<evolution id="(\d+)" caption1="([^"]*)" caption2="([^"]*)"', cap_text)}
    missing_caption = []
    rows, errors = [], []
    for w in weapons:
        wid = w["id"]
        a = assets.get(wid)
        if a is None:
            errors.append(f"{wid} {w['name']}: arm_assets.csv 에 없음 → tools/data/gen_arm_assets.py")
            continue
        origin, orig = a["origin"], a["orig_id"]
        src = arms.get(origin, {}).get(orig)
        if src is None or "level" not in src:
            errors.append(f"{wid} {w['name']}: 원작 {origin} list_arm.xml 에 {orig} 의 level 이 없음")
            continue
        base = int(src["level"])
        # 한국판·중국판 둘 다 있으면 한국판 레벨 (KR 값 우선). 출처가 CN 이면 CN 값 그대로
        if origin == "CN" and orig in arms["KR"] and "level" in arms["KR"][orig]:
            base = int(arms["KR"][orig]["level"])
        cn = arms["CN"].get(orig)
        stat = statplus = ""
        kr = arms["KR"].get(orig) if origin == "KR" else None
        if kr is not None and kr.get("stat"):
            # 한국판 출신 = 한국판 list_arm stat (2026-11-27 결정: 겹치면 한국판). 한국판엔 statplus 가 없어 레벨로 안 늘어남 → 0
            stat = " ".join(kr["stat"].split())
            statplus = "0 0 0 0 0"
        elif cn is not None and cn.get("statplus"):
            # 중국판 전용 (또는 한국판에 stat 없음) = 중국판 stat·statplus
            stat = " ".join(cn["stat"].split())
            statplus = " ".join(cn["statplus"].split())
        dg = dogam.get(wid)
        evo_to = evo_lv = ""
        if dg is not None and dg.get("evolve_to"):
            evo_to, evo_lv = str(dg["evolve_to"][0]), str(dg["evolve_to"][1])
        if dg is not None and int(dg["level"]) != base:
            errors.append(f"{wid} {w['name']}: 원작 level {base} 와 도감 level {dg['level']} 이 다름")
        # 정보창 코드·타입 (원작 list_arm code "GX-102X 로렐라이" 의 앞부분 · extratype "특수계") — 도감 자료 그대로
        code = typ = ""
        if dg is not None:
            m = re.match(r'^(GX-\S+)\s', dg.get("ko") or "")
            code = m.group(1) if m else ""
            typ = dg.get("type") or ""
        # 진화 장면 문구 %E·%R = 진화 결과 요괴병기의 pet_caption.xml <evolution caption1·caption2> (exe 0x4f2082·0x4f21d5 "//evolution[@id='%d']").
        # 한국판에 없으면 빈 칸 (중국판 문구는 중국어라 쓰지 않음 — 클라가 빈 칸이면 Error 로그)
        say1 = say2 = ""
        if evo_to:
            cap = captions.get(evo_to)
            if cap:
                say1, say2 = cap
            else:
                missing_caption.append(f"{wid}→{evo_to}")
        rows.append([wid, w["name"], origin, orig, base, stat, statplus, evo_to, evo_lv, code, typ, say1, say2])

    if errors:
        for e in errors:
            sys.stdout.buffer.write(("  ✗ " + e + "\n").encode("utf-8"))
        raise SystemExit(f"요괴병기 레벨 표 오류 {len(errors)} — 표를 쓰지 않음")

    out = os.path.join(DATA, "weapon_levels.csv")
    with open(out, "w", encoding="utf-8", newline="\n") as f:
        f.write("# 요괴병기 레벨·성장 (tools/data/gen_weapon_levels.py 로 생성 — 손으로 고치지 말 것). 근거 01.Rebuild/03.원작_동작_분석/16-요괴병기_경험치_레벨.md\n")
        f.write("# base_level = 얻었을 때 레벨 (원작 list_arm level, 한국판 우선). stat/statplus = 힘 기 체 속 인 (값 = stat + (레벨−1)×statplus, 정보창 표시용)\n")
        f.write("#   한국판 출신 = 한국판 list_arm stat (statplus 없음 → 0, 2026-11-27), 중국판 전용 = 중국판 stat·statplus\n")
        f.write("# evolve_to/evolve_level = 원작 진화 (도감 data.js) — 진화 기능은 아직 없음, 표만\n")
        f.write("# code/type = 정보창 코드·타입 (원작 list_arm code·extratype, 도감 자료)\n")
        f.write("# evo_say1/evo_say2 = 진화 장면 요괴병기 대사 %E·%R (한국판 pet_caption.xml evolution, 진화 결과 병기 기준)\n")
        f.write("weapon_id,name,origin,orig_id,base_level,stat,statplus,evolve_to,evolve_level,code,type,evo_say1,evo_say2\n")
        w = csv.writer(f, lineterminator="\n")
        for r in rows:
            w.writerow(r)
    out2 = os.path.join(DATA, "weapon_exp.csv")
    with open(out2, "w", encoding="utf-8", newline="\n") as f:
        f.write("# 요괴병기 경험치 (tools/data/gen_weapon_levels.py 로 생성). need = 요괴병기 레벨 L → L+1 필요 EXP\n")
        f.write("# 원작 표는 서버 자료라 없음(추정): 캐릭터 exp.csv 와 같은 표 (12-05 사용자 결정 — 원작 「캐릭터와 같은 양 · 같은 식」, 처치 몫도 캐릭터와 같은 양). 최고 레벨 59 (중국판 얼티밋 list_arm·진화 사슬 최고 59). 정보 칸 NEXT 는 원작대로 52 부터 \"-\" (중국판 exe 0x6fc2f2) — 표시만\n")
        f.write("level,need\n")
        for L in range(1, MAX_LEVEL):
            f.write(f"{L},{need(L)}\n")
    print(f"weapon_levels.csv {len(rows)}줄, weapon_exp.csv 1~{MAX_LEVEL - 1}")
    if missing_caption:
        sys.stdout.buffer.write(("  ! 한국판 진화 대사 없음 (원작 결손): " + ", ".join(missing_caption) + "\n").encode("utf-8"))


if __name__ == "__main__":
    main()
