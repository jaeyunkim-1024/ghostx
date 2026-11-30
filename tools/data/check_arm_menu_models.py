"""요괴병기 메뉴 3D 칸 전수 검사 (피드백 17 — 제노바 [요괴병기] 생성 탭 원형 칸이 빔).

원작: 생성·관리·합성 창의 원형 칸(PIC/PETPIC)은 요괴병기 본체(xp) 3D 를 그린다 (01.Rebuild/03.원작_동작_분석/39-요괴병기_생성_3D_칸.md).
클라는 ArmPet.Spawn → WeaponLook.PetModel(리메이크ID) = arm_assets.csv(리메이크ID → 출처 → 원작ID)의 model_src/xp → WeaponCatalog.asset.

검사 (1차·2차 모든 요괴병기 = data/items.csv type weapon, 5계열 전부):
  1. arm_assets.csv 에 줄이 있는지, xp 가 비지 않았는지
  2. WeaponCatalog.asset 에 그 모델 키가 있고 Prefab 이 비지 않았는지
  3. 반입된 glb 파일(Art/Weapons/<src>/<xp>.glb)이 있는지
  4. glb 안 동작 XA_STAND 가 있는지 (없으면 클라가 같은 계열에서 빌림 + Warning — 누락은 아님, 참고로 표시)
  5. 업스케일 텍스처 짝이 있는지 (없으면 클라 Error — 원본 저해상도)
결과: 누락 N (0 이어야 함) + 계열·차수별 목록.

사용: python -I tools/data/check_arm_menu_models.py
"""
import csv
import json
import os
import re
import struct
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.normpath(os.path.join(HERE, "..", ".."))
DATA = os.path.join(REPO, "data")
WEAP = os.path.join(REPO, "client", "GhostXClient", "Assets", "_Project", "Art", "Weapons")
FAMILY = {1: "세검", 2: "이도", 3: "도", 4: "탑승", 5: "장착"}


def rows(name):
    with open(os.path.join(DATA, name), encoding="utf-8") as f:
        return list(csv.DictReader(l for l in f if not l.startswith("#")))


def catalog():
    """WeaponCatalog.asset → {모델 키: (prefab 있음, 업스케일 짝 수, 원본 수)}"""
    text = open(os.path.join(WEAP, "WeaponCatalog.asset"), encoding="utf-8").read()
    out = {}
    for block in re.split(r"\n  - Model: ", text)[1:]:
        key = block.split("\n", 1)[0].strip()
        prefab = re.search(r"Prefab: \{fileID: (\d+)", block)
        orig = re.search(r"Originals:\n((?:    - .*\n)*)", block)
        up = re.search(r"Upscaled:\n((?:    - .*\n?)*)", block)
        n_orig = len(orig.group(1).splitlines()) if orig else 0
        n_up = sum(1 for l in (up.group(1).splitlines() if up else []) if "fileID: 0}" not in l)
        out[key] = (prefab is not None and prefab.group(1) != "0", n_up, n_orig)
    return out


def glb_anims(path):
    with open(path, "rb") as f:
        head = f.read(12)
        if head[:4] != b"glTF":
            return None
        ln, typ = struct.unpack("<II", f.read(8))
        js = json.loads(f.read(ln).decode("utf-8"))
    return [a.get("name", "") for a in js.get("animations", [])]


def main():
    items = [r for r in rows("items.csv") if r["type"] == "weapon"]
    assets = {r["remake_id"]: r for r in rows("arm_assets.csv")}
    creates = {r["weapon_id"] for r in rows("arm_create.csv")}
    cat = catalog()
    missing, notes = [], []
    by = {}
    for it in sorted(items, key=lambda r: (r["phase"], int(r["family"]), int(r["id"]))):
        wid, fam, ph = it["id"], FAMILY.get(int(it["family"]), it["family"]), it["phase"]
        label = f"{wid} {it['name']} ({fam}·{ph}차{'·생성표' if wid in creates else ''})"
        by.setdefault((ph, fam), [0, 0])[0] += 1
        a = assets.get(wid)
        if a is None or not a["xp"]:
            missing.append(f"{label}: arm_assets.csv 에 본체(xp) 없음"); continue
        key = f"{a['model_src']}/{a['xp']}"
        c = cat.get(key)
        if c is None or not c[0]:
            missing.append(f"{label}: 무기 카탈로그에 {key} 없음 (원작 {a['origin']} {a['orig_id']}) → 메뉴 GhostX/Client/무기 모델 반입"); continue
        glb = os.path.join(WEAP, a["model_src"], a["xp"] + ".glb")
        if not os.path.isfile(glb):
            missing.append(f"{label}: 카탈로그엔 있는데 {key}.glb 파일이 없음"); continue
        by[(ph, fam)][1] += 1
        anims = glb_anims(glb) or []
        if not any(n.upper().endswith("XA_STAND") for n in anims):
            notes.append(f"{label}: {key} 에 XA_STAND 동작 없음 → 같은 계열에서 빌림(클라 Warning)")
        if c[2] > 0 and c[1] < c[2]:
            notes.append(f"{label}: {key} 업스케일 텍스처 {c[1]}/{c[2]} (클라 Error — 원본 저해상도)")
    print(f"요괴병기 {len(items)}종 검사 (생성표 {len(creates)}종 포함)")
    for (ph, fam), (n, ok) in sorted(by.items()):
        print(f"  {ph}차 {fam}: {ok}/{n} 모델 있음")
    print(f"누락 {len(missing)}")
    for m in missing:
        print("  ✗ " + m)
    print(f"참고 {len(notes)}")
    for m in notes:
        print("  · " + m)
    return 1 if missing else 0


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    sys.exit(main())
