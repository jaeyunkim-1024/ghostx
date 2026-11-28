"""원작 맵 xml 판 예외 표 data/maps/xml_source.csv 읽기 (MAPUI 2026-11-28).

기본은 한국판 xml 먼저(KR 우선). 표의 source=CN 맵만 중국판 xml 을 먼저 쓴다 — 원작 몬스터 · NPC 배치표(중국판)와 맞는 판.
zfight_lint.asset_path · export_map_walk.export · Unity Editor/MapAssembler.FindSource 가 같은 표를 쓴다. numpy 없이 읽히게 따로 둠.
자기 xml 이 없는 맵(미션 맵 대부분)은 원작 exe 처럼 map_<id % 1000>.xml — find_map_xml (C5 2026-11-29). json · 프리팹 이름은 게임 맵 id 그대로.
"""
import os

_cn = None


def cn_xml_maps():
    """source=CN 인 맵 번호 집합"""
    global _cn
    if _cn is None:
        _cn = set()
        p = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "data", "maps", "xml_source.csv")
        if os.path.isfile(p):
            for line in open(p, encoding="utf-8"):
                c = line.strip().split(",")
                if line.startswith("#") or len(c) < 2 or not c[0].isdigit():
                    continue
                if c[1].strip().upper() == "CN":
                    _cn.add(int(c[0]))
    return _cn


def xml_candidates(map_id):
    """원작 exe 0x553290 규칙 (C5 2026-11-29): map_<id>.xml 을 읽고, 없으면 map_<id % 1000>.xml.
    미션 맵(예 160220 = 미션 16 의 220 · 10110923 = 미궁 1011 의 923)은 대부분 자기 xml 이 없고 원래 맵 xml 을 같이 씀.
    master/map_minimap.csv 의 별칭 맵(자기 xml 없음) 393개 map_xml_id 가 전부 id % 1000 — 같은 결과 (C1 확인)."""
    ids = [map_id]
    if map_id >= 1000 and map_id % 1000 != 0:
        ids.append(map_id % 1000)
    return ids


def find_map_xml(map_id, dirs):
    """dirs = 한국판 → 중국판 순 폴더 목록(또는 폴더 하나). 순서: 판 예외(xml_source.csv CN 이면 중국판 폴더 먼저) →
    각 판 폴더에서 자기 xml → id % 1000 xml. zfight_lint.asset_path · export_map_walk · Unity MapAssembler.FindSource 와 같은 규칙. 없으면 None"""
    order = [dirs] if isinstance(dirs, str) else list(dirs)
    if len(order) > 1 and map_id in cn_xml_maps():
        order = order[::-1]
    for d in order:
        for i in xml_candidates(map_id):
            p = os.path.join(d, f"map_{i}.xml")
            if os.path.isfile(p):
                return p
    return None


def xml_id_of(path):
    """find_map_xml 결과 경로 → 실제 읽은 xml 맵 번호 (없으면 None)"""
    import re
    m = re.search(r"map_(\d+)\.xml$", path or "")
    return int(m.group(1)) if m else None
