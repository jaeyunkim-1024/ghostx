"""NPC 파묻힘 검사 (2026-11-30, 쇼핑타운 히파히파 카운터 속 잠김).

원작 NPC 높이(npcs.csv · mission_npcs.csv 의 y = list_mapnpclist npcposy/100)와 리메이크가 세우는 높이를 비교한다.
리메이크 바닥 = MapAssembler 가 MapGround 콜라이더를 다는 바닥 메시(IsFloor)뿐 → 카운터 · 단 같은 물건 위에 선 NPC 는
바닥까지 내려가 물건 속에 잠긴다. 클라 TownController.SpawnNpc 는 바닥이 원작 높이보다 낮으면 원작 높이를 쓴다(이 검사와 같은 규칙).

보고:
  - 원작 높이가 리메이크 바닥보다 위(> 5cm)인 NPC — 그 자리 아래 물건(윗면이 원작 높이 근처면 "물건 위에 섬")
  - 원작 높이에 세워도 몸(발 +0.1 ~ +1.6 m)이 물건 속에 들어가는 NPC (진짜 겹침 — 고쳐지지 않음, 오류)
사용 (리포 루트 03.Dev/ghostx, numpy 필요 — -I 없이):  python tools/maps/npc_bury_check.py
종료 코드 1 = 몸이 물건 속에 들어가는 NPC 가 있음
"""
import csv
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import zfight_lint as z   # noqa: E402  (MapAssembler 와 같은 변환 · glb 읽기)

REPO = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
DATA = os.path.join(REPO, "data")
STEP_UP = 1.2        # GroundHeight.StepUp
ABOVE_TOL = 0.05     # SpawnNpc 와 같은 값 — 원작 높이가 바닥보다 이만큼 넘게 위면 원작 높이
BODY = (0.1, 1.6)    # 몸 높이 (발 기준)


def read_rows(name):
    with open(os.path.join(DATA, name), encoding="utf-8") as f:
        lines = [l for l in f if not l.startswith("#")]
    return list(csv.DictReader(lines))


def world_tris(o, glb_dir):
    if o["sprite"]:
        return None
    gp = z.asset_path(glb_dir, o["name"] + ".glb")
    if gp is None:
        return None
    m = z.obj_matrix(o)
    tris = np.concatenate([p[0] for p in z.load_glb(gp)])
    return tris @ m[:3, :3].T + m[:3, 3]


def heights_at(tris, x, zz):
    """수직선 (x, zz) 이 지나는 삼각형 높이들"""
    a, b, c = tris[:, 0], tris[:, 1], tris[:, 2]
    v0 = c[:, [0, 2]] - a[:, [0, 2]]
    v1 = b[:, [0, 2]] - a[:, [0, 2]]
    v2 = np.array([x, zz]) - a[:, [0, 2]]
    d00 = (v0 * v0).sum(1); d01 = (v0 * v1).sum(1); d11 = (v1 * v1).sum(1)
    d20 = (v2 * v0).sum(1); d21 = (v2 * v1).sum(1)
    den = d00 * d11 - d01 * d01
    ok = np.abs(den) > 1e-12
    den = np.where(ok, den, 1)
    u = (d11 * d20 - d01 * d21) / den
    v = (d00 * d21 - d01 * d20) / den
    hit = ok & (u >= -1e-6) & (v >= -1e-6) & (u + v <= 1 + 1e-6)
    y = a[:, 1] + u * (c[:, 1] - a[:, 1]) + v * (b[:, 1] - a[:, 1])
    return y[hit]


def main():
    raw_dir, glb_dir = z.find_dirs()
    npcs = [("마을", r) for r in read_rows("npcs.csv")] + [("미션", r) for r in read_rows("mission_npcs.csv")]
    by_map = {}
    for kind, r in npcs:
        mid = int(r["map"])
        if mid > 0:
            by_map.setdefault(mid, []).append((kind, r))
    raised, buried, nomap = [], [], []
    for mid, lst in sorted(by_map.items()):
        xml = z.asset_path(raw_dir, f"map_{mid}.xml")
        if xml is None:
            nomap.append(mid)
            continue
        objs = z.parse_map(xml)
        z.prepare(objs, xml, raw_dir, glb_dir)
        cache = {}
        for kind, r in lst:
            x, y, zz = float(r["x"]), float(r["y"]), float(r["z"])
            floor_y, things = None, []
            for o in objs:
                if o["alpha"] <= 0.001 or o["sprite"]:
                    continue
                b = z.obj_bounds(o, glb_dir)
                if b is None or not (b[0][0] <= x <= b[1][0] and b[0][2] <= zz <= b[1][2]):
                    continue
                if o["index"] not in cache:
                    cache[o["index"]] = world_tris(o, glb_dir)
                hs = heights_at(cache[o["index"]], x, zz)
                if len(hs) == 0:
                    continue
                if o["floor"]:
                    below = hs[hs <= y + STEP_UP]
                    if len(below):
                        floor_y = float(below.max()) if floor_y is None else max(floor_y, float(below.max()))
                else:
                    things.append((o["index"], o["name"], hs))
            fy = 0.0 if floor_y is None else floor_y
            spawn = y if y - fy > ABOVE_TOL else fy
            tag = f"{kind} NPC {r['id']} {r['name']} 맵 {mid} ({x}, {y}, {zz})"
            if y - fy > ABOVE_TOL:
                under = [f"{n}#{i} 윗면 {h[h <= y + 0.05].max():.2f}" for i, n, h in things if (h <= y + 0.05).any()]
                raised.append(f"{tag}: 리메이크 바닥 {fy:.2f} → 원작 높이 {y:.2f} 로 세움 (아래 물건: {', '.join(under) or '없음'})")
            for i, n, hs in things:
                inside = hs[(hs > spawn + BODY[0]) & (hs < spawn + BODY[1])]
                if len(inside):
                    buried.append(f"{tag}: 세운 높이 {spawn:.2f} 에서 몸이 {n}#{i} 면(높이 {', '.join(f'{v:.2f}' for v in sorted(set(np.round(inside, 2))))}) 과 겹침")
    print(f"원작 높이로 올려 세우는 NPC {len(raised)}명 (리메이크 바닥보다 위 — 물건 위에 선 NPC):")
    for s in raised:
        print("  " + s)
    print(f"몸이 물건 속에 들어가는 NPC {len(buried)}명:")
    for s in buried:
        print("  오류: " + s)
    if nomap:
        print(f"원작 맵 xml 없음(검사 못 함): {sorted(set(nomap))}")
    return 1 if buried else 0


if __name__ == "__main__":
    sys.exit(main())
