"""스킬 에셋 매핑 표 → data/skill_assets.csv (스킬 하나의 아이콘 시트·칸을 정하는 유일한 표).

리메이크 스킬 ID 하나에서 출발해 출처(KR/CN) → 원작 ID → 원작 아이콘 시트·칸 을 한 곳에서 정한다.
클라(HudArt.SkillIcon) 는 이 표만 읽는다 — 리메이크 ID 로 원작 skill 표·시트를 직접 찾지 말 것.
(2026-11-26 FIX-7: 예전엔 master png "열 행" 을 한국판 skill_icon.png 에서만 잘라, 중국판 출신 스킬은 엉뚱한 그림이 나올 수 있었음)

입력
  - 02.Content/02.중국판_컨텐츠/master/skill.csv     스킬 전체(396) — 리메이크 ID·이름·출처(source)
  - 02.Content/02.중국판_컨텐츠/master/id_remap.csv   CN 항목이 새 ID 를 받았으면 원작(CN) ID 를 되찾는 표 (table=skill — 지금은 없음)
  - data/skills.csv                                  게임에 들어간 스킬 (원작에 없는 리메이크 전용 스킬도 표에 올려 '아이콘 없음' 을 분명히)
  - 한국판 interface/list_skill.gml (0xE2 XOR, cp949)  한국판 아이콘 칸 png="열 행"
  - 중국판 interface/list_skill.xml                   중국판 아이콘 칸 png="열 행"
  - 원작 시트 그림 크기 (실제 png 머리에서 읽음)

규칙 (01-ID_재할당_내역.md「에셋 매핑 규칙」 — 스킬)
  - origin: master source 둘다·한국판 → KR, 중국판 → CN, master 에 없음 → REMAKE (원작 아이콘 없음)
  - 원작 ID: id_remap.csv(table=skill) 에 new_id → cn_id 가 있으면 cn_id, 없으면 리메이크 ID 그대로
  - 칸 크기 56×50 (원작 pet_skill.xml ID_PETSKILL_SPR_DEFENCE 가 skill_icon.png 56 100 112 150 = 열 1 행 2 를 자름 → 확인)
    1024×1024 시트 → 18열 × 20줄 (1024//56, 1024//50). 시트마다 20줄 단위:
      시트 번호 = 행 // 20, 시트 안 행 = 행 % 20
  - KR: 한국판 skill_icon.png / skill_icon_dark.png 한 장 (한국판 행 최대 14 → 0번 시트만)
  - CN: 중국판 skill_icon.png·skill_icon1.png (+ _dark, _dark1). 중국판 행은 0~23 → 20~23 은 skill_icon1 의 0~3 줄
    (중국판 skill_icon1.png 에 그림이 정확히 위 4줄(0~199px)에만 있음, hmzy.exe 문자열 skill_icon1.png·skill_icon_dark1.png 확인.
     exe 의 시트 고르는 분기 자체는 디스어셈블 미확인 → 자료 근거)
  - 원작 png "0 0" = 빈 칸 (두 판 시트 모두 열 0 행 0 이 투명 — 아이콘 없음 표시). 한국판이 "0 0" 이고 두 판 공통 스킬(source 둘다)이면
    같은 원작 ID 의 중국판 아이콘을 씀 (icon_src=CN, 「한국판에 없는 것은 같은 엔진 중국판」 원칙). 중국판도 없으면 아이콘 없음
  - 클라 키: KR = skill_icon / skill_icon_dark, CN = cn_skill_icon[1] / cn_skill_icon_dark[1] (tools/ui/import_hud_assets.py 가 반입)

사용: python -I tools/data/gen_skill_assets.py   (03.Dev/ghostx 에서)
"""
import csv
import os
import re
import struct
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.normpath(os.path.join(HERE, "..", ".."))
WORK = os.path.normpath(os.path.join(REPO, "..", ".."))
MASTER = os.path.join(WORK, "02.Content", "02.중국판_컨텐츠", "master")
BLENDER = os.path.join(WORK, "02.Content", "00.Blender")
RAW_UI = {"KR": os.path.join(BLENDER, "00.원본모델", "raw", "interface"),
          "CN": os.path.join(BLENDER, "02.중국판원본모델", "raw", "interface")}
OUT = os.path.join(REPO, "data", "skill_assets.csv")

CELL_W, CELL_H = 56, 50
# 판별 시트 원본 이름 (시트 번호 순). 클라 키 = KEY_PREFIX + 원본 이름(확장자 뺌)
SHEETS = {"KR": (["skill_icon.png"], ["skill_icon_dark.png"]),
          "CN": (["skill_icon.png", "skill_icon1.png"], ["skill_icon_dark.png", "skill_icon_dark1.png"])}
KEY_PREFIX = {"KR": "", "CN": "cn_"}

COLUMNS = ["remake_id", "name", "origin", "orig_id", "icon_src", "orig_png", "sheet", "dark_sheet", "col", "row", "note"]
BLANK = (0, 0)   # 원작 png "0 0" = 빈 칸


def say(*a):
    s = " ".join(str(x) for x in a)
    sys.stdout.buffer.write((s + "\n").encode(sys.stdout.encoding or "utf-8", "replace"))


def png_size(path):
    with open(path, "rb") as f:
        b = f.read(24)
    return struct.unpack(">II", b[16:24])


def read_csv(path):
    with open(path, encoding="utf-8-sig") as f:
        return list(csv.DictReader(l for l in f if not l.startswith("#")))


def list_skill(origin):
    """원작 스킬 표의 id → (열, 행). 한국판은 .gml (0xE2 XOR 암호화된 cp949 xml)"""
    if origin == "KR":
        b = open(os.path.join(RAW_UI["KR"], "list_skill.gml"), "rb").read()
        s = bytes(x ^ 0xE2 for x in b).decode("cp949", "replace")
    else:
        s = open(os.path.join(RAW_UI["CN"], "list_skill.xml"), "rb").read().decode("utf-8", "replace")
    out = {}
    for i, c, r in re.findall(r'<skill id="(\d+)"[^>]*?\spng="(\d+) (\d+)"', s):
        out.setdefault(i, (int(c), int(r)))
    return out


def sheet_grid(origin):
    """판별 (열 수, 시트당 줄 수, 시트 수) — 실제 시트 그림 크기에서. 판 안 시트 크기가 다르면 오류"""
    sizes = set()
    for names in SHEETS[origin]:
        for n in names:
            p = os.path.join(RAW_UI[origin], n)
            if not os.path.isfile(p):
                raise SystemExit(f"원작 스킬 아이콘 시트 없음: {p}")
            sizes.add(png_size(p))
    if len(sizes) != 1:
        raise SystemExit(f"{origin} 스킬 아이콘 시트 크기가 서로 다름: {sizes}")
    w, h = sizes.pop()
    return w // CELL_W, h // CELL_H, len(SHEETS[origin][0])


def place(origin, col, row, grid):
    """원작 png "열 행" → (시트 키, 어두운 시트 키, 시트 안 열, 시트 안 행). 칸이 시트 밖이면 None"""
    cols, per, n = grid
    k = row // per
    if col >= cols or k >= n:
        return None
    light, dark = SHEETS[origin]
    key = lambda name: KEY_PREFIX[origin] + os.path.splitext(name)[0]
    return key(light[k]), key(dark[k]), col, row % per


def main():
    master = read_csv(os.path.join(MASTER, "skill.csv"))
    remap = {r["new_id"]: r["cn_id"] for r in read_csv(os.path.join(MASTER, "id_remap.csv"))
             if r["table"].strip() == "skill" and r["new_id"] and r["cn_id"]}
    game = read_csv(os.path.join(REPO, "data", "skills.csv"))
    png = {"KR": list_skill("KR"), "CN": list_skill("CN")}
    grid = {o: sheet_grid(o) for o in ("KR", "CN")}
    for o, (c, p, n) in grid.items():
        say(f"{o} 시트: {c}열 × 시트당 {p}줄 × {n}장 (칸 {CELL_W}×{CELL_H})")

    rows, errors, seen = [], [], set()
    for m in master:
        rid = m["id"].strip()
        src = m["source"].strip()
        origin = {"둘다": "KR", "한국판": "KR", "중국판": "CN"}.get(src)
        if origin is None:
            errors.append(f"{rid}: master source 값을 모름 '{src}'")
            continue
        orig = remap.get(rid, rid) if origin == "CN" else rid
        note = [f"id_remap: 원작 CN {orig}"] if orig != rid else []
        src, cell = origin, png[origin].get(orig)
        if cell == BLANK and origin == "KR" and m["source"].strip() == "둘다" and png["CN"].get(orig) not in (None, BLANK):
            src, cell = "CN", png["CN"][orig]
            note.append(f"한국판 png '0 0'(빈 칸) → 같은 스킬 중국판 아이콘")
        row = {"remake_id": rid, "name": m["ko_name"].strip(), "origin": origin, "orig_id": orig, "icon_src": "",
               "orig_png": "", "sheet": "", "dark_sheet": "", "col": "", "row": "", "note": ""}
        if cell is None or cell == BLANK:
            note.append(f"원작 {origin} 스킬 표에 {orig} 아이콘 없음" + (" (png '0 0' 빈 칸)" if cell == BLANK else ""))
            if cell == BLANK:
                row["orig_png"] = "0 0"
        else:
            p = place(src, cell[0], cell[1], grid[src])
            if p is None:
                errors.append(f"{rid}: 원작 {src} png '{cell[0]} {cell[1]}' 이 시트 밖")
                continue
            row.update(icon_src=src, orig_png=f"{cell[0]} {cell[1]}", sheet=p[0], dark_sheet=p[1], col=p[2], row=p[3])
        row["note"] = "; ".join(note)
        rows.append(row)
        seen.add(rid)
    for g in game:
        gid = g["id"].strip()
        if gid and gid not in seen:
            rows.append({"remake_id": gid, "name": g["name"].strip(), "origin": "REMAKE", "orig_id": "",
                         "orig_png": "", "sheet": "", "dark_sheet": "", "col": "", "row": "",
                         "note": "리메이크 전용 (원작에 없는 스킬 — 아이콘 없음)"})

    if errors:
        for e in errors:
            say("  ✗", e)
        raise SystemExit(f"오류 {len(errors)} — 표를 쓰지 않음")
    rows.sort(key=lambda r: int(r["remake_id"]))
    with open(OUT, "w", encoding="utf-8", newline="\n") as f:
        f.write("# 스킬 에셋 매핑 (리메이크 ID → 출처 → 원작 ID → 아이콘 시트·칸). tools/data/gen_skill_assets.py 로 생성 — 손으로 고치지 말 것\n")
        f.write("# 규칙: 02.Content/02.중국판_컨텐츠/01-ID_재할당_내역.md「에셋 매핑 규칙」. 칸 56×50, 시트당 20줄. 클라 표시 전용 (dataVersion 해시 밖, 서버 안 읽음)\n")
        w = csv.DictWriter(f, fieldnames=COLUMNS, lineterminator="\n")
        w.writeheader()
        w.writerows(rows)
    by = {}
    for r in rows:
        by[(r["origin"], r["sheet"])] = by.get((r["origin"], r["sheet"]), 0) + 1
    say(f"스킬 {len(rows)} → {os.path.relpath(OUT, REPO)}")
    for (o, s), n in sorted(by.items()):
        say(f"  {o:6s} {s or '(아이콘 없음)'}: {n}")


if __name__ == "__main__":
    main()
