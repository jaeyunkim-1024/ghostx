"""J 요괴병기 도감 창(원작 pet_view.xml · pet_viewdetail.xml)의 「얻는 법」 표 → data/arm_dogam.csv (QA-27).

사용: python -I tools/data/gen_arm_dogam.py   (03.Dev/ghostx 에서)
- 원본: 완성된 도감 02.Content/99.Etc/01.GhostX_Encyclopedia/data.js 의 nanobots.arms[].remake.detail (리메이크 확정 획득 경로 — 1차 101종 전부 kind=orig 원작 경로)
- 대상: data/items.csv type=weapon · phase=1 (1차 = 한국판 요괴병기, 한국판 번호 = 리메이크 번호 — id_remap 충돌 규칙상 KR 이 번호를 지킴)
- NPC 교환 줄 뒤의 원작 대화 문장 「(…교환하시겠습니까?)」 은 빼고 「시드: NPC 교환」 만 (창 칸이 좁음). 나머지 괄호(퀘스트 이름 · 몬스터 이름)는 그대로.
- 클라 표시 전용 (서버 안 읽음, GameData.Files 밖 → dataVersion 해시 밖). 줄 구분 = '|'
"""
import csv, io, json, os, re, sys

HERE = os.path.dirname(os.path.abspath(__file__))
DEV = os.path.normpath(os.path.join(HERE, '..', '..'))
WS = os.path.normpath(os.path.join(DEV, '..', '..'))
DOGAM = os.path.join(WS, '02.Content', '99.Etc', '01.GhostX_Encyclopedia', 'data.js')
DATA = os.path.join(DEV, 'data')


def main():
    s = open(DOGAM, encoding='utf-8').read()
    j = json.loads(s[s.index('{'):s.rindex('}') + 1])
    arms = {a['id']: a for a in j['nanobots']['arms']}
    rows = [l for l in open(os.path.join(DATA, 'items.csv'), encoding='utf-8') if not l.startswith('#')]
    weapons = [r for r in csv.DictReader(rows) if r['type'] == 'weapon' and r['phase'] == '1']
    out = []
    for w in sorted(weapons, key=lambda r: int(r['id'])):
        wid = int(w['id'])
        a = arms.get(wid)
        if a is None:
            raise SystemExit(f'요괴병기 {wid} {w["name"]}: 도감 data.js 에 없음 — 몰래 비우지 않음')
        detail = (a.get('remake') or {}).get('detail') or []
        if not detail:
            raise SystemExit(f'요괴병기 {wid} {w["name"]}: 도감 remake.detail(얻는 법)이 비어 있음')
        lines = []
        for d in detail:
            d = re.sub(r'\s*\([^()]*까\?\)\s*$', '', d.strip())   # NPC 교환 확인 문장
            d = re.sub(r'^시드:', '시드: ', d)
            lines.append(d.replace('|', '/').replace(',', '·'))
        out.append((wid, '|'.join(lines)))
    path = os.path.join(DATA, 'arm_dogam.csv')
    with open(path, 'w', encoding='utf-8', newline='\n') as f:
        f.write('# J 요괴병기 도감 창 「얻는 법」 (QA-27). tools/data/gen_arm_dogam.py 로 생성 — 손으로 고치지 말 것\n')
        f.write('# 원본 = 도감 data.js nanobots.arms[].remake.detail (1차 요괴병기 = items.csv weapon phase 1). 줄 구분 | · 클라 표시 전용(서버 안 읽음)\n')
        f.write('weapon_id,route\n')
        for wid, route in out:
            f.write(f'{wid},{route}\n')
    print(f'{path}: {len(out)}종')


if __name__ == '__main__':
    sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding='utf-8')
    main()
