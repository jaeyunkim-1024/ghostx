"""바닥 높이 검사 — 캐릭터·몬스터가 서는 높이(클라 GroundHeight)와 실제로 보이는 바닥 면이 같은지 잰다 (2026-11-27 던전 발 잠김).

사용 (리포 루트 03.Dev/ghostx 에서, numpy·Pillow 필요 — zfight_lint.py 와 같이 -I 없이):
    python tools/maps/floor_check.py                     # 게임에 들어간 맵 (120 121 124 128 129 10010004)
    python tools/maps/floor_check.py 10010004 --detail   # 개체별 최대 차이
    python tools/maps/floor_check.py --old               # 2026-11-27 고치기 전 조립 규칙(개체키 0부터·판 스프라이트 바닥 없음·걷는 곳 윗면 판정 없음)
    python tools/maps/floor_check.py --at 10010004 77 -2 # 그 점 위아래 모든 면
    python tools/maps/floor_check.py 175 --prev          # 2026-11-28 규칙(이어 받기 · 반투명 바닥 판 없음)으로 비교
종료 코드: 0 = 모든 걷는 칸에서 차이 ≤ 2mm, 1 = 차이 있음, 2 = 입력 오류.

계산 (MapAssembler 조립 결과와 같은 변환·판정 — zfight_lint.py 의 parse_map·prepare·obj_matrix·load_glb 를 그대로 씀):
  - 원작 rangelist 의 걷는 사각형(코드 0·출구) 안을 0.5m 간격으로 찍고 (keepout 상자 안은 뺌), 점마다 위에서 아래로 본다.
  - 서는 높이 = 바닥 콜라이더 중 위를 보는 면(레이는 앞면만 맞음)의 가장 위 (원작 바닥 높이 + GroundHeight.StepUp 1.2m 이하).
    콜라이더 = IsFloor 메시 전체 · 바닥 판 스프라이트 · 걷는 곳 윗면 판정 메시 (MapAssembler.AddWalkGroundColliders). 없으면 원작 바닥 높이.
    2026-11-29 C4 추가 (extend_walk): 받아들인 바닥에서 이웃 윗면을 이어 받기(계단 · 경사로 · 판재, 한 번에 ≤ LINK_RISE) ·
    반투명 바닥 판(원작 알파 < 1 · 그림 가장자리 투명 — 아래에 바닥이 없을 때만, 그림자 · 무늬 제외) · 그 판에서 다시 이어 받기.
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
GROUND_FALLBACK = 30.0   # GroundHeight.Sample 두 번째 레이 (지금 높이 + 30m)
TOL = 0.002
STEP = 0.5
NEAR = 0.5
OLD = False
# 2026-11-29 C4 바닥 판정 개선 (MapAssembler 와 같은 값) — PREV = 11-28 규칙(--prev)으로 비교
PREV = False
LINK_GAP = 0.15        # MapAssembler.WalkLinkGap  : 이어 받기 — 받아들인 바닥 삼각형과 xz 상자 간격 이 안
LINK_RISE = 0.35       # MapAssembler.WalkLinkRise : 이어 받기 한 번에 오르내리는 높이 (계단 단 0.265 · 판재 0.19 · 진열대 0.8 은 못 오름)
LINK_HUMP = 3.0        # MapAssembler.WalkLinkHump : 이어 받기 · 지형 출발점 위 한도의 최소 = 겹친 사각형 바닥 + 이것 (927 통로 안 계단 혹 0 → 2.5m)
LINK_NORMAL_Y = 0.7   # MapAssembler.WalkLinkNormalY : 이어 받기 윗면 법선 y (= UpNormalY — 가파른 면은 보이는 바닥으로도 안 셈, 216 경사로 끝 턱 · 181 ix_side)
LINK_DOWN = 0.6       # MapAssembler.WalkLinkDown : 이어 받기 아래 한도 = 겹친 최저 바닥 − 이것 (경사로 아래 끝이 바닥 밑으로 묻힘 175 −0.258)
LINK_NEAR = 30.0       # MapAssembler.WalkLinkNear : 이어 받기 위 한도 = 이 거리 안 사각형 최고 바닥 + WalkStepMax (긴 계단 197 m_stairs 11.5→15.25 · 216 경사로 0→9.38 의 위 단 사각형)
TERRAIN_AREA = 4.0     # MapAssembler.TerrainArea : 지형 출발점 — 밑에 바닥이 있어도 받는 넓은 윗면 삼각형 (㎡)
SHEET_GRID = 64       # MapAssembler.SheetGrid : 반투명 바닥 판 위 격자 점 한 변 최대 개수 (간격 ≥ 0.5m, 걷는 사각형 안 점만)
SUPPORT_MIN = 0.5      # MapAssembler.SheetSupportMin : 그 점 중 이 비율 이상 아래(± WalkFloorBand)에 이미 바닥이 있으면 그림자·무늬 (콜라이더 안 넣음)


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
        elif not OLD and (PREV or (o["alpha"] >= 0.999 and not o.get("film"))):
            # 걷는 곳 윗면 판정 (MapAssembler.AddWalkGroundColliders). C4 11-29: 반투명 · film 메시(13 f_chulmang 알파 0.8 film — 바닥 위 1.8cm)는 뺌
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
                    "v": v, "n": n, "col": col, "opaque": opaque, "floor": bool(o.get("floor")),
                    "ground": bool(o.get("ground")), "y": float(o["loc"][1]),
                    "flat": bool(o["sprite"]) and abs(zl.sprite_up(o)) >= 0.999})
    if not OLD and not PREV:
        extend_walk(res, rects, keeps)
    return res


# ------------------------------------------------------------------ 2026-11-29 C4: 이어 받기 (계단 · 경사로 · 판재) · 반투명 바닥 판

def _tri_box(t):
    return t[:, 0].min(), t[:, 0].max(), t[:, 2].min(), t[:, 2].max(), t[:, 1].min(), t[:, 1].max()


def near_max_floor(rects, x0, x1, z0, z1):
    """xz 상자에서 LINK_NEAR 안의 걷는 사각형 최고 바닥 (없으면 None)"""
    best = None
    for r in rects:
        if r[2] < x0 - LINK_NEAR or r[1] > x1 + LINK_NEAR or r[4] < z0 - LINK_NEAR or r[3] > z1 + LINK_NEAR:
            continue
        best = r[5] if best is None else max(best, r[5])
    return best


def _link(res, rects, keeps, seeds):
    """seeds = [(x0,x1,z0,z1,lo,hi)] 받아들인 바닥 윗면. 메시 개체(IsFloor 아님)의 콜라이더 밖 윗면 삼각형 중
    이웃(xz 상자 간격 ≤ LINK_GAP)이고 오르내림 ≤ LINK_RISE 인 것을 차례로 받아들임 (MapAssembler.LinkWalkTris)"""
    cand = []   # (obj, tri index, box)
    for o in res:
        if o["sprite"] or o["floor"] or not o["opaque"]:   # 반투명 · film 메시(147 빛줄기 m_gsli 알파 0.69)는 밟는 면이 아님
            continue
        v, n, col = o["v"], o["n"], o["col"]
        for i in np.nonzero((n[:, 1] >= LINK_NORMAL_Y) & ~col)[0] if len(v) else []:
            t = v[i]
            fls = tri_rect_floors(rects, keeps, t)
            if not fls:
                continue
            x0, x1, z0, z1, lo, hi = _tri_box(t)
            if n[i][1] < UP_NORMAL_Y and hi - lo > LINK_RISE:   # 가파른 면은 낮은 턱만 (216 경사로 끝 18cm 턱)
                continue
            top = near_max_floor(rects, x0, x1, z0, z1)
            if lo < min(fls) - LINK_DOWN or hi > max(top + zl.WALK_STEP_MAX, max(fls) + LINK_HUMP):
                continue
            cand.append((o, int(i), (x0, x1, z0, z1, lo, hi)))
    if not cand or not seeds:
        return 0
    CELL = 2.0
    grid = {}
    for k, (_, _, b) in enumerate(cand):
        for gx in range(int(np.floor((b[0] - LINK_GAP) / CELL)), int(np.floor((b[1] + LINK_GAP) / CELL)) + 1):
            for gz in range(int(np.floor((b[2] - LINK_GAP) / CELL)), int(np.floor((b[3] + LINK_GAP) / CELL)) + 1):
                grid.setdefault((gx, gz), []).append(k)
    done = [False] * len(cand)
    queue = list(seeds)
    added = 0
    while queue:
        a = queue.pop()
        seen = set()
        for gx in range(int(np.floor((a[0] - LINK_GAP) / CELL)), int(np.floor((a[1] + LINK_GAP) / CELL)) + 1):
            for gz in range(int(np.floor((a[2] - LINK_GAP) / CELL)), int(np.floor((a[3] + LINK_GAP) / CELL)) + 1):
                for k in grid.get((gx, gz), ()):
                    if done[k] or k in seen:
                        continue
                    seen.add(k)
                    b = cand[k][2]
                    if b[0] > a[1] + LINK_GAP or b[1] < a[0] - LINK_GAP or b[2] > a[3] + LINK_GAP or b[3] < a[2] - LINK_GAP:
                        continue
                    if b[4] > a[5] + LINK_RISE or b[5] < a[4] - LINK_RISE:
                        continue
                    done[k] = True
                    o, i, _ = cand[k]
                    o["col"][i] = True
                    added += 1
                    queue.append(b)
    return added


def sheet_samples(rects, keeps, x0, x1, z0, z1):
    """판 xz 상자 안 격자 점(간격 = max(0.5m, 변 ÷ SHEET_GRID)) 중 걷는 사각형 안(keepout 밖)인 점 — MapAssembler.SheetSamples.
    큰 판 끝에 걸친 좁은 걷는 띠(212 회랑 z 0.6~1.6)도 잡히게 촘촘히"""
    out = []
    nx = max(1, min(SHEET_GRID, int(np.ceil((x1 - x0) / 0.5))))
    nz = max(1, min(SHEET_GRID, int(np.ceil((z1 - z0) / 0.5))))
    for i in range(nx):
        for j in range(nz):
            x = x0 + (x1 - x0) * (i + 0.5) / nx
            z = z0 + (z1 - z0) * (j + 0.5) / nz
            if in_rects(rects, keeps, x, z) is not None:
                out.append((x, z))
    return np.array(out, dtype=float).reshape(-1, 2)


def _seeds(res, rects, keeps, only=None):
    out = []
    for o in res:
        if only is not None and o is not only:
            continue
        v, n, col = o["v"], o["n"], o["col"]
        if not len(v):
            continue
        for i in np.nonzero(col & (n[:, 1] >= UP_NORMAL_Y))[0]:
            if o["floor"] and not tri_rect_floors(rects, keeps, v[i]):
                continue
            out.append(_tri_box(v[i]))
    return out


def extend_walk(res, rects, keeps):
    """11-28 규칙(IsFloor 메시 · 바닥 판 · 걷는 곳 윗면) 위에 더함 — MapAssembler.AddWalkGroundColliders 와 같은 차례:
    ① 이어 받기 (b 계단 · 경사로, c 바닥 위 판재) ② 반투명 바닥 판 (a: 원작 알파 < 1 이거나 그림 가장자리가 투명해 '바닥 판'에서 빠진
       수평 판 중 원작 바닥 높이 ± WalkFloorBand · film 아님 · 아래에 이미 바닥이 없는 것 — 그림자·무늬는 바닥 위라 빠짐) ③ 그 판에서 다시 이어 받기"""
    _link(res, rects, keeps, _seeds(res, rects, keeps))
    # ①-2 지형 출발점 (눈 지형 245 · 233 c_snsnsn — 원작 바닥 0 보다 0.3~0.6m 위에만 면이 있고 밑에 다른 바닥이 없음):
    # 걷는 사각형 안 불투명 메시의 아직 안 받은 윗면 중 겹친 사각형 바닥 − LINK_DOWN ≤ 아래 끝, 위 끝 ≤ 바닥 + StepUp(1.2) 이고
    # 그 삼각형 가운데 아래(바닥 − LINK_DOWN ~ 아래 끝 − 5cm)에 받아들인 바닥이 없는 것 → 받아들이고 거기서 이어 받기 (밑에 바닥이 있는 벤치 · 상자는 빠짐)
    terr = []
    for o in res:
        if o["sprite"] or o["floor"] or not o["opaque"] or not len(o["v"]):
            continue
        for i in np.nonzero((o["n"][:, 1] >= UP_NORMAL_Y) & ~o["col"])[0]:
            t = o["v"][i]
            fls = tri_rect_floors(rects, keeps, t)
            if not fls:
                continue
            b = _tri_box(t)
            # 아래 끝 = 바닥 ± 클라 StepUp (245 눈 0.26~0.63 · 꺼진 눈 −0.9), 위 끝 = 이어 받기 위 한도 · 바닥 + StepUp 중 큰 쪽 (927 계단 판 0.15~2.24)
            if b[4] < min(fls) - GROUND_STEP_UP or b[4] > max(fls) + GROUND_STEP_UP \
                    or b[5] > max(max(fls) + LINK_HUMP, near_max_floor(rects, *b[:4]) + zl.WALK_STEP_MAX):
                continue
            area = 0.5 * float(np.linalg.norm(np.cross(t[1] - t[0], t[2] - t[0])))
            terr.append((o, int(i), b, min(fls), area))
    if terr:
        base = [r for r in res if r["col"].any()]
        H = hits_points(base, np.array([t[0]["v"][t[1]].mean(axis=0)[[0, 2]] for t in terr]))
        seeds = []
        for (o, i, b, fl, area), hs in zip(terr, H):
            # 밑에 바닥이 있으면 넓은 면(TERRAIN_AREA ㎡ 이상 — 눈 위에 겹친 눈 245 000 ↔ 003)만, 벤치 · 상자 윗면은 빠짐
            if area < TERRAIN_AREA and any(h[3] and h[1] > 0 and fl - GROUND_STEP_UP <= h[0] <= b[4] - 0.05 for h in hs):
                continue
            o["col"][i] = True
            seeds.append(b)
        if seeds:
            _link(res, rects, keeps, seeds)
    sheets = []
    for o in res:
        # 수평 판 + 기울어진 판(경사로 판 — 법선 y ≥ UpNormalY, 원작 바닥 높이에 걸침: 216 z_floor_06)
        if not o["sprite"] or o["ground"] or o["film"] or not len(o["v"]):
            continue
        tilted = not o["flat"]
        if tilted and o["n"][:, 1].min() < UP_NORMAL_Y:
            continue
        t = o["v"].reshape(-1, 3)
        x0, x1, z0, z1 = t[:, 0].min(), t[:, 0].max(), t[:, 2].min(), t[:, 2].max()
        lo, hi = (t[:, 1].min(), t[:, 1].max()) if tilted else (o["y"], o["y"])
        fls = [r[5] for r in rects if not (r[2] < x0 or r[1] > x1 or r[4] < z0 or r[3] > z1)]
        if not any(lo - WALK_FLOOR_BAND <= f <= hi + WALK_FLOOR_BAND for f in fls):
            continue
        sheets.append((lo, o["index"], o, (x0, x1, z0, z1)))
    base = [r for r in res if r["col"].any()]
    made = []
    for y, _, o, box in sorted(sheets, key=lambda s: (s[0], s[1])):
        P = sheet_samples(rects, keeps, *box)
        if not len(P):
            continue
        H = hits_points(base, P)
        own = hits_points([o], P)   # 그 점의 판 높이 (기울어진 판)
        sup = 0
        for hs, oh in zip(H, own):
            ys = [h[0] for h in oh] or [o["y"]]
            if any(h[3] and h[1] > 0.5 and abs(h[0] - ys[0]) <= WALK_FLOOR_BAND for h in hs):
                sup += 1
        if sup >= SUPPORT_MIN * len(P):
            continue
        made.append((o["y"], o, box))
    # 판정면 높이 = 겹친(xz 상자) 반투명 바닥 판 중 ± 띠 안에서 가장 낮은 판 — 반투명 바닥 위 그림자 판(+3~13mm)에 콜라이더가 생겨도 발이 뜨지 않음
    pseudo = []
    for y, o, (x0, x1, z0, z1) in made:
        yc = y if not o["flat"] else min([y2 for y2, o2, b in made
                  if o2["flat"] and abs(y2 - y) <= WALK_FLOOR_BAND and not (b[1] < x0 or b[0] > x1 or b[3] < z0 or b[2] > z1)] + [y])
        # 판정면이 판 자신인 반투명 바닥 판 = 보이는 바닥으로 셈 (그 아래 불투명 판재 203 e_westwood −58mm 보다 위에 그려짐)
        o["sheet"] = yc >= y - 1e-6
        v = o["v"].copy()
        v[:, :, 1] += yc - y
        p = {"index": o["index"], "name": o["name"] + "(바닥 판정)", "sprite": True, "alpha": 0.0, "film": False,
             "v": v, "n": o["n"].copy(), "col": np.ones(len(v), bool), "opaque": False, "floor": False,
             "ground": False, "y": yc, "flat": True}
        pseudo.append(p)
    res.extend(pseudo)
    for p in pseudo:
        _link(res, rects, keeps, _seeds(res, rects, keeps, only=p))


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
        cols = [h[0] for h in hs if h[3] and h[1] > 0]
        stand = max((y for y in cols if y <= fl + GROUND_STEP_UP + 1e-6), default=None)
        if stand is None and not (OLD or PREV):
            # 사각형 바닥 + 1.2m 안에 바닥이 없는 점 = 긴 계단 · 경사로 중간 (발밑 사각형은 아래 바닥 높이) — 클라 GroundHeight.Sample 처럼
            # 지금 높이 + 30m 에서 한 번 더 (계단을 따라 걸어온 캐릭터는 이어진 콜라이더 위에 있음)
            stand = max((y for y in cols if y <= fl + GROUND_FALLBACK + 1e-6), default=None)
        if stand is not None and not (OLD or PREV):
            # 클라 GroundHeight 는 매 프레임 "지금 높이 + StepUp" 에서 쏨 → 서 있으면 StepUp 안의 더 높은 바닥으로 계속 오름
            # (계단 · 경사로를 따라 사각형 바닥 + 1.2m 위 단까지 감). 검사도 같은 반복 (11-28 규칙 = 그 점 사각형 바닥 + StepUp 한 번)
            while True:
                up = max((y for y in cols if y <= stand + GROUND_STEP_UP + 1e-6), default=stand)
                if up <= stand + 1e-6:
                    break
                stand = up
        if stand is None:
            no_col += 1
        stand_v = (0.0 if OLD else fl) if stand is None else stand
        # 보이는 바닥 = 밟는 면 기준(법선 y ≥ UpNormalY) — 가파른 면(12 빛줄기 f_gsli 0.65 · 벽 비탈)은 바닥이 아님 (11-28 규칙 = 0.5)
        ups = [h for h in hs if abs(h[0] - stand_v) <= NEAR and h[1] > (0.5 if (OLD or PREV) else UP_NORMAL_Y - 1e-6)]
        top = max((h for h in ups if h[2]["opaque"] or h[2].get("sheet")), key=lambda h: h[0], default=None)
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
    global OLD, PREV
    raw_dir, glb_dir = zl.find_dirs()
    detail = "--detail" in argv
    OLD = "--old" in argv
    PREV = "--prev" in argv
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
    print(f"바닥 높이 검사 (걷는 사각형 {STEP}m 간격 · 허용 {TOL * 1000:.0f}mm){' · 고치기 전 규칙' if OLD else ''}{' · 11-28 규칙' if PREV else ''}")
    for mid in ids:
        r = check_map(mid, raw_dir, glb_dir, detail)
        if r:
            bad += 1
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
