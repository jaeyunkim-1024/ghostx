"""메인스토리 · 일반 미션 구분 판정표 → 01.Rebuild/00.설계/10-메인스토리_미션_구분.md (STORY, 사용자 결정 2026-11-29)

사용 (리포 루트에서): python -I -X utf8 tools/docs/gen_story_doc.py
입력: data/quests.csv 의 story 열 (tools/data/gen_quests.py 가 STORY_* 규칙으로 만듦) · data/missions.csv
판정 규칙과 근거 글은 gen_quests.py 의 story_why 를 그대로 씀 (규칙은 한 곳).
장(章) 묶음 = 02.Content/01.Senario/02-메인스토리_및_캐릭터_설정집.md 의 에피소드 → 미션 대응 (퀘스트 구성 메모).
"""
import csv, heapq, io, os, sys

HERE = os.path.dirname(os.path.abspath(__file__))
DEV = os.path.normpath(os.path.join(HERE, '..', '..'))
WS = os.path.normpath(os.path.join(DEV, '..', '..'))
OUT = os.path.join(WS, '01.Rebuild', '00.설계', '10-메인스토리_미션_구분.md')
sys.path.insert(0, os.path.join(DEV, 'tools', 'data'))
import gen_quests as GQ  # noqa: E402  (STORY_DOC · STORY_LIMIT_SKIP · story_why)

# (장 키, 장 제목, 미션 번호 순서) — 시나리오 문서 §3 의 퀘스트 구성 메모 그대로
CH1 = [
    ('1부 서장', '1부 서장. 통제구역의 칼', [1, 1003]),
    ('1-1', '1-1. 가출한 아이들', [2, 3, 1001]),
    ('1-2', '1-2. 공원의 노래', [4, 5, 1002]),
    ('1-3', '1-3. 지옥철도 999', [6, 7, 8]),
    ('1-4', '1-4. 또 다른 만월', [9, 10, 1004]),
    ('1-5', '1-5. 남의 꿈, 훔친 그림자', [11, 12, 1005]),
    ('1-6', '1-6. GX크루저와 은막', [13, 14, 15, 1006, 1009, 1010]),
    ('1-7', '1-7. 안녕, 루나', [1007, 1008, 16, 17, 18, 1011, 1012, 1013]),
    ('1-8', '1-8. 셰랍의 딸', [19, 20]),
    ('1-9', '1-9. 서울이 불탄 날', [21, 22, 23, 1014, 1015]),
    ('1-10', '1-10. 꿈을 먹는 가오리', [24, 25, 26, 27, 1016]),
    ('1부 종장', '1부 종장. 백색의 고요, 파괴신', [28, 29]),
]
CH2 = [
    ('1부 미궁(2차)', '1부 이벤트 미궁 (중국판 미궁 1201~1209 — 시나리오 1-1~1-5 에 흡수)', [1201, 1202, 1203, 1204, 1205, 1206, 1208, 1209]),
    ('2부 서장', '2부 서장. 책이 부른다', []),
    ('2-1', '2-1. 외지인을 반기지 않는 마을', [30, 1030]),
    ('2-2', '2-2. 보름달의 노래', [31, 1031]),
    ('2-3', '2-3. 10년 전의 일', [32, 1032]),
    ('2-4', '2-4. 샘 아래의 석실', [33, 34, 1033]),
    ('2-5', '2-5. 피 흘린 길', [35, 1034, 1035]),
    ('2-6', '2-6. 퀴샤크의 기억', [36]),
    ('2-7', '2-7. 아득한 꿈의 도시', [37, 1036, 1037]),
]
DOC_GENERAL = {16: '시나리오 문서가 "기본 부탁 일반퀘"로 적음', 34: '시나리오 문서가 "기본 부탁 일반퀘"로 적음',
               36: '시나리오 문서가 "기본 부탁 일반퀘"로 적음', 37: '시나리오 문서가 "기본 부탁 일반퀘"로 적음',
               53: '시나리오 문서가 "기본 부탁 일반퀘"로 적음', 1954: '시나리오 문서는 대사만 빌림 〔변경〕'}


def rd(path):
    with open(path, encoding='utf-8') as f:
        lines = [l for l in f if l.strip() and not l.lstrip().startswith('#')]
    return list(csv.DictReader(io.StringIO(''.join(lines))))


class QQ:
    pass


def esc(s):
    return (s or '').replace('|', '\\|')


def main():
    Q = {}
    for r in rd(os.path.join(DEV, 'data', 'quests.csv')):
        q = QQ()
        q.id, q.mission, q.mission_main = int(r['id']), int(r['mission']), int(r['mission_main'])
        q.phase, q.title, q.lv = int(r['phase']), r['title'], int(r['req_level'])
        q.req, q.pro, q.link = int(r['req_quest']), int(r['pro_quest']), int(r['link_quest'])
        q.field, q.rep, q.special, q.story = int(r['field_mission']), int(r['repeatable']), int(r['special']), int(r['story'])
        q.field_mission = q.field
        Q[q.id] = q
    M = {int(m['id']): m for m in rd(os.path.join(DEV, 'data', 'missions.csv'))}
    limits = GQ.load_mission_limits()
    seq_totals = GQ.mission_seq_totals(Q.values())
    for q in Q.values():
        s, why = GQ.story_why(q, limits, seq_totals)
        if s != q.story:
            raise SystemExit(f'quests.csv story 열이 규칙과 다름: 퀘스트 {q.id} — gen_quests.py 를 다시 돌릴 것')
        q.why = why
        # ①-2 미션 차례 갈래: missioncode 0 이지만 그 미션 줄기에 묶어 보여 줌
        sm = GQ.STORY_SEQ.search(q.title)
        q.branch_m = q.field if (q.story and not q.mission and sm and q.field
                                 and int(sm.group(2)) in seq_totals.get(q.field, ())) else 0

    # 메인스토리 앞 퀘스트 = req/pro 를 따라 거슬러 처음 만나는 메인스토리
    def story_pred(q):
        seen = set()
        cur = q
        while True:
            p = cur.req or cur.pro
            if not p or p not in Q or p in seen:
                return 0
            seen.add(p)
            if Q[p].story:
                return p
            cur = Q[p]
    nxt = {}
    pred = {}
    for q in Q.values():
        if q.story:
            p = story_pred(q)
            pred[q.id] = p
            if p:
                nxt.setdefault(p, []).append(q.id)

    # 장 배정: 미션 퀘스트 = 그 미션의 장, 입장 퀘스트 = 들여보내는 미션의 장, 문서 장면 = 문서가 적은 장, 나머지 = 레벨
    def assign(chs, phase):
        mch = {m: k for k, _, ms in chs for m in ms}
        keys = [k for k, _, _ in chs]
        start_lv = []
        for k, _, ms in chs:
            lv = min((int(M[m]['level']) for m in ms if m in M and m < 1200), default=None)
            start_lv.append((k, lv))
        out = {k: [] for k in keys}
        for q in sorted(Q.values(), key=lambda x: x.id):
            if q.phase != phase:
                continue
            k = None
            if q.mission or q.branch_m:
                k = mch.get(q.mission or q.branch_m)
            if k is None and q.story and q.id in limits:
                k = next((mch[m] for m in limits[q.id] if m in mch), None)
            if k is None and q.story and q.id in GQ.STORY_DOC:
                head = GQ.STORY_DOC[q.id]
                k = next((kk for kk in sorted(keys, key=len, reverse=True) if head.startswith(kk + ' ')), None)
            if k is None:
                k = keys[0]
                for kk, lv in start_lv:
                    if lv is not None and lv <= q.lv:
                        k = kk
            out[k].append(q)
        return out

    def ordered(qs):
        """메인스토리 줄기 순서: 앞 퀘스트가 먼저, 같으면 (레벨, 번호)"""
        ids = {q.id for q in qs}
        indeg = {q.id: (1 if pred.get(q.id) in ids else 0) for q in qs}
        heap = [(Q[i].lv, i) for i, d in indeg.items() if d == 0]
        heapq.heapify(heap)
        res = []
        while heap:
            _, i = heapq.heappop(heap)
            res.append(Q[i])
            for c in nxt.get(i, []):
                if c in indeg:
                    indeg[c] -= 1
                    if indeg[c] == 0:
                        heapq.heappush(heap, (Q[c].lv, c))
        return res

    def mtitle(m):
        return M[m]['title'] if m in M else '?'

    def nexts(q):
        n = nxt.get(q.id, [])
        return ' · '.join(str(x) for x in sorted(n)) if n else '—'

    def general_note(q):
        notes = []
        if q.id in DOC_GENERAL:
            notes.append(DOC_GENERAL[q.id])
        if q.why:
            notes.append(q.why)
        if q.field:
            notes.append(f'(미션퀘) 목표가 미션 {q.field} 안 (fieldmission)')
        if q.rep:
            notes.append('반복')
        if '(히든퀘)' in q.title:
            notes.append('히든퀘')
        if not notes:
            notes.append('미션 밖 필드 퀘스트 · 입장 퀘스트 아님 · 시나리오 줄기 장면 아님')
        return ' · '.join(notes)

    L = []
    w = L.append
    w('---')
    w('tags: ["설계", "퀘스트", "스토리"]')
    w('상태: "확정 (사용자 결정 2026-11-29 — 판정은 추천으로 정함 표기)"')
    w('---')
    w('')
    w('# 10. 메인스토리 · 일반 미션 구분')
    w('')
    w('작성: 2026-11-29 STORY 작업자. **이 문서는 `tools/docs/gen_story_doc.py` 생성물 — 손으로 고치지 말 것** (규칙을 바꾸려면 `tools/data/gen_quests.py` 의 STORY_* 를 고치고 두 생성기를 다시 돌림).')
    w('')
    w('- **사용자 결정**: 스토리 자체는 바꾸지 않는다. 진행하는 퀘스트를 **메인스토리**(주요 이야기에 관련된 미션 · 퀘스트)와 **일반 미션**(그 외)으로 나눠 보여 준다.')
    w('- **데이터**: `data/quests.csv` 의 `story` 열 (1 = 메인스토리, 0 = 일반 미션) → Shared `QuestDef.Story`.')
    w('- **화면**: 메인스토리 퀘스트는 제목 앞에 `[메인스토리]` 표시(강조 색), 제목 글자 색은 원작 규칙 그대로. 일반 미션은 지금처럼.')
    w('- **근거 자료**: 원작 퀘스트 xml 열(`missioncode` · `missionmain` · `fieldmission` · `linkQuest` · `autoQstFlg` — 22 문서 §2) · 원작 `list_mission` 의 `limit`(입장 조건 퀘스트, 30 문서) · '
      '시나리오 `02.Content/01.Senario/02-메인스토리_및_캐릭터_설정집.md`(에피소드별 퀘스트 구성 메모) · `00-고스트X_이야기.html` · `01-중국판_스토리_추가_내역.md`.')
    w('')
    kr = [q for q in Q.values() if q.phase == 1]
    cn = [q for q in Q.values() if q.phase == 2]
    w(f'**집계**: 1차(한국판) {len(kr)} 중 메인스토리 **{sum(q.story for q in kr)}** · 일반 미션 {len(kr) - sum(q.story for q in kr)} / '
      f'2차(중국판) {len(cn)} 중 메인스토리 **{sum(q.story for q in cn)}** · 일반 미션 {len(cn) - sum(q.story for q in cn)}.')
    w('')
    w('## 판정 규칙 (원작 근거 먼저, 시나리오 문서로 보정)')
    w('')
    w('1. **원작 미션 줄기** — `missioncode ≠ 0` 이면 메인스토리. 원작 `missionmain`(= 미션 메인 줄기 표시, 원작 클라가 안내 화살표 · 미션 진행 저장에 씀, 22 §2 · §6)이 1 인 퀘스트(1차 327 · 2차 130)는 전부 여기. '
      '원작 미션(본편 1~37 · 미궁)이 곧 이야기의 장(章)이고, 시나리오 문서의 에피소드도 미션 단위로 짜여 있다. '
      '`missioncode` 0 이어도 제목이 그 미션 차례『n/N』 안에 있고 `fieldmission` 이 그 미션인 갈래(1차 66 · 96 · 115 · 736)는 같은 줄기로 본다(결정 1).')
    w('2. **원작 미션 입장 퀘스트** — 원작 `list_mission` 의 `limit`(그 미션에 들어가려면 끝내야 하는 퀘스트)는 메인스토리. 미션 소개 · 다리 퀘스트다(예: 133 「두근두근 잠입 미션」 → 미션 7, 374 「혜안의 언」 → 미션 16, 1183 「백색의 고요 속으로」 → 미션 28).')
    w('3. **시나리오 문서 장면 보정** — 미션 밖 필드 퀘스트 중 시나리오 문서가 메인 줄기 장면으로 **번호나 제목을 적은 것**만 메인스토리(아래 표 근거 칸에 장면 이름).')
    w('4. 그 밖은 전부 **일반 미션** — 상가 부탁 · (미션퀘) · 히든퀘 · 반복 · 이벤트 · 시간 제한 퀘스트 등.')
    w('')
    w('## 결정 필요 → 추천으로 정함')
    w('')
    w('| # | 항목 | 정한 것 | 이유 |')
    w('|---|---|---|---|')
    w('| 1 | 미션 안 갈래 5개 (27 · 49 · 377 · 1237 · 1239) — 원작 `missionmain` 0 · 미션 차례 갈래 4개 (66 『3/9』 · 96 『6/8』 · 115 『4/11』 · 736 『4/9』) — 원작 `missioncode` 0, `fieldmission` = 그 미션 | **메인스토리** (추천으로 정함) | 제목이 미션 차례『n/N』 안에 있어 화면에서 줄기 한가운데 보임(예: 49 「이상한 노인『9/11』」은 시나리오 1-1 의 공원 노인 장면). 빼면 같은 미션 목록에 표시가 듬성듬성 빔. 미션 클리어엔 필요 없음(원작 그대로). |')
    w('| 2 | 원작 limit 중 11 · 14 · 99 | **일반 미션** (추천으로 정함) | 11 = 미션 6 의 limit 이 Lv1 히든퀘 「기다림의 미학」(미션 6 권장 Lv15 와 무관 — 원작 값 이상). 14 · 99 = 2차 이벤트 미궁 1202~1209 입장 조건으로 다시 쓴 1부 퀘스트(그 퀘스트 자체는 1부 일상 흐름). |')
    w('| 3 | 1부 종장 에마논 대기 구간 1211~1229 | **구간 전부 메인스토리** (추천으로 정함) | 시나리오 문서가 "에마논 대기 구간 1211~1229: 천년백작 감시, 제노바 · 루나 · 셰랍 · 닌체 · 데끼 · 꾼상 부탁, 노인의 고기(1227)"로 구간째 줄기에 넣음. 갈래 부탁(1212 · 1214 등)도 같은 구간. |')
    w('| 4 | 「안녕, 루나」 범위 | **345~350** (추천으로 정함) | 문서: "「안녕, 루나」 Lv30 일반퀘(루나 출발, 트위너 지휘, 긴급 지원 요청)" → 대사 확인: 345 루나 큰일났다 · 346 안녕, 루나(출발) · 347~348 트위너 지휘 · 349~350 긴급 지원 요청 → 빼마. 340 · 341 · 344 는 앞 일상. |')
    w('| 5 | 시나리오 문서의 〔신규〕 · 〔변경〕 장면 (튜토리얼 컷신 · 2부 종장 신규 퀘스트 라인 등) | **넣지 않음** | 사용자: 스토리 자체는 바꾸지 않음. 원작 퀘스트에 없는 것은 표에 없다. 문서가 대사만 빌린 1954 「요계의 술」은 일반. |')
    w('| 6 | 문서가 번호 없이 적은 것 (「요계천랑 사전 퀘스트」 · 「펜리의 배신」 계열 · 「요계의 섬 순찰」) | **안 넣음** | 원작 퀘스트 표에서 같은 제목을 못 찾음(지어내지 않음). 미션 10 입장 퀘스트 211 은 규칙 2 로 이미 메인스토리. |')
    w('| 7 | `[메인스토리]` 표시 색 | **네온 마젠타 #FF5CD6** (추천으로 정함) | 원작 퀘스트 제목 색(빨강 특수 · 초록 · 노랑 · 주황 = 권장 레벨) · 시스템 하늘색 · 안내 파랑과 겹치지 않고, 현대 사이버펑크 콘셉트에 맞는 색. 제목 색은 원작 그대로 둬서 권장 레벨 정보가 안 사라짐. |')
    w('| 8 | 2차(중국판) 퀘스트 | 같은 규칙으로 표에 넣음 | content.phase 1 이면 2차 퀘스트는 원래 안 열리므로 1차 플레이엔 영향 없음. |')
    w('')

    def glance(chs, groups):
        for k, title, ms in chs:
            sq = [q for q in groups[k] if q.story]
            w(f'### {title}')
            for m in ms:
                if m not in M:
                    continue
                mq = [q for q in ordered([q for q in sq if (q.mission or q.branch_m) == m])]
                gates = [Q[int(M[m]['limit_quest'])] for _ in [0] if int(M[m]['limit_quest'] or 0) in Q]
                gate = ''
                if gates and gates[0].story and gates[0].mission == 0:
                    gate = f'입장 {gates[0].id} 「{esc(gates[0].title)}」 → '
                body = ' → '.join(f'{q.id} {esc(q.title)}' for q in mq)
                w(f'- **미션 {m} 「{esc(mtitle(m))}」** (Lv{M[m]["level"]}, 클리어 {M[m]["ok_quest"]}): {gate}{body}')
            extra = [q for q in sq if q.mission == 0 and not q.branch_m and not (q.id in limits and any(m in ms for m in limits[q.id]))]
            if extra:
                w('- 필드 메인스토리: ' + ' · '.join(f'{q.id} {esc(q.title)}' for q in ordered(extra)))
            w('')

    def detail(chs, groups):
        for k, title, ms in chs:
            qs = groups[k]
            w(f'### {title}')
            w('')
            w('미션: ' + (' · '.join(f'{m} 「{esc(mtitle(m))}」' for m in ms if m in M) or '없음 (필드 퀘스트만)'))
            w('')
            sq = ordered([q for q in qs if q.story])
            if sq:
                w('**메인스토리 줄기** (순서 = 앞 퀘스트를 끝내야 받는 차례)')
                w('')
                w('| 순서 | 번호 | 제목 | Lv | 구분 | 근거 | 다음 메인스토리 |')
                w('|---|---|---|---|---|---|---|')
                for i, q in enumerate(sq, 1):
                    w(f'| {i} | {q.id} | {esc(q.title)} | {q.lv} | 메인스토리 | {esc(q.why)} | {nexts(q)} |')
                w('')
            gq = [q for q in qs if not q.story]
            if gq:
                w('**일반 미션**')
                w('')
                w('| 번호 | 제목 | Lv | 구분 | 근거 |')
                w('|---|---|---|---|---|')
                for q in sorted(gq, key=lambda x: (x.lv, x.id)):
                    w(f'| {q.id} | {esc(q.title)} | {q.lv} | 일반 미션 | {esc(general_note(q))} |')
                w('')

    g1 = assign(CH1, 1)
    g2 = assign(CH2, 2)
    w('## 메인스토리 줄기 한눈에 보기 — 1차 (한국판)')
    w('')
    glance(CH1, g1)
    w('## 메인스토리 줄기 한눈에 보기 — 2차 (중국판)')
    w('')
    glance(CH2, g2)
    w('## 1차 (한국판) — 장 · 미션 순서, 퀘스트마다')
    w('')
    w('장 배정: 미션 퀘스트 = 그 미션의 장 · 입장 퀘스트 = 들여보내는 미션의 장 · 문서 장면 = 문서가 적은 장 · 나머지 = 받는 레벨(그 장 첫 본편 미션 권장 레벨 이상인 마지막 장).')
    w('')
    detail(CH1, g1)
    w('## 2차 (중국판) — 같은 형식')
    w('')
    detail(CH2, g2)
    w('---')
    w('관련: [[22-퀘스트_시스템]] · [[30-미션_진행]] · [[02-메인스토리_및_캐릭터_설정집]] · `tools/data/gen_quests.py` (STORY_*) · `tools/docs/gen_story_doc.py`')
    with open(OUT, 'w', encoding='utf-8', newline='\n') as f:
        f.write('\n'.join(L) + '\n')
    print('씀', OUT, f'{len(L)}줄')


if __name__ == '__main__':
    main()
