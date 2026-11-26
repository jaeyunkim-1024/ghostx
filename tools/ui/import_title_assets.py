"""원작 시작화면·캐릭터 선택 자료를 Unity 로 반입 (리포 밖 원작 에셋 → gitignore 된 Unity 폴더).

사용: python -I tools/ui/import_title_assets.py
  - 그림: 02.Content/00.Blender/00.원본모델/raw/interface 의 main_button.png · m_1.png · m_3.png · inven_01.png
          → client/GhostXClient/Assets/_Project/Art/OriginalUI/Resources/GhostXOriginalUI/
  - 동영상: 99.AS-IS Client/GhostX/video/*.bik (Bink 1) → H.264 mp4 (Unity VideoPlayer 는 bik 를 못 읽음)
          → client/GhostXClient/Assets/StreamingAssets/GhostXVideo/
    ffmpeg 필요 (PATH). 원작 에셋은 JoyCity 소유 — 두 폴더 모두 .gitignore.
근거·화면 구성: 01.Rebuild/03.원작_동작_분석/07-시작화면_진입흐름.md
"""
import os, shutil, subprocess, sys

HERE = os.path.dirname(os.path.abspath(__file__))
DEV = os.path.normpath(os.path.join(HERE, '..', '..'))            # 03.Dev/ghostx
WS = os.path.normpath(os.path.join(DEV, '..', '..'))              # 워크스페이스 루트
RAW_UI = os.path.join(WS, '02.Content', '00.Blender', '00.원본모델', 'raw', 'interface')
VIDEO = os.path.join(WS, '99.AS-IS Client', 'GhostX', 'video')
ASSETS = os.path.join(DEV, 'client', 'GhostXClient', 'Assets')
OUT_UI = os.path.join(ASSETS, '_Project', 'Art', 'OriginalUI', 'Resources', 'GhostXOriginalUI')
OUT_VID = os.path.join(ASSETS, 'StreamingAssets', 'GhostXVideo')

PNGS = ['main_button.png', 'm_1.png', 'm_3.png', 'inven_01.png']
# 원작 순서: logo(JCE·Team F5) → GX2_rating(12세 안내) → lobby(시작화면 배경 반복) → ghostx_gstar(게임시작 뒤 로고 없는 돔) / intro(동영상 메뉴)
BIKS = ['logo', 'GX2_rating', 'lobby', 'ghostx_gstar', 'intro']


def main():
    os.makedirs(OUT_UI, exist_ok=True)
    os.makedirs(OUT_VID, exist_ok=True)
    for p in PNGS:
        src = os.path.join(RAW_UI, p)
        if not os.path.isfile(src):
            sys.exit(f'없음: {src}')
        shutil.copyfile(src, os.path.join(OUT_UI, p))
        print('그림', p)
    for b in BIKS:
        src = os.path.join(VIDEO, b + '.bik')
        dst = os.path.join(OUT_VID, b + '.mp4')
        if not os.path.isfile(src):
            sys.exit(f'없음: {src}')
        cmd = ['ffmpeg', '-loglevel', 'error', '-y', '-i', src,
               '-c:v', 'libx264', '-pix_fmt', 'yuv420p', '-crf', '18', '-preset', 'slow',
               '-c:a', 'aac', '-b:a', '160k', dst]
        subprocess.run(cmd, check=True)
        print('동영상', b, os.path.getsize(dst) // 1024, 'KB')


if __name__ == '__main__':
    main()
