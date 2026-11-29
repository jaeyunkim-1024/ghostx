# -*- coding: utf-8 -*-
"""런처 · 설치 프로그램 아이콘 생성 (LAUNCH 2026-11-29).

원작 로고(JoyCity 소유)는 리포에 넣을 수 없으므로 리메이크 전용 아이콘을 코드로 그린다.
컨셉 = 현대 사이버펑크: 검은 판 + 네온(마젠타 → 시안) X + 가운데 눈(원작 로고의 X·눈 모티프만 차용).
출력: launcher/Art/ghostx.ico (16·24·32·48·64·128·256)

실행 (리포 루트): python -I tools/dist/gen_icon.py
PIL 은 사용자 site-packages 에 있으므로 -I 에서도 직접 경로를 추가한다.
"""
import os
import site
import sys

sys.path.append(site.getusersitepackages())
from PIL import Image, ImageDraw, ImageFilter  # noqa: E402

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..'))
OUT = os.path.join(ROOT, 'launcher', 'Art', 'ghostx.ico')

S = 1024  # 크게 그린 뒤 줄인다


def lerp(a, b, t):
    return tuple(int(a[i] + (b[i] - a[i]) * t) for i in range(len(a)))


def gradient_line(img, p0, p1, width, c0, c1, steps=64):
    d = ImageDraw.Draw(img)
    for i in range(steps):
        t0, t1 = i / steps, (i + 1) / steps
        a = (p0[0] + (p1[0] - p0[0]) * t0, p0[1] + (p1[1] - p0[1]) * t0)
        b = (p0[0] + (p1[0] - p0[0]) * t1, p0[1] + (p1[1] - p0[1]) * t1)
        d.line([a, b], fill=lerp(c0, c1, (t0 + t1) / 2) + (255,), width=width)


def draw():
    img = Image.new('RGBA', (S, S), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    # 판: 각진 사이버펑크 모서리(오른쪽 위 · 왼쪽 아래 잘림)
    cut = 150
    plate = [(40, 40), (S - 40 - cut, 40), (S - 40, 40 + cut), (S - 40, S - 40), (40 + cut, S - 40), (40, S - 40 - cut)]
    d.polygon(plate, fill=(7, 9, 15, 255))
    d.line(plate + [plate[0]], fill=(25, 240, 255, 255), width=18)

    magenta, cyan, lime = (255, 43, 214), (25, 240, 255), (182, 255, 46)
    glow = Image.new('RGBA', (S, S), (0, 0, 0, 0))
    m = 230
    gradient_line(glow, (m, m), (S - m, S - m), 150, magenta, cyan)
    gradient_line(glow, (S - m, m), (m, S - m), 150, lime, cyan)
    blur = glow.filter(ImageFilter.GaussianBlur(40))
    img.alpha_composite(blur)
    img.alpha_composite(glow)

    # 가운데 눈
    c = S // 2
    d = ImageDraw.Draw(img)
    d.ellipse([c - 150, c - 150, c + 150, c + 150], fill=(7, 9, 15, 255), outline=(230, 241, 255, 255), width=22)
    d.ellipse([c - 95, c - 95, c + 95, c + 95], fill=(25, 240, 255, 255))
    d.ellipse([c - 45, c - 45, c + 45, c + 45], fill=(7, 9, 15, 255))
    d.ellipse([c - 70, c - 80, c - 30, c - 40], fill=(230, 241, 255, 255))
    return img


def main():
    img = draw()
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    sizes = [(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)]
    img.resize((256, 256), Image.LANCZOS).save(OUT, format='ICO', sizes=sizes)
    print('아이콘 저장:', OUT)


if __name__ == '__main__':
    main()
