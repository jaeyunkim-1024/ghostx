# -*- coding: utf-8 -*-
"""UIBIG 팝업 창 글자 넘침 · 겹침 검사 (Play 없이) — 2026-11-29 UIBIG.

원작 interface xml 의 글자 요소(textout)마다 새 글자 크기(원작 size + FontDelta) × 도현체 글꼴 폭으로 잰 길이와
칸(target rect) 폭을 비교한다. 게임과 같은 규칙(OriginalPanel.Uibig.cs)으로 넘치면 그 칸만 줄이고(하한 MinFontPx · 원작 크기 비율),
줄인 뒤에도 남는 넘침 · 글자끼리 새로 생긴 겹침 · 단추 침범을 센다. 값은 Unity 설정 에셋에서 읽음:
  client/GhostXClient/Assets/_Project/Data/Resources/GhostXSettings/UibigSettings.asset
견본 글 = 원작 xml content (원작이 자리 확인용으로 넣은 예시 글 — 실제 글은 게임 값이라 실행 중 자동 축소가 한 번 더 지킴).

사용: python tools/ui/check_uibig_text_fit.py [--list]   (Pillow 필요. 03.Dev/ghostx 에서)
"""
import glob, os, re, sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
ASSETS = os.path.join(ROOT, 'client', 'GhostXClient', 'Assets')
XML_DIR = os.path.join(ASSETS, '_Project', 'Art', 'OriginalUI', 'Resources', 'GhostXOriginalUI', 'hud', 'xml')
FONT = os.path.join(ASSETS, '_Project', 'Fonts', 'Resources', 'GhostXFonts', 'DoHyeon-Regular.ttf')
SETTINGS = os.path.join(ASSETS, '_Project', 'Data', 'Resources', 'GhostXSettings', 'UibigSettings.asset')

# OriginalPanel.Uibig.cs UibigHud 와 같은 목록 (HUD · 연출 · 지도 — 이번 개편 대상 아님)
HUD = {'userbar', 'quick', 'chat', 'phone_minimap', 'progressquest', 'phone_menu', 'pet_skill', 'guide', 'quest_time',
       'mission_title', 'missionscene_complete', 'missionscene_fail', 'missionscene_perfect', 'targetmenu',
       'enemybar', 'bossinfo', 'hpwarn', 'sysmsg', 'tooltip', 'worldzone', 'zone_seoul', 'zone_tibet'}


def settings():
    v = {'FontDelta': 2.0, 'MinFontPx': 9.0, 'MinFontRatio': 0.8, 'OutlinePx': 1.0,
         'CaptionHeightRatio': 0.5, 'CaptionMinPx': 10.0, 'CaptionMaxPx': 22.0, 'PlateInset': 0.16,
         'ValueBold': 1.0, 'ValueBoldSpacing': 2.0, 'CaptionPadX': 0.11, 'CaptionPadY': 0.2}
    if os.path.exists(SETTINGS):
        for line in open(SETTINGS, encoding='utf-8'):
            m = re.match(r'\s*(\w+):\s*([-0-9.]+)\s*$', line)
            if m and m.group(1) in v: v[m.group(1)] = float(m.group(2))
    else:
        print('설정 에셋 없음 → 코드 기본값으로 검사:', SETTINGS)
    for a in sys.argv[1:]:                      # 시험: --FontDelta=3 처럼 덮어쓰기
        m = re.match(r'--(\w+)=([-0-9.]+)$', a)
        if m and m.group(1) in v: v[m.group(1)] = float(m.group(2))
    return v


def els_of(text):
    out = []
    for m in re.finditer(r'<(textout|button|sprite|edit)><id>([^<:]*)[^<]*</id>(.*?)</\1>', text, re.S):
        kind, id_, b = m.group(1), m.group(2).strip(), m.group(3)
        def g(k):
            mm = re.search('<' + k + '>([^<]*)</' + k + '>', b)
            return mm.group(1) if mm else None
        tr = re.search(r'<target><rect>([^<]*)', b)
        if not tr: continue
        r = [int(x) for x in tr.group(1).split()]
        out.append(dict(kind=kind, id=id_, r=r, size=float(g('size') or 12), content=g('content') or '', tex=(g('texture') or '').strip(),
                        linegap=float(g('linegap') or 0), align=int(g('align') or 0)))
    return out


def limit(e, els, w0):
    """글자 칸 가로 범위에서 같은 줄에 걸친 단추 자리를 뺌 (OriginalPanel.UibigLimit 와 같은 규칙).
    원작 크기 견본 글(폭 w0)이 이미 그 단추에 닿는 칸은 원작이 겹쳐 쓰는 자리(둘이 같이 안 보임)라 빼지 않음."""
    x1, y1, x2, y2 = e['r']
    a, b = x1, x2
    if e['align'] == 1: o0 = ((x1 + x2 - w0) / 2, (x1 + x2 + w0) / 2)
    elif e['align'] == 2: o0 = (x2 - w0, x2)
    else: o0 = (x1, x1 + w0)
    for o in els:
        if o['kind'] != 'button': continue
        bx1, by1, bx2, by2 = o['r']
        if bx2 - bx1 <= 0 or by1 >= y2 or by2 <= y1 or bx1 >= x2 or bx2 <= x1: continue
        if bx1 <= x1 and bx2 >= x2: continue          # 단추 위에 얹힌 글자 (단추 글) — 그대로
        if o0[0] < bx2 and bx1 < o0[1]: continue      # 원작 글도 닿음 — 원작 배치 그대로
        if e['align'] == 2:
            if bx2 <= x2: a = max(a, bx2 + 2)
        elif e['align'] == 1:
            c = (x1 + x2) / 2
            if bx1 >= c: half = bx1 - 2 - c
            else: half = c - (bx2 + 2)
            a, b = max(a, c - max(0, half)), min(b, c + max(0, half))
        else:
            if bx1 > x1: b = min(b, bx1 - 2)
    return (a, b) if b - a > 4 else (x1, x2)


def sample_w(t, size):
    """원작 견본 글 폭 근사 — 단추 자리 판정용 (OriginalPanel.UibigSampleWidth 와 같은 식이라 판정이 게임과 같음)"""
    w = 0.0
    for ch in t:   # 도현체 평균 글자 폭 (글자 크기 대비): 한글 0.77 · 공백 0.30 · 숫자/영문 0.50 · 기호 0.31
        w += size * (0.77 if ord(ch) >= 0x1100 else 0.30 if ch == ' ' else 0.50 if ch.isalnum() else 0.31)
    return w


def captions():
    """단추 글자 표 (Resources/GhostXSettings/uibig_button_captions.csv) → {id: 글자}"""
    p = os.path.join(os.path.dirname(SETTINGS), 'uibig_button_captions.csv')
    out = {}
    if not os.path.exists(p): return out
    for line in open(p, encoding='utf-8'):
        line = line.strip()
        if not line or line.startswith('#'): continue
        a = line.split(',')
        if len(a) >= 3: out[a[0].strip()] = a[1].strip()
    return out


def clean(s):
    s = re.sub(r'\[/?[a-zA-Z]+\]', '', s)          # [blue] … [/blue]
    return s.replace('&lt;', '<').replace('&gt;', '>').replace('&amp;', '&')


def main():
    from PIL import ImageFont
    st = settings()
    d, mn, ratio, ol = st['FontDelta'], st['MinFontPx'], st['MinFontRatio'], st['OutlinePx']
    fonts = {}
    def width(t, size):
        k = round(size * 4) / 4
        if k not in fonts: fonts[k] = ImageFont.truetype(FONT, size=max(1, int(round(k * 4))))   # 4배로 재고 나눔 (소수 크기)
        w = fonts[k].getlength(t) / 4.0
        if st['ValueBold']: w += len(t) * size * st['ValueBoldSpacing'] / 100.0   # 굵게 글자 사이 추가 간격 (TextCore boldStyleSpacing)
        return w
    def wrapped_h(t, size, avail):
        """글자 단위 줄바꿈(한글)으로 칸 폭에 넣었을 때 높이 = 줄 수 × 줄 높이(도현체 ascent + descent)"""
        lines = 0
        for para in t.split('\n'):
            cur = ''
            lines += 1
            for ch in para:
                if cur and width(cur + ch, size) > avail: lines += 1; cur = ch
                else: cur += ch
        width('가', size)
        asc, desc = fonts[round(size * 4) / 4].getmetrics()
        return lines * (asc + desc) / 4.0
    total = shrunk = raw_over = left_over = multi = multi_shrunk = multi_over = skipped = overlap = intrude = 0
    cap_total = cap_shrunk = cap_over = 0
    caps = captions()
    rows = []
    for f in sorted(glob.glob(os.path.join(XML_DIR, '*.xml'))):
        name = os.path.basename(f)[:-4].lower()
        if name in HUD: continue
        els = els_of(open(f, encoding='utf-8').read())
        texts = []
        for e in els:
            if e['kind'] != 'textout': continue
            total += 1
            x1, y1, x2, y2 = e['r']
            bw, bh = x2 - x1, y2 - y1
            t = clean(e['content']).strip()
            if bw <= 2 or not t:
                skipped += 1; continue
            s0 = e['size']; s1 = s0 + d
            floor = max(mn, s0 * ratio)
            if '\n' in t or (e['linegap'] > 0 and bh >= 2 * e['linegap']):
                # 여러 줄 칸 — 게임은 칸 높이에 맞춰 0.5px 씩 줄임 (OriginalPanel.UibigFitOne 여러 줄)
                multi += 1
                avail = bw - 2 * ol
                s = s1
                if wrapped_h(t, s, avail) > bh + 0.5:
                    multi_shrunk += 1
                    while s > floor and wrapped_h(t, s, avail) > bh + 0.5: s = max(floor, s - 0.5)
                if wrapped_h(t, s, avail) > bh + 0.5:
                    multi_over += 1
                    rows.append(f'  여러 줄 넘침  {name}/{e["id"]}  칸 {bw}×{bh} · 크기 {s:.1f} 에서 높이 {wrapped_h(t, s, avail):.0f}')
                continue
            lx1, lx2 = limit(e, els, sample_w(t, s0))   # 칸 안에 걸친 단추 앞까지만 (단추 침범 방지 — 게임과 같은 규칙)
            avail = (lx2 - lx1) - 2 * ol
            w1 = width(t, s1)
            s = s1
            if w1 > avail + 0.5:
                raw_over += 1
                s = max(floor, int(s1 * avail / w1 * 2) / 2.0)     # 0.5px 단위로 내림 (게임과 같음)
                while s > floor and width(t, s) > avail + 0.5: s = max(floor, s - 0.5)
                shrunk += 1
            ws = width(t, s)
            bad = ws > avail + 0.5
            if bad:
                left_over += 1
                rows.append(f'  넘침  {name}/{e["id"]}  "{t}"  칸 {bw}px · 글자 {ws:.1f}px (크기 {s:.1f}, 하한 {floor:.1f})')
            # 글자가 실제로 차지하는 가로 범위 (정렬 기준)
            def extent(wd, a=lx1, b=lx2):
                if e['align'] == 1: c = (a + b) / 2; return (c - wd / 2, c + wd / 2)
                if e['align'] == 2: return (b - wd, b)
                return (a, a + wd)
            cy = (y1 + y2) / 2
            ink = 0.78                       # 도현체 한글 획 높이 ≈ 글자 크기 × 0.78
            texts.append(dict(id=e['id'], t=t, new=(extent(ws), cy - s * ink / 2 - ol, cy + s * ink / 2 + ol),
                              old=(extent(width(t, s0), x1, x2), cy - s0 * ink / 2, cy + s0 * ink / 2)))
        def hit(a, b):
            (ax0, ax1), ay0, ay1 = a; (bx0, bx1), by0, by1 = b
            return ax0 < bx1 - 0.5 and bx0 < ax1 - 0.5 and ay0 < by1 - 0.5 and by0 < ay1 - 0.5
        for i in range(len(texts)):
            for j in range(i + 1, len(texts)):
                a, b = texts[i], texts[j]
                if hit(a['new'], b['new']) and not hit(a['old'], b['old']):
                    overlap += 1
                    rows.append(f'  겹침  {name}/{a["id"]} "{a["t"]}" ↔ {b["id"]} "{b["t"]}"')
        btns = [e for e in els if e['kind'] == 'button' and e['r'][2] - e['r'][0] > 0]
        for bt in btns:                       # 단추 글자 (다시 쓴 원작 단추 글) — 안쪽 판 안에 들어가는지
            if bt['id'] not in caps: continue
            cap_total += 1
            bx1, by1, bx2, by2 = bt['r']
            bw, bh = bx2 - bx1, by2 - by1
            padx, pady = bw * st['CaptionPadX'], bh * st['CaptionPadY']
            avail = bw - 2 * padx - 2 * ol             # 좌우 여백(단추 폭 × CaptionPadX) 안 − 외곽선
            nominal = min(max(round(bh * st['CaptionHeightRatio'] * 2) / 2, st['CaptionMinPx']), st['CaptionMaxPx'])
            nominal = max(st['CaptionMinPx'], min(nominal, int((bh - 2 * pady) / 0.78 * 2) / 2.0))   # 획 높이가 위아래 여백 안
            floor = min(nominal, st['CaptionMinPx'])
            t = caps[bt['id']]
            s = nominal
            if width(t, s) > avail + 0.5:
                cap_shrunk += 1
                s = max(floor, int(nominal * avail / width(t, nominal) * 2) / 2.0)
                while s > floor and width(t, s) > avail + 0.5: s = max(floor, s - 0.5)
            if width(t, s) > avail + 0.5:
                cap_over += 1
                rows.append(f'  단추 글자 넘침  {name}/{bt["id"]} "{t}"  판 {avail:.0f}px · 글자 {width(t, s):.1f}px (크기 {s:.1f})')
        for tx in texts:
            for bt in btns:
                bx1, by1, bx2, by2 = bt['r']
                box = ((bx1, bx2), by1, by2)
                if hit(tx['new'], box) and not hit(tx['old'], box):
                    intrude += 1
                    rows.append(f'  단추 침범  {name}/{tx["id"]} "{tx["t"]}" → {bt["id"]}')
    print(f'UIBIG 글자 검사 — 글자 크기 +{d:g} · 하한 {mn:g}px/원작×{ratio:g} · 외곽선 {ol:g}px · 도현체')
    print(f'  글자 요소 {total}개 (빈 칸/폭 0 {skipped}개 제외) — 한 줄 {total - skipped - multi} · 여러 줄 {multi}')
    print(f'  한 줄: 키운 크기 그대로면 넘침 {raw_over}개 → 그 칸만 자동 축소 {shrunk}개')
    print(f'  여러 줄: 칸 높이 넘어 자동 축소 {multi_shrunk}개')
    print(f'  단추 글자 {cap_total}개: 자동 축소 {cap_shrunk}개')
    bad = left_over + multi_over + cap_over + overlap + intrude
    print(f'  넘침 {left_over + multi_over + cap_over}개 (한 줄 {left_over} · 여러 줄 {multi_over} · 단추 글자 {cap_over}) · 겹침 {overlap}개 · 단추 침범 {intrude}개')
    if rows and ('--list' in sys.argv or len(rows) <= 40):
        print('\n'.join(rows))
    return 0 if bad == 0 else 1


if __name__ == '__main__':
    sys.exit(main())
