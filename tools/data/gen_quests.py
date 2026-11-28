"""원작 퀘스트(Quest/<id>.xml) 전부 → data/quests.csv · quest_objectives.csv · quest_rewards.csv · quest_dialogs.csv · quest_trigger_points.csv.

사용 (리포 루트에서): python -I -X utf8 tools/data/gen_quests.py [--check]
  --check = 파일은 쓰지 않고 집계·오류만 출력
입력 (리메이크 id → 출처 → 원작 id — 원작 번호로 바로 찾지 않음):
  - 02.Content/02.중국판_컨텐츠/master/quest.csv 의 id(리메이크) · source(둘다/한국판 = 1차 KR, 중국판 = 2차 CN) · file(원작 파일) · orig_cn_id
    · 숫자 아닌 id 4줄(guide · fieldquest · phonequest · trigger_cfg)은 퀘스트가 아닌 보조 파일 → 건너뜀
    · 중국판 id 0 (0.xml, 제목 0) = 원작 빈 자리표 → 건너뜀
  - KR = 02.Content/00.Blender/00.원본모델/raw/Quest/<file> (euc-kr, 본문 한국어 그대로)
  - CN = 02.Content/00.Blender/02.중국판원본모델/raw/Quest/<file> (본문 = q_ 문자열 번호) + ko_final/quest.csv (리메이크 id · 태그 경로 → 한국어)
    · 한국어가 없는 중국판 문자열은 오류로 멈춤 (몰래 중국어·번호로 두지 않음)
  - 중국판 퀘스트 안 번호는 중국판 번호 → master/id_remap.csv 로 리메이크 번호로 바꿈: 퀘스트(reqQuest · linkQuest · progressingquest) ·
    몬스터(목표 type 1·2·11 code) · 아이템(보상 code). NPC · 맵은 재할당 표가 없음(그대로)
  - 조사 지점 = 중국판 interface/list_maptriggerlist.xml (map · quest · type(=목표 code) · posx/y/z(cm) · triggertimesec).
    파일의 quest 는 중국판 번호 → 한국판 같은 번호 퀘스트의 type 4 목표와 (번호, code) 가 맞으면 한국판, 아니면 중국판(재할당 번호)
  - fieldquest.xml (KR · CN 각자) = 진행창 "받을 수 있는 퀘스트" 안내에 나오는 퀘스트 → guide_listed
출력 규칙:
  - 미션 안 NPC · 몬스터 · 맵 번호 = 미션 × 10000 + 원래 번호 (원작 그대로 둠)
  - 대사 줄바꿈 = 원작 표기 [nl] (중국판 번역의 실제 줄바꿈도 [nl] 로), 색 · [name] · [subject1] 등 표기는 원작 그대로
  - 보상 아이템 = 원작 번호(중국판은 재할당 뒤). data/items.csv 에 없는 번호는 오류 목록으로 출력하고 행은 그대로 남김(몰래 빼지 않음 —
    아이템 변환기(E)가 채우는 중. 서버는 그 퀘스트 완료 때 Error 로그 + 완료 거절)
  - 조사 지점이 원작 자료에 없는 type 4 목표 = has_pos 0 (위치 없음 — 지어내지 않음) → 보고
근거: 01.Rebuild/03.원작_동작_분석/22-퀘스트_시스템.md
"""
import csv, io, os, re, sys
import xml.etree.ElementTree as ET

HERE = os.path.dirname(os.path.abspath(__file__))
DEV = os.path.normpath(os.path.join(HERE, '..', '..'))
WS = os.path.normpath(os.path.join(DEV, '..', '..'))
MASTER = os.path.join(WS, '02.Content', '02.중국판_컨텐츠', 'master')
KO_FINAL = os.path.join(WS, '02.Content', '02.중국판_컨텐츠', 'ko_final', 'quest.csv')
KR_Q = os.path.join(WS, '02.Content', '00.Blender', '00.원본모델', 'raw', 'Quest')
CN_Q = os.path.join(WS, '02.Content', '00.Blender', '02.중국판원본모델', 'raw', 'Quest')
CN_TRIG = os.path.join(WS, '02.Content', '00.Blender', '02.중국판원본모델', 'raw', 'interface', 'list_maptriggerlist.xml')
DATA = os.path.join(DEV, 'data')

DLG_KINDS = [  # (xml 경로, csv kind) — 대화 종류 번호는 원작 클라 0x7054d1 ~ (100 quest · 200 accept · 300 refuse · 400 accept_sys · 500 fail · 600 finish · 700 finish_sys)
    ('global/dlgQuest', 'quest'),
    ('activate/dlgAccept', 'accept'),
    ('activate/dlgRefuse', 'refuse'),
    ('activate/dlgAcceptSys', 'accept_sys'),
    ('timeLimit/dlgFail', 'fail'),
    ('finish/dlgFinish', 'finish'),
    ('finish/dlgFinishSys', 'finish_sys'),
]
OBJ_TYPES = {1, 2, 3, 4, 6, 11, 12, 15}   # 22-퀘스트_시스템.md §3-1 (12 · 15 = 중국판 전용)

errors = []


def err(msg):
    errors.append(msg)


def read_csv(path):
    with open(path, encoding='utf-8-sig', newline='') as f:
        return list(csv.DictReader(f))


def load_remap():
    m = {}
    for r in read_csv(os.path.join(MASTER, 'id_remap.csv')):
        if not r['cn_id'].strip():
            continue   # 리메이크 신규 생성 행 (중국판 원래 번호 없음)
        m.setdefault(r['table'], {})[int(r['cn_id'])] = int(r['new_id'])
    return m


def load_ko_final():
    out = {}
    for r in read_csv(KO_FINAL):
        out[(r['id'], r['kind'])] = r['ko_text']
    return out


def load_item_ids():
    ids = set()
    with open(os.path.join(DATA, 'items.csv'), encoding='utf-8') as f:
        lines = [l for l in f if l.strip() and not l.lstrip().startswith('#')]
    for r in csv.DictReader(io.StringIO(''.join(lines))):
        ids.add(int(r['id']))
    return ids


def norm_text(s):
    s = (s or '').replace('\r\n', '\n').replace('\r', '\n')
    s = s.replace('\n', '[nl]')
    return s.strip()


def num(node, path, default=None):
    e = node.find(path)
    if e is None or e.text is None or e.text.strip() == '':
        if default is None:
            raise KeyError(path)
        return default
    return int(e.text.strip())


def parse_xml(path):
    raw = open(path, 'rb').read().decode('cp949')
    raw = re.sub(r'<\?xml[^>]*\?>', '', raw, count=1)
    return ET.fromstring(raw)


def field_codes(path):
    if not os.path.isfile(path):
        return set()
    root = parse_xml(path)
    return {int(q.find('code').text) for q in root if q.tag.startswith('quest_') and q.find('code') is not None}


class Q:
    pass


def text_of(origin, rid, kind_path, value):
    """원작 칸 글 → 한국어. KR = 그대로, CN = q_ 번호면 ko_final (리메이크 id · 태그 경로)"""
    v = (value or '').strip()
    if origin == 'KR':
        return norm_text(v)
    if v == '':
        return ''
    key = (str(rid), '/' + kind_path)
    if key in KO:
        return norm_text(KO[key])
    if re.fullmatch(r'q_\d+', v):
        err(f'중국판 퀘스트 {rid}: {kind_path} 의 {v} 한국어가 ko_final/quest.csv 에 없음')
        return ''
    # 번호가 아닌 원문(중국어)이 그대로 있음 → 번역 필요
    if re.search(r'[一-鿿]', v):
        err(f'중국판 퀘스트 {rid}: {kind_path} 가 번역 안 된 원문 "{v[:20]}"')
        return ''
    return norm_text(v)


def read_quest(row, origin, remap):
    rid = int(row['id'])
    fname = row['file']
    path = os.path.join(KR_Q if origin == 'KR' else CN_Q, fname)
    if not os.path.isfile(path):
        err(f'퀘스트 {rid}: 원작 파일 없음 {path}')
        return None
    root = parse_xml(path)
    g, a, t, o, f, rw = (root.find(x) for x in ('global', 'activate', 'timeLimit', 'objective', 'finish', 'reward'))
    q = Q()
    q.id = rid
    q.origin = origin
    q.orig_id = num(g, 'code')
    if origin == 'KR' and q.orig_id != rid:
        err(f'퀘스트 {rid}: 한국판 파일 code {q.orig_id} ≠ 리메이크 id')
    if origin == 'CN':
        want = int(row['orig_cn_id']) if row.get('orig_cn_id') else rid
        if q.orig_id != want:
            err(f'퀘스트 {rid}: 중국판 파일 code {q.orig_id} ≠ 원작 번호 {want}')
    qremap = remap.get('quest', {}) if origin == 'CN' else {}
    mremap = remap.get('mob', {}) if origin == 'CN' else {}
    iremap = remap.get('item', {}) if origin == 'CN' else {}
    q.title = text_of(origin, rid, 'global/title', g.findtext('title'))
    q.mission = num(g, 'missioncode', 0)
    q.field_mission = num(g, 'fieldmission', 0)
    q.mission_main = num(g, 'missionmain', 0)
    q.req_level = num(g, 'reqLevel', 0)
    q.end_level = num(g, 'endLevel', 0)          # 한국판엔 태그 없음 → 0 = 제한 없음
    q.rec_level = num(g, 'recLevel', 0)
    rq = num(g, 'reqQuest', 0)
    q.req_quest = qremap.get(rq, rq)
    pq = num(g, 'progressingquest', 0)
    q.pro_quest = qremap.get(pq, pq)
    lq = num(g, 'linkQuest', 0)
    q.link_quest = qremap.get(lq, lq)
    q.auto_next = num(g, 'autoQstFlg', 0)
    q.repeatable = num(g, 'repeatable', 0)
    q.special = num(g, 'special', 0)
    q.delay = num(g, 'delay', 0)
    q.activate_map = num(g, 'activateMap', 0)
    q.accept_phone = num(a, 'phone', 0)
    q.accept_npc = num(a, 'NPC', 0)
    q.time_limit = num(t, 'time', 0)
    q.finish_phone = num(f, 'phone', 0)
    q.finish_auto = num(f, 'auto', 0)
    q.finish_npc = num(f, 'NPC', 0)
    q.finish_msg = text_of(origin, rid, 'finish/MSG', f.findtext('MSG'))
    q.exp = num(rw, 'exp', 0)
    q.money = num(rw, 'money', 0)
    q.mb_money = num(rw, 'mbmoney', 0)
    q.sel_count = num(rw, 'selcount', 0)
    q.has_selcount = rw.find('selcount') is not None
    # 목표 3칸
    q.objs = []
    for i in (1, 2, 3):
        ob = o.find(f'obj_{i}')
        if ob is None:
            continue
        typ = num(ob, 'type', 0)
        order_el = ob.find('dlgOrder')
        order = ''
        if order_el is not None and num(order_el, 'pagenum', 0) > 0:
            order = text_of(origin, rid, f'objective/obj_{i}/dlgOrder/page_1/contents', order_el.findtext('page_1/contents'))
        if typ == 0:
            continue
        if typ not in OBJ_TYPES:
            err(f'퀘스트 {rid}: 목표 {i} 종류 {typ} 를 모름')
        code = num(ob, 'code', 0)
        if typ in (1, 2, 11):
            code = mremap.get(code, code)
        name = text_of(origin, rid, f'objective/obj_{i}/name', ob.findtext('name'))
        if name == '비어있음':
            name = ''
        q.objs.append(dict(slot=i, type=typ, code=code, prob=num(ob, 'prob', 0), count=num(ob, 'count', 0), name=name, order=order))
    if not q.objs:
        err(f'퀘스트 {rid}: 목표가 하나도 없음')
    # 보상 3칸
    q.rewards = []
    for i in (1, 2, 3):
        r = rw.find(f'rwd_{i}')
        if r is None:
            continue
        code = num(r, 'code', 0)
        if code == 0:
            continue
        q.rewards.append(dict(slot=i, item=iremap.get(code, code), orig_item=code, count=num(r, 'count', 0),
                              addtype=num(r, 'addtype', 0), addvalue=num(r, 'addvalue', 0)))
    # 대화
    q.dlgs = []
    for path_, kind in DLG_KINDS:
        d = root.find(path_)
        if d is None:
            continue
        n = num(d, 'pagenum', 0)
        for p in range(1, n + 1):
            pg = d.find(f'page_{p}')
            if pg is None:
                err(f'퀘스트 {rid}: {path_} pagenum {n} 인데 page_{p} 없음')
                continue
            txt = text_of(origin, rid, f'{path_}/page_{p}/contents', pg.findtext('contents'))
            pic = pg.find('pic')
            pic_file = pic_rect = ''
            if pic is not None:
                pic_file = (pic.get('filename') or '').lower()   # 원작 대소문자 뒤죽박죽 (22 §5)
                pic_rect = ' '.join((pic.get('source') or '').split())
            if txt == '' and pic_file == '':
                continue   # 빈 쪽 (중국판 dlgFinishSys 등 pagenum 1 인데 빈 칸)
            q.dlgs.append(dict(kind=kind, page=p, pic=pic_file, rect=pic_rect, text=txt))
    return q


def main():
    check = '--check' in sys.argv
    global KO
    remap = load_remap()
    KO = load_ko_final()
    items = load_item_ids()
    rows = read_csv(os.path.join(MASTER, 'quest.csv'))
    quests = []
    skipped = []
    for r in rows:
        if not r['id'].isdigit():
            skipped.append(f"{r['id']}(보조 파일)")
            continue
        src = r['source']
        if src in ('둘다', '한국판'):
            origin = 'KR'
        elif src == '중국판':
            origin = 'CN'
        else:
            err(f"master/quest.csv id {r['id']}: source '{src}' 를 모름")
            continue
        if origin == 'CN' and r['id'] == '0':
            skipped.append('0(중국판 빈 자리표 0.xml)')
            continue
        q = read_quest(r, origin, remap)
        if q:
            quests.append(q)
    by_id = {q.id: q for q in quests}
    if len(by_id) != len(quests):
        err('리메이크 퀘스트 id 중복')

    # 연결 검사 (선행 · 진행 중 · 다음 퀘스트가 표에 있는지)
    for q in quests:
        for col in ('req_quest', 'pro_quest', 'link_quest'):
            v = getattr(q, col)
            if v and v not in by_id:
                err(f'퀘스트 {q.id}: {col} {v} 가 퀘스트 표에 없음')

    # 받을 수 있는 퀘스트 안내 (fieldquest.xml)
    kr_field = field_codes(os.path.join(KR_Q, 'fieldquest.xml'))
    cn_field = field_codes(os.path.join(CN_Q, 'fieldquest.xml'))
    cq = remap.get('quest', {})
    for q in quests:
        q.guide_listed = 1 if (q.orig_id in kr_field if q.origin == 'KR' else q.orig_id in cn_field) else 0

    # 조사 지점
    trig = []
    root = ET.parse(CN_TRIG).getroot()
    used = set()
    orphan = []
    for e in root.findall('id'):
        qn, code, mp = int(e.get('quest')), int(e.get('type')), int(e.get('map'))
        cands = []
        kq = by_id.get(qn)
        if kq and kq.origin == 'KR' and any(o['type'] == 4 and o['code'] == code for o in kq.objs):
            cands.append(kq)
        cnq = by_id.get(cq.get(qn, qn))
        if cnq and cnq.origin == 'CN' and cnq is not kq and any(o['type'] == 4 and o['code'] == code for o in cnq.objs):
            cands.append(cnq)
        if not cands:
            orphan.append(f'맵 {mp} 퀘스트 {qn} code {code}')   # 원작 표에만 있고 맞는 type 4 목표가 없음 (보고만)
            continue
        q = cands[0]
        if (q.id, code) in used:
            err(f'조사 지점 퀘스트 {q.id} code {code} 중복')
            continue
        used.add((q.id, code))
        trig.append(dict(quest=q.id, code=code, map=mp, has_pos=1,
                         x=-int(e.get('posx')) / 100, y=int(e.get('posy')) / 100, z=-int(e.get('posz')) / 100,
                         time=int(e.get('triggertimesec') or 0)))
    no_pos = []
    for q in quests:
        for o in q.objs:
            if o['type'] == 4 and (q.id, o['code']) not in used:
                trig.append(dict(quest=q.id, code=o['code'], map=0, has_pos=0, x=0, y=0, z=0, time=0))
                no_pos.append(f"{q.id}({q.origin}) {q.title} code {o['code']}")

    # 없는 보상 아이템 (E 작업자 대기)
    missing = {}
    for q in quests:
        for rw in q.rewards:
            if rw['item'] not in items:
                missing.setdefault(rw['item'], []).append(q.id)

    # ---------------- 출력
    kr = [q for q in quests if q.origin == 'KR']
    cn = [q for q in quests if q.origin == 'CN']
    print(f'퀘스트 {len(quests)} (1차 KR {len(kr)} · 2차 CN {len(cn)}) · 건너뜀 {", ".join(skipped)}')
    print(f'목표 {sum(len(q.objs) for q in quests)} · 보상 칸 {sum(len(q.rewards) for q in quests)} · 대사 쪽 {sum(len(q.dlgs) for q in quests)}')
    print(f'조사 지점 {sum(1 for t in trig if t["has_pos"])} · 위치 없음 {len(no_pos)}: ' + ' / '.join(no_pos))
    if orphan:
        print(f'참고: 중국판 조사 지점 표에만 있고 맞는 목표가 없는 줄 {len(orphan)} (안 씀): ' + ' / '.join(orphan))
    if missing:
        print(f'[Error] items.csv 에 없는 보상 아이템 {len(missing)}종 (퀘스트 {sum(len(v) for v in missing.values())}칸): ' +
              ' '.join(f'{k}←{",".join(map(str, v))}' for k, v in sorted(missing.items())))
    if errors:
        print(f'오류 {len(errors)}건:')
        for e in errors:
            print('  -', e)
        raise SystemExit(1)
    if check:
        return

    def write(name, header_lines, cols, recs):
        with open(os.path.join(DATA, name), 'w', encoding='utf-8', newline='') as fh:
            for h in header_lines:
                fh.write('# ' + h + '\n')
            w = csv.writer(fh, lineterminator='\n')
            w.writerow(cols)
            for rec in recs:
                w.writerow(rec)
        print('씀', name, len(recs))

    src = '근거 01.Rebuild/03.원작_동작_분석/22-퀘스트_시스템.md · tools/data/gen_quests.py 로 만듦 — 손으로 고치지 말 것'
    fmt = lambda v: ('%.2f' % v).rstrip('0').rstrip('.') if isinstance(v, float) else v
    write('quests.csv', [
        f'퀘스트 (원작 Quest/<id>.xml 전부 — 1차 KR {len(kr)} · 2차 CN {len(cn)}). {src}',
        'id = 리메이크 번호 (master/quest.csv) · origin KR(출처 둘다·한국판)/CN(중국판) · orig_id = 원작 번호 · phase 1 = 1차, 2 = 2차',
        '미션 안 NPC·맵 번호 = 미션×10000 + 원래 번호 (원작 그대로) · req_level ≤ 레벨 (end_level 0 = 제한 없음, 한국판엔 태그 없음) · rec_level = 진행창 제목 색',
        'req_quest 선행 완료 · pro_quest 진행 중이어야 받음 · activate_map 받는 맵 · accept_npc 수락 NPC (accept_phone 1 = 그 맵에서 delay 초 뒤 전화로)',
        'link_quest 다음 퀘스트 · auto_next = autoQstFlg · repeatable 반복 · special 1 = 진행창 빨간 제목 · finish_npc 완료 NPC (finish_phone 1 = 휴대폰 보고, finish_auto 1 = 달성 즉시 완료)',
        'time_limit 초 (0 = 없음) · exp · money(원) · mb_money(중국판 전용, 안 씀) · sel_count 선택 보상 개수 (0 = 전부) · finish_msg 달성 순간 내 말풍선',
        'guide_listed 1 = fieldquest.xml 에 있음 (진행창 "받을 수 있는 퀘스트" 안내) · 목표 = quest_objectives.csv · 보상 아이템 = quest_rewards.csv · 대사 = quest_dialogs.csv',
    ], ['id', 'origin', 'orig_id', 'phase', 'title', 'mission', 'field_mission', 'mission_main', 'req_level', 'end_level', 'rec_level',
        'req_quest', 'pro_quest', 'activate_map', 'accept_npc', 'accept_phone', 'delay', 'link_quest', 'auto_next', 'repeatable', 'special',
        'finish_npc', 'finish_phone', 'finish_auto', 'time_limit', 'exp', 'money', 'mb_money', 'sel_count', 'finish_msg', 'guide_listed'],
        [[q.id, q.origin, q.orig_id, 1 if q.origin == 'KR' else 2, q.title, q.mission, q.field_mission, q.mission_main, q.req_level, q.end_level,
          q.rec_level, q.req_quest, q.pro_quest, q.activate_map, q.accept_npc, q.accept_phone, q.delay, q.link_quest, q.auto_next,
          q.repeatable, q.special, q.finish_npc, q.finish_phone, q.finish_auto, q.time_limit, q.exp, q.money, q.mb_money, q.sel_count,
          q.finish_msg, q.guide_listed] for q in sorted(quests, key=lambda x: x.id)])
    write('quest_objectives.csv', [
        f'퀘스트 목표 칸 (원작 objective/obj_1~3, 빈 칸(type 0) 뺌). {src}',
        'type: 1·11 몬스터 처치(code = 몬스터) · 2 몬스터 드롭 수집(code = 몬스터, prob = 만분율 10000 = 100%, name = 모을 것 이름 — 가방 아이템 아님, 퀘스트 기록 수)',
        '  3 NPC 대화(code = 완료 NPC, count 0 → 수락 즉시 달성) · 4 조사(code = 맵 트리거 번호, 위치 = quest_trigger_points.csv) · 6 지정 맵(code = 맵)의 아무 몬스터',
        '  12 콤보 달성 · 15 요괴병기 합성 (중국판 전용) · order_text = dlgOrder 1쪽 (진행창·휴대폰 목표 줄)',
    ], ['quest', 'slot', 'type', 'code', 'prob', 'count', 'name', 'order_text'],
        [[q.id, o['slot'], o['type'], o['code'], o['prob'], o['count'], o['name'], o['order']] for q in sorted(quests, key=lambda x: x.id) for o in q.objs])
    write('quest_rewards.csv', [
        f'퀘스트 보상 아이템 칸 (원작 reward/rwd_1~3, 빈 칸 뺌). {src}',
        'item = 리메이크 아이템 번호 (중국판은 id_remap 뒤) · orig_item = 원작 번호 · addtype·addvalue = 원작 추가 속성 (뜻 일부만 추정 — 아직 안 씀, 22 §2-6)',
        'items.csv 에 아직 없는 번호도 그대로 둠 (아이템 변환기 대기 — 서버가 그 퀘스트 완료 때 Error 로그 + 완료 거절, 생성기가 목록 출력)',
    ], ['quest', 'slot', 'item', 'orig_item', 'count', 'addtype', 'addvalue'],
        [[q.id, rw['slot'], rw['item'], rw['orig_item'], rw['count'], rw['addtype'], rw['addvalue']] for q in sorted(quests, key=lambda x: x.id) for rw in q.rewards])
    write('quest_dialogs.csv', [
        f'퀘스트 대사 쪽 (원작 dlg* 블록). {src}',
        'kind: quest 수락 전 설명 · accept 수락 후 · refuse 거절 · accept_sys 수락 직후 채팅 시스템 문장 · fail 시간 초과 · finish 완료 NPC · finish_sys 완료 직후 채팅 시스템 문장',
        'page = 원작 page_n · pic = 그림 파일(소문자) · pic_rect = 원작 source "x y w h" · text = 원작 표기 그대로 ([nl] 줄바꿈 · [blue]… 색 · [name] 내 이름 · [subject1] 은/는 · [subject2] 이/가 · [object] 을/를)',
    ], ['quest', 'kind', 'page', 'pic', 'pic_rect', 'text'],
        [[q.id, d['kind'], d['page'], d['pic'], d['rect'], d['text']] for q in sorted(quests, key=lambda x: x.id) for d in q.dlgs])
    write('quest_trigger_points.csv', [
        f'조사(type 4) 지점. 위치 = 중국판 interface/list_maptriggerlist.xml (cm → 게임 좌표 (−x/100, y/100, −z/100)). {src}',
        'trigger_time = 원작 triggertimesec 값 그대로 (중국판 클라는 안 읽음 = 서버 값. 단위 추정 0.01초 → 서버 ms = 값 × 10)',
        'has_pos 0 = 원작 자료에 위치 없음 (지어내지 않음 — 그 목표는 조사할 수 없음, 보고 목록)',
    ], ['quest', 'code', 'map', 'has_pos', 'x', 'y', 'z', 'trigger_time'],
        [[t['quest'], t['code'], t['map'], t['has_pos'], fmt(float(t['x'])), fmt(float(t['y'])), fmt(float(t['z'])), t['time']]
         for t in sorted(trig, key=lambda x: (x['quest'], x['code']))])


if __name__ == '__main__':
    main()
