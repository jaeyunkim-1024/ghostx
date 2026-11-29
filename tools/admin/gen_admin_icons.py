"""관리자 화면 그림 생성기 (A2 아이템 카드 · A4 몬스터 카드, ADMIN 2026-11-30).

사용: python -I -X utf8 tools/admin/gen_admin_icons.py
  → build/admin_icons/ (리포 제외 /build/):  index.json · i/*.png (아이템) · m/*.webp (몬스터)
  → VM 으로: powershell -File deploy/deploy-server.ps1 -Only admin -Icons  (VM /opt/ghostx/admin-icons → 관리자 서버 /icons, GX_ICON_DIR)
  → 로컬 개발: 관리자 서버가 위로 올라가며 build/admin_icons 를 찾음

그림 = 원작 에셋(JoyCity) 가공물 → 공개 리포에 커밋하지 않는다 (런처 전시 docs/showcase/icons 440장은 리포에 있으나 "사용자 결정 대기" 상태 —
관리자 그림은 3천 장이 넘고 관리자 전용이라 VM 에만 올림).

출처 (지어내지 않음, 리메이크 ID → 출처 → 원작 ID):
  - 아이템 = 게임과 같은 원작 아이콘. tools/site/gen_showcase.py 와 같은 규칙 · 같은 PNG 코드:
      요괴병기(type weapon) = data/arm_assets.csv portrait_src · sheet · col · row → (cn_)pet_list 시트 128px 칸 (클라 HudArt.ArmPortrait)
      그 밖 = cubes.csv → souls.csv → arm_items.csv · items.csv png "열 행" + origin(RM 은 KR 시트) → (cn_)icon_item_{행//11+1:02} 46px 칸 (클라 CubeAssets.Icon)
    시트 = 클라에 반입된 업스케일 그림 client/.../GhostXOriginalUI/hud/*.png (원작 크기는 manifest.txt). 시트가 없으면 오류로 멈춤.
  - 몬스터 = 02.Content/00.Blender 변환 모델 렌더 (블렌더 갤러리 블렌더_갤러리_img/mob/<model>_<n>.webp, 256×256 — 갤러리 mob.js 의 thumb 각도).
    monsters.csv model 열로 찾음. 같은 모델을 쓰는 색 바꿈 몬스터는 같은 그림.
  없는 그림은 index.json missing 에 적고 관리자 화면은 빈 자리 「그림 없음」 (몰래 대체하지 않음).
"""
import csv
import json
import os
import shutil
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.normpath(os.path.join(HERE, '..', '..'))
sys.path.insert(0, os.path.join(REPO, 'tools', 'site'))
import gen_showcase as gs  # noqa: E402  (Png · write_png · shrink · load_manifest — 같은 코드)

DATA = os.path.join(REPO, 'data')
OUT = os.path.join(REPO, 'build', 'admin_icons')
GALLERY = os.path.normpath(os.path.join(REPO, '..', '..', '02.Content', '00.Blender'))
MOB_IMG = os.path.join(GALLERY, '블렌더_갤러리_img', 'mob')
MOB_JS = os.path.join(GALLERY, '블렌더_갤러리_data', 'mob.js')

ICON_CELL, ICON_ROWS_PER_SHEET, PORTRAIT_CELL, PORTRAIT_OUT = 46, 11, 128, 128


def rd(name):
    with open(os.path.join(DATA, name), encoding='utf-8') as f:
        return list(csv.DictReader(line for line in f if not line.startswith('#')))


def main():
    gs.MANIFEST = gs.load_manifest()
    if os.path.isdir(OUT):
        shutil.rmtree(OUT)
    os.makedirs(os.path.join(OUT, 'i'))
    os.makedirs(os.path.join(OUT, 'm'))

    items = {r['id']: r for r in rd('items.csv')}
    arm_items = {r['id']: r for r in rd('arm_items.csv')}
    cubes = {r['id']: r for r in rd('cubes.csv')}
    souls = {r['item_id']: r for r in rd('souls.csv')}
    assets = {r['remake_id']: r for r in rd('arm_assets.csv')}
    made = {}

    def cell(key, col, row, size, out_size):
        name = f'{key}_{col}_{row}.png'
        if name not in made:
            s = gs.sheet(key)
            ow, oh = gs.MANIFEST[key]
            sx, sy = s.w / ow, s.h / oh
            rows = s.crop(col * size * sx, row * size * sy, size * sx, size * sy)
            if out_size and len(rows) > out_size:
                rows = gs.shrink(rows, out_size)
            gs.write_png(os.path.join(OUT, 'i', name), rows)
            made[name] = True
        return 'i/' + name

    index_items, missing_items = {}, {}
    for iid, it in list(items.items()) + [(k, v) for k, v in arm_items.items() if k not in items]:
        why = None
        if it.get('type') == 'weapon':
            a = assets.get(iid)
            if not a or not a['portrait_sheet']:
                why = '요괴병기 초상 없음 (arm_assets portrait_sheet)'
            elif a['portrait_src'] not in ('KR', 'CN'):
                why = f'초상 출처 {a["portrait_src"]} 모름'
            else:
                key = a['portrait_sheet']
                if a['portrait_src'] == 'CN' and not key.startswith('cn_'):   # arm_assets 에 cn_ 가 이미 붙은 줄도 있음 (2차 요괴병기)
                    key = 'cn_' + key
                index_items[iid] = cell(key, int(a['portrait_col']), int(a['portrait_row']), PORTRAIT_CELL, PORTRAIT_OUT)
                continue
        else:
            png = origin = None
            for t in (cubes, souls):
                if iid in t:
                    png, origin = t[iid]['png'], t[iid]['origin']
                    break
            else:
                r = arm_items.get(iid) or items.get(iid)
                if r and r.get('png'):
                    png, origin = r['png'], ('KR' if r['origin'] == 'RM' else r['origin'])
            if not png:
                why = 'png 칸 없음 (cubes · souls · arm_items · items)'
            elif origin not in ('KR', 'CN'):
                why = f'출처 {origin} 모름'
            else:
                col, row = (int(v) for v in png.split())
                key = f'{"cn_" if origin == "CN" else ""}icon_item_{row // ICON_ROWS_PER_SHEET + 1:02d}'
                index_items[iid] = cell(key, col, row % ICON_ROWS_PER_SHEET, ICON_CELL, 0)
                continue
        missing_items[iid] = f'{it["name"]} — {why}'

    # ---- 몬스터: 블렌더 갤러리 대표 각도
    if not os.path.isfile(MOB_JS):
        gs.fail(f'블렌더 갤러리 몬스터 목록이 없음: {MOB_JS}')
    js = open(MOB_JS, encoding='utf-8').read()
    gal = json.loads(js[js.index('{'):js.rindex('}') + 1])
    thumbs = {g['k']: g['img'][g.get('thumb', 0)] if g.get('img') else None for g in gal['items']}
    index_mobs, missing_mobs, copied = {}, {}, {}
    for m in rd('monsters.csv'):
        model = m['model'].strip()
        rel = thumbs.get(model)
        src = os.path.join(GALLERY, rel.replace('/', os.sep)) if rel else None
        if not src or not os.path.isfile(src):
            missing_mobs[m['id']] = f'{m["name"]} — 모델 {model or "(없음)"} 의 변환 렌더 없음'
            continue
        name = os.path.basename(src)
        if name not in copied:
            shutil.copyfile(src, os.path.join(OUT, 'm', name))
            copied[name] = True
        index_mobs[m['id']] = 'm/' + name

    index = {
        'note': '관리자 화면 그림 — tools/admin/gen_admin_icons.py 생성물 (원작 에셋 가공물, 리포 제외)',
        'items': index_items, 'monsters': index_mobs,
        'missing': {'items': missing_items, 'monsters': missing_mobs},
    }
    with open(os.path.join(OUT, 'index.json'), 'w', encoding='utf-8') as f:
        json.dump(index, f, ensure_ascii=False, indent=1)
    size = sum(os.path.getsize(os.path.join(dp, fn)) for dp, _, fns in os.walk(OUT) for fn in fns)
    print(f'아이템 그림 {len(index_items)} (파일 {len(made)}) · 없음 {len(missing_items)}')
    print(f'몬스터 그림 {len(index_mobs)} (파일 {len(copied)}) · 없음 {len(missing_mobs)}')
    for k, v in list(missing_items.items())[:20]:
        print(f'  [아이템 그림 없음] {k} {v}')
    for k, v in missing_mobs.items():
        print(f'  [몬스터 그림 없음] {k} {v}')
    print(f'→ {OUT} ({size / 1024 / 1024:.1f} MB)')


if __name__ == '__main__':
    main()
