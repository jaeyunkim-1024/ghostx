"""원작 드롭 → data/drops.csv 생성 (공통-6 드롭표 변환기, 2026-11-28 CONV).

근거: 01.Rebuild/03.원작_동작_분석/24-몬스터_아이템_드롭_데이터.md §3
  - 원작 클라에는 드롭 "확률"이 없음. 있는 것:
      한국판: 없음 (드롭은 서버). 도감 data.js mobs[].drops = 한국판 서버 드롭 규칙 복원본 (확률 % · 수량 · 같은 묶음 수 pick, 맵별 — 맵마다 같음 확인).
              mod 표시 null = 서버 기준, drop_plus = 개조 "시드 드롭 늘리기" 가 손댄 값(원작 기본값 아닐 수 있음), m37_expansion = 개조 추가분(안 씀).
      중국판: list_mapmoblist.xml mobitemset (배치마다 드롭 세트 번호) + list_mobdropitem.xml (세트 → 아이템 목록, 확률 없음).
  - 변환:
      한국판 출신 몬스터 (도감에 서버 드롭이 있으면): 도감 그대로. 같은 (종류·확률·pick·수량) 아이템 pick 개 = 한 그룹
        → 그룹 chance = 확률 × pick / 100, 그룹 안 weight 1 (= pick 개 중 하나), count~count_max = 수량. 확률 0 그룹(HP·GP 음식)은 원작 값 0 이라 뺌.
      그 밖 (중국판 출신 · 도감에 없는 한국판): 중국판 드롭 세트의 아이템 목록 (원작) + 한국판 서버 규칙의 종류별 확률 (추정):
        종류 = 아이템 번호 앞자리 (110·290 강화 · 190·200·6·7·9 장비 · 170·220 재료 · 160 시드 · 100 음식 · 120·122 큐브)
        일반: 강화 10% · 장비 2% · 재료 30% (1~2개) · 시드 3% (drop_plus 값) / 보스: 강화 50% (1~2개) · 장비 20% · 재료 100% (2~4개) · 시드 15%
        음식 = 한국판 서버 값 0 → 뺌, 큐브 = 한국판 서버 규칙에 없음 → 뺌 (결정 필요, 24 문서 §5).
      요괴병기 획득 루트 결정 (02.Content/02.중국판_컨텐츠/final/route_details.csv 「몬스터 드랍」 24종, 사용자 확정): 그 시드를 그 몬스터의
        별도 그룹으로 (확률·수량 그대로). 같은 시드가 규칙 그룹에도 있으면 거기서는 뺌.
  - 유지 목록: 1001~1004 (악마의 발톱) 의 손 드롭표는 그대로 (테스트가 씀).
  - 아이템이 items.csv · arm_items.csv 에 없으면 그 줄은 뺌 (요괴병기·유지 밖 큐브 등) — 뺀 수를 출력.
쓰는 법: python -I tools/data/gen_items.py → gen_monsters.py → 이 스크립트 → DataTool validate
손으로 고치지 말 것 — 이 스크립트를 고친 뒤 다시 생성.
"""
import csv, json, os, re, sys
from collections import Counter, defaultdict

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))       # 03.Dev/ghostx
WS = os.path.dirname(os.path.dirname(ROOT))
DATA = os.path.join(ROOT, "data")
CONTENT = os.path.join(WS, "02.Content", "02.중국판_컨텐츠")
CN_IF = os.path.join(WS, "02.Content", "00.Blender", "02.중국판원본모델", "raw", "interface")
DOGAM = os.path.join(WS, "02.Content", "99.Etc", "01.GhostX_Encyclopedia", "data.js")

COLS = ["monster_id", "group", "chance", "item_id", "weight", "count", "count_max", "src"]

# ---------------------------------------------------------------- 유지 목록 (2026-11-28 직전 drops.csv 그대로)
KEEP = """
# ---- 유지 목록: 악마의 발톱 1001~1004 (설계 06 §6-6 MVP 드롭표 — 테스트가 씀, 아래 주석은 원래 파일 그대로)
# 몬스터마다 그룹 여러 개: 그룹마다 chance 로 한 번 굴리고, 나오면 그룹 안에서 weight 로 1개
# 같은 그룹의 행은 chance 가 같아야 함. 골드는 monsters.csv gold_min~gold_max 로 따로
# 무기는 5계열로 나뉘어 설계의 "무기 T1" 비중을 5계열에 똑같이 나눔 (계열 합 = 설계 비중)
# 정예 C 장비: T1(무기 5 + 방어구) 80 / T2(무기 5 + 방어구 + 장신구) 20
# 보스 장비: 그룹 2(100%) T2 3종 균등(무기 몫은 5계열로 나눔) + 그룹 3(30%) 같은 구성 1개 추가
1001,1,0.40,2001,70,1
1001,1,0.40,2002,30,1
1001,2,0.04,10001,10,1
1001,2,0.04,20001,10,1
1001,2,0.04,30001,10,1
1001,2,0.04,40001,10,1
1001,2,0.04,50001,10,1
1001,2,0.04,2201,50,1
1001,3,0.10,2901,1,1
1002,1,0.45,2001,60,1
1002,1,0.45,2002,40,1
1002,2,0.07,10001,10,1
1002,2,0.07,20001,10,1
1002,2,0.07,30001,10,1
1002,2,0.07,40001,10,1
1002,2,0.07,50001,10,1
1002,2,0.07,2201,50,1
1002,3,0.15,2901,1,1
1003,1,0.60,2001,50,2
1003,1,0.60,2002,50,2
1003,2,0.20,10001,40,1
1003,2,0.20,20001,40,1
1003,2,0.20,30001,40,1
1003,2,0.20,40001,40,1
1003,2,0.20,50001,40,1
1003,2,0.20,2201,200,1
1003,2,0.20,10002,7,1
1003,2,0.20,20002,7,1
1003,2,0.20,30002,7,1
1003,2,0.20,40002,7,1
1003,2,0.20,50002,7,1
1003,2,0.20,2202,35,1
1003,2,0.20,2301,30,1
1003,3,0.30,2901,1,2
1004,1,1.00,2001,1,5
1004,2,1.00,10002,1,1
1004,2,1.00,20002,1,1
1004,2,1.00,30002,1,1
1004,2,1.00,40002,1,1
1004,2,1.00,50002,1,1
1004,2,1.00,2202,5,1
1004,2,1.00,2301,5,1
1004,3,0.30,10002,1,1
1004,3,0.30,20002,1,1
1004,3,0.30,30002,1,1
1004,3,0.30,40002,1,1
1004,3,0.30,50002,1,1
1004,3,0.30,2202,5,1
1004,3,0.30,2301,5,1
1004,4,1.00,2901,1,5
"""

# 한국판 서버 드롭 규칙의 종류별 그룹 확률 % · 수량 (도감 서버 기준 703 몬스터에서 센 최빈값 — 24 문서 §3-2). 중국판 세트에 씀 (추정)
RULE = {   # 종류: (일반 %, 일반 수량, 보스 %, 보스 수량)
    "enhance": (10.0, (1, 1), 50.0, (1, 2)),
    "equipment": (2.0, (1, 1), 20.0, (1, 1)),
    "material": (30.0, (1, 2), 100.0, (2, 4)),
    "seed": (3.0, (1, 1), 15.0, (1, 1)),      # 도감 drop_plus 표시 값 (개조가 손댄 값 — 결정 필요)
}
KIND_ORDER = ["enhance", "equipment", "material", "seed", "hp", "mp", "recovery", "decision"]


def read_csv(path):
    with open(path, encoding="utf-8-sig") as f:
        return list(csv.DictReader(l for l in f if not l.startswith("#")))


def xml_rows(path, tag):
    t = open(path, encoding="utf-8").read()
    return [dict(re.findall(r'(\w+)="([^"]*)"', m)) for m in re.findall(rf"<{tag}\s([^>]*)/?>", t)]


def cn_kind(iid):
    s = str(iid)
    if len(s) == 8:
        return "equipment"
    p = s[:3]
    if p in ("110", "290"):
        return "enhance"
    if p in ("190", "200"):
        return "equipment"
    if p in ("170", "220"):
        return "material"
    if p == "160":
        return "seed"
    if p in ("100", "101"):
        return "food"
    if p in ("120", "121", "122"):
        return "cube"
    return "other"


def fmt_chance(pct):
    v = round(pct / 100.0, 6)
    s = f"{v:.6f}".rstrip("0").rstrip(".")
    return s if "." in s or s == "1" else s


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    errors = []
    items = {r["id"]: int(r["stack"]) for r in read_csv(os.path.join(DATA, "items.csv"))}
    items.update({r["id"]: int(r["stack"]) for r in read_csv(os.path.join(DATA, "arm_items.csv"))})
    monsters = read_csv(os.path.join(DATA, "monsters.csv"))
    remap_item = {r["cn_id"]: r["new_id"] for r in read_csv(os.path.join(CONTENT, "master", "id_remap.csv")) if r["table"] == "item" and r["cn_id"]}
    t = open(DOGAM, encoding="utf-8").read()
    D = json.loads(t[t.index("{"):t.rindex("}") + 1])
    dogam = {str(m["id"]): m for m in D["mobs"] if m["mod"] is None}
    sets = defaultdict(list)
    for r in xml_rows(os.path.join(CN_IF, "list_mobdropitem.xml"), "id"):
        sets[r["MobDropItemSetNum"]].append((int(r["Idx"]), r["DropItemKey"]))
    mob_sets = defaultdict(Counter)
    for r in xml_rows(os.path.join(CN_IF, "list_mapmoblist.xml"), "id"):
        mob_sets[r["mobkey"]][r["mobitemset"]] += 1
    master_arms = {}
    for r in read_csv(os.path.join(CONTENT, "master", "arms.csv")):
        master_arms.setdefault(r["id"], r)
    dogam_seed = {str(a["id"]): str(a["seed"]) for a in D["nanobots"]["arms"] if a.get("seed")}
    master_mob = {r["id"]: r for r in read_csv(os.path.join(CONTENT, "master", "mob.csv"))}

    keep_ids = {line.split(",")[0] for line in KEEP.strip().split("\n") if line and not line.startswith("#")}
    stat = Counter()
    out = defaultdict(list)      # monster_id → [(kind, chance%, [(item, qty)], src)]
    for m in monsters:
        mid = m["id"]
        if mid in keep_ids:
            continue
        boss = m["boss"] == "1"
        orig = m["orig_id"]
        groups = []
        dm = dogam.get(orig) if m["origin"] == "KR" else None
        kr_drops = [d for d in (dm["drops"] if dm else []) if d[2] in (None, "drop_plus")]
        if kr_drops:
            g = defaultdict(list)
            for iid, kind, mod, rules in kr_drops:
                r0 = rules[0]
                g[(kind, r0["chance"], r0["pick"], tuple(r0["qty"]), mod)].append(str(iid))
            for (kind, ch, pick, qty, mod), ids in g.items():
                if len(ids) != pick:
                    errors.append(f"몬스터 {mid}: 도감 그룹 ({kind} {ch}% pick {pick}) 아이템 수 {len(ids)} ≠ pick")
                if ch <= 0:
                    stat["확률 0 그룹 뺌(원작 서버 값 0)"] += 1
                    continue
                groups.append((kind, round(ch * pick, 2), [(i, qty) for i in ids], "KR서버" + ("+drop_plus" if mod else "")))
            stat["몬스터: 한국판 서버 드롭"] += 1
        else:
            same_in_cn = m["origin"] == "CN" or (master_mob.get(orig, {}).get("source") == "둘다" and master_mob.get(orig, {}).get("kr_cn_status") != "cn_remapped")
            setno = None
            if same_in_cn:
                if mob_sets.get(orig):
                    setno = mob_sets[orig].most_common(1)[0][0]
                elif orig in sets:
                    setno = orig
            if setno and setno in sets:
                by_kind = defaultdict(list)
                for _, key in sorted(sets[setno]):
                    iid = remap_item.get(key, key)
                    k = cn_kind(iid)
                    if k in ("food", "cube", "other"):
                        stat[f"중국판 세트 {k} 뺌"] += 1
                        continue
                    if iid not in [x for x in by_kind[k]]:
                        by_kind[k].append(iid)
                for k, ids in by_kind.items():
                    pn, qn, pb, qb = RULE[k]
                    pct, qty = (pb, qb) if boss else (pn, qn)
                    groups.append((k, pct, [(i, qty) for i in ids], "CN세트+규칙"))
                stat["몬스터: 중국판 세트 + 규칙"] += 1
            else:
                stat["몬스터: 드롭 자료 없음"] += 1
        out[mid] = groups

    # 요괴병기 획득 루트 결정 「몬스터 드랍」
    mon_ids = {m["id"] for m in monsters}
    for r in read_csv(os.path.join(CONTENT, "final", "route_details.csv")):
        if r["구분"] != "몬스터 드랍":
            continue
        v = r["최종값"]
        mm = re.search(r"몬스터=(\d+)", v); pm = re.search(r"확률 %=([\d.]+)", v); qm = re.search(r"수량=(\d+)", v)
        if not (mm and pm and qm):
            errors.append(f"route_details {r['id']}: 몬스터·확률·수량을 못 읽음: {v}"); continue
        wid = r["id"]
        seed = ((master_arms.get(wid) or {}).get("시드ID", "").split() or [""])[0] or dogam_seed.get(wid, "")
        mon = mm.group(1)
        if not seed:
            errors.append(f"route_details {wid}: 시드 번호 없음"); continue
        if mon not in mon_ids:
            errors.append(f"route_details {wid}: 몬스터 {mon} 가 monsters.csv 에 없음"); continue
        groups = out[mon]
        for i, (k, pct, ids, src) in enumerate(groups):
            if any(x == seed for x, _ in ids):
                groups[i] = (k, pct * (len(ids) - 1) / len(ids) if len(ids) > 1 else 0, [(x, q) for x, q in ids if x != seed], src)
        out[mon] = [g for g in groups if g[2] and g[1] > 0]
        q = int(qm.group(1))
        out[mon].append(("decision", float(pm.group(1)), [(seed, (q, q))], "결정:획득루트"))
        stat["요괴병기 루트 결정 그룹"] += 1

    if errors:
        print("오류 — 생성 안 함:\n  " + "\n  ".join(errors))
        sys.exit(1)

    rows, missing = [], Counter()
    for m in monsters:
        mid = m["id"]
        if mid in keep_ids or not out.get(mid):
            continue
        gno = 0
        for k, pct, ids, src in sorted(out[mid], key=lambda g: KIND_ORDER.index(g[0]) if g[0] in KIND_ORDER else 99):
            ok = []
            for iid, (q0, q1) in ids:
                if iid not in items:
                    missing[cn_kind(iid) if src.startswith("CN") else k] += 1
                    continue
                st = items[iid]
                ok.append((iid, min(q0, st), min(q1, st)))
            if not ok:
                continue
            gno += 1
            # 빠진 아이템이 있으면 그룹 확률도 남은 수에 맞춰 줄임 (원작 = 아이템마다 같은 확률)
            pct_eff = pct * len(ok) / len(ids)
            ch = fmt_chance(pct_eff)
            for iid, q0, q1 in ok:
                rows.append([mid, gno, ch, iid, 1, q0, q1, src])

    with open(os.path.join(DATA, "drops.csv"), "w", encoding="utf-8", newline="\n") as f:
        f.write("# 드롭표 (설계 06 §6-6). tools/data/gen_drops.py 로 생성 — 손으로 고치지 말 것 (근거 01.Rebuild/03.원작_동작_분석/24-몬스터_아이템_드롭_데이터.md §3)\n")
        f.write("# 몬스터마다 그룹 여러 개: 그룹마다 chance 로 한 번 굴리고, 나오면 그룹 안에서 weight 로 1개. 같은 그룹의 행은 chance 가 같아야 함. 골드는 monsters.csv gold_min~gold_max\n")
        f.write("# count~count_max = 나오는 개수 (균등 랜덤, count_max 비면 count 고정). src = 근거: KR서버 (도감 한국판 서버 드롭) · KR서버+drop_plus (개조가 손댄 시드 값) ·\n")
        f.write("#   CN세트+규칙 (중국판 list_mobdropitem 세트 아이템 + 한국판 서버 종류별 확률, 추정) · 결정:획득루트 (요괴병기 획득 루트 확정값)\n")
        f.write(",".join(COLS) + "\n")
        for line in KEEP.strip("\n").split("\n"):
            f.write(line + (",,유지" if line and not line.startswith("#") else "") + "\n")
        f.write("# ---- 원작 몬스터 드롭 (monsters.csv 생성 행)\n")
        for r in rows:
            f.write(",".join(str(x) for x in r) + "\n")
    srcs = Counter(r[7] for r in rows)
    mons = len({r[0] for r in rows})
    print(f"drops.csv: 유지 {len(keep_ids)}몬스터 + 생성 {len(rows)}줄 · {mons}몬스터 · 그룹 {len({(r[0], r[1]) for r in rows})}")
    print("  근거별 줄: " + " · ".join(f"{k} {v}" for k, v in srcs.most_common()))
    p = {m["id"]: m["phase"] for m in monsters}
    print(f"  1차 몬스터 {len({r[0] for r in rows if p[r[0]] == '1'})} · 2차 몬스터 {len({r[0] for r in rows if p[r[0]] == '2'})}")
    for k, v in stat.most_common():
        print(f"  {k}: {v}")
    if missing:
        print("  아이템 표에 없어 뺀 줄 (종류별): " + " · ".join(f"{k} {v}" for k, v in missing.most_common()))


if __name__ == "__main__":
    main()
