# -*- coding: utf-8 -*-
"""이벤트 장면 CHAINFO 배우의 'NPC 모습 + 전용 동작' 모델을 원작 파일로 만든다 (QA-SCENE 2026-11-29, QA #29).

원작 (중국판 hmzy.exe — 한국판과 같은 엔진, 실행 안 함 · 디스어셈블만):
  - 장면 배우 CHAINFO `a b c d e f arms W` (0x4f1ab3): 여섯 숫자 → 캐릭터 정보 +0x80~+0x94 (부위 칸), +0x35 = (a < 20000) → 남자.
  - 몸 메시 0x412800: a % 100000 > 30000 이면(0x413420) **NPC\\n%05d.smd (a % 10000)**, 아니면 Character\\i%d.smd.
  - 동작 묶음 0x412ec0: NPC 모습이면 **nx%05d (a % 10000)**, 아니면 c10001 / c20001 (남 / 여).
  → 장면 5 · 7 · 14 … 의 30003 = 트위너(n00003 메시 + nx00003 동작 CA_LANDING1 · CA_X_READY …), 30011 = n00011 + nx00011.
변환 = 이미 쓰는 원작 변환기 02.Content/00.Blender/00.원본모델/tools/smd2gltf.py 의 export_parts 그대로
  (n00003 · n00011 단독 변환은 기존 glb 와 바이트까지 같음을 확인) — 메시 n%05d.smd + 동작 n%05d.sap(NA_*) + nx%05d.sap(CA_*).
출력: 02.Content/00.Blender/00.원본모델/glb/NPC/nx%05d.glb (텍스처 이름은 n%05d 그대로 → 업스케일 짝 03.업스케일/한국판/NPC/n%05d.png).
데이터: data/event_scene_actors.csv 의 CHAINFO model = nx%05d (tools/data/gen_quest_fx.py). 클라 반입 = QuestFxImporter (장면 모델 카탈로그).

사용: python -I tools/data/gen_scene_cha_models.py   (원작 raw 는 읽기만)
"""
import glob
import os
import re
import site
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
WORK = os.path.abspath(os.path.join(HERE, '..', '..', '..', '..'))   # 03.Dev/ghostx/tools/data → 작업 폴더
KR = os.path.join(WORK, '02.Content', '00.Blender', '00.원본모델')
RAW = os.path.join(KR, 'raw')
OUT = os.path.join(KR, 'glb', 'NPC')

# -I 로 돌려도 numpy · PIL(사용자 site-packages)을 쓰도록
usp = site.getusersitepackages()
if usp and usp not in sys.path:
    sys.path.append(usp)
sys.path.insert(0, os.path.join(KR, 'tools'))
import smd2gltf  # noqa: E402


def read_text(p):
    b = open(p, 'rb').read()
    for enc in ('utf-8', 'cp949'):
        try:
            return b.decode(enc)
        except UnicodeDecodeError:
            pass
    return b.decode('cp949', 'replace')


def npc_looks():
    """한국판 · 중국판 장면 파일의 CHAINFO 첫 칸 중 NPC 모습(0x413420: % 100000 > 30000)인 것 → NPC 번호 집합"""
    looks = set()
    for base in (RAW, os.path.join(WORK, '02.Content', '00.Blender', '02.중국판원본모델', 'raw')):
        for p in glob.glob(os.path.join(base, 'EventScene', 'es*.xml')):
            for m in re.finditer(r'CHAINFO\s+(-?\d+)', read_text(p)):
                a = int(m.group(1)) % 100000
                if a > 30000:
                    looks.add(a % 10000)
    return sorted(looks)


def main():
    tex = {}
    for f in glob.glob(os.path.join(RAW, '**', '*'), recursive=True):
        if f.lower().endswith(('.png', '.bmp', '.jpg', '.tga')):
            tex.setdefault(os.path.basename(f).lower(), f)
    errors = 0
    for n in npc_looks():
        smd = os.path.join(RAW, 'NPC', 'n%05d.smd' % n)
        own = os.path.join(RAW, 'Animation', 'n%05d.sap' % n)
        nx = os.path.join(RAW, 'Animation', 'nx%05d.sap' % n)
        if not os.path.exists(smd) or not os.path.exists(nx):
            print(f'[gen_scene_cha_models] 오류: NPC 모습 {n} — {"메시 " + smd if not os.path.exists(smd) else ""} {"동작 " + nx if not os.path.exists(nx) else ""} 없음')
            errors += 1
            continue
        out = os.path.join(OUT, 'nx%05d.glb' % n)
        saps = [s for s in (own, nx) if os.path.exists(s)]
        notes = smd2gltf.export_parts(out, [('n%05d' % n, smd)], tex, saps, None)
        print(f'  nx{n:05d}.glb ← n{n:05d}.smd + {" + ".join(os.path.basename(s) for s in saps)} ({os.path.getsize(out):,} 바이트){" · " + "; ".join(notes) if notes else ""}')
    if errors:
        sys.exit(1)


if __name__ == '__main__':
    main()
