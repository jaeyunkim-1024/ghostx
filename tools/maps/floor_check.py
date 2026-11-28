"""바닥 높이 검사 — 캐릭터·몬스터가 서는 높이(클라 GroundHeight)와 실제로 보이는 바닥 면이 같은지 잰다 (2026-11-27 던전 발 잠김).

사용 (리포 루트 03.Dev/ghostx 에서, numpy·Pillow 필요 — zfight_lint.py 와 같이 -I 없이):
    python tools/maps/floor_check.py                     # 게임에 들어간 맵 (120 121 124 128 129 10010004)
    python tools/maps/floor_check.py 10010004 --detail   # 개체별 최대 차이
    python tools/maps/floor_check.py --old               # 2026-11-27 고치기 전 조립 규칙(개체키 0부터·판 스프라이트 바닥 없음·걷는 곳 윗면 판정 없음)
    python tools/maps/floor_check.py --at 10010004 77 -2 # 그 점 위아래 모든 면
종료 코드: 0 = 모든 걷는 칸에서 차이 ≤ 2mm, 1 = 차이 있음, 2 = 입력 오류.

계산 (MapAssembler 조립 결과와 같은 변환·판정 — zfight_lint.py 의 parse_map·prepare·obj_matrix·load_glb 를 그대로 씀):
  - 원작 rangelist 의 걷는 사각형(코드 0·출구) 안을 0.5m 간격으로 찍고 (keepout 상자 안은 뺌), 점마다 위에서 아래로 본다.
  - 서는 높이 = 바닥 콜라이더 중 위를 보는 면(레이는 앞면만 맞음)의 가장 위 (원작 바닥 높이 + GroundHeight.StepUp 1.2m 이하).
    콜라이더 = IsFloor 메시 전체 · 바닥 판 스프라이트 · 걷는 곳 윗면 판정 메시 (MapAssembler.AddWalkGroundColliders). 없으면 원작 바닥 높이.
  - 보이는 바닥 = 위를 보는 불투명 면(메시·바닥 판) 중 서는 높이 ±0.5m 안에서 가장 위. 반투명 판(알파 < 1)·film 층은 따로 표시.
  - 차이(보이는 바닥 − 서는 높이) 가 2mm 넘으면 결함: + = 발이 묻힘, − = 떠 있음.
    (CharacterView.GroundFeetLate 가 밑창을 서는 높이 + 3mm 에 맞추므로 0~2mm 은 정상)
"""
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import zfight_lint as zl  # noqa: E402

try:
    sys.stdout.reconfigure(encoding="utf-8")
except Exception:
    pass

GAME_MAPS = [120, 121, 122, 124, 128, 129, 10010001, 10010002, 10010003, 10010004]   # 122 루나의 방 · 미궁 방 10010001~3 (2026-11-28 MAPUI)
WALK_FLOOR_BAND = 0.15   # MapAssembler.WalkFloorBand
UP_NORMAL_Y = 0.7        # MapAssembler.UpNormalY
RECT_MARGIN = 0.1        # MapAssembler.WalkRectMargin
GROUND_STEP_UP = 1.2     # GroundHeight.StepUp
TOL = 0.002
STEP = 0.5
NEAR = 0.5
OLD = False


def in_rects(rects, keeps, x, z):
    fl = None
    for r in rects:
        if r[1] <= x <= r[2] and r[3] <= z <= r[4]:
            fl = r[5] if fl is None else max(fl, r[5])
    if fl is None:
        return None
    for k in keeps:
        if k[0] <= x <= k[1] and k[2] <= z <= k[3]:
            return None
    return fl


def tri_rect_floors(rects, keeps, tri):
    """MapAssembler.TriRectFloors: 삼각형 xz 범위와 겹치는 걷는 사각형들의 원작 바닥 높이 목록 (keepout 상자 안에 다 들면 빈 목록)"""
    x0, x1 = tri[:, 0].min() - RECT_MARGIN, tri[:, 0].max() + RECT_MARGIN
    z0, z1 = tri[:, 2].min() - RECT_MARGIN, tri[:, 2].max() + RECT_MARGIN
    fls = [r[5] for r in rects if not (r[2] < x0 or r[1] > x1 or r[4] < z0 or r[3] > z1)]
    for k in keeps:
        if k[0] <= x0 and x1 <= k[1] and k[2] <= z0 and z1 <= k[3]:
            return []
    return fls


def walk_tri(rects, keeps, tri):
    """MapAssembler.WalkTri → (콜라이더에 넣음, 바닥 높이에 닿음).
    넣음 = 가장 낮은 꼭짓점 ≥ 겹친 사각형 최저 바닥 − 띠, 가장 높은 꼭짓점 ≤ 최고 바닥 + 턱 한도.
    닿음 = 가장 낮거나 높은 꼭짓점이 어느 사각형 바닥 ± 띠 (경사로는 아래 끝이 바닥에 닿음)"""
    fls = tri_rect_floors(rects, keeps, tri)
    if not fls:
        return False, False
    lo, hi = tri[:, 1].min(), tri[:, 1].max()
    if lo < min(fls) - WALK_FLOOR_BAND or hi > max(fls) + zl.WALK_STEP_MAX:
        return False, False
    return True, any(abs(lo - f) <= WALK_FLOOR_BAND or abs(hi - f) <= WALK_FLOOR_BAND for f in fls)


def obj_tris(objs, glb_dir, rects, keeps):
    """보이는 개체별 삼각형 (보이는 쪽 법선) + 콜라이더 삼각형 표시"""
    res = []
    for o in objs:
        if o["alpha"] <= 0.001:
            continue
        m = zl.obj_matrix(o)
        r = m[:3, :3]
        if o["sprite"]:
            pt = np.array([[[0.5, 0, 0], [0.5, 1, 0], [-0.5, 0, 0]], [[-0.5, 0, 0], [0.5, 1, 0], [-0.5, 1, 0]]])
            prims = [(pt, None)]
        else:
            gp = zl.asset_path(glb_dir, o["name"] + ".glb")
            if gp is None:
                continue
            prims = [(p[0], p[1]) for p in zl.load_glb(gp)]
        vs, ns = [], []
        for pt, pn in prims:
            wv = pt @ r.T + m[:3, 3]
            g = np.cross(wv[:, 1] - wv[:, 0], wv[:, 2] - wv[:, 0])
            gl = np.linalg.norm(g, axis=1, keepdims=True)
            keep = gl[:, 0] > 1e-9
            g = g / np.maximum(gl, 1e-12)
            # 보이는 쪽(앞면) = 꼭짓점 법선 쪽 (zfight_lint.build_scene 과 같음). 판 스프라이트는 양면 → 위를 보게
            wn = pn @ zl.safe_inv(r) if pn is not None else np.tile([0.0, 1.0, 0.0], (len(g), 1))
            sgn = np.sign(np.einsum("ij,ij->i", g, wn))
            sgn[sgn == 0] = 1.0
            g = g * sgn[:, None]
            vs.append(wv[keep]); ns.append(g[keep])
        v = np.concatenate(vs) if vs else np.zeros((0, 3, 3))
        n = np.concatenate(ns) if ns else np.zeros((0, 3))
        col = np.zeros(len(v), bool)
        if o.get("floor"):
            col[:] = True
        elif o["sprite"]:
            col[:] = bool(o.get("ground")) and not OLD
        elif not OLD:
            # 걷는 곳 윗면 판정 (MapAssembler.AddWalkGroundColliders)
            qualifies = False
            for i in range(len(v)):
                if n[i][1] < UP_NORMAL_Y:
                    continue
                keep_it, touches = walk_tri(rects, keeps, v[i])
                if not keep_it:
                    continue
                col[i] = True
                qualifies = qualifies or touches
            if not qualifies:
                col[:] = False
        opaque = (o["alpha"] >= 0.999 and not o.get("film")) and (not o["sprite"] or o.get("ground") or OLD)
        res.append({"index": o["index"], "name": o["name"], "sprite": o["sprite"], "alpha": o["alpha"], "film": bool(o.get("film")),
                    "v": v, "n": n, "col": col, "opaque": opaque, "floor": bool(o.get("floor"))})
    return res


def heights_at(objs, x, z):
    """점 (x,z) 위아래로 지나가는 모든 면 → [(y, 법선 y, 개체, 콜라이더?)]"""
    out = []
    for o in objs:
        v = o["v"]
        if not len(v):
            continue
        a, b, c = v[:, 0], v[:, 1], v[:, 2]
        d = (b[:, 2] - c[:, 2]) * (a[:, 0] - c[:, 0]) + (c[:, 0] - b[:, 0]) * (a[:, 2] - c[:, 2])
        ok = np.abs(d) > 1e-12
        with np.errstate(divide="ignore", invalid="ignore"):
            l1 = ((b[:, 2] - c[:, 2]) * (x - c[:, 0]) + (c[:, 0] - b[:, 0]) * (z - c[:, 2])) / d
            l2 = ((c[:, 2] - a[:, 2]) * (x - c[:, 0]) + (a[:, 0] - c[:, 0]) * (z - c[:, 2])) / d
            l3 = 1 - l1 - l2
        e = -1e-6
        hit = ok & (l1 >= e) & (l2 >= e) & (l3 >= e)
        for i in np.nonzero(hit)[0]:
            y = l1[i] * a[i, 1] + l2[i] * b[i, 1] + l3[i] * c[i, 1]
            out.append((float(y), float(o["n"][i][1]), o, bool(o["col"][i])))
    return out


def load(mid, raw_dir, glb_dir):
    xp = zl.asset_path(raw_dir, f"map_{mid}.xml")
    if xp is None:
        return None
    objs = zl.parse_map(xp)
    rects, keeps = zl.walk_rects(xp)
    if OLD:
        # 고치기 전: 개체키를 0부터 읽음, film·바닥 판·film 내림 없음
        text = open(xp, "rb").read().decode("ascii", "replace")
        import re
        for o in objs:
            o["alpha"] = 1.0
            o.pop("film", None)
        for m in re.finditer(r"<info>\s*(\d+)\s+(-?\d+)\s*</info>", zl.section(text, "alphalist")):
            idx = int(m.group(1))
            if 0 <= idx < len(objs):
                objs[idx]["alpha"] = ((int(m.group(2)) & 0xFFFFFFFF) >> 24) / 255.0
        for o in objs:
            o["floor"] = (not o["sprite"]) and o["alpha"] > 0.001 and zl.is_floor_mesh(o, glb_dir)
        lowered = []
    else:
        lowered = zl.prepare(objs, xp, raw_dir, glb_dir)
    return obj_tris(objs, glb_dir, rects, keeps), rects, keeps, lowered


def hits_points(objs, P):
    """heights_at 을 점 여러 개에 한 번에 (맵 일괄 검사용 빠른 길, 2026-11-28).
    위를 보는 면(법선 y > 0)만 — check_map 은 서는 높이(법선 y > 0)·보이는 바닥(> 0.5) 만 쓰므로 결과가 같다.
    점마다 [(y, 법선 y, 개체, 콜라이더?)] 를 heights_at 과 같은 순서(개체 순 → 삼각형 순)·같은 식으로 만든다."""
    hits = [[] for _ in range(len(P))]
    if not len(P):
        return hits
    order = np.argsort(P[:, 0], kind="stable")
    xs, zs = P[order, 0], P[order, 1]
    e = -1e-6
    for o in objs:
        v = o["v"]
        if not len(v):
            continue
        a, b, c = v[:, 0], v[:, 1], v[:, 2]
        d = (b[:, 2] - c[:, 2]) * (a[:, 0] - c[:, 0]) + (c[:, 0] - b[:, 0]) * (a[:, 2] - c[:, 2])
        tx0, tx1 = v[:, :, 0].min(axis=1) - 1e-3, v[:, :, 0].max(axis=1) + 1e-3
        tz0, tz1 = v[:, :, 2].min(axis=1) - 1e-3, v[:, :, 2].max(axis=1) + 1e-3
        s_i = np.searchsorted(xs, tx0, "left")
        e_i = np.searchsorted(xs, tx1, "right")
        for i in np.nonzero((o["n"][:, 1] > 0) & (np.abs(d) > 1e-12) & (e_i > s_i))[0]:
            zz = zs[s_i[i]:e_i[i]]
            sel = np.nonzero((zz >= tz0[i]) & (zz <= tz1[i]))[0]
            if not len(sel):
                continue
            sel = sel + s_i[i]
            x, z = xs[sel], zs[sel]
            l1 = ((b[i, 2] - c[i, 2]) * (x - c[i, 0]) + (c[i, 0] - b[i, 0]) * (z - c[i, 2])) / d[i]
            l2 = ((c[i, 2] - a[i, 2]) * (x - c[i, 0]) + (a[i, 0] - c[i, 0]) * (z - c[i, 2])) / d[i]
            l3 = 1 - l1 - l2
            ok = (l1 >= e) & (l2 >= e) & (l3 >= e)
            ny, cl = float(o["n"][i][1]), bool(o["col"][i])
            for k in np.nonzero(ok)[0]:
                y = l1[k] * a[i, 1] + l2[k] * b[i, 1] + l3[k] * c[i, 1]
                hits[order[sel[k]]].append((float(y), ny, o, cl))
    return hits


def measure_map(mid, raw_dir, glb_dir):
    """맵 하나 측정 → dict (없으면 None). check_map(출력)·map_batch.py(일괄 표) 가 같이 씀"""
    r = load(mid, raw_dir, glb_dir)
    if r is None:
        return None
    objs, rects, keeps, lowered = r
    samples = []
    for (code, x0, x1, z0, z1, fl) in rects:
        xs = np.arange(x0 + 0.1, x1 - 0.1 + 1e-6, STEP) if x1 - x0 > 0.2 else [0.5 * (x0 + x1)]
        zs = np.arange(z0 + 0.1, z1 - 0.1 + 1e-6, STEP) if z1 - z0 > 0.2 else [0.5 * (z0 + z1)]
        for x in xs:
            for z in zs:
                if in_rects(rects, keeps, x, z) is None:
                    continue
                samples.append((x, z, fl))
    H = hits_points(objs, np.array([(s[0], s[1]) for s in samples], dtype=float).reshape(-1, 2))
    pts = no_col = 0
    diffs = []
    worst = {}
    for (x, z, fl), hs in zip(samples, H):
        pts += 1
        col = [h for h in hs if h[3] and h[1] > 0 and h[0] <= fl + GROUND_STEP_UP + 1e-6]
        stand = max((h[0] for h in col), default=None)
        if stand is None:
            no_col += 1
        stand_v = (0.0 if OLD else fl) if stand is None else stand
        ups = [h for h in hs if abs(h[0] - stand_v) <= NEAR and h[1] > 0.5]
        top = max((h for h in ups if h[2]["opaque"]), key=lambda h: h[0], default=None)
        ttop = max((h for h in ups if not h[2]["opaque"]), key=lambda h: h[0], default=None)
        if top is None:
            continue
        dlt = top[0] - stand_v
        diffs.append(dlt)
        key = (f"{top[2]['index']:03d}_{top[2]['name']}", "콜라이더 없음" if stand is None else "")
        w = worst.setdefault(key, [0, 0.0, None, None])
        w[0] += 1
        if abs(dlt) > abs(w[1]) or w[2] is None:
            w[1] = dlt
            w[2] = (round(float(x), 2), round(float(z), 2))
        if ttop is not None and ttop[0] > stand_v + 0.001:
            w[3] = f"그 위 반투명 {ttop[2]['index']:03d}_{ttop[2]['name']} 알파 {ttop[2]['alpha']:.2f}{' film' if ttop[2]['film'] else ''} {(ttop[0] - stand_v) * 1000:+.1f}mm"
    diffs = np.array(diffs) if diffs else np.zeros(1)
    return {"pts": pts, "no_col": no_col, "min": float(diffs.min()), "max": float(diffs.max()),
            "bad": int(np.sum(np.abs(diffs) > TOL)), "floors": sorted({r[5] for r in rects}),
            "lowered": lowered, "worst": worst}


def check_map(mid, raw_dir, glb_dir, detail):
    m = measure_map(mid, raw_dir, glb_dir)
    if m is None:
        print(f"map_{mid}: xml 없음")
        return None
    pts, no_col, bad, floors, lowered, worst = m["pts"], m["no_col"], m["bad"], m["floors"], m["lowered"], m["worst"]
    diffs = np.array([m["min"], m["max"]])
    print(f"map_{mid}: 점 {pts} · 바닥 콜라이더 없음 {no_col} · 원작 바닥 높이(rangelist) {floors} · "
          f"보이는 바닥 − 서는 높이: 최소 {diffs.min() * 1000:+.1f}mm 최대 {diffs.max() * 1000:+.1f}mm · 2mm 넘는 점 {bad}"
          + (" · film 층 내림 " + ", ".join(f"{i:03d}_{n} {a:+.3f}→{b:+.3f}" for i, n, a, b in lowered) if lowered else ""))
    if detail or bad:
        for (nm, nc), (cnt, wd, wp, tr) in sorted(worst.items(), key=lambda kv: -abs(kv[1][1])):
            if not detail and abs(wd) <= TOL:
                continue
            print(f"    {nm:28s} {nc:8s} 점 {cnt:5d} · 최대 차이 {wd * 1000:+7.1f}mm @ {wp}" + (f" · {tr}" if tr else ""))
    return bad


def main(argv):
    global OLD
    raw_dir, glb_dir = zl.find_dirs()
    detail = "--detail" in argv
    OLD = "--old" in argv
    if "--at" in argv:
        i = argv.index("--at")
        mid, x, z = int(argv[i + 1]), float(argv[i + 2]), float(argv[i + 3])
        objs = load(mid, raw_dir, glb_dir)[0]
        for y, ny, o, c in sorted(heights_at(objs, x, z), key=lambda h: -h[0]):
            print(f"  y {y:+.4f}  법선y {ny:+.2f}  {o['index']:03d}_{o['name']}  알파 {o['alpha']:.2f}"
                  f"{' film' if o['film'] else ''}{' 불투명' if o['opaque'] else ''}{' 콜라이더' if c else ''}")
        return 0
    ids = [int(a) for a in argv if a.lstrip("-").isdigit() and not a.startswith("-")] or GAME_MAPS
    bad = 0
    print(f"바닥 높이 검사 (걷는 사각형 {STEP}m 간격 · 허용 {TOL * 1000:.0f}mm){' · 고치기 전 규칙' if OLD else ''}")
    for mid in ids:
        r = check_map(mid, raw_dir, glb_dir, detail)
        if r:
            bad += 1
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
