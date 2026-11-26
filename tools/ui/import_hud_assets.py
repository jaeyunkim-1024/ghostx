"""원작 인게임 HUD 자료를 Unity 로 반입 (리포 밖 원작 에셋 → gitignore 된 Unity 폴더).

사용: python -I tools/ui/import_hud_assets.py [--no-upscale] [--force]
  - 그림: raw/interface 의 HUD 텍스처 → Assets/_Project/Art/OriginalUI/Resources/GhostXOriginalUI/hud/
    고해상도 화면에서 선명하게: Real-ESRGAN x4plus-anime (사용자가 캐릭터 텍스처 업스케일 'A' 로 고른 모델) ×4 → lanczos 로 ×2 로 줄임.
    업스케일 도구가 없거나 실패하면 원본 그대로 복사. 원본 크기는 manifest.txt 에 남겨 좌표를 맞춤 (HudArt).
  - 원작 xml (userbar·pet_skill·chat·quick·progressquest·phone_menu·phone_minimap·enemybar·guide·msgbox): euc-kr → utf-8 로 hud/xml/*.xml
  - 요괴병기 초상 시트: 한국판 pet_list1~2 → pet_list1~2, 중국판 pet_list1~5 → cn_pet_list1~5.
    어느 요괴병기가 어느 시트·칸인지는 여기서 정하지 않음 → data/arm_assets.csv (tools/data/gen_arm_assets.py) 가 유일한 표
  - 스킬 아이콘 시트: 한국판 skill_icon(_dark) → skill_icon(_dark), 중국판 skill_icon(_dark)·skill_icon1(_dark1) → cn_ 를 붙인 키.
    어느 스킬이 어느 시트·칸인지는 여기서 정하지 않음 → data/skill_assets.csv (tools/data/gen_skill_assets.py) 가 유일한 표
  - 표: minimap.txt (맵 id → 미니맵 그림·칸·이름, interface/list_minimap.xml)
근거: 01.Rebuild/03.원작_동작_분석/09-인게임_HUD.md. 원작 에셋은 JoyCity 소유 — 출력 폴더는 .gitignore.
"""
import csv, os, re, shutil, struct, subprocess, sys, tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
DEV = os.path.normpath(os.path.join(HERE, '..', '..'))
WS = os.path.normpath(os.path.join(DEV, '..', '..'))
RAW_UI = os.path.join(WS, '02.Content', '00.Blender', '00.원본모델', 'raw', 'interface')
CN_RAW_UI = os.path.join(WS, '02.Content', '00.Blender', '02.중국판원본모델', 'raw', 'interface')
UPSCALER = os.path.join(WS, '02.Content', '00.Blender', '03.업스케일', '_tool', 'realesrgan', 'realesrgan-ncnn-vulkan.exe')
OUT = os.path.join(DEV, 'client', 'GhostXClient', 'Assets', '_Project', 'Art', 'OriginalUI', 'Resources', 'GhostXOriginalUI', 'hud')

TEXTURES = [
    'ghost-x_main.png', 'ghost-x_ic2.png', 'pet_list1.png', 'pet_list2.png',
    'petbank_01.png', 'petbank_02.png', 'skill_icon.png', 'skill_icon_dark.png',
    'yogeect_01.png', 'yogeect_03.png', 'inven_01.png', 'cash_01.png',
    'icon_item_01.png', 'icon_mob.png',
    'info.png',   # 출구·조사·대화 안내 「D 나간다/들어간다/조사한다/맵선택/대화한다」 (guide.xml, 200×85 칸)
    'minimap_pic1.png', 'minimap_pic2.png', 'minimap_pic3.png', 'minimap_pic4.png',
    'minimap_pic5.png', 'minimap_pic6.png', 'minimap_dungeon1.png',
    'm_1.png',   # 공용 단추 (예·아니오·확인·취소 …) — 메시지 상자 msgbox.xml = 원작 사망 창
    # 큐브·요혼 연성 창 petmake.xml (CUBE 2026-11-26): 관·막대·단추·후보 아이콘 = yogeBtn, 큐브·요혼 아이콘 = icon_item_02
    # (칸은 data/cubes.csv · souls.csv png 가 정함, 검사 tools/data/check_cube_assets.py)
    'yogebtn.png', 'icon_item_02.png', 'icon_item_03.png',   # icon_item_03 = 슈퍼큐브 (png "10 31")
    # 처치 녹색 구슬 = 요괴병기 경험치 (16-요괴병기_경험치_레벨.md): 초록 soul4+soul2, 빨강 soul3+soul1, 시트 4×4 첫 칸
    'soul1.png', 'soul2.png', 'soul3.png', 'soul4.png',
    'combo.png',   # userbar SPR_CLICK "CLICK!!" (진화 단추 안내, 16-요괴병기_경험치_레벨.md)
    # NPC 대화창 dlg.xml·상점 shop.xml·개수 창 item_divide.xml (NPC 제노바 2026-11-26, 15-NPC_제노바.md): 선택지 바탕·커서 = yogeect_02
    'yogeect_02.png',
    # 요괴병기 메뉴 관리(petbank)·합성(petcombine) 창 — 고른 칸 테두리 EQUIPSEL = phone.png (18-요괴병기_메뉴.md)
    'phone.png',
    # 머리 위 HP 막대 (원작 영상 xcsyicgiPtw 3:08 측정 · 중국판 exe 0x6d3992 "infoBar.png"): 128×2 가로 그라데이션
    # infobar = 몬스터 빨강→주황, infobar_01 = 캐릭터 파랑, infobar_02 = 검은 바탕 (13-타격_연출_영상분석.md §6)
    'infobar.png', 'infobar_01.png', 'infobar_02.png',
]
# 중국판 출신 요괴병기 초상 (원본 이름 → 클라 키). 한국판 시트와 이름이 같아 cn_ 를 붙임
CN_TEXTURES = [(f'pet_list{i}.png', f'cn_pet_list{i}.png') for i in range(1, 6)] + [
    # 중국판 출신 스킬 아이콘 (FIX-7) — 칸은 data/skill_assets.csv
    (n, 'cn_' + n) for n in ('skill_icon.png', 'skill_icon_dark.png', 'skill_icon1.png', 'skill_icon_dark1.png')] + [
    # 중국판 출신 GX-Seed 아이콘 (data/arm_items.csv origin CN, 18-요괴병기_메뉴.md)
    ('icon_item_02.png', 'cn_icon_item_02.png')]
XMLS = ['userbar.xml', 'pet_skill.xml', 'chat.xml', 'quick.xml', 'progressquest.xml',
        'phone_menu.xml', 'phone_minimap.xml', 'enemybar.xml', 'guide.xml',
        'msgbox.xml',   # 공용 메시지 상자 (사망 창: 부활 아이템 물음·구원 대기·후송 안내)
        'petmake.xml',  # 요괴병기 연성 창 (큐브·요혼, 14-큐브_요혼.md)
        'pet_menu.xml',  # 요괴병기 메뉴 위 막대 (생성·연성·합성·관리 탭 — 연성 창이 이 메뉴의 둘째 탭)
        'dlg.xml', 'shop.xml', 'item_divide.xml',  # NPC 대화창·상점·개수 창 (15-NPC_제노바.md)
        # 요괴병기 메뉴 생성·합성·관리 탭 + 이름 변경 + 환원 요혼 보상 창 (18-요괴병기_메뉴.md)
        'pet_create.xml', 'petcombine.xml', 'petbank.xml', 'pet_name.xml', 'rebatemsg.xml',
        'phone_petinfo.xml']  # 요괴병기 속성 창 (G · 휴대폰 메뉴 PETINFO): LV·NEXT·공격력·스킬 개방 레벨 (16-요괴병기_경험치_레벨.md)


def png_size(path):
    with open(path, 'rb') as f:
        b = f.read(24)
    return struct.unpack('>II', b[16:24])


def upscale2(src, dst):
    """x4plus-anime ×4 → lanczos ×0.5 = ×2. 실패하면 False"""
    if not os.path.isfile(UPSCALER) or shutil.which('ffmpeg') is None:
        return False
    w, h = png_size(src)
    if min(w, h) < 16:
        # 아주 얇은 그림(예: HP 막대 infobar 128×2 가로 그라데이션)은 Real-ESRGAN 이 무늬를 지어내 색이 깨짐
        # (2026-11-26 확인: 128×2 → 초록·검정 얼룩) → 같은 ×2 를 화소 보간(가로 bilinear, 세로 그대로 복제)으로
        r = subprocess.run(['ffmpeg', '-loglevel', 'error', '-y', '-i', src, '-vf',
                            'format=rgba,scale=iw*2:ih:flags=bilinear,scale=iw:ih*2:flags=neighbor', '-pix_fmt', 'rgba', dst])
        return r.returncode == 0 and os.path.isfile(dst)
    with tempfile.TemporaryDirectory() as td:
        x4 = os.path.join(td, 'x4.png')
        r = subprocess.run([UPSCALER, '-i', src, '-o', x4, '-n', 'realesrgan-x4plus-anime', '-s', '4', '-f', 'png'],
                           cwd=os.path.dirname(UPSCALER), capture_output=True)
        if r.returncode != 0 or not os.path.isfile(x4):
            return False
        # 투명도는 원본에서 가져와 ×2 로 키워 붙임: Real-ESRGAN 이 그림에 따라 알파를 버려(예: pet_list2 → 전부 불투명)
        # 요괴병기 초상이 네모 상자로 보였음 (2026-11-26). 색은 업스케일 결과, 알파는 원본 lanczos ×2
        r = subprocess.run(['ffmpeg', '-loglevel', 'error', '-y', '-i', x4, '-i', src, '-filter_complex',
                            '[0:v]scale=iw/2:ih/2:flags=lanczos,format=rgb24[c];'
                            '[1:v]format=rgba,alphaextract,scale=iw*2:ih*2:flags=lanczos[a];'
                            '[c][a]alphamerge,format=rgba', '-pix_fmt', 'rgba', dst])
        return r.returncode == 0 and os.path.isfile(dst)


def main():
    up = '--no-upscale' not in sys.argv
    force = '--force' in sys.argv   # 없으면 이미 업스케일된 그림(원본보다 새 파일)은 다시 만들지 않음
    os.makedirs(os.path.join(OUT, 'xml'), exist_ok=True)
    manifest = []
    jobs = [(os.path.join(RAW_UI, n), n) for n in TEXTURES] + [(os.path.join(CN_RAW_UI, a), b) for a, b in CN_TEXTURES]
    for src, name in jobs:
        if not os.path.isfile(src):
            print('없음(건너뜀):', src)
            continue
        w, h = png_size(src)
        dst = os.path.join(OUT, name)
        if not force and os.path.isfile(dst) and os.path.getmtime(dst) >= os.path.getmtime(src) and png_size(dst) != (w, h):
            manifest.append(f'{os.path.splitext(name)[0]} {w} {h}')
            print('그림', name, '→ 이미 업스케일됨 (건너뜀, --force 로 다시)')
            continue
        done = up and upscale2(src, dst)
        if not done:
            shutil.copyfile(src, dst)
        manifest.append(f'{os.path.splitext(name)[0]} {w} {h}')
        print('그림', name, f'{w}x{h}', '→ ×2 업스케일' if done else '→ 원본')
    with open(os.path.join(OUT, 'manifest.txt'), 'w', encoding='utf-8', newline='\n') as f:
        f.write('\n'.join(manifest) + '\n')

    for x in XMLS:
        s = open(os.path.join(RAW_UI, x), 'rb').read().decode('cp949', 'replace')
        s = re.sub(r'<\?xml[^>]*\?>', '<?xml version="1.0" encoding="utf-8"?>', s, count=1)
        with open(os.path.join(OUT, 'xml', x), 'w', encoding='utf-8', newline='\n') as f:
            f.write(s)
        print('xml', x)

    # 요괴병기 초상 칸은 data/arm_assets.csv 가 정함 (2026-11-26: 예전 arm_png.txt 는 한국판 표만 읽고
    # 시트를 8줄로 잘못 나눠 행 10 이상 초상이 두 줄 어긋났음 → 지움)
    old = os.path.join(OUT, 'arm_png.txt')   # 예전 표 지움 (검사 도구 제외 표시)
    for stale in (old, old + '.meta'):
        if os.path.isfile(stale):
            os.remove(stale)
            print('예전 표 지움:', stale)

    # 스킬 아이콘 칸은 data/skill_assets.csv 가 정함 (2026-11-26 FIX-7: 예전 skill_png.txt 는 master png 를
    # 한국판 skill_icon 에서만 잘라, 중국판 출신 스킬이 중국판 좌표로 한국판 시트의 다른 그림을 가리켰음 → 지움)
    for stale in ('skill_png.txt', 'skill_png.txt.meta'):   # 예전 표 지움 (검사 도구 제외 표시)
        sp = os.path.join(OUT, stale)
        if os.path.isfile(sp):
            os.remove(sp)
            print('예전 표 지움:', sp)

    # 미니맵 (list_minimap.xml: img·png="열 행" — 250×120 칸)
    s = open(os.path.join(RAW_UI, 'list_minimap.xml'), 'rb').read().decode('cp949', 'replace')
    rows = re.findall(r'<map id="(\d+)" name="([^"]*)" img="([^"]*)" png="(\d+) (\d+)"', s)
    with open(os.path.join(OUT, 'minimap.txt'), 'w', encoding='utf-8', newline='\n') as f:
        for i, nm, img, c, r in rows:
            f.write(f'{i}\t{img.lower()}\t{c}\t{r}\t{nm}\n')
    print('미니맵', len(rows))


if __name__ == '__main__':
    main()
