"""합체·해제 바닥 원판 그림을 새로 만든다 (원작 potal_001.png · potal_002.png 대체).

원작 gx_arm / gx_disarm 의 바닥 원판 그림은 용 문양 원이다. 한국판 effect.pak 에도 똑같은 파일이 들어 있다.
사용자가 "너무 중국풍"이라고 해서 무늬만 GhostX 풍의 기계식 원(고리·눈금·호·점 고리)으로 바꾼다.
- 바꾸지 않는 것: 원작 스크립트(크기 2m, 2.4초/1.4초, 색 그래프, 알파 그래프, 가산 혼합). 원작과 똑같이 쓴다.
- 그림 형식은 원작에 맞춘다: 검은 바탕 + 색 선(가산 혼합이라 밝기 = 세기), 알파 255.
- 가장 밝은 색도 원작 그림의 최댓값에 맞춘다.
  - 합체 파랑 (7,130,192)
  - 해제 주황 (163,67,25)
- 해상도는 원작 256 → 512 로 올린다 (렌더 기준 v2: 선명도만 올림).

실행: python -I tools/fx/make_summon_rings.py  (외부 패키지 없음)
결과: client/GhostXClient/Assets/_Project/Art/FxCustom/gx_ring_arm.png · gx_ring_disarm.png
"""
import math
import os
import struct
import zlib

SIZE = 512
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.normpath(os.path.join(HERE, "..", "..", "client", "GhostXClient", "Assets", "_Project", "Art", "FxCustom"))


def smooth(edge_px, d_px):
    """선 가장자리 부드럽게: d_px(선 중심까지 거리, 픽셀) 가 반폭 안이면 1, 1px 에 걸쳐 0 으로"""
    return max(0.0, min(1.0, edge_px - d_px + 0.5))


def ring_mask(r, a_deg, px):
    """r: 0~1 (원 반지름 기준), a_deg: 0~360, px: 1 단위의 픽셀 수. 돌려줌: 세기 0~1+"""
    I = 0.0
    # 1) 바깥 고리 r 0.94, 24 토막 (토막 사이 3°)
    seg = a_deg % 15.0
    if 1.5 < seg < 13.5:
        I += smooth(0.008 * px, abs(r - 0.94) * px)
    # 2) 눈금 고리: 72 개, 6 개마다 길게
    k = round(a_deg / 5.0)
    da = abs(a_deg - k * 5.0) * math.pi / 180.0 * r * px  # 각도 차 → 호 길이(픽셀)
    long_tick = (k % 6 == 0)
    r0, r1 = (0.80, 0.89) if long_tick else (0.84, 0.89)
    if r0 <= r <= r1:
        I += 0.9 * smooth((1.6 if long_tick else 1.0), da)
    # 3) 이중 고리 r 0.76 · 0.72
    I += smooth(0.005 * px, abs(r - 0.76) * px)
    I += 0.7 * smooth(0.004 * px, abs(r - 0.72) * px)
    # 4) 굵은 호 3개 (r 0.60, 각 90°, 끝이 가늘어짐)
    for start in (15.0, 135.0, 255.0):
        t = (a_deg - start) % 360.0
        if t <= 90.0:
            taper = min(1.0, t / 12.0, (90.0 - t) / 12.0)
            I += 0.85 * smooth(0.022 * px * taper, abs(r - 0.60) * px)
    # 5) 점 고리 r 0.47, 36 개
    kd = round(a_deg / 10.0)
    ang = math.radians(kd * 10.0)
    ar = math.radians(a_deg)
    dx = r * math.cos(ar) - 0.47 * math.cos(ang)
    dy = r * math.sin(ar) - 0.47 * math.sin(ang)
    I += 0.9 * smooth(0.011 * px, math.hypot(dx, dy) * px)
    # 6) 안쪽 고리 r 0.33 + 짧은 바큇살 6개 (r 0.34~0.42)
    I += 0.8 * smooth(0.006 * px, abs(r - 0.33) * px)
    if 0.34 <= r <= 0.42:
        kb = round(a_deg / 60.0)
        db = abs(a_deg - kb * 60.0) * math.pi / 180.0 * r * px
        I += 0.8 * smooth(1.4, db)
    # 7) 가운데: 작은 고리 r 0.09 + 부드러운 빛
    I += 0.8 * smooth(0.005 * px, abs(r - 0.09) * px)
    I += 0.45 * math.exp(-(r / 0.13) ** 2)
    # 8) 원 안쪽 옅은 안개 (가장자리로 갈수록 밝게, 원 밖은 0)
    if r < 0.95:
        I += 0.16 * (r / 0.95) ** 2
    # 바깥 은은한 번짐
    I += 0.25 * math.exp(-((r - 0.94) / 0.03) ** 2)
    return I


def make(path, peak):
    rows = []
    c = (SIZE - 1) / 2.0
    px = SIZE / 2.0  # 반지름 1 = 256 픽셀
    for y in range(SIZE):
        row = bytearray([0])  # 필터 없음
        for x in range(SIZE):
            dx = (x - c) / px
            dy = (y - c) / px
            r = math.hypot(dx, dy)
            if r > 1.0:
                row += bytes((0, 0, 0, 255))
                continue
            a = (math.degrees(math.atan2(dy, dx)) + 360.0) % 360.0
            I = min(1.0, ring_mask(r, a, px))
            row += bytes((int(peak[0] * I + 0.5), int(peak[1] * I + 0.5), int(peak[2] * I + 0.5), 255))
        rows.append(bytes(row))
    raw = b"".join(rows)

    def chunk(t, d):
        return struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d) & 0xFFFFFFFF)

    png = b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", SIZE, SIZE, 8, 6, 0, 0, 0)) \
        + chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b"")
    with open(path, "wb") as f:
        f.write(png)
    print("wrote", path)


if __name__ == "__main__":
    os.makedirs(OUT, exist_ok=True)
    make(os.path.join(OUT, "gx_ring_arm.png"), (7, 130, 192))      # 원작 potal_001 최댓값 (파랑)
    make(os.path.join(OUT, "gx_ring_disarm.png"), (163, 67, 25))   # 원작 potal_002 최댓값 (주황)
