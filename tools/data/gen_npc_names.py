"""원작 NPC 이름 표 → data/npc_names.csv (퀘스트 진행창·안내·휴대폰 창이 쓰는 이름 — 배치는 npcs.csv 가 따로 함).

사용 (리포 루트에서): python -I -X utf8 tools/data/gen_npc_names.py [--check]
입력 (리메이크 id → 출처 → 원작 id 경유):
  - 02.Content/02.중국판_컨텐츠/master/npc.csv : id(리메이크 = 원작 기본 번호) · ko_name · source(둘다/한국판 = KR, 중국판 = CN) · orig_cn_id
  - master/id_remap.csv 의 table=npc 줄 (중국판 충돌 번호 → 새 번호. 지금은 npc 줄 없음 — 중국판 전용 32~59 는 한국판 6~31 과 안 겹침)
  - 이름: KR = 한국판 이름(master ko_name, 도감 data.js 의 npcs 와 대조), CN 전용 = ko_final/npc.csv kind=name 의 ko_text (최종 다듬은 한국어)
번호 규칙 (원작 확인): 퀘스트 · 맵 NPC 번호 = 미션×10000 + 복제×1000 + 기본 번호.
  예 11011 = 미션 1 의 두 번째 루나(11), 10011016 = 미궁 1001 의 두 번째 비샤포(16). 근거: 중국판 list_mapnpclist.xml 319줄에서
  (번호 % 1000) 마다 npcface 가 같음(48 만 두 얼굴) — 같은 NPC 의 다른 자리. → 이름 찾기 = 번호 % 1000 (Shared GameData.NpcName)
출력: data/npc_names.csv (id = 원작 기본 번호 · name · origin KR/CN · orig_id = 원작 번호(중국판은 재할당 전) · name_source)
  + 퀘스트(quests.csv accept_npc · finish_npc · type 3 목표 code)가 가리키는데 표에 없는 기본 번호 = 오류 목록 (원작 자료에도 없는 번호 — 보고)
"""
import csv, io, json, os, sys

HERE = os.path.dirname(os.path.abspath(__file__))
DEV = os.path.normpath(os.path.join(HERE, '..', '..'))
WS = os.path.normpath(os.path.join(DEV, '..', '..'))
MASTER = os.path.join(WS, '02.Content', '02.중국판_컨텐츠', 'master')
KO_FINAL = os.path.join(WS, '02.Content', '02.중국판_컨텐츠', 'ko_final', 'npc.csv')
DOGAM = os.path.join(WS, '02.Content', '99.Etc', '01.GhostX_Encyclopedia', 'data.js')
DATA = os.path.join(DEV, 'data')


def read_csv(path):
    with open(path, encoding='utf-8-sig', newline='') as f:
        return list(csv.DictReader(f))


def read_data_csv(name):
    with open(os.path.join(DATA, name), encoding='utf-8') as f:
        lines = [l for l in f if l.strip() and not l.lstrip().startswith('#')]
    return list(csv.DictReader(io.StringIO(''.join(lines))))


def main():
    check = '--check' in sys.argv
    errors, notes = [], []
    remap = {int(r['cn_id']): int(r['new_id']) for r in read_csv(os.path.join(MASTER, 'id_remap.csv'))
             if r['table'] == 'npc' and r['cn_id'].strip()}
    ko = {r['id']: r['ko_text'].strip() for r in read_csv(KO_FINAL) if r['kind'] == 'name'}
    t = open(DOGAM, encoding='utf-8').read()
    dogam = json.loads(t[t.index('{'):t.rindex('}') + 1]).get('npcs', {})

    rows = []
    for r in read_csv(os.path.join(MASTER, 'npc.csv')):
        rid = int(r['id'])
        src = r['source'].strip()
        if src in ('둘다', '한국판'):
            origin, name, how = 'KR', r['ko_name'].strip(), '한국판 (master/npc.csv)'
            dg = dogam.get(str(rid))
            if dg and dg[0].strip() != name:
                notes.append(f'NPC {rid}: 도감 이름 "{dg[0]}" ≠ master "{name}" (master 사용)')
            orig = rid
        elif src == '중국판':
            origin = 'CN'
            orig = int(r['orig_cn_id']) if r.get('orig_cn_id', '').strip() else rid
            rid = remap.get(orig, rid)
            name = ko.get(str(rid), '') or ko.get(str(orig), '')
            how = '중국판 (ko_final/npc.csv)'
            if not name:
                errors.append(f'중국판 NPC {rid}(원작 {orig}): ko_final/npc.csv 에 한국어 이름 없음')
                continue
        else:
            errors.append(f'master/npc.csv id {rid}: source "{src}" 를 모름')
            continue
        if not name:
            errors.append(f'NPC {rid}: 이름 없음')
            continue
        rows.append((rid, name, origin, orig, how))
    ids = [r[0] for r in rows]
    if len(ids) != len(set(ids)):
        errors.append('NPC 번호 중복')
    have = set(ids)

    # 퀘스트가 가리키는 NPC 번호 (번호 % 1000 규칙)
    missing = {}
    for q in read_data_csv('quests.csv'):
        for col in ('accept_npc', 'finish_npc'):
            v = int(q[col])
            if v and v % 1000 not in have:
                missing.setdefault(v, []).append(f"{q['id']}({col})")
    for o in read_data_csv('quest_objectives.csv'):
        if o['type'] == '3':
            v = int(o['code'])
            if v and v % 1000 not in have:
                missing.setdefault(v, []).append(f"{o['quest']}(목표 {o['slot']})")

    print(f'NPC 이름 {len(rows)} (KR {sum(1 for r in rows if r[2] == "KR")} · CN {sum(1 for r in rows if r[2] == "CN")})')
    for n in notes:
        print('참고:', n)
    if missing:
        print(f'[Error] 퀘스트가 가리키는데 원작 NPC 표에 없는 번호 {len(missing)}개 (원작 자료에도 없음 — 화면엔 Error 로그 + "NPC 번호"): ' +
              ' / '.join(f'{k}←{",".join(v)}' for k, v in sorted(missing.items())))
    if errors:
        print(f'오류 {len(errors)}건:')
        for e in errors:
            print('  -', e)
        raise SystemExit(1)
    if check:
        return
    with open(os.path.join(DATA, 'npc_names.csv'), 'w', encoding='utf-8', newline='') as fh:
        fh.write('# 원작 NPC 이름 (퀘스트 진행창 · 안내 · 휴대폰 창용 — 배치는 npcs.csv). tools/data/gen_npc_names.py 로 만듦 — 손으로 고치지 말 것\n')
        fh.write('# id = 원작 기본 번호 (퀘스트 · 맵 NPC 번호 = 미션×10000 + 복제×1000 + 기본 → 이름은 번호 % 1000, 중국판 list_mapnpclist npcface 로 확인)\n')
        fh.write('# origin KR = 한국판 이름(master/npc.csv, 도감과 같음) · CN = 중국판 전용(ko_final 한국어) · orig_id = 원작 번호(중국판은 재할당 전)\n')
        w = csv.writer(fh, lineterminator='\n')
        w.writerow(['id', 'name', 'origin', 'orig_id', 'name_source'])
        for r in sorted(rows):
            w.writerow(r)
    print('씀 npc_names.csv', len(rows))


if __name__ == '__main__':
    main()
