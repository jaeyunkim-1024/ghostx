"""원작 사운드를 Unity 로 반입 (리포 밖 원작 에셋 → gitignore 된 Unity 폴더) + 동작 이벤트 표 생성.

사용: python -I tools/ui/import_sounds.py [--force]
  - 소리: 한국판 Sound.pak 추출물 02.Content/00.Blender/00.원본모델/raw/Sound/*.mp3 (415개)
      → client/GhostXClient/Assets/_Project/Audio/Resources/GhostXSound/<이름>.mp3 (형식 변환 없음, Unity 가 mp3 를 그대로 읽음)
      manifest.txt = 반입한 소리 이름 목록 (GxAudio 가 "원작에 그 소리가 있는지" 판단에 씀)
  - 표: Assets/_Project/Audio/Resources/GhostXSoundData/anim_footprint.txt
      원작 sap 의 footprint 프레임 이벤트 (클립 길이에 대한 비율). "c10001_CA_X_RUN 0.455 0.955"
      원작 exe(중국판 0x41d2d1)는 footprint 이벤트 때 c_run_1/2/3 을 재생 — GxAnimSound 가 이 시각에 맞춰 재생.
  - 표: Assets/_Project/Audio/Resources/GhostXSoundData/anim_atk.txt  (#70 2026-12-05)
      원작 sap 의 atk(타격 프레임) 이벤트 — 대검 총 형태 연타 CA_X_B_ATK_1~5 만, 남(c10003)·여(c20003) 따로. "c10003_CA_X_B_ATK_1 0.125"
      원작 exe(중국판 0x41c8ac~0x41d0ee)는 atk 이벤트 때 클립이 CA_X_B_ATK_1~5 면 atk_3_9(0x41d05e), CA_X_B_ATK_5 면 ask_3_0_2 추가
      (0x41d076~0x41d0ee) 를 0x41e470(음량 1.0)로 냄 — GxAnimSound 가 이 시각에 맞춰 재생.
근거: 01.Rebuild/03.원작_동작_분석/10-사운드.md. 원작 에셋은 JoyCity 소유 — 소리 폴더는 .gitignore (표는 숫자만이라 커밋).
"""
import os, re, shutil, struct, sys

HERE = os.path.dirname(os.path.abspath(__file__))
DEV = os.path.normpath(os.path.join(HERE, '..', '..'))
WS = os.path.normpath(os.path.join(DEV, '..', '..'))
RAW = os.path.join(WS, '02.Content', '00.Blender', '00.원본모델', 'raw')
RAW_SND = os.path.join(RAW, 'Sound')
RAW_ANIM = os.path.join(RAW, 'Animation')
AUDIO = os.path.join(DEV, 'client', 'GhostXClient', 'Assets', '_Project', 'Audio', 'Resources')
OUT_SND = os.path.join(AUDIO, 'GhostXSound')
OUT_DATA = os.path.join(AUDIO, 'GhostXSoundData')

# 캐릭터 동작 세트 (남 c1000N·여 c2000N, 로비 c11000·c21000)
# atk 이벤트 표 대상 = 대검 총 형태 연타 클립 (원작 0x41d05e 가 소리를 내는 클립 이름과 같음)
ATK_CLIP = re.compile(r'^CA_X_B_ATK_[1-5]$')
ATK_SAPS = ['c10003', 'c20003']

SAPS = ['c10000', 'c10001', 'c10002', 'c10003', 'c10004', 'c10005',
        'c20000', 'c20001', 'c20002', 'c20003', 'c20004', 'c20005', 'c11000', 'c21000']


def sap_events(path):
    """tools/anim/sapev.py 와 같은 해석: 클립 머리(이름 뒤 fps·frames) + 이벤트(이름 앞 4바이트 float = 클립 길이 비율)"""
    b = open(path, 'rb').read()
    heads = [(m.start(), m.group().decode()) for m in
             re.finditer(rb'(?<![A-Za-z_])(?:CA|XA|MA|NA)_[A-Z0-9_]+\x00', b)]
    out = []
    for k, (o, n) in enumerate(heads):
        n = n.rstrip('\x00')
        fps = struct.unpack_from('<f', b, o + 69)[0]
        fr = struct.unpack_from('<i', b, o + 73)[0]
        if not (5 < fps < 120 and 0 < fr < 2000):
            continue
        end = heads[k + 1][0] if k + 1 < len(heads) else len(b)
        reg = b[o + 77:min(end, o + 77 + 3000)]
        evs = []
        for m in re.finditer(rb'[A-Za-z_][A-Za-z0-9_ ]{1,40}\x00', reg):
            t = m.group()[:-1].decode()
            p = m.start()
            if p < 4:
                continue
            f = struct.unpack_from('<f', reg, p - 4)[0]
            if 0 <= f <= 1.0001:
                evs.append((round(f, 4), t))
        out.append((n, evs))
    return out


def main():
    force = '--force' in sys.argv
    if not os.path.isdir(RAW_SND):
        sys.exit(f'원작 소리 폴더 없음: {RAW_SND}')
    os.makedirs(OUT_SND, exist_ok=True)
    os.makedirs(OUT_DATA, exist_ok=True)
    names = []
    copied = 0
    for fn in sorted(os.listdir(RAW_SND)):
        if not fn.lower().endswith('.mp3'):
            continue
        name = os.path.splitext(fn)[0].lower()
        names.append(name)
        dst = os.path.join(OUT_SND, name + '.mp3')
        src = os.path.join(RAW_SND, fn)
        if force or not os.path.exists(dst) or os.path.getsize(dst) != os.path.getsize(src):
            shutil.copyfile(src, dst)
            copied += 1
    with open(os.path.join(OUT_SND, 'manifest.txt'), 'w', encoding='utf-8', newline='\n') as f:
        f.write('\n'.join(names) + '\n')

    lines = ['# 원작 sap footprint 이벤트 (클립 길이 비율). tools/ui/import_sounds.py 가 생성 — 손으로 고치지 말 것']
    for s in SAPS:
        p = os.path.join(RAW_ANIM, s + '.sap')
        if not os.path.exists(p):
            print('sap 없음:', p)
            continue
        for clip, evs in sap_events(p):
            fp = sorted({e for e, t in evs if t in ('footprint', 'footpirnt')})
            if fp:
                lines.append(f'{s}_{clip} ' + ' '.join(f'{x:g}' for x in fp))
    with open(os.path.join(OUT_DATA, 'anim_footprint.txt'), 'w', encoding='utf-8', newline='\n') as f:
        f.write('\n'.join(lines) + '\n')

    # #70: 타격 프레임(atk) 이벤트 — 대검 총 형태 연타 1~5타, 남녀 따로. 하나라도 빠지면 실패(몰래 빈 표 금지)
    atk = ['# 원작 sap atk(타격 프레임) 이벤트 (클립 길이 비율) — 대검 총 형태 연타 CA_X_B_ATK_1~5, 남 c10003 · 여 c20003.'
           ' tools/ui/import_sounds.py 가 생성 — 손으로 고치지 말 것']
    missing = []
    for s in ATK_SAPS:
        p = os.path.join(RAW_ANIM, s + '.sap')
        if not os.path.exists(p):
            sys.exit(f'sap 없음: {p} — atk 이벤트 표를 못 만듦')
        got = {}
        for clip, evs in sap_events(p):
            if ATK_CLIP.match(clip):
                at = sorted({e for e, t in evs if t == 'atk'})
                if at:
                    got[clip] = at
        for n in range(1, 6):
            clip = f'CA_X_B_ATK_{n}'
            if clip not in got:
                missing.append(f'{s}_{clip}')
            else:
                atk.append(f'{s}_{clip} ' + ' '.join(f'{x:g}' for x in got[clip]))
    if missing:
        sys.exit('atk 이벤트 없음: ' + ', '.join(missing))
    with open(os.path.join(OUT_DATA, 'anim_atk.txt'), 'w', encoding='utf-8', newline='\n') as f:
        f.write('\n'.join(atk) + '\n')
    print(f'소리 {len(names)}개 (새로 복사 {copied}) → {OUT_SND}')
    print(f'footprint 표 {len(lines) - 1}줄 → {OUT_DATA}')
    print(f'atk 표 {len(atk) - 1}줄 → {OUT_DATA}')


if __name__ == '__main__':
    main()
