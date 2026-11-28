"""DKEY: 출구 안내 「D 들어간다」의 원작 입체 키캡 그림 반입 (원작 info.png → 판 없이 키캡만, ×2 업스케일).

사용: python -I tools/ui/import_guide_key.py [--no-upscale] [--force]
  (import_hud_assets.py 도 같은 build() 를 불러 manifest 에 넣음 — 따로 돌릴 때는 manifest.txt 의 guide_key 줄만 고침)

원작 근거 (01.Rebuild/03.원작_동작_분석/34-입장_D_안내.md):
  - 한국판 raw/interface/info.png 512×512, guide.xml ID_GUIDE_SPR_GUIDE 칸 200×85, 5줄(나간다·들어간다·조사한다·맵선택·대화한다) × 2열.
  - 칸 = 흰 반투명 판(흰 255 · 알파 128) + 흰 테두리 + 연두 입체 D 키캡(그림자 포함) + 검은 글자.
  - 두 열은 키캡 기울기만 다른 두 장 (왼쪽 열 키캡 30..81×16..65, 오른쪽 열 31..80×19..67 — 칸 기준). 글자는 같음.
  - 키캡은 줄마다 같은 그림 (1·3줄 완전히 같음, 0·2·4줄은 글자·부제가 키캡 상자에 조금 걸침) → 1줄(들어간다)에서 자름.

출력 guide_key.png = [왼쪽 열 키캡 | 오른쪽 열 키캡] 가로 두 장, 원작 px 로 각 70×72 (칸 안 x 22..92, y 8..80).
  판(흰 반투명)은 빼고 키캡과 그림자만 남김: 원작 칸 화소 O 는 「키캡 K 를 흰 판 P(알파 0.5) 위에 겹친 결과」이므로
  K.a = 2·O.a − 1, K.rgb = (O.rgb·O.a − 0.5·(1 − K.a)) / K.a 로 판을 걷어 냄 (판 위에 다시 올리면 원작과 같은 색).
  판은 Unity 쪽 KeyPrompt 가 UI Toolkit 도형으로 선명하게 그림.
업스케일은 import_hud_assets.py 와 같은 방식: Real-ESRGAN x4plus-anime ×4 → lanczos ×1/2 (색), 알파는 원본 lanczos ×2.
원작 에셋은 JoyCity 소유 — 출력 폴더는 .gitignore.
"""
import os, shutil, struct, subprocess, sys, tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
DEV = os.path.normpath(os.path.join(HERE, '..', '..'))
WS = os.path.normpath(os.path.join(DEV, '..', '..'))
RAW_UI = os.path.join(WS, '02.Content', '00.Blender', '00.원본모델', 'raw', 'interface')
UPSCALER = os.path.join(WS, '02.Content', '00.Blender', '03.업스케일', '_tool', 'realesrgan', 'realesrgan-ncnn-vulkan.exe')
OUT = os.path.join(DEV, 'client', 'GhostXClient', 'Assets', '_Project', 'Art', 'OriginalUI', 'Resources', 'GhostXOriginalUI', 'hud')

NAME = 'guide_key'
ROW = 1                 # info.png 1줄 = 들어간다
CELL_W, CELL_H = 200, 85
CROP_X, CROP_Y, CROP_W, CROP_H = 22, 8, 70, 72   # 칸 안 키캡 + 그림자 상자 (원작 px)

# 판 걷어 내기 (값 0~255). ka = 2·A − 255. ka 가 아주 작으면(판·업스케일 잔물결) 완전 투명
_KA = 'max(2*alpha(X,Y)-255,0)'
_UNBLEND = {c: f"st(0,{_KA});if(gt(ld(0),6),clip(({c}(X,Y)*alpha(X,Y)-127.5*(255-ld(0)))/ld(0),0,255),0)" for c in ('r', 'g', 'b')}
_UNBLEND['a'] = f"st(0,{_KA});if(gt(ld(0),6),ld(0),0)"


def png_size(path):
    with open(path, 'rb') as f:
        b = f.read(24)
    return struct.unpack('>II', b[16:24])


def manifest_line():
    return f'{NAME} {CROP_W * 2} {CROP_H}'


def _ff(args):
    r = subprocess.run(['ffmpeg', '-loglevel', 'error', '-y'] + args, capture_output=True, text=True)
    if r.returncode != 0:
        print('ffmpeg 실패:', r.stderr.strip())
    return r.returncode == 0


def build(up=True, force=False):
    """guide_key.png 를 만들고 manifest 줄을 돌려줌. 실패하면 None (오류 출력)"""
    src = os.path.join(RAW_UI, 'info.png')
    dst = os.path.join(OUT, NAME + '.png')
    if not os.path.isfile(src):
        print('오류: 원작 키캡 그림 없음:', src)
        return None
    if png_size(src) != (512, 512):
        print('오류: info.png 크기가 원작(512×512)과 다름 — 칸 좌표를 다시 확인할 것:', png_size(src))
        return None
    if shutil.which('ffmpeg') is None:
        print('오류: ffmpeg 없음 — 키캡 그림을 못 만듦')
        return None
    if not force and os.path.isfile(dst) and os.path.getmtime(dst) >= os.path.getmtime(src):
        print('그림', NAME, '→ 이미 있음 (건너뜀, --force 로 다시)')
        return manifest_line()
    os.makedirs(OUT, exist_ok=True)
    y = ROW * CELL_H + CROP_Y
    with tempfile.TemporaryDirectory() as td:
        strip = os.path.join(td, 'strip.png')
        # 왼쪽 열 · 오른쪽 열 키캡을 가로로 붙임 (원작 px 140×72)
        if not _ff(['-i', src, '-filter_complex',
                    f'[0:v]format=rgba,split[a][b];[a]crop={CROP_W}:{CROP_H}:{CROP_X}:{y}[l];'
                    f'[b]crop={CROP_W}:{CROP_H}:{CELL_W + CROP_X}:{y}[r];[l][r]hstack=inputs=2,format=rgba',
                    '-pix_fmt', 'rgba', strip]):
            return None
        merged = os.path.join(td, 'merged.png')
        done = False
        if up and os.path.isfile(UPSCALER):
            x4 = os.path.join(td, 'x4.png')
            r = subprocess.run([UPSCALER, '-i', strip, '-o', x4, '-n', 'realesrgan-x4plus-anime', '-s', '4', '-f', 'png'],
                               cwd=os.path.dirname(UPSCALER), capture_output=True)
            if r.returncode == 0 and os.path.isfile(x4):
                done = _ff(['-i', x4, '-i', strip, '-filter_complex',
                            '[0:v]scale=iw/2:ih/2:flags=lanczos,format=rgb24[c];'
                            '[1:v]format=rgba,alphaextract,scale=iw*2:ih*2:flags=lanczos[a];'
                            '[c][a]alphamerge,format=rgba', '-pix_fmt', 'rgba', merged])
            if not done:
                print('경고: Real-ESRGAN 업스케일 실패 → lanczos ×2 로 대신 (흐릴 수 있음)')
        elif up:
            print('경고: Real-ESRGAN 없음 → lanczos ×2 로 대신 (흐릴 수 있음):', UPSCALER)
        if not done and not _ff(['-i', strip, '-vf', 'scale=iw*2:ih*2:flags=lanczos,format=rgba', '-pix_fmt', 'rgba', merged]):
            return None
        geq = ':'.join(f"{k}='{v}'" for k, v in _UNBLEND.items())
        if not _ff(['-i', merged, '-vf', f'format=rgba,geq={geq},format=rgba', '-pix_fmt', 'rgba', dst]):
            return None
    w, h = png_size(dst)
    print('그림', NAME, f'{CROP_W * 2}x{CROP_H}', f'→ {w}x{h}', '(Real-ESRGAN ×2)' if done else '(lanczos ×2)')
    return manifest_line()


def main():
    line = build('--no-upscale' not in sys.argv, '--force' in sys.argv)
    if line is None:
        sys.exit(1)
    # 따로 돌렸을 때: manifest.txt 의 guide_key 줄만 바꿈 (다른 줄은 import_hud_assets.py 가 씀)
    mf = os.path.join(OUT, 'manifest.txt')
    lines = []
    if os.path.isfile(mf):
        with open(mf, encoding='utf-8') as f:
            lines = [l.rstrip('\n') for l in f if l.strip() and not l.startswith(NAME + ' ')]
    lines.append(line)
    with open(mf, 'w', encoding='utf-8', newline='\n') as f:
        f.write('\n'.join(lines) + '\n')
    print('manifest:', line)


if __name__ == '__main__':
    main()
