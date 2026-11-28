"""원작 NPC 기능 표 → data/npc_exchanges.csv · somas.csv · jewels.csv.

사용 (리포 루트에서): python -I tools/data/gen_npc_functions.py
입력 (원작은 읽기만):
  - 한국판 raw/interface/list_exchange.xml (euc-kr) — 교환. master/exchange.csv 의 한국판 행은 11줄이 중국판 값과 섞여 틀려 있어(25 문서 §교환) 원본을 직접 읽음
      · 한국판 rewitem = "아이템 개수", level = "최소 최대"(양쪽 포함). 미션 안 NPC(번호 ≥ 10000) 줄은 미션 작업 몫이라 뺌
      · 중국판 전용 교환(교환원 미오 34 · 금여우 41)은 제목·설명 한국어와 보상 옵션 표현이 없어 아직 안 넣음(2차)
  - 한국판 raw/interface/list_item.gml (0xE2 XOR, cp949) — 소마 진(분류 19)·인(분류 20) attr "레벨 0 물리방어 요력방어", price
  - 한국판 raw/interface/list_jewel.xml — 증폭옥 생성 재료 (master/jewel.csv 와 같음 — 확인)
출력:
  - data/npc_exchanges.csv  key,npc,lv_min,lv_max,title,dlg,req,reward,reward_count   (req = "아이템:개수;…")
  - data/somas.csv          item_id,kind,level,pdef,mdef,price,name
  - data/jewels.csv         id,title,req   (id = 만들어지는 증폭옥 하급 번호, req = "아이템:개수;…")
근거: 01.Rebuild/03.원작_동작_분석/25-NPC_기능.md
"""
import csv, io, os, re
import xml.etree.ElementTree as ET

HERE = os.path.dirname(os.path.abspath(__file__))
DEV = os.path.normpath(os.path.join(HERE, '..', '..'))
WS = os.path.normpath(os.path.join(DEV, '..', '..'))
KR_UI = os.path.join(WS, '02.Content', '00.Blender', '00.원본모델', 'raw', 'interface')
DATA = os.path.join(DEV, 'data')


def fail(msg):
    raise SystemExit('오류: ' + msg)


def kr_xml(name):
    t = open(os.path.join(KR_UI, name), 'rb').read().decode('cp949', 'strict')
    return ET.fromstring(re.sub(r'<\?xml[^>]*\?>', '', t, count=1))


def nl(s):
    s = (s or '').replace('\r\n', '\n').replace('\r', '\n').strip('\n')
    return '[nl]'.join(line.strip() for line in s.split('\n')).strip()


def write(name, header_lines, cols, rows):
    out = io.StringIO(newline='')
    for h in header_lines:
        out.write('# ' + h + '\n')
    w = csv.writer(out, lineterminator='\n')
    w.writerow(cols)
    for r in rows:
        w.writerow(r)
    with open(os.path.join(DATA, name), 'w', encoding='utf-8', newline='') as f:
        f.write(out.getvalue())
    print(f'{name} {len(rows)}줄')


def exchanges():
    rows = []
    keys = set()
    for e in kr_xml('list_exchange.xml'):
        key, npc = int(e.findtext('key')), int(e.findtext('npc'))
        if npc >= 10000:
            continue
        if key in keys:
            fail(f'교환 key {key} 중복')
        keys.add(key)
        lv = e.findtext('level').split()
        req = []
        for i in range(1, 5):
            v = e.findtext(f'reqitem_{i}')
            if v and v.strip():
                a, b = v.split()
                req.append(f'{int(a)}:{int(b)}')
        ra, rb = e.findtext('rewitem').split()[:2]
        rows.append([key, npc, int(lv[0]), int(lv[1]), nl(e.findtext('title')), nl(e.findtext('dlg')), ';'.join(req), int(ra), int(rb)])
    write('npc_exchanges.csv', [
        'NPC 아이템 교환 (원작 한국판 list_exchange.xml). tools/data/gen_npc_functions.py 로 만듦 — 손으로 고치지 말 것. 근거 01.Rebuild/03.원작_동작_분석/25-NPC_기능.md §교환',
        'key = 원작 교환 번호(요청 패킷 값) · npc = npcs.csv id · lv_min~lv_max = 교환 가능 레벨(양쪽 포함, 원작 level) · req = 재료 "아이템:개수;…"(원작 reqitem_1~4)',
        'reward·reward_count = 원작 rewitem "아이템 개수" · title = 대화창 선택지 "[아이템교환] <title>"(원작 s_00171) · dlg = 고른 뒤 대화창 본문 ([nl] = 줄바꿈)',
        '재료·보상 아이템이 items.csv 에 아직 없으면(아이템 변환기 대기) 서버가 그 교환을 거절하고 대화창은 흐리게 그림. 중국판 전용 교환(34·41)은 2차',
    ], ['key', 'npc', 'lv_min', 'lv_max', 'title', 'dlg', 'req', 'reward', 'reward_count'], rows)


def somas():
    raw = open(os.path.join(KR_UI, 'list_item.gml'), 'rb').read()
    t = bytes(b ^ 0xE2 for b in raw).decode('cp949', 'replace')
    rows = []
    for m in re.finditer(r'<item\s([^>]*)/?>', t):
        a = dict(re.findall(r'(\w+)="([^"]*)"', m.group(1)))
        iid = int(a.get('id', '0') or 0)
        kind = iid // 10000000
        if kind not in (19, 20):
            continue
        attr = a.get('attr', '').split()
        if len(attr) < 4:
            fail(f'소마 {iid} attr "{a.get("attr")}" 는 "레벨 0 물리방어 요력방어" 여야 함')
        rows.append([iid, kind, int(attr[0]), int(attr[2]), int(attr[3]), int(a.get('price', '0') or 0), a.get('name', '')])
    if not rows:
        fail('list_item.gml 에서 소마를 못 찾음')
    write('somas.csv', [
        '소마 (원작 한국판 list_item.gml 분류 19 소마의 진 · 20 소마의 인). tools/data/gen_npc_functions.py 로 만듦 — 손으로 고치지 말 것. 근거 25-NPC_기능.md §소마',
        'level = 결합 가능 캐릭터 레벨(원작 attr 첫 값 — 소마 레벨 > 캐릭터 레벨이면 s_01486) · pdef·mdef = 물리·요력 방어(원작 attr 셋째·넷째, 도감 eq.base 11·12 와 같은 해석)',
        'price = 원작 값(원). 결합: 진(19) → 상의(2)·하의(3), 인(20) → 모자·헤어(1)·장갑(4)·신발(5) (분류 = 아이템 번호 ÷ 10,000,000)',
    ], ['item_id', 'kind', 'level', 'pdef', 'mdef', 'price', 'name'], rows)


def jewels():
    rows = []
    for e in kr_xml('list_jewel.xml'):
        mats, cnts = e.get('material').split(), e.get('matcount').split()
        if len(mats) != len(cnts):
            fail(f'증폭옥 {e.get("id")} 재료·개수 수가 다름')
        rows.append([int(e.get('id')), e.get('title'), ';'.join(f'{int(a)}:{int(b)}' for a, b in zip(mats, cnts))])
    write('jewels.csv', [
        '증폭옥 생성 (원작 한국판 list_jewel.xml = master/jewel.csv). tools/data/gen_npc_functions.py 로 만듦 — 손으로 고치지 말 것. 근거 25-NPC_기능.md §증폭옥',
        'id = 만들어지는 증폭옥(하급, 끝자리 1) · title = 생성 창 목록 글 · req = 재료 "아이템:개수;…"(원작 material·matcount, 부품·조각 2종 + 요혼)',
        '결과 등급·성공률·비용 = 원작 숫자 없음 → 촉매 없음 = 하급, 촉매 250000101~104 = 그 촉매 설명의 바닥 등급(중급·중상급·상급·최상급), 실패 없음, 비용 0 (결정 필요)',
    ], ['id', 'title', 'req'], rows)


if __name__ == '__main__':
    exchanges()
    somas()
    jewels()
