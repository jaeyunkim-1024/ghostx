"""전시 페이지 데이터 생성기 — 런처 대문 전시 페이지(showcase.json) + 요괴병기 합성표 · 대략적인 스토리 문서 + 원작 아이콘.

사용: python -I -X utf8 tools/site/gen_showcase.py   (대문 그림이 필요하므로 render_banners.py 를 먼저 한 번)

전시 페이지 = 런처 창 왼쪽 대문 영역 (사용자 2026-11-29 최종 결정, UI 는 LAUNCH 의 WPF). README 는 런처 다운로드 페이지.
만드는 것:
  - launcher/GhostX.Launcher/Showcase/showcase.json : 대문 문구 · 조작 키 · 카피라이트 · 1차/2차 · 합성표 · 생성표 · 스토리 (형식 = HANDOFF WEB 절).
                                                     그림 경로는 모두 docs/showcase/ 기준 (런처 빌드가 리소스로 포함)
                                                     + specs(실행 사양 탭: 리메이크 최소 · 권장 / 원작) — 저장 공간은 build/dist 실측이라
                                                       make_release.ps1 뒤 다시 돌리면 최신 빌드 크기로 바뀜 (QA 3-1 #2)
  - docs/showcase/합성표.md · 스토리.md : 같은 내용의 GitHub 문서판
  - 01.Rebuild/00.설계/전시페이지_미리보기.html : 런처 전시 화면과 같은 내용 · 디자인의 로컬 HTML 미리보기 (gen_showcase_preview.py,
                                                 색은 런처 App.xaml 에서 읽음 — 브라우저로 보고 피드백 → ShowcaseView.cs 에도 반영)
  - docs/showcase/icons/*.png : 원작 아이콘 (요괴병기 초상 128px · 재료 아이콘 92px · 미션 그림 316×296)
  - docs/showcase/icons/{npc,mob}/*.png : NPC · 몬스터 도감 그림 = 변환 모델 렌더 128px (피드백 #41 — npc_dogam_block 위 주석, Pillow 필요)

아이콘 규칙 (agent_rules — 원작 번호로 바로 찾지 않음):
  - 요괴병기 = 리메이크 ID → data/arm_assets.csv (출처 · 원작 ID · portrait_sheet/col/row) → 시트 칸 128px (클라 HudArt.ArmPortrait 와 같음)
  - 그 밖 아이템 = cubes.csv → souls.csv → arm_items.csv · items.csv png "열 행" + origin → 시트 {cn_}icon_item_{행//11+1:02} 칸 46px
    (클라 CubeAssets.Icon · GameData ItemIcons 와 같은 순서, RM 출처는 KR 시트)
  - 시트 = 클라에 반입된 업스케일 그림 client/.../GhostXOriginalUI/hud/*.png (원작 크기는 같은 폴더 manifest.txt) — 그래픽은 개선판 사용.
    시트가 없으면 몰래 대체하지 않고 오류로 멈춤 (먼저 python -I tools/ui/import_hud_assets.py).
  - 같은 칸(시트 · 열 · 행)은 파일 하나로 묶음: icons/<시트>_<열>_<행>.png

PNG 는 표준 라이브러리만으로 읽고 자름 (python -I 에서 PIL 을 못 씀).
"""
import csv
import json
import os
import re
import struct
import sys
import zlib

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.normpath(os.path.join(HERE, '..', '..'))
DATA = os.path.join(REPO, 'data')
HUD = os.path.join(REPO, 'client', 'GhostXClient', 'Assets', '_Project', 'Art', 'OriginalUI', 'Resources', 'GhostXOriginalUI', 'hud')
OUT = os.path.join(REPO, 'docs', 'showcase')
ICONS = os.path.join(OUT, 'icons')
LAUNCHER_JSON = os.path.join(REPO, 'launcher', 'GhostX.Launcher', 'Showcase', 'showcase.json')   # 런처 대문 전시 페이지 데이터

PORTRAIT_CELL, ICON_CELL, ICON_ROWS_PER_SHEET = 128, 46, 11
PORTRAIT_OUT = 128          # 초상은 업스케일 시트(×2)에서 잘라 128px 로 줄임
ICON_W_PORTRAIT, ICON_W_ITEM = 48, 32   # md 표시 크기 (px)


def fail(msg):
    print(f'[오류] {msg}', file=sys.stderr)
    sys.exit(1)


def rd(name):
    path = os.path.join(DATA, name)
    with open(path, encoding='utf-8') as f:
        return list(csv.DictReader(line for line in f if not line.startswith('#')))


# ---------------------------------------------------------------- PNG (8비트 RGBA/RGB, 비인터레이스)

class Png:
    def __init__(self, path):
        with open(path, 'rb') as f:
            b = f.read()
        if b[:8] != b'\x89PNG\r\n\x1a\n':
            fail(f'PNG 가 아님: {path}')
        pos, idat = 8, []
        while pos < len(b):
            n, typ = struct.unpack('>I4s', b[pos:pos + 8])
            body = b[pos + 8:pos + 8 + n]
            if typ == b'IHDR':
                self.w, self.h, bd, ct, _, _, il = struct.unpack('>IIBBBBB', body)
                if bd != 8 or ct not in (2, 6) or il != 0:
                    fail(f'지원하지 않는 PNG 형식 (비트 {bd} · 색 {ct} · 인터레이스 {il}): {path}')
                self.bpp = 4 if ct == 6 else 3
            elif typ == b'IDAT':
                idat.append(body)
            elif typ == b'IEND':
                break
            pos += 12 + n
        self.path = path
        self._z = zlib.decompressobj()
        self._buf = bytearray()
        self._src = iter(idat)
        self.rows = []          # 필터 푼 줄 (위에서부터 필요한 만큼만)
        self.stride = self.w * self.bpp

    def _need(self, y):
        """y 번째 줄까지 풀어 둠"""
        bpp, st = self.bpp, self.stride
        while len(self.rows) <= y:
            while len(self._buf) < st + 1:
                chunk = next(self._src, None)
                if chunk is None:
                    self._buf += self._z.flush()
                    if len(self._buf) < st + 1:
                        fail(f'PNG 데이터가 모자람: {self.path}')
                    break
                self._buf += self._z.decompress(chunk)
            ft = self._buf[0]
            r = bytearray(self._buf[1:st + 1])
            del self._buf[:st + 1]
            prev = self.rows[-1] if self.rows else bytearray(st)
            if ft == 1:
                for i in range(bpp, st):
                    r[i] = (r[i] + r[i - bpp]) & 255
            elif ft == 2:
                for i in range(st):
                    r[i] = (r[i] + prev[i]) & 255
            elif ft == 3:
                for i in range(st):
                    left = r[i - bpp] if i >= bpp else 0
                    r[i] = (r[i] + ((left + prev[i]) >> 1)) & 255
            elif ft == 4:
                for i in range(st):
                    a = r[i - bpp] if i >= bpp else 0
                    bb = prev[i]
                    c = prev[i - bpp] if i >= bpp else 0
                    p = a + bb - c
                    pa, pb, pc = abs(p - a), abs(p - bb), abs(p - c)
                    pr = a if (pa <= pb and pa <= pc) else (bb if pb <= pc else c)
                    r[i] = (r[i] + pr) & 255
            elif ft != 0:
                fail(f'알 수 없는 PNG 필터 {ft}: {self.path}')
            self.rows.append(r)

    def crop(self, x, y, w, h):
        """RGBA 줄 목록"""
        x, y = int(round(x)), int(round(y))
        w, h = int(round(w)), int(round(h))
        if x < 0 or y < 0 or x + w > self.w or y + h > self.h:
            fail(f'자를 칸이 그림 밖: {self.path} ({x},{y},{w},{h}) / {self.w}×{self.h}')
        self._need(y + h - 1)
        out = []
        for yy in range(y, y + h):
            seg = self.rows[yy][x * self.bpp:(x + w) * self.bpp]
            if self.bpp == 3:
                rgba = bytearray()
                for i in range(0, len(seg), 3):
                    rgba += seg[i:i + 3] + b'\xff'
                seg = rgba
            out.append(bytearray(seg))
        return out


def shrink(rows, size):
    """정수 배 상자 평균 축소 (RGBA)"""
    h = len(rows)
    k = h // size
    if k <= 1:
        return rows
    out = []
    kk = k * k
    for oy in range(size):
        src = rows[oy * k:(oy + 1) * k]
        line = bytearray(size * 4)
        for ox in range(size):
            for ch in range(4):
                s = 0
                for r in src:
                    base = ox * k * 4 + ch
                    for dx in range(k):
                        s += r[base + dx * 4]
                line[ox * 4 + ch] = (s + kk // 2) // kk
        out.append(line)
    return out


def write_png(path, rows):
    h, w = len(rows), len(rows[0]) // 4
    raw = bytearray()
    for r in rows:      # Sub 필터 (작게)
        f = bytearray(r)
        for i in range(len(r) - 1, 3, -1):
            f[i] = (r[i] - r[i - 4]) & 255
        raw += b'\x01' + f

    def chunk(t, d):
        return struct.pack('>I', len(d)) + t + d + struct.pack('>I', zlib.crc32(t + d) & 0xffffffff)
    data = b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('>IIBBBBB', w, h, 8, 6, 0, 0, 0)) + \
        chunk(b'IDAT', zlib.compress(bytes(raw), 9)) + chunk(b'IEND', b'')
    with open(path, 'wb') as f:
        f.write(data)


# ---------------------------------------------------------------- 시트 · 아이콘

def load_manifest():
    path = os.path.join(HUD, 'manifest.txt')
    if not os.path.exists(path):
        fail(f'반입된 HUD 그림이 없음: {path}\n  먼저 python -I tools/ui/import_hud_assets.py 로 원작 HUD 그림을 반입하세요.')
    m = {}
    with open(path, encoding='utf-8') as f:
        for line in f:
            p = line.split()
            if len(p) >= 3:
                m[p[0]] = (int(p[1]), int(p[2]))
    return m


MANIFEST = None
SHEETS = {}


def sheet(key):
    if key not in SHEETS:
        path = os.path.join(HUD, key + '.png')
        if not os.path.exists(path):
            fail(f'시트 그림이 없음: {path} (import_hud_assets.py 반입 목록 확인)')
        if key not in MANIFEST:
            fail(f'manifest.txt 에 원작 크기가 없음: {key}')
        print(f'  시트 읽기: {key}.png')
        SHEETS[key] = Png(path)
    return SHEETS[key]


MADE = {}


def cell_icon(key, col, row, cell, out_size):
    """시트 칸 → icons/<시트>_<열>_<행>.png, md 상대 경로 반환"""
    name = f'{key}_{col}_{row}.png'
    if name not in MADE:
        s = sheet(key)
        ow, oh = MANIFEST[key]
        sx, sy = s.w / ow, s.h / oh
        rows = s.crop(col * cell * sx, row * cell * sy, cell * sx, cell * sy)
        if out_size and len(rows) > out_size:
            rows = shrink(rows, out_size)
        write_png(os.path.join(ICONS, name), rows)
        MADE[name] = True
    return 'icons/' + name


MPIC_W, MPIC_H = 158, 148      # 원작 m_missionpic1 6×6 칸 (클라 MapUiMissionInfo 와 같음)


def mission_pic(png):
    """missions.csv png "시트 열 행" → icons/m_missionpic1_<열>_<행>.png (업스케일판 그대로, 2배)"""
    p = png.split()
    if len(p) != 3 or p[0] != '1':
        fail(f'미션 그림 칸 "{png}" 을 모름 (한국판 시트는 m_missionpic1 한 장)')
    col, row = int(p[1]), int(p[2])
    key = 'm_missionpic1'
    name = f'{key}_{col}_{row}.png'
    if name not in MADE:
        s = sheet(key)
        ow, oh = MANIFEST[key]
        sx, sy = s.w / ow, s.h / oh
        write_png(os.path.join(ICONS, name), s.crop(col * MPIC_W * sx, row * MPIC_H * sy, MPIC_W * sx, MPIC_H * sy))
        MADE[name] = True
    return 'icons/' + name


# ---------------------------------------------------------------- 데이터

_SEED_PREFIX = re.compile(r'^\s*GX-seed\s*:\s*', re.I)
_SEED_SERIAL = re.compile(r'^(GX-\d+[A-Z]*)\s+(.+)$', re.I)
_HANJA_PAREN = re.compile(r'\s*\([^)]*[㐀-鿿豈-﫿][^)]*\)')


def seed_display_name(original, weapon_name):
    """C# GameData.SeedDisplayName 과 같은 규칙 (사용자 결정 2026-11-30): "GX-seed : GX-101W 비류(飛流)" + 비류 → "비류(GX-101W)\""""
    rest = _SEED_PREFIX.sub('', original or '', count=1).strip()
    serial = None
    m = _SEED_SERIAL.match(rest)
    if m:
        serial, rest = m.group(1), m.group(2).strip()
    name = weapon_name.strip() if weapon_name and weapon_name.strip() else _HANJA_PAREN.sub('', rest).strip()
    if not name:
        name = rest
    return f'{name}({serial})' if serial else name


def main():
    global MANIFEST
    MANIFEST = load_manifest()
    os.makedirs(ICONS, exist_ok=True)
    for f in os.listdir(ICONS):           # 지난 생성물 정리 (이번에 안 쓰는 칸 남기지 않음)
        if f.endswith('.png'):
            os.remove(os.path.join(ICONS, f))
    for cat in ('npc', 'mob'):            # NPC · 몬스터 도감 렌더 (#41)
        d = os.path.join(ICONS, cat)
        if os.path.isdir(d):
            for f in os.listdir(d):
                if f.endswith('.png'):
                    os.remove(os.path.join(d, f))

    items = {r['id']: r for r in rd('items.csv')}
    arm_items = {r['id']: r for r in rd('arm_items.csv')}
    cubes = {r['id']: r for r in rd('cubes.csv')}
    souls = {r['item_id']: r for r in rd('souls.csv')}
    assets = {r['remake_id']: r for r in rd('arm_assets.csv')}
    fams = {r['id']: r['name'] for r in rd('families.csv')}
    combine = rd('arm_combine.csv')
    create = rd('arm_create.csv')
    # 시드 화면 이름 = 게임과 똑같이 "비류(GX-101W)" (GhostX.Shared GameData.SeedDisplayName — Shared 테스트가 showcase.json 과 대조)
    seed_wid = {r['seed']: r['weapon_id'] for r in create if r['seed'] not in ('', '0')}
    for t in (items, arm_items):
        for iid, r in t.items():
            if r['type'] == 'seed':
                w = items.get(seed_wid.get(iid, ''))
                r['name'] = seed_display_name(r['name'], w['name'] if w and w['name'] else None)

    def phase1(wid):
        it = items.get(wid)
        return it is not None and it['type'] == 'weapon' and it['phase'] == '1'

    def wname(wid):
        it = items.get(wid)
        if not it:
            fail(f'요괴병기 {wid} 가 items.csv 에 없음')
        return it['name']

    def portrait(wid):
        a = assets.get(wid)
        if not a:
            fail(f'요괴병기 {wid} 가 arm_assets.csv 에 없음 (리메이크 ID → 원작 ID 표)')
        if not a['portrait_sheet']:
            fail(f'요괴병기 {wid} {a["name"]} 은 원작 초상이 없음 (arm_assets portrait_sheet 비어 있음)')
        key = a['portrait_sheet'] if a['portrait_src'] == 'KR' else 'cn_' + a['portrait_sheet']
        if a['portrait_src'] not in ('KR', 'CN'):
            fail(f'요괴병기 {wid} 초상 출처 "{a["portrait_src"]}" 를 모름')
        return cell_icon(key, int(a['portrait_col']), int(a['portrait_row']), PORTRAIT_CELL, PORTRAIT_OUT)

    def item_name(iid):
        r = arm_items.get(iid) or items.get(iid)
        if not r:
            fail(f'아이템 {iid} 이름을 못 찾음 (arm_items.csv · items.csv)')
        return r['name']

    def item_icon(iid):
        png = origin = None
        for t in (cubes, souls):
            if iid in t:
                png, origin = t[iid]['png'], t[iid]['origin']
                break
        else:
            r = arm_items.get(iid) or items.get(iid)
            if r and r.get('png'):
                png, origin = r['png'], ('KR' if r['origin'] == 'RM' else r['origin'])
        if not png:
            fail(f'아이템 {iid} {item_name(iid)} 의 원작 아이콘 칸이 없음 (cubes · souls · arm_items · items png)')
        if origin not in ('KR', 'CN'):
            fail(f'아이템 {iid} 출처 "{origin}" 를 모름 (KR/CN)')
        col, row = (int(v) for v in png.split())
        key = f'{"cn_" if origin == "CN" else ""}icon_item_{row // ICON_ROWS_PER_SHEET + 1:02d}'
        return cell_icon(key, col, row % ICON_ROWS_PER_SHEET, ICON_CELL, 0)

    def wcell(wid, size=ICON_W_PORTRAIT):
        return f'<img src="{portrait(wid)}" width="{size}" alt=""><br>**{wname(wid)}**'

    def icell(iid, cnt=None, size=ICON_W_ITEM):
        n = item_name(iid)
        c = f' ×{cnt}' if cnt else ''
        return f'<img src="{item_icon(iid)}" width="{size}" alt="" title="{n}"> {n}{c}'

    # ---- 1차 걸러내기
    c1 = [r for r in combine if phase1(r['a']) and phase1(r['b']) and phase1(r['result'])]
    c_skip = len(combine) - len(c1)
    m1 = [r for r in create if phase1(r['weapon_id'])]
    m_skip = len(create) - len(m1)
    req = {r['weapon_id']: int(r['req_level']) for r in create}
    weapons1 = sorted((w for w in items.values() if w['type'] == 'weapon' and w['phase'] == '1'), key=lambda w: int(w['id']))

    print(f'1차 합성 {len(c1)}개 (2차 제외 {c_skip}) · 생성 {len(m1)}종 (2차 제외 {m_skip}) · 1차 요괴병기 {len(weapons1)}종')

    # ---- 합성표.md
    L = []
    L += ['<!-- tools/site/gen_showcase.py 생성물 (data/arm_combine.csv · arm_create.csv · items.csv) — 손으로 고치지 말 것 -->', '',
          '<p align="center"><img src="img/head_combine.png" width="880" alt="요괴병기 합성표 — 1차 · 한국판, 합성 45개 · 생성 101종"></p>', '',
          '<p align="center"><sub><a href="../../README.md">← 처음으로</a> · 아이콘은 원작 그림(업스케일판) · 브라우저에서 <b>Ctrl + F</b> 로 요괴병기 이름을 찾으면 빠릅니다</sub></p>', '',
          '| 바로 가기 | |', '|:---|:---|',
          '| **합성** · 결과 계열 | ' + ' · '.join(f'[{fams[f]}](#합성--{fams[f]})' for f in sorted(fams)) + ' |',
          '| **재료로 찾기** | [내 요괴병기가 어디에 쓰이나](#재료로-찾기) |',
          '| **생성** · 계열 | ' + ' · '.join(f'[{fams[f]}](#생성--{fams[f]})' for f in sorted(fams)) + ' |', '',
          '요괴병기 계열은 ' + ' · '.join(fams[k] for k in sorted(fams)) +
          ' 다섯 가지입니다 (요괴병기 번호 첫 자리). 직업이 없고, 장착한 요괴병기의 계열이 싸우는 방식을 정합니다.', '']

    all100 = all(r['chance'] == '100' for r in c1)
    L += ['## 합성', '',
          '요괴병기 메뉴의 **합성** 탭에 재료 요괴병기 두 개(순서 상관없음)를 넣으면 결과 요괴병기가 나옵니다. 재료 두 개는 사라집니다.',
          f'1차 합성 조합 **{len(c1)}개**' + (' — 모두 확률 100%.' if all100 else '.'), '']
    for fid in sorted(fams):
        rows = sorted((r for r in c1 if r['result'][0] == fid), key=lambda r: (int(r['result']), int(r['a'])))
        L += [f'### 합성 · {fams[fid]}', '']
        if not rows:
            L += ['(1차에는 이 계열 결과 합성이 없습니다.)', '']
            continue
        L += ['| 재료 | | 재료 | | 결과 |' + ('' if all100 else ' 확률 |'),
              '|:---:|:---:|:---:|:---:|:---:|' + ('' if all100 else ':---:|')]
        for r in rows:
            L.append(f'| {wcell(r["a"], 40)} | ＋ | {wcell(r["b"], 40)} | → | {wcell(r["result"], 56)} |' +
                     ('' if all100 else f' {r["chance"]}% |'))
        L.append('')

    use = {}
    for r in c1:
        for k, other in (('a', 'b'), ('b', 'a')):
            use.setdefault(r[k], []).append((r[other], r['result']))
    L += ['## 재료로 찾기', '',
          '가진 요괴병기가 어떤 합성의 재료가 되는지 번호 순으로 정리했습니다.', '',
          '| 요괴병기 | 같이 넣을 재료 → 결과 |', '|:---|:---|']
    for wid in sorted(use, key=int):
        parts = [f'{wname(o)} → **{wname(res)}**' for o, res in sorted(use[wid], key=lambda t: int(t[1]))]
        L.append(f'| <img src="{portrait(wid)}" width="32" alt=""> {wname(wid)} | ' + '<br>'.join(parts) + ' |')
    L.append('')

    L += ['## 생성', '',
          '요괴병기 메뉴의 **생성** 탭에서 만듭니다. 순서:',
          '1. **GX-Seed** 를 가방에서 오른쪽 클릭 → 도감에 등록 (등록된 요괴병기만 생성할 수 있습니다).',
          '2. 필요한 재료를 모읍니다 (요혼 · 부품 등).',
          '3. 캐릭터 레벨이 **필요 레벨** 이상이면 생성.', '',
          f'1차에 생성할 수 있는 요괴병기는 **{len(m1)}종**입니다.', '']
    for fid in sorted(fams):
        rows = sorted((r for r in m1 if r['weapon_id'][0] == fid), key=lambda r: (int(r['req_level']), int(r['weapon_id'])))
        L += [f'### 생성 · {fams[fid]}', '', '| 요괴병기 | 필요 레벨 | GX-Seed | 재료 |', '|:---:|:---:|:---|:---|']
        for r in rows:
            mats = []
            for m in r['materials'].split():
                iid, cnt = m.split('x')
                mats.append(icell(iid, cnt))
            L.append(f'| {wcell(r["weapon_id"])} | Lv {r["req_level"]} | {icell(r["seed"])} | ' + '<br>'.join(mats) + ' |')
        L.append('')
    L += ['---', '', f'1차 요괴병기 {len(weapons1)}종 기준 · 2차(중국판) 요괴병기는 2차 업데이트 때 이 표에 추가됩니다.', '']
    with open(os.path.join(OUT, '합성표.md'), 'w', encoding='utf-8', newline='\n') as f:
        f.write('\n'.join(L))

    # ---- 스토리.md
    story = write_story()

    # ---- 런처 전시 페이지 데이터 (사용자 2026-11-29 최종: 전시 페이지 = 런처 창 왼쪽 대문 영역, UI = LAUNCH 의 WPF)
    def wobj(wid):
        return {'id': int(wid), 'name': wname(wid), 'family': int(wid[0]), 'icon': portrait(wid)}

    def iobj(iid, cnt=None):
        o = {'id': int(iid), 'name': item_name(iid), 'icon': item_icon(iid)}
        if cnt is not None:
            o['count'] = int(cnt)
        return o

    # ---- 요괴병기 도감 · 재화/상점 탭 (전시 피드백 W9 · W8, 2026-11-29 BOARD) — 숫자는 전부 data/*.csv 그대로
    ctx = {'items': items, 'arm_items': arm_items, 'fams': fams, 'combine': c1, 'create': create, 'phase1': phase1,
           'wname': wname, 'portrait': portrait, 'item_name': item_name, 'item_icon': item_icon}
    dogam = dogam_block(ctx)
    shops = shops_block(ctx)
    currency = currency_block(shops)
    print(f'도감 {len(dogam)}종 · 상점 {len(shops)}곳 (품목 {sum(len(s["items"]) for s in shops)}줄)')
    npc_dogam, _ = npc_dogam_block(ctx, shops)     # NPC 도감 (피드백 #41)
    mob_dogam, _, drop_items = mob_dogam_block(ctx)   # 몬스터 도감 (피드백 #41) · 아이템 드롭 찾기 (#30)
    convert_renders()

    hero = json.loads(json.dumps(HERO))
    data = {
        'version': 1,
        'generator': 'tools/site/gen_showcase.py',
        'asset_root': 'docs/showcase',   # 아래 그림 경로는 모두 리포 docs/showcase/ 기준 (런처 빌드가 리소스로 포함)
        'hero': hero,
        'families': [{'id': int(k), 'name': fams[k]} for k in sorted(fams)],
        # 'changes'(원작과 다른 점 탭)는 전시 피드백 W2(2026-11-29)로 탭과 함께 삭제
        'phases': PHASES,
        'combine': [{'a': wobj(r['a']), 'b': wobj(r['b']), 'result': wobj(r['result']), 'chance': int(r['chance'])}
                    for r in sorted(c1, key=lambda r: (int(r['result']), int(r['a'])))],
        'create': [{'weapon': wobj(r['weapon_id']), 'req_level': int(r['req_level']), 'seed': iobj(r['seed']),
                    'materials': [iobj(*m.split('x')) for m in r['materials'].split()]}
                   for r in sorted(m1, key=lambda r: (int(r['weapon_id'][0]), int(r['req_level']), int(r['weapon_id'])))],
        'story': story,
        'dogam': dogam,           # 요괴병기 도감 탭 (전시 피드백 W9)
        'npc_dogam': npc_dogam,   # 도감 탭 NPC (피드백 #41)
        'mob_dogam': mob_dogam,   # 도감 탭 몬스터 (피드백 #41)
        'drop_items': drop_items, # 도감 탭 아이템 — 아이템 → 떨어뜨리는 몬스터 · 나오는 곳 (#30, 확률 없음)
        'currency': currency,     # 재화 · 상점 탭 위쪽 — 원 · BP · GP (전시 피드백 W8)
        'shops': shops,           # 재화 · 상점 탭 — NPC 상점별 판매 목록 (전시 피드백 W8)
        'specs': specs_block(),   # 실행 사양 탭 (QA 3-1 #2)
    }
    for p in [hero['image'], hero['image_wide']] + list(hero['tiles'].values()) + list(hero['headers'].values()):
        if not os.path.exists(os.path.join(OUT, p)):
            fail(f'대문 그림이 없음: docs/showcase/{p} — 먼저 python -I -X utf8 tools/site/render_banners.py')
    os.makedirs(os.path.dirname(LAUNCHER_JSON), exist_ok=True)
    with open(LAUNCHER_JSON, 'w', encoding='utf-8', newline='\n') as f:
        json.dump(data, f, ensure_ascii=False, indent=1)
        f.write('\n')
    print(f'아이콘 {len(MADE)}개 → {ICONS}')
    print(f'출력: {os.path.join(OUT, "합성표.md")} · {os.path.join(OUT, "스토리.md")} · {LAUNCHER_JSON}')
    write_preview_html(data)


def write_preview_html(data):
    """같은 showcase.json 으로 로컬 HTML 미리보기(01.Rebuild/00.설계/전시페이지_미리보기.html)도 갱신 (QA 3-2 #22 추가 요청).
    python -I 는 이 폴더를 sys.path 에 안 넣으므로 파일 경로로 불러옴."""
    import importlib.util
    spec = importlib.util.spec_from_file_location('gen_showcase_preview', os.path.join(HERE, 'gen_showcase_preview.py'))
    mod = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)
    mod.write_preview(data)


# ---------------------------------------------------------------- 요괴병기 도감 (전시 피드백 W9) · 재화 · 상점 (W8)
# 근거 = data/*.csv (생성기 산출물 — 원작 list_arm · 도감 data.js · 확정 결정이 이미 들어 있음). 1차(phase 1)만. 숫자를 새로 만들지 않음.
SKILL_KEYS = 'QWERZXCV'                      # weapon_skills.csv slot 1~8 (원작 list_arm skill 8칸)
STAT_NAMES = ['힘', '기', '체', '속', '인']    # weapon_levels.csv stat 순서 (원작 정보창)
KIND_NAMES = {'seed': 'GX-Seed', 'cube': '큐브', 'soul': '요혼', 'costume': '의상', 'gear': '장비', 'material': '재료',
              'consumable': '소비', 'etc': '기타', 'weapon': '요괴병기', 'armor': '장비', 'accessory': '장비', 'revive': '소비'}
SHOP_LABEL = {'gold': '상점', 'bp': 'BP상점'}   # 원작 NPC 대화 선택지 [상점] · [BP상점] (npc_shops.csv code 주석)


def _lst(names, limit):
    names = list(dict.fromkeys(names))
    return ' · '.join(names[:limit]) + (f' 외 {len(names) - limit}' if len(names) > limit else '')


def dogam_block(ctx):
    items, arm_items, phase1, wname = ctx['items'], ctx['arm_items'], ctx['phase1'], ctx['wname']
    levels = {r['weapon_id']: r for r in rd('weapon_levels.csv')}
    skills = {r['id']: r for r in rd('skills.csv')}
    wskills = {}
    for r in rd('weapon_skills.csv'):
        wskills.setdefault(r['weapon_id'], []).append(r)
    create = {r['weapon_id']: r for r in ctx['create']}
    monsters = {r['id']: r for r in rd('monsters.csv') if r['phase'] == '1'}
    npcs = {r['id']: r for r in rd('npcs.csv')}
    maps = {r['id']: r['name'] for r in rd('maps.csv')}
    quests = {r['id']: r for r in rd('quests.csv') if r['phase'] == '1'}
    missions = [r for r in rd('missions.csv') if r['phase'] == '1']
    drops, shops, qrew, exch = {}, {}, {}, {}
    for r in rd('drops.csv'):
        if r['monster_id'] in monsters:
            drops.setdefault(r['item_id'], []).append(r['monster_id'])
    for r in rd('npc_shops.csv'):
        shops.setdefault(r['item_id'], []).append(r)
    for r in rd('quest_rewards.csv'):
        if r['quest'] in quests:
            qrew.setdefault(r['item'], []).append(r['quest'])
    for r in rd('npc_exchanges.csv'):
        exch.setdefault(r['reward'], []).append(r)

    def mob(mid):
        m = monsters[mid]
        return f'{m["name"]}{" (보스)" if m["boss"] == "1" else ""} Lv {m["level"]}'

    def npc_at(nid):
        n = npcs.get(nid)
        if not n:
            fail(f'상점 NPC {nid} 가 npcs.csv 에 없음')
        return f'{n["name"]} ({maps.get(n["map"], "맵 " + n["map"])})'

    out = []
    weapons = sorted((w for w in items.values() if phase1(w['id'])), key=lambda w: int(w['id']))
    for w in weapons:
        wid = w['id']
        lv = levels.get(wid)
        if not lv:
            fail(f'요괴병기 {wid} {w["name"]} 가 weapon_levels.csv 에 없음')
        cr = create.get(wid)
        seed = cr['seed'] if cr else None
        get = []
        if cr:
            mats = [m.split('x') for m in cr['materials'].split()]
            get.append({'how': '생성', 'text': f'Lv {cr["req_level"]} 부터 · GX-Seed 「{ctx["item_name"](seed)}」 를 도감에 등록하고 재료 '
                        + ', '.join(f'{ctx["item_name"](i)} ×{n}' for i, n in mats), 'tab': 'create'})
        for r in ctx['combine']:
            if r['result'] == wid:
                get.append({'how': '합성', 'text': f'{wname(r["a"])} ＋ {wname(r["b"])} ({r["chance"]}%)', 'tab': 'combine'})
        for o in weapons:
            ol = levels.get(o['id'])
            if ol and ol['evolve_to'] == wid:
                get.append({'how': '진화', 'text': f'{o["name"]} 이(가) 요괴병기 Lv {ol["evolve_level"]} 에 진화', 'weapon': int(o['id'])})
        for iid, what in ((wid, '요괴병기'), (seed, 'GX-Seed')):
            if not iid:
                continue
            if iid in drops:
                get.append({'how': f'{what} 드롭', 'text': _lst([mob(m) for m in sorted(drops[iid], key=lambda m: (int(monsters[m]['level']), int(m)))], 6)})
            for s in shops.get(iid, []):
                unit = 'BP' if s['currency'] == 'bp' else '원'
                get.append({'how': f'{what} {SHOP_LABEL[s["currency"]]}', 'text': f'{npc_at(s["npc"])} · {int(s["price"]):,} {unit}'})
            if iid in qrew:
                get.append({'how': f'{what} 퀘스트 보상', 'text': _lst([f'「{quests[q]["title"]}」' for q in qrew[iid]], 4)})
            for m in missions:
                toks = [t.split()[0] for t in m['rewards'].split(';') if t.strip()]
                if iid in toks:
                    get.append({'how': f'{what} 미션 보상', 'text': f'미션 {m["id"]} 「{m["title"]}」 퍼펙트 클리어'})
            for e in exch.get(iid, []):
                get.append({'how': f'{what} 교환', 'text': f'{npc_at(e["npc"])} · [아이템교환] Lv {e["lv_min"]}~{e["lv_max"]} · 재료 '
                            + ', '.join(f'{ctx["item_name"](q.split(":")[0])} ×{q.split(":")[1]}' for q in e['req'].split(';') if q)})
        ev = None
        if lv['evolve_to'] and lv['evolve_to'] != '0':
            to = lv['evolve_to']
            ev = {'id': int(to), 'name': items[to]['name'] if to in items else '', 'level': int(lv['evolve_level'] or 0), 'phase1': phase1(to)}
        sk = []
        for r in sorted(wskills.get(wid, []), key=lambda r: int(r['slot'])):
            s = skills.get(r['skill_id'])
            if not s:
                fail(f'요괴병기 {wid} 스킬 {r["skill_id"]} 가 skills.csv 에 없음')
            sk.append({'key': SKILL_KEYS[int(r['slot']) - 1], 'name': s['name'], 'gp': int(float(s['mp'] or 0)), 'cooldown': float(s['cooldown'] or 0)})
        used = [{'with': wname(r['b'] if r['a'] == wid else r['a']), 'result': wname(r['result'])}
                for r in ctx['combine'] if wid in (r['a'], r['b'])]
        out.append({
            'id': int(wid), 'name': w['name'], 'code': lv['code'], 'type': lv['type'], 'family': int(wid[0]),
            'icon': ctx['portrait'](wid), 'atk': int(w['atk']), 'def': int(w['def']), 'base_level': int(lv['base_level']),
            'req_level': int(cr['req_level']) if cr else 0,
            'stat': [{'name': n, 'value': int(v)} for n, v in zip(STAT_NAMES, lv['stat'].split())],
            'desc': (cr['comment'] if cr else '').strip(), 'skills': sk, 'evolve_to': ev, 'get': get, 'used_in': used,
        })
    return out


def shops_block(ctx):
    items, arm_items = ctx['items'], ctx['arm_items']
    npcs = {r['id']: r for r in rd('npcs.csv')}
    maps = {r['id']: r['name'] for r in rd('maps.csv')}
    seed_weapon = {r['seed']: r['weapon_id'] for r in ctx['create']}
    out, idx, skipped = [], {}, 0
    for r in rd('npc_shops.csv'):
        n = npcs.get(r['npc'])
        if not n:
            fail(f'상점 NPC {r["npc"]} 가 npcs.csv 에 없음')
        if n['origin'] != 'KR':           # 1차 = 한국판 NPC (중국판 NPC 는 2차)
            skipped += 1
            continue
        iid = r['item_id']
        it = items.get(iid) or arm_items.get(iid)
        if not it:
            fail(f'상점 품목 {iid} 가 items.csv · arm_items.csv 에 없음')
        ph = it.get('phase') or (items.get(seed_weapon.get(iid, ''), {}).get('phase') if it['type'] == 'seed' else '1')
        if ph != '1':
            skipped += 1
            continue
        key = (r['npc'], r['code'], r['currency'])
        if key not in idx:
            idx[key] = len(out)
            out.append({'npc': int(r['npc']), 'name': n['name'], 'map': maps.get(n['map'], f'맵 {n["map"]}'), 'currency': r['currency'],
                        'label': SHOP_LABEL[r['currency']], 'items': []})
        out[idx[key]]['items'].append({'id': int(iid), 'name': ctx['item_name'](iid), 'icon': ctx['item_icon'](iid),
                                       'kind': KIND_NAMES.get(it['type'], it['type']), 'price': int(r['price'])})
    if skipped:
        print(f'  상점: 1차가 아닌 품목 {skipped}줄 뺌')
    # 칩 이름: 같은 이름 NPC 가 두 곳에 있으면(제노바 — 루나 연구소 · 빼마 내부 회랑) 위치를 붙여 구분
    for s in out:
        dup = len({x['npc'] for x in out if x['name'] == s['name']}) > 1
        s['chip'] = f'{s["name"]}({s["map"]}) · {s["label"]}' if dup else f'{s["name"]} · {s["label"]}'
    return out


def currency_block(shops):
    """원 · BP · GP 안내 (화면 표기 = 원작 용어 그대로 — 메모리 project-currency-gp · project-bp-from-hunting).
    범위 숫자는 monsters.csv · quests.csv · npc_shops.csv, 요금은 서버 규칙 C# 상수를 읽어 씀 (지어내지 않음 — 못 읽으면 오류로 멈춤)."""
    import re
    shared = os.path.join(REPO, 'server', 'src', 'GhostX.Shared')

    def const(rel, name):
        src = open(os.path.join(shared, rel), encoding='utf-8').read()
        m = re.search(rf'\b{name}\s*=\s*([\d_]+)', src)
        if not m:
            fail(f'서버 규칙 상수 {name} 를 {rel} 에서 못 읽음')
        return int(m.group(1).replace('_', ''))

    flight = const('Data/CityZones.cs', 'FlightFare')
    contract = const('Rules/SocialRules.cs', 'MarketContractFee')
    mfee = const('Rules/SocialRules.cs', 'MarketFeePercent')
    crew = const('Rules/SocialRules.cs', 'CrewCreateFee')
    ms = [m for m in rd('monsters.csv') if m['phase'] == '1']

    def rng(group, lo, hi):
        g = sorted(group, key=lambda m: (int(m['level']), int(m['id'])))
        a, b = g[0], g[-1]

        def span(m):
            x, y = int(m[lo]), int(m[hi])
            return f'{x}' if x == y else f'{x}~{y}'
        return (int(a['level']), span(a), ''), (int(b['level']), span(b), '')
    normal = [m for m in ms if m['boss'] != '1']
    boss = [m for m in ms if m['boss'] == '1']
    (gl1, g1, _), (gl2, g2, _) = rng(normal, 'gold_min', 'gold_max')
    (bl1, b1, _), (bl2, b2, _) = rng(normal, 'bp_min', 'bp_max')
    (kl1, k1, _), (kl2, k2, _) = rng(boss, 'bp_min', 'bp_max')
    qmoney = [int(q['money']) for q in rd('quests.csv') if q['phase'] == '1' and q['money'] not in ('', '0')]
    gold_items = sum(len(s['items']) for s in shops if s['currency'] == 'gold')
    bp_items = sum(len(s['items']) for s in shops if s['currency'] == 'bp')
    gold_npcs = _lst([s['name'] for s in shops if s['currency'] == 'gold'], 9)
    bp_npcs = _lst([s['name'] for s in shops if s['currency'] == 'bp'], 9)
    bpshop = [r for r in rd('tuning.csv') if r['key'].startswith('bpshop.')]
    cash_names = _lst([r['note'].split(' (')[0] for r in bpshop], 6)
    return {
        'note': '게임 안 화면 표기는 원작 그대로 — 화폐 「원」, 상점 포인트 「BP」, 기력 「GP」. 현금 결제(캐시)는 없습니다.',
        'cards': [
            {'name': '원', 'kicker': 'MONEY', 'brush': 'SLime', 'what': '게임 화폐. 가방 아래 「원」 칸에 쉼표로 표시됩니다.',
             'earn': [f'몬스터를 잡으면 몬스터마다 정해진 원 (일반 Lv {gl1} {g1}원 → Lv {gl2} {g2}원)',
                      f'퀘스트 보상 (1차 퀘스트 {len(qmoney)}개, 최대 {max(qmoney):,}원)' if qmoney else '퀘스트 보상',
                      f'마켓에 올린 물건이 팔리면 (수수료 {mfee}%)'],
             'spend': [f'NPC [상점] 물건 {gold_items}가지 — {gold_npcs}',
                       f'마켓 구매 · 마켓 계약 {contract:,}원', f'시티맵 비행 {flight:,}원', f'크루 만들기 {crew:,}원',
                       '요괴병기 은행 칸 늘리기 · 소마 분리']},
            {'name': 'BP', 'kicker': 'POINT', 'brush': 'SCyan', 'what': '상점 포인트. 원작의 대전(PvP) 포인트 자리 — 리메이크엔 PvP 가 없어 사냥으로 얻습니다.',
             'earn': [f'몬스터를 잡을 때마다 몬스터별 최소~최대 사이에서 랜덤 (일반 Lv {bl1} {b1} → Lv {bl2} {b2} BP)',
                      f'보스는 더 많이 (Lv {kl1} {k1} → Lv {kl2} {k2} BP)',
                      '파티 사냥은 경험치를 받는 사람마다 각자 따로 굴림 (나누지 않음)'],
             'spend': [f'NPC [BP상점] 물건 {bp_items}가지 — {bp_npcs} (GX-Seed · 큐브 · 장비 · 의상 등)',
                       f'원작 캐시 상품도 BP상점에서: {cash_names} (원작 캐시 값 × 2 BP)']},
            {'name': 'GP', 'kicker': 'ENERGY', 'brush': 'SMagenta', 'what': '기력 — 화폐가 아닙니다. HUD 의 HP · GP 막대 중 GP.',
             'earn': ['시간이 지나거나 소다수 같은 원작 음료 아이템으로 회복'], 'spend': ['요괴병기 스킬을 쓸 때 (스킬마다 GP 값 — 도감 탭 스킬 칸)']},
        ],
    }


# ---------------------------------------------------------------- NPC · 몬스터 도감 (피드백 #41, 2026-12-01)
# 그림 = 02.Content/00.Blender 변환 모델 렌더 (블렌더 갤러리 블렌더_갤러리_img/<npc|mob>/<model>_<n>.webp, 갤러리 js 의 thumb 각도 —
#        관리자 몬스터 카드 tools/admin/gen_admin_icons.py 와 같은 그림). 런처(WPF)는 webp 를 못 읽을 수 있어 PNG 128px 로 바꿔
#        docs/showcase/icons/{npc,mob}/<model>.png (요괴병기 도감 아이콘과 같은 배포 — 런처 exe 리소스). 그림이 없으면 icon "" → 화면 「그림 없음」 (몰래 대체 안 함).
# 모델 = npcs.csv · mission_npcs.csv · monsters.csv model 열 (리메이크 ID → 원작 모델 번호 — 생성기가 이미 출처 표를 거친 값).
# 1차만: NPC = npcs.csv origin KR (상점 탭과 같은 기준) · 몬스터 = monsters.csv phase 1 이고 spawns.csv 에 자리가 있는 것 (서버는 spawns.csv 로만 배치).
# 드롭은 원작 드롭표(drops.csv)의 아이템 이름만 (전부, #30) — 확률 · 서버 운영 배율(live_override)은 넣지 않음. BP = monsters.csv bp_min~bp_max (몬스터별 기본값).
GALLERY = os.path.normpath(os.path.join(REPO, '..', '..', '02.Content', '00.Blender'))
RENDER_OUT = 128
RENDER_JOBS = []        # (원본 webp, 출력 png)
NPC_FN_LABEL = {        # npc_dialogs.csv kind → 원작 선택지 머리말 (대사에 [..] 머리말이 없을 때만 씀)
    'petmenu': '요괴병기', 'shop': '상점', 'bpshop': 'BP상점', 'petbank': '요괴병기창고', 'storage': '창고', 'storageexpand': '창고확장',
    'bagexpand': '가방확장', 'heal': '치유', 'enhance': '아이템강화', 'soma': '소마분리', 'jewel': '증폭옥생성', 'enter': '입장',
    'market': '마켓', 'marketreg': '마켓등록', 'title': '명예칭호', 'crewnew': '크루창설', 'crewinfo': '크루정보', 'gift': '선물 패키지'}
DROP_KIND_ORDER = ['weapon', 'seed', 'gear', 'armor', 'accessory', 'costume', 'cube', 'soul', 'material', 'consumable', 'revive', 'etc']


def gallery_thumbs(cat):
    """블렌더 갤러리 <cat>.js → {모델: 대표 각도 webp 상대 경로}"""
    path = os.path.join(GALLERY, '블렌더_갤러리_data', f'{cat}.js')
    if not os.path.isfile(path):
        fail(f'블렌더 갤러리 목록이 없음: {path} (02.Content/00.Blender 변환 모델 렌더)')
    js = open(path, encoding='utf-8').read()
    gal = json.loads(js[js.index('{'):js.rindex('}') + 1])
    return {g['k']: g['img'][g.get('thumb', 0)] for g in gal['items'] if g.get('img')}


def model_render(cat, thumbs, model):
    """변환 모델 렌더 → 'icons/<cat>/<model>.png'. 렌더가 없으면 '' (다른 그림으로 대체하지 않음)"""
    rel = thumbs.get((model or '').strip())
    if not rel:
        return ''
    src = os.path.join(GALLERY, rel.replace('/', os.sep))
    if not os.path.isfile(src):
        return ''
    name = f'icons/{cat}/{model.strip()}.png'
    if name not in MADE:
        RENDER_JOBS.append((src, os.path.join(OUT, name.replace('/', os.sep))))
        MADE[name] = True
    return name


def convert_renders():
    """webp → PNG 128px. python -I 에선 Pillow 를 못 불러 따로 띄움(-P = 현재 폴더를 경로에 안 넣음). 실패하면 멈춤."""
    if not RENDER_JOBS:
        return
    import subprocess
    code = ('import json, sys\nfrom PIL import Image\n'
            'n = int(sys.argv[1])\n'
            'for s, d in json.load(sys.stdin):\n'
            '    im = Image.open(s).convert("RGBA")\n'
            '    if im.size != (n, n):\n'
            '        im = im.resize((n, n), Image.LANCZOS)\n'
            '    im.save(d, optimize=True)\n')
    for cat in ('npc', 'mob'):
        os.makedirs(os.path.join(ICONS, cat), exist_ok=True)
    r = subprocess.run([sys.executable, '-P', '-X', 'utf8', '-c', code, str(RENDER_OUT)], input=json.dumps(RENDER_JOBS),
                       text=True, encoding='utf-8', capture_output=True, cwd=ICONS)
    if r.returncode != 0:
        fail('변환 모델 렌더(webp) → PNG 변환 실패 — Pillow 가 필요합니다 (python -m pip install --user pillow):\n' + r.stderr)
    for _, d in RENDER_JOBS:
        if not os.path.isfile(d):
            fail(f'렌더 PNG 가 안 만들어짐: {d}')


def _clean_dlg(text, name):
    """원작 대사 → 화면 글: [name] = 내 캐릭터 이름 자리, 색 표기 지움, 첫 줄이 NPC 이름이면 뺌.
    원작 [nl] 은 대화창 폭에 맞춘 줄바꿈이라 한 문단으로 이어 붙임 (런처가 폭에 맞춰 다시 줄바꿈)"""
    t = text.replace('[nl]', '\n').replace('[name]', '○○')
    t = re.sub(r'\[/?[a-zA-Z_]+\]', '', t)
    lines = [ln.strip() for ln in t.split('\n')]
    if lines and lines[0] == name:
        lines = lines[1:]
    return ' '.join(ln for ln in lines if ln)


def _map_place(mid, maps, missions):
    """맵 번호 → 보이는 이름. 미션 안 맵(번호 ≥ 10000, 번호 // 10000 = 미션)은 미션 제목을 붙임"""
    name = maps[mid]
    i = int(mid)
    m = missions.get(str(i // 10000)) if i >= 10000 else None
    return f'미션 {m["id"]} 「{m["title"]}」 · {name}' if m else name


def npc_dogam_block(ctx, shops):
    npcs = rd('npcs.csv')
    maps = {r['id']: r['name'] for r in rd('maps.csv')}
    missions = {r['id']: r for r in rd('missions.csv') if r['phase'] == '1'}
    quests = [r for r in rd('quests.csv') if r['phase'] == '1']
    thumbs = gallery_thumbs('npc')
    shop_npcs = {str(s['npc']) for s in shops}
    fns = {}
    greet = {}
    for r in rd('npc_dialogs.csv'):
        if r['code'] == '0' and r['seq'] == '0' and r['kind'] == 'say':
            if r['npc'] not in greet or int(r['reqlv'] or 0) < int(greet[r['npc']]['reqlv'] or 0):
                greet[r['npc']] = r
        elif r['seq'] == '0' and r['kind'] not in ('talk', 'say'):
            m = re.match(r'\s*\[([^\]]+)\]', r['text'])
            label = m.group(1).strip() if m else NPC_FN_LABEL.get(r['kind'], r['kind'])
            lst = fns.setdefault(r['npc'], [])
            if label not in lst:
                lst.append(label)
    items = ctx['items']
    for r in rd('npc_exchanges.csv'):
        it = items.get(r['reward'])
        if it is None or it.get('phase', '1') != '1':     # 중국판 전용 교환 보상(2차) · 아직 없는 아이템
            continue
        lst = fns.setdefault(r['npc'], [])
        if '아이템교환' not in lst:
            lst.append('아이템교환')
    mnpc_model, mnpc_missions, mnpc_maps = {}, {}, {}
    for r in rd('mission_npcs.csv'):
        if r['mission'] not in missions:
            continue
        base = str(int(r['id']) % 1000)
        if r['model']:
            mnpc_model.setdefault(base, r['model'])
        mnpc_missions.setdefault(base, set()).add(r['mission'])
        if r['map'] in maps:              # 미션 안에서 서 있는 맵 (#30 — NPC 가 어디 있는지)
            lst = mnpc_maps.setdefault((base, r['mission']), [])
            if maps[r['map']] not in lst:
                lst.append(maps[r['map']])

    groups, order = {}, []
    for n in npcs:
        if n['origin'] != 'KR':           # 1차 = 한국판 NPC (중국판 NPC 는 2차)
            continue
        if n['name'] not in groups:
            groups[n['name']] = []
            order.append(n['name'])
        groups[n['name']].append(n)
    out, skipped, no_pic, hidden_maps = [], [], [], []
    for name in order:
        g = groups[name]
        ids = {n['id'] for n in g}
        places = []
        for n in g:
            if n['map'] == '0':
                continue
            if n['map'] not in maps:          # 아직 조립 안 된 맵 (maps.csv 에 없음) → 게임에서 못 만남
                hidden_maps.append(f'{name}(맵 {n["map"]})')
                continue
            fl = list(fns.get(n['id'], []))
            places.append({'map': maps[n['map']], 'fn': fl, 'shop': int(n['id']) if n['id'] in shop_npcs else 0})
        mis = sorted({m for i in ids for m in mnpc_missions.get(i, ())}, key=int)
        qs = [q for q in quests if q['accept_npc'] not in ('', '0') and str(int(q['accept_npc']) % 1000) in ids]
        if not places and not mis and not qs:
            skipped.append(name)
            continue
        fn_all = []
        for p in places:
            for f in p['fn']:
                if f not in fn_all:
                    fn_all.append(f)
        if qs:
            fn_all.insert(0, '퀘스트')
        model = next((n['model'] for n in g if n['model']), '') or next((mnpc_model[i] for i in sorted(ids, key=int) if i in mnpc_model), '')
        icon = model_render('npc', thumbs, model)
        if not icon:
            no_pic.append(f'{name}(모델 {model or "없음"})')
        gr = next((greet[n['id']] for n in g if n['id'] in greet), None)
        qt = list(dict.fromkeys(f'「{q["title"]}」' for q in qs))
        out.append({
            'id': int(g[0]['id']), 'name': name, 'icon': icon, 'desc': _clean_dlg(gr['text'], name) if gr else '',
            'places': places, 'fn': fn_all,
            'missions': [f'미션 {m} 「{missions[m]["title"]}」' + (' · ' + ' · '.join(ml) if (ml := sorted({x for i in ids for x in mnpc_maps.get((i, m), [])})) else '')
                         for m in mis],
            'quests': qt[:6], 'quest_count': len(qt),
        })
    left = [o['name'] for o in out if '[' in o['desc']]
    if left:
        print(f'  [알림] NPC 인사말에 지우지 못한 [..] 표기: {", ".join(left)}')
    print(f'  NPC 도감 {len(out)}명 · 그림 없음 {len(no_pic)}' + (f' ({", ".join(no_pic)})' if no_pic else '')
          + (f' · 만날 곳 없어 뺌 {len(skipped)} ({", ".join(skipped)})' if skipped else '')
          + (f' · 조립 안 된 맵이라 숨긴 자리 {", ".join(hidden_maps)}' if hidden_maps else ''))
    return out, no_pic


def mob_dogam_block(ctx):
    items, arm_items = ctx['items'], ctx['arm_items']
    maps = {r['id']: r['name'] for r in rd('maps.csv')}
    missions = {r['id']: r for r in rd('missions.csv') if r['phase'] == '1'}
    seed_weapon = {r['seed']: r['weapon_id'] for r in ctx['create']}
    thumbs = gallery_thumbs('mob')
    mons = [m for m in rd('monsters.csv') if m['phase'] == '1']
    where = {}
    for s in rd('spawns.csv'):
        if s['map_id'] in maps:
            where.setdefault(s['monster_id'], set()).add(s['map_id'])
    drops = {}
    no_item = 0
    for r in rd('drops.csv'):
        drops.setdefault(r['monster_id'], []).append(r['item_id'])

    def item_phase1(iid):
        it = items.get(iid) or arm_items.get(iid)
        if not it:
            return None
        ph = it.get('phase') or (items.get(seed_weapon.get(iid, ''), {}).get('phase') if it['type'] == 'seed' else '1')
        return it if ph == '1' else None

    def place_key(mid):
        i = int(mid)
        return (i // 10000 if i >= 10000 else 0, i)

    groups, order = {}, []
    unplaced = 0
    for m in sorted(mons, key=lambda m: (int(m['level']), int(m['id']))):
        if m['id'] not in where:
            unplaced += 1
            continue
        if m['name'] not in groups:
            groups[m['name']] = []
            order.append(m['name'])
        groups[m['name']].append(m)
    def kind_rank(it):
        return DROP_KIND_ORDER.index(it['type']) if it['type'] in DROP_KIND_ORDER else len(DROP_KIND_ORDER)

    def drop_names(mid):
        """이 몬스터(번호 하나)의 1차 드롭 아이템 이름 — 종류 순(요괴병기 · 시드 · 장비 … 재료 · 소비), 같은 종류는 드롭표 순"""
        nonlocal no_item
        dl = []
        for iid in drops.get(mid, []):
            it = item_phase1(iid)
            if it is None:
                if not (items.get(iid) or arm_items.get(iid)):
                    no_item += 1
                continue
            dl.append((kind_rank(it), it['name']))
        return list(dict.fromkeys(n for _, n in sorted(dl, key=lambda t: t[0])))

    # 아이템 → 떨어뜨리는 몬스터 역조회 (#30). 같은 이름 · 종류 아이템(남녀 · 등급 번호만 다른 것)은 한 줄로 묶음.
    # 몬스터는 이름 + 레벨 + 나오는 곳으로 구분 (앨리오 Lv 12 · 징벌의 앨리오 Lv 13 · 미궁의 앨리오 Lv 11 …)
    rev, rev_order = {}, []
    out, no_pic = [], []
    for name in order:
        g = groups[name]
        mids = sorted({mid for m in g for mid in where[m['id']]}, key=place_key)
        names = list(dict.fromkeys(n for m in g for n in drop_names(m['id'])))
        if len(g) > 1:     # 묶음 전체 순서도 종류 순으로 (번호별 목록을 이어 붙이면 섞임)
            rank = {}
            for m in g:
                for iid in drops.get(m['id'], []):
                    it = item_phase1(iid)
                    if it is not None:
                        rank.setdefault(it['name'], kind_rank(it))
            names.sort(key=lambda n: rank.get(n, len(DROP_KIND_ORDER)))
        for m in g:
            for iid in drops.get(m['id'], []):
                it = item_phase1(iid)
                if it is None:
                    continue
                key = (it['name'], KIND_NAMES.get(it['type'], it['type']))
                if key not in rev:
                    rev[key] = {'id': int(iid), 'name': key[0], 'kind': key[1], 'rank': kind_rank(it), 'from': []}
                    rev_order.append(key)
                if not any(f['mid'] == m['id'] for f in rev[key]['from']):
                    rev[key]['from'].append({'mid': m['id'], 'mob': int(g[0]['id']), 'name': name, 'level': int(m['level']), 'boss': m['boss'] == '1',
                                             'places': [_map_place(mid, maps, missions) for mid in sorted(where[m['id']], key=place_key)]})
        models = {}
        for m in g:
            if m['model'].strip():
                models[m['model'].strip()] = models.get(m['model'].strip(), 0) + 1
        model = max(models, key=lambda k: models[k]) if models else ''
        icon = model_render('mob', thumbs, model)
        if not icon:
            no_pic.append(f'{name}(모델 {model or "없음"})')
        e = {
            'id': int(g[0]['id']), 'name': name, 'icon': icon, 'boss': any(m['boss'] == '1' for m in g),
            'lv_min': min(int(m['level']) for m in g), 'lv_max': max(int(m['level']) for m in g),
            'bp_min': min(int(m['bp_min']) for m in g), 'bp_max': max(int(m['bp_max']) for m in g),
            'places': [_map_place(mid, maps, missions) for mid in mids],
            'drops': names, 'drop_more': 0, 'variants': [],     # 드롭 전부 (#30 — 예전 12개 자르기는 재료가 뒤로 밀려 안 보였음)
        }
        if len(g) > 1:     # 같은 이름 여러 번호 = 번호마다 레벨 · 나오는 곳 · 드롭이 다를 수 있음 → 번호별 드롭도 실음
            e['variants'] = [{'id': int(m['id']), 'level': int(m['level']), 'boss': m['boss'] == '1', 'bp_min': int(m['bp_min']), 'bp_max': int(m['bp_max']),
                              'places': [_map_place(mid, maps, missions) for mid in sorted(where[m['id']], key=place_key)],
                              'drops': drop_names(m['id'])} for m in g]
        out.append(e)
    drop_items = []
    for key in sorted(rev_order, key=lambda k: (rev[k]['rank'], k[0])):
        r = rev[key]
        r['from'].sort(key=lambda f: (f['level'], f['name'], int(f['mid'])))
        drop_items.append({'id': r['id'], 'name': r['name'], 'kind': r['kind'],
                           'from': [{k: v for k, v in f.items() if k != 'mid'} for f in r['from']]})
    print(f'  몬스터 도감 {len(out)}종(1차 몬스터 {len(mons) - unplaced}마리 종류를 이름으로 묶음) · 그림 없음 {len(no_pic)}'
          + (f' ({", ".join(no_pic)})' if no_pic else '') + f' · 배치(spawns.csv) 없는 1차 몬스터 {unplaced}마리 뺌'
          + (f' · 드롭표에 있으나 아이템 표에 없는 줄 {no_item}' if no_item else ''))
    print(f'  아이템 드롭 찾기 {len(drop_items)}가지 (나오는 1차 몬스터가 떨어뜨리는 1차 아이템, 같은 이름 · 종류는 한 줄)')
    return out, no_pic, drop_items
# ---------------------------------------------------------------- 손으로 쓴 문구 (근거: 메모리 · 08 · 09 결정 문서 · 15-요기석 문서 · feedback_checklist)
# 화면 표기: 돈 = 원, 기력 = GP, 요괴병기 ("펫" 금지). 사실만.
COPYRIGHT = '우주최강개발자 밤새서배포함 김재윤 만듬.'          # 사용자 문구 그대로 (전시 피드백 W4) — README 맨 아래와 같음
COPYRIGHT_NOTE = ''   # 원작 권리 표기 빼기 (사용자 2026-11-29: 원작 서비스 종료 · 권리 포기 — 문구 필요 없음). 비우면 런처 · 미리보기가 줄을 안 그림
HERO = {
    'image': 'img/launcher_hero.png',        # 런처 왼쪽 대문용 키 아트 (글자 없음 — 원작 로고 + 미션 연출 그림), 860×480 의 2배
    'image_wide': 'img/hero.png',            # 글자 들어간 넓은 배너 (README 와 같음)
    'tiles': {'combine': 'img/guide_combine.png', 'story': 'img/guide_story.png'},          # 합성표 · 스토리로 가는 타일 (430×210 의 2배)
    'headers': {'combine': 'img/head_combine.png', 'story': 'img/head_story.png'},          # 합성표 · 스토리 화면 머리 그림 (880×220 의 2배)
    'tag': 'REMAKE · PRIVATE SERVER',
    'title': '요괴병기와 합체하라',
    # 대문 소개 줄(lead) · ABOUT 본문(about) 은 사용자 QA 3-1 #5 로 지움 — 런처는 빈 칸이면 그 자리를 그리지 않음
    # 전시 피드백 W4(2026-11-29): 대문 지표 줄(PLATFORM · LEVEL · MISSION · 요괴병기) 삭제 → 그 자리에 카피라이트 한 줄.
    # copyright = 제작자 표기(사용자 문구 그대로), copyright_note = 원작 권리 표기(README 와 같은 사실)
    'copyright': COPYRIGHT,
    'copyright_note': COPYRIGHT_NOTE,
    # 전시 피드백 W1(2026-11-29): FEATURES 「이런 게임입니다」 카드 3장 삭제
    'keys': [{'key': '방향키', 'action': '이동 (8방향)'}, {'key': 'S', 'action': '점프 · 한 번 더 누르면 2단 점프'}, {'key': 'A', 'action': '공격'},
             {'key': 'Tab', 'action': '요괴병기 합체'}, {'key': 'D', 'action': '대화 · 출구 · 조사'}, {'key': 'M', 'action': '미니맵'},
             {'key': 'Esc', 'action': '이벤트 장면 건너뛰기'}],
}
PHASES = [
    {'name': '1차 · 지금', 'content': '원작 한국판 콘텐츠 전부', 'scale': '미션 45 · 퀘스트 1,000여 개 · 요괴병기 101 · 맵 244 (섬 · 요괴왕의 탑 포함)', 'level': 'Lv 1 ~ 49'},
    {'name': '2차 · 업데이트 예정', 'content': '중국판 「고스트X 얼티밋」 에만 나온 콘텐츠를 한국어로', 'scale': '사막도시 권역 2부 이야기 · 새 요괴병기 · 미궁', 'level': '레벨 상한 60',
     'note': '겹치는 내용은 한국판 값을 씁니다. 중국판 전용 칭호는 넣지 않습니다.'},
]
# ---- 실행 사양 탭 (QA 3-1 #2, QA-L 2026-11-29). est = 실측 · 공식 근거 없는 값 → 런처가 「추정」 표시. basis = 근거 한 줄.
SPECS_NOTE = ('리메이크는 Unity 6.3 · URP · DirectX 12 · Windows 64bit 빌드 기준입니다. 「추정」 표시는 아직 실측하지 않은 값이라 '
              '친구들 PC 에서 돌려 보며 고칩니다. 원작 사양은 원작 클라이언트 파일로 확인되는 것만 적었습니다.')
SPECS_REMAKE_ROWS = [    # 저장 공간 · 인터넷 줄은 specs_block() 이 빌드 실측값으로 채움
    {'label': '운영체제', 'min': 'Windows 10 64bit (21H1 · 빌드 19043 이상)', 'rec': 'Windows 10 · 11 64bit 최신 업데이트',
     'basis': 'Unity 6.3 Windows 플레이어 요구 사항 · 게임 빌드 = Windows 64bit 전용 (GhostX/Build/Windows 배포 빌드)'},
    {'label': 'CPU', 'min': '64bit · SSE2 지원 4코어 (인텔 Core i3 6세대 · AMD Ryzen 3 1200 급)', 'min_est': True,
     'rec': '인텔 Core i5 8세대 · AMD Ryzen 5 2600 이상', 'rec_est': True,
     'basis': 'Unity 요구 = x64 · SSE2. 코어 수 · 모델은 실측 전 추정'},
    {'label': '메모리', 'min': '8GB', 'min_est': True, 'rec': '16GB', 'rec_est': True,
     'basis': '실측 전 추정 (게임 데이터 약 3.2GB · 맵 장면 447개)'},
    {'label': '그래픽 카드', 'min': 'DirectX 12 지원 · VRAM 2GB (GeForce GTX 750 Ti · Radeon R7 260X · Intel UHD 620 급)', 'min_est': True,
     'rec': 'VRAM 4GB 이상 (GeForce GTX 1060 · Radeon RX 580 이상)', 'rec_est': True,
     'basis': 'DirectX 12 는 빌드 기준(빌드에 D3D12 포함). 모델 · VRAM 은 업스케일 텍스처 · 외곽선 렌더 기준 추정'},
    {'label': 'DirectX', 'min': 'DirectX 12', 'rec': 'DirectX 12',
     'basis': 'Unity 6.3 URP Windows 빌드 — 빌드 폴더에 D3D12(Agility SDK) 포함'},
    {'label': '해상도', 'min': '1024×768 (창 모드 기본 크기)', 'rec': '1920×1080 ~ 2560×1440 (16:9 · 21:9 와이드 지원)',
     'basis': '프로젝트 설정 기본 창 1024×768 · 게임 옵션 = 모니터 해상도 중 800×600 이상 전부 · 대상 화면 24 ~ 32인치'},
]
SPECS_ORIGINAL = {
    'title': '원작 고스트X',
    'sub': '한국판 클라이언트 (2011년 8월 판 파일 기준)',
    'rows': [
        {'label': '운영체제', 'value': 'Windows 32bit 프로그램 (Windows 2000 · XP 세대 런타임)', 'est': True,
         'basis': 'GhostX.exe = 32bit(PE32 i386) · MFC71 · msvcr71(Visual Studio 2003 런타임) 동봉. 지원 OS 목록 원문은 없음'},
        {'label': 'DirectX', 'value': 'DirectX 9.0c',
         'basis': '클라이언트에 d3dx9_30.dll(DirectX SDK 2006년 10월판) · DSETUP.dll 동봉'},
        {'label': '해상도', 'value': '800×600 · 1024×768 · 1280×1024 · 1680×1050',
         'basis': '원작 옵션 창 option.xml 해상도 목록 (원작 동작 분석 23)'},
        {'label': '설치 크기', 'value': '약 670MB',
         'basis': '원작 한국판 클라이언트 폴더 실측 700,706,989 바이트 (2026-11-29)'},
    ],
    'missing': '원작 공식 최소 · 권장 사양(CPU · 메모리 · 그래픽 카드 숫자)은 찾지 못했습니다 — 원작 클라이언트 자료에 적혀 있지 않고, '
               '공식 홈페이지(gx.joycity.com)는 닫혀 웹 검색으로도 찾지 못했습니다. 근거가 나오면 채웁니다.',
}
DIST = os.path.join(REPO, 'build', 'dist')   # make_release.ps1 출력 (게임 zip 조각 · game_manifest.json · 런처 exe)


def specs_block():
    """실행 사양 탭 데이터. 저장 공간 · 인터넷은 마지막 make_release 결과(build/dist) 실측 — 없으면 경고 + 화면에 「빌드 실측 전」."""
    rows = [dict(r) for r in SPECS_REMAKE_ROWS]
    man_p, exe_p = os.path.join(DIST, 'game_manifest.json'), os.path.join(DIST, 'GhostXLauncher.exe')
    gib = 1024 ** 3
    if os.path.exists(man_p) and os.path.exists(exe_p):
        with open(man_p, encoding='utf-8-sig') as f:
            man = json.load(f)
        unp, zsz, lch = int(man['unpackedSize']), int(man['zipSize']), os.path.getsize(exe_p)
        need = zsz + unp * 1.05 + 200 * 1024 * 1024        # GameUpdater.CheckFreeSpace 와 같은 식
        b = man.get('build', '?')
        storage = {'label': '저장 공간', 'min': f'{(unp + lch) / gib:.1f}GB (게임 {unp / gib:.1f}GB + 런처 {lch / 1024 ** 2:.0f}MB) · 받는 동안 여유 {need / gib:.1f}GB',
                   'rec': '같은 용량 · SSD 권장', 'rec_est': True,
                   'basis': f'게임 빌드 {b} 실측 (build/dist/game_manifest.json · 런처 exe). 받는 동안 = 조각 zip + 푼 크기 × 1.05 + 200MB (런처 공간 검사와 같은 식), 다 받으면 조각은 지움'}
        net = {'label': '인터넷', 'min': f'상시 연결 · 첫 받기 {zsz / gib:.1f}GB', 'rec': '같음 (새 빌드가 나오면 게임 zip 을 다시 받음)',
               'basis': f'게임 빌드 {b} zip 실측 · 서버 접속형 온라인 게임'}
    else:
        print(f'경고: 실행 사양의 저장 공간을 실측하지 못함 — {man_p} 또는 {exe_p} 없음. make_release.ps1 뒤 이 생성기를 다시 돌릴 것', file=sys.stderr)
        storage = {'label': '저장 공간', 'min': '빌드 실측 전', 'min_est': True, 'rec': '빌드 실측 전', 'rec_est': True,
                   'basis': 'tools/dist/make_release.ps1 뒤 gen_showcase.py 를 다시 돌리면 실제 크기로 채워짐'}
        net = {'label': '인터넷', 'min': '상시 연결', 'rec': '같음', 'basis': '서버 접속형 온라인 게임 (받기 크기는 빌드 실측 전)'}
    rows.insert(5, storage)
    rows.append(net)
    return {'note': SPECS_NOTE,
            'remake': {'title': '리메이크', 'sub': 'Unity 6.3 · URP · DirectX 12 · Windows 64bit', 'rows': rows},
            'original': SPECS_ORIGINAL}


STORY_INTRO = [
    'X파크에 놀러 갔다가 폭발 사고에 휘말린 주인공은, 통제구역에서 말하는 요괴병기 셋 가운데 하나를 골라 데리고 나옵니다. '
    '그 요괴병기와 계약해 처음으로 합체하고, 옥상에서 화이트 오로라의 루나 일행을 만나면서 이야기가 시작됩니다.',
]
STORY_TERMS = [
    {'term': '화이트 오로라', 'text': '요괴들과 싸우는 단체. 상가 아래에 기지가 있고, 주인공은 이곳과 뜻을 같이하게 됩니다.'},
    {'term': '요괴병기', 'text': '요혼을 큐브에 담아 연성 · 생성 · 합성으로 만드는 병기. 세검 · 이도 · 대검 · 탑승 · 너클 다섯 계열. 평소엔 옆에 떠 있다가 합체하면 무기가 됩니다.'},
    {'term': '무대', 'text': '서울(쇼핑타운 · 지하수로 · 공원 · 지하철 · 고스트코퍼레이션 · 유람선 · 시네마 타워 · 마천루 거리), 히말라야 기슭의 빼마 사원, 히말라야.'},
]


# 장 묶음: 원작 미션 번호 순서 (01.Rebuild/00.설계/10-메인스토리_미션_구분.md 의 1차 줄기 순서). 묶음 이름은 무대 · 레벨만 적음
# 넷째 값 = 그 장의 대표 그림으로 쓸 미션 (원작 미션 그림 m_missionpic1, missions.csv png)
STORY_GROUPS = [
    ('서울 — 화이트오로라의 새 요원', 'Lv 1 ~ 19', [1, 1003, 2, 3, 1001, 4, 5, 1002, 6, 7, 8], 5),
    ('서울 — 요마의 날 이후', 'Lv 20 ~ 29', [9, 10, 1004, 11, 12, 1005, 13, 14, 15, 1006, 1009, 1010], 9),
    ('빼마 — 혜안의 언', 'Lv 30 ~ 38', [1007, 1008, 16, 17, 1011, 18, 1012, 1013, 19, 20], 18),
    ('다시 서울', 'Lv 39 ~ 43', [21, 22, 1014, 23, 1015], 21),
    ('빼마 · 히말라야', 'Lv 44 ~ 49', [24, 25, 26, 27, 1016, 28, 29], 29),
]


def write_story():
    ms = {int(r['id']): r for r in rd('missions.csv')}
    used = {m for _, _, ids, _ in STORY_GROUPS for m in ids}
    p1 = {i for i, r in ms.items() if r['phase'] == '1'}
    if used != p1:
        fail(f'스토리 묶음과 1차 미션이 다름: 빠짐 {sorted(p1 - used)} · 남음 {sorted(used - p1)}')

    def dlg(r):
        t = r['dlg'].replace('[nl]', ' ').replace('|', '／').strip()
        return ' '.join(t.split())

    L = ['<!-- tools/site/gen_showcase.py 생성물 (data/missions.csv 원작 미션 소개 글) — 손으로 고치지 말 것 -->', '',
         '<p align="center"><img src="img/head_story.png" width="880" alt="대략적인 스토리 — 서울에서 빼마, 히말라야까지"></p>', '',
         '<p align="center"><sub><a href="../../README.md">← 처음으로</a> · 이야기는 원작 그대로 — 아래 인용은 원작 미션 정보 창의 소개 글입니다 · 미션 목록은 접어 두었습니다</sub></p>', '',
         '## 시작', ''] + STORY_INTRO + [''] + [f'- **{t["term"]}** — {t["text"]}' for t in STORY_TERMS] + ['',
         '## 1부 (1차 · 한국판)', '',
         '본편 미션 1 ~ 29 와 미궁 미션 1001 ~ 1016. 게임 안에서는 이 줄기에 해당하는 퀘스트 · 미션 제목 앞에 **[메인스토리]** 가 붙습니다.', '']
    chapters = []
    for title, lv, ids, lead in STORY_GROUPS:
        main = [i for i in ids if i < 1000]
        maze = [i for i in ids if i >= 1000]
        first, pic = ms[main[0]], ms[lead]
        chapters.append({
            'title': title, 'level': lv, 'range': f'미션 {main[0]} ~ {main[-1]}',
            'image': mission_pic(pic['png']), 'image_mission': lead,
            'lead': {'id': main[0], 'title': first['title'], 'text': dlg(first)},
            'missions': [{'id': i, 'title': ms[i]['title'], 'level': int(ms[i]['level']), 'maze': i >= 1000, 'text': dlg(ms[i])}
                         for i in main + maze]})
        L += [f'### {title}', '',
              '<table><tr>',
              f'<td width="250"><img src="{mission_pic(pic["png"])}" width="240" alt="원작 미션 {lead} 「{pic["title"]}」 그림"></td>',
              f'<td><sub>{lv} · 미션 {main[0]} ~ {main[-1]}</sub><br><b>미션 {main[0]} 「{first["title"]}」</b><br><br>{dlg(first)}</td>',
              '</tr></table>', '',
              '<details><summary>이 장의 미션 펼쳐 보기</summary>', '',
              '| 미션 | 권장 | 원작 소개 글 |', '|:---|:---:|:---|']
        for i in main:
            r = ms[i]
            L.append(f'| {i}. **{r["title"]}** | Lv {r["level"]} | {dlg(r)} |')
        if maze:
            L.append('| | | |')
            for i in maze:
                r = ms[i]
                L.append(f'| 미궁 {i}. **{r["title"]}** | Lv {r["level"]} | {dlg(r)} |')
        L += ['', '</details>', '']
    m30 = ms.get(30)
    L += ['## 2부 (2차 업데이트 예정 · 중국판 「고스트X 얼티밋」 콘텐츠)', '',
          '원작 한국판 서비스가 멈춘 뒤 중국판에만 추가된 이야기입니다. 2차 업데이트 때 한국어로 들어옵니다 (Lv 50 ~ 59, 사막도시 권역).', '']
    if m30:
        L += [f'> {dlg(m30)}', '', f'— 미션 30 「{m30["title"]}」 소개 글', '']
    with open(os.path.join(OUT, '스토리.md'), 'w', encoding='utf-8', newline='\n') as f:
        f.write('\n'.join(L))
    return {
        'source': '원작 미션 정보 창 소개 글 (data/missions.csv dlg = 원작 list_mission) — 이야기는 원작 그대로',
        'intro': STORY_INTRO, 'terms': STORY_TERMS,
        'part1': {'title': '1부 (1차 · 한국판)', 'text': '본편 미션 1 ~ 29 와 미궁 미션 1001 ~ 1016. 게임 안에서는 이 줄기의 퀘스트 · 미션 제목 앞에 [메인스토리] 가 붙습니다.',
                  'chapters': chapters},
        'part2': {'title': '2부 (2차 업데이트 예정 · 중국판 「고스트X 얼티밋」 콘텐츠)',
                  'text': '원작 한국판 서비스가 멈춘 뒤 중국판에만 추가된 이야기입니다. 2차 업데이트 때 한국어로 들어옵니다 (Lv 50 ~ 59, 사막도시 권역).',
                  'quote': dlg(m30) if m30 else '', 'quote_from': f'미션 30 「{m30["title"]}」 소개 글' if m30 else ''},
    }


if __name__ == '__main__':
    main()
