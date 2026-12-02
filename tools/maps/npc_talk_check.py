"""NPC 대화 칸 전수 검사 (#52 · #53, 2026-12-03).

클라 대화 판정(TownController.NpcCam InNpcTalkBox — 원작 중국판 hmzy.exe 0x538a1a~0x538af0)과 D 순서(TownController.Exits)를
데이터만으로 다시 계산해, 1차 범위 NPC 마다 「D 로 대화할 수 있는 자리」가 있는지 본다.

- 대화 상자: NPC 앞 x ±1.5 · z +0.2 ~ +2.5 (게임 좌표), 발 높이 = 상자 아래 ~ NPC y + 4.
  - 상자 아래 = 원작은 NPC y − 1. #53 이후 리메이크는 Shared NpcTalkRules.TalkFloorY — NPC 원작 높이에 리메이크가 설 바닥이 없으면
    NPC 발밑 걷는 바닥(칸 바닥 · 숨은 바닥) − 1 까지 넓힘 (--old 로 예전 규칙).
- 설 수 있는 발 높이 (점마다): 덮는 칸 바닥(그 높이에서 벽인 keepout 상자 밖) + 그 점 keepout 윗면 · 숨은 판정 상자 윗면 · 경사로 중
  칸 바닥 + 2단 점프(JumpHeightScale 0.90 → 3.87m) 안. 보이는 바닥 콜라이더는 칸 바닥과 같다고 봄(floor_check 2mm).
- 출구가 먼저인 자리: 쓸 수 있는 출구 사각형 + 0.3 (마을 시티맵 4000+ 은 1.5) 안 — D 가 출구로 감 (클라 UpdateExits · TryUseExit 순서).
  - 미션 방 = mission_maps exits (원작 route + 규칙 출구) 에 있는 event · 마을 = 시티맵 또는 갈 맵이 maps.csv 마을 · 필드 (닫힌 문은 열렸다고 봄 — 보수적).
- 1차 범위 = npcs.csv 전부 + mission_npcs.csv 중 missions.csv phase 1 미션.

보고: NPC 마다 대화 가능 점 수 · 그중 출구가 먼저인 점 수. 「대화 불가」(출구 밖 대화 가능 점 0) · 「출구 겹침」(대화 가능 점 일부가 출구 칸).
사용 (리포 루트 03.Dev/ghostx, --col 은 numpy · 원작 맵 필요 — -I 없이):  python tools/maps/npc_talk_check.py [--old] [--col] [--md]
  --col = 리메이크 바닥 콜라이더(floor_check 가 MapAssembler 규칙으로 다시 만든 것)도 설 수 있는 높이에 넣음 (140179 트위너 y_stand_01 8.34 등)
종료 코드 1 = 대화 불가 NPC 가 있음
"""
import csv
import json
import os
import sys

REPO = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
DATA = os.path.join(REPO, "data")

BOX_HALF_X, BOX_NEAR, BOX_FAR = 1.5, 0.2, 2.5      # 0x838a30 · 0x83c31c · 0x83b49c
BOX_BELOW, BOX_ABOVE = 1.0, 4.0                    # 0x838a4c · 0x838a40
EXIT_SLACK, CITY_SLACK = 0.3, 1.5                  # TownController.Exits ExitPromptSlack · CityExitSlack
JUMP = 4.30 * 0.90                                 # 33-2단_점프 §13 (원작 4.30 × JumpHeightScale 0.90)
STAND_TOL = 0.3                                    # 원작 판정 상자 윗면 ± 0.3 (WalkArea.TpgSnap) — NpcTalkRules.StandTol
KEEP_BELOW, KEEP_TOP = 0.8, 0.3                    # WalkArea.KeepoutBelow · KeepoutTopMargin
STEP = 0.1


def rows(name):
    with open(os.path.join(DATA, name), encoding="utf-8") as f:
        return list(csv.DictReader(l for l in f if not l.startswith("#")))


def load_walk(map_id):
    p = os.path.join(DATA, "maps", f"map_{map_id}_walk.json")
    if not os.path.exists(p):
        return None
    return json.load(open(p, encoding="utf-8"))


def contains(r, x, z):
    return r["x0"] <= x <= r["x1"] and r["z0"] <= z <= r["z1"]


def box_contains(b, x, z):
    return b["min"][0] <= x <= b["max"][0] and b["min"][2] <= z <= b["max"][2]


def slope_h(s, x, z):
    az = s.get("axis") == "z"
    c, c0, c1 = (z, s["min"][2], s["max"][2]) if az else (x, s["min"][0], s["max"][0])
    t = (c - c0) / (c1 - c0) if c1 - c0 > 1e-6 else 0.0
    return s["yAtMin"] + (s["yAtMax"] - s["yAtMin"]) * t


def blocks(k, feet):
    return k["min"][1] - KEEP_BELOW <= feet <= k["max"][1] - KEEP_TOP


def hidden_floor(w, x, z, feet):
    """Shared WalkArea.HiddenFloor (keepout 윗면 · 숨은 판정 상자 · 경사로, 발 + 0.3 이하 중 가장 높은 것)"""
    best = None
    for k in w.get("keepouts3d") or w.get("keepouts", []):
        if box_contains(k, x, z) and feet >= k["max"][1] - KEEP_TOP:
            best = k["max"][1] if best is None else max(best, k["max"][1])
    for b in w.get("stands", []):
        if box_contains(b, x, z) and b["max"][1] <= feet + STAND_TOL:
            best = b["max"][1] if best is None else max(best, b["max"][1])
    for s in w.get("slopes", []):
        if box_contains(s, x, z):
            h = slope_h(s, x, z)
            if h <= feet + STAND_TOL:
                best = h if best is None else max(best, h)
    return best


_COL = {}


def colliders(mid, pts):
    """리메이크 바닥 콜라이더 윗면 높이 (floor_check 가 MapAssembler 규칙으로 다시 만든 콜라이더) — 점마다 [y]. --col 일 때만"""
    import numpy as np
    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
    import floor_check as fc
    import zfight_lint as zl
    if mid not in _COL:
        raw_dir, glb_dir = zl.find_dirs()
        got = fc.load(int(mid), raw_dir, glb_dir)
        objs = []
        if got is not None:
            for o in got[0]:
                col = np.asarray(o.get("col", []), dtype=bool)
                if len(o["v"]) and col.any():
                    objs.append(dict(o, v=o["v"][col], n=np.asarray(o["n"])[col], col=col[col]))
        _COL[mid] = objs
    hits = fc.hits_points(_COL[mid], np.array(pts, dtype=float).reshape(-1, 2))
    return [[y for (y, ny, o, c) in h if c and ny > 0.5] for h in hits]


def talk_floor(w, x, y, z, col_at_npc=()):
    """Shared NpcTalkRules.TalkFloorY 와 같은 규칙 (col_at_npc = NPC 자리 바닥 콜라이더 높이들 — --col 아닐 때는 칸 바닥과 같다고 봄)"""
    floors = [r["slope"] for r in w["rects"] if contains(r, x, z)]
    if any(abs(c - y) <= STAND_TOL for c in col_at_npc):
        return y
    if any(abs(f - y) <= STAND_TOL for f in floors):
        return y
    hf = hidden_floor(w, x, z, y)
    if hf is not None and abs(hf - y) <= STAND_TOL:
        return y
    below = [f for f in floors if f <= y]
    if hf is not None:
        below.append(hf)
    return max(below) if below else y


def stand_height(keeps, x, z, y):
    """Shared WalkArea.StandHeight — 그 높이에서 벽인 상자 안이면 그 윗면으로 (반복)"""
    for _ in range(4):
        top = None
        for k in keeps:
            if box_contains(k, x, z) and blocks(k, y) and (top is None or k["max"][1] > top):
                top = k["max"][1]
        if top is None or top <= y:
            break
        y = top
    return y


def feet_heights(w, x, z):
    """(x, z) 에서 설 수 있는 발 높이들 (칸 안일 때만): 칸 바닥(벽인 상자 안이면 그 윗면) + 그 점의 keepout 윗면 · 숨은 판정 상자 윗면 · 경사로.
    상자 윗면까지 이어진 길이 있는지는 보지 않음(너그러움) — 원작 판정 자료에 없는 보이는 물건 윗면(150202 발코니 등)은 후보가 아님"""
    keeps = w.get("keepouts3d") or w.get("keepouts", [])
    if not any(contains(r, x, z) for r in w["rects"]):
        return []
    out = [stand_height(keeps, x, z, r["slope"]) for r in w["rects"] if contains(r, x, z)]
    out += [k["max"][1] for k in keeps if box_contains(k, x, z)]
    out += [b["max"][1] for b in w.get("stands", []) if box_contains(b, x, z)]
    out += [slope_h(s, x, z) for s in w.get("slopes", []) if box_contains(s, x, z)]
    return out


def exit_target(code):
    return code - 4000 if code >= 4000 else code - 2000 if code >= 2000 else code - 1000 if code >= 1000 else code


def active_exits(w, map_id, mission_exits, maps):
    """D 가 출구로 가는 사각형 [(rect, slack, code)]"""
    out = []
    for r in w["rects"]:
        code = r["code"]
        if code == 0:
            continue
        if mission_exits is not None:
            if (code % 1000) in mission_exits:
                out.append((r, EXIT_SLACK, code))
            continue
        if code >= 4000:
            out.append((r, CITY_SLACK, code))
            continue
        dest = None
        for e in w.get("exits", []):
            if e.get("code") == code and e.get("route"):
                dest = e["route"].get("toMap")
        dest = dest or exit_target(code)
        m = maps.get(str(dest))
        if m is not None and m["kind"] != "dungeon":
            out.append((r, EXIT_SLACK, code))
    return out


def near(r, slack, x, z):
    dx = r["x0"] - x if x < r["x0"] else x - r["x1"] if x > r["x1"] else 0.0
    dz = r["z0"] - z if z < r["z0"] else z - r["z1"] if z > r["z1"] else 0.0
    return dx * dx + dz * dz <= slack * slack


def check(old=False, use_col=False):
    maps = {r["id"]: r for r in rows("maps.csv")}
    phase1 = {r["id"] for r in rows("missions.csv") if r["phase"] == "1"}
    mm = {}
    for r in rows("mission_maps.csv"):
        ex = {}
        for part in filter(None, r["exits"].split(";")):
            ev, to = part.split(":")
            ex[int(ev)] = int(to)
        mm[r["map_id"]] = ex
    npcs = [("마을", r) for r in rows("npcs.csv")] + [(f"미션 {r['mission']}", r) for r in rows("mission_npcs.csv") if r["mission"] in phase1]
    result = []
    for where, n in npcs:
        mid = n["map"]
        w = load_walk(mid)
        x, y, z = float(n["x"]), float(n["y"]), float(n["z"])
        if w is None:
            result.append((where, n, None, 0, 0, y, "walk json 없음"))
            continue
        mex = mm.get(mid) if where != "마을" else None
        exits = active_exits(w, mid, mex, maps)
        pts = []
        xi = x - BOX_HALF_X
        while xi <= x + BOX_HALF_X + 1e-6:
            zi = z + BOX_NEAR
            while zi <= z + BOX_FAR + 1e-6:
                pts.append((xi, zi))
                zi += STEP
            xi += STEP
        cols = colliders(mid, [(x, z)] + pts) if use_col else [[] for _ in range(len(pts) + 1)]
        base = y if old else talk_floor(w, x, y, z, cols[0])
        lo, hi = min(base, y) - BOX_BELOW, y + BOX_ABOVE
        talk = blocked = 0
        codes = set()
        for (xi, zi), ch in zip(pts, cols[1:]):
            feet = feet_heights(w, xi, zi)
            if feet:
                feet += ch
            if any(lo <= h <= hi for h in feet):
                talk += 1
                hit = [c for (r, s, c) in exits if near(r, s, xi, zi)]
                if hit:
                    blocked += 1
                    codes.update(hit)
        result.append((where, n, sorted(codes), talk, blocked, base, ""))
    return result


def main(argv):
    old = "--old" in argv
    md = "--md" in argv
    res = check(old, "--col" in argv)
    bad = [r for r in res if r[6] == "" and r[3] - r[4] == 0]
    over = [r for r in res if r[6] == "" and r[4] > 0 and r[3] - r[4] > 0]
    nowalk = [r for r in res if r[6]]
    lowered = [r for r in res if r[6] == "" and abs(r[5] - float(r[1]["y"])) > 1e-6]
    print(f"NPC 대화 칸 검사 ({'예전 규칙' if old else '#53 규칙'}{' · 콜라이더 포함' if '--col' in argv else ''}): 1차 NPC {len(res)} 명 · walk 없음 {len(nowalk)} · 대화 불가 {len(bad)} · 출구 겹침(대화는 됨) {len(over)} · 상자 아래 넓힘 {len(lowered)}")
    def line(r, tag):
        where, n, codes, talk, blocked, base, _ = r
        s = f"{tag} | {where} | {n['map']} | {n['id']} {n['name']} | ({n['x']}, {n['y']}, {n['z']}) | 대화 가능 {talk} · 출구 먼저 {blocked} | 출구 {codes}"
        if abs(base - float(n["y"])) > 1e-6:
            s += f" | 상자 아래 기준 {base:.2f}"
        print(("| " + s + " |") if md else s)
    for r in bad:
        line(r, "대화 불가")
    for r in over:
        line(r, "출구 겹침")
    for r in lowered:
        line(r, "상자 아래 넓힘")
    for r in nowalk:
        print(f"walk 없음 | {r[0]} | {r[1]['map']} | {r[1]['id']} {r[1]['name']}")
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
