"""원작 캐릭터 패시브 트리 → data/passive_skills.csv · data/passive_effects.csv 생성.
손으로 고치지 말 것 — 이 스크립트를 다시 돌린다.

근거 01.Rebuild/03.원작_동작_분석/29-캐릭터_패시브_트리.md (23-원작_UI_창.md §6-2 보완)
  - 패시브: interface/passiveskill.xml <PASSIVESKILL INDEX NAME POS REQSKILL REQSKILLLEV REQLEV REQPOINT MAXPOINT CONSUMEPOINT EXPLAIN LEVEXPLAINn>
      POS "열 행" = skill_icon 56×50 칸 (29 §7, 잘라 보고 확인). 창 칸 BTNnn = INDEX − 1000001 (중국판 exe 0x6f6f05)
  - 효과: interface/passiveskillmap.xml <SKILLMAP>패시브INDEX 효과번호 종류 값 값2 계열</SKILLMAP> — 패시브마다 번호 순 = 레벨 1, 2, …
  - 한국판 23개 = phase 1 (1차). 중국판에만 있는 1000024~27 = phase 2 (2차). 같은 INDEX 는 한국판 값이 이김(마스터리·근육단련 등 —
    중국판은 1000011~14 를 3레벨·REQ 1000024~27 로 바꿨지만 한국판 정의를 씀). 효과 행도 같은 규칙(한국판 패시브는 한국판 효과 행만).
  - 중국판 추가 4개는 한국어 문구가 없음(u_00601~629 Korean 비어 있음) → 중국어를 옮긴 임시 이름 (2차 때 ko_final 지침으로 다듬기)
쓰는 법: python -I tools/data/gen_passive_tree.py  (리포 루트 03.Dev/ghostx 에서)
"""
import csv, io, os, re, sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))                 # 03.Dev/ghostx
WS = os.path.dirname(os.path.dirname(ROOT))                   # 워크스페이스
DATA = os.path.join(ROOT, "data")
RAW = {"KR": (os.path.join(WS, "02.Content", "00.Blender", "00.원본모델", "raw", "interface"), "cp949"),
       "CN": (os.path.join(WS, "02.Content", "00.Blender", "02.중국판원본모델", "raw", "interface"), "utf-8")}
CN_MAP_ENC = "gb18030"   # 중국판 passiveskillmap.xml 은 gb2312 (passiveskill.xml 은 UTF-8)

# 중국판 추가 4개 (한국어 없음 — 중국어 u_00601~629 를 옮김, 29 §5 · 2차)
CN_TEXT = {
    1000024: ("세검계 무장", "장비로 붙은 기·요력공격 증가", ["Lv1. 기·요력공격 7% 증가", "Lv2. 기·요력공격 14% 증가", "Lv3. 기·요력공격 20% 증가"]),
    1000025: ("이도 무장", "장비로 붙은 크리티컬 증가", ["Lv1. 크리티컬 7% 증가", "Lv2. 크리티컬 14% 증가", "Lv3. 크리티컬 20% 증가"]),
    1000026: ("도계 무장", "장비로 붙은 힘·물리공격 증가", ["Lv1. 힘·물리공격 5% 증가", "Lv2. 힘·물리공격 10% 증가", "Lv3. 힘·물리공격 15% 증가"]),
    1000027: ("장착 무장", "장비로 붙은 가드 증가", ["Lv1. 가드 7% 증가", "Lv2. 가드 14% 증가", "Lv3. 가드 20% 증가"]),
}


def read_passives(origin):
    d, enc = RAW[origin]
    t = open(os.path.join(d, "passiveskill.xml"), "rb").read().decode(enc, "replace")
    out = {}
    for m in re.finditer(r"<PASSIVESKILL\s+(.*?)/>", t, re.S):
        a = dict(re.findall(r'(\w+)="(.*?)"', m.group(1)))
        idx = int(a["INDEX"])
        col, row = (int(x) for x in a["POS"].split())
        out[idx] = {
            "id": idx, "name": a["NAME"], "col": col, "row": row,
            "req_skill": int(a.get("REQSKILL", 0) or 0), "req_skill_level": int(a.get("REQSKILLLEV", 0) or 0),
            "req_level": int(a.get("REQLEV", 0) or 0), "req_point": int(a.get("REQPOINT", 0) or 0),
            "max_level": int(a["MAXPOINT"]), "cost": int(a.get("CONSUMEPOINT", 1) or 1),
            "explain": a.get("EXPLAIN", ""),
            "lev_explain": [a[f"LEVEXPLAIN{i}"] for i in range(1, 10) if f"LEVEXPLAIN{i}" in a],
        }
    return out


def read_map(origin):
    d, enc = RAW[origin]
    t = open(os.path.join(d, "passiveskillmap.xml"), "rb").read().decode(CN_MAP_ENC if origin == "CN" else enc, "replace")
    rows = []
    for m in re.finditer(r"<SKILLMAP>(.*?)</SKILLMAP>", t, re.S):
        p = m.group(1).split()
        if len(p) != 6: raise SystemExit(f"{origin} passiveskillmap 열 수 {len(p)}: {m.group(1)!r}")
        rows.append(dict(zip(["passive", "map_id", "effect", "value", "value2", "family"], (int(x) for x in p))))
    return rows


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    kr, cn = read_passives("KR"), read_passives("CN")
    kr_map, cn_map = read_map("KR"), read_map("CN")
    skills = []
    for idx in sorted(set(kr) | set(cn)):
        if idx in kr: s = dict(kr[idx]); s["phase"], s["source"] = 1, "KR"
        else:
            s = dict(cn[idx]); s["phase"], s["source"] = 2, "CN"
            name, ex, lev = CN_TEXT[idx]
            s["name"], s["explain"], s["lev_explain"] = name, ex, lev
        s["btn"] = idx - 1000001
        skills.append(s)
    by_id = {s["id"]: s for s in skills}

    effects = []
    for s in skills:
        rows = [r for r in (kr_map if s["source"] == "KR" else cn_map) if r["passive"] == s["id"]]
        rows.sort(key=lambda r: r["map_id"])
        if len(rows) != s["max_level"]:
            raise SystemExit(f"패시브 {s['id']} {s['name']}: 효과 행 {len(rows)} ≠ 최대 레벨 {s['max_level']}")
        for lv, r in enumerate(rows, 1):
            if s["source"] == "KR" and r["map_id"] % 10000 != lv:
                raise SystemExit(f"한국판 효과 번호 {r['map_id']} 끝 네 자리 ≠ 레벨 {lv}")
            effects.append(dict(r, level=lv, phase=s["phase"]))
    for s in skills:
        if s["req_skill"] and s["req_skill"] not in by_id: raise SystemExit(f"{s['id']} 선행 {s['req_skill']} 없음")

    with open(os.path.join(DATA, "passive_skills.csv"), "w", encoding="utf-8", newline="") as f:
        f.write("# 캐릭터 패시브 트리 (원작 interface/passiveskill.xml). tools/data/gen_passive_tree.py 로 생성 — 손으로 고치지 말 것\n")
        f.write("# 근거 01.Rebuild/03.원작_동작_분석/29-캐릭터_패시브_트리.md. col·row = skill_icon 56×50 칸(원작 POS), btn = 창 칸 BTNnn(passive_skill_tree.xml),\n")
        f.write("# req_skill·req_skill_level = 선행 패시브·그 레벨, req_level = 캐릭터 레벨, req_point = 지금까지 쓴 포인트, cost = 레벨당 소모(CONSUMEPOINT)\n")
        f.write("# phase 1 = 한국판(1차) · 2 = 중국판 추가(2차, 한국어 문구는 중국어를 옮긴 임시). lev_explain = 레벨별 설명 '|' 구분\n")
        w = csv.writer(f, lineterminator="\n")
        w.writerow(["id", "name", "col", "row", "btn", "req_skill", "req_skill_level", "req_level", "req_point", "max_level", "cost", "phase", "source", "explain", "lev_explain"])
        for s in skills:
            w.writerow([s["id"], s["name"], s["col"], s["row"], s["btn"], s["req_skill"], s["req_skill_level"], s["req_level"], s["req_point"],
                        s["max_level"], s["cost"], s["phase"], s["source"], s["explain"], "|".join(x.strip() for x in s["lev_explain"])])
    with open(os.path.join(DATA, "passive_effects.csv"), "w", encoding="utf-8", newline="") as f:
        f.write("# 캐릭터 패시브 레벨별 효과 (원작 interface/passiveskillmap.xml). tools/data/gen_passive_tree.py 로 생성 — 손으로 고치지 말 것\n")
        f.write("# map_id = 원작 효과 번호(캐릭터 스킬 번호 — character_skill 에 지금 레벨의 이 번호를 저장), effect = 종류 1~21 (PassiveEffect),\n")
        f.write("# value·value2 = 원작 값 (종류 4~16 은 1/100 %), family = 원작 계열(1 세검 2 이도 3 도 5 장착 0 공통). 근거 29 문서 §5\n")
        w = csv.writer(f, lineterminator="\n")
        w.writerow(["map_id", "passive", "level", "effect", "value", "value2", "family", "phase"])
        for e in effects:
            w.writerow([e["map_id"], e["passive"], e["level"], e["effect"], e["value"], e["value2"], e["family"], e["phase"]])
    print(f"패시브 {len(skills)}개 (1차 {sum(s['phase'] == 1 for s in skills)} · 2차 {sum(s['phase'] == 2 for s in skills)}) · 효과 {len(effects)}줄 → data/passive_skills.csv · passive_effects.csv")


if __name__ == "__main__":
    main()
