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
    # 요괴병기 스킬 트리 창 pet_skill_tree.xml + 속성 창 스킬트리 단추 (21-요괴병기_스킬트리.md): 판·칸 틀·선·글자·제목 = skilltree, 바탕 = skilltree_eyes
    'skilltree.png', 'skilltree_eyes.png',
    # MAPUI (23-원작_UI_창.md): 시티맵 zone_seoul/tibet · 월드맵 worldzone · 보스 정보 · HP 경고 · 도움말 ghelp · 시스템 메뉴 · 미니맵 겹 그림
    'm_zone_base.png', 'm_zone_tibetbase.png', 'm_zone_btn.png', 'm_zone_pic.png', 'base_01.png', 'base_02.png', 'imsi_01.png',
    'worldzone_bg.png', 'worldzone_btn.png', 'worldzone_cloud.png', 'worldzone_seoul.png', 'worldzone_tibet.png', 'worldzone_island.png',
    'bosspic.png', 'hpwarn.png', 'ghelp_1.png', 'ghelp_2.png', 'ghelp_3.png', 'ghelp_4.png', 'ghelp_5.png', 'ghelp_6.png',
    'help_butt.png', 'm_3.png', 'minimap_layer.png',
    # MAPUI 시티맵 미션 정보 창 mission.xml (23-원작_UI_창.md §4-1): 미션 그림 6×6 칸 (missions.csv png "1 열 행")
    'm_missionpic1.png',
    # SOCIAL (26-거래_친구_마켓_크루.md): 마켓 창 market*.xml 칸·단추 (거래 창 화살표 imsi_01 · 대상 메뉴 yogeect_03 는 위에 있음)
    'market_01.png',
    # BAG (31-가방_창.md): 원작 아이템 아이콘 = items.csv png "열 행" → 시트 icon_item_0(행//11+1) (46px 칸, 출처 판 시트). 한국판 시트 01~06 전부
    'icon_item_04.png', 'icon_item_05.png', 'icon_item_06.png',
    # QFX (27-이벤트장면_트리거_연출.md §3): 미션 안내 화살표 guide.xml arrow1 위 · 2 아래 · 3 왼쪽 · 4 오른쪽 (128×128)
    'arrow1.png', 'arrow2.png', 'arrow3.png', 'arrow4.png',
    # NPCFN (25-NPC_기능.md): 증폭옥 생성 창 makejewel.xml 진행 막대 GUAGE01 (창고·소마·강화 창 그림은 위 시트로 다 있음)
    'pvp_02.png',
    # QUEST (22-퀘스트_시스템.md §5 · §7-4): 퀘스트 대화 쪽 그림 questpic~5 · characterbox (bosspic · icon_item_01~03 은 위에 있음, 칸 = quest_dialogs.csv pic_rect),
    # NPCRecog (256² 4칸: 왼위 노란 ! · 오른위 회색 ? · 왼아래 노란 ?) — QA-41: 원작(중국판 exe 0x537021)은 불러만 놓고 그리지 않음,
    # 머리 위 표시는 입체 글자 메시(NpcQuestMark). 지금 클라 코드는 이 그림을 안 씀 (반입만 남김)
    'questpic.png', 'questpic2.png', 'questpic3.png', 'questpic4.png', 'questpic5.png', 'characterbox.png', 'npcrecog.png',
    # MISSION (30-미션_진행.md · 23 §4): 결과 창 mission_result(block · Mission_reward · EXP 숫자 yogeect_04) · 결과 연출 missionscene ·
    # 미션 제목 mission_title (본편 mission_0~29 · 미궁 migoong_0~15). 파티원 부활 party_rebirth 는 위 petbank_02 · m_1 · yogeect_01
    'block.png', 'mission_reward.png', 'yogeect_04.png', 'missionscene.png',
    # QA-27 감정 표현 머리 위 말풍선 (37 문서 §7 — 중국판 exe 0x72c0c0: 9칸 몸통 16px + 꼬리 18×12)
    'bubble.png',
] + [f'mission_{i}.png' for i in range(30)] + [f'migoong_{i}.png' for i in range(16)] + [
]
# 중국판 출신 요괴병기 초상 (원본 이름 → 클라 키). 한국판 시트와 이름이 같아 cn_ 를 붙임
CN_TEXTURES = [(f'pet_list{i}.png', f'cn_pet_list{i}.png') for i in range(1, 6)] + [
    # 중국판 출신 스킬 아이콘 (FIX-7) — 칸은 data/skill_assets.csv
    (n, 'cn_' + n) for n in ('skill_icon.png', 'skill_icon_dark.png', 'skill_icon1.png', 'skill_icon_dark1.png')] + [
    # 중국판 출신 GX-Seed 아이콘 (data/arm_items.csv origin CN, 18-요괴병기_메뉴.md)
    ('icon_item_02.png', 'cn_icon_item_02.png')] + [
    # BAG (31-가방_창.md): 중국판 출신 아이템 아이콘 시트 전부. 원작 파일 이름은 10번부터 icon_item_010~016 (세 자리) →
    # 클라 키는 CubeAssets 규칙 cn_icon_item_{시트:00} (cn_icon_item_10 …)
    (f'icon_item_{i:02d}.png' if i < 10 else f'icon_item_0{i}.png', f'cn_icon_item_{i:02d}.png') for i in range(1, 17) if i != 2]
XMLS = ['userbar.xml', 'pet_skill.xml', 'chat.xml', 'quick.xml', 'progressquest.xml',
        'phone_menu.xml', 'phone_minimap.xml', 'enemybar.xml', 'guide.xml',
        'msgbox.xml',   # 공용 메시지 상자 (사망 창: 부활 아이템 물음·구원 대기·후송 안내)
        'petmake.xml',  # 요괴병기 연성 창 (큐브·요혼, 14-큐브_요혼.md)
        'pet_menu.xml',  # 요괴병기 메뉴 위 막대 (생성·연성·합성·관리 탭 — 연성 창이 이 메뉴의 둘째 탭)
        'dlg.xml', 'shop.xml', 'item_divide.xml',  # NPC 대화창·상점·개수 창 (15-NPC_제노바.md)
        # 요괴병기 메뉴 생성·합성·관리 탭 + 이름 변경 + 환원 요혼 보상 창 (18-요괴병기_메뉴.md)
        'pet_create.xml', 'petcombine.xml', 'petbank.xml', 'pet_name.xml', 'rebatemsg.xml',
        'phone_petinfo.xml',  # 요괴병기 속성 창 (G · 휴대폰 메뉴 PETINFO): LV·NEXT·공격력·스킬 개방 레벨 (16-요괴병기_경험치_레벨.md)
        'pet_skill_tree.xml',  # 요괴병기 스킬 트리 창 (속성 창 [스킬트리] 단추, 21-요괴병기_스킬트리.md)
        'passive_skill_tree.xml',  # PTREE 캐릭터 패시브 트리 창 (U · 정보 창 [스킬트리], 29-캐릭터_패시브_트리.md) — 그림 yogeect_01 · skilltree(_eyes) · skill_icon(_dark) 은 위에 있음
        # MAPUI (23-원작_UI_창.md): 시티맵 · 월드맵 · 보스 정보 · HP 경고 · 시스템 메시지 · 옵션 · ESC 시스템 메뉴 · 도움말 21쪽
        'zone_seoul.xml', 'zone_tibet.xml', 'worldzone.xml', 'bossinfo.xml', 'hpwarn.xml', 'sysmsg.xml',
        'option.xml', 'gstar_syspop.xml', 'mission.xml'] + [f'ghelp_{i}.xml' for i in range(1, 22)] + [
        # SOCIAL (26-거래_친구_마켓_크루.md): 대상 메뉴 · 거래 · 휴대폰 친구/크루/메시지 탭 · 친구 추가/그룹 · 마켓 4창 · 크루 창
        'targetmenu.xml', 'deal.xml', 'phone_message.xml', 'phone_msgtab31.xml', 'phone_msgtab32.xml',
        'addfriend.xml', 'addgroup.xml', 'movegroup.xml', 'group.xml',
        'market.xml', 'market_buy.xml', 'market_sell.xml', 'market_mypage.xml',
        'phone_crew.xml', 'phone_mgr_crew.xml', 'phone_crew_info.xml', 'crew_name.xml',
        # BAG (31-가방_창.md): 가방 창 · 아이템 설명창 · 캐릭터 정보 + 장비 칸 (Y · 메뉴 INFO)
        'inven.xml', 'tooltip.xml', 'phone_info.xml', 'phone_infoequip.xml',
        # NPCFN (25-NPC_기능.md): NPC 기능 창 — 창고 · 소마분리(+ 입은 옷 5칸) · 증폭옥 생성 · 아이템 강화
        'bank.xml', 'itemsoma.xml', 'itemsomawear.xml', 'makejewel.xml', 'itemenchant.xml',
        # QUEST (22-퀘스트_시스템.md §7-2 · §4-5): 휴대폰 퀘스트 목록 · 상세 · 시간 제한 시계
        'phone_quest.xml', 'phone_questdetail.xml', 'quest_time.xml',
        # MISSION (30-미션_진행.md): 결과 · 랭킹 · 랭킹2 · 결과 연출 3종 · 미션 제목 · 파티원 부활 (mission.xml 은 위 MAPUI 줄)
        'mission_result.xml', 'mission_ranking.xml', 'mission_ranking2.xml',
        'missionscene_complete.xml', 'missionscene_fail.xml', 'missionscene_perfect.xml', 'mission_title.xml', 'party_rebirth.xml',
        # EQUIP (28-장비_능력치_평판_도감.md §6): 명예칭호 변경 창 (그림 yogeect_01 · phone 은 위에 있음)
        'reputation.xml',
        # PARTYQ (36-파티_찾기.md): 파티매칭 창 (그림 market_01 · yogeect_01/02 · petbank_01 · ghost-x_ic2 · inven_01 은 위에 있음)
        'partymatching.xml',
        # QA-27 J 요괴병기 도감 창 · 상세 창 (37 문서 §8 — 그림 yogeect_01 · combo · petbank_01/02 · m_1 · ghost-x_ic2 은 위에 있음)
        'pet_view.xml', 'pet_viewdetail.xml']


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
    # DKEY (34-입장_D_안내.md): 출구 안내 입체 키캡 guide_key.png (info.png 키캡만 판 없이 ×2) — tools/ui/import_guide_key.py
    import importlib.util
    _gks = importlib.util.spec_from_file_location('import_guide_key', os.path.join(HERE, 'import_guide_key.py'))
    _gk = importlib.util.module_from_spec(_gks); _gks.loader.exec_module(_gk)
    _gkl = _gk.build(up, force)
    if _gkl: manifest.append(_gkl)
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

    # MAPUI 미니맵 전체 줄 (같은 id 가 반쪽 section·겹 layer 로 여러 줄, lock=1 = 네비게이션 접속불가) — 23-원작_UI_창.md §3-1
    with open(os.path.join(OUT, 'minimap_full.txt'), 'w', encoding='utf-8', newline='\n') as f:
        n = 0
        for m in re.finditer(r'<map ([^>]*)/?>', s):
            a = dict(re.findall(r'(\w+)="([^"]*)"', m.group(1)))
            # lock=1 (그림 없이 NOMAP "네비게이션 시스템 접속불가", 예 미궁 10010001~0004) 줄도 넣음 — png 없음 (MAPUI 2026-11-28)
            if 'id' not in a or ('png' not in a and a.get('lock') != '1'):
                continue
            c, r = (a.get('png', '0 0').split() + ['0', '0'])[:2]
            f.write('\t'.join([a['id'], a.get('img', '').lower(), c, r, a.get('name', ''),
                               a.get('section', '0'), a.get('layer', '0'), a.get('lock', '0')]) + '\n')
            n += 1
    print('미니맵 전체 줄', n)

    # MAPUI 보스 초상 (list_mob.xml boss="1" png="열 행" → bossPic.png 117px 칸, 23-원작_UI_창.md §1-1). 한국판 원작 번호 기준
    s = open(os.path.join(RAW_UI, 'list_mob.xml'), 'rb').read().decode('cp949', 'replace')
    with open(os.path.join(OUT, 'bosspic.txt'), 'w', encoding='utf-8', newline='\n') as f:
        n = 0
        for m in re.finditer(r'<mob ([^>]*)/?>', s):
            a = dict(re.findall(r'(\w+)="([^"]*)"', m.group(1)))
            if a.get('boss') != '1' or 'png' not in a:
                continue
            c, r = (a['png'].split() + ['0', '0'])[:2]
            f.write(f"{a['id']}\t{c}\t{r}\n")
            n += 1
    print('보스 초상', n)


if __name__ == '__main__':
    main()
