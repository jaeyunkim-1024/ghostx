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


def find_cfg(cn=False):
    """cn=False: 한국판 00.원본모델, cn=True: 중국판 02.중국판원본모델 (이름이 l_xxxxx 문자열 키, UTF-8) — map_batch.py 가 2차 맵 출구 검사에 씀"""
    model = "02.중국판원본모델" if cn else "00.원본모델"
    d = REPO
    while True:
        cand = os.path.join(d, "02.Content", "00.Blender", model, "raw", "interface", "list_minimap_cfg.xml")
        if os.path.isfile(cand):
            return cand
        parent = os.path.dirname(d)
        if parent == d:
            raise SystemExit(f"{model}/raw/interface/list_minimap_cfg.xml 을 찾지 못함 (리포 위 폴더에서 찾음)")
        d = parent


def num(s):
    v = float(s)
    v = 0.0 if v == 0 else v   # -0 → 0
    return f"{v:g}"


def read_routes(src):
    """→ [map, event, tomap, flag, name, x, y, z(게임 좌표 문자열)] 정렬된 목록. 한국판 euc-kr, 중국판은 xml 머리말이 UTF-8"""
    raw = open(src, "rb").read()
    enc = "utf-8" if b'encoding="UTF-8"' in raw[:200] else "euc-kr"
    text = raw.decode(enc, "replace")
    rows = []
    for m in re.finditer(r"<route\s+([^>]*?)/>", text):
        a = dict(re.findall(r'(\w+)="([^"]*)"', m.group(1)))
        x, y, z = (float(v) for v in a["pos"].split())
        rows.append([int(a["map"]), int(a["event"]), int(a["tomap"]), int(a["flag"]), a["name"].strip(), num(-x), num(y), num(-z)])
    # #56 (12-05): 같은 출구에 route 가 둘 이상이면 게임에 있는 맵으로 가는 route 를 앞에 둠 — 원작 202 event 203 은
    #   tomap 1(없는 맵) · 203 두 줄이라 처음 것(1)을 목적지로 쓰면 D 안내가 안 뜸 (PortalMarkers.RouteTo · 판정 json route 모두 첫 줄 사용)
    known = game_map_ids()
    rows.sort(key=lambda r: (r[0], r[1], not is_known_map(r[2], known), r[2]))
    return rows


def game_map_ids():
    """data/maps.csv 의 맵 번호 (게임에 있는 맵)"""
    ids = set()
    with open(os.path.join(REPO, "data", "maps.csv"), encoding="utf-8") as f:
        for line in f:
            head = line.split(",", 1)[0].strip()
            if head.isdigit():
                ids.add(int(head))
    return ids


def is_known_map(to, known):
    """tomap 0 = 시티맵(지역 선택), 그 밖에는 data/maps.csv 에 있는 맵"""
    return to == 0 or to in known


def route_index(rows):
    """(맵, event) → route dict (판정 json exits[].route 형식). 같은 키가 둘이면 처음 것 (정렬: tomap 작은 것)"""
    idx = {}
    known = game_map_ids()
    for mp, ev, to, fl, name, x, y, z in rows:
        prev = idx.get((mp, ev))
        if prev is not None and is_known_map(prev["toMap"], known) and not is_known_map(to, known):
            continue   # #56: 게임에 없는 맵(202 event 203 의 tomap 1)은 다른 목적지(alt)로도 남기지 않음
        r = idx.setdefault((mp, ev), {"event": ev, "toMap": to, "flag": fl, "name": name, "pos": [float(x), float(y), float(z)]})
        # FIN-A 11-29: 같은 출구에 다른 목적지 route 가 또 있으면 alt 로 남김 (한국판 121 event 1 → 119 · 1001 코어칩 저장고 두 판).
        #   서버가 진행 중 퀘스트 목표가 있는 판으로 보냄 (GameWorld.QuestRoute.cs, 추정 — 원작 서버 규칙 자료 없음)
        if r["toMap"] != to and to not in r.get("alt", []):
            r.setdefault("alt", []).append(to)
    return idx


def main():
    src = find_cfg()
    rows = read_routes(src)
    with open(OUT, "w", encoding="utf-8", newline="\n") as f:
        f.write("# 원작 맵 출구 표지 (list_minimap_cfg.xml route). tools/maps/export_map_routes.py 로 생성 — 손으로 고치지 말 것\n")
        f.write("# event = 출구 코드 % 1000, x·y·z = 게임 좌표 (원작 −x, y, −z), flag 뜻은 모름 (0 = 창고·코어칩저장고 등)\n")
        w = csv.writer(f, lineterminator="\n")
        w.writerow(["map", "event", "tomap", "flag", "name", "x", "y", "z"])
        w.writerows(rows)
    print(f"{len(rows)}건 → {OUT}")


if __name__ == "__main__":
    main()
