"""원작 맵 xml 판 예외 표 data/maps/xml_source.csv 읽기 (MAPUI 2026-11-28).

기본은 한국판 xml 먼저(KR 우선). 표의 source=CN 맵만 중국판 xml 을 먼저 쓴다 — 원작 몬스터 · NPC 배치표(중국판)와 맞는 판.
zfight_lint.asset_path · export_map_walk.export · Unity Editor/MapAssembler.FindSource 가 같은 표를 쓴다. numpy 없이 읽히게 따로 둠.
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
