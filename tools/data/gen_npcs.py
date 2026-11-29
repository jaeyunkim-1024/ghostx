"""원작 NPC 49명 → data/npcs.csv + data/npc_shops.csv (NPC 변환기).

사용 (리포 루트에서): python -I tools/data/gen_npcs.py   (이어서 python -I tools/data/gen_npc_dialogs.py)
입력 (원작은 읽기만):
  - 02.Content/02.중국판_컨텐츠/master/npc.csv — 49명 (id = 리메이크 번호, source 둘다·한국판 = 1차(KR) / 중국판 = 2차(CN), orig_cn_id = 바뀐 번호면 원작 번호)
  - 한국판 raw/interface/list_npc.xml (euc-kr) — name·comment(기능). 중국판 전용 NPC 이름·기능 = ko_final/npc.csv (중국판 한국어 확정본)
  - 중국판 raw/interface/list_mapnpclist.xml — map·npcface(모델)·npcposx/y/z(cm). 한국판엔 이 표가 없음(같은 번호, 같은 엔진)
      · 미션 안 NPC(번호 ≥ 10000 = 미션 번호 × 10000 + 원래 번호)는 미션 작업 몫 → 여기선 원래 번호(< 10000)만
  - 도감 02.Content/99.Etc/01.GhostX_Encyclopedia/data.js items[].src {t: shop|bp, npcs, cost, mod} (mod 가 있으면 비원작 → 뺌) — 상점 품목·값
  - data/cubes.csv bp_price — 제노바 BP상점 큐브 값 = 확정 결정(02.중국판_컨텐츠/15-요기석_후속_결정_반영.md · 16-BP_사냥_밸런스.md B안), 0 = 판매 안 함
출력:
  - data/npcs.csv  id,name,map,x,y,z,dir,model,model_origin,talk_range,comment,origin,orig_id
      · map 0 = 원작 배치 자료 없음. maps.csv 에 없는 맵의 NPC 는 데이터만 있고 게임엔 그 맵이 조립되면 나타남
      · 좌표 = (−x/100, y/100, −z/100) (15-NPC_제노바.md §1, 맵 판정 내보내기와 같은 규칙)
      · dir = 원작 그대로 0 (게임 +Z = 평소 카메라 쪽). 원작 마을 NPC 는 방향 값이 없음 — 배치 표·map xml 에 방향 칸 없음, 서버 NPC 패킷(중국판 exe 0x596d60:
        번호 4 · 종류 1 · 모델 4 · 자리 12 바이트)에도 없고 생성 뒤 회전 호출도 없음(미션 NPC 만 0x56fa3f 에서 vtable +0x88 로 돌림).
        대화 카메라 표·말 걸기 상자도 월드 고정(원작 −z 쪽)이고 영상 구도와 맞음 → 32-NPC_대화_카메라.md §5
      · model = npcface → n000XX, model_origin = 그 모델 glb 를 가져올 판(한국판 클라에 있으면 KR — 1차 우선, 없으면 CN). 모델 없음 = 빈 칸
      · talk_range = 서버 거리 검사용 3 m (+ 여유 1.5 = 4.5 ≥ 원작 상자 가장 먼 곳 3.81 m). 클라 말 걸기는 원작 상자(x ±1.5 · 앞 0.2~2.5 m, 32 문서)
  - data/npc_shops.csv  npc,code,currency,item_id,price
      · code = 그 NPC 대사 선택지 중 [상점](shop) / [BP상점](bpshop) 번호 (원작 interface/<번호>.xml)
      · items.csv 에 아직 없는 원작 번호도 넣음 — 아이템 변환기(E)가 원작 번호로 넣으면 바로 팔림. 그 전엔 서버·클라가 그 품목을 빼고 경고 로그
근거: 01.Rebuild/03.원작_동작_분석/25-NPC_기능.md · 15-NPC_제노바.md
"""
import csv, io, json, os, re, sys
import xml.etree.ElementTree as ET

HERE = os.path.dirname(os.path.abspath(__file__))
DEV = os.path.normpath(os.path.join(HERE, '..', '..'))
WS = os.path.normpath(os.path.join(DEV, '..', '..'))
MASTER = os.path.join(WS, '02.Content', '02.중국판_컨텐츠', 'master')
KO_FINAL = os.path.join(WS, '02.Content', '02.중국판_컨텐츠', 'ko_final')
KR_UI = os.path.join(WS, '02.Content', '00.Blender', '00.원본모델', 'raw', 'interface')
CN_UI = os.path.join(WS, '02.Content', '00.Blender', '02.중국판원본모델', 'raw', 'interface')
KR_GLB = os.path.join(WS, '02.Content', '00.Blender', '00.원본모델', 'glb', 'NPC')
CN_GLB = os.path.join(WS, '02.Content', '00.Blender', '02.중국판원본모델', 'glb', 'NPC')
DOGAM = os.path.join(WS, '02.Content', '99.Etc', '01.GhostX_Encyclopedia', 'data.js')
DATA = os.path.join(DEV, 'data')
TALK_RANGE = 3
ORIGINAL_DIR = 0   # 원작 마을 NPC 는 회전하지 않음 (위 dir 설명)
# 원작 배치표(list_mapnpclist)에 없는 NPC 의 추정 자리 (C6 2026-11-29, 메인 지시) — 근거가 맵뿐이고 좌표는 원작 숫자 없음 → **추정**
#   16 비샤포: 한국판 Quest/fieldquest.xml quest 1248 · 1249 <npc>16</npc><map>700</map> = 요계섬입구 700 (확인).
#     좌표 = 입장 출구(세상으로 4000, 게임 x 3.5) 에서 맵 안쪽 13.5m 걷는 칸 가운데 줄 (추정 — 미궁입구 비샤포가 입구 문 근처에 서는 것과 같은 쪽).
#     모델 = 같은 NPC 의 미션 안 배치(mission_npcs 10140016 등) 모델 n00002.
ESTIMATED_PLACE = {16: (700, -10.0, 0.0, -1.5, 'n00002')}


def fail(msg):
    raise SystemExit('오류: ' + msg)


def load_csv(path):
    with open(path, encoding='utf-8-sig', newline='') as f:
        return list(csv.DictReader(f))


def load_data(name):
    with open(os.path.join(DATA, name), encoding='utf-8-sig') as f:
        return list(csv.DictReader(l for l in f if not l.startswith('#') and l.strip()))


def read_xml(path, enc):
    t = open(path, 'rb').read().decode(enc, 'strict')
    return ET.fromstring(re.sub(r'<\?xml[^>]*\?>', '', t, count=1))


def main():
    master = load_csv(os.path.join(MASTER, 'npc.csv'))
    if len(master) != 49:
        fail(f'master/npc.csv 가 49명이 아님 ({len(master)})')

    kr_list = {int(e.get('id')): e for e in read_xml(os.path.join(KR_UI, 'list_npc.xml'), 'cp949')}
    ko = {}
    for r in load_csv(os.path.join(KO_FINAL, 'npc.csv')):
        ko[(int(r['id']), r['kind'])] = r['ko_text']

    place = {}
    for e in read_xml(os.path.join(CN_UI, 'list_mapnpclist.xml'), 'utf-8'):
        nid = int(e.get('npc'))
        if nid >= 10000:
            continue   # 미션 안 NPC (미션 번호 × 10000 + 원래 번호) — 미션 작업 몫
        if nid in place:
            fail(f'list_mapnpclist 에 NPC {nid} 가 두 번')
        place[nid] = e

    maps_ready = {int(r['id']) for r in load_data('maps.csv')}
    rows = []
    for m in master:
        rid = int(m['id'])
        origin = 'CN' if m['source'] == '중국판' else 'KR'
        orig_id = int(m['orig_cn_id']) if m.get('orig_cn_id', '').strip() else rid
        if origin == 'KR':
            e = kr_list.get(orig_id)
            if e is None:
                fail(f'한국판 list_npc.xml 에 NPC {orig_id} 없음')
            name, comment = e.get('name'), e.get('comment') or ''
        else:
            name = ko.get((rid, 'name')) or fail(f'ko_final/npc.csv 에 NPC {rid} 이름 없음')
            comment = ko.get((rid, 'comment'), '')
        p = place.get(orig_id)
        if p is not None:
            mid = int(p.get('map'))
            x, y, z = -int(p.get('npcposx')) / 100, int(p.get('npcposy')) / 100, -int(p.get('npcposz')) / 100
            model = f"n{int(p.get('npcface')):05d}"
            if model != (m['model_npcface'] or model):
                fail(f'NPC {rid}: 배치 표 npcface {model} ≠ master model_npcface {m["model_npcface"]}')
            d = ORIGINAL_DIR
        elif rid in ESTIMATED_PLACE:
            mid, x, y, z, model = ESTIMATED_PLACE[rid]
            d = ORIGINAL_DIR
        else:
            mid, x, y, z, d = 0, 0.0, 0.0, 0.0, 0
            model = m['model_npcface'] or ''
        model_origin = ''
        if model:
            if os.path.isfile(os.path.join(KR_GLB, model + '.glb')):
                model_origin = 'KR'
            elif os.path.isfile(os.path.join(CN_GLB, model + '.glb')):
                model_origin = 'CN'
            else:
                fail(f'NPC {rid} 모델 {model} glb 가 한국판·중국판 어디에도 없음')
        rows.append(dict(id=rid, name=name, map=mid, x=x, y=y, z=z, dir=d, model=model, model_origin=model_origin,
                         talk_range=TALK_RANGE, comment=comment, origin=origin, orig_id=orig_id))

    def num(v):
        s = f'{v:.2f}'.rstrip('0').rstrip('.')
        return '0' if s in ('-0', '') else s

    out = io.StringIO(newline='')
    out.write('# NPC 배치 (원작 49명). tools/data/gen_npcs.py 로 만듦 — 손으로 고치지 말 것. 근거 01.Rebuild/03.원작_동작_분석/25-NPC_기능.md · 15-NPC_제노바.md\n')
    out.write('# id = 리메이크 번호 (master/npc.csv) · origin = KR(출처 둘다·한국판, 1차) / CN(중국판, 2차) · orig_id = 원작 번호 (리메이크 id → 출처 → 원작 id)\n')
    out.write('# map·x·y·z = 원작 list_mapnpclist.xml npcposx/y/z(cm) → (−x/100, y/100, −z/100). map 0 = 원작 배치 자료 없음. maps.csv 에 없는 맵 = 그 맵이 조립되면 나타남\n')
    out.write('# dir = 원작 그대로 0 (게임 +Z = 평소 카메라 쪽, 원작 마을 NPC 는 회전 없음 — 32-NPC_대화_카메라.md §5). model = npcface n 번호, model_origin = glb 가져올 판(한국판 클라에 있으면 KR)\n')
    out.write('# talk_range = 서버 거리 검사용 3 m(+1.5 여유) — 클라 말 걸기는 원작 상자(x ±1.5 · 앞 0.2~2.5 m, 32 문서) · comment = 원작 list_npc.xml comment(기능) · 대사 = npc_dialogs.csv · 상점 = npc_shops.csv\n')
    w = csv.writer(out, lineterminator='\n')
    cols = ['id', 'name', 'map', 'x', 'y', 'z', 'dir', 'model', 'model_origin', 'talk_range', 'comment', 'origin', 'orig_id']
    w.writerow(cols)
    for r in rows:
        w.writerow([r['id'], r['name'], r['map'], num(r['x']), num(r['y']), num(r['z']), r['dir'], r['model'], r['model_origin'],
                    r['talk_range'], r['comment'], r['origin'], r['orig_id']])
    with open(os.path.join(DATA, 'npcs.csv'), 'w', encoding='utf-8', newline='') as f:
        f.write(out.getvalue())
    shown = [r for r in rows if r['map'] in maps_ready]
    print(f'npcs.csv {len(rows)}명 (KR {sum(r["origin"] == "KR" for r in rows)} · CN {sum(r["origin"] == "CN" for r in rows)}) · '
          f'배치 있음 {sum(r["map"] != 0 for r in rows)} · 지금 조립된 맵에 보임 {len(shown)}: '
          + ', '.join(f'{r["id"]} {r["name"]}({r["map"]}, dir {r["dir"]})' for r in shown))
    gen_shops(rows)


def shop_codes(rid, origin, orig_id):
    """그 NPC 의 [상점]/[BP상점] 선택지 번호 (원작 interface/<번호>.xml — 한국판 NPC 는 한국판 파일)"""
    path = os.path.join(KR_UI if origin == 'KR' else CN_UI, f'{orig_id}.xml')
    if not os.path.isfile(path):
        return {}
    root = read_xml(path, 'cp949' if origin == 'KR' else 'utf-8')
    out = {}
    for dlg in root:
        if not dlg.tag.startswith('dlg_'):
            continue
        title = re.sub(r'\[/?(yellow|green|blue|gray|red|white)\]', '', dlg.findtext('title') or '').strip()
        kind = 'bp' if title.startswith('[BP상점]') else 'shop' if title.startswith('[상점]') else None
        if kind and int(dlg.findtext('reqlv')) < int(dlg.findtext('dellv')):   # reqlv 100·dellv 100 = 안 보이는 선택지
            if kind in out:
                fail(f'NPC {rid} 에 보이는 {kind} 선택지가 둘 ({out[kind]}, {dlg.findtext("code")})')
            out[kind] = int(dlg.findtext('code'))
    return out


def gen_shops(rows):
    s = open(DOGAM, encoding='utf-8').read()
    dogam = json.loads(s[s.index('{'):s.rindex('}') + 1])
    cubes = {int(r['id']): int(r.get('bp_price') or 0) for r in load_data('cubes.csv')}
    # 제노바 BP상점에 더하는 원작 캐시 품목 (data/tuning.csv bpshop.아이템 = BP 값 — 사용자 결정 2026-11-28 P6, 확정 규칙 캐시 × 2)
    bp_extra = [(int(r['key'].split('.')[1]), int(r['value'])) for r in load_data('tuning.csv') if r['key'].startswith('bpshop.')]
    have = {int(r['id']) for r in load_data('items.csv')} | {int(r['id']) for r in load_data('arm_items.csv')}
    by_npc = {}
    for it in dogam['items']:
        for src in it.get('src', []):
            if src.get('t') not in ('shop', 'bp') or src.get('mod'):
                continue
            for n in src.get('npcs', []):
                by_npc.setdefault((n, src['t']), []).append((int(it['id']), int(src.get('cost') or 0), it.get('ko', '')))
    out = io.StringIO(newline='')
    out.write('# NPC 상점 품목. tools/data/gen_npcs.py 로 만듦 — 손으로 고치지 말 것. 근거 01.Rebuild/03.원작_동작_분석/25-NPC_기능.md §상점 · 15-NPC_제노바.md\n')
    out.write('# npc = npcs.csv id, code = 그 NPC 대사 선택지 번호([상점]=gold(원) / [BP상점]=bp), price = 1개 값, 줄 순서 = 상점 창 순서 (도감 items 순서)\n')
    out.write('# 품목·값 = 도감 data.js items[].src {t:shop|bp, npcs, cost} (원작 KR 클라 표 + 서버 기준, mod 있는 줄 제외)\n')
    out.write('# 제노바(10·26) BP상점 큐브 값 = 확정 결정 cubes.csv bp_price (슈퍼큐브 1~7), bp_price 0 큐브는 판매 안 함 (15-요기석_후속_결정_반영.md · 16-BP_사냥_밸런스.md B안)\n')
    out.write('# items.csv 에 아직 없는 원작 번호도 있음(아이템 변환기 대기) → 그 품목은 서버·클라가 빼고 경고 로그. 티켓 상점(17)·중국판 코인 상점은 원작 품목 자료 없음\n')
    out.write('# 제노바(10·26) BP상점 끝 = 추가 품목 data/tuning.csv bpshop.* (재계약 240000003 · 240000002 · 증폭옥 촉매 250000101~104 — 사용자 결정 2026-11-28, 01.Rebuild/00.설계/09-결정_적용_수치.md)\n')
    w = csv.writer(out, lineterminator='\n')
    w.writerow(['npc', 'code', 'currency', 'item_id', 'price'])
    total = pending = 0
    for r in rows:
        codes = shop_codes(r['id'], r['origin'], r['orig_id'])
        for kind, code in sorted(codes.items(), key=lambda kv: kv[1]):
            lst = by_npc.get((r['orig_id'], kind), [])
            if r['orig_id'] in (10, 26) and kind == 'bp':
                lst = lst + [(item, price, '') for item, price in bp_extra if item not in {x[0] for x in lst}]
            seen = set()
            n = 0
            for item, cost, ko in lst:
                if item in seen:
                    continue
                seen.add(item)
                price = cost
                if r['orig_id'] in (10, 26) and kind == 'bp' and item in cubes:
                    price = cubes[item]
                    if price <= 0:
                        continue   # 결정: 기본·삼립·육개장 큐브는 BP상점에서 안 팖
                if price <= 0:
                    fail(f'NPC {r["id"]} {kind} 아이템 {item} {ko} 값 {cost} ≤ 0')
                w.writerow([r['id'], code, 'bp' if kind == 'bp' else 'gold', item, price])
                n += 1; total += 1
                if item not in have:
                    pending += 1
            print(f'  상점 NPC {r["id"]} {r["name"]} 선택지 {code} [{"BP상점" if kind == "bp" else "상점"}]: {n}종'
                  + ('' if n else ' — 원작 품목 자료 없음'))
    with open(os.path.join(DATA, 'npc_shops.csv'), 'w', encoding='utf-8', newline='') as f:
        f.write(out.getvalue())
    print(f'npc_shops.csv {total}줄 (그중 items.csv 에 아직 없는 원작 번호 {pending}줄 — 아이템 변환기 뒤 팔림)')


if __name__ == '__main__':
    main()
