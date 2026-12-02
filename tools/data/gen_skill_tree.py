"""원작 요괴병기 스킬 트리 → data/skill_trees.csv · data/weapon_skill_trees.csv · data/skills_tree.csv 생성.
손으로 고치지 말 것 — 이 스크립트를 다시 돌린다.

근거 01.Rebuild/03.원작_동작_분석/21-요괴병기_스킬트리.md
  - 트리: 원작 interface/petskilltree.xml <SKILLTREE> TREEINDEX · <PETSKILL> INDEX(스킬) REQSKILL(선행 스킬) REQLEV(요괴병기 레벨)
          CONSUMEPOINT(소모 포인트) NODEINDEX(창 안 칸 번호 1~6) REQPASSKILL(선행 캐릭터 스킬 = 무기형태 최종 마스터리)
          INDEX 0 · NODEINDEX 없는 첫 줄 = 빈 뿌리 (창에 안 나옴 — 중국판 exe 0x6adb91)
  - 요괴병기 → 칸 1~8 → 트리: interface/petskillslot.xml <PETSKILLS INDEX=요괴병기> SLOT(SLOTINDEX·TREENO·VISIBLE)
          VISIBLE 0 = 그 칸의 기본 스킬(list_arm skill) = 트리 1번 칸, 1 = 기본 스킬 없음(트리에서 배워야 생김) — 21 문서 §2
  - 판·원작 ID 는 data/arm_assets.csv (리메이크 ID → 출처 KR/CN → 원작 ID) 를 거침. 스킬 ID 는 master/id_remap.csv table=skill
  - 2Lv·3Lv 는 원작에서 별도 스킬 ID (예 비천검류 110030004 → 2Lv 110030104 → 3Lv 110030204) — 값은 master/skill.csv 한국판 value.
    동작·타격 시각·이펙트는 1Lv 와 같음 (중국판 exe 스킬 동작 스위치 0x424c49 를 트리 스킬 309개 모두 따라가 1Lv 와 같은 갈래 확인)
쓰는 법: python -I tools/data/gen_skill_tree.py  (리포 루트 03.Dev/ghostx 에서). items.csv 요괴병기가 늘면 다시 돌릴 것.
"""
import csv, io, os, re, sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))                 # 03.Dev/ghostx
WS = os.path.dirname(os.path.dirname(ROOT))                   # 워크스페이스
DATA = os.path.join(ROOT, "data")
RAW = {"KR": (os.path.join(WS, "02.Content", "00.Blender", "00.원본모델", "raw", "interface"), "cp949"),
       "CN": (os.path.join(WS, "02.Content", "00.Blender", "02.중국판원본모델", "raw", "interface"), "gb18030")}
MASTER_SKILL = os.path.join(WS, "02.Content", "02.중국판_컨텐츠", "master", "skill.csv")
REMAP = os.path.join(WS, "02.Content", "02.중국판_컨텐츠", "master", "id_remap.csv")

sys.path.insert(0, HERE)
import gen_weapon_skills as gws   # 같은 값 규칙(shape_of)·동작 표(ANIM) — 생성 규칙을 두 군데에 두지 않음

# 트리로만 얻는 새 1Lv 스킬의 동작·타격 시각 (gen_weapon_skills.ANIM 에 없는 것). 동작 = 중국판 exe 스킬 동작 스위치 0x424c49 를 스킬 ID 로
# 따라가 얻은 CA_X_ 이름, 타격 = 한국판 sap 이벤트 비율 × 클립 길이 (남 c1000N · 여 c2000N 모두 뽑아 대조) — 21 문서 §6
TREE_ANIM = {
    210130018: ("2_ARROW_1", [0.63], "exe"),    # 포이즌 애로우 — 이도류 형태 전용 (섬전궁과 같은 동작, sap atk 0.543×1.167)
    310150019: ("B_YUTAN", [0.43], "exe"),      # 유탄포 — 건슬링거 형태 전용, sap atk 0.419×1.033 (남녀 같음)
    520030009: ("N_CANNON", [0.87], "exe"),     # 굉뢰(轟雷) — 하전입자포·레이저빔포와 같은 동작 (sap atk 0.531×1.633)
    510050013: ("N_DGWIND", [1.20, 1.77], "exe·throw"),   # 용권풍 — sap atk 없음, throw(발사) 0.545·0.803 × 2.2 (여자는 둘째가 combo — 남 값, 추정)
}

COLS = gws.SKILL_COLS   # skills.csv 와 같은 열 (#12 12-02 elem_coef · elem_flat 요력 몫 포함)


def read_csv(path):
    with open(path, encoding="utf-8-sig") as f:
        return list(csv.DictReader(l for l in f if not l.startswith("#")))


def tags(block):
    return {k: int(v) for k, v in re.findall(r"<(\w+)>(-?\d+)</\1>", block)}


def load_trees(origin):
    d, enc = RAW[origin]
    t = open(os.path.join(d, "petskilltree.xml"), "rb").read().decode(enc, "replace")
    trees = {}
    for m in re.finditer(r"<SKILLTREE>(.*?)</SKILLTREE>", t, re.S):
        b = m.group(1)
        tid = int(re.search(r"<TREEINDEX>(\d+)", b).group(1))
        nodes = [tags(n.group(1)) for n in re.finditer(r"<PETSKILL>(.*?)</PETSKILL>", b, re.S)]
        trees[tid] = [n for n in nodes if n.get("INDEX") and n.get("NODEINDEX")]   # 빈 뿌리(INDEX 0) 제외
    return trees


def load_slots(origin):
    d, enc = RAW[origin]
    t = open(os.path.join(d, "petskillslot.xml"), "rb").read().decode(enc, "replace")
    out = {}
    for m in re.finditer(r'<PETSKILLS INDEX="(\d+)">(.*?)</PETSKILLS>', t, re.S):
        out[int(m.group(1))] = [tags(s.group(1)) for s in re.finditer(r"<SLOT>(.*?)</SLOT>", m.group(2), re.S)]
    return out


def main():
    errors, notes = [], []
    skill_new = {r["cn_id"]: r["new_id"] for r in read_csv(REMAP) if r["table"].strip() == "skill" and r["new_id"] and r["cn_id"]}
    rid = lambda x: int(skill_new.get(str(x), x)) if x else 0
    assets = {int(r["remake_id"]): r for r in read_csv(os.path.join(DATA, "arm_assets.csv"))}
    weapons = [int(r["id"]) for r in read_csv(os.path.join(DATA, "items.csv")) if r["type"] == "weapon"]
    wskills = {}
    for r in read_csv(os.path.join(DATA, "weapon_skills.csv")):
        wskills.setdefault(int(r["weapon_id"]), {})[int(r["slot"])] = int(r["skill_id"])
    skills = {int(r["id"]): r for r in read_csv(os.path.join(DATA, "skills.csv"))}
    master = {int(r["id"]): r for r in csv.DictReader(open(MASTER_SKILL, encoding="utf-8-sig"))}
    trees = {o: load_trees(o) for o in RAW}
    slots = {o: load_slots(o) for o in RAW}

    slot_rows, used_trees = [], {}
    for w in weapons:
        a = assets.get(w)
        if a is None:
            errors.append(f"{w}: arm_assets.csv 에 없음 → tools/data/gen_arm_assets.py")
            continue
        origin, orig = a["origin"], int(a["orig_id"])
        sl = slots[origin].get(orig)
        if sl is None:
            # 중국판 전용 요괴병기: 중국판 petskillslot.xml 95종은 전부 한국판과 같은 번호(한국판 101종의 부분집합) → 원작 트리 없음
            notes.append(f"{w} {a['name']}: 원작 {origin} petskillslot.xml 에 {orig} 없음 → 트리 없음 (기본 스킬만)")
            continue
        for s in sl:
            slot, tno, vis = s["SLOTINDEX"], s["TREENO"], s["VISIBLE"]
            if tno == 0:
                continue
            nodes = trees[origin].get(tno)
            if not nodes:
                # 원작 자료 결손 (예 메카울프II 40002 칸 1 = 8900404 — 한국판·중국판 petskilltree 어디에도 없음) → 그 칸은 트리 없음
                notes.append(f"{w} 칸 {slot}: 트리 {tno} 가 원작 {origin} petskilltree.xml 에 없음 (원작 결손 → 그 칸 트리 없음)")
                continue
            key = (origin, tno)
            if key in used_trees and used_trees[key] is not nodes:
                errors.append(f"트리 {tno}: 판마다 내용이 다름")
            used_trees[key] = nodes
            # VISIBLE 0 칸의 기본 스킬 = weapon_skills.csv 같은 칸 = 트리 1번 칸 (원작 562칸 모두 같음 — 21 문서 §2). 다르면 알림
            base = wskills.get(w, {}).get(slot, 0)
            n1 = [rid(n["INDEX"]) for n in nodes if n["NODEINDEX"] == 1]
            if vis == 0 and base not in n1:
                notes.append(f"{w} 칸 {slot}: 기본 스킬 {base} 가 트리 {tno} 1번 칸 {n1} 과 다름 (원작 그대로 둠)")
            if vis == 1 and base != 0:
                notes.append(f"{w} 칸 {slot}: VISIBLE 1 인데 기본 스킬 {base} 있음")
            slot_rows.append((w, slot, tno, vis))

    tree_ids = {}
    for (o, tno), nodes in used_trees.items():
        if tno in tree_ids and tree_ids[tno] != o:
            # 같은 번호 트리가 두 판에서 다르면 섞지 않음 (지금 두 판 공통 트리는 내용이 모두 같음 — 21 문서 §1)
            if trees["KR"].get(tno) != trees["CN"].get(tno):
                errors.append(f"트리 {tno}: 한국판·중국판 내용이 다름")
        tree_ids[tno] = o

    node_rows = []
    for tno in sorted(tree_ids):
        nodes = used_trees[(tree_ids[tno], tno)]
        idx = {n["INDEX"] for n in nodes}
        seen = set()
        for n in sorted(nodes, key=lambda x: x["NODEINDEX"]):
            if n["NODEINDEX"] in seen:
                errors.append(f"트리 {tno}: 칸 {n['NODEINDEX']} 중복")
            seen.add(n["NODEINDEX"])
            req = n.get("REQSKILL", 0)
            if req and req not in idx:
                errors.append(f"트리 {tno}: {n['INDEX']} 의 선행 스킬 {req} 이 트리에 없음")
            node_rows.append((tno, n["NODEINDEX"], rid(n["INDEX"]), rid(req), n["REQLEV"], n.get("CONSUMEPOINT", 0), n.get("REQPASSKILL", 0)))

    # 트리 스킬 중 skills.csv 에 없는 것 → skills_tree.csv (같은 값 규칙)
    by_tree = {}
    for tno, node, sid, req, *_ in node_rows:
        by_tree.setdefault(tno, {})[sid] = req

    def base_name(sid):
        return re.sub(r"\s*(\d+Lv|Lv\d+)$", "", master.get(sid, {}).get("ko_name", ""))

    first_lv = {}
    for k, r in master.items():   # 이름 → 1Lv 스킬 ID (갈래 2Lv 예: 칠연섬2Lv 110030102 의 선행은 삼검뢰1Lv 지만 동작은 칠연섬1Lv 110030002)
        if re.search(r"(1Lv|Lv1)$", r["ko_name"]):
            first_lv.setdefault(base_name(k), []).append(k)

    def chain_root(tno, sid):
        """같은 스킬의 1Lv = 같은 이름의 1Lv 중 계열(첫 자리)·끝 두 자리가 같은 것 (이름이 겹치는 중국판 스킬 예: 질풍도 120050020 ↔ 310050005)"""
        c = first_lv.get(base_name(sid), [])
        same = [k for k in c if k // 100000000 == sid // 100000000 and k % 100 == sid % 100]
        pick = same or c
        return min(pick, key=lambda k: abs(k - sid)) if pick else sid

    def motion_of(sid):
        """1Lv 스킬의 (동작, 타격, 이펙트) — skills.csv 행, 없으면 동작 표"""
        if sid in skills:
            s = skills[sid]
            return s["anim"], s["hits"], s["fx"]
        a = gws.ANIM.get(sid) or TREE_ANIM.get(sid)
        if a is None:
            return None
        return a[0], ";".join("%.2f" % h for h in a[1]), "ask_%d_%d_sl" % (sid // 100000000, sid % 100)

    extra = {}
    for tno, node, sid, req, *_ in node_rows:
        if sid in skills or sid in extra:
            continue
        r = master.get(sid)
        if r is None:
            errors.append(f"스킬 {sid}: master/skill.csv 에 없음")
            continue
        v = [int(x) for x in r["value"].split()]
        level, mp, dmul, emul, dadd, eadd, cast, delay, cool, atk, rmax, rmin, buff = v[:13]
        active = int(r["SkillActive"] or 0)
        name = re.sub(r"\s*(1Lv|Lv1)$", "", r["ko_name"]).strip()
        shape, rng, rad = gws.shape_of(atk, rmax, rmin)
        form = 9 if sid % 1000000 == 0 else (1 if (sid // 100000) % 10 == 1 else 0)
        anim, hits, fx = "", "", ""
        if not active:
            form = 8   # 패시브·버프 (원작 SkillActive 0) — 효과는 사용자 결정 대기 (20 문서), 트리에서 레벨만 올림
        else:
            mo = motion_of(chain_root(tno, sid))   # exe 0x424c49: 2Lv·3Lv 는 1Lv 와 같은 동작 갈래 (21 문서 §6)
            if mo is not None:
                anim, hits, fx = mo
            else:
                errors.append(f"스킬 {sid} {r['ko_name']} (트리 {tno}): 1Lv 도 skills.csv 에 없고 동작 표(gen_weapon_skills.ANIM)에도 없음 — 중국판 exe 0x424c49 로 동작을 찾아 넣을 것")
                continue
        extra[sid] = dict(id=sid, name=name, user="player", coef=round(dmul / 10.0, 2), flat=dadd,
                          elem_coef=round(emul / 10.0, 2), elem_flat=eadd, mp=mp,   # #12 요력 몫 (gen_weapon_skills 와 같은 규칙)
                          cooldown=round(cool * 0.0875, 1), cast=0, shape=shape, range=round(rng, 2), radius=round(rad, 2),
                          level=level, anim=anim, hits=hits, form=form, atktype=atk, fx=fx,
                          desc=gws.skill_desc(sid))   # #45 (12-03) 원작 설명 — gen_weapon_skills.skill_desc (출처 → 원작 ID → 판별 스킬 표)
        if level != [x[4] for x in node_rows if x[2] == sid][0]:
            notes.append(f"스킬 {sid} {r['ko_name']}: 습득 레벨 {level} ≠ 트리 REQLEV")

    for n in notes:
        sys.stdout.buffer.write(("  · " + n + "\n").encode("utf-8"))
    if errors:
        for e in errors:
            sys.stdout.buffer.write(("  ✗ " + e + "\n").encode("utf-8"))
        raise SystemExit(f"스킬 트리 오류 {len(errors)} — 표를 쓰지 않음")

    def write(name, head, rows):
        with open(os.path.join(DATA, name), "w", encoding="utf-8", newline="\n") as f:
            f.write(head)
            for r in rows:
                f.write(",".join(str(x) for x in r) + "\n")

    write("skill_trees.csv",
          "# 요괴병기 스킬 트리 칸 (원작 interface/petskilltree.xml). tools/data/gen_skill_tree.py 로 생성 — 손으로 고치지 말 것\n"
          "# 근거 01.Rebuild/03.원작_동작_분석/21-요괴병기_스킬트리.md. node = 창 안 칸 번호(NODEINDEX 1~6), req_skill = 선행 스킬(그 칸의 지금 스킬이어야 함, 0 = 칸이 비어 있어야 함),\n"
          "# req_level = 요괴병기 레벨(REQLEV), cost = 소모 포인트(CONSUMEPOINT), req_passive = 선행 캐릭터 스킬(REQPASSKILL, 무기형태 최종 마스터리 — 0 = 없음)\n"
          "tree_id,node,skill_id,req_skill,req_level,cost,req_passive\n", node_rows)
    write("weapon_skill_trees.csv",
          "# 요괴병기 스킬 칸 → 트리 (원작 interface/petskillslot.xml, 판·원작 ID 는 arm_assets.csv 경유). tools/data/gen_skill_tree.py 로 생성 — 손으로 고치지 말 것\n"
          "# slot 1~8 = weapon_skills.csv 칸(Q W E R Z X C V). visible = 원작 VISIBLE (0 = 기본 스킬이 트리 1번 칸, 1 = 기본 스킬 없음 — 트리에서 배움)\n"
          "weapon_id,slot,tree_id,visible\n", slot_rows)
    with open(os.path.join(DATA, "skills_tree.csv"), "w", encoding="utf-8", newline="\n") as f:
        f.write("# 스킬 트리로만 얻는 스킬 (2Lv·3Lv·갈래 스킬·트리 전용 패시브). tools/data/gen_skill_tree.py 로 생성 — 손으로 고치지 말 것\n"
                "# 열·값 규칙 = skills.csv (gen_weapon_skills.py 와 같음: master/skill.csv 한국판 value). 2Lv·3Lv 동작·타격·이펙트 = 1Lv 와 같음\n"
                "# (중국판 exe 스킬 동작 스위치 0x424c49 가 같은 갈래로 보냄 — 21 문서 §6). form 8 = 패시브·버프(효과는 사용자 결정 대기, 20 문서)\n"
                "# desc = 원작 스킬 설명 (#45 12-03 — 한국판 list_skill.gml comment 그대로, gen_weapon_skills.skill_desc)\n")
        f.write(",".join(COLS) + "\n")
        for sid in sorted(extra):
            f.write(",".join(gws.csv_cell(extra[sid][k]) for k in COLS) + "\n")   # 설명 글 쉼표 → 따옴표 (#45)
    sys.stdout.buffer.write((f"트리 {len(tree_ids)} · 칸 {len(node_rows)} · 요괴병기 칸 {len(slot_rows)} · 새 스킬 {len(extra)} "
                             f"(동작 있는 스킬 {sum(1 for x in extra.values() if x['form'] != 8)})\n").encode("utf-8"))


if __name__ == "__main__":
    main()
