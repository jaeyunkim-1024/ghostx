"""원작 NPC 대사(interface/<원작번호>.xml) → data/npc_dialogs.csv.

사용 (리포 루트에서): python -I tools/data/gen_npc_dialogs.py
입력:
  - data/npcs.csv 의 id·origin·orig_id (리메이크 id → 출처 → 원작 id — 원작 번호로 바로 찾지 않음)
  - KR = 02.Content/00.Blender/00.원본모델/raw/interface/<orig_id>.xml (euc-kr, 본문이 한국어 그대로)
  - CN = 02.Content/00.Blender/02.중국판원본모델/raw/interface/<orig_id>.xml (d_ 문자열 번호) + StringTable/d_string_table.xml 한국어 열
    · 한국어 열이 없는 중국판 전용 문자열 = tools/data/npc_dialog_cn_ko.csv (번역표, AI 번역·검수 필요). 둘 다 없으면 오류(몰래 중국어로 두지 않음)
  - 대사 파일이 없는 NPC(원작에 대사 자료 없음: 모야군·모야양·미션 전용 NPC 등)는 줄 없음 — npcs.csv 데이터만
출력: data/npc_dialogs.csv — npc,code,seq,kind,reqlv,dellv,text
  - code 0 = 인사말(say), seq 0 = 선택지 제목, seq 1~ = 페이지 본문
  - kind = 제목 머리말로 정한 기능 (원작 중국판 exe 0x70e7b0 이 같은 머리말 문자열 s_00155~s_00173 로 기능 번호를 정함)
    · 머리말이 없는 선택지: 페이지가 있으면 talk, 페이지가 비었으면 gift(중국판 선물 배달원 접속 선물 패키지 — 원작 서버 기능)
  - 줄바꿈은 원작 표기 [nl] 로 (csv 칸 안 줄바꿈 금지 규칙)
근거: 01.Rebuild/03.원작_동작_분석/25-NPC_기능.md · 15-NPC_제노바.md
"""
import csv, io, os, re, sys
import xml.etree.ElementTree as ET

HERE = os.path.dirname(os.path.abspath(__file__))
DEV = os.path.normpath(os.path.join(HERE, '..', '..'))
WS = os.path.normpath(os.path.join(DEV, '..', '..'))
KR_UI = os.path.join(WS, '02.Content', '00.Blender', '00.원본모델', 'raw', 'interface')
CN_UI = os.path.join(WS, '02.Content', '00.Blender', '02.중국판원본모델', 'raw', 'interface')
CN_D = os.path.join(WS, '02.Content', '00.Blender', '02.중국판원본모델', 'raw', 'StringTable', 'd_string_table.xml')
DATA = os.path.join(DEV, 'data')

# 머리말 → 기능 (긴 것 먼저: [요괴병기창고] 가 [요괴병기] 보다, [BP상점] 이 [상점] 보다 먼저). exe 기능 번호는 주석
TAGS = [
    ('[BP상점]', 'bpshop'),          # 6
    ('[요괴병기창고]', 'petbank'),    # 7
    ('[요괴병기]', 'petmenu'),        # 3 → 0x494fd0(1) 요괴병기 메뉴
    ('[아이템강화]', 'enhance'),      # 0x10
    ('[가방확장]', 'bagexpand'),      # 0x16
    ('[마켓등록]', 'marketreg'),      # 0x13
    ('[마켓]', 'market'),
    ('[명예칭호]', 'title'),
    ('[소마분리]', 'soma'),
    ('[창고확장]', 'storageexpand'),
    ('[크루창설]', 'crewnew'),
    ('[크루정보]', 'crewinfo'),
    ('[창고]', 'storage'),
    ('[치유]', 'heal'),
    ('[증폭옥생성]', 'jewel'),
    ('[입장]', 'enter'),
    ('[상점]', 'shop'),              # 5 (s_00156) / 4 (s_02133)
    ('[대화]', 'talk'),
]


def kind_of(title, has_pages):
    t = re.sub(r'\[/?(yellow|green|blue|gray|red|white)\]', '', title).strip()
    for tag, kind in TAGS:
        if t.startswith(tag):
            return kind
    if t.startswith('['):
        raise SystemExit(f'오류: 선택지 머리말을 모름 → TAGS 에 추가 필요: {title!r}')
    return 'talk' if has_pages else 'gift'


def norm(s):
    s = (s or '').replace('\r\n', '\n').replace('\r', '\n').strip('\n')
    return '[nl]'.join(line.rstrip() for line in s.split('\n')).strip()


CN_KO = os.path.join(HERE, 'npc_dialog_cn_ko.csv')


def load_cn_strings():
    s = open(CN_D, encoding='utf-8').read()
    out = {}
    for m in re.finditer(r'<Id>([^<]+)</Id>\s*(?:<Korean>([^<]*)</Korean>)?', s):
        out[m.group(1)] = m.group(2)
    # 한국어 열이 없는 중국판 전용 문자열 번역표 (id,ko — ko 안 쉼표 허용: 첫 쉼표로만 나눔)
    for line in open(CN_KO, encoding='utf-8'):
        line = line.rstrip('\n')
        if not line or line.startswith('#') or line.startswith('id,'):
            continue
        k, v = line.split(',', 1)
        if out.get(k):
            raise SystemExit(f'오류: {k} 는 원작 문자열표에 한국어가 있음 → 번역표에서 빼기')
        out[k] = v.replace('[nl]', '\n')
    return out


def read_npc_xml(origin, orig_id, cn):
    path = os.path.join(KR_UI if origin == 'KR' else CN_UI, f'{orig_id}.xml')
    if not os.path.isfile(path):
        return None
    raw = open(path, 'rb').read()
    text = raw.decode('cp949' if origin == 'KR' else 'utf-8', 'strict')
    text = re.sub(r'<\?xml[^>]*\?>', '', text, count=1)
    root = ET.fromstring(text)

    def tx(v):
        v = v or ''
        if origin == 'CN' and re.fullmatch(r'd_\d+', v.strip()):
            k = cn.get(v.strip())
            if not k:
                raise SystemExit(f'오류: 중국판 {v} 의 한국어 열이 없음 ({path}) — 번역 필요')
            return k
        return v

    rows = [(0, 0, 'say', 0, 0, norm(tx(root.findtext('say'))))]
    for dlg in root:
        if not dlg.tag.startswith('dlg_'):
            continue
        code = int(dlg.findtext('code'))
        title = norm(tx(dlg.findtext('title')))
        reqlv, dellv = int(dlg.findtext('reqlv')), int(dlg.findtext('dellv'))
        n = int(dlg.findtext('pagenum') or 0)
        bodies = [norm(tx(dlg.findtext(f'page_{i}/contents'))) for i in range(1, n + 1)]
        bodies = [b for b in bodies if b]
        kind = kind_of(title, len(bodies) > 0)
        rows.append((code, 0, kind, reqlv, dellv, title))
        for i, body in enumerate(bodies, 1):
            rows.append((code, i, kind, reqlv, dellv, body))
    return rows


def main():
    npcs = [r for r in csv.DictReader(l for l in open(os.path.join(DATA, 'npcs.csv'), encoding='utf-8') if not l.startswith('#'))]
    cn = load_cn_strings() if any(r['origin'] == 'CN' for r in npcs) else {}
    out = io.StringIO(newline='')
    out.write('# NPC 대사 (원작 interface/<원작번호>.xml). tools/data/gen_npc_dialogs.py 로 만듦 — 손으로 고치지 말 것\n')
    out.write('# code 0 = 인사말, seq 0 = 선택지 제목, seq 1~ = 페이지. 보이는 레벨 = reqlv ≤ 레벨 < dellv (경계 추정). [nl] = 줄바꿈, [yellow]…[/yellow] 등 = 원작 색 표기\n')
    out.write('# kind = 제목 머리말 기능 (중국판 exe 0x70e7b0): petmenu 요괴병기 메뉴 · shop 상점 · bpshop BP상점 · petbank 요괴병기창고 · talk 대화 · say 인사말\n')
    out.write('#   storage 창고 · storageexpand 창고확장 · bagexpand 가방확장 · heal 치유 · enhance 아이템강화 · soma 소마분리 · jewel 증폭옥생성 · enter 입장\n')
    out.write('#   market 마켓 · marketreg 마켓등록 · title 명예칭호 · crewnew 크루창설 · crewinfo 크루정보 · gift 선물 패키지(중국판). 기능 표 = 25-NPC_기능.md\n')
    out.write('# 중국판 전용 문자열 중 원작 한국어 열이 없는 것 = tools/data/npc_dialog_cn_ko.csv 번역(AI 번역·검수 필요)\n')
    w = csv.writer(out, lineterminator='\n')
    w.writerow(['npc', 'code', 'seq', 'kind', 'reqlv', 'dellv', 'text'])
    total = 0
    for n in npcs:
        rows = read_npc_xml(n['origin'], n['orig_id'], cn)
        if rows is None:
            print(f"NPC {n['id']} {n['name']}: 원작 대사 파일 없음 ({n['origin']} {n['orig_id']}.xml) — 대사 없음")
            continue
        for code, seq, kind, req, dl, text in rows:
            w.writerow([n['id'], code, seq, kind, req, dl, text])
        total += len(rows)
        print(f"NPC {n['id']} {n['name']} ({n['origin']} {n['orig_id']}.xml): {len(rows)}줄")
    with open(os.path.join(DATA, 'npc_dialogs.csv'), 'w', encoding='utf-8', newline='') as f:
        f.write(out.getvalue())
    print('npc_dialogs.csv', total, '줄')


if __name__ == '__main__':
    main()
