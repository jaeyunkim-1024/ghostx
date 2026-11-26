"""요괴병기 에셋 매핑 표 → data/arm_assets.csv (요괴병기 한 개의 모델·부착·초상을 정하는 유일한 표).

리메이크 ID 하나에서 출발해 출처(KR/CN) → 원작 ID → 원작 파일을 한 곳에서 정한다.
클라(WeaponLook·HudArt·무기 모델 반입)와 생성 도구(gen_armsinfo.py)는 이 표만 읽는다 — 리메이크 ID 로 원작 파일 이름을 직접 만들지 말 것.

입력
  - 02.Content/02.중국판_컨텐츠/master/arms.csv    요괴병기 전체(260) — 리메이크 ID·이름·출처·xp/xa/xb/xc
  - 02.Content/02.중국판_컨텐츠/master/id_remap.csv  CN 항목이 새 ID 를 받았으면 원작(CN) ID 를 되찾는 표
  - 한국판 interface/list_arm.xml (cp949)          한국판 초상 칸 png="열 행"
  - 중국판 interface/list_arm.xml (gb2312)          중국판 초상 칸
  - 중국판 Config/list_armsinfo.xml                부착 표 (한국판은 exe 안이라 못 읽음 → 같은 엔진 중국판)

규칙 (01-ID_재할당_내역.md「에셋 매핑 규칙」)
  - origin: master source 둘다·한국판 → KR, 중국판 → CN
  - 원작 ID: id_remap.csv(table=arms) 에 new_id → cn_id 가 있으면 cn_id, 없으면 리메이크 ID 그대로
  - 모델: KR → 한국판 glb/ARMS, CN → 중국판 glb/ARMS
  - 초상: KR → 한국판 list_arm + 한국판 pet_listN, CN → 중국판 list_arm + 중국판 pet_listN (클라 키 cn_pet_listN)
    png="열 행" 의 행은 시트마다 10칸 단위: 시트 = 행//10 + 1, 시트 안 행 = 행 % 10 (1024px 시트에 128px 8줄, 8·9 는 비어 있음)
  - 부착: 중국판 list_armsinfo 의 원작 ID 항목

사용: python -I tools/data/gen_arm_assets.py   (03.Dev/ghostx 에서)
"""
import csv
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.normpath(os.path.join(HERE, "..", ".."))            # 03.Dev/ghostx
WORK = os.path.normpath(os.path.join(REPO, "..", ".."))            # 워크스페이스
MASTER = os.path.join(WORK, "02.Content", "02.중국판_컨텐츠", "master")
BLENDER = os.path.join(WORK, "02.Content", "00.Blender")
KR_RAW = os.path.join(BLENDER, "00.원본모델", "raw")
CN_RAW = os.path.join(BLENDER, "02.중국판원본모델", "raw")
OUT = os.path.join(REPO, "data", "arm_assets.csv")

COLUMNS = ["remake_id", "name", "origin", "orig_id", "model_src", "xp", "xa", "xb", "xc",
           "attach_src", "attach_id", "portrait_src", "portrait_sheet", "portrait_col", "portrait_row", "note"]


def list_arm(path, enc):
    s = open(path, "rb").read().decode(enc, "replace")
    return {i: (int(c), int(r)) for i, c, r in re.findall(r'<arm id="(\d+)"[^>]*?\spng="(\d+) (\d+)"', s)}


def attach_ids():
    s = open(os.path.join(CN_RAW, "Config", "list_armsinfo.xml"), "rb").read().decode("gb2312", "replace")
    return set(re.findall(r'<x[apbc]\s[^>]*?id="(\d+)"', s))


def main():
    arms = list(csv.DictReader(open(os.path.join(MASTER, "arms.csv"), encoding="utf-8-sig")))
    remap = {}
    for r in csv.DictReader(open(os.path.join(MASTER, "id_remap.csv"), encoding="utf-8-sig")):
        if r["table"] == "arms" and r["new_id"] and r["cn_id"]:
            remap[r["new_id"]] = r["cn_id"]
    kr_png = list_arm(os.path.join(KR_RAW, "interface", "list_arm.xml"), "cp949")
    cn_png = list_arm(os.path.join(CN_RAW, "interface", "list_arm.xml"), "gb2312")
    att = attach_ids()

    rows, errors = [], []
    for a in arms:
        rid = a["id"].strip()
        src = a["source"].strip()
        if src in ("둘다", "한국판"):
            origin = "KR"
        elif src == "중국판":
            origin = "CN"
        else:
            errors.append(f"{rid}: master source 값을 모름 '{src}'")
            continue
        # KR 출신은 ID 를 그대로 가짐(충돌 시 KR 우선). CN 출신만 새 ID 를 받았을 수 있음 → id_remap 으로 원작 ID 복원
        orig = remap.get(rid, rid) if origin == "CN" else rid
        note = []
        if orig != rid:
            note.append(f"id_remap: 원작 CN {orig}")
        if a["kr_cn_status"] == "cn_merged":
            note.append("중국판 같은 병기 병합 — 한국판 모델·초상")
        table, prefix = (kr_png, "pet_list") if origin == "KR" else (cn_png, "cn_pet_list")
        if orig in table:
            col, row = table[orig]
            sheet, prow = f"{prefix}{row // 10 + 1}", row % 10
            if prow > 7:
                errors.append(f"{rid}: 초상 행 {row} 이 시트 칸(0~7) 밖")
            psrc = origin
        else:
            sheet, col, prow, psrc = "", "", "", ""
            note.append("원작 list_arm 에 초상 없음 (중국판 미등재)")
        rows.append({
            "remake_id": rid, "name": a["ko_name"].strip(), "origin": origin, "orig_id": orig,
            "model_src": origin,
            "xp": a["xp"].strip(), "xa": a["xa"].strip(), "xb": a["xb"].strip(), "xc": a["xc"].strip(),
            "attach_src": "CN" if orig in att else "", "attach_id": orig if orig in att else "",
            "portrait_src": psrc, "portrait_sheet": sheet, "portrait_col": col, "portrait_row": prow,
            "note": "; ".join(note),
        })
        if orig not in att:
            errors.append(f"{rid}: 부착 표(list_armsinfo)에 원작 ID {orig} 없음")

    with open(OUT, "w", encoding="utf-8", newline="") as f:
        f.write("# 요괴병기 에셋 매핑 (리메이크 ID → 출처 → 원작 ID → 모델·부착·초상). tools/data/gen_arm_assets.py 로 생성 — 손으로 고치지 말 것\n")
        f.write("# 규칙: 02.Content/02.중국판_컨텐츠/01-ID_재할당_내역.md「에셋 매핑 규칙」. 클라 표시 전용 (dataVersion 해시 밖, 서버 안 읽음)\n")
        w = csv.DictWriter(f, fieldnames=COLUMNS, lineterminator="\n")
        w.writeheader()
        w.writerows(rows)
    print(f"요괴병기 에셋 매핑 {len(rows)}줄 → {OUT}")
    for e in errors:
        print("주의:", e)
    return 0


if __name__ == "__main__":
    sys.exit(main())
