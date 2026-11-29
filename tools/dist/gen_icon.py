# -*- coding: utf-8 -*-
"""런처 · 게임 실행 아이콘 = 원작 고스트X 클라이언트 아이콘 (QA 3-1 #1, QA-L 2026-11-29).

원작 exe 의 아이콘 리소스를 읽기만 해서(실행 안 함) 그대로 옮긴다. 새로 그리지 않는다.
- 원작 한국판 `99.AS-IS Client/GhostX/GhostX.exe` 아이콘 그룹 116 = 눈알 + 가시 4개, 32×32 한 장뿐.
- 원작 중국판 게임 exe `GhostX Ultimate/hmzy.exe` 그룹 116 = 한국판과 **픽셀까지 같은** 아이콘 → 같은 아이콘임을 이 스크립트가 확인한다.
- 같은 눈알 아이콘의 고해상도판(16 ~ 256, 32bit 알파) = 원작 중국판 설치본 제거 프로그램 `GhostX Ultimate/unins000.exe` 의
  MAINICON(Inno Setup 이 설치 프로그램 아이콘 = 게임 아이콘을 넣은 것). 같은 개발사 · 같은 아이콘이라 이것을 쓴다(업스케일 불필요).
  중국판 hmzy.exe 그룹 117(「死神」 글자)은 중국판 전용이라 쓰지 않는다.

출력
- launcher/Art/ghostx.ico — 원작 32bit 항목 10개(256 PNG · 128 · 96 · 80 · 72 · 64 · 48 · 32 · 24 · 16) 바이트 그대로.
  런처 exe(ApplicationIcon) · 창 · 바탕화면/시작 메뉴 바로가기(exe 아이콘 0) · 앱 및 기능 제거 항목(DisplayIcon = exe,0) 이 이 하나를 쓴다.
- client/GhostXClient/Assets/_Project/Art/OriginalUI/AppIcon/ghostx_icon_<크기>.png — Unity 게임 exe 아이콘
  (WindowsReleaseBuild 가 빌드 전에 PlayerSettings 에 넣음). OriginalUI 는 원작 자료 폴더라 gitignore.

원작 파일이 없거나 아이콘이 기대와 다르면 오류로 멈춘다(몰래 대체 없음).
실행 (리포 루트): python -I -X utf8 tools/dist/gen_icon.py      — 표준 라이브러리만 씀
"""
import os
import struct
import sys
import zlib

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..'))
WORK = os.path.abspath(os.path.join(ROOT, '..', '..'))   # C:\Users\...\Desktop\ghostx
ASIS = os.path.join(WORK, '99.AS-IS Client')
KR_EXE = os.path.join(ASIS, 'GhostX', 'GhostX.exe')
CN_EXE = os.path.join(ASIS, 'GhostX Ultimate', 'hmzy.exe')
CN_UNINS = os.path.join(ASIS, 'GhostX Ultimate', 'unins000.exe')
OUT_ICO = os.path.join(ROOT, 'launcher', 'Art', 'ghostx.ico')
OUT_UNITY = os.path.join(ROOT, 'client', 'GhostXClient', 'Assets', '_Project', 'Art', 'OriginalUI', 'AppIcon')
UNITY_SIZES = (256, 128, 64, 48, 32, 16)   # Unity Standalone 아이콘 칸에 넣을 원작 크기 (512 · 1024 칸은 256 을 씀)

RT_ICON, RT_GROUP_ICON = 3, 14


def fail(msg):
    print('오류: ' + msg, file=sys.stderr)
    sys.exit(1)


# ---------------------------------------------------------------- PE 리소스 읽기 (읽기만)
def pe_resources(path):
    """{(type, id): bytes} — 이름 있는 항목은 id 자리에 문자열."""
    if not os.path.exists(path):
        fail(f'원작 파일이 없음: {path}')
    d = open(path, 'rb').read()
    if d[:2] != b'MZ':
        fail(f'PE 파일이 아님: {path}')
    pe = struct.unpack_from('<I', d, 0x3C)[0]
    if d[pe:pe + 4] != b'PE\0\0':
        fail(f'PE 머리가 없음: {path}')
    nsec, = struct.unpack_from('<H', d, pe + 6)
    opt_size, = struct.unpack_from('<H', d, pe + 20)
    opt = pe + 24
    magic, = struct.unpack_from('<H', d, opt)
    dd = opt + (96 if magic == 0x10B else 112)
    res_rva, res_size = struct.unpack_from('<II', d, dd + 2 * 8)
    if res_rva == 0:
        fail(f'리소스가 없음: {path}')
    secs = []
    for i in range(nsec):
        s = opt + opt_size + 40 * i
        vsize, va, rsize, raw = struct.unpack_from('<IIII', d, s + 8)
        secs.append((va, max(vsize, rsize), raw))

    def off(rva):
        for va, size, raw in secs:
            if va <= rva < va + size:
                return rva - va + raw
        fail(f'RVA 0x{rva:x} 를 파일 위치로 못 바꿈: {path}')

    base = off(res_rva)

    def name_of(entry_name):
        if entry_name & 0x80000000:
            p = base + (entry_name & 0x7FFFFFFF)
            n, = struct.unpack_from('<H', d, p)
            return d[p + 2:p + 2 + n * 2].decode('utf-16-le')
        return entry_name

    def entries(p):
        named, ids = struct.unpack_from('<HH', d, p + 12)
        for i in range(named + ids):
            nm, target = struct.unpack_from('<II', d, p + 16 + 8 * i)
            yield name_of(nm), target

    out = {}
    for typ, t1 in entries(base):
        if not t1 & 0x80000000:
            continue
        for rid, t2 in entries(base + (t1 & 0x7FFFFFFF)):
            if not t2 & 0x80000000:
                continue
            for _lang, t3 in entries(base + (t2 & 0x7FFFFFFF)):
                if t3 & 0x80000000:
                    continue
                rva, size = struct.unpack_from('<II', d, base + t3)
                out.setdefault((typ, rid), d[off(rva):off(rva) + size])
                break
    return out


def icon_group(res, gid, path):
    """[(w, h, colors, planes, bpp, bytes)] — RT_GROUP_ICON gid 순서대로"""
    g = res.get((RT_GROUP_ICON, gid))
    if g is None:
        fail(f'아이콘 그룹 {gid} 이 없음: {path}')
    _, typ, n = struct.unpack_from('<HHH', g, 0)
    items = []
    for i in range(n):
        w, h, cc, _r, planes, bpp, _size, nid = struct.unpack_from('<BBBBHHIH', g, 6 + 14 * i)
        blob = res.get((RT_ICON, nid))
        if blob is None:
            fail(f'아이콘 그룹 {gid} 의 그림 {nid} 이 없음: {path}')
        items.append((w or 256, h or 256, cc, planes, bpp, blob))
    return items


# ---------------------------------------------------------------- 아이콘 그림 → RGBA
def to_rgba(blob, size):
    """32bit 아이콘 항목(PNG 또는 BITMAPINFOHEADER DIB) → (w, h, RGBA bytes 위→아래)"""
    if blob[:8] == b'\x89PNG\r\n\x1a\n':
        return None   # PNG 는 그대로 복사해서 씀
    hsz, w, h2, _pl, bpp = struct.unpack_from('<IiiHH', blob, 0)
    h = h2 // 2
    if bpp != 32 or w != size or h != size:
        fail(f'예상 못 한 아이콘 형식 ({w}×{h} {bpp}bit, 기대 {size}×{size} 32bit)')
    row = w * 4
    px = blob[hsz:hsz + row * h]
    out = bytearray()
    for y in range(h - 1, -1, -1):      # DIB 는 아래 → 위
        r = px[y * row:(y + 1) * row]
        for x in range(w):
            b_, g_, r_, a_ = r[x * 4:x * 4 + 4]
            out += bytes((r_, g_, b_, a_))
    return w, h, bytes(out)


def png_bytes(w, h, rgba):
    def chunk(t, data):
        c = struct.pack('>I', len(data)) + t + data
        return c + struct.pack('>I', zlib.crc32(t + data) & 0xFFFFFFFF)
    raw = b''.join(b'\0' + rgba[y * w * 4:(y + 1) * w * 4] for y in range(h))
    return (b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('>IIBBBBB', w, h, 8, 6, 0, 0, 0))
            + chunk(b'IDAT', zlib.compress(raw, 9)) + chunk(b'IEND', b''))


def main():
    # 1) 한국판 = 중국판 게임 exe 아이콘이 같은지 (같은 아이콘이라야 중국판 설치본 고해상도판을 쓸 근거가 됨)
    kr = icon_group(pe_resources(KR_EXE), 116, KR_EXE)
    cn = icon_group(pe_resources(CN_EXE), 116, CN_EXE)
    if [i[5] for i in kr] != [i[5] for i in cn]:
        fail('원작 한국판 GhostX.exe 와 중국판 hmzy.exe 의 아이콘 116 이 다름 — 고해상도판 근거가 깨짐, 확인 필요')
    print(f'원작 한국판 GhostX.exe 아이콘 116: {[(i[0], i[4]) for i in kr]} = 중국판 hmzy.exe 116 과 같음')

    # 2) 같은 눈알 아이콘의 고해상도판 (중국판 설치본 제거 프로그램 MAINICON) 중 32bit 항목
    full = icon_group(pe_resources(CN_UNINS), 'MAINICON', CN_UNINS)
    best = {}
    for it in full:
        if it[4] == 32:
            best[it[0]] = it
    need = {256, 128, 64, 48, 32, 24, 16}
    if not need <= set(best):
        fail(f'고해상도판 32bit 크기가 모자람: 있음 {sorted(best)} / 필요 {sorted(need)}')
    order = sorted(best, reverse=True)

    # 3) launcher/Art/ghostx.ico — 원작 항목 바이트 그대로
    hdr = struct.pack('<HHH', 0, 1, len(order))
    pos = 6 + 16 * len(order)
    dirs, datas = b'', b''
    for s in order:
        w, h, cc, planes, bpp, blob = best[s]
        dirs += struct.pack('<BBBBHHII', w % 256, h % 256, cc, 0, planes, bpp, len(blob), pos + len(datas))
        datas += blob
    os.makedirs(os.path.dirname(OUT_ICO), exist_ok=True)
    with open(OUT_ICO, 'wb') as f:
        f.write(hdr + dirs + datas)
    print(f'런처 아이콘: {OUT_ICO} ({", ".join(str(s) for s in order)} · 32bit)')

    # 4) Unity 게임 exe 아이콘 PNG
    os.makedirs(OUT_UNITY, exist_ok=True)
    for s in UNITY_SIZES:
        blob = best[s][5]
        conv = to_rgba(blob, s)
        data = blob if conv is None else png_bytes(*conv)
        p = os.path.join(OUT_UNITY, f'ghostx_icon_{s}.png')
        with open(p, 'wb') as f:
            f.write(data)
    print(f'Unity 게임 아이콘: {OUT_UNITY} (ghostx_icon_{{{",".join(str(s) for s in UNITY_SIZES)}}}.png)')


if __name__ == '__main__':
    main()
