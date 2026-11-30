"""요괴병기 메뉴(생성·합성) 표 → data/arm_create.csv · data/arm_combine.csv · data/arm_items.csv 생성.

근거: 01.Rebuild/03.원작_동작_분석/18-요괴병기_메뉴.md
  - arm_create.csv (생성 탭, 원작 pet_create.xml): 요괴병기마다 생성 조건 레벨·재료.
      req_level = 원작 list_arm.xml level (중국판 exe 0x7a9e65: list_arm level > 캐릭터 레벨이면 s_00506)
      materials = 원작 list_arm.xml item·itemcnt 6칸 (0 = 빈 칸) — 중국판 exe 0x7a9ef3~ 가 가방 개수와 비교 (모자라면 s_00507)
      seed = 그 요괴병기의 GX-Seed 아이템 (도감 data.js nanobots.arms[].seed = master arms.csv 시드ID).
             원작: 시드를 오른쪽 클릭 → 도감 등록 (q_01511 · s_01408), 도감에 등록된 요괴병기만 생성 (q_01512 · 서버 −14 s_01980)
    판·원작 ID 는 data/arm_assets.csv 를 거침 (한국판 출신 = 한국판 list_arm, 중국판 출신 = 중국판 list_arm). 겹치면 한국판 값.
  - arm_combine.csv (합성 탭, 원작 petcombine.xml): 재료 요괴병기 2개 → 결과. 확정 자료 = 도감 data.js nanobots.arms[].made_from
      중 그 요괴병기의 확정 획득 경로(remake.detail)에 「합성: A + B」 로 남은 것 (15-요기석_후속_결정_반영.md 에서 되돌린 22종 제외).
      같은 재료로 결과가 여럿이면 2026-11-25 사용자 결정: 무기 쪽 합 90 · 탑승 쪽 합 10, 같은 쪽 안에선 똑같이 (15 문서 「합성 확률 규칙」)
      리메이크에 있는 요괴병기(items.csv weapon)끼리의 조합만 넣고, 빠진 조합 수는 출력에 남김.
  - arm_items.csv: 생성 재료·GX-Seed 아이템 (items.csv 에 없는 것만). 이름·묶음·아이콘 = master item.csv (확정 자료).
      origin·orig_id·png = 원작 출처·번호·아이콘 "열 행" (icon_item 시트, cubes.csv 와 같은 규칙).
쓰는 법: python -I tools/data/gen_arm_menu.py   (표에 없거나 원작 항목이 없으면 오류로 멈춤 — 다른 병기·판으로 대신하지 않음)
"""
import csv, json, os, re, sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))       # 03.Dev/ghostx
WS = os.path.dirname(os.path.dirname(ROOT))
DATA = os.path.join(ROOT, "data")
ARMXML = {"KR": (os.path.join(WS, "02.Content", "00.Blender", "00.원본모델", "raw", "interface", "list_arm.xml"), "cp949"),
          "CN": (os.path.join(WS, "02.Content", "00.Blender", "02.중국판원본모델", "raw", "interface", "list_arm.xml"), "utf-8")}
DOGAM = os.path.join(WS, "02.Content", "99.Etc", "01.GhostX_Encyclopedia", "data.js")
MASTER_ITEM = os.path.join(WS, "02.Content", "02.중국판_컨텐츠", "master", "item.csv")
MASTER_ARMS = os.path.join(WS, "02.Content", "02.중국판_컨텐츠", "master", "arms.csv")
ID_REMAP = os.path.join(WS, "02.Content", "02.중국판_컨텐츠", "master", "id_remap.csv")
KO_ARMS = os.path.join(WS, "02.Content", "02.중국판_컨텐츠", "ko_final", "arms.csv")   # 중국판 설명 문자열 번호 → 한국어


# 피드백 14 (2026-11-30 사용자 결정): 요괴병기 시드는 같은 칸에 개수로 겹침 — 원작 list_item 시드 행에 max 가 없어 1 이었음. 개수 상한은 원작 음식 묶음(20)이 아니라 99 (리메이크)
SEED_STACK = 99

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


def remap_item(origin, orig_id, remap):
    """중국판 출신 아이템 번호 → 리메이크 번호 (id_remap table=item). 한국판은 그대로"""
    if origin == "KR":
        return orig_id
    return remap.get(orig_id, orig_id)


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    items = read_csv(os.path.join(DATA, "items.csv"))
    item_ids = {r["id"] for r in items}
    weapons = {r["id"]: r for r in items if r["type"] == "weapon"}
    souls = {r["item_id"] for r in read_csv(os.path.join(DATA, "souls.csv"))}
    assets = {r["remake_id"]: r for r in read_csv(os.path.join(DATA, "arm_assets.csv"))}
    arms = {o: arm_attrs(open(p, "rb").read().decode(enc, "replace")) for o, (p, enc) in ARMXML.items()}
    master = {r["id"]: r for r in read_csv(MASTER_ITEM)}
    master_arms = {}
    for r in read_csv(MASTER_ARMS):
        master_arms.setdefault(r["id"], r)
    remap = {}
    for r in read_csv(ID_REMAP):
        if r.get("table") == "item" and r.get("cn_id") and r.get("new_id"):
            remap[r["cn_id"]] = r["new_id"]
    t = open(DOGAM, encoding="utf-8").read()
    dogam = {str(a["id"]): a for a in json.loads(t[t.index("{"):t.rstrip().rstrip(";").rindex("}") + 1])["nanobots"]["arms"]}
    ko_comment = {(r["id"], r["string_id"]): r["ko_text"] for r in read_csv(KO_ARMS) if r.get("kind") == "comment"}

    errors, create_rows, need_items = [], [], {}
    for wid, w in sorted(weapons.items(), key=lambda kv: int(kv[0])):
        a = assets.get(wid)
        if a is None:
            errors.append(f"{wid} {w['name']}: arm_assets.csv 에 없음 → tools/data/gen_arm_assets.py")
            continue
        origin, orig = a["origin"], a["orig_id"]
        src = arms.get(origin, {}).get(orig)
        if src is None:
            errors.append(f"{wid} {w['name']}: 원작 {origin} list_arm.xml 에 {orig} 가 없음")
            continue
        # 한국판·중국판 둘 다 있으면 한국판 값 (KR 값 우선)
        if origin == "CN" and orig in arms["KR"]:
            src = arms["KR"][orig]
            origin = "KR"
        level = int(src.get("level", "0") or 0)
        its = (src.get("item") or "").split()
        cnts = (src.get("itemcnt") or "").split()
        mats = []
        for i, c in zip(its, cnts):
            if i == "0" or c == "0":
                continue
            rid = remap_item(origin, i, remap)
            mats.append((rid, int(c)))
            if rid not in item_ids:
                need_items[rid] = (origin, i)
        dg = dogam.get(wid)
        # 시드 번호: master arms.csv 시드ID (확정 표) → 없으면 도감 seed
        # (시드가 둘 적힌 줄은 첫째 = 한국판 시드 — 둘째는 중국판 추가분)
        seed = ((master_arms.get(wid) or {}).get("시드ID", "").split() or [""])[0]
        if not seed and dg is not None and dg.get("seed"):
            seed = str(dg["seed"])
        if seed and seed not in item_ids:
            need_items[seed] = ("KR", seed)
        if not mats:
            continue   # 원작에 생성 재료가 없는 요괴병기 = 생성 목록에 안 나옴
        if not seed:
            errors.append(f"{wid} {w['name']}: 생성 재료는 있는데 도감에 GX-Seed 번호가 없음")
            continue
        # 설명 = 원작 list_arm comment (생성 창 설명 칸 HIS_COMMENT). 줄바꿈은 공백으로 (CSV 칸 안 줄바꿈 금지)
        comment = " ".join((src.get("comment") or "").split())
        if re.fullmatch(r"l_\d+", comment):
            # 중국판 list_arm comment 는 문자열 번호(l_xxxxx) — 한국어 = ko_final/arms.csv 의 같은 번호 comment 행 (2026-11-27, 예전엔 번호가 그대로 나갔음)
            ko = ko_comment.get((a["orig_id"], comment))
            if not ko:
                errors.append(f"{wid} {w['name']}: 중국판 설명 {comment} 의 한국어가 ko_final/arms.csv 에 없음")
                continue
            comment = " ".join(ko.split())
        create_rows.append([wid, w["name"], a["origin"], a["orig_id"], level, seed, " ".join(f"{m}x{c}" for m, c in mats), comment])

    # 생성 재료·시드 아이템 (master item.csv 확정 이름·묶음·아이콘)
    item_rows = []
    for rid, (origin, orig) in sorted(need_items.items(), key=lambda kv: int(kv[0])):
        m = master.get(rid)
        if m is None:
            errors.append(f"아이템 {rid} (원작 {origin} {orig}): master item.csv 에 없음")
            continue
        typ = "seed" if rid.startswith("16") else "material"
        if rid in souls:
            continue
        stack = int(m["max"]) if (m.get("max") or "").strip() else 1
        if 1 < stack < SEED_STACK:
            stack = SEED_STACK   # 겹치는 재료도 최소 99 (2026-11-30 사용자 — 더 큰 250 은 그대로)
        if typ == "seed" and stack <= 1:
            stack = SEED_STACK   # 피드백 14 (2026-11-30 사용자): 시드는 겹침 (원작 max 없음 = 1)
        src_ko = (m.get("ko_source") or "").strip()
        o = "KR" if src_ko in ("한국판", "") else "CN"
        oid = (m.get("orig_cn_id") or "").strip() or orig
        png = (m.get("png") or "").strip()
        if not re.fullmatch(r"\d+ \d+", png):
            errors.append(f"아이템 {rid} {m['ko_name']}: 아이콘 칸 '{png}' 이 '열 행' 이 아님")
            continue
        item_rows.append([rid, m["ko_name"], typ, stack, o, oid if o == "CN" else orig, png])

    # 합성
    combos = {}
    skipped = []
    for wid, dg in dogam.items():
        detail = " ".join(dg.get("remake", {}).get("detail") or [])
        if "합성" not in detail:
            continue
        for mf in dg.get("made_from") or []:
            x, y = str(mf[0]), str(mf[1])
            key = tuple(sorted((x, y), key=int))
            if wid in weapons and x in weapons and y in weapons:
                combos.setdefault(key, set()).add(wid)
            else:
                skipped.append((x, y, wid))
    comb_rows = []
    for (x, y), results in sorted(combos.items(), key=lambda kv: (int(kv[0][0]), int(kv[0][1]))):
        rs = sorted(results, key=int)
        mounts = [r for r in rs if weapons[r]["family"] == "4"]
        arms_ = [r for r in rs if weapons[r]["family"] != "4"]
        if mounts and arms_:
            odds = {r: 90.0 / len(arms_) for r in arms_}
            odds.update({r: 10.0 / len(mounts) for r in mounts})
        else:
            odds = {r: 100.0 / len(rs) for r in rs}
        for r in rs:
            comb_rows.append([x, y, r, f"{odds[r]:g}"])

    if errors:
        print("오류 — 표를 만들지 않음:")
        for e in errors:
            print(" ", e)
        sys.exit(1)

    with open(os.path.join(DATA, "arm_create.csv"), "w", encoding="utf-8", newline="\n") as f:
        f.write("# 요괴병기 생성 (원작 생성 탭 pet_create.xml). tools/data/gen_arm_menu.py 로 만듦 — 손으로 고치지 말 것\n")
        f.write("# req_level = 원작 list_arm level (이보다 캐릭터 레벨이 낮으면 s_00506), materials = 원작 list_arm item·itemcnt (\"아이템x개수\" 공백 구분)\n")
        f.write("# seed = GX-Seed (오른쪽 클릭으로 도감 등록 — 등록된 요괴병기만 생성, 서버 −14 s_01980). 근거 01.Rebuild/03.원작_동작_분석/18-요괴병기_메뉴.md\n")
        w = csv.writer(f, lineterminator="\n")
        w.writerow(["weapon_id", "name", "origin", "orig_id", "req_level", "seed", "materials", "comment"])
        w.writerows(create_rows)
    with open(os.path.join(DATA, "arm_combine.csv"), "w", encoding="utf-8", newline="\n") as f:
        f.write("# 요괴병기 합성 (원작 합성 탭 petcombine.xml). tools/data/gen_arm_menu.py 로 만듦 — 손으로 고치지 말 것\n")
        f.write("# a·b = 재료 요괴병기 (순서 무관), result·chance(%) = 결과. 확정 자료 = 도감 made_from 중 확정 획득 경로에 남은 합성.\n")
        f.write("# 같은 재료로 결과가 여럿이면 무기 90 : 탑승 10 (2026-11-25 사용자 결정, 02.중국판_컨텐츠/15-요기석_후속_결정_반영.md)\n")
        w = csv.writer(f, lineterminator="\n")
        w.writerow(["a", "b", "result", "chance"])
        w.writerows(comb_rows)
    with open(os.path.join(DATA, "arm_items.csv"), "w", encoding="utf-8", newline="\n") as f:
        f.write("# 요괴병기 생성 재료·GX-Seed 아이템 (items.csv 에 없는 것). tools/data/gen_arm_menu.py 로 만듦 — 손으로 고치지 말 것\n")
        f.write("# 이름·묶음·아이콘 = master item.csv (확정). origin·orig_id·png = 원작 출처·번호·아이콘 \"열 행\" (icon_item 시트 11×11칸, 46px)\n")
        f.write("# type: material 재료 · seed GX-Seed (가방에서 오른쪽 클릭 → 도감 등록)\n")
        w = csv.writer(f, lineterminator="\n")
        w.writerow(["id", "name", "type", "stack", "origin", "orig_id", "png"])
        w.writerows(item_rows)
    print(f"생성 {len(create_rows)}종 · 재료·시드 아이템 {len(item_rows)}개 · 합성 {len(comb_rows)}줄({len(combos)}조합)")
    miss = sorted({s for s in skipped}, key=lambda s: (int(s[2]), int(s[0])))
    print(f"리메이크에 없는 요괴병기가 끼어 빠진 합성 {len(miss)}조합 (결과·재료 중 items.csv 에 없는 것)")


if __name__ == "__main__":
    main()
