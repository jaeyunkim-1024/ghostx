"""원작 미션 맵 NPC 배치 → data/mission_npcs.csv + data/mission_npc_dialogs.csv (퀘스트 801 처럼 수락·완료 NPC 가 미션 맵 안에 있는 퀘스트용).

사용 (리포 루트에서): python -I -X utf8 tools/data/gen_mission_npcs.py [--check]   (gen_npc_names.py 다음)
입력 (원작은 읽기만):
  - 중국판 raw/interface/list_mapnpclist.xml 의 미션 줄 (npc ≥ 10000): map · npc · npcface · npcposx/y/z(cm). 한국판엔 이 표가 없음(같은 번호 · 같은 엔진 —
    gen_npcs.py 와 같은 근거). 원작 미션 맵 xml(raw/Map/map_<맵>.xml)엔 NPC 칸이 없음(확인: map_10010001.xml)
  - 번호 규칙 = 미션×10000 + 복제×1000 + 기본 번호 (22-퀘스트_시스템.md §12) → 이름 = data/npc_names.csv 의 (번호 % 1000)
  - 판 = 그 미션(맵 // 10000)의 data/missions.csv origin (없으면 오류). 대사 = interface/<원작번호>.xml (한국판에 있으면 KR, 없으면 CN —
    읽기는 gen_npc_dialogs.read_npc_xml 그대로, 중국판 문자열은 d_string_table 한국어 · npc_dialog_cn_ko.csv)
  - 모델 = npcface → n000XX, model_origin = 한국판 glb 있으면 KR, 없으면 CN (gen_npcs.py 와 같은 규칙)
출력:
  - data/mission_npcs.csv  id(원작 번호),name,map,x,y,z,dir,model,model_origin,talk_range,mission,origin,orig_id
      · 좌표 = (−x/100, y/100, −z/100) · dir 0 (원작 미션 NPC 는 생성 뒤 회전 호출이 있으나(중국판 0x56fa3f) 값의 출처 미확인 — 추정, 마을 NPC 와 같게 0)
      · talk_range 3 (서버 + 여유 1.5, 마을 NPC 와 같음)
  - data/mission_npc_dialogs.csv  npc,code,seq,kind,reqlv,dellv,text (npc_dialogs.csv 와 같은 칸)
"""
import csv, io, os, sys
import xml.etree.ElementTree as ET

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import gen_npc_dialogs as nd   # read_npc_xml · load_cn_strings (같은 폴더 생성기)

DEV = os.path.normpath(os.path.join(HERE, '..', '..'))
WS = os.path.normpath(os.path.join(DEV, '..', '..'))
CN_UI = os.path.join(WS, '02.Content', '00.Blender', '02.중국판원본모델', 'raw', 'interface')
KR_UI = os.path.join(WS, '02.Content', '00.Blender', '00.원본모델', 'raw', 'interface')
KR_GLB = os.path.join(WS, '02.Content', '00.Blender', '00.원본모델', 'glb', 'NPC')
CN_GLB = os.path.join(WS, '02.Content', '00.Blender', '02.중국판원본모델', 'glb', 'NPC')
DATA = os.path.join(DEV, 'data')
TALK_RANGE = 3


def read_data_csv(name):
    with open(os.path.join(DATA, name), encoding='utf-8') as f:
        lines = [l for l in f if l.strip() and not l.lstrip().startswith('#')]
    return list(csv.DictReader(io.StringIO(''.join(lines))))


def num(v):
    return ('%.2f' % v).rstrip('0').rstrip('.')


def main():
    check = '--check' in sys.argv
    errors = []
    names = {int(r['id']): r['name'] for r in read_data_csv('npc_names.csv')}
    missions = {int(r['id']): r for r in read_data_csv('missions.csv')}
    root = ET.parse(os.path.join(CN_UI, 'list_mapnpclist.xml')).getroot()
    rows, seen, notes_nomission = [], set(), set()
    for e in root:
        nid, mp = int(e.get('npc')), int(e.get('map'))
        if nid < 10000:
            continue   # 마을 NPC = gen_npcs.py
        if nid in seen:
            errors.append(f'list_mapnpclist 에 미션 NPC {nid} 가 두 번')
            continue
        seen.add(nid)
        mission = mp // 10000
        if nid // 10000 != mission:
            errors.append(f'미션 NPC {nid}: 맵 {mp} 의 미션 {mission} 과 번호의 미션이 다름')
        m = missions.get(mission)
        if m is None:
            # 중국판 list_mission 에 없는 맵 묶음(예 2012 = 맵 20120415·20120416) — 중국판 전용(2차)으로 두고 목록
            notes_nomission.add(mission)
            m = {'origin': 'CN'}
        name = names.get(nid % 1000)
        if not name:
            errors.append(f'미션 NPC {nid}: 기본 번호 {nid % 1000} 이름이 npc_names.csv 에 없음')
            continue
        model = f"n{int(e.get('npcface')):05d}"
        mo = 'KR' if os.path.isfile(os.path.join(KR_GLB, model + '.glb')) else 'CN' if os.path.isfile(os.path.join(CN_GLB, model + '.glb')) else ''
        if not mo:
            errors.append(f'미션 NPC {nid}: 모델 {model} glb 가 한국판·중국판 어디에도 없음')
        x, y, z = -int(e.get('npcposx')) / 100, int(e.get('npcposy')) / 100, -int(e.get('npcposz')) / 100
        rows.append(dict(id=nid, name=name, map=mp, x=x, y=y, z=z, model=model, mo=mo, mission=mission,
                         origin=m['origin'], dlg_origin='KR' if os.path.isfile(os.path.join(KR_UI, f'{nid}.xml')) else 'CN'))
    # 원작 배치표에 없는데 퀘스트가 부르는 미션 NPC (메인 결정 2026-11-29, C5 — 추정):
    #   212011 루나 = 퀘스트 558 완료 · 559(미션 21 okquest) 수락/완료 NPC 인데 list_mapnpclist 에 줄이 없음 → 559 activate_map 211145(마천루거리2,
    #   자기 xml 없음 → map_145 = 210145 와 같은 판)의 같은 미션 루나 210011 자리 · 얼굴(npcface 1)을 그대로 씀. 대사 파일 212011.xml 도 없음 → 인사말 없음
    for nid, mp, like in ((212011, 211145, 210011),):
        if nid in seen:
            continue   # 원작 줄이 생기면 그쪽
        src = next((r for r in rows if r['id'] == like), None)
        if src is None:
            errors.append(f'추가 미션 NPC {nid}: 본뜰 NPC {like} 가 없음')
            continue
        rows.append(dict(src, id=nid, map=mp, mission=nid // 10000,
                         dlg_origin='KR' if os.path.isfile(os.path.join(KR_UI, f'{nid}.xml')) else 'CN'))
    rows.sort(key=lambda r: r['id'])

    cn =nd.load_cn_strings() if any(r['dlg_origin'] == 'CN' for r in rows) else {}
    dlg_rows, no_dlg, no_ko = [], [], []
    for r in rows:
        try:
            d = nd.read_npc_xml(r['dlg_origin'], r['id'], cn)
        except SystemExit as ex:
            # 중국판 대사 문자열의 한국어가 없음 — 1차(한국판 미션)면 멈춤, 2차면 대사 없이 두고 목록 (번역은 2차 작업 — 몰래 중국어로 두지 않음)
            if r['origin'] == 'KR':
                raise
            no_ko.append(f"{r['id']} {r['name']} ({ex})")
            continue
        if d is None:
            no_dlg.append(f"{r['id']} {r['name']}")
            continue
        for code, seq, kind, req, dl, text in d:
            dlg_rows.append([r['id'], code, seq, kind, req, dl, text])

    print(f'미션 NPC {len(rows)} (1차 미션 {sum(1 for r in rows if r["origin"] == "KR")} · 2차 {sum(1 for r in rows if r["origin"] == "CN")}) · 대사 줄 {len(dlg_rows)}')
    if notes_nomission:
        print(f'참고: missions.csv 에 없는 미션 번호(중국판 전용 맵 묶음 — origin CN 으로 둠): {sorted(notes_nomission)}')
    if no_dlg:
        print(f'참고: 원작 대사 파일(interface/<번호>.xml)이 없는 미션 NPC {len(no_dlg)} — 인사말 없음(퀘스트 줄만): ' + ' / '.join(no_dlg))
    if no_ko:
        print(f'[Error] 2차 미션 NPC 대사에 한국어가 없는 문자열 — 대사 빼고 둠 (2차 번역 필요) {len(no_ko)}: ' + ' / '.join(no_ko))
    if errors:
        print(f'오류 {len(errors)}건:')
        for e in errors:
            print('  -', e)
        raise SystemExit(1)
    if check:
        return
    head = '# tools/data/gen_mission_npcs.py 로 만듦 — 손으로 고치지 말 것. 근거 01.Rebuild/03.원작_동작_분석/22-퀘스트_시스템.md §12\n'
    with open(os.path.join(DATA, 'mission_npcs.csv'), 'w', encoding='utf-8', newline='') as fh:
        fh.write('# 미션 맵 NPC 배치 (원작 중국판 list_mapnpclist.xml 의 npc ≥ 10000 줄). id = 원작 번호 = 미션×10000 + 복제×1000 + 기본 → 이름 = npc_names.csv(번호 % 1000)\n')
        fh.write('# x·y·z = (−x/100, y/100, −z/100) · dir 0 (원작 회전 값 출처 미확인 — 추정) · model = npcface · origin = 그 미션의 판 (missions.csv) · 대사 = mission_npc_dialogs.csv\n')
        fh.write(head)
        w = csv.writer(fh, lineterminator='\n')
        w.writerow(['id', 'name', 'map', 'x', 'y', 'z', 'dir', 'model', 'model_origin', 'talk_range', 'mission', 'origin', 'orig_id'])
        for r in rows:
            w.writerow([r['id'], r['name'], r['map'], num(r['x']), num(r['y']), num(r['z']), 0, r['model'], r['mo'], TALK_RANGE, r['mission'], r['origin'], r['id']])
    with open(os.path.join(DATA, 'mission_npc_dialogs.csv'), 'w', encoding='utf-8', newline='') as fh:
        fh.write('# 미션 NPC 대사 (원작 interface/<원작번호>.xml — 한국판에 있으면 한국판). 칸은 npc_dialogs.csv 와 같음 (code 0 = 인사말, seq 0 = 선택지 제목, seq 1~ = 페이지)\n')
        fh.write(head)
        w = csv.writer(fh, lineterminator='\n')
        w.writerow(['npc', 'code', 'seq', 'kind', 'reqlv', 'dellv', 'text'])
        w.writerows(dlg_rows)
    print('씀 mission_npcs.csv', len(rows), '· mission_npc_dialogs.csv', len(dlg_rows))


if __name__ == '__main__':
    main()
