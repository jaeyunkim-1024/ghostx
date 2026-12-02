"""z-fighting 린트 — 같은 평면에 겹친 면(깜빡임)을 삼각형 단위로 찾는다.

규칙 (사용자 원칙 2026-11-25): z-fighting 은 어떤 맵·화면에서도 생기면 안 되는 결함. 코드 린트처럼 항상 검사한다.
규칙 문서: data/maps/README.md "z-fighting 금지".

사용 (리포 루트 03.Dev/ghostx 에서, numpy 필요 — 사용자 site-packages 를 쓰므로 -I 없이):
    python tools/maps/zfight_lint.py                 # 게임에 들어간 맵 (120 121 128 129 10010004 1)
    python tools/maps/zfight_lint.py 120 121         # 고른 맵
    python tools/maps/zfight_lint.py --all           # 원작 raw/Map 의 모든 map_*.xml
    python tools/maps/zfight_lint.py --fixed         # MapAssembler 와 같은 분리 처리를 적용한 뒤 결과 (조립 후 상태)
    python tools/maps/zfight_lint.py --detail        # 겹친 쌍 목록까지
종료 코드: 0 = 겹침 없음, 1 = 겹침 있음 (--fixed 면 분리 후 남은 겹침 기준), 2 = 입력 오류.

입력은 리포 밖 원작 자료: 02.Content/00.Blender/00.원본모델/raw/Map/map_<id>.xml + glb/Map/<개체>.glb
조립 결과와 같은 변환을 쓴다 (Assets/_Project/Editor/MapAssembler.cs):
  - glb → Unity: glTFast 가 X 를 뒤집음 (노드·정점 모두) → 정점 (−x, y, z)
  - 개체: 위치 (−x, y, −z), 회전 Euler(−rx, ry, −rz) [원작 65536 = 360°, Unity Euler 순서 Z→X→Y], 크기 그대로
  - 판 스프라이트(.png): 아래-가운데 기준 폭·높이 1 사각형을 size 로 늘림, 투명(ZWrite Off)·양면

판정 (MapAssembler.ZFight 와 같은 값):
  - 법선이 평행 (각도 ≤ 0.5°) 이고 두 면 사이 거리 ≤ 1mm 인 곳이 1cm² 넘게 겹치면 "겹침"
    1mm 근거: Windows D3D11/12 의 Unity 는 reversed-Z 깊이를 써서 300m 앞에서도 깊이 오차가 0.1mm 아래
    (float32 깊이 상대오차 2^-23 ≈ 1.2e-7 × 거리) — 1mm 넘게 떨어진 면은 깜빡이지 않는다. 분리 간격은 그 2배인 2mm.
  - 같은 개체 안(다른 재질·같은 재질), 다른 개체끼리, 회전한 개체, 바닥·천장·벽 모두 본다
  - 앞뒤가 반대인 두 면도 겹침이다: 맵 재질(GX_Toon)은 윤곽선 패스가 뒷면(역방향 셸)을 그리고, 그 깊이는 원래 면과 같다
    (셸은 화면 xy 로만 밀어냄) → 한 개체의 뒷면이 다른 개체의 앞면과 같은 깊이에서 싸움.
    실제 사례: map_120 천장 s_chunjang_02(아래를 보는 면) 와 s_chunjang_03(위를 보는 면) 이 y 5.553 에서 등을 맞댐 → 천장 번쩍임
  - 투명 판(스프라이트, ZWrite Off) ↔ 불투명 면 = 겹침 (깊이 비교가 매 프레임 흔들림)
    투명 판 ↔ 투명 판 = 정렬 순서(sortingOrder = 원작 목록 순서)로 고정되므로 겹침 아님 → "정렬 경고"로만 셈
  - 위치·UV 가 완전히 같은 중복 삼각형(같은 재질)은 같은 색이라 보이지 않으므로 제외
"""
import json
import math
import os
import re
import struct
import sys

import numpy as np

try:
    sys.stdout.reconfigure(encoding="utf-8")
except Exception:
    pass

GAME_MAPS = [120, 121, 122, 124, 128, 129, 10010001, 10010002, 10010003, 10010004, 1]   # 122 루나의 방 · 미궁 방 10010001~3 (2026-11-28 MAPUI)

# ==================================================================== 두 도구 공통 규칙 (한 곳)
# 아래 값 · 순서는 client/GhostXClient/Assets/_Project/Editor/MapZFight.cs 의 "두 도구 공통 규칙" 블록과 **같은 줄**이어야 한다.
# 하나를 바꾸면 다른 쪽도 같이 바꾸고, map_batch --steps zfight(Python) 와 Unity 맵 일괄 조립 결과가 같은지 확인할 것.
# (ZFIX 2026-11-29: 두 쪽이 갈라져 Python 실패 0 · Unity 실패 25 — 스킨 메시 크기 · 크기 0 축 · 1mm 경계 판정 차이)
TOL = 0.001            # 같은 평면으로 보는 거리 (m) — 검사(전 · 후 숫자, Unity Report) 기준
FIX_TOL = 0.00125      # 분리할 때 쓰는 거리 (m) = TOL × 1.25. 분리 결과가 검사 기준 1mm 바로 위(1.000x mm)에 걸리면
                       # double(Python) 은 통과 · float(Unity) 은 겹침으로 갈라짐 → 분리는 1.25mm 안쪽까지 떼어 0.25mm 여유를 둠
STEP = 0.002           # 분리 간격 (m)
COS_PAR = math.cos(math.radians(0.5))
MIN_AREA = 1e-4        # 겹친 면적 하한 (m², 1cm²)
HIDDEN_STEPS = (1.5, 2.5, 3.5, 5, 7, 9, 12, 15)   # 꺼진 개체 대각선 이동 후보 (축마다 STEP × k = 3~30mm). 보이는 판이 2mm 간격으로 쌓인 곳은 그 위·아래로 나가야 함
FIX_ATTEMPTS = 12      # 개체 하나 다시 보기 최대 횟수 (C4 11-29: 6 → 12)
FIX_PASSES = 3         # 분리 → 다시 검사 → 남으면 다시 분리, 최대 횟수 (ZFIX 2: Unity 는 저장된 실제 메시를 다시 모아 봄 — 927 · 10150926 자기 쌍)
MAX_OBJ_SHIFT = 0.03   # 개체 통째로 옮기는 한도. 넘으면 삼각형 단위로
ZERO_SCALE = 1e-4      # 원작 크기 0 축(map_132 w_wall_05 · w_wall_09 의 scale z 0) → 이 값. 0 이면 Unity 에서 삼각형 이동을
                       # 개체 로컬로 바꿀 수 없어(역행렬 없음) 앞뒷면이 그대로 겹침. 927 iz_stair_01 원작 1.4e-4 와 같은 납작한 판 (MapAssembler.Parse 와 같음)
# 스킨 메시(원작 애니 개체 a_level_01 · b_sealmr_01 · 문 · 스크린 …): 정점 = Σ 가중치 × (뼈 월드 행렬 × 바인드 역행렬) — 쉬는 자세 (MapZFight.Collect 와 같음)
# ====================================================================
# 선로 바닥판 (이슈 #20 ①, 사용자 결정 12-02) — Editor/TrackPitFloor.cs 와 같은 값. map_103.xml 을 쓰는 맵에 조립 때 더하는 원작에 없는 판
# (위를 보는 사각형 한 장, 콜라이더 없음). 린트도 조립 결과와 같게 이 판을 넣고 검사한다
TRACK_FLOOR = {"maps": (103, 50103, 51103, 60103, 80103), "xml": "map_103.xml",
               "x0": -155.0, "x1": 25.0, "z0": -23.2, "z1": -3.5, "y": -1.0}
DETAIL = False
HIDDEN_DIRS = [(sx, sy, sz) for sy in (1, -1) for sx in (1, -1) for sz in (1, -1)]
INCLUDE_HIDDEN = True  # 원작 투명도 0 개체(MapAssembler "Hidden", 퀘스트 연출이 켬)도 검사·분리 — --no-hidden 이면 예전처럼 뺌 (2026-11-28 QFX)


# ------------------------------------------------------------------ 경로

def find_dirs():
    d = os.path.dirname(os.path.abspath(__file__))
    while True:
        base = os.path.join(d, "02.Content", "00.Blender", "00.원본모델")
        if os.path.isdir(os.path.join(base, "raw", "Map")):
            return os.path.join(base, "raw", "Map"), os.path.join(base, "glb", "Map")
        p = os.path.dirname(d)
        if p == d:
            raise SystemExit(2)
        d = p


# ------------------------------------------------------------------ 맵 xml

def section(text, tag):
    m = re.search(rf"<{tag}>(.*?)</{tag}>", text, re.S)
    return m.group(1) if m else ""


def v3(s):
    p = s.split()
    return np.array([float(p[0]), float(p[1]), float(p[2])])


def parse_map(path):
    text = open(path, "rb").read().decode("ascii", "replace")
    objs = []
    for i, m in enumerate(re.finditer(
            r"<object><path>(.*?)</path><location>(.*?)</location><rotation>(.*?)</rotation><scale>(.*?)</scale><size>(.*?)</size>",
            section(text, "objectlist"), re.S)):
        p = m.group(1).strip()
        sc = v3(m.group(4))
        sc[np.abs(sc) < ZERO_SCALE] = ZERO_SCALE   # 크기 0 축 → ZERO_SCALE (공통 규칙 블록, MapAssembler.Parse 와 같음)
        objs.append({"index": i, "path": p, "name": os.path.splitext(os.path.basename(p.replace(chr(92), "/")))[0],
                     "sprite": p.lower().endswith(".png"), "loc": v3(m.group(2)), "rot": v3(m.group(3)),
                     "scale": sc, "size": v3(m.group(5))[:2], "alpha": 1.0})
    # 개체키 = objectlist 순서 + 1 (1부터) — 중국판 hmzy.exe 0x553a0d·0x556de0·0x557190·0x556fd0 (MapAssembler.Parse 와 같음, 2026-11-27 정정)
    for m in re.finditer(r"<info>\s*(\d+)\s+(-?\d+)\s*</info>", section(text, "alphalist")):
        idx = int(m.group(1)) - 1
        argb = int(m.group(2)) & 0xFFFFFFFF
        if 0 <= idx < len(objs):
            objs[idx]["alpha"] = ((argb >> 24) & 0xFF) / 255.0
        else:
            print(f"오류: {os.path.basename(path)} alphalist 개체키 {idx + 1} 이 목록(1~{len(objs)}) 밖")
    for m in re.finditer(r"<index>\s*(\d+)\s*</index>", section(text, "filmlist")):
        idx = int(m.group(1)) - 1
        if 0 <= idx < len(objs):
            objs[idx]["film"] = True
    return objs


# ------------------------------------------------------------------ MapAssembler 바닥 판 처리 (PrepareGroundSprites 와 같음)

WALK_STEP_MAX = 0.6     # MapAssembler.WalkStepMax
FILM_LIFT_MAX = 0.5     # MapAssembler.FilmLiftMax
FLOOR_MAX_TOP = 0.3     # MapAssembler.FloorMaxTop
FLOOR_MIN_AREA = 50.0   # MapAssembler.FloorMinArea
FLOOR_NAMES = ("floor", "badak", "bottom")


def walk_rects(path):
    """걷는 사각형 (게임 좌표): [(code, x0, x1, z0, z1, 원작 바닥 높이)], keepout 상자 [(x0, x1, z0, z1)]"""
    text = open(path, "rb").read().decode("ascii", "replace")
    rects = []
    for m in re.finditer(r"<object>\s*(-?\d+)\s*:\s*([-\d.]+)\s+([-\d.]+)\s+([-\d.]+)\s+([-\d.]+)\s+([-\d.]+)\s*</object>",
                         section(text, "rangelist")):
        x0, x1, z0, z1, fl = (float(m.group(i)) for i in range(2, 7))
        rects.append((int(m.group(1)), -max(x0, x1), -min(x0, x1), -max(z0, z1), -min(z0, z1), fl))
    keeps = []
    for m in re.finditer(r"<info>\s*([^:<]+):([^<]+)</info>", section(text, "keepoutlist")):
        a, b = v3(m.group(1)), v3(m.group(2))
        xs, zs = sorted((-a[0], -b[0])), sorted((-a[2], -b[2]))
        # C4 2026-11-29: 몸 높이와 안 겹치는 상자는 뺌 (export_map_walk.py · MapAssembler.KeepoutBlocks 와 같은 규칙)
        y0, y1 = min(a[1], b[1]), max(a[1], b[1])
        ov = [r for r in rects if not (r[2] < xs[0] + 0.1 or r[1] > xs[1] - 0.1 or r[4] < zs[0] + 0.1 or r[3] > zs[1] - 0.1)]
        if not ov:
            keeps.append((xs[0], xs[1], zs[0], zs[1]))
            continue
        for r in ov:   # 몸 높이와 겹치는 사각형 안쪽만
            if y1 > r[5] + 0.1 and y0 < r[5] + 1.6:
                c = (max(xs[0], r[1]), min(xs[1], r[2]), max(zs[0], r[3]), min(zs[1], r[4]))
                if c not in keeps:
                    keeps.append(c)
    return rects, keeps


def safe_inv(m):
    """역행렬. 크기 한 축이 0 인 개체(원작 map_132 의 scale z 0 — 납작한 판으로 그려짐)는 유사역행렬 —
    법선은 보이는 쪽 부호만 쓰고, 넓이가 0 이 된 삼각형은 build_scene 에서 빠짐"""
    try:
        return np.linalg.inv(m)
    except np.linalg.LinAlgError:
        return np.linalg.pinv(m)


sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from map_source import cn_xml_maps, find_map_xml   # data/maps/xml_source.csv — 중국판 xml 먼저 쓰는 맵 (MAPUI 2026-11-28) · 자기 xml 없으면 id % 1000 (C5)


def asset_path(dirs, file):
    """dirs = 폴더 하나(str) 또는 앞에서부터 찾을 폴더 목록 (맵 일괄 검사: 한국판 먼저 → 없으면 중국판, KR 우선 규칙).
    MapAssembler.FindSource 와 같은 순서. 예외: map_<id>.xml 이 data/maps/xml_source.csv 의 CN 맵이면 뒤(중국판) 폴더 먼저. 없으면 None"""
    order = (dirs,) if isinstance(dirs, str) else tuple(dirs)
    m = re.match(r"map_(\d+)\.xml$", file)
    if m:   # 맵 xml: 판 예외 → 각 판에서 자기 xml → id % 1000 (원작 exe 0x553290, map_source.find_map_xml — C5 2026-11-29)
        return find_map_xml(int(m.group(1)), order)
    for d in order:
        p = os.path.join(d, file)
        if os.path.exists(p):
            return p
    return None


_png_cache = {}


def png_opaque(raw_dir, name):
    if name in _png_cache:
        return _png_cache[name]
    try:
        from PIL import Image
    except ImportError:
        print("오류: PIL(Pillow) 이 없어 판 그림 불투명 판정을 못 함 — pip install pillow")
        raise SystemExit(2)
    im = Image.open(asset_path(raw_dir, name + ".png")).convert("RGBA")
    v = im.getchannel("A").getextrema()[0] >= 250
    _png_cache[name] = v
    return v


def obj_bounds(o, glb_dir):
    m = obj_matrix(o)
    if o["sprite"]:
        pts = np.array([[0.5, 0, 0], [-0.5, 0, 0], [0.5, 1, 0], [-0.5, 1, 0]])
    else:
        gp = asset_path(glb_dir, o["name"] + ".glb")
        if gp is None:
            return None
        pts = np.concatenate([p[0].reshape(-1, 3) for p in load_glb(gp)])
    w = pts @ m[:3, :3].T + m[:3, 3]
    return w.min(axis=0), w.max(axis=0)


def is_floor_mesh(o, glb_dir):
    """MapAssembler.IsFloor"""
    if any(k in o["name"].lower() for k in FLOOR_NAMES):
        return True
    b = obj_bounds(o, glb_dir)
    return b is not None and b[1][1] <= FLOOR_MAX_TOP and (b[1][0] - b[0][0]) * (b[1][2] - b[0][2]) >= FLOOR_MIN_AREA


def sprite_up(o):
    return float((obj_matrix(o)[:3, :3] @ np.array([0, 0, 1.0]))[1]) / max(1e-9, float(np.linalg.norm(obj_matrix(o)[:3, :3] @ np.array([0, 0, 1.0]))))


def prepare(objs, xml_path, raw_dir, glb_dir):
    """MapAssembler.PrepareGroundSprites 와 같은 처리: o["ground"] (바닥 판 = 불투명·깊이 씀), o["floor"] (IsFloor), film 층 내림"""
    rects, _ = walk_rects(xml_path)
    for o in objs:
        # 그림 파일이 없는 판은 MapAssembler 가 놓지 않음 (Build: spriteTex 에 없으면 건너뜀) → 투명도 0 개체처럼 뺌
        if o["sprite"] and o["alpha"] > 0.001 and asset_path(raw_dir, o["name"] + ".png") is None:
            o["alpha"] = 0.0
            o["missing_png"] = True
    for o in objs:
        o["floor"] = (not o["sprite"]) and o["alpha"] > 0.001 and is_floor_mesh(o, glb_dir)
        o["ground"] = False
    for o in objs:
        if not o["sprite"] or o["alpha"] < 0.999 or o.get("film") or abs(sprite_up(o)) < 0.999:
            continue
        lo, hi = obj_bounds(o, glb_dir)
        fls = [r[5] for r in rects if not (r[2] < lo[0] or r[1] > hi[0] or r[4] < lo[2] or r[3] > hi[2])]
        if not fls:
            continue
        fl = max(fls)
        y = float(o["loc"][1])
        if fl - WALK_STEP_MAX <= y <= fl + WALK_STEP_MAX and png_opaque(raw_dir, o["name"]):
            o["ground"] = True
    lowered = []
    for o in objs:
        if not o["sprite"] or not o.get("film") or o["alpha"] <= 0.001 or abs(sprite_up(o)) < 0.999:
            continue
        lo, hi = obj_bounds(o, glb_dir)
        y = float(o["loc"][1])
        best = None
        for g in objs:
            if g is o or not (g.get("ground") or g.get("floor")):
                continue
            b = obj_bounds(g, glb_dir)
            if b is None or b[1][0] < lo[0] or b[0][0] > hi[0] or b[1][2] < lo[2] or b[0][2] > hi[2]:
                continue
            top = float(b[1][1])
            if top < y and y - top <= FILM_LIFT_MAX and (best is None or top > best):
                best = top
        if best is not None:
            o["loc"] = o["loc"].copy()
            o["loc"][1] = best + STEP
            lowered.append((o["index"], o["name"], y, best + STEP))
    return lowered


# ------------------------------------------------------------------ 변환 (MapAssembler 와 같음)

def rot_unity_euler(ex, ey, ez):
    """Unity Quaternion.Euler(ex, ey, ez) 행렬 = Ry · Rx · Rz (도)"""
    x, y, z = map(math.radians, (ex, ey, ez))
    rx = np.array([[1, 0, 0], [0, math.cos(x), -math.sin(x)], [0, math.sin(x), math.cos(x)]])
    ry = np.array([[math.cos(y), 0, math.sin(y)], [0, 1, 0], [-math.sin(y), 0, math.cos(y)]])
    rz = np.array([[math.cos(z), -math.sin(z), 0], [math.sin(z), math.cos(z), 0], [0, 0, 1]])
    return ry @ rx @ rz


def obj_matrix(o):
    k = 360.0 / 65536.0
    r = rot_unity_euler(-o["rot"][0] * k, o["rot"][1] * k, -o["rot"][2] * k)
    pos = np.array([-o["loc"][0], o["loc"][1], -o["loc"][2]])
    if o["sprite"]:
        s = np.array([max(o["size"][0], 0.01), max(o["size"][1], 0.01), 1.0])
    else:
        s = o["scale"].copy()
    m = np.eye(4)
    m[:3, :3] = r @ np.diag(s)
    m[:3, 3] = pos
    return m


# ------------------------------------------------------------------ glb

_glb_cache = {}


def quat_mat(q):
    x, y, z, w = q
    return np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
                     [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
                     [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])


def node_local(n):
    if "matrix" in n:
        return np.array(n["matrix"], dtype=float).reshape(4, 4).T
    m = np.eye(4)
    r = quat_mat(n.get("rotation", [0, 0, 0, 1]))
    s = np.diag(n.get("scale", [1, 1, 1]))
    m[:3, :3] = r @ s
    m[:3, 3] = n.get("translation", [0, 0, 0])
    return m


def accessor(j, binb, idx):
    a = j["accessors"][idx]
    bv = j["bufferViews"][a["bufferView"]]
    comp = {5126: ("f", 4), 5123: ("H", 2), 5125: ("I", 4), 5121: ("B", 1)}[a["componentType"]]
    ncomp = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4, "MAT4": 16}[a["type"]]
    off = bv.get("byteOffset", 0) + a.get("byteOffset", 0)
    stride = bv.get("byteStride", comp[1] * ncomp)
    dt = np.dtype("<" + comp[0])
    if stride == comp[1] * ncomp:
        arr = np.frombuffer(binb, dtype=dt, count=a["count"] * ncomp, offset=off).reshape(a["count"], ncomp)
    else:
        arr = np.array([np.frombuffer(binb, dtype=dt, count=ncomp, offset=off + i * stride) for i in range(a["count"])])
    return arr.astype(float) if comp[0] == "f" else arr.astype(np.int64)


def load_glb(path):
    """→ [(tris (N,3,3) Unity 로컬, normals (N,3), uvs (N,3,2)|None, double_sided, prim_id)]"""
    if path in _glb_cache:
        return _glb_cache[path]
    b = open(path, "rb").read()
    jl = struct.unpack("<I", b[12:16])[0]
    j = json.loads(b[20:20 + jl])
    bo = 20 + jl
    binb = b[bo + 8: bo + 8 + struct.unpack("<I", b[bo:bo + 4])[0]] if len(b) > bo else b""
    flip = np.diag([-1.0, 1.0, 1.0])   # glTFast: X 뒤집기
    out = []
    pid = 0
    # 노드 월드 행렬 (glb 공간) — 스킨 메시의 뼈 자리 (쉬는 자세 = 노드 TRS, glTFast 가 만든 뼈 GameObject 와 같음)
    world = {}

    def calc_world(ni, parent):
        world[ni] = parent @ node_local(j["nodes"][ni])
        for c in j["nodes"][ni].get("children", []):
            calc_world(c, world[ni])

    def skin_mats(n, pr, count):
        """스킨 메시면 정점마다 4x4 (Σ 가중치 × 뼈 월드 × 바인드 역행렬), 아니면 None (공통 규칙 블록 — MapZFight.Collect 와 같음)"""
        if "skin" not in n or "JOINTS_0" not in pr["attributes"] or "WEIGHTS_0" not in pr["attributes"]:
            return None
        sk = j["skins"][n["skin"]]
        joints = sk["joints"]
        if "inverseBindMatrices" in sk:
            ibm = accessor(j, binb, sk["inverseBindMatrices"]).reshape(-1, 4, 4).transpose(0, 2, 1)   # 열 우선
        else:
            ibm = np.repeat(np.eye(4)[None], len(joints), axis=0)
        jm = np.array([world[jn] @ ibm[k] for k, jn in enumerate(joints)])
        jidx = accessor(j, binb, pr["attributes"]["JOINTS_0"]).astype(np.int64)
        wacc = j["accessors"][pr["attributes"]["WEIGHTS_0"]]
        wts = accessor(j, binb, pr["attributes"]["WEIGHTS_0"]).astype(float)
        if wacc["componentType"] != 5126:   # 정규화 정수 가중치
            wts = wts / (255.0 if wacc["componentType"] == 5121 else 65535.0)
        s = wts.sum(axis=1, keepdims=True)
        wts = np.where(s > 1e-9, wts / np.maximum(s, 1e-9), 0.0)   # Unity 처럼 합 1 로
        return np.einsum("vk,vkab->vab", wts, jm[jidx[:count]])

    def walk(ni, parent):
        nonlocal pid
        n = j["nodes"][ni]
        w = parent @ node_local(n)
        if "mesh" in n:
            for pr in j["meshes"][n["mesh"]]["primitives"]:
                pos = accessor(j, binb, pr["attributes"]["POSITION"])
                nrm = accessor(j, binb, pr["attributes"]["NORMAL"]) if "NORMAL" in pr["attributes"] else None
                uv = accessor(j, binb, pr["attributes"]["TEXCOORD_0"]) if "TEXCOORD_0" in pr["attributes"] else None
                idx = accessor(j, binb, pr["indices"]).reshape(-1) if "indices" in pr else np.arange(len(pos))
                idx = idx[: len(idx) // 3 * 3].reshape(-1, 3)
                sm = skin_mats(n, pr, len(pos))
                if sm is not None:   # 스킨 메시: 노드 자기 행렬은 안 씀 (glTF 규격 · Unity 스킨 = 뼈 × bindpose)
                    p = np.einsum("vab,vb->va", sm, np.c_[pos, np.ones(len(pos))])[:, :3] @ flip.T
                else:
                    p4 = np.c_[pos, np.ones(len(pos))] @ w.T
                    p = p4[:, :3] @ flip.T
                tris = p[idx]
                if nrm is not None:
                    if sm is not None:
                        nm = np.einsum("vba,vb->va", np.linalg.inv(sm[:, :3, :3]), nrm) @ flip.T   # 정점마다 역전치
                    else:
                        nm = (nrm @ np.linalg.inv(w[:3, :3])) @ flip.T   # 역전치
                    tn = nm[idx].sum(axis=1)
                else:
                    tn = np.cross(tris[:, 1] - tris[:, 0], tris[:, 2] - tris[:, 0])
                ln = np.linalg.norm(tn, axis=1, keepdims=True)
                tn = tn / np.maximum(ln, 1e-12)
                mat = j.get("materials", [{}])[pr["material"]] if "material" in pr and j.get("materials") else {}
                out.append((tris, tn, uv[idx] if uv is not None else None, bool(mat.get("doubleSided", False)), pid))
                pid += 1
        for c in n.get("children", []):
            walk(c, w)

    scene = j.get("scenes", [{}])[j.get("scene", 0)] if j.get("scenes") else {"nodes": list(range(len(j["nodes"])))}
    for ni in scene.get("nodes", []):
        calc_world(ni, np.eye(4))
    for ni in scene.get("nodes", []):
        walk(ni, np.eye(4))
    _glb_cache[path] = out
    return out


# 판 스프라이트 = MapAssembler 의 SpriteQuad: 정점 (0.5,0,0) (−0.5,0,0) (0.5,1,0) (−0.5,1,0), 삼각형 0,2,1 / 1,2,3


# ------------------------------------------------------------------ 장면 삼각형

class Tri:
    __slots__ = ("obj", "prim", "ti", "v", "n", "uv", "two", "sprite", "aabb", "hidden")


def build_scene(objs, glb_dir):
    tris = []
    missing = []
    for o in objs:
        # 원작 투명도 0 개체 = MapAssembler 가 "Hidden" 아래 꺼진 채로 놓음 (퀘스트 연출 QuestFx 가 켬 — 27 문서 §4) → 켜졌을 때도 깜빡이면 안 되므로 같이 검사.
        # 판 그림 파일이 없는 판(missing_png)은 MapAssembler 도 못 만듦 → 뺌
        o["hidden"] = o["alpha"] <= 0.001
        if o["hidden"] and (not INCLUDE_HIDDEN or o.get("missing_png")):
            continue
        if o.get("quad"):
            # 선로 바닥판 (TRACK_FLOOR — 월드 좌표 그대로, 위를 보는 면)
            tf = TRACK_FLOOR
            a, b = np.array([tf["x0"], tf["y"], tf["z0"]]), np.array([tf["x0"], tf["y"], tf["z1"]])
            c, d = np.array([tf["x1"], tf["y"], tf["z1"]]), np.array([tf["x1"], tf["y"], tf["z0"]])
            for i, (p0, p1, p2) in enumerate(((a, b, c), (a, c, d))):
                t = Tri()
                t.obj, t.prim, t.ti = o["index"], 0, i
                t.v = np.array([p0, p1, p2], dtype=float)
                t.n = np.array([0.0, 1.0, 0.0])
                t.uv = None
                t.two = False
                t.sprite = False
                t.hidden = False
                t.aabb = (t.v.min(axis=0), t.v.max(axis=0))
                tris.append(t)
            continue
        m = obj_matrix(o)
        if o["sprite"]:
            prims = [(np.array([[[0.5, 0, 0], [0.5, 1, 0], [-0.5, 0, 0]], [[-0.5, 0, 0], [0.5, 1, 0], [-0.5, 1, 0]]]),
                      np.array([[0, 0, 1.0], [0, 0, 1.0]]), None, True, 0)]
        else:
            gp = asset_path(glb_dir, o["name"] + ".glb")
            if gp is None:
                missing.append(o["name"])
                continue
            prims = load_glb(gp)
        r = m[:3, :3]
        rinv_t = safe_inv(r).T
        for (pt, pn, puv, two, pid) in prims:
            wv = pt @ r.T + m[:3, 3]
            wn = pn @ rinv_t.T
            # 평면 판정은 기하 법선(꼭짓점 법선은 부드럽게 다듬어져 기울어 있음), 보이는 쪽(앞면)만 꼭짓점 법선으로 정함
            g = np.cross(wv[:, 1] - wv[:, 0], wv[:, 2] - wv[:, 0])
            gl = np.linalg.norm(g, axis=1, keepdims=True)
            keep = gl[:, 0] > 1e-9
            g = g / np.maximum(gl, 1e-12)
            sgn = np.sign(np.einsum("ij,ij->i", g, wn))
            sgn[sgn == 0] = 1.0
            wn = g * sgn[:, None]
            wv, wn = wv[keep], wn[keep]
            if puv is not None:
                puv = puv[keep]
            for i in range(len(wv)):
                t = Tri()
                t.obj, t.prim, t.ti = o["index"], pid, i
                t.v = wv[i].copy()
                t.n = wn[i].copy()
                t.uv = None if puv is None else puv[i]
                t.two = two
                t.sprite = o["sprite"] and not o.get("ground")   # 바닥 판 스프라이트는 불투명(깊이 씀) 재질 = 불투명 면
                t.hidden = o["hidden"]
                t.aabb = (t.v.min(axis=0), t.v.max(axis=0))
                tris.append(t)
    return tris, missing


# ------------------------------------------------------------------ 기하

def plane_basis(n):
    a = np.array([1.0, 0, 0]) if abs(n[0]) < 0.9 else np.array([0, 1.0, 0])
    u = np.cross(n, a)
    u /= np.linalg.norm(u)
    return u, np.cross(n, u)


def poly_area(p):
    if len(p) < 3:
        return 0.0
    x, y = p[:, 0], p[:, 1]
    return 0.5 * float(np.dot(x, np.roll(y, -1)) - np.dot(y, np.roll(x, -1)))


def clip(subject, clipper):
    """Sutherland–Hodgman. clipper 는 반시계 볼록 다각형"""
    out = list(subject)
    for i in range(len(clipper)):
        a, b = clipper[i], clipper[(i + 1) % len(clipper)]
        inp, out = out, []
        if not inp:
            break
        e = b - a
        def inside(p):
            return e[0] * (p[1] - a[1]) - e[1] * (p[0] - a[0]) >= -1e-12
        s = inp[-1]
        for p in inp:
            if inside(p):
                if not inside(s):
                    out.append(isect(s, p, a, b))
                out.append(p)
            elif inside(s):
                out.append(isect(s, p, a, b))
            s = p
    return np.array(out) if out else np.zeros((0, 2))


def isect(p1, p2, a, b):
    d1, d2 = p2 - p1, b - a
    den = d1[0] * d2[1] - d1[1] * d2[0]
    if abs(den) < 1e-18:
        return p2
    t = ((a[0] - p1[0]) * d2[1] - (a[1] - p1[1]) * d2[0]) / den
    return p1 + t * d1


def overlap(a, b, tol=None):
    """두 삼각형이 같은 평면에서 겹치면 (면적, 최대 거리, a 기준 b 의 부호 거리) 아니면 None. tol = 거리 기준 (없으면 TOL)"""
    tol = TOL if tol is None else tol
    if abs(float(np.dot(a.n, b.n))) < COS_PAR:
        return None
    u, w = plane_basis(a.n)
    o = a.v[0]
    pa = np.array([[np.dot(p - o, u), np.dot(p - o, w)] for p in a.v])
    pb = np.array([[np.dot(p - o, u), np.dot(p - o, w)] for p in b.v])
    if poly_area(pa) < 0:
        pa = pa[::-1]
    if abs(poly_area(pa)) < 1e-9 or abs(poly_area(pb)) < 1e-9:
        return None
    poly = clip(pb, pa)
    area = abs(poly_area(poly))
    if area < MIN_AREA:
        return None
    # 겹친 곳 각 점에서 두 평면 사이 거리 (a 평면 위 점 → b 평면까지)
    seps = []
    for q in poly:
        p3 = o + q[0] * u + q[1] * w
        seps.append(float(np.dot(b.n, p3 - b.v[0])))
    seps = np.array(seps)
    # b 의 평면이 a 법선 방향으로 얼마나 떨어져 있나 (부호): a 평면 위 점에서 b 평면까지, a 법선 기준
    signed = -float(np.mean(seps)) * float(np.sign(np.dot(a.n, b.n)))
    if np.max(np.abs(seps)) > tol:
        return None
    return area, float(np.max(np.abs(seps))), signed


def same_dup(a, b):
    if a.obj != b.obj or a.prim != b.prim or a.uv is None or b.uv is None:
        return False
    for i in range(3):
        k = np.argmin(np.linalg.norm(b.v - a.v[i], axis=1))
        if np.linalg.norm(b.v[k] - a.v[i]) > 1e-5 or np.linalg.norm(b.uv[k] - a.uv[i]) > 1e-5:
            return False
    return True


def classify(a, b):
    """→ 'fight' | 'sort' | None"""
    if a.sprite and b.sprite:
        return "sort"
    if same_dup(a, b):
        return None
    return "fight"


def kind(n):
    if n[1] > 0.9:
        return "바닥(윗면)"
    if n[1] < -0.9:
        return "천장(아랫면)"
    return "벽(옆면)"


def find_pairs(tris, only=None, tol=None):
    """후보: 평면 키(법선 1/100 반올림, 거리 2mm 칸) + AABB. only = 이 삼각형 번호 집합이 낀 쌍만. tol = 거리 기준 (없으면 TOL, 분리 중엔 FIX_TOL)"""
    tol = TOL if tol is None else tol
    buckets = {}
    for idx, t in enumerate(tris):
        n = t.n
        c = n if (n[np.argmax(np.abs(n))] > 0) else -n
        d = float(np.dot(c, t.v[0]))
        key = (int(round(c[0] * 100)), int(round(c[1] * 100)), int(round(c[2] * 100)))
        buckets.setdefault(key, []).append((d, idx))
    pairs = []
    for key, lst in buckets.items():
        lst.sort()
        for i in range(len(lst)):
            di, ii = lst[i]
            a = tris[ii]
            for k in range(i + 1, len(lst)):
                dk, kk = lst[k]
                if dk - di > tol * 2:
                    break
                if only is not None and ii not in only and kk not in only:
                    continue
                b = tris[kk]
                if a.obj == b.obj and a.prim == b.prim and a.ti == b.ti:
                    continue
                if np.any(a.aabb[1] + tol < b.aabb[0]) or np.any(b.aabb[1] + tol < a.aabb[0]):
                    continue
                cl = classify(a, b)
                if cl is None:
                    continue
                r = overlap(a, b, tol)
                if r is None:
                    continue
                pairs.append((ii, kk, cl, r))
    return pairs


# ------------------------------------------------------------------ 분리 (MapAssembler.ZFight.Fix 와 같은 규칙)

def _move(t, d):
    t.v = t.v + d
    t.aabb = (t.v.min(axis=0), t.v.max(axis=0))


def apply_fix(tris, objs, acc=None):
    """
    순서대로 하나씩 확정한다 (앞 개체는 이미 확정 → 뒤 개체만 맞춘다 → 반드시 끝남).
    - 불투명 개체를 목록 순서로, 그다음 투명 판(스프라이트)을.
    - 개체 j 를 맞출 때 상대는: 불투명이면 앞의 불투명 개체 + 자기 자신(같은 개체 안 겹침), 판이면 모든 불투명 개체.
    - 겹친 면마다 "기준 법선" n 을 정한다: 불투명끼리 = j 쪽 삼각형의 보이는 쪽, 판 = 상대 불투명 면의 보이는 쪽.
      j 의 면이 상대 면보다 n 방향으로 STEP 앞에 오게 한다 (같은 방향이면 j 가 보임 = 원작 "나중 것이 위",
      등을 맞댄 면이면 j 의 뒷면이 상대 앞면 뒤로 숨음 → 윤곽선 패스의 뒷면 싸움도 사라짐).
    1) 먼저 개체 통째 이동: 필요한 방향들이 서로 반대가 아니고 합이 MAX_OBJ_SHIFT 이하면 (메시·콜라이더 그대로, 이음매 안 생김)
    2) 그래도 남은 겹침은 j 의 그 삼각형만 옮김 (메시 사본; 같은 개체 안 겹침은 나중 삼각형을 자기 보이는 쪽으로)
    3) 옮긴 뒤 새로 생긴 겹침이 없을 때까지 j 만 다시 본다 (최대 6번)
    → (개체 이동 수, 삼각형 이동 수)
    """
    by_obj = {}
    for i, t in enumerate(tris):
        by_obj.setdefault(t.obj, []).append(i)
    # 꺼진 개체(원작 투명도 0, Hidden)는 맨 뒤에 — 보이는 개체 결과는 그대로 두고 꺼진 개체만 맞춤 (MapZFight.Fix late 와 같음)
    def hid(o):
        return getattr(tris[by_obj[o][0]], "hidden", False)
    order = []
    for h in (False, True):
        order += sorted(o for o in by_obj if not tris[by_obj[o][0]].sprite and hid(o) == h)
        order += sorted(o for o in by_obj if tris[by_obj[o][0]].sprite and hid(o) == h)
    done = set()
    moved_obj, moved_tri = set(), set()

    def fights_for(j):
        mine = set(by_obj[j])
        lo = np.min([tris[i].aabb[0] for i in mine], axis=0) - FIX_TOL
        hi = np.max([tris[i].aabb[1] for i in mine], axis=0) + FIX_TOL
        sub = []
        for o in done:
            for i in by_obj[o]:
                t = tris[i]
                if np.all(t.aabb[1] >= lo) and np.all(t.aabb[0] <= hi):
                    sub.append(i)
        idx = list(mine) + sub
        local = [tris[i] for i in idx]
        out = []
        for ia, ib, cl, r in find_pairs(local, only=set(range(len(mine))), tol=FIX_TOL):   # 분리는 FIX_TOL (공통 규칙 블록)
            if cl != "fight":
                continue
            ga, gb = idx[ia], idx[ib]
            a, b = tris[ga], tris[gb]
            if a.obj == j and b.obj == j:
                late, early = (gb, ga) if (b.prim, b.ti) > (a.prim, a.ti) else (ga, gb)
                out.append((late, early, tris[late].n))
                continue
            mj, other = (ga, gb) if a.obj == j else (gb, ga)
            # 판은 늘 불투명 면 앞: 판을 맞출 땐 상대 면 쪽으로 앞, 불투명(꺼진 개체 — 판보다 뒤에 맞춤)이 판과 겹치면 자기 면을 판 뒤로
            n = tris[other].n if tris[mj].sprite else (-tris[mj].n if tris[other].sprite else tris[mj].n)
            out.append((mj, other, n))
        return out

    def hidden_diag_shift(j, ff):
        saved = [(tris[i].v.copy(), tris[i].aabb) for i in by_obj[j]]   # 실패한 후보는 정확히 되돌림 (ZFIX 2, MapZFight.HiddenDiag 와 같음)
        for k in HIDDEN_STEPS:
            for sx, sy, sz in HIDDEN_DIRS:
                d = np.array([sx, sy, sz], dtype=float) * (STEP * k)
                for i in by_obj[j]:
                    _move(tris[i], d)
                if not ff(j):
                    return d
                for i, (v, bb) in zip(by_obj[j], saved):
                    tris[i].v, tris[i].aabb = v.copy(), bb
        return None

    for j in order:
        # 꺼진 개체(대부분 보이는 개체와 같은 모델·같은 자리의 사본 — 문 · 바닥 판 · 통로)는 상자 면이 ±x·±z 로 맞서 개체 이동이 안 되고,
        # 큰 바닥 판은 삼각형 이동도 잘 안 됨 → 먼저 개체 통째로 대각선 몇 mm~3cm 옮겨 겹침 0 인 첫 후보 (모양·배치는 원작 그대로)
        if hid(j) and fights_for(j) and (hsh := hidden_diag_shift(j, fights_for)) is not None:
            if DETAIL:
                print(f"    꺼진 개체 {j:03d}_{objs[j]['name']} 대각선 이동 ({hsh[0] * 1000:+.0f}, {hsh[1] * 1000:+.0f}, {hsh[2] * 1000:+.0f})mm")
            moved_obj.add(j)
            done.add(j)
            continue
        for attempt in range(FIX_ATTEMPTS):   # C4 11-29: 6 → 12 (927 계단 경사 아랫면이 세 장 겹친 곳 — 6번이면 4쌍 남음, 6번 안에 끝나던 맵은 그대로)
            fs = fights_for(j)
            if not fs:
                break
            if attempt == 0:
                groups = []
                for mj, other, n in fs:
                    if tris[other].obj == j:
                        continue
                    dlt = STEP - float(np.dot(n, tris[mj].v[0] - tris[other].v[0]))
                    for g in groups:
                        if float(np.dot(g[0], n)) > 0.999:
                            g[1] = max(g[1], dlt)
                            break
                    else:
                        groups.append([n, dlt])
                conflict = any(float(np.dot(g1[0], g2[0])) < -0.999 for g1 in groups for g2 in groups)
                shift = sum((g[0] * max(g[1], 0.0) for g in groups), np.zeros(3))
                if groups and not conflict and 0 < np.linalg.norm(shift) <= MAX_OBJ_SHIFT:
                    for i in by_obj[j]:
                        _move(tris[i], shift)
                    moved_obj.add(j)
                    continue
            for mj, other, n in sorted(fs, key=lambda f: (tris[f[0]].prim, tris[f[0]].ti)):
                dlt = STEP - float(np.dot(n, tris[mj].v[0] - tris[other].v[0]))
                if dlt > 0 and abs(float(np.dot(n, tris[mj].v[0] - tris[other].v[0]))) <= TOL * 1.5:
                    _move(tris[mj], n * dlt)
                    moved_tri.add(mj)
                elif tris[other].obj == j:
                    # C4 2026-11-29: 같은 개체 안에서 살짝 기운 두 평면(927 iz_stair_01 경사 아랫면)은 꼭짓점 거리가 1.5mm 를 넘어도
                    # 겹친 곳은 ≤ 1mm (find_pairs 가 잼) → 나중 삼각형을 자기 보이는 쪽으로 STEP
                    _move(tris[mj], n * STEP)
                    moved_tri.add(mj)
        # C3 2026-11-29: 판(투명 스프라이트)이 2mm 안쪽으로 여러 장 쌓인 면(map_152 그림자 판 ↔ 바닥 0.5·1·2.7mm · 아랫면 4.5·6.5mm) 사이에서
        # 6번 안에 못 빠져나오면 꺼진 개체와 같은 대각선 통째 이동 후보로 (그 밖 맵 결과는 그대로 — 남은 겹침이 있을 때만)
        if tris[by_obj[j][0]].sprite and fights_for(j) and hidden_diag_shift(j, fights_for) is not None:
            moved_obj.add(j)
        done.add(j)
    if acc is not None:
        acc["obj"] |= moved_obj
        acc["tri"] += len(moved_tri)
    return len(moved_obj), len(moved_tri)


def fix_passes(tris, objs):
    """분리 → 다시 검사(TOL) → 남으면 다시 분리, 최대 FIX_PASSES 번 (ZFIX 2, MapZFight.Fix 와 같음 — Unity 는 저장된 실제 메시를 다시 모아 봄).
    → (개체 이동 수 = 합집합, 삼각형 이동 수 = 합, 분리 횟수)"""
    acc = {"obj": set(), "tri": 0}
    passes = 0
    for passes in range(1, FIX_PASSES + 1):
        apply_fix(tris, objs, acc)
        if not any(p[2] == "fight" for p in find_pairs(tris)):
            break
    return len(acc["obj"]), acc["tri"], passes


# ------------------------------------------------------------------ 실행

def lint_map(mid, raw_dir, glb_dir, fixed, detail):
    xp = asset_path(raw_dir, f"map_{mid}.xml")
    if xp is None:
        print(f"map_{mid}: xml 없음")
        return None
    objs = parse_map(xp)
    prepare(objs, xp, raw_dir, glb_dir)
    if mid in TRACK_FLOOR["maps"]:
        if os.path.basename(xp).lower() != TRACK_FLOOR["xml"]:
            print(f"오류: map_{mid} 선로 바닥판은 {TRACK_FLOOR['xml']} 기준인데 읽은 xml 이 {os.path.basename(xp)} (TrackPitFloor.cs 와 같이 판을 안 넣음)")
        else:
            objs.append({"index": len(objs), "name": "선로바닥", "quad": True, "sprite": False, "alpha": 1.0,
                         "floor": False, "ground": False})   # MapAssembler 가 맨 뒤(9001)에 둠 → 분리 순서도 맨 뒤
    names = {o["index"]: o["name"] for o in objs}
    tris, missing = build_scene(objs, glb_dir)
    before = find_pairs(tris)
    fights = [p for p in before if p[2] == "fight"]
    sorts = [p for p in before if p[2] == "sort"]
    res = {"map": mid, "tris": len(tris), "before": len(fights), "sort": len(sorts), "missing": missing,
           "hidden": len({t.obj for t in tris if getattr(t, "hidden", False)})}
    if fixed:
        mo, mt, _ = fix_passes(tris, objs)
        after = [p for p in find_pairs(tris) if p[2] == "fight"]
        res.update(after=len(after), moved_obj=mo, moved_tri=mt)
        show = after
    else:
        show = fights
    # 개체 쌍으로 묶기
    groups = {}
    for ia, ib, cl, (area, sep, _) in show:
        a, b = tris[ia], tris[ib]
        k = tuple(sorted([(a.obj, names[a.obj]), (b.obj, names[b.obj])])) + (kind(a.n),)
        g = groups.setdefault(k, [0, 0.0, 0.0])
        g[0] += 1
        g[1] += area
        g[2] = max(g[2], sep)
    res["groups"] = groups
    if detail and groups:
        for k, (cnt, area, sep) in sorted(groups.items(), key=lambda kv: -kv[1][1]):
            (oa, na), (ob, nb), kd = k
            same = "같은 개체" if oa == ob else ""
            print(f"  map_{mid}  {oa:03d}_{na}  ↔  {ob:03d}_{nb}  {kd}  {same}  삼각형쌍 {cnt}  면적 {area:.3f}㎡  거리 ≤{sep * 1000:.2f}mm")
    return res


def main(argv):
    global INCLUDE_HIDDEN, DETAIL
    INCLUDE_HIDDEN = "--no-hidden" not in argv
    DETAIL = "--detail" in argv
    raw_dir, glb_dir = find_dirs()
    fixed = "--fixed" in argv
    detail = "--detail" in argv
    ids = [int(a) for a in argv if a.isdigit()]
    if "--all" in argv:
        ids = sorted(int(m.group(1)) for f in os.listdir(raw_dir) if (m := re.match(r"map_(\d+)\.xml$", f)))
    if not ids:
        ids = GAME_MAPS
    bad = 0
    print(f"z-fighting 린트 (거리 ≤ {TOL * 1000:.0f}mm · 각도 ≤ 0.5° · 면적 ≥ 1cm²){' · 분리 적용 후' if fixed else ''}")
    for mid in ids:
        r = lint_map(mid, raw_dir, glb_dir, fixed, detail)
        if r is None:
            continue
        line = f"map_{mid}: 삼각형 {r['tris']} · 겹침 {r['before']}쌍 (개체쌍 {len(r['groups']) if not fixed else '-'})"
        if fixed:
            line += f" → 분리 후 {r['after']}쌍 (개체 이동 {r['moved_obj']} · 삼각형 이동 {r['moved_tri']})"
            bad += r["after"] > 0
        else:
            bad += r["before"] > 0
        if r["hidden"]:
            line += f" · 꺼진 개체(Hidden) {r['hidden']}개 포함"
        if r["sort"]:
            line += f" · 투명 판끼리 겹침 {r['sort']}쌍 (정렬 고정, 깜빡임 아님)"
        if r["missing"]:
            line += f" · glb 없음 {len(set(r['missing']))}"
        print(line)
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
