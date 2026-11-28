"""원작 금지어 목록 → data/rejection_words.csv (2026-11-28 SOCIAL).

사용: python -I tools/data/gen_rejection_words.py
  - 입력: 한국판 raw/interface/list_rejection.xml (euc-kr, <rejection word=".." type="0|1"/>)
    type 0 = 들어가면 안 되는 말, type 1 = NPC·요괴병기 이름 예약어. 원작 클라가 시작할 때 읽음 (중국판 exe 0x45eef2).
  - 원작에 "차단(거절) 목록" 기능은 없음 — 이 파일은 금지어. 쓰는 곳: 크루 이름 (s_00144).
근거: 01.Rebuild/03.원작_동작_분석/26-거래_친구_마켓_크루.md §0
"""
import csv, io, os, re

HERE = os.path.dirname(os.path.abspath(__file__))
DEV = os.path.normpath(os.path.join(HERE, '..', '..'))
WS = os.path.normpath(os.path.join(DEV, '..', '..'))
SRC = os.path.join(WS, '02.Content', '00.Blender', '00.원본모델', 'raw', 'interface', 'list_rejection.xml')
OUT = os.path.join(DEV, 'data', 'rejection_words.csv')


def main():
    s = open(SRC, 'rb').read().decode('cp949')
    rows = re.findall(r'<rejection\s+word="([^"]*)"\s+type="(\d+)"', s)
    seen = set()
    out = io.StringIO()
    out.write('# 금지어 (원작 interface/list_rejection.xml). tools/data/gen_rejection_words.py 로 만듦 — 손으로 고치지 말 것\n')
    out.write('# type 0 = 들어가면 안 되는 말, 1 = NPC·요괴병기 이름 예약어. 쓰는 곳: 크루 이름 (원작 s_00144)\n')
    w = csv.writer(out, lineterminator='\n')
    w.writerow(['word', 'type'])
    n = 0
    for word, typ in rows:
        word = word.strip()
        if not word or word in seen:
            continue
        seen.add(word)
        w.writerow([word, typ])
        n += 1
    with open(OUT, 'w', encoding='utf-8', newline='\n') as f:
        f.write(out.getvalue())
    print('금지어', n, '→', OUT)


if __name__ == '__main__':
    main()
