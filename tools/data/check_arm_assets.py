"""요괴병기 에셋 매핑 검사 — 모든 요괴병기의 모델·부착·초상이 같은 원작 무기를 가리키는지, 파일이 있는지.

data/arm_assets.csv 를 원작 자료에서 **따로 다시 계산한 값**과 맞춰 본다 (생성 도구의 실수도 잡게):
  1. 빠짐: master/arms.csv 260종·data/items.csv 의 weapon 전부가 표에 있는지
  2. 출처·원작 ID: master source + id_remap.csv 로 다시 계산 → origin·orig_id 같은지
  3. 모델: xp/xa/xb/xc = master 값, 파일 이름의 번호 = 원작 ID, model_src 판의 glb 파일이 있는지
  4. 부착: attach_id = 원작 ID, 생성된 armsinfo.txt 의 줄이 원작 list_armsinfo(attach_id) 값·표의 모델 이름과 같은지
  5. 초상: origin 판의 list_arm.xml 에서 원작 ID 의 png="열 행" 을 다시 읽어 시트(행//10+1)·칸(행%10) 같은지,
           원작 시트 파일·클라 반입 시트(hud/<sheet>.png)가 있는지, 그 칸이 비어 있지 않은지(투명 아님)
  6. 코드: 클라·도구에 리메이크 ID 로 원작 파일 이름을 직접 만드는 코드(예 $"xp{id}", arm_png, pet_list1 : pet_list2)가 없는지
  7. 스킬 아이콘 (FIX-7, data/skill_assets.csv): 출처·원작 ID 다시 계산, 원작 판 스킬 표(한국판 list_skill.gml / 중국판 list_skill.xml)
           png="열 행" → 칸 56×50, 실제 시트 크기로 줄 수(1024 → 20줄)를 구해 시트(행//20)·칸(행%20) 같은지,
           원작·클라 반입 시트와 manifest 원본 크기, 밝은·어두운 칸이 비어 있지 않은지, 예전 직결 코드(skill_png) 없는지
  8. 요괴병기 스킬 슬롯: weapon_skills.csv 가 arm_assets 출처 판·원작 ID 의 list_arm skill 8칸과 같은지 (+ 코드 직결 검사:
           tools 에서 '<arm id="%d"' 처럼 리메이크 ID 로 원작 list_arm 을 바로 찾는 패턴)
  9. 부착 위치 (check_arm_attach.py): items.csv 요괴병기 × 남녀 부품마다 원작 위치 ↔ Unity 위치 정점 단위 대조 (허용 1mm)
결과: 불일치 N (0 이어야 함) + 원작 자료 결손(원작에 애초에 없는 것 — 불일치 아님) 목록.

사용: python -I tools/data/check_arm_assets.py [--kit-image out.png] [--kit-skill-image out.png]
  --kit-image: 테스트 키트 12종의 [초상 칸 | 모델 렌더(블렌더 갤러리) | xp 텍스처] 를 한 장으로 (ffmpeg 필요)
  --kit-skill-image: 테스트 키트 12종 × 스킬 슬롯 8칸 아이콘을 원작 시트에서 잘라 한 장으로 (ffmpeg 필요)
"""
import csv
import os
import re
import struct
import subprocess
import sys
import zlib

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.normpath(os.path.join(HERE, "..", ".."))
WORK = os.path.normpath(os.path.join(REPO, "..", ".."))
MASTER = os.path.join(WORK, "02.Content", "02.중국판_컨텐츠", "master")
BLENDER = os.path.join(WORK, "02.Content", "00.Blender")
RAW = {"KR": os.path.join(BLENDER, "00.원본모델", "raw"), "CN": os.path.join(BLENDER, "02.중국판원본모델", "raw")}
GLB = {"KR": os.path.join(BLENDER, "00.원본모델", "glb", "ARMS"), "CN": os.path.join(BLENDER, "02.중국판원본모델", "glb", "ARMS")}
ENC = {"KR": "cp949", "CN": "gb2312"}
ASSETS = os.path.join(REPO, "data", "arm_assets.csv")
ITEMS = os.path.join(REPO, "data", "items.csv")
CLIENT = os.path.join(REPO, "client", "GhostXClient", "Assets", "_Project")
ARMSINFO = os.path.join(CLIENT, "Data", "Resources", "GhostXData", "armsinfo.txt")
HUD = os.path.join(CLIENT, "Art", "OriginalUI", "Resources", "GhostXOriginalUI", "hud")
GALLERY = os.path.join(BLENDER, "블렌더_갤러리_data", "yokai.js")
KIT = [10001, 10002, 10010, 10011, 20001, 20002, 20017, 20018, 30001, 30002, 30021, 30025]


def say(*a):
    s = " ".join(str(x) for x in a)
    sys.stdout.buffer.write((s + "\n").encode(sys.stdout.encoding or "utf-8", "replace"))


def read_csv(path):
    with open(path, encoding="utf-8-sig") as f:
        return list(csv.DictReader(l for l in f if not l.startswith("#")))


def list_arm(origin):
    s = open(os.path.join(RAW[origin], "interface", "list_arm.xml"), "rb").read().decode(ENC[origin], "replace")
    return {i: (int(c), int(r)) for i, c, r in re.findall(r'<arm id="(\d+)"[^>]*?\spng="(\d+) (\d+)"', s)}


def armsinfo_orig():
    s = open(os.path.join(RAW["CN"], "Config", "list_armsinfo.xml"), "rb").read().decode("gb2312", "replace")
    out = {}
    for m in re.finditer(r"<(x[apbc])\s+([^>]*?)/?>", s):
        attrs = dict(re.findall(r'(\w+)="([^"]*)"', m.group(2)))
        wid = attrs.get("id", "").strip()
        if wid.isdigit() and (m.group(1), wid) not in out:
            out[(m.group(1), wid)] = attrs
    return out


def norm3(text, default):
    p = text.split()
    try:
        return " ".join(str(float(x)) for x in p) if len(p) == 3 else default
    except ValueError:
        return default


class Png:
    """8·16비트 RGBA/RGB 비월 PNG 만 (원작 pet_list·xp 텍스처 형식)"""

    def __init__(self, path):
        b = open(path, "rb").read()
        self.w, self.h, depth, ctype, _, _, inter = struct.unpack(">IIBBBBB", b[16:29])
        if depth not in (8, 16) or ctype not in (2, 6) or inter:
            raise ValueError(f"지원 안 하는 PNG 형식 {path} (depth {depth}, type {ctype}, interlace {inter})")
        self.alpha = ctype == 6
        self.bpp = (4 if ctype == 6 else 3) * depth // 8
        self.aoff = self.bpp - depth // 8          # 알파 채널(16비트면 위 바이트) 위치
        data, i = b"", 8
        while i < len(b):
            n, t = struct.unpack(">I4s", b[i:i + 8])
            if t == b"IDAT":
                data += b[i + 8:i + 8 + n]
            i += 12 + n
        raw, stride, bpp = zlib.decompress(data), self.w * self.bpp, self.bpp
        rows, prev, pos = [], bytearray(stride), 0
        for _ in range(self.h):
            f, line = raw[pos], bytearray(raw[pos + 1:pos + 1 + stride])
            pos += 1 + stride
            for x in range(stride):
                a = line[x - bpp] if x >= bpp else 0
                up, c = prev[x], prev[x - bpp] if x >= bpp else 0
                if f == 1:
                    line[x] = (line[x] + a) & 255
                elif f == 2:
                    line[x] = (line[x] + up) & 255
                elif f == 3:
                    line[x] = (line[x] + ((a + up) >> 1)) & 255
                elif f == 4:
                    p = a + up - c
                    pa, pb, pc = abs(p - a), abs(p - up), abs(p - c)
                    line[x] = (line[x] + (a if pa <= pb and pa <= pc else up if pb <= pc else c)) & 255
            rows.append(bytes(line))
            prev = line
        self.rows = rows

    def opaque_ratio(self, x0, y0, w, h):
        if not self.alpha:
            return 1.0
        n = 0
        for y in range(y0, y0 + h):
            r = self.rows[y]
            n += sum(1 for x in range(x0, x0 + w) if r[x * self.bpp + self.aoff] > 16)
        return n / float(w * h)


def main():
    kit_image = sys.argv[sys.argv.index("--kit-image") + 1] if "--kit-image" in sys.argv else None
    skill_image = sys.argv[sys.argv.index("--kit-skill-image") + 1] if "--kit-skill-image" in sys.argv else None
    bad, gaps = [], []
    rows = read_csv(ASSETS)
    table = {r["remake_id"]: r for r in rows}
    master = {r["id"]: r for r in read_csv(os.path.join(MASTER, "arms.csv"))}
    remap = {r["new_id"]: r["cn_id"] for r in read_csv(os.path.join(MASTER, "id_remap.csv"))
             if r["table"] == "arms" and r["new_id"] and r["cn_id"]}
    png = {"KR": list_arm("KR"), "CN": list_arm("CN")}
    att = armsinfo_orig()

    # 1. 빠짐
    for i in master:
        if i not in table:
            bad.append(f"{i}: master/arms.csv 에 있는데 arm_assets.csv 에 없음")
    weapons = [r["id"] for r in read_csv(ITEMS) if r.get("type") == "weapon"]
    for i in weapons:
        if i not in table:
            bad.append(f"{i}: items.csv 요괴병기인데 arm_assets.csv 에 없음")

    sheets = {}
    for rid, a in table.items():
        m = master.get(rid)
        if m is None:
            bad.append(f"{rid}: arm_assets.csv 에만 있고 master 에 없음")
            continue
        # 2. 출처·원작 ID
        origin = {"둘다": "KR", "한국판": "KR", "중국판": "CN"}.get(m["source"].strip())
        orig = remap.get(rid, rid) if origin == "CN" else rid
        if a["origin"] != origin or a["orig_id"] != orig:
            bad.append(f"{rid}: 출처·원작 ID 가 {a['origin']}/{a['orig_id']} — 다시 계산하면 {origin}/{orig}")
            continue
        # 3. 모델
        if a["model_src"] != origin:
            bad.append(f"{rid}: 모델 판 {a['model_src']} ≠ 출처 {origin}")
        for part in ("xp", "xa", "xb", "xc"):
            f = a[part]
            if f != m[part].strip():
                bad.append(f"{rid}: {part} 모델 {f} ≠ master {m[part]}")
            if not f:
                continue
            if f != part + orig:
                bad.append(f"{rid}: {part} 모델 파일 {f} 의 번호가 원작 ID {orig} 와 다름")
            if not os.path.isfile(os.path.join(GLB[a["model_src"]], f + ".glb")):
                bad.append(f"{rid}: 모델 파일 없음 {a['model_src']} glb/ARMS/{f}.glb")
        # 4. 부착 (원작 표 존재 여부)
        has_att = any((p, orig) in att for p in ("xa", "xb", "xc", "xp"))
        if a["attach_id"] not in ("", orig):
            bad.append(f"{rid}: 부착 항목 {a['attach_id']} ≠ 원작 ID {orig}")
        if has_att and not a["attach_id"]:
            bad.append(f"{rid}: 원작 부착 표에 {orig} 가 있는데 표가 비움")
        if not has_att:
            gaps.append(f"{rid} {a['name']}: 원작 부착 표(list_armsinfo)에 {orig} 없음 → 손 무기 안 그림")
        else:
            for part in ("xa", "xb", "xc"):
                if bool(a[part]) != ((part, orig) in att):
                    gaps.append(f"{rid} {a['name']}: {part} 모델 {'있음' if a[part] else '없음'} · 원작 부착 항목 {'있음' if (part, orig) in att else '없음'} (원작 자료끼리 안 맞음)")
        # 5. 초상
        cell = png[origin].get(orig)
        if cell is None:
            if a["portrait_sheet"]:
                bad.append(f"{rid}: 원작 {origin} list_arm 에 {orig} 초상이 없는데 표에 {a['portrait_sheet']}")
            else:
                gaps.append(f"{rid} {a['name']}: 원작 {origin} list_arm 에 초상 없음 (미등재)")
            continue
        col, row = cell
        want = (("pet_list" if origin == "KR" else "cn_pet_list") + str(row // 10 + 1), str(col), str(row % 10))
        got = (a["portrait_sheet"], a["portrait_col"], a["portrait_row"])
        if got != want:
            bad.append(f"{rid}: 초상 {got} ≠ 원작 {origin} list_arm png '{col} {row}' → {want}")
            continue
        src_name = want[0][3:] if want[0].startswith("cn_") else want[0]
        src = os.path.join(RAW[origin], "interface", src_name + ".png")
        if not os.path.isfile(src):
            bad.append(f"{rid}: 원작 초상 시트 없음 {src}")
            continue
        if not os.path.isfile(os.path.join(HUD, want[0] + ".png")):
            bad.append(f"{rid}: 클라에 초상 시트 {want[0]}.png 가 반입 안 됨 → python -I tools/ui/import_hud_assets.py")
        if src not in sheets:
            sheets[src] = Png(src)
        if sheets[src].opaque_ratio(col * 128, (row % 10) * 128, 128, 128) < 0.05:
            bad.append(f"{rid}: 초상 칸 {want} 이 비어 있음 (투명)")

    # 4'. 생성된 armsinfo.txt ↔ 표·원작
    seen = set()
    for line in open(ARMSINFO, encoding="utf-8"):
        line = line.strip()
        if not line or line.startswith("#"):
            continue
        c = line.split("|")
        if len(c) != 7:
            bad.append(f"armsinfo.txt 형식 다름 (7칸이어야 함 — pos 는 Unity 축, 끝 칸 = 원작 pos): {line}")
            continue
        part, rid, model, bone, upos, scale, pos = c
        # 2026-11-27 ATTACH2: Unity 축 pos = 원작 (x,y,z) → (-x,y,-z). 실제 위치 대조는 check_arm_attach.py
        ux, uy, uz = (float(v) for v in pos.split())
        if [float(v) for v in upos.split()] != [-ux, uy, -uz]:
            bad.append(f"armsinfo.txt {rid} {part}: Unity pos {upos} ≠ 원작 {pos} 의 (-x,y,-z)")
        a = table.get(rid)
        if a is None:
            bad.append(f"armsinfo.txt {rid}: 매핑 표에 없는 요괴병기")
            continue
        o = att.get((part, a["attach_id"]))
        if model != a[part]:
            bad.append(f"armsinfo.txt {rid} {part}: 모델 {model} ≠ 표 {a[part]}")
        if o is None:
            bad.append(f"armsinfo.txt {rid} {part}: 원작 부착 표에 ({part}, {a['attach_id']}) 없음")
        elif (bone, pos, scale) != (o.get("bone", "").strip(), norm3(o.get("pos", ""), "0.0 0.0 0.0"), norm3(o.get("scale", ""), "1.0 1.0 1.0")):
            bad.append(f"armsinfo.txt {rid} {part}: 값이 원작 {a['attach_id']} 와 다름")
        seen.add((part, rid))
    for rid, a in table.items():
        for part in ("xa", "xb", "xc"):
            if a[part] and a["attach_id"] and (part, a["attach_id"]) in att and (part, rid) not in seen:
                bad.append(f"armsinfo.txt 에 {rid} {part} 가 빠짐 → python -I tools/data/gen_armsinfo.py")

    # 6. 리메이크 ID → 원작 파일 직결 코드
    # 마지막 둘: 리메이크 요괴병기 ID 를 숫자로 끼워 원작 list_arm 을 바로 찾는 정규식 (gen_weapon_skills 예전 방식)
    pat = re.compile(r'\$"x[apbc]\{|"x[apbc]"\s*\+\s*\w*[iI]d|arm_png|"pet_list1"\s*:\s*"pet_list2"|<arm id="%d"|<arm id="\{')
    for base in (os.path.join(CLIENT, "Scripts"), os.path.join(CLIENT, "Editor"), os.path.join(REPO, "tools")):
        for dp, _, fs in os.walk(base):
            for fn in fs:
                if not fn.endswith((".cs", ".py")) or fn == os.path.basename(__file__):
                    continue
                p = os.path.join(dp, fn)
                for n, l in enumerate(open(p, encoding="utf-8", errors="replace"), 1):
                    if pat.search(l) and "예전" not in l and "2026-11-26" not in l:
                        bad.append(f"코드 {os.path.relpath(p, REPO)}:{n}: 리메이크 ID 로 원작 파일을 직접 찾음 → ArmAssets/arm_assets.csv 를 쓸 것: {l.strip()}")

    say(f"요괴병기 {len(table)}종 (items.csv 요괴병기 {len(weapons)}종 포함) 검사")
    say(f"불일치 {len(bad)}")
    for b in bad:
        say("  ✗", b)
    say(f"원작 자료 결손 {len(gaps)} (원작에 애초에 없음 — 매핑 불일치 아님)")
    for g in gaps:
        say("  ·", g)

    sbad, sgaps, stable = check_skills()
    say(f"스킬 아이콘 {len(stable)}개 검사 — 불일치 {len(sbad)}")
    for b in sbad:
        say("  ✗", b)
    say(f"스킬 원작 아이콘 결손 {len(sgaps)} (원작에 없음·리메이크 전용 — 매핑 불일치 아님)")
    for g in sgaps:
        say("  ·", g)

    # 9. 부착 위치 (2026-11-27 ATTACH2): 원작 SMD 뼈·메시 + list_armsinfo ↔ Unity glb + armsinfo.txt 를 실제로 계산해 대조
    sys.path.insert(0, HERE)
    import check_arm_attach
    abad = check_arm_attach.main()

    if kit_image:
        make_kit_image(table, kit_image)
    if skill_image:
        make_kit_skill_image(stable, skill_image)
    return 1 if (bad or sbad or abad) else 0


# ── 스킬 아이콘 (FIX-7) ──────────────────────────────────────────────
SKILL_ASSETS = os.path.join(REPO, "data", "skill_assets.csv")
SKILL_CELL = (56, 50)   # 원작 pet_skill.xml ID_PETSKILL_SPR_DEFENCE: skill_icon.png 56 100 112 150 = 열 1 행 2
SKILL_SHEETS = {"KR": ["skill_icon"], "CN": ["skill_icon", "skill_icon1"]}
SKILL_DARK = {"skill_icon": "skill_icon_dark", "skill_icon1": "skill_icon_dark1"}


def list_skill_orig(origin):
    if origin == "KR":   # 한국판 표는 .gml (0xE2 XOR cp949)
        s = bytes(x ^ 0xE2 for x in open(os.path.join(RAW["KR"], "interface", "list_skill.gml"), "rb").read()).decode("cp949", "replace")
    else:
        s = open(os.path.join(RAW["CN"], "interface", "list_skill.xml"), "rb").read().decode("utf-8", "replace")
    out = {}
    for i, c, r in re.findall(r'<skill id="(\d+)"[^>]*?\spng="(\d+) (\d+)"', s):
        out.setdefault(i, (int(c), int(r)))
    return out


def check_skills():
    """data/skill_assets.csv 를 원작 자료에서 따로 다시 계산한 값과 맞춤:
    빠짐(master·skills.csv·weapon_skills.csv) · 출처·원작 ID · 원작 png → 시트(실제 시트 높이 // 50 줄 단위)·칸 ·
    시트가 원작/클라(반입)에 있는지 · 칸이 비어 있지 않은지(밝은·어두운 둘 다) · 예전 직결 코드(skill_png) 없는지"""
    bad, gaps = [], []
    table = {r["remake_id"]: r for r in read_csv(SKILL_ASSETS)}
    master = {r["id"]: r for r in read_csv(os.path.join(MASTER, "skill.csv"))}
    remap = {r["new_id"]: r["cn_id"] for r in read_csv(os.path.join(MASTER, "id_remap.csv"))
             if r["table"].strip() == "skill" and r["new_id"] and r["cn_id"]}
    game = [r["id"] for r in read_csv(os.path.join(REPO, "data", "skills.csv"))]
    slots = [r["skill_id"] for r in read_csv(os.path.join(REPO, "data", "weapon_skills.csv")) if r["skill_id"] not in ("", "0")]
    png = {"KR": list_skill_orig("KR"), "CN": list_skill_orig("CN")}
    manifest = {}
    mpath = os.path.join(HUD, "manifest.txt")
    if os.path.isfile(mpath):
        for l in open(mpath, encoding="utf-8"):
            p = l.split()
            if len(p) == 3:
                manifest[p[0]] = (int(p[1]), int(p[2]))
    pngs = {}

    def sheet_png(origin, name):
        k = (origin, name)
        if k not in pngs:
            pngs[k] = Png(os.path.join(RAW[origin], "interface", name + ".png"))
        return pngs[k]

    for i in list(master) + game + slots:
        if i not in table:
            bad.append(f"스킬 {i}: skill_assets.csv 에 없음 → python -I tools/data/gen_skill_assets.py")
    for rid, a in table.items():
        m = master.get(rid)
        if m is None:
            if rid not in game:
                bad.append(f"스킬 {rid}: 표에만 있고 master·skills.csv 어디에도 없음")
            elif a["origin"] != "REMAKE" or a["sheet"]:
                bad.append(f"스킬 {rid}: 원작에 없는 스킬인데 표가 {a['origin']} {a['sheet']}")
            else:
                gaps.append(f"{rid} {a['name']}: 리메이크 전용 — 원작 아이콘 없음")
            continue
        origin = {"둘다": "KR", "한국판": "KR", "중국판": "CN"}.get(m["source"].strip())
        orig = remap.get(rid, rid) if origin == "CN" else rid
        if (a["origin"], a["orig_id"]) != (origin, orig):
            bad.append(f"스킬 {rid}: 출처·원작 ID 가 {a['origin']}/{a['orig_id']} — 다시 계산하면 {origin}/{orig}")
            continue
        src, cell = origin, png[origin].get(orig)
        # 원작 png "0 0" = 빈 칸. 한국판이 빈 칸이고 두 판 공통 스킬이면 같은 원작 ID 의 중국판 아이콘
        if cell == (0, 0) and origin == "KR" and m["source"].strip() == "둘다" and png["CN"].get(orig) not in (None, (0, 0)):
            src, cell = "CN", png["CN"][orig]
        if cell is None or cell == (0, 0):
            if a["sheet"]:
                bad.append(f"스킬 {rid}: 원작 {origin} 스킬 표에 {orig} 아이콘이 없는데(png {cell}) 표에 {a['sheet']}")
            else:
                gaps.append(f"{rid} {a['name']}: 원작 {origin} 스킬 표에 아이콘 없음" + (" (png '0 0' 빈 칸)" if cell else ""))
            continue
        if a["icon_src"] != src:
            bad.append(f"스킬 {rid}: 아이콘 판 {a['icon_src']} — 다시 계산하면 {src}")
            continue
        origin = src   # 이하 시트 계산은 아이콘을 가져오는 판 기준
        col, row = cell
        names = SKILL_SHEETS[origin]
        p0 = sheet_png(origin, names[0])
        cols, per = p0.w // SKILL_CELL[0], p0.h // SKILL_CELL[1]   # 실제 시트 크기에서 (1024 → 18열 × 20줄)
        k = row // per
        if col >= cols or k >= len(names):
            bad.append(f"스킬 {rid}: 원작 {origin} png '{col} {row}' 이 시트 밖 ({cols}열 × {per}줄 × {len(names)}장)")
            continue
        pre = "cn_" if origin == "CN" else ""
        want = (pre + names[k], pre + SKILL_DARK[names[k]], str(col), str(row % per))
        got = (a["sheet"], a["dark_sheet"], a["col"], a["row"])
        if got != want:
            bad.append(f"스킬 {rid} {a['name']}: 아이콘 {got} ≠ 원작 {origin} png '{col} {row}' → {want}")
            continue
        for nm in (names[k], SKILL_DARK[names[k]]):
            sp = sheet_png(origin, nm)
            if (sp.w, sp.h) != (p0.w, p0.h):
                bad.append(f"스킬 {rid}: 원작 시트 {nm} 크기 {sp.w}×{sp.h} 가 {names[0]} 와 다름")
            key = pre + nm
            if not os.path.isfile(os.path.join(HUD, key + ".png")):
                bad.append(f"스킬 {rid}: 클라에 아이콘 시트 {key}.png 가 반입 안 됨 → python -I tools/ui/import_hud_assets.py")
            elif manifest.get(key) != (sp.w, sp.h):
                bad.append(f"스킬 {rid}: 클라 manifest 의 {key} 원본 크기 {manifest.get(key)} ≠ 원작 {sp.w}×{sp.h}")
            if sp.opaque_ratio(col * SKILL_CELL[0], (row % per) * SKILL_CELL[1], *SKILL_CELL) < 0.05:
                bad.append(f"스킬 {rid} {a['name']}: 아이콘 칸 {key} 열{col} 행{row % per} 이 비어 있음 (투명)")

    # 요괴병기 스킬 슬롯 (weapon_skills.csv) ↔ arm_assets 출처 판·원작 ID 의 list_arm skill 8칸 (다시 계산)
    arms = {r["remake_id"]: r for r in read_csv(ASSETS)}
    skill_new = {r["cn_id"]: r["new_id"] for r in read_csv(os.path.join(MASTER, "id_remap.csv"))
                 if r["table"].strip() == "skill" and r["new_id"] and r["cn_id"]}
    arm_txt = {o: open(os.path.join(RAW[o], "interface", "list_arm.xml"), "rb").read().decode(ENC[o], "replace") for o in ("KR", "CN")}
    import json
    _t = open(os.path.join(WORK, "02.Content", "99.Etc", "01.GhostX_Encyclopedia", "data.js"), encoding="utf-8").read()
    dogam_arms = {str(x["id"]): x for x in json.loads(_t[_t.index("{"):_t.rstrip().rstrip(";").rindex("}") + 1])["nanobots"]["arms"]}
    have = {}
    for r in read_csv(os.path.join(REPO, "data", "weapon_skills.csv")):
        have.setdefault(r["weapon_id"], {})[r["slot"]] = r["skill_id"]
    # items.csv 요괴병기인데 슬롯이 하나도 없으면, 원작(도감)에도 스킬이 없는지 확인 (예: 탑승 더스트)
    for r in read_csv(ITEMS):
        if r.get("type") == "weapon" and r["id"] not in have:
            a = arms.get(r["id"])
            dg = dogam_arms.get(a["orig_id"]) if a else None
            if dg is not None and dg.get("skills"):
                bad.append(f"weapon_skills.csv {r['id']} {r['name']}: 슬롯이 없는데 도감에는 스킬 {len(dg['skills'])}개 (python -I tools/data/gen_weapon_skills.py)")
    for wid, got in have.items():
        a = arms.get(wid)
        if a is None:
            bad.append(f"weapon_skills.csv {wid}: arm_assets.csv 에 없는 요괴병기")
            continue
        m = re.search(r'<arm id="%s"[^>]*?\sskill="([^"]*)"' % re.escape(a["orig_id"]), arm_txt[a["origin"]])
        if m is None:
            bad.append(f"weapon_skills.csv {wid}: 원작 {a['origin']} list_arm 에 {a['orig_id']} 의 skill 없음")
            continue
        if a["origin"] == "CN":
            # 중국판 list_arm skill 은 대표 스킬 0~1칸 형식 → 한국판 8칸 형식 확정 자료 = 도감 data.js skills (순서대로 1~, 형태 전환만 8). 2026-11-27
            dg = dogam_arms.get(a["orig_id"])
            if dg is None:
                bad.append(f"weapon_skills.csv {wid}: 중국판 출신인데 도감 data.js 에 {a['orig_id']} 가 없음")
                continue
            want, n = {}, 0
            ids = [str(s[0]) for s in dg.get("skills") or []]
            ids += [x for x in [y for y in m.group(1).split() if y != "0"][:1] if x not in ids]   # + 중국판 대표 스킬 (도감 다음 칸)
            for s in ids:
                x = skill_new.get(s, s)
                if int(x) % 1000000 == 0:
                    want["8"] = x
                else:
                    n += 1
                    want[str(n)] = x
        else:
            want = {str(s): x for s, x in enumerate(m.group(1).split(), start=1) if x != "0"}
        if got != want:
            bad.append(f"weapon_skills.csv {wid} {a['name']}: 슬롯 {got} ≠ 원작 {a['origin']} {a['orig_id']} → {want} (python -I tools/data/gen_weapon_skills.py)")
    # 요괴병기 공격·방어 (items.csv atk·def) ↔ 같은 표 경유 원작 list_arm attack="a b"·defence (2026-11-26: 공격 = 원작 두 값의 가운데, 반올림)
    #   items.csv 에 skill 슬롯이 없는 요괴병기도 모두 (다른 병기·판으로 대신 찾지 않음)
    for r in read_csv(ITEMS):
        if r.get("type") != "weapon":
            continue
        a = arms.get(r["id"])
        if a is None:
            continue   # 위 1번 검사(빠짐)가 이미 잡음
        m = re.search(r'<arm id="%s"[^>]*?\sattack="([^"]*)"[^>]*?\sdefence="([^"]*)"' % re.escape(a["orig_id"]), arm_txt[a["origin"]])
        if m is None:
            bad.append(f"items.csv {r['id']} {r['name']}: 원작 {a['origin']} list_arm 에 {a['orig_id']} 의 attack/defence 없음")
            continue
        v = [int(x) for x in m.group(1).split()]
        want_atk, want_def = int((min(v) + max(v)) / 2 + 0.5), int(m.group(2))
        if (int(r["atk"]), int(r["def"])) != (want_atk, want_def):
            bad.append(f"items.csv {r['id']} {r['name']}: 공격·방어 {r['atk']}/{r['def']} ≠ 원작 {a['origin']} {a['orig_id']} attack \"{m.group(1)}\"·defence {m.group(2)} → {want_atk}/{want_def}")

    # "0 0 = 빈 칸" 규칙 근거: 두 판 모든 시트의 열 0 행 0 이 투명이어야 함
    for o, names in SKILL_SHEETS.items():
        for nm in names + [SKILL_DARK[n] for n in names]:
            if sheet_png(o, nm).opaque_ratio(0, 0, *SKILL_CELL) >= 0.05:
                bad.append(f"스킬 시트 {o} {nm} 의 열 0 행 0 이 비어 있지 않음 → 'png 0 0 = 빈 칸' 규칙이 틀림, gen_skill_assets.py 다시 볼 것")

    # 예전 직결 코드 (master png 를 한국판 skill_icon 에서 바로 자르던 것)
    pat = re.compile(r'skill_png|SkillPng')
    for base in (os.path.join(CLIENT, "Scripts"), os.path.join(CLIENT, "Editor"), os.path.join(REPO, "tools")):
        for dp, _, fs in os.walk(base):
            for fn in fs:
                if not fn.endswith((".cs", ".py")) or fn == os.path.basename(__file__):
                    continue
                p = os.path.join(dp, fn)
                for n, l in enumerate(open(p, encoding="utf-8", errors="replace"), 1):
                    if pat.search(l) and "예전" not in l and "2026-11-26" not in l:
                        bad.append(f"코드 {os.path.relpath(p, REPO)}:{n}: 스킬 아이콘을 표 없이 찾음 → SkillAssets/skill_assets.csv 를 쓸 것: {l.strip()}")
    return bad, gaps, table


def make_kit_skill_image(stable, out):
    """키트 12종 × 스킬 8칸(Q W E R Z X C V) 아이콘을 원작 시트에서 잘라 한 장 (줄 = 요괴병기). ffmpeg 필요"""
    import tempfile
    slots = {}
    for r in read_csv(os.path.join(REPO, "data", "weapon_skills.csv")):
        slots.setdefault(int(r["weapon_id"]), {})[int(r["slot"])] = r["skill_id"]
    with tempfile.TemporaryDirectory() as td:
        lines, labels = [], []
        for wi, kid in enumerate(KIT):
            cells = []
            for s in range(1, 9):
                sid = slots.get(kid, {}).get(s, "0")
                dst = os.path.join(td, f"{wi:02d}_{s}.png")
                a = stable.get(sid)
                if sid in ("", "0") or a is None or not a["sheet"]:
                    subprocess.run(["ffmpeg", "-loglevel", "error", "-y", "-f", "lavfi", "-i", "color=c=gray:s=112x100",
                                    "-frames:v", "1", dst])
                    cells.append((dst, f"{s}:-"))
                    continue
                name = a["sheet"][3:] if a["sheet"].startswith("cn_") else a["sheet"]
                src = os.path.join(RAW[a["origin"]], "interface", name + ".png")
                x, y = int(a["col"]) * 56, int(a["row"]) * 50
                subprocess.run(["ffmpeg", "-loglevel", "error", "-y", "-i", src, "-vf",
                                f"crop=56:50:{x}:{y},scale=112:100:flags=neighbor,format=rgba,pad=112:100:0:0:color=gray",
                                "-frames:v", "1", dst])
                cells.append((dst, f"{s}:{sid} {a['name']} [{a['origin']} {a['sheet']} c{a['col']} r{a['row']}]"))
            row = os.path.join(td, f"row{wi:02d}.png")
            inputs = sum((["-i", d] for d, _ in cells), [])
            subprocess.run(["ffmpeg", "-loglevel", "error", "-y", *inputs, "-filter_complex",
                            "".join(f"[{k}:v]format=rgb24[c{k}];" for k in range(8)) +
                            "".join(f"[c{k}]" for k in range(8)) + "hstack=8,pad=iw+4:ih+4:2:2:color=black", row])
            lines.append(row)
            labels.append(f"{kid} {table_name(kid)}  " + " | ".join(l for _, l in cells))
        inputs = sum((["-i", d] for d in lines), [])
        subprocess.run(["ffmpeg", "-loglevel", "error", "-y", *inputs, "-filter_complex",
                        "".join(f"[{k}:v]" for k in range(len(lines))) + f"vstack={len(lines)}", out])
    say(f"키트 스킬 아이콘 그림 → {out}  (줄 = 요괴병기, 칸 = 슬롯 1~8 Q W E R Z X C V, 회색 = 빈 슬롯)")
    for k, l in enumerate(labels):
        say(f"  {k + 1:2d}. {l}")


def table_name(kid):
    for r in read_csv(ASSETS):
        if r["remake_id"] == str(kid):
            return r["name"]
    return "?"


def make_kit_image(table, out):
    """키트 12종: [원작 초상 칸 | 블렌더 갤러리 모델 렌더 | xp 텍스처] 세로로 쌓은 한 장"""
    gal = dict(re.findall(r'"k":"(\d+)","key":"w\d+".*?"img":\["([^"]+)"', open(GALLERY, encoding="utf-8").read()))
    import tempfile
    with tempfile.TemporaryDirectory() as td:
        rows = []
        for i, kid in enumerate(KIT):
            a = table[str(kid)]
            origin = a["origin"]
            sheet = a["portrait_sheet"]
            src = os.path.join(RAW[origin], "interface", (sheet[3:] if sheet.startswith("cn_") else sheet) + ".png")
            x, y = int(a["portrait_col"]) * 128, int(a["portrait_row"]) * 128
            render = os.path.join(BLENDER, gal[str(kid)].replace("/", os.sep))
            # 원작 텍스처 이름은 xp<ID>.png 또는 xp<ID>_00.png·_0000.png
            arms_dir = os.path.join(RAW[origin], "ARMS")
            cands = sorted(f for f in os.listdir(arms_dir) if re.fullmatch(re.escape(a["xp"]) + r"(_\d+)?\.png", f))
            if not cands:
                say("  키트 그림: xp 텍스처 없음", kid)
                continue
            tex = os.path.join(arms_dir, cands[0])
            dst = os.path.join(td, f"{i:02d}.png")
            label = f"{kid} {a['name'].split()[-1]} {sheet} c{a['portrait_col']} r{a['portrait_row']}"
            fc = (f"[0:v]crop=128:128:{x}:{y},scale=256:256:flags=neighbor,format=rgba,"
                  f"pad=256:256:0:0:color=gray[p];"
                  f"[1:v]scale=-2:256,crop=min(iw\\,341):256,pad=341:256:(ow-iw)/2:0:color=white[r];"
                  f"[2:v]scale=256:256,format=rgba[t];"
                  f"[p][r][t]hstack=3,format=rgb24,drawbox=x=0:y=0:w=853:h=22:color=black@0.6:t=fill[s]")
            r = subprocess.run(["ffmpeg", "-loglevel", "error", "-y", "-i", src, "-i", render, "-i", tex,
                                "-filter_complex", fc, "-map", "[s]", "-frames:v", "1", dst])
            if r.returncode != 0:
                say("  키트 그림 실패:", kid)
                continue
            rows.append((dst, label))
        # 줄마다 위에 이름표 (drawtext 는 글꼴 경로 문제로 피하고, 이름은 표로 따로 출력)
        inputs = sum((["-i", d] for d, _ in rows), [])
        subprocess.run(["ffmpeg", "-loglevel", "error", "-y", *inputs, "-filter_complex",
                        "".join(f"[{k}:v]" for k in range(len(rows))) + f"vstack={len(rows)}", out])
        say(f"키트 비교 그림 → {out}  (줄 순서, 각 줄 = 초상 칸 | 모델 렌더 | xp 텍스처)")
        for k, (_, label) in enumerate(rows):
            say(f"  {k + 1:2d}. {label}")


if __name__ == "__main__":
    sys.exit(main())
