"""원작 미션 표 → data/missions.csv · data/mission_maps.csv.

사용 (리포 루트에서): python -I tools/data/gen_missions.py
입력 (원작은 읽기만):
  - 한국판 raw/interface/list_mission.xml (euc-kr) — 1차 45개 (본편 1~29 + 미궁 1001~1016). 겹치는 미션은 한국판 값이 이김
  - 중국판 raw/interface/list_mission.xml (utf-8) — 2차 = 중국판에만 있는 24개 (30~37 · 1030~1037 · 1201~1209).
      제목·설명·보상칭호는 l_ 문자열 번호 → ko_final/mission.csv (string_id) · ko_final/reputation.csv 의 한국어
  - master/map_minimap.csv — 미션 안 맵 (번호 ≥ 10000 이고 번호 // 10000 = 미션 번호, 22 문서 §3-3 규칙) 과 이름
  - master/map_xml.csv — 원작 맵 xml 이 있는지
  - data/map_routes.csv — 원작 출구 표지 (event = 출구 코드 % 1000 → tomap). 미션 안 방 연결 순서
  - 01.Rebuild/00.설계/미션별_적정_레벨.md §1 기준표 — cap_level (이슈 #16, 적정 레벨 최소값 · 없으면 level + 2)
      · rec_min · rec_max (이슈 #22, 적정 레벨 범위 · 없으면 level ~ level + 2)
출력:
  - data/missions.csv      id,title,phase,origin,start_map,level,limit_quest,start_quest,ok_quest,ok_map,
                           perfect_score,perfect_time,perfect_nodeath,png,need_items,rewards,reward_counts,reward_title,dlg,
                           mob_count,boss_count,cap_level,rec_min,rec_max
  - data/mission_maps.csv  mission_id,seq,map_id,name,xml,link,exits
근거: 01.Rebuild/03.원작_동작_분석/23-원작_UI_창.md §4 · 22-퀘스트_시스템.md §8 · 05-던전_입장_흐름.md · 30-미션_진행.md
"""
import csv, io, os, re
import xml.etree.ElementTree as ET
from collections import deque

HERE = os.path.dirname(os.path.abspath(__file__))
DEV = os.path.normpath(os.path.join(HERE, '..', '..'))
WS = os.path.normpath(os.path.join(DEV, '..', '..'))
KR_UI = os.path.join(WS, '02.Content', '00.Blender', '00.원본모델', 'raw', 'interface')
CN_UI = os.path.join(WS, '02.Content', '00.Blender', '02.중국판원본모델', 'raw', 'interface')
MASTER = os.path.join(WS, '02.Content', '02.중국판_컨텐츠', 'master')
KO_FINAL = os.path.join(WS, '02.Content', '02.중국판_컨텐츠', 'ko_final')
DATA = os.path.join(DEV, 'data')


def fail(msg):
    raise SystemExit('오류: ' + msg)


# 규칙 출구(① 접두 규칙)를 붙이지 않는 (미션 맵, event) — 원작은 route 가 없는 출구에서 안내도 이동도 하지 않음 (04 §7-1, 0x6ced10).
# 규칙 출구가 원작 NPC 대화 상자를 덮어 D 가 대화 대신 출구로 가는 곳만 원작대로 뺌 (tools/maps/npc_talk_check.py 로 전수 검사):
#  - 150190 극장복도 191 → 150191: 트위너(150012, −21, 0, −16.77)가 출구 칸 2191 안 — 322 보고 · 323 · 326 수락 불가 (GitHub #52, 12-03).
#    맞은편 150191 → 150190 (event 190)도 원작 route 가 없는 규칙 출구라 같이 뺌 — 하나만 빼면 150191 에서 150190 으로 먼저 들어가 320(히파히파@150191)
#    · 블루 오션 쪽으로 못 돌아오는 한쪽 길이 생김. 원작 미션 15 길 = 150191 → 150192 → 150193 → 151193 → (유클라이 처치 흐름 이동) 150190 → 150196 · 150201
RULE_EXIT_DROP = {
    (150190, 191): '#52 트위너 대화 상자',
    (150191, 190): '#52 맞은편 규칙 출구 (한쪽 길 막기)',
    # F-04 (게시판 #82, 12-05): 120171 한강다리1 비샤포(120016, −1, 0, 12)가 원작 route 없는 출구 1170 칸(x −2 ~ 0 · z −17 ~ 15) 안 —
    #   D 가 대화 대신 120170 강변공원으로 감 (252 보고 · 253 수락 · 257 보고 · 258 수락)
    (120171, 170): 'F-04 비샤포 대화 상자',
}


def load_xml(path, enc):
    t = open(path, 'rb').read().decode(enc, 'strict')
    return ET.fromstring(re.sub(r'<\?xml[^>]*\?>', '', t, count=1))


def nl(s):
    s = (s or '').replace('\r\n', '\n').replace('\r', '\n').strip('\n')
    return '[nl]'.join(line.strip() for line in s.split('\n')).strip()


def read_csv(path):
    with open(path, encoding='utf-8-sig', newline='') as f:
        return list(csv.DictReader(line for line in f if not line.startswith('#')))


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


def ko_strings():
    """l_ 문자열 번호 → 한국어 (ko_final 의 mission · reputation)"""
    out = {}
    for fn in ('mission.csv', 'reputation.csv'):
        p = os.path.join(KO_FINAL, fn)
        if not os.path.exists(p):
            continue
        for r in read_csv(p):
            sid = (r.get('string_id') or '').strip()
            ko = (r.get('ko_text') or '').strip()
            if sid and ko and sid not in out:
                out[sid] = ko
    return out


def items_field(m, prefix, n):
    """원작 item_/rewardItem_ 칸 → '번호 옵션…' 원문 목록 (0 은 뺌). 옵션 숫자 뜻은 23 문서 §8 미확인"""
    vals = []
    for i in range(1, n + 1):
        v = (m.findtext(f'{prefix}{i}') or '').strip()
        if not v or v.split()[0] == '0':
            continue
        vals.append(' '.join(v.split()))
    return ';'.join(vals)


def mission_row(m, phase, origin, ko):
    g = lambda k: (m.findtext(k) or '').strip()

    def text(v):
        if re.fullmatch(r'l_\d+', v):
            if v not in ko:
                fail(f'미션 {g("key")}: 문자열 {v} 의 한국어가 ko_final 에 없음')
            return ko[v]
        return v

    key = int(g('key'))
    pc = g('perfectclear').split()
    if len(pc) != 3:
        fail(f'미션 {key}: perfectclear "{g("perfectclear")}" 는 "점수 초 노데쓰" 3칸이어야 함')
    png = ' '.join(g('png').split())
    cnt = ' '.join(g('rewardCnt').split())
    return [key, nl(text(g('title'))), phase, origin, int(g('map')), int(g('level')), int(g('limit')),
            int(g('startquest')), int(g('okquest')), int(g('okmap')), int(pc[0]), int(pc[1]), int(pc[2]), png,
            items_field(m, 'item_', 3), items_field(m, 'rewardItem_', 3), cnt, nl(text(g('rewardtitle'))), nl(text(g('dlg')))]


def mob_counts():
    """미션 몬스터 수 · 보스 수 = 원작 배치표 list_mapmoblist(중국판 — 한국판 클라엔 없음, 같은 엔진) 의 미션 맵(맵 // 10000 = 미션) 줄 합.
    보스 = list_mob boss="1" (한국판 먼저, 없으면 중국판). 미션 점수 처치율 · 보스율 · 기준 시간(perfect_time 없을 때) 분모 (09-결정_적용_수치.md M1)"""
    boss = {}
    for path, enc in ((os.path.join(CN_UI, 'list_mob.xml'), 'utf-8'), (os.path.join(KR_UI, 'list_mob.xml'), 'cp949')):
        t = open(path, 'rb').read().decode(enc, 'replace')
        for m in re.finditer(r'<mob ([^>]*)/?>', t):
            a = dict(re.findall(r'(\w+)="([^"]*)"', m.group(1)))
            if 'id' in a:
                boss[int(a['id'])] = a.get('boss') == '1'   # 한국판을 나중에 읽어 겹치면 한국판 값
    t = open(os.path.join(CN_UI, 'list_mapmoblist.xml'), 'rb').read().decode('utf-8', 'strict')
    mobs, bosses = {}, {}
    for mp, key in re.findall(r'<id map="(\d+)"[^>]*?mobkey="(\d+)"', t):
        mp, key = int(mp), int(key)
        if mp < 10000:
            continue
        k = mp // 10000
        mobs[k] = mobs.get(k, 0) + 1
        if boss.get(key, False):
            bosses[k] = bosses.get(k, 0) + 1
    return mobs, bosses


def missions():
    ko = ko_strings()
    kr = load_xml(os.path.join(KR_UI, 'list_mission.xml'), 'cp949')
    cn = load_xml(os.path.join(CN_UI, 'list_mission.xml'), 'utf-8')
    rows, keys = [], set()
    for m in kr:
        r = mission_row(m, 1, 'KR', ko)
        if r[0] in keys:
            fail(f'한국판 미션 {r[0]} 중복')
        keys.add(r[0])
        rows.append(r)
    for m in cn:
        key = int(m.findtext('key'))
        if key in keys:
            continue   # 한국판 값이 이김
        r = mission_row(m, 2, 'CN', ko)
        keys.add(key)
        rows.append(r)
    rows.sort(key=lambda r: (r[2], r[0]))
    mobs, bosses = mob_counts()
    caps = cap_table()
    for r in rows:
        r.extend([mobs.get(r[0], 0), bosses.get(r[0], 0), cap_level(r, caps), *rec_range(r, caps)])
    return rows


# 이슈 #16 (사용자 결정 2026-12-02): 미션 안 능력치 제한 기준 레벨 cap_level
#   = 01.Rebuild/00.설계/미션별_적정_레벨.md §1 기준표의 「적정 레벨」 최소값 (미션 3 「8~10」 → 8 · 미션 22 「40 이상」 → 40)
#   · 표에 없는 미션 · 미궁 = 진입 레벨(level) + 2. 원작에 없는 사용자 지정 기능 — 서버 MissionLevelCapRules (Shared)
CAP_DOC = os.path.join(WS, '01.Rebuild', '00.설계', '미션별_적정_레벨.md')
CAP_DEFAULT_PLUS = 2


def cap_table():
    """미션별_적정_레벨.md §1 기준표 → {미션 번호: (이름, 진입 레벨, 적정 최소)}. 표가 없거나 줄을 못 읽으면 멈춤 (몰래 기본값으로 대체 금지)"""
    if not os.path.exists(CAP_DOC):
        fail(f'적정 레벨 기준표 문서가 없음: {CAP_DOC}')
    out, inside = {}, False
    for line in open(CAP_DOC, encoding='utf-8-sig'):
        if line.startswith('## '):
            inside = line.startswith('## 1.')
            continue
        if not inside or not line.startswith('|'):
            continue
        cells = [c.strip() for c in line.strip().strip('|').split('|')]
        if len(cells) < 4 or not cells[0].isdigit():
            continue   # 머리줄 · 구분줄 · 프롤로그(튜토리얼, 미션 아님)
        m = re.fullmatch(r'(\d+)\s*(?:~\s*(\d+)|(이상))?', cells[3])
        if not m or not cells[2].isdigit():
            fail(f'적정 레벨 기준표 미션 {cells[0]}: 진입 "{cells[2]}" · 적정 "{cells[3]}" 를 숫자로 못 읽음 ("a~b" · "a 이상" · "a")')
        lo = int(m.group(1))
        hi = int(m.group(2)) if m.group(2) else 0 if m.group(3) else lo   # 0 = 상한 없음 ("40 이상")
        if hi and hi < lo:
            fail(f'적정 레벨 기준표 미션 {cells[0]}: 적정 "{cells[3]}" 상한이 하한보다 작음')
        out[int(cells[0])] = (cells[1], int(cells[2]), lo, hi)
    if not out:
        fail(f'적정 레벨 기준표(§1)를 {CAP_DOC} 에서 못 찾음')
    return out


def cap_level(r, caps):
    """r = missions.csv 한 줄 (id, title, phase, origin, start_map, level, …). 표에 있으면 적정 최소, 없으면 level + 2.
    표의 이름 · 진입 레벨이 missions.csv 와 다르면 멈춤 (다른 미션 값을 잘못 붙이지 않게)"""
    key, title, level = r[0], r[1], r[5]
    if key not in caps:
        return level + CAP_DEFAULT_PLUS
    name, entry, lo, _ = caps[key]
    if name != title or entry != level:
        fail(f'적정 레벨 기준표 미션 {key} 「{name}」 진입 {entry} ≠ missions.csv 「{title}」 level {level}')
    if lo < level:
        fail(f'적정 레벨 기준표 미션 {key}: 적정 최소 {lo} < 진입 레벨 {level}')
    return lo


def rec_range(r, caps):
    """이슈 #22 (사용자 요청 2026-12-02): 시티맵 열린 미션 권장 레벨 = 기준표 「적정 레벨」 범위 (rec_min, rec_max — rec_max 0 = 상한 없음 「이상」).
    표에 없는 미션 · 미궁 = 진입 레벨 ~ 진입 + 2 (#16 cap 규칙과 같은 기준). 이름 · 진입 대조는 cap_level 이 이미 함"""
    key, level = r[0], r[5]
    if key not in caps:
        return [level, level + CAP_DEFAULT_PLUS]
    _, _, lo, hi = caps[key]
    return [lo, hi]


def mission_maps(rows):
    names, xml, mname = {}, {}, {}
    for r in read_csv(os.path.join(MASTER, 'map_minimap.csv')):
        names[int(r['id'])] = r['ko_name']
        mname[int(r['id'])] = (r.get('mission_name') or '').strip()
    for r in read_csv(os.path.join(MASTER, 'map_xml.csv')):
        xml[int(r['map_id'])] = r['model_available']
    routes = {}
    for r in read_csv(os.path.join(DATA, 'map_routes.csv')):
        routes.setdefault(int(r['map']), []).append((int(r['event']), int(r['tomap'])))
    mission_keys = {r[0] for r in rows}

    def owner(mid):
        return mid // 10000 if mid >= 10000 and mid // 10000 in mission_keys else 0

    members = {k: set() for k in mission_keys}
    for mid in list(names) + list(routes):
        if owner(mid):
            members[owner(mid)].add(mid)
    for frm, lst in routes.items():
        for _, to in lst:
            if owner(to):
                members[owner(to)].add(to)
    # 4자리 미션 보스 맵 (C2 2026-11-29): 원작 미션 출구가 번호 규칙 밖 맵으로 이어짐 — 40143#142 → 1007 야외공연장(뮈르) · 51103#107 → 1002(험비) ·
    # 60103#109 → 1011 · 60110#111 → 1003 · 20137#157 → 1009 · 30174#175 → 1010 · 80104/80109 → 1004/1014 … (원작 배치표 list_mapmoblist 에 보스가 그 맵에 있음).
    # 그 미션 맵의 출구 목적지이고 master map_minimap mission_name 이 "MISSION N" 인 4자리 맵 = 미션 N 의 맵 (출구로 닿지 않는 1106 중국판 창고 등은 뺌)
    for frm, lst in routes.items():
        k = owner(frm)
        for _, to in lst:
            if k and to < 10000 and mname.get(to, '').replace(' ', '') == f'MISSION{k}':
                members[k].add(to)
    seen = {}
    for k, ms in members.items():
        for mid in ms:
            if mid in seen and seen[mid] != k:
                fail(f'맵 {mid} 이 미션 {seen[mid]} · {k} 두 곳에 속함')
            seen[mid] = k

    out = []
    for r in rows:
        key, start = r[0], r[4]
        if owner(start) != key:
            fail(f'미션 {key}: 시작 맵 {start} 이 미션 번호 규칙(맵 // 10000 = 미션)에 안 맞음')
        ms = members[key] | {start}

        def order_of(exits_of):
            order, link = [], {}

            def walk(first, how):
                # first 부터 출구를 따라 닿는 맵을 순서대로 (너비 우선, event 순)
                link[first] = how
                order.append(first)
                q = deque([first])
                while q:
                    cur = q.popleft()
                    for ev, to in sorted(exits_of(cur).items()):
                        if to in ms and to not in link:
                            link[to] = f'{cur}#{ev}'
                            order.append(to)
                            q.append(to)

            walk(start, '시작')
            for mid in sorted(ms, key=lambda x: (x < 10000, x)):   # 4자리 보스 맵은 뒤로 — 그 앞 방(출구가 있는 방)에서 따라가 닿게
                if mid not in link:
                    walk(mid, '연결 없음')   # 출구로 앞 방과 이어지지 않는 방 — 거기서부터 다시 따라감 (그 방으로 가는 길 = 퀘스트 흐름 이동, mission_flow)
            return order, link

        route_ex = {mid: {ev: to for ev, to in routes.get(mid, [])} for mid in ms}
        rule_ex = {mid: {} for mid in ms}
        # ① 본편 미션: route 없는 출구 = 미션×10000 + 원래 맵 접두 규칙 (메인 결정 1, 2026-11-29 · C2-미션_출구_방이어가기.md §1)
        for mid in ms:
            if key >= 1000:
                break
            for code in xml_exit_codes(mid):
                ev = code % 1000
                if ev in route_ex[mid] or code >= 4000:
                    continue   # 원작 route 우선 · 시티맵(4000+) 출구는 미션 안 방 이동이 아님
                if (mid, ev) in RULE_EXIT_DROP:
                    continue   # 원작처럼 route 없는 출구 = 안내 · 이동 없음 (아래 표)
                to = prefix_target(key, mid, code, ms)
                if to:
                    rule_ex[mid][ev] = to
        all_ex = lambda m: {**route_ex[m], **rule_ex[m]}
        order, link = order_of(all_ex)
        # ② 미궁(1001~): route 없는 문 = seq 다음 방 (MAPUI 2026-11-28 10010002 문 2001 → 10010003 — 서버 · 클라 판정을 데이터로 옮김, 추정)
        if key >= 1000:
            for i, mid in enumerate(order):
                for code in xml_exit_codes(mid):
                    ev = code % 1000
                    if ev in route_ex[mid] or code >= 4000 or i + 1 >= len(order):
                        continue
                    rule_ex[mid][ev] = order[i + 1]
            order2, link = order_of(all_ex)
            order = sorted(order2, key=order.index)   # seq 는 첫 순서 그대로 (seq 다음 방 규칙의 기준), link 만 새로
        for i, mid in enumerate(order, 1):
            ex = ';'.join(f'{ev}:{to}' for ev, to in sorted(all_ex(mid).items()))
            rule = ';'.join(str(ev) for ev in sorted(rule_ex[mid]))
            # xml 유무는 원작 맵 xml 번호(미션 맵 번호 그대로 또는 미션 번호를 뗀 원래 맵)로 확인
            x = xml.get(mid) or xml.get(mid % 10000) or 'N'
            out.append([key, i, mid, names.get(mid, ''), x, link[mid], ex, rule])
    return out


_xml_codes = {}


def xml_exit_codes(mid):
    """원작 맵 xml 의 출구 코드(rangelist 코드 ≠ 0). xml = tools/maps/map_source.find_map_xml (판 예외 → 자기 xml → id%1000, 원작 exe 0x553290)"""
    if mid not in _xml_codes:
        import sys
        sys.path.insert(0, os.path.join(DEV, 'tools', 'maps'))
        from map_source import find_map_xml
        dirs = [os.path.join(WS, '02.Content', '00.Blender', p, 'raw', 'Map') for p in ('00.원본모델', '02.중국판원본모델')]
        p = find_map_xml(mid, dirs)
        codes = set()
        if p:
            t = open(p, 'rb').read().decode('cp949', 'replace')
            sec = re.search(r'<rangelist>(.*?)</rangelist>', t, re.S)
            codes = {int(c) for c in re.findall(r'<object>\s*(-?\d+)\s*:', sec.group(1) if sec else '')} - {0}
        _xml_codes[mid] = sorted(codes)
    return _xml_codes[mid]


def prefix_target(key, mid, code, ms):
    """route 없는 출구 코드 → 같은 미션의 방 (원작 출구 코드 4000/2000/1000 + 원래 맵을 미션 맵 번호로 해석).
    후보 순서: 지금 방과 같은 접두(복제 번호 포함, 241220 의 2223 → 241223) → 미션×10000 + 원래 맵 → 복제 번호 1~9. 미션 맵이 아니면 0 (출구 막힘)"""
    base = code - 4000 if code >= 4000 else code - 2000 if code >= 2000 else code - 1000 if code >= 1000 else code
    for to in [mid // 1000 * 1000 + base, key * 10000 + base] + [key * 10000 + j * 1000 + base for j in range(1, 10)]:
        if to in ms and to != mid:
            return to
    return 0


def main():
    rows = missions()
    write('missions.csv', [
        '미션 (원작 list_mission.xml). tools/data/gen_missions.py 로 만듦 — 손으로 고치지 말 것. 근거 01.Rebuild/03.원작_동작_분석/30-미션_진행.md · 23-원작_UI_창.md §4-1',
        'phase 1 = 1차(한국판 45: 본편 1~29 + 미궁 1001~1016, 겹치면 한국판 값) · 2 = 2차(중국판에만 있는 24, 글은 ko_final 한국어) · origin = 원작 출처 판',
        'start_map = 원작 map (미션×10000 + 원래 맵) · level = 권장 레벨("Lv. %d") · limit_quest = 원작 limit (늘 start_quest − 1, 입장 조건 퀘스트 — 추정) · ok_quest = 클리어 퀘스트',
        'ok_map = 클리어 뒤 돌아갈 맵 · perfect_score/time/nodeath = 원작 perfectclear "점수 초 노데쓰" (0 = 그 조건 없음) · png = m_missionPic 그림 "시트 열 행"',
        'need_items = 입장 필요 아이템(원작 item_1~3, 0 뺌) · rewards = PERFECT CLEAR 보상(원작 rewardItem_1~3 "번호 옵션…" 원문, ";" 구분) · reward_counts = 원작 rewardCnt (칸별 개수, 빈 값 = 1)',
        'reward_title = 보상칭호 · dlg = 미션 설명 ([nl] = 줄바꿈)',
        'mob_count · boss_count = 원작 배치표 list_mapmoblist(중국판) 미션 맵 몬스터 · 보스 줄 수 — 미션 점수 처치율 · 보스율 분모 (09-결정_적용_수치.md M1)',
        'cap_level = 미션 안 능력치 제한 기준 레벨 (이슈 #16 사용자 결정 12-02, 원작에 없음) — 01.Rebuild/00.설계/미션별_적정_레벨.md §1 적정 레벨 최소값, 표에 없는 미션 · 미궁 = level + 2',
        'rec_min · rec_max = 시티맵 열린 미션 권장 레벨 안내 (이슈 #22 사용자 요청 12-02, 원작에 없음) — 같은 표 적정 레벨 범위 (rec_max 0 = 상한 없음 「이상」), 표에 없으면 level ~ level + 2',
    ], ['id', 'title', 'phase', 'origin', 'start_map', 'level', 'limit_quest', 'start_quest', 'ok_quest', 'ok_map',
        'perfect_score', 'perfect_time', 'perfect_nodeath', 'png', 'need_items', 'rewards', 'reward_counts', 'reward_title', 'dlg',
        'mob_count', 'boss_count', 'cap_level', 'rec_min', 'rec_max'], rows)
    maps = mission_maps(rows)
    write('mission_maps.csv', [
        '미션 안 맵(방) 순서. tools/data/gen_missions.py 로 만듦 — 손으로 고치지 말 것. 근거 01.Rebuild/03.원작_동작_분석/30-미션_진행.md §2',
        '미션 안 맵 = 번호 ≥ 10000 이고 번호 // 10000 = 미션 번호 (master/map_minimap.csv + 출구 목적지). seq 1 = 원작 시작 맵, 다음은 출구 표지(data/map_routes.csv)를 따라 닿는 순서',
        '+ 4자리 미션 보스 맵 = 그 미션 맵의 출구 목적지이고 master mission_name "MISSION N" (1007 야외공연장 = 미션 4 등 — 원작 보스가 있는 맵). 서버 · 클라는 이 표로 맵 → 미션을 찾음 (GameData.MissionOfMap)',
        'link = 이 맵에 들어오는 출구 "맵#event" (시작 = 원작 시작 맵, 연결 없음 = 원작 표지로 닿지 않음 — 미궁은 방을 이어 붙이는 구조라 표지가 끊김, 05 문서 §2)',
        'exits = 이 맵의 출구 "event:목적지 맵;…" (event = 출구 코드 % 1000) · xml = 원작 맵 xml·모델 있음(Y/부분/N, master/map_xml.csv). 게임에서 들어갈 수 있는지는 data/maps.csv(조립된 맵)가 정함',
        'rule_exits = exits 중 원작 route 가 없어 규칙으로 정한 event (본편 = 미션×10000 + 원래 맵 접두 규칙 · 미궁 = seq 다음 방). 근거 01.Rebuild/03.원작_동작_분석/C2-미션_출구_방이어가기.md',
    ], ['mission_id', 'seq', 'map_id', 'name', 'xml', 'link', 'exits', 'rule_exits'], maps)
    check_npc_exits()


def check_npc_exits():
    """#52 재발 막기: 출구 때문에 D 로 대화할 자리가 0 인 1차 NPC 가 있으면 오류로 알림 (tools/maps/npc_talk_check.py 데이터만 계산 — 콜라이더는 안 봄).
    생성은 그대로 끝내고(다른 표와 같이 쓰는 생성기라 멈추지 않음) 줄마다 「오류:」 — 고칠 곳은 RULE_EXIT_DROP 또는 원작 자리 확인"""
    import sys
    sys.path.insert(0, os.path.join(DEV, 'tools', 'maps'))
    import npc_talk_check as nt
    bad = [r for r in nt.check() if r[6] == '' and r[3] > 0 and r[3] == r[4]]
    for where, n, codes, talk, blocked, _, _ in bad:
        print(f'오류: {where} 맵 {n["map"]} NPC {n["id"]} {n["name"]} — 대화 상자 {talk} 점이 모두 출구 {codes} 칸 안(D = 출구). RULE_EXIT_DROP 에 넣을지 확인 (#52)')
    print(f'NPC 대화 상자 · 출구 겹침 검사: 출구 때문에 대화 못 하는 NPC {len(bad)} 명')


if __name__ == '__main__':
    main()
