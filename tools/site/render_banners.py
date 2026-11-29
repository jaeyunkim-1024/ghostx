"""전시 그림 만들기 — HTML/CSS 템플릿을 헤드리스 Chrome(없으면 Edge)로 찍어 PNG 로.

사용: python -I -X utf8 tools/site/render_banners.py [--prep] [이름 ...]
  --prep : 원작 그림 재료를 다시 만듦 (없으면 자동으로 만듦)
  이름   : 그 그림만 다시 찍음 (예: launcher_hero hero). 없으면 전부.

전시 페이지 = 런처 창 왼쪽 대문 (사용자 2026-11-29 최종): 런처 대문 키 아트 · 합성표/스토리 타일 · 문서 머리 그림,
README(런처 다운로드 페이지)의 키 비주얼 · [런처 다운로드] 버튼. 문구 · 표 데이터는 gen_showcase.py 의 showcase.json.
  - 템플릿: tools/site/banner_src/*.html (+ common.css · params.js, 글꼴 = 클라 Fonts 의 도현체 · Pretendard · Orbitron)
  - 재료:   tools/site/banner_src/_art/ (원작 에셋 — .gitignore). 아래 원본에서 만듦:
      logo.png      원작 로고 = 원작 로비 동영상(lobby.mp4)과 로고 없는 같은 동영상(ghostx_gstar.mp4)의 차이로 오려 낸 뒤 Real-ESRGAN ×4
                    (동영상은 tools/ui/import_title_assets.py 가 원작 video/*.bik 에서 반입)
      scene1~3.png  원작 미션 연출 그림 missionscene (클라 반입 업스케일판 hud/missionscene.png)
      pet_list1.png 원작 요괴병기 초상 시트 (업스케일판)
  - 결과:   docs/showcase/img/<이름>.png (테마 두 벌이면 <이름>_light.png · <이름>_dark.png), 2배 해상도
재료가 없으면 몰래 대체하지 않고 오류로 멈춘다.
"""
import os
import shutil
import subprocess
import sys
import tempfile
import urllib.parse

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.normpath(os.path.join(HERE, '..', '..'))
WS = os.path.normpath(os.path.join(REPO, '..', '..'))
SRC = os.path.join(HERE, 'banner_src')
ART = os.path.join(SRC, '_art')
OUT = os.path.join(REPO, 'docs', 'showcase', 'img')
CLIENT = os.path.join(REPO, 'client', 'GhostXClient', 'Assets')
HUD = os.path.join(CLIENT, '_Project', 'Art', 'OriginalUI', 'Resources', 'GhostXOriginalUI', 'hud')
VIDEO = os.path.join(CLIENT, 'StreamingAssets', 'GhostXVideo')
UPSCALER = os.path.join(WS, '02.Content', '00.Blender', '03.업스케일', '_tool', 'realesrgan', 'realesrgan-ncnn-vulkan.exe')
# Chrome 먼저 — 이 PC 의 Edge 는 헤드리스 --screenshot 이 파일을 안 남김 (2026-11-29 확인)
BROWSERS = [r'C:\Program Files\Google\Chrome\Application\chrome.exe',
            r'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe',
            r'C:\Program Files\Microsoft\Edge\Application\msedge.exe']

# 이름, 템플릿, 폭, 높이, 테마('both' = light·dark 두 벌 / 'dark' = 한 벌), 추가 주소 값
# 전시 페이지 = 런처 창 왼쪽 대문 (사용자 2026-11-29 최종) · README = 런처 다운로드 페이지
SPECS = [
    ('launcher_hero', 'hero.html', 860, 480, 'dark', {'layout': 'l'}),      # 런처 대문 키 아트 (글자 없음 — showcase.json hero.image)
    ('hero', 'hero.html', 880, 460, 'dark', {}),                             # README · showcase.json hero.image_wide
    ('hero_m', 'hero.html', 440, 500, 'dark', {'layout': 'm'}),              # README 폰 폭 (<picture> max-width: 640px) — 지표 줄 뺀 뒤 500 (전시 피드백 W4)
    ('btn_launcher', 'button.html', 320, 72, 'dark', {'v': 'primary', 'label': '런처 다운로드', 'sub': 'WINDOWS · GhostXLauncher.exe'}),
    ('guide_combine', 'panel.html', 430, 210, 'dark', {'k': 'combine', 'en': 'COMBINE', 'title': '요괴병기 합성표', 'sub': '합성 45개 · 생성 101종'}),
    ('guide_story', 'panel.html', 430, 210, 'dark', {'k': 'story', 'en': 'STORY', 'title': '대략적인 스토리', 'sub': '서울 · 빼마 · 히말라야'}),
    ('head_combine', 'panel.html', 880, 220, 'dark', {'k': 'combine', 'mode': 'nogo', 'en': 'YOKAI WEAPON · COMBINE', 'title': '요괴병기 합성표', 'sub': '1차 · 한국판 — 합성 45개 · 생성 101종'}),
    ('head_story', 'panel.html', 880, 220, 'dark', {'k': 'story', 'mode': 'nogo', 'en': 'STORY · PART 1', 'title': '대략적인 스토리', 'sub': '서울에서 빼마, 히말라야까지 — 원작 이야기 그대로'}),
]


def fail(msg):
    print(f'[오류] {msg}', file=sys.stderr)
    sys.exit(1)


def need(path, hint):
    if not os.path.exists(path):
        fail(f'없음: {path}\n  {hint}')
    return path


def run(cmd):
    r = subprocess.run(cmd, capture_output=True, text=True, encoding='utf-8', errors='replace')
    if r.returncode != 0:
        fail(f'명령 실패 ({r.returncode}): {" ".join(cmd[:3])} …\n{r.stderr[-1500:]}')
    return r


def manifest():
    m = {}
    with open(need(os.path.join(HUD, 'manifest.txt'), '먼저 python -I tools/ui/import_hud_assets.py'), encoding='utf-8') as f:
        for line in f:
            p = line.split()
            if len(p) >= 3:
                m[p[0]] = (int(p[1]), int(p[2]))
    return m


def png_size(path):
    with open(path, 'rb') as f:
        b = f.read(24)
    return int.from_bytes(b[16:20], 'big'), int.from_bytes(b[20:24], 'big')


def crop_sheet(key, x, y, w, h, out, m):
    """원작 좌표(원작 시트 크기 기준)로 업스케일 시트를 잘라 저장"""
    src = need(os.path.join(HUD, key + '.png'), 'import_hud_assets.py 반입 목록 확인')
    ow, oh = m[key]
    sw, sh = png_size(src)
    s = sw / ow
    run(['ffmpeg', '-v', 'error', '-y', '-i', src, '-vf', f'crop={round(w*s)}:{round(h*s)}:{round(x*s)}:{round(y*s)}', out])


def prep():
    if shutil.which('ffmpeg') is None:
        fail('ffmpeg 가 PATH 에 없음 (원작 그림 재료를 만들 때 필요)')
    os.makedirs(ART, exist_ok=True)
    m = manifest()
    print('재료: 원작 로고 (로비 동영상 차이 → Real-ESRGAN ×4)')
    lobby = need(os.path.join(VIDEO, 'lobby.mp4'), '먼저 python -I tools/ui/import_title_assets.py (원작 동영상 반입)')
    gstar = need(os.path.join(VIDEO, 'ghostx_gstar.mp4'), '먼저 python -I tools/ui/import_title_assets.py')
    need(UPSCALER, 'Real-ESRGAN (02.Content/00.Blender/03.업스케일/_tool) 이 필요')
    with tempfile.TemporaryDirectory() as td:
        a, b = os.path.join(td, 'a.png'), os.path.join(td, 'b.png')
        run(['ffmpeg', '-v', 'error', '-y', '-ss', '2.5', '-i', lobby, '-frames:v', '1', a])
        run(['ffmpeg', '-v', 'error', '-y', '-ss', '2.5', '-i', gstar, '-frames:v', '1', b])
        rgb, mask, rgb4 = os.path.join(td, 'rgb.png'), os.path.join(td, 'mask.png'), os.path.join(td, 'rgb4.png')
        # 로고 칸(12세 표시 · 저작권 줄 제외), 차이 > 16 → 작은 점 지우기(열림) → 구멍 메우기(닫힘)
        morph = ','.join(['erosion'] * 2 + ['dilation'] * 7 + ['erosion'] * 5)
        run(['ffmpeg', '-v', 'error', '-y', '-i', a, '-i', b, '-filter_complex',
             f"[0]crop=450:295:70:10,split[a][c];[1]crop=450:295:70:10[b];[a][b]blend=all_mode=difference,format=gray,"
             f"lut=y='if(gt(val\\,16)\\,255\\,0)',{morph}[m]", '-map', '[c]', rgb, '-map', '[m]', mask])
        run([UPSCALER, '-i', rgb, '-o', rgb4, '-n', 'realesrgan-x4plus-anime', '-s', '4', '-f', 'png'])
        run(['ffmpeg', '-v', 'error', '-y', '-i', rgb4, '-i', mask, '-filter_complex',
             "[1]scale=1800:1180:flags=bicubic,gblur=sigma=1.6,lut=y='clip((val-60)*1.6\\,0\\,255)'[m];[0][m]alphamerge",
             os.path.join(ART, 'logo.png')])
    print('재료: 미션 연출 그림 · 초상 시트')
    for i, (x, y) in enumerate([(0, 0), (456, 0), (0, 170)], 1):
        crop_sheet('missionscene', x, y, 456, 170, os.path.join(ART, f'scene{i}.png'), m)
    shutil.copyfile(need(os.path.join(HUD, 'pet_list1.png'), 'import_hud_assets.py'), os.path.join(ART, 'pet_list1.png'))


def browser():
    for b in BROWSERS:
        if os.path.exists(b):
            return b
    fail('Edge · Chrome 을 찾지 못함')


def shoot(exe, name, tpl, w, h, theme, extra, profile):
    q = dict(extra)
    q['theme'] = theme
    url = 'file:///' + os.path.join(SRC, tpl).replace('\\', '/') + '?' + urllib.parse.urlencode(q)
    out = os.path.join(OUT, name + ('' if theme is None else '') + '.png')
    for attempt in (1, 2):   # 헤드리스 Chrome 이 가끔 끝나지 않음 → 60초 뒤 새 프로필로 한 번 더, 그래도 안 되면 오류
        prof = os.path.join(profile, f'{name}_{attempt}')
        try:
            r = subprocess.run([exe, '--headless=new', '--disable-gpu', '--hide-scrollbars', '--force-device-scale-factor=2',
                                '--default-background-color=00000000', f'--window-size={w},{h}', '--virtual-time-budget=4000',
                                '--allow-file-access-from-files', f'--user-data-dir={prof}', f'--screenshot={out}', url],
                               capture_output=True, timeout=60)
            if r.returncode == 0 and os.path.exists(out):
                break
        except subprocess.TimeoutExpired:
            print(f'  {name}: 브라우저가 60초 안에 끝나지 않음 (시도 {attempt})')
    else:
        fail(f'{name}: 스크린샷 실패')
    ow, oh = png_size(out)
    if (ow, oh) != (w * 2, h * 2):
        fail(f'{name}: 찍힌 크기 {ow}×{oh} 가 기대 {w*2}×{h*2} 와 다름')
    print(f'  {os.path.relpath(out, REPO)}  {ow}×{oh}')


def main():
    args = sys.argv[1:]
    if '--prep' in args or not os.path.exists(os.path.join(ART, 'logo.png')):
        prep()
    names = [a for a in args if not a.startswith('--')]
    unknown = set(names) - {s[0] for s in SPECS}
    if unknown:
        fail(f'모르는 그림 이름: {sorted(unknown)}')
    os.makedirs(OUT, exist_ok=True)
    exe = browser()
    print(f'찍기: {exe}')
    with tempfile.TemporaryDirectory() as profile:
        for name, tpl, w, h, themes, extra in SPECS:
            if names and name not in names:
                continue
            if themes == 'both':
                for t in ('light', 'dark'):
                    shoot(exe, f'{name}_{t}', tpl, w, h, t, extra, profile)
            else:
                shoot(exe, name, tpl, w, h, 'dark', extra, profile)
    print(f'출력: {OUT}')


if __name__ == '__main__':
    main()
