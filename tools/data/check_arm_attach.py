"""요괴병기 손 무기·장식 부착 위치 검사 (2026-11-27 ATTACH2) — items.csv 요괴병기 전부 × 남녀, 원작 ↔ 리메이크 실제 위치 계산 대조.

원작 쪽 (원작 게임 좌표 D3D, 모델 변환 결과를 쓰지 않음):
  캐릭터 뼈 = 원작 raw/Character/i11001.smd(남)·i21001.smd(여) 기본 자세, 부착 값 = 중국판 list_armsinfo.xml 의
  (부품, arm_assets.attach_id) bone·pos·scale, 메시 = 원작 raw/ARMS/<모델>.smd (arm_assets model_src 판).
  부품 월드 = 뼈 월드 × 이동(pos) × 크기(scale) × 메시 (회전 없음, 02-무기_부착_분석.md §4.5). bone 없음(탑승) = 캐릭터 원점.
리메이크 쪽 (Unity 가 실제로 쓰는 파일·값):
  캐릭터 = Unity 에 반입된 glb(Art/LookdevSamples/Models/Characters/male_base·female_base), 무기 = Art/Weapons/<판>/<모델>.glb
  (없으면 원본 glb), glTFast 축 변환(노드 이동 x 부호, 회전 y·z 부호, 정점 x 부호 — NodeExtension.cs) 그대로 계산.
  부착 = WeaponLook 이 읽는 armsinfo.txt 의 pos·scale 을 CharacterView.SetWeapon 처럼 localPosition·localScale, 회전 0.
  bone 없음 = 캐릭터 모델(Model) 원점. 스킨 메시는 glb 의 기본 자세 뼈 × inverseBindMatrices 로 실제 스키닝.
  Unity 결과를 원작 좌표로 되돌려(x→-x, z→-z: glb Z 뒤집기 + glTFast X 뒤집기) 정점마다 가장 가까운 원작 정점과 거리 비교.
  CharacterView·WeaponLook 코드가 이 계산의 가정과 다르게 바뀌면(부모·회전·Dummy 초기화·열 번호) 그것도 불일치로 냄.

결과: 불일치 0 이어야 함 (허용 1mm). 부품마다 뼈·원작 pos·Unity pos·부품 원점 위치(원작 좌표) 한 줄.
사용: python -I tools/data/check_arm_attach.py [--verbose] [--id 20003]   (03.Dev/ghostx 에서, numpy 필요 없음)
check_arm_assets.py 가 끝에 이 검사도 부름.
"""
import csv
import json
import math
import os
import re
import struct
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.normpath(os.path.join(HERE, "..", ".."))
WORK = os.path.normpath(os.path.join(REPO, "..", ".."))
BLENDER = os.path.join(WORK, "02.Content", "00.Blender")
RAW = {"KR": os.path.join(BLENDER, "00.원본모델", "raw"), "CN": os.path.join(BLENDER, "02.중국판원본모델", "raw")}
GLB = {"KR": os.path.join(BLENDER, "00.원본모델", "glb"), "CN": os.path.join(BLENDER, "02.중국판원본모델", "glb")}
CLIENT = os.path.join(REPO, "client", "GhostXClient", "Assets", "_Project")
ARMSINFO = os.path.join(CLIENT, "Data", "Resources", "GhostXData", "armsinfo.txt")
UNITY_WEAPONS = os.path.join(CLIENT, "Art", "Weapons")
UNITY_CHARS = os.path.join(CLIENT, "Art", "LookdevSamples", "Models", "Characters")
CHARVIEW = os.path.join(CLIENT, "Scripts", "Client", "View", "CharacterView.cs")
WEAPONLOOK = os.path.join(CLIENT, "Scripts", "Client", "View", "WeaponLook.cs")
ASSETS = os.path.join(REPO, "data", "arm_assets.csv")
ITEMS = os.path.join(REPO, "data", "items.csv")
TOL = 0.001   # m
SEXES = (("남", "i11001.smd", "male_base.glb", "_assembled_male.glb"),
         ("여", "i21001.smd", "female_base.glb", "_assembled_female.glb"))


def say(*a):
    s = " ".join(str(x) for x in a)
    sys.stdout.buffer.write((s + "\n").encode(sys.stdout.encoding or "utf-8", "replace"))


def read_csv(path):
    with open(path, encoding="utf-8-sig") as f:
        return list(csv.DictReader(l for l in f if not l.startswith("#")))


# ── 4×4 행렬 (행 우선, 열 벡터) ──────────────────────────────────────
def mul(a, b):
    return [[sum(a[i][k] * b[k][j] for k in range(4)) for j in range(4)] for i in range(4)]


def qrot(x, y, z, w):
    return [[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
            [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
            [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]]


def trs(t=(0, 0, 0), q=(0, 0, 0, 1), s=(1, 1, 1)):
    n = math.sqrt(sum(c * c for c in q)) or 1.0
    r = qrot(*(c / n for c in q))
    return [[r[0][0] * s[0], r[0][1] * s[1], r[0][2] * s[2], t[0]],
            [r[1][0] * s[0], r[1][1] * s[1], r[1][2] * s[2], t[1]],
            [r[2][0] * s[0], r[2][1] * s[1], r[2][2] * s[2], t[2]],
            [0, 0, 0, 1]]


def apply(m, p):
    return tuple(m[i][0] * p[0] + m[i][1] * p[1] + m[i][2] * p[2] + m[i][3] for i in range(3))


# ── 원작 SMD (smdlib.parse 와 같은 배치) ──────────────────────────────
def smd(path):
    d = open(path, "rb").read()
    u = lambda p: struct.unpack_from("<I", d, p)[0]
    nb = u(0x8A)
    bones = []
    for i in range(nb):
        b = 0x8E + i * 0xBA
        par = struct.unpack_from("<i", d, b + 0x82)[0]
        f = struct.unpack_from("<7f", d, b + 0x92)
        bones.append((d[b:b + 65].split(b"\0")[0].decode("cp949", "replace"), par, f[:3], f[3:]))
    p = 0x8E + nb * 0xBA
    p += 4 + u(p) * 141
    nv = u(p)
    allpos = [struct.unpack_from("<3f", d, p + 4 + 12 * i) for i in range(nv)]
    p += 4 + 12 * nv
    p += 4 + 12 * u(p)                                   # 법선
    nt = u(p)
    used = sorted({struct.unpack_from("<H", d, p + 4 + 10 * i)[0] for i in range(nt)})   # 면이 쓰는 정점 (glb 와 같은 집합)
    pos = [allpos[i] for i in used if i < nv]
    world = []
    for name, par, t, q in bones:
        m = trs(t, q)
        world.append(m if par < 0 else mul(world[par], m))
    return {b[0]: world[i] for i, b in enumerate(bones)}, pos


# ── glb (Unity glTFast 가 만드는 모습으로) ────────────────────────────
class Glb:
    def __init__(self, path):
        b = open(path, "rb").read()
        n = struct.unpack_from("<I", b, 12)[0]
        self.j = json.loads(b[20:20 + n])
        self.bin = b[20 + n + 8:]
        nodes = self.j["nodes"]
        self.parent = {}
        for i, nd in enumerate(nodes):
            for c in nd.get("children", []):
                self.parent[c] = i
        self._g, self._u = {}, {}

    def acc(self, i):
        a = self.j["accessors"][i]
        v = self.j["bufferViews"][a["bufferView"]]
        comp = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4, "MAT4": 16}[a["type"]]
        fmt = {5126: "f", 5125: "I", 5123: "H", 5121: "B"}[a["componentType"]]
        size = struct.calcsize("<" + fmt)
        stride = v.get("byteStride", size * comp)
        base = v.get("byteOffset", 0) + a.get("byteOffset", 0)
        return [struct.unpack_from("<%d%s" % (comp, fmt), self.bin, base + k * stride) for k in range(a["count"])]

    def local(self, i, unity):
        nd = self.j["nodes"][i]
        t = nd.get("translation", [0, 0, 0])
        q = nd.get("rotation", [0, 0, 0, 1])
        s = nd.get("scale", [1, 1, 1])
        if unity:   # glTFast NodeExtension: -translation[0], rotation (x, -y, -z, w)
            t, q = (-t[0], t[1], t[2]), (q[0], -q[1], -q[2], q[3])
        return trs(t, q, s)

    def world(self, i, unity):
        cache = self._u if unity else self._g
        if i not in cache:
            m = self.local(i, unity)
            cache[i] = mul(self.world(self.parent[i], unity), m) if i in self.parent else m
        return cache[i]

    def node(self, name):
        for i, nd in enumerate(self.j["nodes"]):
            if nd.get("name") == name:
                return i
        return None

    def unity_points(self):
        """메시 정점 (Unity 모델 공간, 기본 자세 스키닝 포함)"""
        out = []
        for i, nd in enumerate(self.j["nodes"]):
            if "mesh" not in nd:
                continue
            for prim in self.j["meshes"][nd["mesh"]]["primitives"]:
                P = self.acc(prim["attributes"]["POSITION"])
                if "skin" in nd:
                    sk = self.j["skins"][nd["skin"]]
                    ibm = [[[m[c * 4 + r] for c in range(4)] for r in range(4)] for m in self.acc(sk["inverseBindMatrices"])]
                    jm = [mul(self.world(jn, False), ibm[k]) for k, jn in enumerate(sk["joints"])]
                    J = self.acc(prim["attributes"]["JOINTS_0"])
                    W = self.acc(prim["attributes"]["WEIGHTS_0"])
                    pts = []
                    for p, js, ws in zip(P, J, W):
                        q = [0.0, 0.0, 0.0]
                        for jj, ww in zip(js, ws):
                            if ww:
                                a = apply(jm[jj], p)
                                q = [q[0] + ww * a[0], q[1] + ww * a[1], q[2] + ww * a[2]]
                        pts.append(tuple(q))
                    P = pts
                else:
                    m = self.world(i, False)
                    P = [apply(m, p) for p in P]
                out += [(-p[0], p[1], p[2]) for p in P]   # glTF → Unity (glTFast 정점 x 부호)
        return out

    def scene_roots(self):
        return [self.j["nodes"][i].get("name", "") for i in self.j["scenes"][self.j.get("scene", 0)]["nodes"]]


CELL = 0.01


def nearest_max(src, dst):
    """src 각 점에서 dst 의 가장 가까운 점까지 거리의 최댓값 (1cm 격자 해시, 이웃 칸에 없으면 inf = 1cm 넘게 어긋남)"""
    grid = {}
    for p in dst:
        grid.setdefault(tuple(int(math.floor(c / CELL)) for c in p), []).append(p)
    worst = 0.0
    for p in src:
        k = tuple(int(math.floor(c / CELL)) for c in p)
        best = None
        for dx in (-1, 0, 1):
            for dy in (-1, 0, 1):
                for dz in (-1, 0, 1):
                    for q in grid.get((k[0] + dx, k[1] + dy, k[2] + dz), ()):
                        dd = (p[0] - q[0]) ** 2 + (p[1] - q[1]) ** 2 + (p[2] - q[2]) ** 2
                        if best is None or dd < best:
                            best = dd
        if best is None:
            return float("inf")
        worst = max(worst, math.sqrt(best))
    return worst


def f3(text, default):
    p = text.split()
    try:
        return tuple(float(x) for x in p) if len(p) == 3 else default
    except ValueError:
        return default


def armsinfo_orig():
    s = open(os.path.join(RAW["CN"], "Config", "list_armsinfo.xml"), "rb").read().decode("gb2312", "replace")
    out = {}
    for m in re.finditer(r"<(x[apbc])\s+([^>]*?)/?>", s):
        attrs = dict(re.findall(r'(\w+)="([^"]*)"', m.group(2)))
        wid = attrs.get("id", "").strip()
        if wid.isdigit() and (m.group(1), wid) not in out:
            out[(m.group(1), wid)] = attrs
    return out


def code_assumptions():
    """이 검사가 흉내 내는 클라 코드가 그대로인지 (바뀌면 계산이 틀리므로 불일치로)"""
    bad = []
    cv = open(CHARVIEW, encoding="utf-8").read()
    wl = open(WEAPONLOOK, encoding="utf-8").read()
    need = [
        (cv, r"string\.IsNullOrEmpty\(part\.Bone\)\s*\?\s*model\s*:\s*FindDeep\(model,\s*part\.Bone\)", "CharacterView: 부모 = 뼈 없음이면 Model, 아니면 그 뼈"),
        (cv, r"go\.transform\.localPosition\s*=\s*part\.Pos;", "CharacterView: localPosition = part.Pos"),
        (cv, r"go\.transform\.localRotation\s*=\s*Quaternion\.identity;", "CharacterView: 회전 없음"),
        (cv, r"go\.transform\.localScale\s*=\s*part\.Scale;", "CharacterView: localScale = part.Scale"),
        (wl, r"var pos = V3\(c\[4\]", "WeaponLook: pos = 5번째 열"),
        (wl, r"var scale = V3\(c\[5\]", "WeaponLook: scale = 6번째 열"),
        (wl, r"Model = entry\.ModelKey\(c\[2\]\),\s*Bone = c\[3\],\s*Pos = pos,\s*Scale = scale", "WeaponLook: 표 값을 바꾸지 않고 그대로 씀"),
    ]
    for text, pat, what in need:
        if not re.search(pat, text):
            bad.append(f"코드 가정이 바뀜 — {what} (이 검사 계산을 코드에 맞게 고칠 것)")
    # CharacterView 의 Dummy 루트 초기화: 무기 prefab 의 자식이 하나뿐이고 이름이 Dummy 면 회전·위치를 0 으로 → 아래에서 해당 glb 를 불일치로
    return bad, bool(re.search(r'root\.name\.StartsWith\("Dummy"\)', cv))


def main():
    verbose = "--verbose" in sys.argv
    only = sys.argv[sys.argv.index("--id") + 1] if "--id" in sys.argv else None
    bad, notes = [], []
    cbad, dummy_reset = code_assumptions()
    bad += cbad
    table = {r["remake_id"]: r for r in read_csv(ASSETS)}
    weapons = [r["id"] for r in read_csv(ITEMS) if r.get("type") == "weapon"]
    if only:
        weapons = [w for w in weapons if w == only]
    att = armsinfo_orig()
    rows = {}
    head = open(ARMSINFO, encoding="utf-8").read()
    if "# 좌표: pos = Unity 뼈 로컬" not in head:
        bad.append("armsinfo.txt 가 옛 형식(원작 축) → python -I tools/data/gen_armsinfo.py")
    for line in head.splitlines():
        line = line.strip()
        if not line or line.startswith("#"):
            continue
        c = line.split("|")
        rows.setdefault(c[1], []).append(c)

    chars = []
    for sex, smd_name, unity_name, src_name in SEXES:
        ow, _ = smd(os.path.join(RAW["KR"], "Character", smd_name))
        up = os.path.join(UNITY_CHARS, unity_name)
        if not os.path.isfile(up):
            notes.append(f"Unity 캐릭터 {unity_name} 없음 → 원본 {src_name} 로 계산")
            up = os.path.join(GLB["KR"], "Character", src_name)
        chars.append((sex, ow, Glb(up)))

    glb_cache, smd_cache = {}, {}
    n_parts = 0
    for wid in weapons:
        a = table.get(wid)
        if a is None:
            bad.append(f"{wid}: arm_assets.csv 에 없음")
            continue
        src, aid = a["model_src"], a["attach_id"]
        for part in ("xa", "xb", "xc"):
            model = a[part]
            o = att.get((part, aid)) if aid else None
            r = [c for c in rows.get(wid, []) if c[0] == part]
            if not model or o is None:
                if r:
                    bad.append(f"{wid} {part}: 원작에 부착 항목이 없는데 armsinfo.txt 에 있음")
                continue
            if len(r) != 1:
                bad.append(f"{wid} {part}: armsinfo.txt 줄 {len(r)}개 (1개여야 함)")
                continue
            _, _, rmodel, rbone, rpos, rscale = r[0][:6]
            if rmodel != model:
                bad.append(f"{wid} {part}: armsinfo 모델 {rmodel} ≠ arm_assets {model}")
            obone = o.get("bone", "").strip()
            opos, oscale = f3(o.get("pos", ""), (0.0, 0.0, 0.0)), f3(o.get("scale", ""), (1.0, 1.0, 1.0))
            upos, uscale = f3(rpos, None), f3(rscale, None)
            if upos is None or uscale is None:
                bad.append(f"{wid} {part}: armsinfo pos/scale 형식 다름 '{rpos}' '{rscale}'")
                continue
            if rbone != obone:
                bad.append(f"{wid} {part}: 뼈 {rbone or '(없음)'} ≠ 원작 {obone or '(없음)'}")
                continue
            # 메시: 원작 SMD / Unity glb
            key = (src, model)
            if key not in smd_cache:
                sp = os.path.join(RAW[src], "ARMS", model + ".smd")
                smd_cache[key] = smd(sp)[1] if os.path.isfile(sp) else None
            up = os.path.join(UNITY_WEAPONS, src, model + ".glb")
            if not os.path.isfile(up):
                up = os.path.join(GLB[src], "ARMS", model + ".glb")
                notes.append(f"{wid} {part}: Unity 반입 glb 없음 → 원본 glb 로 계산 ({src}/{model})")
            if key not in glb_cache:
                glb_cache[key] = Glb(up) if os.path.isfile(up) else None
            opts, g = smd_cache[key], glb_cache[key]
            if opts is None or g is None:
                bad.append(f"{wid} {part}: 모델 파일 없음 ({src}/{model} smd {'있음' if opts else '없음'}, glb {'있음' if g else '없음'})")
                continue
            roots = g.scene_roots()
            if dummy_reset and len(roots) == 1 and roots[0].startswith("Dummy"):
                bad.append(f"{wid} {part}: glb 루트가 {roots[0]} 하나 → CharacterView 가 회전·위치를 0 으로 바꿔 원작과 달라짐")
            upts = g.unity_points()
            for sex, ow, cg in chars:
                n_parts += 1
                if obone:
                    if obone not in ow:
                        bad.append(f"{wid} {part} {sex}: 원작 캐릭터에 뼈 {obone} 없음")
                        continue
                    bi = cg.node(obone)
                    if bi is None:
                        bad.append(f"{wid} {part} {sex}: Unity 캐릭터 glb 에 뼈 {obone} 없음")
                        continue
                    ob, ub = ow[obone], cg.world(bi, True)
                else:
                    ob = ub = trs()
                om = mul(ob, trs(opos, (0, 0, 0, 1), oscale))
                um = mul(ub, trs(upos, (0, 0, 0, 1), uscale))
                o_world = [apply(om, p) for p in opts]
                u_world = [(-q[0], q[1], -q[2]) for q in (apply(um, p) for p in upts)]   # Unity → 원작 좌표
                d1 = nearest_max(u_world, o_world)
                d2 = nearest_max(o_world, u_world)
                oo = apply(om, (0, 0, 0))
                uo = apply(um, (0, 0, 0))
                uo = (-uo[0], uo[1], -uo[2])
                line = (f"{wid} {a['name']} {part} {sex}: 뼈 {obone or '(원점)'} · 원작 pos {opos} → Unity pos {upos} · scale {uscale}"
                        f" · 부품 원점(원작 좌표) 원작 ({oo[0]:.3f},{oo[1]:.3f},{oo[2]:.3f}) 리메이크 ({uo[0]:.3f},{uo[1]:.3f},{uo[2]:.3f})"
                        f" · 정점 최대 차 {'1cm 넘음' if math.isinf(max(d1, d2)) else '%.2fmm' % (max(d1, d2) * 1000)}")
                if max(d1, d2) > TOL:
                    bad.append(line)
                elif verbose or only:
                    say("  ✓", line)

    say(f"요괴병기 부착 위치 검사: items.csv 요괴병기 {len(weapons)}종 × 남녀 = 부품 {n_parts}개 (허용 {TOL * 1000:.0f}mm)")
    say(f"부착 불일치 {len(bad)}")
    for b in bad:
        say("  ✗", b)
    for n in notes:
        say("  ·", n)
    return bad


if __name__ == "__main__":
    sys.exit(1 if main() else 0)
