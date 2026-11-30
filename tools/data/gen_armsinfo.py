"""요괴병기 부착 표 → 클라 TextAsset.

원작 부착 표(list_armsinfo.xml — 요괴병기 ID 마다 본체 xp 크기, 손 무기 xa·xb·xc 의 붙일 뼈·위치·크기)를
클라가 읽는 한 줄 한 항목 텍스트로 바꾼다.

근거: 한국판은 이 표가 실행 파일 안에 숨어 있어(Themida) 못 읽음 → 같은 엔진 중국판 Config.pak 의 표를 씀
(02.Content/00.Blender/02-무기_부착_분석.md §4.3). 모델 파일 자체는 한국판 glb 우선.

어느 원작 항목을 어느 리메이크 ID 로 쓰는지·모델 파일 이름은 data/arm_assets.csv (tools/data/gen_arm_assets.py) 가 정한다.
리메이크 ID 로 원작 항목을 직접 찾지 않음 — 표의 attach_id 로 찾고 모델 이름은 표의 xp/xa/xb/xc.

출력: client/GhostXClient/Assets/_Project/Data/Resources/GhostXData/armsinfo.txt
  한 줄 = part|remake_id|model|bone|pos|scale|orig_pos   (pos·scale 은 공백 구분 3개, 비어 있으면 원작 기본값: pos 0 0 0, scale 1 1 1)

좌표 (2026-11-27 ATTACH2 — 켈베로스 날개가 어깨 위로 튀어나오던 원인):
  원작 표의 pos 는 원작 게임 좌표(D3D 왼손)의 뼈 로컬 값. 모델 변환기 smd2gltf.py 가 모든 뼈·메시의 Z 를 뒤집고(glTF),
  Unity glTFast 가 다시 X 를 뒤집으므로(NodeExtension: -translation[0], -rotation[1·2]) Unity 의 뼈 로컬 축 = 원작 축을
  Y 축으로 180° 돌린 것. 그래서 Unity 에 넣을 pos = 원작 (x, y, z) → (-x, y, -z). scale(축별 배율)·회전 없음은 그대로.
  예전엔 원작 값을 그대로 넣어 뼈 로컬에서 x·z 가 반대로 가 있었음 (켈베로스 장식 날개 Spine2 (-0.1,0,-0.1) → 등 뒤가 아니라
  위로 0.2m·앞으로 0.2m 어긋나 어깨·머리를 뚫음, 이도 칼 R/L Finger1 (0,0,0.1) → 손에서 옆으로 0.2m).
  pos 열 = Unity 값(WeaponLook 이 그대로 localPosition), orig_pos 열 = 원작 표 값(대조용, 클라는 안 읽음).
  검사: python -I tools/data/check_arm_attach.py (원작 SMD 뼈·메시 ↔ Unity 가 쓰는 glb 로 66종 × 남녀 위치 계산 대조)

사용: python -I tools/data/gen_armsinfo.py   (03.Dev/ghostx 에서)
"""
import csv
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.normpath(os.path.join(HERE, "..", ".."))            # 03.Dev/ghostx
WORK = os.path.normpath(os.path.join(REPO, "..", ".."))            # 워크스페이스
SRC = os.path.join(WORK, "02.Content", "00.Blender", "02.중국판원본모델", "raw", "Config", "list_armsinfo.xml")
ASSETS = os.path.join(REPO, "data", "arm_assets.csv")
# 중국판 표에 항목이 없는 한국판 전용 요괴병기 → 가장 비슷한 원작 항목의 부착 값을 빌림 (추정 — 한국판 표는 실행 파일 안이라 못 읽음).
# 20020 쿠니시게(이도, xa · xb 손 칼 + xc 큰 날개 장식 1.5×1.4m) ← 20019 섀도폭스(이도, 날개 장식 xc Bip01 Spine2) — 2026-11-30 사용자 보고 「합체하면 안 보임」
ATTACH_BORROW = {"20020": "20019"}
OUT = os.path.join(REPO, "client", "GhostXClient", "Assets", "_Project", "Data", "Resources", "GhostXData", "armsinfo.txt")


def norm3(text, default):
    parts = text.split()
    if len(parts) != 3:
        return default
    try:
        return " ".join(str(float(p)) for p in parts)
    except ValueError:
        return default


def to_unity(pos):
    """원작 뼈 로컬 pos (D3D) → Unity 뼈 로컬 pos: (x, y, z) → (-x, y, -z). 위 '좌표' 설명 참고"""
    x, y, z = (float(p) for p in pos.split())
    return " ".join(str(v + 0.0) for v in (-x, y, -z))   # + 0.0: -0.0 을 0.0 으로


def main():
    if not os.path.exists(SRC):
        print("원작 부착 표가 없습니다: " + SRC)
        return 1
    if not os.path.exists(ASSETS):
        print("요괴병기 에셋 매핑 표가 없습니다: " + ASSETS + " → python -I tools/data/gen_arm_assets.py")
        return 1
    text = open(SRC, "rb").read().decode("gb2312", errors="replace")
    orig = {}                    # (part, 원작 id) → (bone, pos, scale)
    for m in re.finditer(r"<(x[apbc])\s+([^>]*?)/?>", text):
        part = m.group(1)
        attrs = dict(re.findall(r'(\w+)="([^"]*)"', m.group(2)))
        wid = attrs.get("id", "").strip()
        if not wid.isdigit() or (part, wid) in orig:   # 원작 표에 같은 항목이 두 번 있으면 처음 것
            continue
        orig[(part, wid)] = (attrs.get("bone", "").strip(),
                             norm3(attrs.get("pos", ""), "0.0 0.0 0.0"),
                             norm3(attrs.get("scale", ""), "1.0 1.0 1.0"))
    rows, problems = [], []
    with open(ASSETS, encoding="utf-8") as f:
        for a in csv.DictReader(l for l in f if not l.startswith("#")):
            rid, aid = a["remake_id"], a["attach_id"]
            if not aid and rid in ATTACH_BORROW:
                aid = ATTACH_BORROW[rid]
                problems.append(f"{rid}: 중국판 부착 표에 없음 → {aid} 항목 값을 빌림 (추정, ATTACH_BORROW)")
            if not aid:
                problems.append(f"{rid}: 부착 표 항목 없음 (arm_assets attach_id 비어 있음), 손 무기를 그리지 않음")
                continue
            for part in ("xp", "xa", "xb", "xc"):
                model = a[part]
                entry = orig.get((part, aid))
                if entry is None and (not model or part == "xp"):
                    continue          # xp 크기 항목이 없으면 원작 기본값 1 (WeaponLook.PetScale)
                if entry is None or not model:
                    problems.append(f"{rid}: {part} 모델({model or '없음'})과 부착 표({aid} {'있음' if entry else '없음'})가 안 맞음")
                    continue
                bone, pos, scale = entry
                rows.append(f"{part}|{rid}|{model}|{bone}|{to_unity(pos)}|{scale}|{pos}")
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, "w", encoding="utf-8", newline="\n") as f:
        f.write("# 원작 요괴병기 부착 표 (중국판 Config/list_armsinfo.xml, 같은 엔진). tools/data/gen_armsinfo.py 로 생성 — 손으로 고치지 말 것\n")
        f.write("# 어느 원작 항목·모델을 쓰는지는 data/arm_assets.csv 가 정함 (gen_arm_assets.py)\n")
        f.write("# 좌표: pos = Unity 뼈 로컬 (원작 D3D pos x,y,z → -x,y,-z — glb 변환 Z 뒤집기 + glTFast X 뒤집기), orig_pos = 원작 표 값 그대로\n")
        f.write("# part|remake_id|model|bone|pos|scale|orig_pos\n")
        f.write("\n".join(rows) + "\n")
    print(f"부착 표 {len(rows)}줄 → {OUT}")
    for p in problems:
        print("주의:", p)
    return 0


if __name__ == "__main__":
    sys.exit(main())
