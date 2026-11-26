"""원작 맵 출구 표지(이름·위치)를 data/map_routes.csv 로 내보낸다.

사용 (리포 루트에서):
    python -I tools/maps/export_map_routes.py

입력: <작업폴더>/02.Content/00.Blender/00.원본모델/raw/interface/list_minimap_cfg.xml (KR 원작, euc-kr, 리포 밖)
      <route map="120" tomap="0" event="0" flag="1" name="시티맵" pos="66 1.2 33"/>
출력: data/map_routes.csv — map,event,tomap,flag,name,x,y,z (게임 좌표)

- event = 맵 xml rangelist 출구 코드 % 1000 (맵 xml 403개 출구 중 278개가 이 규칙으로 맞음)
- 좌표: 원작 (x, y, z) → 게임 (−x, y, −z). export_map_walk.py · MapAssembler 와 같은 규칙
- 클라가 출구마다 초록 화살표(원작 이펙트 map_mark) + 이름을 띄울 때 쓴다 (PortalMarkers.cs).
  dataVersion 해시(GameData.Files)에 들어가지 않는 표시용 자료 — 서버는 읽지 않음.
근거·추정: 01.Rebuild/03.원작_동작_분석/04-포털_맵_표지.md
"""
import csv
import os
import re

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.normpath(os.path.join(HERE, "..", ".."))
OUT = os.path.join(REPO, "data", "map_routes.csv")


def find_cfg():
    d = REPO
    while True:
        cand = os.path.join(d, "02.Content", "00.Blender", "00.원본모델", "raw", "interface", "list_minimap_cfg.xml")
        if os.path.isfile(cand):
            return cand
        parent = os.path.dirname(d)
        if parent == d:
            raise SystemExit("raw/interface/list_minimap_cfg.xml 을 찾지 못함 (리포 위 폴더에서 찾음)")
        d = parent


def num(s):
    v = float(s)
    v = 0.0 if v == 0 else v   # -0 → 0
    return f"{v:g}"


def main():
    src = find_cfg()
    text = open(src, "rb").read().decode("euc-kr", "replace")
    rows = []
    for m in re.finditer(r"<route\s+([^>]*?)/>", text):
        a = dict(re.findall(r'(\w+)="([^"]*)"', m.group(1)))
        x, y, z = (float(v) for v in a["pos"].split())
        rows.append([int(a["map"]), int(a["event"]), int(a["tomap"]), int(a["flag"]), a["name"].strip(), num(-x), num(y), num(-z)])
    rows.sort(key=lambda r: (r[0], r[1], r[2]))
    with open(OUT, "w", encoding="utf-8", newline="\n") as f:
        f.write("# 원작 맵 출구 표지 (list_minimap_cfg.xml route). tools/maps/export_map_routes.py 로 생성 — 손으로 고치지 말 것\n")
        f.write("# event = 출구 코드 % 1000, x·y·z = 게임 좌표 (원작 −x, y, −z), flag 뜻은 모름 (0 = 창고·코어칩저장고 등)\n")
        w = csv.writer(f, lineterminator="\n")
        w.writerow(["map", "event", "tomap", "flag", "name", "x", "y", "z"])
        w.writerows(rows)
    print(f"{len(rows)}건 → {OUT}")


if __name__ == "__main__":
    main()
