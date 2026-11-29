"""원작 세트 · 명예칭호 → data/sets.csv · data/titles.csv (2026-11-28 EQUIP).

근거: 01.Rebuild/03.원작_동작_분석/28-장비_능력치_평판_도감.md §4 · §6
  - 세트 = master set.csv (한국판 list_set.gml + 중국판, 출처 둘다·한국판·중국판). attr = (필요 개수 · 옵션 종류 · 값) 반복 → bonus "개수:종류:값;…"
    items = 세트 아이템 번호 (master 의 리메이크 번호 그대로). 효과는 누적 (exe 0x6ee5c2).
  - 명예칭호 = master reputation.csv (원작 "평판" — 한국판 list_reputation.gml 64 + 중국판 242). **중국판 전용 242 는 사용자 결정(2026-11-28 S4)으로 제외.** ability "종류:값 …" → "종류:값;…"
    이름: 한국판 = master ko_name, 중국판 = ko_final/reputation.csv name (다듬은 한국어, 없으면 master).
    설명(얻는 조건): 한국판 = list_reputation.gml EXPLAIN, 중국판 = ko_final explain.
    cond·ref·cond_level·cond_count = 설명에서 읽은 자동 지급 조건 (dogam = "N레벨에 요괴병기 M개 등록", mission = "미션 N 퍼펙트",
    maze = 미궁 퍼펙트(ref 0, 이름은 설명), pvp = PvP(리메이크 없음), 그 밖 etc). 서버는 dogam 만 스스로 검사, 나머지는 GrantTitle 을 부르는 쪽이 정함.
  - phase = 1 (둘다·한국판) / 2 (중국판).
쓰는 법: python -I tools/data/gen_equip.py → dotnet run --project server/src/GhostX.DataTool -- validate
손으로 고치지 말 것.
"""
import csv, os, re, sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
WS = os.path.dirname(os.path.dirname(ROOT))
DATA = os.path.join(ROOT, "data")
CN = os.path.join(WS, "02.Content", "02.중국판_컨텐츠")
MASTER = os.path.join(CN, "master")
RAW_REP = os.path.join(WS, "02.Content", "00.Blender", "00.원본모델", "raw", "interface", "list_reputation.gml")


def read_csv(path):
    with open(path, encoding="utf-8-sig") as f:
        return list(csv.DictReader(l for l in f if not l.startswith("#")))


def cell(s):
    s = (s or "").strip()
    return '"' + s.replace('"', '""') + '"' if ("," in s or '"' in s) else s


def cond_of(explain):
    m = re.search(r"(\d+)\s*레벨에\s*요괴병기\s*(\d+)\s*개\s*등록", explain)
    if m:
        return "dogam", 0, int(m.group(1)), int(m.group(2))
    m = re.search(r"미션\s*(\d+)\s*(퍼팩트|퍼펙트)", explain)
    if m:
        return "mission", int(m.group(1)), 0, 0
    if "미궁" in explain and ("퍼펙트" in explain or "퍼팩트" in explain):
        return "maze", 0, 0, 0
    if "PVP" in explain.upper():
        return "pvp", 0, 0, 0
    return "etc", 0, 0, 0


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    errors = []
    items = {r["id"] for r in read_csv(os.path.join(DATA, "items.csv"))}

    # ---- 세트
    sets = []
    for r in read_csv(os.path.join(MASTER, "set.csv")):
        nums = [int(x) for x in r["attr"].split()]
        if len(nums) % 3:
            errors.append(f"세트 {r['id']}: attr 가 3개씩이 아님 ({r['attr']})"); continue
        bonus = ";".join(f"{nums[i]}:{nums[i + 1]}:{nums[i + 2]}" for i in range(0, len(nums), 3))
        its = r["item"].split()
        missing = [i for i in its if i not in items]
        if missing:
            errors.append(f"세트 {r['id']} {r['ko_name']}: items.csv 에 없는 아이템 {missing}")
        sets.append((int(r["id"]), r["ko_name"], " ".join(its), bonus, 2 if r["source"] == "중국판" else 1))

    # ---- 명예칭호
    raw = bytes(x ^ 0xE2 for x in open(RAW_REP, "rb").read()).decode("cp949", "replace")
    kr_explain = {}
    for blk in re.findall(r"<ATITLE>(.*?)</ATITLE>", raw, re.S):
        i = re.search(r"<INDEX>(\d+)", blk).group(1)
        e = re.search(r"<EXPLAIN>(.*?)</EXPLAIN>", blk, re.S)
        kr_explain[i] = (e.group(1).strip() if e else "")
    kof = {}
    for r in read_csv(os.path.join(CN, "ko_final", "reputation.csv")):
        kof[(r["id"], r["kind"])] = r["ko_text"].strip()
    titles = []
    dropped_cn = 0
    # 예외: 중국판 전용이지만 GM 칭호(원작 50216 "GM", GM专属称号)는 운영자 캐릭터용으로 남김 (사용자 요청 2026-11-30)
    GM_TITLE_ID = "50216"
    for r in read_csv(os.path.join(MASTER, "reputation.csv")):
        tid = r["id"]
        cn = r["source"] == "중국판"
        gm = tid == GM_TITLE_ID
        if cn and not gm:
            # 사용자 결정 2026-11-28 (S4): 중국판 전용 칭호는 전부 제거 — 2차 배포에도 넣지 않음 (28 문서 §9)
            dropped_cn += 1
            continue
        name = (kof.get((tid, "name")) or r["ko_name"]) if cn else r["ko_name"]
        explain = kof.get((tid, "explain"), "") if cn else kr_explain.get(tid, "")
        if not cn and tid not in kr_explain:
            errors.append(f"칭호 {tid}: 한국판 list_reputation 에 설명 없음")
        ab = []
        for part in r["ability"].split():
            k, v = part.split(":")
            ab.append(f"{int(k)}:{int(v)}")
        c, ref, lv, cnt = cond_of(explain)
        # GM 칭호는 운영용이라 1차부터 씀 (사용자 요청 2026-11-30) — 얻는 조건 없음(운영자가 DB 로 지급), 능력치는 원작 값 그대로
        phase = 1 if gm else (2 if cn else 1)
        if gm:
            c, ref, lv, cnt = "etc", 0, 0, 0
        titles.append((int(tid), name.strip(), phase, int(r["unique"] or 0), ";".join(ab), c, ref, lv, cnt, explain.replace("\n", " ")))

    if errors:
        print("오류 — 생성 안 함:\n  " + "\n  ".join(errors)); sys.exit(1)

    with open(os.path.join(DATA, "sets.csv"), "w", encoding="utf-8", newline="\n") as f:
        f.write("# 원작 세트 (master set.csv = 한국판 list_set.gml + 중국판). tools/data/gen_equip.py 로 생성 — 손으로 고치지 말 것. 근거 28-장비_능력치_평판_도감.md §4\n")
        f.write("# items = 세트 아이템 (공백) · bonus = 필요개수:옵션종류:값 (;) — 낀 개수 ≥ 필요개수 인 효과를 모두 더함(누적). 옵션 종류 1~14 = 28 문서 §2\n")
        f.write("id,name,items,bonus,phase\n")
        for s in sorted(sets):
            f.write(",".join([str(s[0]), cell(s[1]), s[2], s[3], str(s[4])]) + "\n")
    with open(os.path.join(DATA, "titles.csv"), "w", encoding="utf-8", newline="\n") as f:
        f.write("# 원작 명예칭호 (평판 reputation — master reputation.csv). tools/data/gen_equip.py 로 생성 — 손으로 고치지 말 것. 근거 28-장비_능력치_평판_도감.md §6\n")
        f.write(f"# 사용자 결정 2026-11-28 (S4): 중국판 전용 칭호 {dropped_cn}개는 전부 제거 (2차 배포에도 없음) — 한국판 list_reputation 출처(둘다 · 한국판)만. 예외: 50216 GM 칭호(운영자 지급 전용, 2026-11-30)\n")
        f.write("# ability = 옵션종류:값 (;) — 장착한 칭호만 능력치에 더함 · unique = 원작 서버 전체에 한 명 · explain = 원작 얻는 조건\n")
        f.write("# cond = dogam(cond_level 레벨에 요괴병기 cond_count 개 등록 — 서버가 스스로 검사) / mission(ref = 미션 번호 퍼펙트) / maze / pvp(리메이크 없음) / etc\n")
        f.write("id,name,phase,unique,ability,cond,ref,cond_level,cond_count,explain\n")
        for t in sorted(titles):
            f.write(",".join([str(t[0]), cell(t[1]), str(t[2]), str(t[3]), t[4], t[5], str(t[6]), str(t[7]), str(t[8]), cell(t[9])]) + "\n")
    p1 = sum(1 for t in titles if t[2] == 1)
    print(f"sets.csv: {len(sets)} (1차 {sum(1 for s in sets if s[4] == 1)}) · titles.csv: {len(titles)} (1차 {p1} · 2차 {len(titles) - p1}, 중국판 전용 {dropped_cn}개 제외) · "
          f"dogam 조건 {sum(1 for t in titles if t[5] == 'dogam')} · mission {sum(1 for t in titles if t[5] == 'mission')}")


if __name__ == "__main__":
    main()
