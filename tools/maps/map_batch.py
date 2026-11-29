"""맵 일괄 처리 — 판정 json 내보내기 · 출구 연결 검사 · z-fighting 린트 · 바닥 검사를 여러 맵에 한 번에 (공통-6, 2026-11-28 MAPTOOL).

사용 (리포 루트 03.Dev/ghostx 에서. numpy·Pillow 필요 — zfight_lint.py 와 같이 사용자 site-packages 를 쓰므로 -I 없이):
    python tools/maps/map_batch.py 120 121 10010004          # 고른 맵
    python tools/maps/map_batch.py --range 10010001 10010010  # 번호 구간 (원작 xml 이 있는 번호만, 양 끝 포함)
    python tools/maps/map_batch.py --mission 1001             # 미션 맵 = 맵 번호 // 10000 == 미션 번호 (10010004 = 1001 × 10000 + 4)
    python tools/maps/map_batch.py --all-kr                   # 1차 = master/map_xml.csv 출처 "둘다"·"한국판" (244)
    python tools/maps/map_batch.py --all-cn                   # 2차 = 출처 "중국판" (136)
    python tools/maps/map_batch.py --game                     # data/maps.csv 에 들어간 맵 (지금 게임 맵)
옵션:
    --steps walk,exits,zfight,floor   돌릴 단계 (기본 전부). walk = 판정 json, exits = 출구 연결, zfight = 분리 후 겹침, floor = 바닥 높이
    --no-write     판정 json 을 쓰지 않음 (검사만)
    --jobs N       동시에 돌릴 프로세스 수 (기본 CPU 수 − 2, 최대 12)
    --csv PATH     맵별 결과 표를 csv 로 저장 (예 data/maps/check_1차.csv)
    --quiet        맵별 줄은 실패·경고만 (요약은 항상)
    --detail       경고 난 출구 하나하나 (코드→목적지(이름) 사유)
종료 코드: 0 = 실패 없음 (경고는 통과로 셈), 1 = 실패 있음, 2 = 입력 오류.

맵 하나에서 하는 일 (모두 기존 도구 함수를 그대로 부름 — 규칙이 갈라지지 않게):
  1. 원작 파일 확인: xml 은 한국판 raw/Map 먼저, 없으면 중국판. 모델(glb)·판 그림(png)도 한국판 먼저 → 없으면 중국판 (KR 우선 규칙,
     MapAssembler 일괄 조립과 같은 순서). master/map_xml.csv model_available 이 N·부분이면 **실패** (몰래 건너뛰지 않음).
  2. walk: export_map_walk.export → data/maps/map_<id>_walk.json (exits[].route = 원작 출구 표지). 걷는 사각형 0 = 실패.
     data/maps.csv 는 건드리지 않는다 — 서버는 maps.csv 에 있는 맵에만 룸을 만들므로 json 이 늘어도 게임 동작은 같다.
  3. exits: 출구 사각형(rangelist 코드 ≠ 0) ↔ 원작 route(list_minimap_cfg.xml, event = 코드 % 1000) ↔ 목적지 맵.
     목적지 = route toMap (없으면 코드 끝자리). 경고만 냄 (원작 자료 그대로라 막지 않음):
       대상 맵 없음 (xml 이 한국판·중국판 어디에도 없음, 0 = 시티맵 제외) · 2차 맵으로 이어짐 (1차 맵 → 중국판 전용 맵) ·
       돌아오는 출구 없음 (도착 자리 = 돌아가는 출구 가운데라 서버가 입장 위치로 대신함) · route 없는 출구 (표지·이름 없음) ·
       표지만 있는 출구 (route 는 있는데 사각형 없음) · 코드≠route 목적지 (서버 WalkArea.ExitTarget 은 코드로 정함 → 맵 넣을 때 확인)
  4. zfight: zfight_lint.lint_map(fixed=True) — MapAssembler 와 같은 분리 뒤 남은 겹침 > 0 = 실패.
  5. floor: floor_check.measure_map — 서는 높이와 보이는 바닥 차이 > 2mm 점, 바닥 콜라이더 없는 점 > 0 = 실패.
"""
import contextlib
import csv
import io
import os
import re
import sys
import time
import traceback
from concurrent.futures import ProcessPoolExecutor, as_completed

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.normpath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, HERE)

try:
    sys.stdout.reconfigure(encoding="utf-8")
except Exception:
    pass

STEPS_ALL = ("walk", "exits", "zfight", "floor")


# ------------------------------------------------------------------ 경로·목록

def find_content():
    d = REPO
    while True:
        c = os.path.join(d, "02.Content")
        if os.path.isdir(os.path.join(c, "00.Blender", "00.원본모델", "raw", "Map")):
            return c
        p = os.path.dirname(d)
        if p == d:
            print("오류: 02.Content/00.Blender/00.원본모델/raw/Map 을 찾지 못함 (리포 위 폴더에서 찾음)")
            raise SystemExit(2)
        d = p


def dirs():
    c = find_content()
    kr = os.path.join(c, "00.Blender", "00.원본모델")
    cn = os.path.join(c, "00.Blender", "02.중국판원본모델")
    return {
        "raw": (os.path.join(kr, "raw", "Map"), os.path.join(cn, "raw", "Map")),
        "glb": (os.path.join(kr, "glb", "Map"), os.path.join(cn, "glb", "Map")),
        "master": os.path.join(c, "02.중국판_컨텐츠", "master"),
    }


def xml_ids(raw_dir):
    return {int(m.group(1)) for f in os.listdir(raw_dir) if (m := re.match(r"map_(\d+)\.xml$", f))}


def mission_map_ids(n):
    """data/mission_maps.csv 의 미션 n 맵 번호 (자기 xml 이 없는 미션 맵 포함)"""
    out = set()
    with open(os.path.join(REPO, "data", "mission_maps.csv"), encoding="utf-8") as f:
        for line in f:
            c = line.split(",")
            if not line.startswith("#") and len(c) > 2 and c[0].isdigit() and int(c[0]) == n and c[2].isdigit():
                out.add(int(c[2]))
    return out


def read_master(master):
    """map_xml.csv → {id: row}, map_minimap.csv → {id: 이름}"""
    meta = {}
    with open(os.path.join(master, "map_xml.csv"), encoding="utf-8-sig") as f:
        for r in csv.DictReader(f):
            meta[int(r["map_id"])] = r
    names = {}
    with open(os.path.join(master, "map_minimap.csv"), encoding="utf-8-sig") as f:
        rows = list(csv.DictReader(f))
    for r in rows:   # 같은 번호의 미니맵 이름이 먼저, 없으면 그 xml 을 쓰는 미니맵 이름
        if r["id"].isdigit():
            names.setdefault(int(r["id"]), r["ko_name"].strip())
    for r in rows:
        if r["map_xml_id"].isdigit():
            names.setdefault(int(r["map_xml_id"]), r["ko_name"].strip())
    return meta, names


def phase_of(row):
    if row is None:
        return "?"
    return "2차" if row["source"] == "중국판" else "1차"


def game_map_ids():
    ids = []
    with open(os.path.join(REPO, "data", "maps.csv"), encoding="utf-8") as f:
        for line in f:
            if line.startswith("#") or line.startswith("id,") or not line.strip():
                continue
            ids.append(int(line.split(",")[0]))
    return ids


# ------------------------------------------------------------------ 맵 하나 (작업 프로세스)

def run_map(mid, steps, write, D):
    import export_map_walk as emw
    import export_map_routes as emr
    import zfight_lint as zl
    import floor_check as fc

    res = {"map": mid, "fail": [], "warn": [], "out": ""}
    buf = io.StringIO()
    t0 = time.time()
    try:
        with contextlib.redirect_stdout(buf):
            xp = zl.asset_path(D["raw"], f"map_{mid}.xml")
            if xp is None:
                res["fail"].append("xml 없음")
                return res
            cn_xml = os.path.dirname(xp) == D["raw"][1]
            res["xml"] = "중국판" if cn_xml else "한국판"
            res["xml_id"] = int(re.search(r"map_(\d+)\.xml$", xp).group(1))   # 미션 맵 = 자기 xml 없으면 id % 1000 (C5)

            # 1. 원작 파일
            objs = zl.parse_map(xp)
            res["objects"] = len(objs)
            miss_glb, miss_png, miss_hidden, cn_fill = set(), set(), set(), set()
            for o in objs:
                f = o["name"] + (".png" if o["sprite"] else ".glb")
                p = zl.asset_path(D["raw"] if o["sprite"] else D["glb"], f)
                if p is None:
                    (miss_hidden if o["alpha"] <= 0.001 else (miss_png if o["sprite"] else miss_glb)).add(f)
                elif not cn_xml and p.startswith(D["raw"][1] if o["sprite"] else D["glb"][1]):
                    cn_fill.add(f)
            res.update(missing_glb=len(miss_glb), missing_png=len(miss_png), cn_filled=len(cn_fill))
            if miss_glb:
                res["fail"].append("모델 파일 없음")
                res["missing_list"] = sorted(miss_glb | miss_png)
            if miss_png:
                res["fail"].append("판 그림 없음")
                res["missing_list"] = sorted(miss_glb | miss_png)
            if miss_hidden:
                res["warn"].append("투명 개체 파일 없음")
            if cn_fill:
                res["warn"].append("중국판 파일로 채움")

            # 2. 판정 json
            routes = emr.route_index(emr.read_routes(emr.find_cfg(cn=cn_xml)))
            out = emw.export(mid, (xp and os.path.dirname(xp),), routes, write=write and "walk" in steps, quiet=True)
            res["rects"] = len(out["rects"])
            res["exits"] = [(e["code"], e["toMap"], e.get("route")) for e in out["exits"]]
            res["keepouts"] = len(out["keepouts"])
            if not out["rects"]:
                res["fail"].append("걷는 사각형 0")

            # 4. z-fighting (분리 후)
            if "zfight" in steps:
                z = zl.lint_map(mid, D["raw"], D["glb"], True, False)
                res.update(z_tris=z["tris"], z_before=z["before"], z_after=z["after"], z_obj=z["moved_obj"], z_tri=z["moved_tri"])
                if z["after"] > 0:
                    res["fail"].append("z-fighting 남음")
                    res["z_groups"] = [f"{a[0]:03d}_{a[1]}↔{b[0]:03d}_{b[1]} {k} {v[0]}쌍"
                                       for (a, b, k), v in sorted(z["groups"].items(), key=lambda kv: -kv[1][1])[:5]]

            # 5. 바닥
            if "floor" in steps:
                m = fc.measure_map(mid, D["raw"], D["glb"])
                res.update(f_pts=m["pts"], f_nocol=m["no_col"], f_bad=m["bad"], f_max=max(abs(m["min"]), abs(m["max"])) * 1000,
                           f_lowered=len(m["lowered"]))
                if m["bad"] > 0:
                    res["fail"].append("바닥 차이 > 2mm")
                    res["f_worst"] = [f"{nm}{'(' + nc + ')' if nc else ''} {w[1] * 1000:+.0f}mm@{w[2]}"
                                      for (nm, nc), w in sorted(m["worst"].items(), key=lambda kv: -abs(kv[1][1]))[:3] if abs(w[1]) > fc.TOL]
                if m["no_col"] > 0:
                    res["fail"].append("바닥 콜라이더 없음")
    except Exception as e:   # 검사 오류는 실패로 (몰래 통과 금지)
        res["fail"].append("검사 오류")
        res["error"] = f"{type(e).__name__}: {e} @ {traceback.extract_tb(e.__traceback__)[-1].lineno}"
    finally:
        res["out"] = buf.getvalue()
        res["sec"] = time.time() - t0
    if "오류" in res["out"]:
        res["warn"].append("xml 개체키 오류")
    return res


# ------------------------------------------------------------------ 출구 연결 (메인 프로세스 — 모든 맵 출구 표가 필요)

def exit_codes_all(D):
    """모든 원작 xml (한국판 먼저, 없으면 중국판) → {맵: [출구 코드]}"""
    import zfight_lint as zl
    out = {}
    for i, rd in enumerate(D["raw"]):
        for mid in xml_ids(rd):
            if mid in out:
                continue
            rects, _ = zl.walk_rects(os.path.join(rd, f"map_{mid}.xml"))
            out[mid] = [r[0] for r in rects if r[0] != 0]
    return out


def code_target(code):
    return code - 4000 if code >= 4000 else code - 2000 if code >= 2000 else code - 1000 if code >= 1000 else code


def mission_rule_exits():
    """data/mission_maps.csv rule_exits → {맵: {event: 목적지}} — route 없는 미션 출구를 규칙으로 정한 것
    (본편 = 미션×10000 + 원래 맵 접두 규칙 · 미궁 = seq 다음 방, tools/data/gen_missions.py — C2 2026-11-29)"""
    out = {}
    p = os.path.join(REPO, "data", "mission_maps.csv")
    if not os.path.isfile(p):
        return out
    with open(p, encoding="utf-8") as f:
        for r in csv.DictReader(line for line in f if not line.startswith("#")):
            rule = {int(e) for e in (r.get("rule_exits") or "").split(";") if e.strip()}
            ex = dict((int(a), int(b)) for a, b in (x.split(":") for x in (r.get("exits") or "").split(";") if x))
            if rule:
                out[int(r["map_id"])] = {e: ex[e] for e in rule if e in ex}
    return out


def check_exits(res, codes, routes_kr, routes_cn, cn_only, phase, rule_ex=None):
    mid = res["map"]
    routes = routes_cn if res.get("xml") == "중국판" else routes_kr
    rule_ex = rule_ex or {}

    def target(m, code):
        r = routes.get((m, code % 1000)) if m == mid else (routes_cn if m in cn_only else routes_kr).get((m, code % 1000))
        if r is None and code % 1000 in rule_ex.get(m, {}):
            return rule_ex[m][code % 1000]
        return r["toMap"] if r else code_target(code)

    no_route = no_target = to_cn = no_back = diff = by_rule = 0
    detail = []
    for code, to_code, route in res.get("exits", []):
        to = route["toMap"] if route else to_code
        tag = f"{code}→{to}" + (f"({route['name']})" if route else "")
        if route is None and code % 1000 in rule_ex.get(mid, {}):
            # 미션 출구 규칙 (route 없음 → 같은 미션 방) — 경고 아님
            to = rule_ex[mid][code % 1000]
            by_rule += 1
            tag = f"{code}→{to}"
            detail.append(f"{tag} 미션 규칙 출구")
        elif route is None:
            no_route += 1
            detail.append(f"{tag} route 없음")
        elif route["toMap"] != to_code:
            diff += 1
            detail.append(f"{tag} 코드 목적지 {to_code}")
        if to == 0:
            continue
        # 대상 맵 출구 = 그 맵 xml, 자기 xml 이 없는 미션 맵이면 map_<id % 1000>.xml 의 출구 (원작 exe 0x553290 — C5 2026-11-29)
        to_codes = codes.get(to) if to in codes else (codes.get(to % 1000) if to >= 1000 and to % 1000 else None)
        if to_codes is None:
            no_target += 1
            detail.append(f"{tag} 대상 맵 없음")
            continue
        if phase == "1차" and to in cn_only:
            to_cn += 1
            detail.append(f"{tag} 2차 맵")
        if not any(target(to, c) == mid for c in to_codes):
            no_back += 1
            detail.append(f"{tag} 돌아오는 출구 없음")
    evs = {c % 1000 for c, _, _ in res.get("exits", [])}
    signs = [(ev, r) for (m, ev), r in routes.items() if m == mid and ev not in evs]
    sign_only = len(signs)
    detail += [f"표지만 event {ev}→{r['toMap']}({r['name']})" for ev, r in signs]
    res["x_detail"] = detail
    res.update(x_count=len(res.get("exits", [])), x_noroute=no_route, x_notarget=no_target, x_tocn=to_cn, x_noback=no_back,
               x_diff=diff, x_signonly=sign_only, x_rule=by_rule)
    for n, w in ((no_target, "출구 대상 맵 없음"), (to_cn, "2차 맵으로 이어짐"), (no_back, "돌아오는 출구 없음"),
                 (no_route, "route 없는 출구"), (sign_only, "표지만 있는 출구"), (diff, "코드≠route 목적지")):
        if n:
            res["warn"].append(w)


# ------------------------------------------------------------------ 실행

def parse_args(argv, D, meta):
    opts = {"steps": list(STEPS_ALL), "write": True, "jobs": max(1, min(12, (os.cpu_count() or 4) - 2)), "csv": None, "quiet": False, "detail": False}
    ids, i = [], 0
    kr, cn = xml_ids(D["raw"][0]), xml_ids(D["raw"][1])
    every = kr | cn
    while i < len(argv):
        a = argv[i]
        if a == "--range":
            lo, hi = int(argv[i + 1]), int(argv[i + 2])
            ids += sorted(m for m in every if lo <= m <= hi)
            i += 3
            continue
        if a == "--mission":
            n = int(argv[i + 1])
            # 자기 xml 이 없는 미션 맵(map_<id % 1000>.xml 을 씀)도 포함 — data/mission_maps.csv 의 그 미션 맵 (C5 2026-11-29)
            ids += sorted({m for m in every if m >= 10000 and m // 10000 == n} | mission_map_ids(n))
            i += 2
            continue
        if a in ("--steps", "--jobs", "--csv"):
            v = argv[i + 1]
            if a == "--steps":
                opts["steps"] = [s.strip() for s in v.split(",") if s.strip()]
                bad = [s for s in opts["steps"] if s not in STEPS_ALL]
                if bad:
                    print(f"오류: 모르는 단계 {bad} (가능: {','.join(STEPS_ALL)})")
                    raise SystemExit(2)
            elif a == "--jobs":
                opts["jobs"] = max(1, int(v))
            else:
                opts["csv"] = v
            i += 2
            continue
        if a == "--all-kr":
            ids += sorted(m for m, r in meta.items() if r["source"] in ("둘다", "한국판"))
        elif a == "--all-cn":
            ids += sorted(m for m, r in meta.items() if r["source"] == "중국판")
        elif a == "--game":
            ids += game_map_ids()
        elif a == "--no-write":
            opts["write"] = False
        elif a == "--quiet":
            opts["quiet"] = True
        elif a == "--detail":
            opts["detail"] = True
        elif a.isdigit():
            ids.append(int(a))
        else:
            print(f"오류: 모르는 인자 {a}\n{__doc__}")
            raise SystemExit(2)
        i += 1
    seen = set()
    ids = [m for m in ids if not (m in seen or seen.add(m))]
    return ids, opts


def main(argv):
    if not argv or argv[0] in ("-h", "--help"):
        print(__doc__)
        return 2
    D = dirs()
    meta, names = read_master(D["master"])
    ids, opts = parse_args(argv, D, meta)
    if not ids:
        print("오류: 맵 목록이 비었음 (번호·--range·--mission·--all-kr·--all-cn·--game)")
        return 2
    import export_map_routes as emr
    codes = exit_codes_all(D)
    routes_kr = emr.route_index(emr.read_routes(emr.find_cfg()))
    routes_cn = emr.route_index(emr.read_routes(emr.find_cfg(cn=True)))
    cn_only = {m for m, r in meta.items() if r["source"] == "중국판"}
    rule_ex = mission_rule_exits()   # 미션 출구 규칙 (C2 2026-11-29)

    t0 = time.time()
    print(f"맵 일괄 처리: {len(ids)}개 · 단계 {','.join(opts['steps'])} · 판정 json {'씀' if opts['write'] and 'walk' in opts['steps'] else '안 씀'} · 프로세스 {opts['jobs']}")
    results = {}
    with ProcessPoolExecutor(max_workers=min(opts["jobs"], len(ids))) as ex:
        futs = {ex.submit(run_map, m, opts["steps"], opts["write"], D): m for m in ids}
        for k, f in enumerate(as_completed(futs), 1):
            r = f.result()
            results[r["map"]] = r
            if k % 20 == 0 or k == len(ids):
                print(f"  … {k}/{len(ids)} ({time.time() - t0:.0f}초)", flush=True)

    rows = []
    for mid in ids:
        r = results[mid]
        # 자기 xml 이 없어 map_<id % 1000>.xml 을 쓴 미션 맵은 그 xml 의 master 행 (원작 exe 0x553290 — C5 2026-11-29)
        row = meta.get(mid) or (meta.get(r["xml_id"]) if r.get("xml_id") else None)
        ph = phase_of(row)
        if row is None:
            r["warn"].append("master 표에 없음")
        elif row["model_available"] == "N" and row.get("smd_objects") == "0":
            r["warn"].append("판 그림만 있는 맵(master smd 0)")   # 던전 「미궁」 보스 방 map_904 (C4 2026-11-29) — 그림 파일은 1. 원작 파일 단계가 확인
        elif row["model_available"] == "N":
            r["fail"].insert(0, "master 모델 없음(N)")
        elif row["model_available"] != "Y":
            r["fail"].insert(0, f"master 모델 일부({row['model_available']} {row['glb_found']}/{row['smd_objects']})")
        if "exits" in opts["steps"] and "xml" in r:
            check_exits(r, codes, routes_kr, routes_cn, cn_only, ph, rule_ex)
        r["phase"], r["name"] = ph, names.get(mid, "")
        r["status"] = "실패" if r["fail"] else ("경고" if r["warn"] else "통과")
        rows.append(r)

    # 맵별 표
    print()
    print(f"{'맵':>9}  {'이름':<14} {'차수':<3} {'결과':<3} 사유")
    for r in rows:
        if opts["quiet"] and r["status"] == "통과":
            continue
        why = " · ".join(r["fail"])
        if r["warn"]:
            why += (" | " if why else "") + "경고: " + " · ".join(r["warn"])
        extra = []
        if "error" in r:
            extra.append(r["error"])
        if r.get("missing_list"):
            extra.append("없는 파일 " + ", ".join(r["missing_list"][:6]) + (f" 외 {len(r['missing_list']) - 6}" if len(r["missing_list"]) > 6 else ""))
        if r.get("z_groups"):
            extra.append("남은 겹침 " + "; ".join(r["z_groups"]))
        if r.get("f_worst"):
            extra.append("바닥 " + "; ".join(r["f_worst"]))
        if r.get("f_nocol"):
            extra.append(f"콜라이더 없는 점 {r['f_nocol']}/{r['f_pts']}")
        if opts["detail"] and r.get("x_detail"):
            extra.append("출구 " + "; ".join(r["x_detail"]))
        print(f"{r['map']:>9}  {r['name'][:14]:<14} {r['phase']:<3} {r['status']:<3} {why}" + ("".join(f"\n{'':>14}{x}" for x in extra)))

    # 요약
    from collections import Counter
    st = Counter(r["status"] for r in rows)
    fc_ = Counter(w.split("(")[0] for r in rows for w in r["fail"])
    wc = Counter(w for r in rows for w in r["warn"])
    print()
    print(f"요약: 맵 {len(rows)} · 통과 {st['통과']} · 경고만 {st['경고']} · 실패 {st['실패']} ({time.time() - t0:.0f}초)")
    if fc_:
        print("  실패 사유 (맵 수, 한 맵에 여러 사유 가능): " + " · ".join(f"{k} {v}" for k, v in fc_.most_common()))
    if wc:
        print("  경고 사유 (맵 수): " + " · ".join(f"{k} {v}" for k, v in wc.most_common()))
    if "exits" in opts["steps"]:
        tot = Counter()
        for r in rows:
            for k in ("x_count", "x_noroute", "x_notarget", "x_tocn", "x_noback", "x_diff", "x_signonly", "x_rule"):
                tot[k] += r.get(k, 0)
        print(f"  출구 {tot['x_count']}개: 미션 규칙 출구 {tot['x_rule']} · route 없음 {tot['x_noroute']} · 대상 맵 없음 {tot['x_notarget']} · 2차 맵으로 {tot['x_tocn']} · "
              f"돌아오는 출구 없음 {tot['x_noback']} · 코드≠route 목적지 {tot['x_diff']} · 표지만 {tot['x_signonly']}")

    if opts["csv"]:
        cols = ["map", "name", "phase", "xml", "status", "fail", "warn", "objects", "missing_glb", "missing_png", "cn_filled",
                "rects", "keepouts", "x_count", "x_noroute", "x_notarget", "x_tocn", "x_noback", "x_diff", "x_signonly",
                "z_tris", "z_before", "z_after", "z_obj", "z_tri", "f_pts", "f_nocol", "f_bad", "f_max", "f_lowered", "error"]
        path = opts["csv"] if os.path.isabs(opts["csv"]) else os.path.join(REPO, opts["csv"])
        with open(path, "w", encoding="utf-8", newline="\n") as f:
            f.write("# tools/maps/map_batch.py 결과 — 손으로 고치지 말 것. status 실패/경고/통과, fail·warn = 사유 (형식: data/maps/README.md \"일괄 처리\")\n")
            w = csv.writer(f, lineterminator="\n")
            w.writerow(cols)
            for r in rows:
                v = dict(r, fail=" · ".join(r["fail"]), warn=" · ".join(r["warn"]))
                if isinstance(v.get("f_max"), float):
                    v["f_max"] = f"{v['f_max']:.1f}"
                w.writerow([v.get(c, "") for c in cols])
        print(f"  결과 표 → {os.path.relpath(path, REPO)}")
    return 1 if st["실패"] else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
