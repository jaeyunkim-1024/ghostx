"""원작 맵 판정(rangelist·keepoutlist)을 서버용 JSON 으로 내보낸다 (L2, 설계 06 "맵 충돌: 원본 XML 그대로, 안 A").

사용 (리포 루트에서):
    python -I tools/maps/export_map_walk.py 120            # 맵 하나
    python -I tools/maps/export_map_walk.py 120 121 128    # 여러 개
    python -I tools/maps/export_map_walk.py --all          # raw/Map 의 모든 map_*.xml

입력: <작업폴더>/02.Content/00.Blender/00.원본모델/raw/Map/map_<id>.xml (리포 밖, 원작 자료)
출력: data/maps/map_<id>_walk.json  (형식은 data/maps/README.md)
      exits[].route = 원작 출구 표지 (raw/interface/list_minimap_cfg.xml, export_map_routes.py 와 같은 자료) — 2026-11-28
여러 맵 일괄 (판정 + 출구 + z-fighting + 바닥 검사, 1차/2차 목록): tools/maps/map_batch.py

좌표는 **게임 좌표** (= Unity 월드 = 서버 x·z) 로 바꿔 쓴다: 원작 (x, y, z) → (−x, y, −z).
  원작 D3D 왼손 좌표 → glb 변환이 Z 를 뒤집고 glTFast 가 X 를 뒤집어 결과적으로 Y축 180° 회전.
  클라 메뉴 GhostX/Map/마을 조립 (Assets/_Project/Editor/MapAssembler.cs) 과 같은 규칙.
"""
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.normpath(os.path.join(HERE, "..", ".."))
OUT_DIR = os.path.join(REPO, "data", "maps")
KEEPOUT_BODY_LO = 0.1   # C4 2026-11-29: keepout 이 막는 몸 높이 구간 = 사각형 바닥 + 이 값 ~ + KEEPOUT_BODY_HI (추정)
KEEPOUT_BODY_HI = 1.6
KEEPOUT_OVERLAP = 0.1   # 이만큼 넘게 겹쳐야 그 사각형과 겹친 상자로 셈


def find_raw_map_dir():
    d = REPO
    while True:
        cand = os.path.join(d, "02.Content", "00.Blender", "00.원본모델", "raw", "Map")
        if os.path.isdir(cand):
            return cand
        parent = os.path.dirname(d)
        if parent == d:
            raise SystemExit("02.Content/00.Blender/00.원본모델/raw/Map 을 찾지 못함 (리포 위 폴더에서 찾음)")
        d = parent


def section(text, tag):
    m = re.search(rf"<{tag}>(.*?)</{tag}>", text, re.S)
    return m.group(1) if m else ""


def decode_exit(code):
    """출구 코드 해석 (추정이지만 route 표와 맞음: 쇼핑타운 120 의 2121/2128/2129 = 120→121·128·129, 4000 = 120→0 시티맵,
    화이트오로라 기지 121 의 2122/2123/2124/2127 = 루나의 방·의료실·연구소·전투교장, 보석상점·의류점의 1120 = 쇼핑타운으로).
    0 = 걷는 곳. 4000+맵 = 시티맵(지역 선택 화면), 2000+맵 = 문으로 그 맵, 1000+맵 = 걸어 나가 그 맵, 그 밖 = 그 맵 번호.
    2001 (→ 1번 맵 = 로비) 은 뜻을 모름."""
    if code == 0:
        return None
    if code >= 4000:
        return {"code": code, "kind": "city", "toMap": code - 4000}
    if code >= 2000:
        return {"code": code, "kind": "door", "toMap": code - 2000}
    if code >= 1000:
        return {"code": code, "kind": "walk", "toMap": code - 1000}
    return {"code": code, "kind": "edge", "toMap": code}


def r2(v):
    return round(v, 3) + 0.0   # -0.0 → 0.0


_CN_ROUTES = None


def _cn_route_fallback(map_id, ev, routes):
    """FIN-A 11-29: 한국판 route 표(routes)에 map_id 에서 나가는 route 가 하나도 없을 때만 중국판 list_minimap_cfg route 를 씀(표시 "cn": true).
    1차 게임 맵 중 해당 = 1001 코어칩 저장고(출구 1127 → 중국판 route 121 기지, 코드 끝자리 127 이 아님). 한국판 route 가 있는 맵은 그대로"""
    global _CN_ROUTES
    if any(k[0] == map_id for k in routes):
        return None
    if _CN_ROUTES is None:
        sys.path.insert(0, HERE)
        import export_map_routes as emr
        try:
            _CN_ROUTES = emr.route_index(emr.read_routes(emr.find_cfg(cn=True)))
        except SystemExit:
            _CN_ROUTES = {}
    r = _CN_ROUTES.get((map_id, ev))
    if not r:
        return None
    # 중국판 이름은 문자열 키(l_02192) → 같은 목적지로 가는 한국판 route 이름(화이트오로라 기지)
    name = next((v["name"] for v in routes.values() if v["toMap"] == r["toMap"]), r["name"])
    return dict(r, name=name, cn=True)


def _glb_dirs(xml_path):
    """변환 모델 폴더: 한국판 먼저 → 중국판 (모델은 맵 xml 판과 상관없이 KR 우선 — MapAssembler.FindSource(model) · zfight_lint.asset_path 와 같은 순서)"""
    raw = os.path.dirname(os.path.abspath(xml_path))            # …/<판>/raw/Map
    blender = os.path.dirname(os.path.dirname(os.path.dirname(raw)))
    return (os.path.join(blender, "00.원본모델", "glb", "Map"), os.path.join(blender, "02.중국판원본모델", "glb", "Map"))


def tpg_judge(xml_path, glb_dir):
    """QA-26 2026-11-29: 원작 tpglist 판정 개체 → 이동 판정 자료 (게임 좌표). 근거 = 중국판 hmzy.exe (같은 엔진):
    tpglist <info>개체키 종류</info> 읽기 0x557040 (종류 4 → 1, 종류 5 = 따로 목록) · 개체 월드 상자 0x5fe860 (모델 정점 × 변환의 최소 · 최대, 최소 y 는 cm 아래로 자름) ·
      종류 1·4 = 상자 윗면 ± 0.3 에 섬 (0x544f40 · 판 개체 0x547030 — 땅 받침 0x5587d0)
      종류 2 = 사다리 (잡기 0x5450f0 — 회전 y >> 13 = 0 · 2 · 6 방향, 오르기 0x415d20)
      종류 3 = 경사로 (0x544e00 — 상자 안이면 높이 = 상자 대각선: 회전 y == 0x4000 이면 z 축 아니면 x 축, 회전 z 부호로 높은 쪽)
    돌려줌: {"ladders": [...], "stands": [...], "slopes": [...]}
      ladders = 종류 2 전부 {key, name, min, max, rot}
      stands  = 종류 1·4 중 **원작 투명도 0 (안 보이는 판정 개체)** 만 {key, name, min, max} — 보이는 개체는 맵 조립 바닥 콜라이더(보이는 면)가 받침 (그래픽 = 리메이크)
      slopes  = 종류 3 전부 {key, name, min, max, axis, yAtMin, yAtMax} (yAtMin = 게임 좌표 그 축 최소 끝 높이)
    클라 MapAssembler.TpgJudge 와 같은 규칙 · 같은 값 (Shared WalkArea.Ladders · Stands · Slopes)"""
    sys.path.insert(0, HERE)
    import math
    import zfight_lint as zl
    text = open(xml_path, "rb").read().decode("ascii", "replace")
    objs = zl.parse_map(xml_path)
    out = {"ladders": [], "stands": [], "slopes": []}
    for m in re.finditer(r"<info>\s*(\d+)\s+(\d+)\s*</info>", section(text, "tpglist")):
        key, kind = int(m.group(1)), int(m.group(2))
        if kind == 4:
            kind = 1   # 0x5570a6
        if kind not in (1, 2, 3) or not (0 < key <= len(objs)):
            continue
        o = objs[key - 1]
        if kind == 1 and o["alpha"] > 0.001:
            continue
        b = zl.obj_bounds(o, glb_dir)
        if b is None:
            print(f"  오류: {os.path.basename(xml_path)} tpglist 개체 {key} {o['name']} 모델 없음 — 판정 개체 빠짐")
            continue
        gmin, gmax = b
        ymin = math.trunc(float(gmin[1]) * 100.0) / 100.0   # 0x5feb0a: 최소 y × 100 → 정수(0 쪽) → × 0.01
        e = {"key": key, "name": o["name"], "min": [r2(float(gmin[0])), r2(ymin), r2(float(gmin[2]))],
             "max": [r2(float(gmax[0])), r2(float(gmax[1])), r2(float(gmax[2]))]}
        ry, rz = int(round(float(o["rot"][1]))), int(round(float(o["rot"][2])))
        if kind == 2:
            e["rot"] = int(ry / 8192)   # 0x545162~0x54516e: cdq · and 0x1fff · sar 13 = 0 쪽으로 나눔
            out["ladders"].append(e)
        elif kind == 1:
            out["stands"].append(e)
        else:
            lo, hi = e["min"][1], e["max"][1]
            if ry == 0x4000:   # 원작 z 축: 원작 최소 z 끝 = minY, 최대 z 끝 = maxY, 회전 z > 0 이면 반대 (0x544ec0~0x544efc)
                y_omin, y_omax = (hi, lo) if rz > 0 else (lo, hi)
                e["axis"] = "z"
            else:              # 원작 x 축: 원작 최소 x 끝 = minY, 최대 x 끝 = maxY, 회전 z < 0 이면 반대 (0x544ea8~0x544eba)
                y_omin, y_omax = (hi, lo) if rz < 0 else (lo, hi)
                e["axis"] = "x"
            # 게임 좌표 = 원작 부호 반대 → 게임 최소 끝 = 원작 최대 끝
            e["yAtMin"], e["yAtMax"] = y_omax, y_omin
            out["slopes"].append(e)
    return out


def export(map_id, raw_dir, routes=None, write=True, quiet=False):
    """raw_dir = 폴더 하나 또는 앞에서부터 찾을 폴더 목록(한국판 → 중국판). routes = export_map_routes.route_index (있으면 exits[].route).
    write=False 면 파일을 쓰지 않고 결과만 돌려줌 (map_batch.py --no-write)"""
    path = None
    dirs = (raw_dir,) if isinstance(raw_dir, str) else tuple(raw_dir)
    sys.path.insert(0, HERE)
    from map_source import cn_xml_maps, find_map_xml   # 판 예외 data/maps/xml_source.csv (중국판 xml 먼저 쓰는 맵) — 단독 실행에서도 같은 판 (MAPUI 2026-11-28)
    if map_id in cn_xml_maps():
        cn = tuple(d.replace("00.원본모델", "02.중국판원본모델") for d in dirs if "00.원본모델" in d)
        dirs = cn + tuple(d for d in dirs if d not in cn)
    # 각 판 폴더에서 자기 xml → 없으면 map_<id % 1000>.xml (원작 exe 0x553290 — 미션 맵, C5 2026-11-29). json 이름 · mapId 는 게임 맵 id 그대로
    for d in dirs:
        path = find_map_xml(map_id, d)
        if path:
            break
    if path is None:
        print(f"  map_{map_id}.xml 없음 — 건너뜀")
        return None
    text = open(path, "rb").read().decode("cp949", errors="replace")

    rects, exits = [], []
    for m in re.finditer(r"<object>\s*(-?\d+)\s*:\s*([-\d.]+)\s+([-\d.]+)\s+([-\d.]+)\s+([-\d.]+)\s+([-\d.]+)\s*</object>",
                         section(text, "rangelist")):
        code = int(m.group(1))
        x0, x1, z0, z1, slope = (float(m.group(i)) for i in range(2, 7))
        g = {"x0": r2(-max(x0, x1)), "x1": r2(-min(x0, x1)), "z0": r2(-max(z0, z1)), "z1": r2(-min(z0, z1)),
             "slope": slope, "code": code}
        rects.append(g)
        e = decode_exit(code)
        if e:
            e.update({k: g[k] for k in ("x0", "x1", "z0", "z1")})
            e["center"] = [r2((g["x0"] + g["x1"]) / 2), r2((g["z0"] + g["z1"]) / 2)]
            if routes is not None:
                # 원작 출구 표지 (list_minimap_cfg.xml route, event = 코드 % 1000). 목적지는 route toMap 이 맞음 —
                # 코드 끝자리와 다른 출구 59건 (04-포털_맵_표지.md §1, 예 103 의 1102 → 101). route 가 없는 출구는 null
                e["route"] = routes.get((map_id, code % 1000))
                if e["route"] is None:   # FIN-A 11-29: 한국판 표에 이 맵 route 가 하나도 없으면 중국판 route (같은 엔진 · 같은 개발사 — 1001 의 1127 → 121)
                    e["route"] = _cn_route_fallback(map_id, code % 1000, routes)
            exits.append(e)

    keepouts = []
    # QA-T 2026-11-29: 원작 상자 그대로(자르지 않음) — 내 캐릭터 이동 높이 판정용 (WalkArea.IsWalkable(x, z, feetY) · Keepouts3D, 원작 0x68adc0:
    # 발 높이가 상자 MinY − 0.8 ~ MaxY − 0.3 일 때만 벽 → 턱은 점프로 올라서고 위층 상자 위는 걸음). 아래 "keepouts" (평면 판정용 잘린 상자)는 그대로
    keepouts3d = []
    for m in re.finditer(r"<info>\s*([^:<]+):([^<]+)</info>", section(text, "keepoutlist")):
        a = [float(v) for v in m.group(1).split()]
        b = [float(v) for v in m.group(2).split()]
        ga = [-a[0], a[1], -a[2]]
        gb = [-b[0], b[1], -b[2]]
        k = {"min": [r2(min(ga[i], gb[i])) for i in range(3)], "max": [r2(max(ga[i], gb[i])) for i in range(3)]}
        keepouts3d.append(k)
        # C4 2026-11-29: 원작 keepout 은 3D 상자 — 겹친 걷는 사각형 바닥(rangelist 마지막 값)에 선 캐릭터 몸 높이(+0.1 ~ +1.6m, 추정)와
        # 높이가 안 겹치는 상자(천장 판 · 문 위 상자 · 바닥 밑 판)는 막지 않음. 근거: 190 극장복도는 y 5.99~6.03 천장 판이 맵 전체를 덮어
        # xz 로만 막으면 원작에서도 못 걸었을 것 (198 · 150198 도 바닥 밑 판 y −1.14~0 이 전체를 덮음). 사각형과 안 겹치는 상자는 그대로 둠
        e = KEEPOUT_OVERLAP   # 사각형 끝에 몇 cm 걸친 상자(198 높은 단 밑 덩어리가 바닥 0 사각형에 3cm)는 겹침으로 안 셈
        ov = [r for r in rects if not (r["x1"] < k["min"][0] + e or r["x0"] > k["max"][0] - e or r["z1"] < k["min"][2] + e or r["z0"] > k["max"][2] - e)]
        if not ov:
            keepouts.append(k)
            continue
        # 몸 높이와 겹치는 사각형 안쪽만 잘라서 남김 (2D 판정이라 상자 통째면 높은 단 밑 덩어리가 그 단 위까지 막음 — 198)
        for r in ov:
            if k["max"][1] > r["slope"] + KEEPOUT_BODY_LO and k["min"][1] < r["slope"] + KEEPOUT_BODY_HI:
                c = {"min": [max(k["min"][0], r["x0"]), k["min"][1], max(k["min"][2], r["z0"])],
                     "max": [min(k["max"][0], r["x1"]), k["max"][1], min(k["max"][2], r["z1"])]}
                if c not in keepouts:
                    keepouts.append(c)

    cam = [m.group(1).strip() for m in re.finditer(r"<info>(.*?)</info>", section(text, "caminfo"))]
    bg = re.search(r"<color>\s*(-?\d+)", section(text, "bgcolor"))
    bg_hex = None
    if bg:
        v = int(bg.group(1)) & 0xFFFFFFFF
        bg_hex = "#%06X" % (v & 0xFFFFFF)

    # QA-26: 원작 tpglist 판정 개체 (사다리 · 숨은 판정 상자 · 경사로) — 모델 정점이 필요해 변환 모델 폴더(glb)를 찾음
    tj = tpg_judge(path, _glb_dirs(path))

    walk = [r for r in rects]
    xs = [r["x0"] for r in walk] + [r["x1"] for r in walk]
    zs = [r["z0"] for r in walk] + [r["z1"] for r in walk]
    out = {
        "mapId": map_id,
        "source": ("중국판 " if "02.중국판원본모델" in path else "") + f"raw/Map/{os.path.basename(path)}",
        "coordinates": "game (Unity world = server x,z) = original (-x, y, -z)",
        "rule": "walkable = inside any rect (code 0 or exit) AND not inside any keepout box (x,z). keepout meaning is estimated (stairs/steps)",
        "bounds": {"x0": min(xs), "x1": max(xs), "z0": min(zs), "z1": max(zs)} if walk else None,
        "rects": rects,
        "exits": exits,
        "keepouts": keepouts,
        "keepouts3d": keepouts3d,
        "ladders": tj["ladders"],
        "stands": tj["stands"],
        "slopes": tj["slopes"],
        "camInfoRaw": cam,
        "bgColor": bg_hex,
    }
    if not write:
        return out
    os.makedirs(OUT_DIR, exist_ok=True)
    dst = os.path.join(OUT_DIR, f"map_{map_id}_walk.json")
    with open(dst, "w", encoding="utf-8", newline="\n") as f:
        json.dump(out, f, ensure_ascii=False, indent=1)
        f.write("\n")
    if not quiet:
        print(f"  map_{map_id}: 사각형 {len(rects)} (출구 {len(exits)}) · keepout {len(keepouts)} → {os.path.relpath(dst, REPO)}")
    return out


def main(argv):
    raw = find_raw_map_dir()
    if not argv or argv == ["--help"]:
        print(__doc__)
        return 1
    if argv == ["--all"]:
        ids = sorted(int(m.group(1)) for f in os.listdir(raw) for m in [re.match(r"map_(\d+)\.xml$", f)] if m)
    else:
        ids = [int(a) for a in argv]
    sys.path.insert(0, HERE)
    import export_map_routes as emr   # 출구 표지 (route) — exits[].route
    routes = emr.route_index(emr.read_routes(emr.find_cfg()))
    for i in ids:
        export(i, raw, routes)
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
