# 퀘스트 트리거 연출 · 이벤트 장면 · 미션 안내 화살표 데이터 생성기 (클라 표시 전용 — 서버가 안 읽음, dataVersion 해시 밖)
# 근거: 01.Rebuild/03.원작_동작_분석/27-이벤트장면_트리거_연출.md (중국판 hmzy.exe 로 확인한 규칙) · 22-퀘스트_시스템.md
# 사용: python -I tools/data/gen_quest_fx.py   → data/quest_fx_*.csv · data/event_scene*.csv · data/mission_guide.csv
#       그 뒤 dotnet build server/src/GhostX.Shared --no-incremental (data/*.csv → StreamingAssets/data 복사)
# 손으로 고치지 말 것. 원작 파일은 읽기만 함. 실패(없는 파일·못 읽는 줄)는 목록으로 찍고, 빠진 대사는 빈 칸으로 두지 않고 오류로 멈춤.
#
# 좌표: 원작 (x, y, z) → 게임 (−x, y, −z) (data/maps/README.md 와 같음). 카메라 각(rot)은 원작 단위 그대로 (65536 = 360°, 위아래 + = 내려다봄).
# 우선순위: 한국판(KR) 먼저, 한국판에 없는 것만 중국판(CN) — 겹치는 번호는 한국판 값. 중국판 전용 퀘스트 번호는 master/id_remap.csv 로 바꿈.
import csv, html, os, re, sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))   # 03.Dev/ghostx
WS = os.path.dirname(os.path.dirname(ROOT))                                              # 작업 폴더
KR = os.path.join(WS, '02.Content', '00.Blender', '00.원본모델', 'raw')
CN = os.path.join(WS, '02.Content', '00.Blender', '02.중국판원본모델', 'raw')
MASTER = os.path.join(WS, '02.Content', '02.중국판_컨텐츠', 'master')
KOF = os.path.join(WS, '02.Content', '02.중국판_컨텐츠', 'ko_final')
OUT = os.path.join(ROOT, 'data')

errors = []
notes = []


def read_text(path):
    b = open(path, 'rb').read()
    head = b[:120].lower()
    enc = 'utf-8' if b'utf-8' in head else 'cp949'
    try:
        return b.decode(enc)
    except UnicodeDecodeError:
        return b.decode(enc, errors='replace')


def g(x, y, z):
    """원작 좌표 → 게임 좌표"""
    return (-x if x != 0 else 0.0, y, -z if z != 0 else 0.0)


def fnum(v):
    s = ('%.4f' % v).rstrip('0').rstrip('.')
    return '0' if s in ('-0', '') else s


def load_csv(path):
    with open(path, encoding='utf-8-sig', newline='') as f:
        return list(csv.DictReader(f))


# ------------------------------------------------------------------ 번호 표
quest_remap = {}   # 중국판 퀘스트 번호 → 리메이크 번호
for r in load_csv(os.path.join(MASTER, 'id_remap.csv')):
    if r.get('table', r.get('﻿table')) == 'quest':
        quest_remap[int(r['cn_id'])] = int(r['new_id'])
quest_src = {}
for r in load_csv(os.path.join(MASTER, 'quest.csv')):
    if r['id'].isdigit():
        quest_src[int(r['id'])] = r['source']
mob_model = {}
for r in load_csv(os.path.join(MASTER, 'mob.csv')):
    if r['id'].isdigit():
        mob_model[int(r['id'])] = (r['model_guess(추정)'], r['model_available'])
npc_model = {}
for r in load_csv(os.path.join(MASTER, 'npc.csv')):
    if r['id'].isdigit():
        npc_model[int(r['id'])] = (r['model_npcface'], r['model_available'])


arm_remake = {}   # (판, 원작 요괴병기 번호) → 리메이크 ID
with open(os.path.join(OUT, 'arm_assets.csv'), encoding='utf-8-sig', newline='') as _f:
    for r in csv.DictReader(l for l in _f if not l.startswith('#')):
        arm_remake[(r['origin'], int(r['orig_id']))] = int(r['remake_id'])


def cn_quest(q):
    return quest_remap.get(q, q)


# ------------------------------------------------------------------ 1. trigger_cfg.xml (KR 먼저, CN 은 KR 에 없는 퀘스트만)
TRIG_RE = re.compile(r'<trigger\s+quest="(\d+)"\s*>(.*?)</trigger>', re.S)
PHASE_RE = re.compile(r'<(ready|success)>(.*?)</\1>', re.S)
ELEM_RE = re.compile(r'<(\w+)((?:\s+\w+="[^"]*")*)\s*/>')
ATTR_RE = re.compile(r'(\w+)="([^"]*)"')
KEY_RE = re.compile(r'pos\(([-\d.]+) ([-\d.]+) ([-\d.]+)\) rot\((-?\d+) (-?\d+) (-?\d+)\) time\(([-\d.]+)\)')

trig_rows = []
trig_quests = set()


def parse_trigger_cfg(path, origin, skip):
    out = []
    text = read_text(path)
    for qs, body in TRIG_RE.findall(text):
        oq = int(qs)
        if oq in skip:
            continue
        q = oq if origin == 'KR' else cn_quest(oq)
        if q not in quest_src:
            notes.append(f'trigger_cfg {origin} 퀘스트 {oq}: 퀘스트 파일 없음 (원작 시험값) → 뺌')
            continue
        for phase, pbody in PHASE_RE.findall(body):
            for kind, attrs in ELEM_RE.findall(pbody):
                a = dict(ATTR_RE.findall(attrs))
                row = {'quest': q, 'orig_quest': oq, 'origin': origin, 'phase': phase, 'kind': kind,
                       'name': '', 'obj': '', 'alpha': '', 'x': '', 'y': '', 'z': '', 'v1': '', 'v2': '', 'v3': '',
                       'time': '', 'index': '', 'keys': ''}
                if kind in ('eff', 'snd'):
                    row['name'] = a.get('name', '')
                    x, y, z = (float(v) for v in a.get('pos', '0 0 0').split())
                    gx, gy, gz = g(x, y, z)
                    row['x'], row['y'], row['z'] = fnum(gx), fnum(gy), fnum(gz)
                elif kind == 'map':
                    row['obj'] = str(int(a.get('obj', '0')))
                    row['alpha'] = str(int(a.get('alpha', '0'), 16))   # ARGB (0x%x)
                elif kind == 'off':
                    row['name'] = a.get('obj', '')   # 원작 클라는 속성을 안 읽음 (요소가 있기만 하면 끔)
                elif kind == 'shake':
                    v = [float(t) for t in a.get('val', '0 0 0').split()]
                    row['v1'], row['v2'], row['v3'] = (fnum(t) for t in v[:3])
                    row['time'] = fnum(float(a.get('time', '0')))
                elif kind == 'escene':
                    row['index'] = str(int(a.get('index', '0')))
                elif kind == 'cam':
                    keys = []
                    for c in ('c1', 'c2', 'c3', 'c4'):
                        s = a.get(c, '').strip()
                        if not s:
                            continue   # 원작 0x53eba0: 빈 문자열이면 그 키 없음
                        m = KEY_RE.fullmatch(s)
                        if not m:
                            errors.append(f'trigger_cfg {origin} 퀘스트 {oq} cam {c} 형식 오류: {s}')
                            continue
                        x, y, z = float(m[1]), float(m[2]), float(m[3])
                        gx, gy, gz = g(x, y, z)
                        keys.append(' '.join([fnum(gx), fnum(gy), fnum(gz), m[4], m[5], m[6], fnum(float(m[7]))]))
                    row['keys'] = '|'.join(keys)
                else:
                    errors.append(f'trigger_cfg {origin} 퀘스트 {oq}: 모르는 요소 <{kind}>')
                    continue
                out.append(row)
        trig_quests.add(oq if origin == 'KR' else -oq)
    return out


kr_rows = parse_trigger_cfg(os.path.join(KR, 'Quest', 'trigger_cfg.xml'), 'KR', set())
kr_q = {r['orig_quest'] for r in kr_rows} | set(int(q) for q in re.findall(r'quest="(\d+)"', read_text(os.path.join(KR, 'Quest', 'trigger_cfg.xml'))))
cn_rows = parse_trigger_cfg(os.path.join(CN, 'Quest', 'trigger_cfg.xml'), 'CN', kr_q)
trig_rows = kr_rows + cn_rows

# ------------------------------------------------------------------ 2. 조사 지점 (CN list_maptriggerlist — 한국판 클라엔 위치 없음, 22 문서 §3-4)
points = []
for m in re.finditer(r'<id\s+([^>]*)/>', read_text(os.path.join(CN, 'interface', 'list_maptriggerlist.xml'))):
    a = dict(ATTR_RE.findall(m.group(1)))
    q = cn_quest(int(a['quest']))
    x, y, z = float(a['posx']) / 100, float(a['posy']) / 100, float(a['posz']) / 100
    gx, gy, gz = g(x, y, z)
    points.append({'quest': q, 'code': int(a['type']), 'map': int(a['map']), 'x': fnum(gx), 'y': fnum(gy), 'z': fnum(gz)})

# ------------------------------------------------------------------ 3. 하드코딩 장면 표 (중국판 exe)
# 수락: 0x497226~0x497305 · 완료: 0x497907~0x49793c (22 문서 §4-2) · 미션 입장: 0x49b0e0 점프 표 0x49b469 (미션 번호 1~35)
scene_links = []
for q, s in [(67, 11), (94, 23), (191, 39), (192, 40), (279, 59), (295, 64), (413, 83), (2048, 310)]:
    scene_links.append({'when': 'accept', 'key': q if q < 2000 else cn_quest(q), 'scene': s, 'source': 'CN exe 0x497226~0x497305'})
for q, s in [(1240, 141), (2046, 309)]:
    scene_links.append({'when': 'finish', 'key': q if q < 2000 else cn_quest(q), 'scene': s, 'source': 'CN exe 0x497907~0x49793c'})
MISSION_SCENES = {1: 9, 2: 16, 3: 21, 4: 14, 5: 25, 6: 29, 7: 36, 8: 18, 9: 41, 10: 43, 11: 52, 12: 57, 13: 62, 14: 68,
                  15: 75, 16: 81, 17: 86, 18: 90, 19: 94, 20: 98, 21: 108, 22: 104, 26: 123, 27: 127, 28: 140, 29: 150,
                  30: 303, 31: 307, 32: 324, 35: 317}
for mi, s in MISSION_SCENES.items():
    scene_links.append({'when': 'mission', 'key': mi, 'scene': s, 'source': 'CN exe 0x49b0e0 (표 0x49b469)'})
for r in trig_rows:
    if r['kind'] == 'escene':
        scene_links.append({'when': 'trigger', 'key': r['quest'], 'scene': int(r['index']), 'source': f'trigger_cfg {r["origin"]} success/escene'})
# QA-40 (2026-11-30): 맵 입장 스크립트 (맵 셋업 0x56ea10 의 맵 번호 갈래 → 0x5709c3). 맵 10122(미션 1 루나의 방)만 줄을 넣음:
#   「4 0」 바로 입력 잠금 · 「7 3 7」 3초 뒤 잠금 풀고 es7 (기지에서 깨어남 — 루나 「결정을 하면 저를 다시 찾아 오세요」 → 퀘스트 1 「결심이 섰나요?」).
#   조건: 안내 퀘스트 [0x88f400] = 1 이면 줄을 안 넣음 (0x5709c3 cmp 1 / je) → 리메이크 cond_quest 1 = 퀘스트 1 을 받았거나 끝냈으면 안 틈.
#   다른 맵의 type 7 줄은 정적 표 0x885258(튜토리얼 11~14 · 121 의 8 0 1 12101 — 12101/12102 처리 코드 없음)에도 셋업 갈래에도 없음 (전수 검색).
scene_links.append({'when': 'map', 'key': 10122, 'scene': 7, 'cond_quest': 1, 'source': 'CN exe 0x5709c3 (맵 입장 줄 4 0 · 7 3 7, 안내 퀘스트 1 이면 안 함)'})
# QA-40: 보스 처치 장면 = 미션 끝 알림 패킷 0x58a 첫 바이트 0 (0x594230 → 0x59443e) → 0x5735b0 지금 맵 번호 갈래 → 장면 (+0x24 = 9),
#   장면이 끝나면(0x557720 → 0x557cd5) 0x4a8960 = 패킷 0x1f43(1) 로 결과를 청함 → 0x58a(1) 결과 연출. 표에 없는 맵은 바로 0x4a8960.
#   210148 · 220203 은 안내 퀘스트 [0x88f400] 가 558 · 587 일 때만 (0x573881 · 0x5738ad) → cond_quest = 그 퀘스트 진행 중일 때만.
BOSS_CLEAR_SCENES = [(1001, 31, 0), (1012, 34, 0), (1015, 66, 0), (1017, 102, 0), (110904, 47, 0), (120170, 55, 0),
                     (150196, 73, 0), (151193, 71, 0), (180225, 89, 0), (210148, 107, 558), (220203, 101, 587),
                     (230120, 114, 0), (233325, 111, 0), (241240, 119, 0), (250240, 134, 0), (251212, 131, 0),
                     (251213, 129, 0), (271231, 125, 0), (282233, 138, 0), (290230, 143, 0), (290247, 146, 0),
                     (290248, 148, 0), (10081915, 77, 0)]
for mp, s, cq in BOSS_CLEAR_SCENES:
    scene_links.append({'when': 'bossclear', 'key': mp, 'scene': s, 'cond_quest': cq, 'source': 'CN exe 0x5735b0 (미션 끝 0x58a(0) → 지금 맵 → 장면 → 0x1f43 결과 요청)'})
# QA-40 (11-30, 사용자 지시 "86장면 지금 넣어라"): 원작 서버가 장면 번호를 보내던 장면(0x591dd5) — 원작 서버 규칙이 없어 장면마다 무대 방을 정한 표
#   tools/data/quest_fx_server_scenes.csv (근거 열 포함) → when enter = 그 방(맵) 첫 입장 · 캐릭터마다 한 번(서버 character_scene, 027).
srv_path = os.path.join(ROOT, 'tools', 'data', 'quest_fx_server_scenes.csv')
with open(srv_path, encoding='utf-8') as f:
    srv_rows = list(csv.DictReader(l for l in f if not l.startswith('#')))
# #36 (12-02 사용자 확정): map 칸이 「accept:퀘스트」 · 「mission:미션」이면 방 입장 대신 그 때 (대사가 방 입장과 안 맞는 장면 — 미션9-14_검수.md)
#   mission 은 클리어 장면(MISSION_SCENES) 다음에 이어 틂 — 클라 QuestFxData 가 같은 미션의 둘째 줄부터 뒤따르는 장면으로 받음
for r in srv_rows:
    if None in r:
        errors.append(f'quest_fx_server_scenes.csv 장면 {r["scene"]}: 칸이 많음(근거에 쉼표?) → {r[None]}')
    mk = r['map']
    if ':' in mk:
        when, key = mk.split(':', 1)
        if when not in ('accept', 'mission'):
            errors.append(f'quest_fx_server_scenes.csv 장면 {r["scene"]}: 모르는 때 {when} (accept · mission 만)')
            continue
        if when == 'accept' and any(l['when'] == 'accept' and l['key'] == int(key) for l in scene_links):
            errors.append(f'quest_fx_server_scenes.csv 장면 {r["scene"]}: 퀘스트 {key} 수락 장면이 이미 있음')
            continue
        if when == 'mission' and int(key) not in MISSION_SCENES:
            errors.append(f'quest_fx_server_scenes.csv 장면 {r["scene"]}: 미션 {key} 클리어 장면이 없어 뒤에 붙일 수 없음')
            continue
        scene_links.append({'when': when, 'key': int(key), 'scene': int(r['scene']), 'cond_quest': int(r['cond_quest']),
                            'source': ('퀘스트 수락 직후' if when == 'accept' else '미션 클리어 장면 다음') + ' (원작 서버 장면 · #36) — ' + r['basis']})
        continue
    scene_links.append({'when': 'enter', 'key': int(mk), 'scene': int(r['scene']), 'cond_quest': int(r['cond_quest']),
                        'source': '무대 방 첫 입장 · 1회 — ' + r['basis']})
for r in scene_links:
    r.setdefault('cond_quest', 0)
# QA-40 (11-30 메인 결정): 장면 전용 무대 맵 — 배우 좌표의 무대가 트는 자리(지금 맵)와 다른 장면. 장면 동안만 그 맵(프리팹 씬 Stage_<맵>)을 불러와
#   지금 맵을 숨기고 그 위에서 틂 (원작 0x553290 맵 불러오기와 같은 뜻 — 미션 1 · 10 · 28 · 29 클리어 장면 0x49b153 …). 걷기 · 몬스터 · 출구 없음.
#   맵 번호 = 원작 xml 번호(조립 프리팹 map_<번호>). 리메이크 maps.csv 에 없어도 됨(맵 일괄 조립 목록 game · stage 에 들어감).
STAGE_SCENES = [
    (26, 1953, '무대 = 원작 맵 1953(공식대전) — 루나 「지난번에 납치 당했을 때」 배우 자리 6/6 이 그 맵 xml 개체 옆 (리메이크 게임 맵 아님)'),
    (43, 906, '미션 10 클리어 장면 — 원작 0x49b234 가 맵 906 을 불러 틈 (리메이크 100906 은 길 없음)'),
    (150, 26, '미션 29 클리어 장면 — 원작 0x49b3cf 가 맵 26 을 불러 틈 (리메이크 게임 맵에 없음)'),
    (39, 90155, '퀘스트 191 수락 장면 — 배우 자리(원작 x 71~89)가 90155 걷는 칸 (수락 맵 90155, 다른 곳(휴대폰 등)에서 받으면 불러옴)'),
    (141, 290229, '퀘스트 1240 완료 장면 — 루나 「성벽 서측2를 통해서 히말라야로」 · 배우 자리 = 290229(성벽서측1) 걷는 칸, 완료 NPC 맵 290242 걷는 칸 밖(0/11)'),
    (53, 110323, '#36 (12-02) 미션 11 클리어 장면 es52 다음 양호실 트위너 「마왕의 그림자」 — 배우 자리 (-11 -3) · (-9 -2) = 110323(의무실) 걷는 칸, 클리어는 110013 에서 나므로 불러옴'),
]
stage_rows = [{'scene': s, 'stage_map': m, 'basis': b} for s, m, b in STAGE_SCENES]

# ------------------------------------------------------------------ 4. 이벤트 장면 es*.xml / cam*.xml
ko_lines = {}
for r in load_csv(os.path.join(KOF, 'eventscene.csv')):
    if r.get('ko_text'):
        ko_lines[(int(r['id']), r['kind'])] = html.unescape(r['ko_text'])
e_table = {}
etab = read_text(os.path.join(CN, 'StringTable', 'e_string_table.xml'))
for m in re.finditer(r'<Id>(e_\d+)</Id>\s*<Korean>(.*?)</Korean>', etab, re.S):
    t = html.unescape(m.group(2)).strip()
    if t and '?' not in t[:3]:
        e_table[m.group(1)] = t

es_master = load_csv(os.path.join(MASTER, 'eventscene.csv'))
scenes, cams, actors, actions = [], [], [], []
ACT_HEAD = re.compile(r'\[BeginTime:([-\d.]+)\]\s*actor\s+(\d+)\s+(\w+)\s*(.*)$')
ACTOR_RE = re.compile(r'\[\s*(\d+)\]\s*(\w+)\s*(.*)$')
FRAME_RE = re.compile(r'<frame><time>([-\d.]+)</time><pos>([-\d.]+) ([-\d.]+) ([-\d.]+)</pos><rot>(-?\d+) (-?\d+) (-?\d+)</rot></frame>')


def model_name(prefix, folder, face, sid, aid, origin):
    """face → (모델 파일 이름, 판). 장면이 나온 판의 변환 모델을 먼저 (ID 충돌 규칙: 중국판 장면의 번호는 중국판 모델), 없으면 다른 판 + 참고.
    판 = KR(00.원본모델/glb) · CN(02.중국판원본모델/glb) · 빈 값(둘 다 없음 — 클라는 Error 로그 + 캡슐)"""
    name = '%s%05d' % (prefix, face)
    order = (('KR', KR), ('CN', CN)) if origin == 'KR' else (('CN', CN), ('KR', KR))
    for i, (src, base) in enumerate(order):
        if os.path.exists(os.path.join(os.path.dirname(base), 'glb', folder, name + '.glb')):
            if i > 0:
                notes.append(f'장면 {sid}({origin}) 배우 {aid}: 모델 {name} 이 {origin} 변환 모델에 없어 {src} 것을 씀')
            return name, src
    notes.append(f'장면 {sid} 배우 {aid}: 모델 {name}.glb 가 한국판·중국판 변환 모델에 없음')
    return name, ''


def num(s):
    try:
        return float(s)
    except ValueError:
        # 원작 오타 (예 "-0.28.000") — 원작 sscanf %f 처럼 앞쪽 숫자만 읽음
        m = re.match(r'-?(?:\d+(?:\.\d*)?|\.\d+)', s)
        if not m:
            raise
        notes.append(f'숫자 오타 "{s}" → 원작 %f 처럼 앞부분 {m.group(0)} 만 씀')
        return float(m.group(0))


def parse_action(sid, seq, t, actor, kind, rest, origin, txt_index):
    row = {'scene': sid, 'seq': seq, 'time': fnum(t), 'actor': actor, 'kind': kind, 'verb': '', 'text': '',
           'x': '', 'y': '', 'z': '', 'n1': '', 'n2': '', 'f1': ''}
    rest = rest.strip()

    def pos(xs, ys, zs):
        gx, gy, gz = g(num(xs), num(ys), num(zs))
        row['x'], row['y'], row['z'] = fnum(gx), fnum(gy), fnum(gz)

    if kind == 'TXT':
        if '[BeginTime' in rest:
            # 원작 오타: 닫는 태그 없이 다음 동작이 한 줄에 붙음 → 원작 sscanf 도 앞 동작만 읽음 (뒤 동작은 원작에서도 안 됨)
            notes.append(f'장면 {sid} 동작 {seq}: 한 줄에 붙은 뒤 동작 "{rest[rest.index("[BeginTime"):][:50]}" 은 원작처럼 버림')
            rest = rest[:rest.index('[BeginTime')]
        # 원작 %f 처럼 "seconds" 가 잘리거나 공백이 둘이어도 읽음
        m = re.match(r'show \[(.*?)\]\s+position at (\d+)\s+for\s+([-\d.]+)', rest)
        if not m:
            return None, f'TXT 형식: {rest}'
        raw = m.group(1)
        text = None
        if origin == 'CN':
            text = ko_lines.get((sid, 'line%03d' % txt_index))
            if text is None and raw.startswith('e_'):
                text = e_table.get(raw)
        else:
            text = html.unescape(raw)   # 한국판 원문의 &#47026; 같은 글자 참조
        if text is None:
            return None, f'대사 한국어 없음 ({raw})'
        row['verb'] = 'show'; row['text'] = text; row['n1'] = m.group(2); row['f1'] = fnum(num(m.group(3)))
        return row, None
    if kind == 'EFT':
        m = re.match(r'show \[(.*?)\] position at ([-\d.]+) ([-\d.]+) ([-\d.]+)', rest)
        if not m:
            return None, f'EFT 형식: {rest}'
        row['verb'] = 'show'; row['text'] = m.group(1); pos(m.group(2), m.group(3), m.group(4))
        return row, None
    if kind == 'SND':
        m = re.match(r'\[(.*?)\] vol ([-\d.]+)', rest)
        if not m:
            return None, f'SND 형식: {rest}'
        row['verb'] = 'play'; row['text'] = m.group(1); row['f1'] = fnum(num(m.group(2)))
        return row, None
    if kind == 'SKC':
        m = re.match(r'([-\d.]+)\s*:\s*([-\d.]+) ([-\d.]+) ([-\d.]+)', rest)
        if not m:
            return None, f'SKC 형식: {rest}'
        row['verb'] = 'shake'; row['f1'] = fnum(num(m.group(1)))
        row['x'], row['y'], row['z'] = fnum(num(m.group(2))), fnum(num(m.group(3))), fnum(num(m.group(4)))   # 흔들림 크기 (좌표 아님)
        return row, None
    if kind == 'MMOT':
        m = re.match(r'\[(.*?)\]', rest)
        if not m:
            return None, f'MMOT 형식: {rest}'
        row['verb'] = 'obj'; row['text'] = m.group(1)
        return row, None
    if kind in ('USR', 'MOB', 'NPC', 'CHA'):
        pats = [
            ('position', r'position at ([-\d.]+) ([-\d.]+) ([-\d.]+)', 'p3'),
            ('petpos', r'petpos at ([-\d.]+) ([-\d.]+) ([-\d.]+)', 'p3'),
            ('petrun', r'petrun to ([-\d.]+) ([-\d.]+) ([-\d.]+)', 'p3'),
            ('land', r'land on ([-\d.]+) ([-\d.]+) ([-\d.]+)', 'p3'),
            ('walk', r'walk to ([-\d.]+) ([-\d.]+) ([-\d.]+) speed ([-\d.]+)', 'p3f'),
            ('run', r'run to ([-\d.]+) ([-\d.]+) ([-\d.]+) direct (-?\d+) speed ([-\d.]+)', 'p3nf'),
            ('dodge', r'dodge to ([-\d.]+) ([-\d.]+) ([-\d.]+) speed ([-\d.]+)', 'p3f'),
            ('petrot', r'petrot(?: to)? (-?\d+)', 'n'),
            ('rotate', r'rotate (-?\d+)', 'n'),
            ('petmotion', r'petmotion (\S+)', 's'),
            ('motion', r'motion (\D\S*)(?: (-?\d+))?$', 'sn'),
            ('motion', r'motion (-?\d+)$', 'n'),
            ('attack', r'attack (-?\d+) use skill (-?\d+)', 'nn'),
            ('jump', r'jump twice (-?\d+)', 'n'),
            ('action', r'action (\S+)', 's'),
            ('ready', r'ready$', ''), ('attacked', r'attacked$', ''), ('ko', r'ko$', ''), ('fall', r'fall$', ''),
        ]
        for verb, pat, shape in pats:
            m = re.match(pat, rest)
            if not m:
                continue
            row['verb'] = verb
            gr = m.groups()
            if shape.startswith('p3'):
                pos(gr[0], gr[1], gr[2])
                if shape == 'p3f':
                    row['f1'] = fnum(num(gr[3]))
                elif shape == 'p3nf':
                    row['n1'] = gr[3]; row['f1'] = fnum(num(gr[4]))
            elif shape == 'n':
                row['n1'] = gr[0]
            elif shape == 'nn':
                row['n1'], row['n2'] = gr[0], gr[1]
            elif shape == 's':
                row['text'] = gr[0]
            elif shape == 'sn':
                row['text'] = gr[0]
                if gr[1] is not None:
                    row['n1'] = gr[1]
            return row, None
        return None, f'{kind} 동작 형식: {rest}'
    return None, f'모르는 종류 {kind}: {rest}'


for mr in es_master:
    if not mr['id'].isdigit():
        continue
    sid = int(mr['id'])
    origin = 'KR' if mr['source'] == '둘다' or mr['source'] == '한국판' else 'CN'
    base = KR if origin == 'KR' else CN
    es_path = os.path.join(base, 'EventScene', f'es{sid}.xml')
    if not os.path.exists(es_path):
        errors.append(f'장면 {sid}: {es_path} 없음')
        continue
    s = read_text(es_path)
    s1 = re.sub(r'>\s*<', '><', s)
    tm = re.search(r'<scenetime>([-\d.]+)</scenetime>', s1)
    cm = re.search(r'<camera>(.*?)</camera>', s1)
    title = re.search(r'<title>(.*?)</title>', s1, re.S)
    cam_file = cm.group(1).strip() if cm else ''
    nkeys = 0
    if cam_file:
        cp = os.path.join(base, 'EventScene', cam_file)
        if not os.path.exists(cp):
            errors.append(f'장면 {sid}: 카메라 {cam_file} 없음')
        else:
            for i, f in enumerate(FRAME_RE.findall(read_text(cp))):
                x, y, z = g(num(f[1]), num(f[2]), num(f[3]))
                cams.append({'scene': sid, 'seq': i, 'time': fnum(num(f[0])), 'x': fnum(x), 'y': fnum(y), 'z': fnum(z),
                             'pitch': f[4], 'yaw': f[5], 'roll': f[6]})
                nkeys += 1
    scenes.append({'scene': sid, 'origin': origin, 'scenetime': fnum(num(tm.group(1))) if tm else '0', 'camera_keys': nkeys,
                   'title': (title.group(1).strip() if title else '')})
    for am in re.finditer(r'<actor\d+>(.*?)</actor\d+>', s1):
        m = ACTOR_RE.match(am.group(1).strip())
        if not m:
            errors.append(f'장면 {sid}: 배우 줄 형식 {am.group(1)}')
            continue
        aid, kind, rest = int(m.group(1)), m.group(2), m.group(3).strip()
        row = {'scene': sid, 'actor': aid, 'kind': kind, 'face': '', 'flag': '', 'model': '', 'model_src': '', 'parts': '', 'arms': '', 'arms_src': origin}
        if kind == 'USRINFO':
            mm = re.match(r'face my character(?: (\d+))?', rest)
            row['flag'] = (mm.group(1) or '0') if mm else '0'
        elif kind in ('MOBINFO', 'NPCINFO', 'OBJINFO'):
            mm = re.match(r'face (\d+)', rest)
            face = int(mm.group(1)) if mm else 0
            row['face'] = face
            if kind == 'MOBINFO':
                # face = 원작 몹 모델 번호 (m%05d — es11 face 60 = 미션 4 몹 60 의 모델, master 에 없는 face 128 등도 모델 파일은 있음)
                row['model'], row['model_src'] = model_name('m', 'Mob', face, sid, aid, origin)
            elif kind == 'NPCINFO':
                # face = NPC 모델 번호 (npcface n%05d)
                row['model'], row['model_src'] = model_name('n', 'NPC', face, sid, aid, origin)
        elif kind == 'CHAINFO':
            mm = re.match(r'((?:-?\d+\s+){6})arms\s+(\d+)', rest + ' ')
            if mm:
                row['parts'] = ' '.join(mm.group(1).split()); row['arms'] = mm.group(2)
                # QA-SCENE 2026-11-29 (QA #29): 첫 칸 = 몸 모습 (중국판 exe — 같은 엔진, 근거 tools/data/gen_scene_cha_models.py 머리 주석)
                #   0x4f1ae1 +0x35 = (첫 칸 < 20000) → 남자(1)/여자(0) — flag 칸에 그대로 · 0x412800/0x413420 % 100000 > 30000 → NPC 모습 n%05d(% 10000)
                #   + 동작 nx%05d(0x412ec0) = 변환 모델 nx%05d.glb (gen_scene_cha_models.py) · 그 밖 0 아니면 Character/i%d.smd(옷 한 벌) + 동작 c10001/c20001
                #   · 0 = i0.smd 없음 → 몸 없음(es2 요괴병기만). 예전엔 해석 못 해 플레이어 남자 모델로 대체했음(QA #29 주인공 셋).
                a0 = int(row['parts'].split()[0]); a5 = a0 % 100000
                row['flag'] = 1 if a0 < 20000 else 0
                if a5 > 30000:
                    row['model'], row['model_src'] = model_name('nx', 'NPC', a5 % 10000, sid, aid, 'KR')
                    if not row['model_src']:
                        errors.append(f'장면 {sid} 배우 {aid}: CHAINFO {a0} = NPC 모습 nx{a5 % 10000:05d} 변환 모델 없음 → python -I tools/data/gen_scene_cha_models.py')
                elif a5 != 0:
                    row['model'], row['model_src'] = model_name('i', 'Character', a5, sid, aid, origin)
                    if not row['model_src']:
                        errors.append(f'장면 {sid} 배우 {aid}: CHAINFO {a0} = 옷 i{a5} 변환 모델 없음')
                ow = int(mm.group(2))
                if ow and ow != 88888:   # 88888 = 진화 장면의 "진화 결과" 자리 (EvolveScene 이 따로)
                    # 원작 요괴병기 번호 → 리메이크 ID (장면이 나온 판 먼저 — arm_assets.csv, ID 충돌 규칙)
                    rid = arm_remake.get((origin, ow)) or arm_remake.get(('CN' if origin == 'KR' else 'KR', ow))
                    if rid is None:
                        errors.append(f'장면 {sid} 배우 {aid}: CHAINFO arms {ow} 가 arm_assets.csv 에 없음')
                    else:
                        row['arms_remake'] = rid
            else:
                errors.append(f'장면 {sid}: CHAINFO 형식 {rest}')
        else:
            errors.append(f'장면 {sid}: 모르는 배우 종류 {kind}')
        actors.append(row)
    txt_i = 0
    for seq, am in enumerate(re.finditer(r'<action(\d+)>(.*?)</action\d+>', s1)):
        m = ACT_HEAD.match(am.group(2).strip())
        if not m:
            errors.append(f'장면 {sid} 동작 {am.group(1)}: 머리 형식 {am.group(2)[:60]}')
            continue
        t, actor, kind, rest = float(m.group(1)), int(m.group(2)), m.group(3), m.group(4)
        row, err = parse_action(sid, seq, t, actor, kind, rest, origin, txt_i)
        if kind == 'TXT':
            txt_i += 1
        if err:
            (errors if origin == 'KR' else notes).append(f'장면 {sid} 동작 {am.group(1)} ({origin}): {err}')
            continue
        actions.append(row)

# ------------------------------------------------------------------ 5. guide.xml (미션 안내 화살표)
guide = []
for src, base in (('KR', KR), ('CN', CN)):
    gtext = read_text(os.path.join(base, 'Quest', 'guide.xml'))
    seen_maps = {r['map'] for r in guide}
    for mm in re.finditer(r'<map\s+num="(\d+)"\s*>(.*?)</map>', gtext, re.S):
        mp = int(mm.group(1))
        if src == 'CN' and mp in seen_maps:
            continue
        for qm in re.finditer(r'<quest\s+([^>]*?)/>', mm.group(2)):
            a = dict(ATTR_RE.findall(qm.group(1)))
            rv = [num(v) for v in a.get('range', '').split()]
            if len(rv) not in (4, 6):
                notes.append(f'guide {src} 맵 {mp} 퀘스트 {a.get("inum")}: range 값 {len(rv)}개 ({a.get("range")}) → 앞 4개만 씀 (원작 형식 4·6)')
            x0, x1, z0, z1 = rv[0], rv[1], rv[2], rv[3]
            q = int(a['inum'])
            if not a.get('dir', '').strip().isdigit():
                # 원작 atoi → 0 → 화살표 그림 없음 (0x72a0dd: 방향 0 이면 안 그림)
                notes.append(f'guide {src} 맵 {mp} 퀘스트 {q}: dir="{a.get("dir")}" 빈 값 → 원작도 화살표 없음, 뺌')
                continue
            row = {'map': mp, 'quest': q if src == 'KR' else cn_quest(q), 'state': int(a['condition']), 'dir': int(a['dir']),
                   # 게임 좌표: x' = −x, z' = −z → 범위 뒤집힘
                   'x0': fnum(-x1), 'x1': fnum(-x0), 'z0': fnum(-z1), 'z1': fnum(-z0), 'y0': '', 'y1': '', 'origin': src}
            if len(rv) == 6:
                row['y0'], row['y1'] = fnum(rv[4]), fnum(rv[5])
            guide.append(row)


# ------------------------------------------------------------------ 쓰기
def write(name, header_lines, cols, rows):
    path = os.path.join(OUT, name)
    with open(path, 'w', encoding='utf-8', newline='') as f:
        for h in header_lines:
            f.write('# ' + h + '\n')
        w = csv.DictWriter(f, fieldnames=cols, lineterminator='\n')
        w.writeheader()
        for r in rows:
            w.writerow({c: r.get(c, '') for c in cols})
    print(f'  {name}: {len(rows)}줄')


COMMON = '근거 01.Rebuild/03.원작_동작_분석/27-이벤트장면_트리거_연출.md · tools/data/gen_quest_fx.py 로 만듦 — 손으로 고치지 말 것. 클라 표시 전용 (서버가 안 읽음, dataVersion 밖)'
print('[gen_quest_fx] 쓰기')
write('quest_fx_triggers.csv', [
    '퀘스트 조사(type 4) 연출 = 원작 Quest/trigger_cfg.xml (한국판 먼저, 한국판에 없는 퀘스트만 중국판). ' + COMMON,
    'phase ready = 조사 지점이 맵에 나타날 때 (서버가 지점을 보낼 때 0x5852d9 → 0x53cfa0) · success = 조사 성공 순간 (0x53f4e0 → 0x53f5e0)',
    'kind map: obj(맵 개체키, 0 = 그 조사 지점 code) · alpha(ARGB 정수, 1 = 개체 동작 OBJ_ON) / eff·snd: name · x y z(게임 좌표, snd 0 0 0 = 2D) / off: 조사 지점 강조 끄기',
    'shake: v1~v3 흔들림 크기 · time 초 / escene: index 장면 번호 (있으면 success 의 다른 연출 없음) / cam: keys "x y z 위아래 좌우 돌기 시각|…" (x y z = 캐릭터 발 기준 게임 좌표, 0 0 0 = 그 순간 카메라 자리, 각 0 0 0 = 그 순간 각, 각 단위 65536 = 360°)',
], ['quest', 'orig_quest', 'origin', 'phase', 'kind', 'name', 'obj', 'alpha', 'x', 'y', 'z', 'v1', 'v2', 'v3', 'time', 'index', 'keys'], trig_rows)
write('quest_fx_points.csv', [
    '조사 지점 (ready 의 obj 0 = 이 code, 지점이 있는 맵에서만 ready 적용). 위치 = 중국판 interface/list_maptriggerlist.xml (cm → 게임 좌표). ' + COMMON,
], ['quest', 'code', 'map', 'x', 'y', 'z'], points)
write('quest_fx_scenes.csv', [
    '퀘스트·미션 → 이벤트 장면 (원작 exe 하드코딩 표 + trigger_cfg escene). when accept = 수락 직후 · finish = 완료 직후 · mission = 미션 클리어 뒤(원작 클리어 보상 상자 창을 닫을 때 0x48b570 → 0x49b0e0, key = 미션 번호 — QA-FLOW 11-29 정정: 예전 "미션 입장"은 잘못 읽음. 같은 미션 줄이 여럿이면 둘째 줄부터 클리어 장면 다음에 차례로 — #36) · trigger = 조사 성공 · map = 그 맵에 들어오면 3초 입력 잠금 뒤(원작 맵 입장 줄 「4 0」 · 「7 3 N」, 0x5709c3) · bossclear = 그 방 보스 처치(미션 끝) 직후 결과 전에(0x5735b0, key = 맵 번호) · enter = 원작 서버가 보내던 장면(0x591dd5) — 그 방(key = 맵)에 처음 들어갈 때 캐릭터마다 한 번(같은 방에 여럿이면 들어올 때마다 번호 작은 것 하나, 표 tools/data/quest_fx_server_scenes.csv). ' + COMMON,
    'cond_quest: 0 = 조건 없음 · map 줄 = 그 퀘스트를 받았거나 끝냈으면 안 틈 · bossclear 줄 = 그 퀘스트가 진행 중일 때만 틈 (원작 = 안내 퀘스트 [0x88f400] 비교) · enter 줄 = 그 퀘스트를 받았거나 끝낸 뒤에만 틈',
], ['when', 'key', 'scene', 'source', 'cond_quest'], scene_links)
write('scene_stage_maps.csv', [
    '장면 전용 무대 맵 (QA-40): 이 장면은 장면 동안만 stage_map 프리팹 씬(Stage_<맵>)을 불러와 지금 맵을 숨기고 그 위에서 틂 — 지금 맵의 원래 번호(미션 방 % 10000)가 같으면 안 불러옴. ' + COMMON,
    '무대 씬이 빌드에 없으면(맵 일괄 조립 stage → 씬 만들기 전) Error 로그 + 지금 맵에서 틂 (몰래 빈 배경으로 대체하지 않음)',
], ['scene', 'stage_map', 'basis'], stage_rows)
write('event_scenes.csv', [
    '원작 이벤트 장면 EventScene/es<번호>.xml (master/eventscene.csv 177개: 한국판 152 = 출처 둘다, 중국판 전용 25). ' + COMMON,
    'scenetime 초 · camera_keys = cam<번호>.xml 키 수 (event_scene_cams.csv)',
], ['scene', 'origin', 'scenetime', 'camera_keys', 'title'], scenes)
write('event_scene_cams.csv', [
    '원작 cam<번호>.xml 경로 카메라 키 (게임 좌표 · 각 원작 단위 65536 = 360°, 보간 = OriginalPathCamera). ' + COMMON,
], ['scene', 'seq', 'time', 'x', 'y', 'z', 'pitch', 'yaw', 'roll'], cams)
write('event_scene_actors.csv', [
    '장면 배우. kind USRINFO = 내 캐릭터 복사(flag 원작 값 그대로, 뜻 미확인) · MOBINFO/NPCINFO face = 원작 모델 번호 → model(m/n%05d) · model_src = 변환 모델 판(KR/CN, 장면이 나온 판 먼저) · CHAINFO parts 6칸 = 원작 부위 칸(첫 칸 = 몸 모습: % 100000 > 30000 → NPC 모습 model nx%05d = n 메시 + nx 동작 · 그 밖 → 옷 i%d + 동작 c10001/c20001 · 0 → 몸 없음, flag = 원작 +0x35 남자 1/여자 0 — 중국판 exe 0x412800 · 0x412ec0 · 0x4f1ae1) + arms 원작 요괴병기 번호 → arms_remake 리메이크 ID (arm_assets.csv). ' + COMMON,
], ['scene', 'actor', 'kind', 'face', 'flag', 'model', 'model_src', 'parts', 'arms', 'arms_remake'], actors)
write('event_scene_actions.csv', [
    '장면 동작 (원작 action 줄을 나눈 것, 순서 = seq). x y z = 게임 좌표 (SKC 는 흔들림 크기) · n1 n2 정수 · f1 실수(TXT 표시 초 · SND 음량 · walk/run 속도 · SKC 시간). ' + COMMON,
    'TXT text = 한국어 대사 (원작 표기 그대로, %s = 내 이름), n1 = 대사 자리(position at). 중국판 전용 장면은 ko_final → 중국판 e_string_table 한국어 순.',
], ['scene', 'seq', 'time', 'actor', 'kind', 'verb', 'text', 'x', 'y', 'z', 'n1', 'n2', 'f1'], actions)
write('mission_guide.csv', [
    '미션 안내 화살표 = 원작 Quest/guide.xml (한국판, 한국판에 없는 맵만 중국판). 안내 대상 퀘스트 = quest · 안내 상태 = state 일 때 내 위치가 범위 안이면 arrow<dir>.png. ' + COMMON,
    '범위 = 게임 좌표 (원작 x0 x1 z0 z1 → −x1 −x0 −z1 −z0, 경계 제외 — 0x729fe8~), y0 y1 = 높이 조건(원작 range 6칸일 때만). dir 1 위 · 2 아래 · 3 왼쪽 · 4 오른쪽 (그림 확인)',
], ['map', 'quest', 'state', 'dir', 'x0', 'x1', 'z0', 'z1', 'y0', 'y1', 'origin'], guide)


# ------------------------------------------------------------------ 보스 처치 장면 방의 서버 알림 대상 검사 (#54, 12-03)
# 클라는 S2C_DungeonClear(원작 0x58a(0) 자리) 때 bossclear 장면을 틂 — 서버(GameWorld.Scene NoticeRoomBossDown)는 그 방 알림 대상
# (boss = 1 · Shared RoomBossNoticeRules.SceneActorMobs 장면 배우 몹)이 다 쓰러질 때만 보냄. 조립된 미션 방마다 대상이 배치돼 있는지 보고,
# boss = 1 이 없는 방은 장면 배우 몹(MOBINFO 모델 = 그 방 배치 몬스터 모델)을 계산해 Shared 표와 맞는지 확인 (다르면 오류).
def _rows(name):
    with open(os.path.join(OUT, name), encoding='utf-8') as f:
        return list(csv.DictReader(l for l in f if not l.startswith('#')))
_mons = {r['id']: r for r in _rows('monsters.csv')}
_spawns = _rows('spawns.csv')
_mission_rooms = {r['map_id'] for r in _rows('mission_maps.csv')}
_built = {r['id'] for r in _rows('maps.csv') if r['kind'] == 'dungeon'}
_rbn_path = os.path.join(ROOT, 'server', 'src', 'GhostX.Shared', 'Rules', 'RoomBossNoticeRules.cs')
_rbn = {int(m.group(1)): sorted(int(x) for x in re.findall(r'\d+', m.group(2)))
        for m in re.finditer(r'\{\s*(\d+)\s*,\s*new\[\]\s*\{([^}]*)\}\s*\}', open(_rbn_path, encoding='utf-8').read())}
# 원작 서버가 알림을 보낸 때를 몰라 아직 안 정한 방 (사용자 확정 대기 — 오류 대신 참고로): 방 → 이슈
BOSS_CLEAR_NOTICE_PENDING = {
    '10081915': 'GitHub #55 — es77 배우 몹이 다시 나옴 · 추천(퀘스트 365 달성 때)은 365 가 클리어 퀘스트 364 뒤라 12-03 「클리어한 미션 장면 생략」에 걸림 — 사용자 결정 대기',
}
# #55 (12-05): 퀘스트 달성 알림 방 = Shared RoomBossNoticeRules.QuestRooms ([방] = 퀘스트) — 그 퀘스트에 그 방 처치 목표(type 6)가 있어야 함
_rbq = {m.group(1): m.group(2) for m in re.finditer(r'\[(\d+)\]\s*=\s*(\d+)\s*,', open(_rbn_path, encoding='utf-8').read())}
_obj6 = {(r['quest'], r['code']) for r in _rows('quest_objectives.csv') if r['type'] == '6'}
_bc_ok = 0
for r in scene_links:
    if r['when'] != 'bossclear':
        continue
    mp, s = str(r['key']), r['scene']
    if mp in BOSS_CLEAR_NOTICE_PENDING:
        notes.append(f'보스 처치 장면 방 {mp} es{s}: 서버 알림 대상 미정 — {BOSS_CLEAR_NOTICE_PENDING[mp]}')
        continue
    if mp not in _mission_rooms or mp not in _built:
        notes.append(f'보스 처치 장면 방 {mp} es{s}: ' + ('미션 방이지만 조립 안 됨(원작 xml 없음)' if mp in _mission_rooms else '미션 방 아님') + ' — 서버 알림 검사 밖')
        continue
    here = [x for x in _spawns if x['map_id'] == mp]
    boss = sorted({int(x['monster_id']) for x in here if _mons.get(x['monster_id'], {}).get('boss') == '1'})
    models = {a['model'] for a in actors if str(a['scene']) == str(s) and a['kind'] == 'MOBINFO'}
    actor_mobs = sorted({int(x['monster_id']) for x in here if _mons.get(x['monster_id'], {}).get('model') in models})
    if mp in _rbq and not boss and not _rbn.get(int(mp)):
        if (_rbq[mp], mp) in _obj6:
            _bc_ok += 1
        else:
            errors.append(f'보스 처치 장면 방 {mp} es{s}: 퀘스트 달성 알림 표(RoomBossNoticeRules.QuestRooms) 퀘스트 {_rbq[mp]} 에 이 방 처치 목표(type 6)가 없음 (#55)')
        continue
    want = [] if boss else actor_mobs
    have = _rbn.get(int(mp), [])
    if want != have:
        errors.append(f'보스 처치 장면 방 {mp} es{s}: 서버 알림 대상 표(RoomBossNoticeRules.SceneActorMobs) = {have} 인데 데이터로는 {want} '
                      f'(boss = 1 {boss} · 장면 배우 몹 {actor_mobs}) — 표를 고칠 것 (#54)')
    elif not boss and not have:
        errors.append(f'보스 처치 장면 방 {mp} es{s}: boss = 1 도 장면 배우 몹도 없어 서버가 알림을 못 보냄 (#54)')
    else:
        _bc_ok += 1
print(f'[gen_quest_fx] 보스 처치 장면 방 서버 알림 대상: 조립된 미션 방 {_bc_ok}곳 정상 · 장면 배우 몹 표 {sorted(_rbn)}')

print(f'[gen_quest_fx] 트리거 {len(trig_rows)}줄 (퀘스트 {len({r["quest"] for r in trig_rows})}) · 조사 지점 {len(points)} · 장면 {len(scenes)} · 카메라 키 {len(cams)} · 배우 {len(actors)} · 동작 {len(actions)} · 안내 {len(guide)}')
if notes:
    print(f'[gen_quest_fx] 참고 {len(notes)}건:')
    for n in notes:
        print('   ', n)
if errors:
    print(f'[gen_quest_fx] 오류 {len(errors)}건:')
    for e in errors:
        print('   ', e)
    sys.exit(1)
