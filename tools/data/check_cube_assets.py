"""큐브·요혼 에셋 매핑 검사 (2026-11-26 CUBE) — 리메이크 ID → 출처(KR/CN) → 원작 ID 를 거쳐 원작 자료와 맞는지.

data/cubes.csv · data/souls.csv 를 원작 자료에서 **따로 다시 읽은 값**과 대조:
  1. 출처·원작 ID: master id_remap.csv(table=item·cube) 로 다시 계산 → origin·orig_id 같은지 (KR 이 정식, CN 충돌은 새 ID)
  2. 큐브: origin 판 interface/list_cube.xml 의 orig_id 행 → soulmax·arms·png 같은지, items.csv 이름 = 원작 이름
  3. 요혼: master item.csv(원작 이름·png·max) → 이름·png·묶음 같은지, units = 원작 번호 − 130000000 (중국판 exe 0x79033a)
  4. 아이콘: png "열 행" → 시트 icon_item_0(행//11+1).png, 칸 46px (원작 rebatemsg.xml 요혼 칸 = icon_item_02 230,92 ~ 368,138 로 확인).
           원작 시트·클라 반입 시트(hud/icon_item_0N.png)가 있고 칸이 비어 있지 않은지(투명 아님)
  5. 후보 요괴병기: arms 의 0 아닌 번호가 data/arm_assets.csv(에셋 표)와 items.csv weapon 에 다 있는지
  6. 코드: 클라에 큐브·요혼 아이콘을 원작 번호로 바로 자르는 코드가 없는지 (CubeAssets 표를 거쳐야 함)
결과: 불일치 N (0 이어야 함). 근거: 01.Rebuild/03.원작_동작_분석/14-큐브_요혼.md
사용: python -I tools/data/check_cube_assets.py
"""
import csv
import os
import re
import struct
import sys
import zlib

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.normpath(os.path.join(HERE, "..", ".."))
WORK = os.path.normpath(os.path.join(REPO, "..", ".."))
MASTER = os.path.join(WORK, "02.Content", "02.중국판_컨텐츠", "master")
BLENDER = os.path.join(WORK, "02.Content", "00.Blender")
RAW = {"KR": os.path.join(BLENDER, "00.원본모델", "raw", "interface"), "CN": os.path.join(BLENDER, "02.중국판원본모델", "raw", "interface")}
ENC = {"KR": "cp949", "CN": "utf-8"}
DATA = os.path.join(REPO, "data")
HUD = os.path.join(REPO, "client", "GhostXClient", "Assets", "_Project", "Art", "OriginalUI", "Resources", "GhostXOriginalUI", "hud")
CLIENT = os.path.join(REPO, "client", "GhostXClient", "Assets", "_Project", "Scripts")
CELL, ROWS = 46, 11

bad = []


def out(s):
    sys.stdout.buffer.write((s + "\n").encode("utf-8"))


def fail(s):
    bad.append(s)
    out("  ✗ " + s)


def read_csv(path):
    with open(path, encoding="utf-8-sig") as f:
        return list(csv.DictReader(l for l in f if not l.startswith("#")))


def png_rgba(path):
    """최소 PNG 디코더 (8비트 RGBA/RGB, 인터레이스 없음) → (w, h, rows[bytes])"""
    b = open(path, "rb").read()
    pos, idat, w = 8, b"", None
    while pos < len(b):
        n, t = struct.unpack(">I4s", b[pos:pos + 8])
        d = b[pos + 8:pos + 8 + n]
        if t == b"IHDR":
            w, h, depth, ctype = struct.unpack(">IIBB", d[:10])
            if depth != 8 or ctype not in (2, 6):
                return None
            bpp = 4 if ctype == 6 else 3
        elif t == b"IDAT":
            idat += d
        pos += 12 + n
    raw = zlib.decompress(idat)
    stride, rows, prev, i = w * bpp, [], bytearray(w * bpp), 0
    for _ in range(h):
        f = raw[i]; line = bytearray(raw[i + 1:i + 1 + stride]); i += 1 + stride
        for x in range(stride):
            a = line[x - bpp] if x >= bpp else 0
            up = prev[x]; c = prev[x - bpp] if x >= bpp else 0
            if f == 1: line[x] = (line[x] + a) & 255
            elif f == 2: line[x] = (line[x] + up) & 255
            elif f == 3: line[x] = (line[x] + (a + up) // 2) & 255
            elif f == 4:
                p = a + up - c; pa, pb, pc = abs(p - a), abs(p - up), abs(p - c)
                line[x] = (line[x] + (a if pa <= pb and pa <= pc else up if pb <= pc else c)) & 255
        rows.append(bytes(line)); prev = line
    return w, h, bpp, rows


def cell_has_pixels(path, col, row):
    img = png_rgba(path)
    if img is None:
        return True   # 다른 형식 — 비었는지 확인 못 함 (파일 존재만 봄)
    w, h, bpp, rows = img
    sx, sy = w / 512.0, h / 512.0
    x0, y0, x1, y1 = int(col * CELL * sx), int(row * CELL * sy), int((col + 1) * CELL * sx), int((row + 1) * CELL * sy)
    for y in range(y0, min(y1, h)):
        line = rows[y]
        for x in range(x0, min(x1, w)):
            if bpp == 3 or line[x * bpp + 3] > 16:
                return True
    return False


def icon_cell(png):
    col, row = (int(v) for v in png.split())
    return "icon_item_%02d" % (row // ROWS + 1), col, row % ROWS


def main():
    items = {int(r["id"]): r for r in read_csv(os.path.join(DATA, "items.csv"))}
    cubes = read_csv(os.path.join(DATA, "cubes.csv"))
    souls = read_csv(os.path.join(DATA, "souls.csv"))
    arm_assets = {int(r["remake_id"]) for r in read_csv(os.path.join(DATA, "arm_assets.csv"))}
    master_items = {r["id"]: r for r in read_csv(os.path.join(MASTER, "item.csv"))}
    master_cube = {r["id"]: r for r in read_csv(os.path.join(MASTER, "cube.csv"))}
    remap = {(r["table"].strip(), r["new_id"].strip()): r for r in read_csv(os.path.join(MASTER, "id_remap.csv"))}

    def expected_origin(table, remake_id, master_row):
        """리메이크 ID → 출처·원작 ID. remap 에 새 ID 로 있으면 CN 원래 번호, 아니면 master source 가 한국판/둘다면 KR"""
        rm = remap.get((table, str(remake_id)))
        if rm and rm["cn_id"].strip() != rm["new_id"].strip():
            return "CN", int(rm["cn_id"])
        src = (master_row or {}).get("source", "")
        return ("CN" if src == "중국판" else "KR"), remake_id

    cube_xml = {o: open(os.path.join(p, "list_cube.xml"), "rb").read().decode(ENC[o], "replace") for o, p in RAW.items()}

    out("큐브 %d · 요혼 %d" % (len(cubes), len(souls)))
    for r in cubes:
        cid = int(r["id"]); w = "cubes.csv %d" % cid
        eo, eid = expected_origin("cube", cid, master_cube.get(str(cid)))
        if (r["origin"], int(r["orig_id"])) != (eo, eid):
            fail("%s: 출처·원작 ID %s/%s ≠ 다시 계산 %s/%d" % (w, r["origin"], r["orig_id"], eo, eid))
        m = re.search(r'<cube id="%s"([^>]*)/>' % re.escape(r["orig_id"]), cube_xml.get(r["origin"], ""))
        if not m:
            fail("%s: 원작 %s list_cube.xml 에 %s 없음" % (w, r["origin"], r["orig_id"])); continue
        attrs = dict(re.findall(r'(\w+)="([^"]*)"', m.group(1)))
        if int(attrs.get("soulmax", -1)) != int(r["soulmax"]): fail("%s: soulmax %s ≠ 원작 %s" % (w, r["soulmax"], attrs.get("soulmax")))
        if attrs.get("arms", "").split() != r["arms"].split(): fail("%s: arms '%s' ≠ 원작 '%s'" % (w, r["arms"], attrs.get("arms")))
        if attrs.get("png") != r["png"]: fail("%s: png '%s' ≠ 원작 '%s'" % (w, r["png"], attrs.get("png")))
        if r["origin"] == "KR" and items.get(cid, {}).get("name") != attrs.get("name"):
            fail("%s: items.csv 이름 '%s' ≠ 원작 '%s'" % (w, items.get(cid, {}).get("name"), attrs.get("name")))
        if items.get(cid, {}).get("type") != "cube": fail("%s: items.csv type 이 cube 가 아님" % w)
        for a in r["arms"].split():
            a = int(a)
            if a == 0: continue
            if a not in arm_assets: fail("%s: 후보 %d 가 arm_assets.csv 에 없음" % (w, a))
            if items.get(a, {}).get("type") != "weapon": fail("%s: 후보 %d 가 items.csv weapon 이 아님" % (w, a))
        check_icon(w, r["png"])

    for r in souls:
        sid = int(r["item_id"]); w = "souls.csv %d" % sid
        mr = master_items.get(str(sid))
        eo, eid = expected_origin("item", sid, mr)
        if (r["origin"], int(r["orig_id"])) != (eo, eid):
            fail("%s: 출처·원작 ID %s/%s ≠ 다시 계산 %s/%d" % (w, r["origin"], r["orig_id"], eo, eid))
        if mr is None:
            fail("%s: master item.csv 에 없음" % w); continue
        if mr["png"] != r["png"]: fail("%s: png '%s' ≠ 원작 '%s'" % (w, r["png"], mr["png"]))
        if items.get(sid, {}).get("name") != mr["ko_name"]: fail("%s: items.csv 이름 '%s' ≠ 원작 '%s'" % (w, items.get(sid, {}).get("name"), mr["ko_name"]))
        if str(items.get(sid, {}).get("stack")) != mr["max"]: fail("%s: 묶음 %s ≠ 원작 max %s" % (w, items.get(sid, {}).get("stack"), mr["max"]))
        if int(r["units"]) != int(r["orig_id"]) - 130000000: fail("%s: units %s ≠ 원작 번호 − 130000000" % (w, r["units"]))
        check_icon(w, r["png"])

    # 6. 코드 직결: 클라에서 icon_item 시트 이름을 아이템 번호로 바로 만드는 코드
    for root, _, files in os.walk(CLIENT):
        for f in files:
            if not f.endswith(".cs"): continue
            t = open(os.path.join(root, f), encoding="utf-8", errors="replace").read()
            for pat in (r'"icon_item_0"\s*\+\s*\(?\s*(itemId|ItemId|id)', r'\$"icon_item_0\{(itemId|ItemId|id)'):
                if re.search(pat, t): fail("코드 %s: 아이템 번호로 icon_item 시트를 바로 만듦 → CubeAssets(cubes/souls.csv png) 를 거칠 것" % f)

    out("불일치 %d" % len(bad))
    return 1 if bad else 0


def check_icon(w, png):
    sheet, col, row = icon_cell(png)
    for o in ("KR",):   # 큐브·요혼 아이콘은 한국판 시트 (CN 출신 행이 생기면 cn_ 접두 시트로 — 아직 없음)
        src = os.path.join(RAW[o], sheet + ".png")
        if not os.path.isfile(src): fail("%s: 원작 시트 없음 %s" % (w, src)); continue
        if not cell_has_pixels(src, col, row): fail("%s: 원작 %s 칸 (%d,%d) 이 비어 있음" % (w, sheet, col, row))
    if not os.path.isfile(os.path.join(HUD, sheet + ".png")):
        fail("%s: 클라 반입 시트 없음 hud/%s.png → python -I tools/ui/import_hud_assets.py" % (w, sheet))


if __name__ == "__main__":
    sys.exit(main())
