"""런처 전시 페이지 로컬 HTML 미리보기 생성기 (QA 3-2 #22 추가 요청, 사용자 2026-11-29).

사용: python -I -X utf8 tools/site/gen_showcase_preview.py [출력.html]
      (gen_showcase.py 가 showcase.json 을 만든 뒤 자동으로 이것도 부름 — 다시 만들기 명령 하나로 둘이 같이 갱신)

목적: 전시 페이지 피드백 · 수정 때마다 런처를 빌드해 켜지 않고, 브라우저로 이 HTML 을 열어 보고 피드백 → 런처(ShowcaseView.cs)에도 반영.
  - 내용 = 런처와 같은 launcher/GhostX.Launcher/Showcase/showcase.json (HTML 안에 그대로 넣음).
  - 색 = 런처 App.xaml 의 <Color x:Key="C…"> 값을 그대로 읽어 CSS 변수로 (색은 App.xaml 한 곳에서만 고침).
  - 배치 · 글자 크기 · 간격 = ShowcaseView.cs 의 WPF 값(DIP = px)을 그대로 옮김. 창 = 1280×760 (왼쪽 전시 848 · 오른쪽 패널 430).
  - 그림 = 리포 docs/showcase/{img,icons} 를 상대 경로로, 글꼴 = 인게임과 같은 클라 Fonts 폴더 도현체 하나
    (없는 글자는 인게임처럼 Pretendard, 영문 장식 글꼴 없음 — 전시 피드백 W5) (외부 CDN 없음 → 더블클릭으로 열림).
  - 오른쪽 로그인 패널은 모양만(입력 · 버튼 동작 없음) — 전시 영역과의 경계 · 어울림을 같이 보려고 둠.
  - 주소 뒤 #tab=2&s=50&q=블루&mode=create&fam=대검 로 탭 · 스크롤(%) · 검색 · 합성/생성 · 계열을 바로 고름 (캡처 · 비교용).
    도감 상세 = #tab=1&w=10002 · NPC #tab=1&kind=1&n=10 · 몬스터 #tab=1&kind=2&m=1 (#41), 상점 = #tab=4&shop=2 (상점 순번, -1 = 전체), 피드백 = #tab=6&fb=post|form|out (기본 목록).
  - 글자 크기 = 템플릿 숫자(예전 기준) × FS 1.25 (전시 피드백 W6 — 런처 ShowcaseView.FontScale 과 같은 값 · 같은 반올림).
  - 탭 7개: 홈 · 도감(요괴병기 W9 · NPC · 몬스터 #41) · 요괴병기 합성표 · 대략적인 스토리 · 재화 · 상점(W8) · 실행 사양 · 피드백(W7 — 가짜 예시 글, 동작 없음).
ShowcaseView.cs 의 화면을 바꾸면 이 파일의 같은 부분도 같이 고칠 것 (각 함수 이름을 C# 과 같게 둠).
"""
import json
import math
import os
import re
import sys
import urllib.parse

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.normpath(os.path.join(HERE, '..', '..'))
WORKSPACE = os.path.normpath(os.path.join(REPO, '..', '..'))
LAUNCHER = os.path.join(REPO, 'launcher', 'GhostX.Launcher')
SHOWCASE_JSON = os.path.join(LAUNCHER, 'Showcase', 'showcase.json')
APP_XAML = os.path.join(LAUNCHER, 'App.xaml')
ASSETS = os.path.join(REPO, 'docs', 'showcase')
FONTS = os.path.join(REPO, 'client', 'GhostXClient', 'Assets', '_Project', 'Fonts', 'Resources', 'GhostXFonts')
ICON = os.path.join(REPO, 'launcher', 'Art', 'ghostx.ico')
DEFAULT_OUT = os.path.join(WORKSPACE, '01.Rebuild', '00.설계', '전시페이지_미리보기.html')


def fail(msg):
    print(f'[오류] {msg}', file=sys.stderr)
    sys.exit(1)


def xaml_colors():
    """App.xaml 의 <Color x:Key="…">#AARRGGBB</Color> 와 NeonGrad 그라데이션 색 → CSS 변수"""
    if not os.path.exists(APP_XAML):
        fail(f'런처 App.xaml 이 없음: {APP_XAML}')
    src = open(APP_XAML, encoding='utf-8').read()
    cols = {}
    for key, argb in re.findall(r'<Color x:Key="(C\w+)">#([0-9A-Fa-f]{8})</Color>', src):
        a, rgb = int(argb[:2], 16), argb[2:]
        cols[key] = f'#{rgb}' if a == 255 else f'rgba({int(rgb[0:2], 16)},{int(rgb[2:4], 16)},{int(rgb[4:6], 16)},{a / 255:.3f})'
    need = ['CSPage', 'CSSub', 'CSHead', 'CSLine', 'CSEdge', 'CSInk', 'CSInk2', 'CSMuted', 'CSCyan', 'CSLime', 'CSOrange',
            'CSMagenta', 'CSError', 'CSCyanTint', 'CBg', 'CField', 'CLine', 'CCyan', 'CLime', 'CText', 'CMuted']
    miss = [k for k in need if k not in cols]
    if miss:
        fail(f'App.xaml 에 색 키가 없음: {", ".join(miss)}')
    m = re.search(r'x:Key="NeonGrad".*?</LinearGradientBrush>', src, re.S)
    stops = re.findall(r'Color="#[0-9A-Fa-f]{2}([0-9A-Fa-f]{6})"', m.group(0)) if m else []
    if len(stops) < 2:
        fail('App.xaml NeonGrad 그라데이션 색을 못 읽음')
    cols['NeonA'], cols['NeonB'] = f'#{stops[0]}', f'#{stops[-1]}'
    return cols


def rel_url(path, out_dir):
    if not os.path.exists(path):
        fail(f'파일이 없음: {path}')
    r = os.path.relpath(path, out_dir).replace(os.sep, '/')
    return urllib.parse.quote(r, safe='/.:-_')


FS = 1.25   # 전시 글자 배율 (전시 피드백 W6) = ShowcaseView.FontScale — 템플릿 숫자는 예전 기준값, 아래 scale_px 와 JS fs() 가 같은 반올림으로 키움


def _round(x):
    return int(math.floor(x + 0.5))      # JS Math.round · C# MidpointRounding.AwayFromZero 와 같음 (양수)


def scale_px(seg):
    """CSS · 인라인 style 의 font-size / line-height px 를 FS 배로 (왼쪽 전시 영역만 — 오른쪽 로그인 패널은 런처도 그대로)"""
    return re.sub(r'((?:font-size|line-height):\s*)(\d+)px', lambda m: f'{m.group(1)}{_round(int(m.group(2)) * FS)}px', seg)


def scaled_template():
    i = TEMPLATE.index('/* ---------- 오른쪽 패널')
    j = TEMPLATE.index('</style>')
    return scale_px(TEMPLATE[:i]) + TEMPLATE[i:j] + scale_px(TEMPLATE[j:]).replace('@FS@', repr(FS))


def write_preview(data=None, out=DEFAULT_OUT):
    if data is None:
        if not os.path.exists(SHOWCASE_JSON):
            fail(f'showcase.json 이 없음: {SHOWCASE_JSON} — 먼저 python -I -X utf8 tools/site/gen_showcase.py')
        data = json.load(open(SHOWCASE_JSON, encoding='utf-8'))
    out = os.path.abspath(out)
    out_dir = os.path.dirname(out)
    os.makedirs(out_dir, exist_ok=True)
    cols = xaml_colors()
    asset_url = rel_url(ASSETS, out_dir)
    font_do = rel_url(os.path.join(FONTS, 'DoHyeon-Regular.ttf'), out_dir)
    font_pre = rel_url(os.path.join(FONTS, 'Pretendard-Regular.otf'), out_dir)
    icon = rel_url(ICON, out_dir)
    css_vars = '\n'.join(f'  --{k}: {v};' for k, v in sorted(cols.items()))
    blob = json.dumps(data, ensure_ascii=False).replace('</', '<\\/')
    html = (scaled_template()
            .replace('/*@VARS@*/', css_vars)
            .replace('@FONT_DO@', font_do).replace('@FONT_PRE@', font_pre).replace('@ICON@', icon)
            .replace('@ASSET@', asset_url)
            .replace('@DATA@', blob))
    with open(out, 'w', encoding='utf-8', newline='\n') as f:
        f.write(html)
    print(f'전시 미리보기 HTML → {out}')
    return out


TEMPLATE = r'''<!doctype html>
<html lang="ko"><head><meta charset="utf-8">
<title>GhostX 런처 전시 미리보기</title>
<meta name="viewport" content="width=1280">
<!-- 생성물: tools/site/gen_showcase_preview.py (gen_showcase.py 가 같이 부름). 손으로 고치지 말 것 — 다시 만들면 덮어씀. -->
<style>
@font-face { font-family: "GxDoHyeon"; src: url("@FONT_DO@"); }
@font-face { font-family: "GxPretendard"; src: url("@FONT_PRE@"); }
:root {
/*@VARS@*/
}
* { box-sizing: border-box; margin: 0; padding: 0; }
html, body { height: 100%; }
body { background: #3a3f47; font-family: "GxDoHyeon", "GxPretendard", "Malgun Gothic", sans-serif; display: flex; align-items: center; justify-content: center; min-height: 760px; }
.win { width: 1280px; height: 760px; border: 1px solid #1A2638; display: flex; overflow: hidden; flex: none; }
img { display: block; }

/* ---------- 왼쪽 전시 (밝은 테마) ---------- */
.left { flex: 1; min-width: 0; background: var(--CSPage); color: var(--CSInk); display: flex; flex-direction: column; }
.nav { height: 40px; flex: none; display: flex; align-items: stretch; border-bottom: 1px solid var(--CSLine); }
.nav .ico { width: 22px; height: 22px; margin: 9px 8px 0 14px; }
.nav .brand { font-size: 17px; margin: 1px 16px 0 0; align-self: center; color: var(--CSInk); white-space: nowrap; }
.nav .tab { font-size: 15px; color: var(--CSMuted); padding: 2px 11px 0; margin-right: 4px; white-space: nowrap; cursor: pointer; display: flex; align-items: center; position: relative; user-select: none; }
.nav .tab:hover { color: var(--CSInk); }
.nav .tab.on { color: var(--CSInk); }
.nav .tab.on::after { content: ""; position: absolute; left: 0; right: 0; bottom: 0; height: 3px; background: var(--CSCyan); }
.host { flex: 1; min-height: 0; position: relative; }
.page { position: absolute; inset: 0; display: none; }
.page.on { display: block; }
.scroll { height: 100%; overflow-y: auto; overflow-x: hidden; }
.scroll::-webkit-scrollbar { width: 10px; }
.scroll::-webkit-scrollbar-track { background: transparent; }
.scroll::-webkit-scrollbar-thumb { background: #B4BECB; border-radius: 3px; border: 2px solid transparent; background-clip: padding-box; }
.scroll::-webkit-scrollbar-thumb:hover { background: var(--CSCyan); background-clip: padding-box; }

.t { white-space: pre-wrap; overflow-wrap: anywhere; }
.kicker { font-size: 13px; margin-bottom: 2px; color: var(--CSCyan); }
.sec { margin: 30px 0 14px; }
.sec .ttl { font-size: 26px; line-height: 39px; color: var(--CSInk); }
.sec .bar { width: 56px; height: 3px; background: var(--CSCyan); margin-top: 6px; }
.card { background: var(--CSPage); border: 1px solid var(--CSLine); padding: 14px 16px; margin-bottom: 10px; }
.grid { display: grid; margin: 0 -5px; }
.grid > .card, .grid > .tile { margin: 0 5px 10px; }
.row { display: flex; justify-content: space-between; align-items: flex-start; }
.err { color: var(--CSError); font-size: 11px; }

/* 홈 대문 (어두운 키 비주얼 그대로) */
.hero { height: 560px; position: relative; overflow: hidden; background-size: cover; background-position: left top; }
.hero .shade { position: absolute; inset: 0; background: linear-gradient(180deg, rgba(5,7,12,0) 45%, rgba(5,7,12,.949) 100%); }
.hero .over { position: absolute; left: 40px; right: 40px; bottom: 26px; }
.hero .title { font-size: 46px; color: var(--CText); text-shadow: 0 0 16px rgba(0,0,0,.9), 0 0 6px rgba(0,0,0,.7); line-height: 1.25; }
.hero .title b { font-weight: normal; color: var(--CLime); }
.hero .cr { margin-top: 12px; font-size: 13px; line-height: 18px; color: var(--CText); }
.hero .cr span { color: var(--CMuted); white-space: pre; }
.tile { border: 1px solid transparent; cursor: pointer; }
.tile:hover { border-color: var(--CSCyan); }
.tile img { width: 100%; }
.keys { display: flex; flex-wrap: wrap; }
.key { width: 370px; display: flex; align-items: center; margin: 0 18px 10px 0; }
.cap { min-width: 64px; padding: 4px 10px; border: 1px solid var(--CSEdge); border-bottom-width: 3px; background: var(--CSSub); font-size: 15px; text-align: center; color: var(--CSInk); line-height: 20px; }
.key .act { font-size: 14px; margin-left: 12px; line-height: 21px; color: var(--CSInk); }

/* 표 */

/* 합성표 */
.cmb { display: flex; flex-direction: column; height: 100%; }
.cmb .top { flex: none; margin: 14px 24px 6px; }
.cmb .list { flex: 1; min-height: 0; }
.cmb .list .in { margin: 4px 24px 24px; }
.toolbar { display: flex; align-items: center; margin-top: 12px; }
.chip { font-size: 14px; color: var(--CSInk2); background: var(--CSPage); border: 1px solid var(--CSEdge); padding: 5px 12px; margin: 0 6px 6px 0; cursor: pointer; user-select: none; line-height: 18px; white-space: nowrap; }
.toolbar .chip { margin-bottom: 0; }
.chip:hover { border-color: var(--CSCyan); background: var(--CSCyanTint); }
.chip.on { background: var(--CSCyan); border-color: var(--CSCyan); color: var(--CSPage); }
.search { flex: 1; min-width: 0; height: 38px; margin-left: 10px; font-family: inherit; font-size: 14px; color: var(--CSInk); background: var(--CSPage); border: 1px solid var(--CSEdge); padding: 0 12px; outline: none; }
.search:hover { border-color: var(--CSCyan); }
.search:focus { border: 2px solid var(--CSCyan); padding: 0 11px; }
.search::placeholder { color: var(--CSMuted); opacity: 1; }
.count { font-size: 13px; color: var(--CSMuted); margin-left: 10px; min-width: 44px; white-space: nowrap; }
.fams { display: flex; flex-wrap: wrap; margin-top: 10px; }
.crow { display: grid; grid-template-columns: 3fr .45fr 3fr .55fr 3.4fr .9fr; align-items: center; }
.wcell { display: flex; align-items: center; }
.frame { border: 1px solid var(--CSLine); background: var(--CSSub); display: flex; align-items: center; justify-content: center; flex: none; }
.frame.strong { border: 2px solid var(--CSCyan); }
.wcell.tolink { cursor: pointer; }
.wtxt { margin: 0 4px 0 8px; max-width: 150px; }
.wtxt .nm { font-size: 14px; line-height: 21px; color: var(--CSInk); }
.wtxt .nm.s { font-size: 15px; line-height: 23px; }
.wtxt .fm { font-size: 11px; color: var(--CSMuted); }
.sym { font-size: 18px; color: var(--CSCyan); text-align: center; }
.chance { font-size: 14px; text-align: right; white-space: nowrap; }
.mrow { display: grid; grid-template-columns: 220px 72px 1fr; align-items: center; }
.lv { font-size: 15px; color: var(--CSLime); }
.mats { display: flex; flex-wrap: wrap; align-items: center; }
.ichip { display: flex; align-items: center; padding: 3px 8px 3px 4px; margin: 2px 6px 2px 0; border: 1px solid var(--CSLine); background: var(--CSSub); }
.ichip.seed { border-color: var(--CSLime); }
.ichip span { font-size: 13px; margin-left: 6px; white-space: nowrap; color: var(--CSInk); }
.ichip.seed span { color: var(--CSLime); }

/* 스토리 */
.chap { display: grid; grid-template-columns: 244px 1fr; }
.chap .pic { border: 1px solid var(--CSLine); align-self: start; justify-self: start; }
.chap .r { margin-left: 16px; }
.link { font-size: 14px; color: var(--CSCyan); cursor: pointer; display: inline-block; margin-top: 12px; user-select: none; }
.link:hover { color: var(--CSInk); text-decoration: underline; }
.est { display: inline-block; border: 1px solid var(--CSMagenta); padding: 0 5px 1px; font-size: 11px; line-height: 14px; color: var(--CSMagenta); vertical-align: middle; margin-left: 6px; position: relative; top: -1px; }

/* 실행 사양 표 */
.spec { display: grid; margin-top: 6px; }
.spec > div { border-bottom: 1px solid var(--CSLine); }
.spec .h { background: var(--CSHead); padding: 9px 12px; font-size: 14px; line-height: 21px; }
.spec .h.l { font-size: 13px; color: var(--CSMuted); padding-right: 8px; }
.spec .z { background: var(--CSSub); }
.spec .lab { font-size: 14px; line-height: 21px; color: var(--CSCyan); padding: 10px 8px 4px 12px; }
.spec .cells { display: grid; }
.spec .v { font-size: 14px; line-height: 21px; padding: 10px 12px 4px; color: var(--CSInk); }
.spec .basis { font-size: 12px; line-height: 18px; color: var(--CSMuted); padding: 0 12px 10px; grid-column: 1 / -1; }

/* 공용: 상세 작은 머리 · 글자 버튼 · 버튼 (App.xaml SLinkButton · SPrimary · SSecondary) */
.subhead { border-bottom: 1px solid var(--CSLine); margin: 22px 0 10px; padding-bottom: 6px; }
.lbtn { font-size: 14px; color: var(--CSCyan); cursor: pointer; user-select: none; display: inline-block; }
.lbtn:hover { color: var(--CSInk); text-decoration: underline; }
.btn { font-size: 14px; line-height: 21px; padding: 6px 16px; border: 1px solid var(--CSCyan); background: var(--CSCyan); color: var(--CSPage); cursor: pointer; user-select: none; display: inline-block; white-space: nowrap; }
.btn.second { background: var(--CSPage); color: var(--CSInk2); border-color: var(--CSEdge); }
.btn.danger { background: var(--CSPage); color: var(--CSError); border-color: var(--CSError); }
.btn.off { opacity: .45; cursor: default; }
.capk { min-width: 64px; padding: 4px 10px; border: 1px solid var(--CSEdge); border-bottom-width: 3px; background: var(--CSSub); font-size: 15px; line-height: 20px; text-align: center; color: var(--CSInk); }

/* 요괴병기 도감 (W9) */
.dwrap { display: flex; flex-wrap: wrap; margin: 4px 14px 24px 24px; }
.dcard { width: 180px; margin: 0 10px 10px 0; padding: 12px 8px 10px; border: 1px solid var(--CSLine); background: var(--CSPage); cursor: pointer; text-align: center; }
.dcard:hover { border-color: var(--CSCyan); }
.dcard .pf { width: 86px; height: 86px; margin: 0 auto; border: 1px solid var(--CSLine); background: var(--CSSub); display: flex; align-items: center; justify-content: center; }
.dhead { display: grid; grid-template-columns: 150px 1fr; }
.dhead .pf { width: 136px; height: 136px; border: 2px solid var(--CSCyan); background: var(--CSSub); display: flex; align-items: center; justify-content: center; }
.stats { display: flex; flex-wrap: wrap; }
.stat { min-width: 72px; padding: 8px 10px; margin: 0 8px 8px 0; background: var(--CSSub); border: 1px solid var(--CSLine); }
.skills { display: flex; flex-wrap: wrap; }
.skill { width: 380px; display: flex; align-items: center; margin: 0 8px 8px 0; }
.gets { display: grid; grid-template-columns: 170px 1fr; }
/* 도감 NPC · 몬스터 (#41) — ShowcaseView.DogamNpcMob.cs */
.dkhost { flex: 1; min-height: 0; }
.dkhost .cmb .top { margin-top: 6px; }
.dcard .ln { font-size: 12px; line-height: 16px; white-space: normal; }
.nopic { font-size: 12px; color: var(--CSMuted); }
.badge { display: inline-block; border: 1px solid; background: var(--CSSub); padding: 2px 8px 3px; margin: 0 6px 6px 0; font-size: 13px; line-height: 18px; white-space: nowrap; }
.badges { display: flex; flex-wrap: wrap; }
.nplaces { display: grid; grid-template-columns: 190px 1fr; }
.mvars { display: grid; grid-template-columns: 90px 120px 1fr; }
.irow { display: grid; grid-template-columns: 250px 1fr; margin: 0 0 8px; padding: 10px 14px; border: 1px solid var(--CSLine); background: var(--CSPage); cursor: pointer; }
.irow:hover { border-color: var(--CSCyan); }
.ifrom { display: grid; grid-template-columns: 220px 90px 1fr; }

/* 재화 · 상점 (W8) */
.ccard { border: 1px solid var(--CSLine); padding: 12px 16px 14px; margin-bottom: 10px; background: var(--CSPage); }
.ccard .in { border-left: 3px solid; padding-left: 14px; }
.ccols { display: grid; grid-template-columns: 1fr 18px 1fr; margin-top: 10px; }
.swrap { display: flex; flex-wrap: wrap; }
.srow { width: 374px; margin: 0 8px 8px 0; padding: 6px 12px 6px 8px; border: 1px solid var(--CSLine); background: var(--CSPage); display: grid; grid-template-columns: 58px 1fr auto; align-items: center; }
.srow .pf { width: 50px; height: 50px; border: 1px solid var(--CSLine); background: var(--CSSub); display: flex; align-items: center; justify-content: center; }

/* 피드백 게시판 (W7 — 미리보기는 가짜 예시, 동작 없음) */
.fbtable { display: grid; grid-template-columns: 70px 1fr 140px 150px; }
.fbtable > div { padding: 10px; border-bottom: 1px solid var(--CSLine); display: flex; align-items: center; }
.fbtable .h { background: var(--CSHead); }
.fbtable .c { justify-content: center; text-align: center; }
.fbtable .r { cursor: pointer; }
.fbhead { border-top: 2px solid var(--CSInk); border-bottom: 1px solid var(--CSInk); background: var(--CSHead); padding: 12px 4px; }
.fbbox { border: 1px solid var(--CSEdge); background: var(--CSPage); }
.pvnote { font-size: 12px; line-height: 18px; color: var(--CSMagenta); border: 1px dashed var(--CSMagenta); padding: 6px 10px; margin: 0 0 12px; }

/* ---------- 오른쪽 패널 (모양만, 어두운 테마) ---------- */
.right { width: 430px; flex: none; background: var(--CBg); color: var(--CText); position: relative; display: flex; flex-direction: column; border-left: 1px solid #22324A; }
.right .cap1 { height: 40px; flex: none; display: flex; align-items: center; justify-content: space-between; }
.right .cap1 .lt { font-size: 13px; color: var(--CMuted); margin-left: 21px; }
.right .cap1 .bt { display: flex; }
.right .cap1 .bt span { width: 46px; height: 34px; display: flex; align-items: center; justify-content: center; color: var(--CMuted); font-size: 14px; }
.right .body { flex: 1; display: flex; align-items: center; margin: 10px 40px 0; }
.right .lp { width: 100%; }
.right h2 { font-weight: normal; font-size: 30px; line-height: 40px; }
.right .nbar { width: 56px; height: 3px; background: linear-gradient(180deg, var(--NeonA), var(--NeonB)); margin: 6px 0 8px; }
.right .lab2 { font-size: 13px; color: var(--CMuted); margin: 10px 0 4px; }
.right .box { height: 38px; background: var(--CField); border: 1px solid var(--CLine); }
.right .chk { display: flex; align-items: center; margin-top: 14px; font-size: 14px; }
.right .chk i { width: 16px; height: 16px; border: 1px solid var(--CCyan); background: var(--CField); margin-right: 8px; }
.right .pbtn { height: 46px; margin-top: 18px; display: flex; align-items: center; justify-content: center; font-size: 18px; color: var(--CBg); background: linear-gradient(180deg, var(--NeonA), var(--NeonB));
  clip-path: polygon(12% 0, 100% 0, 100% 71.4%, 88% 100%, 0 100%, 0 28.6%); }
.right .glow { filter: drop-shadow(0 0 7px rgba(182,255,46,.35)); }
.right .sign { margin-top: 32px; font-size: 14px; color: var(--CMuted); }
.right .sign b { font-weight: normal; color: var(--CCyan); margin-left: 8px; }
.right .foot { flex: none; border-top: 1px solid #1A2638; padding: 12px 20px 14px 28px; margin-top: 16px; display: flex; align-items: center; justify-content: space-between; }
.right .foot .st { font-size: 13px; display: flex; align-items: center; }
.right .foot .st i { width: 9px; height: 9px; border-radius: 50%; background: var(--CMuted); margin-right: 8px; }
.right .foot .ver { font-size: 12px; color: var(--CMuted); margin-top: 4px; }
.pv { position: absolute; left: 28px; right: 28px; top: 48px; font-size: 12px; color: var(--CMuted); border: 1px dashed #2A3446; padding: 6px 10px; line-height: 18px; }
</style></head>
<body>
<div class="win">
  <div class="left">
    <div class="nav"><img class="ico" src="@ICON@" alt=""><span class="brand">GHOST X</span><div id="nav" style="display:flex"></div></div>
    <div class="host" id="host"></div>
  </div>
  <div class="right">
    <div class="cap1"><span class="lt">LAUNCHER</span><span class="bt"><span>—</span><span>✕</span></span></div>
    <div class="pv">미리보기 — 오른쪽 패널은 모양만 보여 줍니다(로그인 · 게임 받기 동작 없음).</div>
    <div class="body"><div class="lp">
      <h2>로그인</h2><div class="nbar"></div>
      <div class="lab2">이메일</div><div class="box"></div>
      <div class="lab2">비밀번호</div><div class="box"></div>
      <div class="chk"><i></i>로그인 유지</div>
      <div class="glow"><div class="pbtn">로그인</div></div>
      <div class="sign">계정이 없나요?<b>회원가입</b></div>
    </div></div>
    <div class="foot"><div><div class="st"><i></i>서버 확인 안 함 (미리보기)</div><div class="ver">런처 동작 없음 · showcase.json 그대로</div></div></div>
  </div>
</div>
<script id="data" type="application/json">@DATA@</script>
<script>
// ShowcaseView.cs 와 같은 순서 · 같은 값. 함수 이름도 C# 과 같게.
(function () {
'use strict';
const D = JSON.parse(document.getElementById('data').textContent);
const A = '@ASSET@/';
// 원작과 다른 점 탭은 전시 피드백 W2 로 삭제, 도감(W9) · 재화 · 상점(W8) · 피드백(W7) 추가
const TABS = ['홈', '도감', '요괴병기 합성표', '대략적인 스토리', '재화 · 상점', '실행 사양', '피드백', '공지사항', '릴리즈 노트'];   // = ShowcaseView.TabNames (#40 · #41)
const TAB_DOGAM = 1, TAB_COMBINE = 2, TAB_STORY = 3, TAB_SHOPS = 4, TAB_SPECS = 5, TAB_FEEDBACK = 6;
const FS = @FS@;   // 전시 글자 배율 (W6) = ShowcaseView.FontScale
function fs(n) { return Math.round(n * FS); }
const pages = [];
const nav = document.getElementById('nav'), host = document.getElementById('host');

function el(tag, cls, text) { const e = document.createElement(tag); if (cls) e.className = cls; if (text != null) e.textContent = text; return e; }
function css(e, s) { e.style.cssText += s; return e; }
function add(p, ...cs) { cs.forEach(c => c && p.appendChild(c)); return p; }
// Text(s, size, brush) — size = 기준 크기 → fs, WPF LineHeight = round(실제 크기 × 1.5)
function Text(s, size = 15, brush = 'CSInk') { const f = fs(size); return css(el('div', 't', s), `font-size:${f}px;line-height:${Math.round(f * 1.5)}px;color:var(--${brush})`); }
function Label(s, size, brush) { return css(el('div', null, s), `font-size:${fs(size)}px;color:var(--${brush});white-space:nowrap`); }
function SubHead(title, top = 22) { const h = css(el('div', 'subhead'), `margin-top:${top}px`); add(h, Text(title, 17, 'CSInk')); return h; }
function LinkBtn(text, fn) { const b = el('span', 'lbtn', text); if (fn) b.onclick = fn; return b; }
function Btn(text, kind, fn) { const b = el('span', 'btn' + (kind ? ' ' + kind : ''), text); if (fn) b.onclick = fn; return b; }
function KeyCap(k) { return el('div', 'capk', k); }
function SearchBox(hint, value, onInput) { const s = el('input', 'search'); s.placeholder = hint; s.value = value; s.oninput = () => onInput(s.value.trim()); return s; }
function Kicker(s, brush = 'CSCyan') { return css(el('div', 'kicker', s), `color:var(--${brush})`); }
function SectionTitle(k, title, top = 30) { const p = css(el('div', 'sec'), `margin-top:${top}px`); add(p, Kicker(k), el('div', 'ttl', title), el('div', 'bar')); return p; }
function Img(rel, w, h) { if (!rel) return null; const i = el('img'); i.src = A + rel; if (w) i.style.width = w + 'px'; if (h) i.style.height = h + 'px'; i.onerror = () => { const e = el('div', 'err', '그림 없음: ' + rel); i.replaceWith(e); console.error('그림 없음: ' + rel); }; return i; }
function Card(child, margin, border) { const c = el('div', 'card'); if (margin) c.style.margin = margin; if (border) c.style.borderColor = `var(--${border})`; add(c, child); return c; }
function Scroll(content) { const s = el('div', 'scroll'); add(s, content); return s; }

// ================================================================ 홈
function BuildHome() {
  const h = D.hero, root = el('div');
  const hero = el('div', 'hero'); hero.style.backgroundImage = `url("${A + h.image}")`;
  add(hero, el('div', 'shade'));
  const over = el('div', 'over'), title = el('div', 'title');
  const i = h.title.indexOf('합체');
  if (i >= 0) { title.append(h.title.slice(0, i)); add(title, el('b', null, '합체')); title.append(h.title.slice(i + 2)); } else title.textContent = h.title;
  add(over, title);
  if (h.lead && h.lead.trim()) add(over, css(Text(h.lead, 16, 'CText'), 'margin-top:8px;opacity:.85;max-width:620px'));
  // 지표 줄 자리 = 카피라이트 한 줄 (전시 피드백 W4)
  if ((h.copyright && h.copyright.trim()) || (h.copyright_note && h.copyright_note.trim())) {
    const cr = el('div', 'cr'); if (h.lead && h.lead.trim()) cr.style.marginTop = '18px';
    if (h.copyright) cr.append(h.copyright);
    if (h.copyright_note) add(cr, el('span', null, (h.copyright ? '   ·   ' : '') + h.copyright_note));
    add(over, cr);
  }
  add(hero, over); add(root, hero);

  const body = css(el('div'), 'margin:0 36px 32px');
  if (h.about && h.about.trim()) add(body, SectionTitle('ABOUT', '고스트X 리메이크'), Text(h.about, 15, 'CSInk2'));
  // 특징 카드(FEATURES)는 전시 피드백 W1 로 삭제 — 바로 가기가 대문 바로 아래 (위 여백 30)
  const tiles = css(el('div', 'grid'), 'grid-template-columns:1fr 1fr;margin-top:30px');
  [['combine', TAB_COMBINE], ['story', TAB_STORY]].forEach(([k, tab]) => {
    if (!h.tiles || !h.tiles[k]) return;
    const t = el('div', 'tile'); add(t, Img(h.tiles[k])); t.style.margin = '0 5px'; t.onclick = () => Show(tab); add(tiles, t);
  });
  if (tiles.children.length) add(body, tiles);
  if ((h.keys || []).length) {
    add(body, SectionTitle('CONTROLS', '조작 키'));
    const ks = el('div', 'keys');
    h.keys.forEach(k => { const r = el('div', 'key'); add(r, el('div', 'cap', k.key), el('div', 'act', k.action)); add(ks, r); });
    add(body, ks);
  }
  if ((D.phases || []).length) {
    add(body, SectionTitle('ROADMAP', '1차 · 2차'));
    const g = css(el('div', 'grid'), `grid-template-columns:repeat(${D.phases.length},1fr)`);
    D.phases.forEach((ph, i) => {
      const sp = el('div');
      add(sp, Kicker(ph.level, i === 0 ? 'CSLime' : 'CSMagenta'), Text(ph.name, 20), Text(ph.content, 15, 'CSInk'), css(Text(ph.scale, 13, 'CSMuted'), 'margin-top:6px'));
      if (ph.note && ph.note.trim()) add(sp, css(Text(ph.note, 12, 'CSMuted'), 'margin-top:6px'));
      add(g, Card(sp, null, i === 0 ? 'CSLime' : null));
    });
    add(body, g);
  }
  add(root, body);
  return Scroll(root);
}

// ================================================================ 합성표
const st = { query: '', family: 0, create: false };
let combineList = null, combineCount = null;
function FamilyName(id) { const f = D.families.find(x => x.id == id); return f ? f.name : ''; }
function Match(names) { const q = st.query.toLowerCase(); return !q || names.some(n => String(n).toLowerCase().includes(q)); }
function WeaponCell(w, size, strong) {
  const sp = el('div', 'wcell'), fr = el('div', 'frame' + (strong ? ' strong' : ''));
  css(fr, `width:${size + 6}px;height:${size + 6}px`); add(fr, Img(w.icon, size, size)); add(sp, fr);
  const tx = el('div', 'wtxt'); add(tx, el('div', 'nm' + (strong ? ' s' : ''), w.name));
  const fam = FamilyName(w.family); if (fam) add(tx, el('div', 'fm', fam));
  add(sp, tx);
  if ((D.dogam || []).some(e => e.id == w.id)) { sp.classList.add('tolink'); sp.title = '도감에서 보기'; sp.onclick = () => OpenDogam(w.id); }   // W9 서로 링크
  return sp;
}
function ItemChip(it, seed) {
  const c = el('div', 'ichip' + (seed ? ' seed' : '')); add(c, Img(it.icon, 28, 28), el('span', null, it.name + (it.count > 0 ? ` ×${it.count}` : '')));
  if (seed) c.title = 'GX-Seed — 가방에서 오른쪽 클릭해 도감에 등록'; return c;
}
function chip(label, on, onPick, group) {
  const c = el('div', 'chip' + (on ? ' on' : ''), label); c.dataset.g = group;
  c.onclick = () => { document.querySelectorAll(`.chip[data-g="${group}"]`).forEach(x => x.classList.remove('on')); c.classList.add('on'); onPick(); };
  return c;
}
function BuildCombine() {
  const root = el('div', 'cmb'), top = el('div', 'top');
  const hc = D.hero.headers && D.hero.headers.combine;
  if (hc) add(top, css(Img(hc), 'max-height:140px')); else add(top, SectionTitle('YOKAI WEAPON · COMBINE', '요괴병기 합성표', 4));
  const bar = el('div', 'toolbar');
  add(bar, chip(`합성 ${D.combine.length}`, !st.create, () => { st.create = false; RefreshCombine(); }, 'mode'),
           chip(`생성 ${D.create.length}`, st.create, () => { st.create = true; RefreshCombine(); }, 'mode'));
  const s = SearchBox('요괴병기 · 재료 이름으로 찾기', st.query, q => { st.query = q; RefreshCombine(); });
  combineCount = el('span', 'count');
  add(bar, s, combineCount); add(top, bar);
  const fams = el('div', 'fams');
  add(fams, chip('전체 계열', !st.family, () => { st.family = 0; RefreshCombine(); }, 'fam'));
  D.families.forEach(f => add(fams, chip(f.name, st.family == f.id, () => { st.family = f.id; RefreshCombine(); }, 'fam')));
  add(top, fams); add(root, top);
  const list = el('div', 'list scroll'); combineList = el('div', 'in'); add(list, combineList); add(root, list);
  RefreshCombine();
  return root;
}
function RefreshCombine() {
  if (!combineList) return;
  combineList.innerHTML = ''; let shown = 0;
  if (!st.create) {
    D.combine.forEach(r => {
      if (st.family && r.result.family != st.family) return;
      if (!Match([r.a.name, r.b.name, r.result.name])) return;
      const g = el('div', 'crow');
      const ch = css(el('div', 'chance', `${r.chance}%`), `color:var(--${r.chance >= 100 ? 'CSLime' : 'CSMagenta'})`);
      add(g, WeaponCell(r.a, 40), el('div', 'sym', '＋'), WeaponCell(r.b, 40), el('div', 'sym', '→'), WeaponCell(r.result, 52, true), ch);
      add(combineList, Card(g, '0 0 8px')); shown++;
    });
  } else {
    D.create.forEach(r => {
      if (st.family && r.weapon.family != st.family) return;
      if (!Match([r.weapon.name, r.seed.name].concat(r.materials.map(m => m.name)))) return;
      const g = el('div', 'mrow'), mats = el('div', 'mats');
      add(mats, ItemChip(r.seed, true)); r.materials.forEach(m => add(mats, ItemChip(m, false)));
      add(g, WeaponCell(r.weapon, 48, true), el('div', 'lv', `Lv ${r.req_level}`), mats);
      add(combineList, Card(g, '0 0 8px')); shown++;
    });
  }
  if (!shown) add(combineList, Text('찾는 조건에 맞는 항목이 없습니다.', 15, 'CSMuted'));
  combineCount.textContent = `${shown}개`;
}

// ================================================================ 스토리
function BuildStory() {
  const s = D.story, p = css(el('div'), 'margin:14px 36px 32px');
  const hs = D.hero.headers && D.hero.headers.story;
  if (hs) add(p, css(Img(hs), 'max-height:150px')); else add(p, SectionTitle('STORY', '대략적인 스토리', 4));
  add(p, SectionTitle('PROLOGUE', '시작'));
  s.intro.forEach(x => add(p, css(Text(x, 15, 'CSInk'), 'margin-bottom:10px')));
  if ((s.terms || []).length) {
    const terms = el('div');
    s.terms.forEach(t => { const tb = css(el('div', 't'), 'font-size:14px;line-height:21px;color:var(--CSInk2);margin-bottom:8px');
      add(tb, css(el('span', null, t.term + '   '), 'color:var(--CSCyan);font-size:15px;white-space:pre')); tb.append(t.text); add(terms, tb); });
    add(p, Card(terms, '4px 0 0'));
  }
  add(p, SectionTitle('PART 1', s.part1.title));
  if (s.part1.text && s.part1.text.trim()) add(p, css(Text(s.part1.text, 14, 'CSInk2'), 'margin-bottom:12px'));
  s.part1.chapters.forEach((ch, i) => {
    const box = el('div'), g = el('div', 'chap');
    const pic = el('div', 'pic'); add(pic, Img(ch.image, 230)); add(g, pic);
    const r = el('div', 'r');
    add(r, css(el('div', 't', `CHAPTER ${String(i + 1).padStart(2, '0')}  ·  ${ch.level}  ·  ${ch.range}`), 'font-size:12px;color:var(--CSLime)'), Text(ch.title, 21, 'CSInk'));
    if (ch.lead) add(r, css(Text(`미션 ${ch.lead.id} 「${ch.lead.title}」`, 15, 'CSCyan'), 'margin:8px 0 2px'), Text(ch.lead.text, 14, 'CSInk2'));
    add(g, r); add(box, g);
    const list = css(el('div'), 'display:none;margin-top:12px');
    ch.missions.forEach(m => {
      const row = css(el('div'), 'margin-bottom:10px'), head = css(el('div', 't'), 'font-size:15px;line-height:23px;color:var(--CSInk)');
      add(head, css(el('span', null, m.maze ? `미궁 ${m.id}.  ` : `${m.id}.  `), `color:var(--${m.maze ? 'CSMagenta' : 'CSCyan'})`));
      head.append(m.title); add(head, css(el('span', null, `    Lv ${m.level}`), 'color:var(--CSMuted);font-size:13px'));
      add(row, head, Text(m.text, 13, 'CSInk2')); add(list, row);
    });
    const n = ch.missions.length, tg = el('span', 'link', `▸ 이 장의 미션 ${n}개 펼쳐 보기`);
    tg.onclick = () => { const open = list.style.display === 'none'; list.style.display = open ? 'block' : 'none'; tg.textContent = open ? `▾ 미션 ${n}개 접기` : `▸ 이 장의 미션 ${n}개 펼쳐 보기`; };
    add(box, el('div').appendChild(tg).parentNode, list);
    add(p, Card(box));
  });
  if (s.part2) {
    add(p, SectionTitle('PART 2', s.part2.title));
    if (s.part2.text && s.part2.text.trim()) add(p, Text(s.part2.text, 15, 'CSInk2'));
    if (s.part2.quote && s.part2.quote.trim()) {
      const q = el('div'); add(q, Text(s.part2.quote, 15, 'CSInk'));
      if (s.part2.quote_from) add(q, css(Text('— ' + s.part2.quote_from, 13, 'CSMuted'), 'margin-top:6px'));
      add(p, add(css(el('div'), 'border-left:3px solid var(--CSMagenta);padding:6px 6px 6px 14px;margin-top:12px'), q));
    }
  }
  if (s.source && s.source.trim()) add(p, css(Text(s.source, 12, 'CSMuted'), 'margin-top:24px'));
  return Scroll(p);
}

// ================================================================ 실행 사양
function SpecValue(v, est) { const t = Text(v, 14, 'CSInk'); t.className += ' v'; t.style.padding = ''; if (est) add(t, el('span', 'est', '추정')); return t; }
function SpecTableGrid(heads, rows) {
  const g = css(el('div', 'spec'), `grid-template-columns:124px repeat(${heads.length},1fr)`);
  add(g, el('div', 'h l', '항목'));
  heads.forEach(([hd, br]) => add(g, css(el('div', 'h', hd), `color:var(--${br})`)));
  let r = 1;
  rows.forEach(([label, cells, basis]) => {
    const z = r % 2 === 0 ? ' z' : '';
    add(g, el('div', 'lab' + z, label));
    const cp = css(el('div', 'cells' + z), `grid-column:span ${heads.length};grid-template-columns:repeat(${heads.length},1fr)`);
    cells.forEach(([v, est]) => add(cp, SpecValue(v, est)));
    if (basis && basis.trim()) add(cp, el('div', 'basis t', '근거  ' + basis));
    add(g, cp); r++;
  });
  return g;
}
function BuildSpecs() {
  const p = css(el('div'), 'margin:0 36px 32px'), sp = D.specs;
  add(p, SectionTitle('SYSTEM REQUIREMENTS', '실행 사양', 24));
  if (!sp) { const msg = '전시 데이터에 실행 사양(specs)이 없습니다 — python -I -X utf8 tools/site/gen_showcase.py 로 showcase.json 을 다시 만드세요.'; console.error(msg); add(p, Text(msg, 14, 'CSError')); return Scroll(p); }
  if (sp.note && sp.note.trim()) add(p, Text(sp.note, 14, 'CSInk2'));
  const head = (title, sub, subColor, top) => { const h = css(el('div'), `display:flex;align-items:center;margin-top:${top}px`); add(h, css(Text(title, 20, 'CSInk'), 'white-space:nowrap')); if (sub) add(h, css(el('span', null, sub), `font-size:13px;color:var(--${subColor});margin:2px 0 0 12px`)); return h; };
  add(p, head(sp.remake.title, sp.remake.sub, 'CSLime', 22));
  add(p, SpecTableGrid([['최소 사양', 'CSInk'], ['권장 사양', 'CSLime']], sp.remake.rows.map(r => [r.label, [[r.min, r.min_est], [r.rec, r.rec_est]], r.basis])));
  if (sp.original) {
    const o = sp.original;
    add(p, head(o.title, o.sub, 'CSOrange', 30));
    add(p, SpecTableGrid([['원작 클라이언트 파일로 확인되는 것', 'CSInk']], o.rows.map(r => [r.label, [[r.value, r.est]], r.basis])));
    if (o.missing && o.missing.trim()) { const m = el('div'); add(m, Kicker('NOT FOUND', 'CSMagenta'), Text(o.missing, 14, 'CSInk')); add(p, Card(m, '12px 0 0', 'CSMagenta')); }
  }
  const lg = css(el('div', 't'), 'font-size:12px;line-height:18px;color:var(--CSMuted);margin-top:18px');
  add(lg, css(el('span', null, '추정'), 'color:var(--CSMagenta)')); lg.append(' = 실측하지 않았거나 공식 근거가 없는 값. 저장 공간은 마지막 배포 빌드 크기로 다시 만들 때마다 바뀝니다.');
  add(p, lg);
  return Scroll(p);
}

// ================================================================ 요괴병기 도감 (W9) — ShowcaseView.Dogam.cs 와 같은 배치
const dg = { query: '', family: 0, open: null };
let dogamBody = null, dogamCount = null;
function OpenDogam(id) { dg.open = String(id); Show(TAB_DOGAM); ShowDogamKind(0); RefreshDogam(); }
function OpenCombine(q, create) { st.query = q; st.create = create; st.family = 0; if (pages[TAB_COMBINE]) { pages[TAB_COMBINE].remove(); pages[TAB_COMBINE] = null; } Show(TAB_COMBINE); }
// 도감 탭 = 요괴병기 · NPC · 몬스터 (#41) — 메뉴 탭은 하나, 위쪽 칩으로 종류를 고름 (ShowcaseView.Dogam.cs BuildDogam)
let dogamKind = 0, dogamKindHost = null, dogamKindChips = [];
const dogamKindPages = [null, null, null, null];
function BuildDogam() {
  const root = el('div', 'cmb'), kinds = css(el('div', 'fams'), 'margin:14px 24px 0;flex:none');
  dogamKindChips = [`요괴병기 ${(D.dogam || []).length}`, `NPC ${(D.npc_dogam || []).length}`, `몬스터 ${(D.mob_dogam || []).length}`, `아이템 ${(D.drop_items || []).length}`]
    .map((l, k) => chip(l, k === dogamKind, () => ShowDogamKind(k), 'dkind'));
  dogamKindChips.forEach(c => add(kinds, c));
  add(root, kinds);
  dogamKindHost = el('div', 'dkhost'); add(root, dogamKindHost);
  ShowDogamKind(dogamKind);
  return root;
}
function ShowDogamKind(k) {
  dogamKind = k;
  dogamKindChips.forEach((c, i) => c.classList.toggle('on', i === k));
  if (!dogamKindHost) return;
  if (!dogamKindPages[k]) dogamKindPages[k] = [BuildWeaponDogam, BuildNpcDogam, BuildMobDogam, BuildItemDogam][k]();
  dogamKindHost.innerHTML = ''; add(dogamKindHost, dogamKindPages[k]);
}
function BuildWeaponDogam() {
  const root = el('div', 'cmb'), top = el('div', 'top');
  add(top, SectionTitle('YOKAI WEAPON · ENCYCLOPEDIA', '요괴병기 도감', 4));
  if (!(D.dogam || []).length) { const m = '전시 데이터에 요괴병기 도감(dogam)이 없습니다 — gen_showcase.py 로 다시 만드세요.'; console.error(m); add(top, Text(m, 14, 'CSError')); add(root, top); return root; }
  const bar = css(el('div', 'toolbar'), 'margin-top:0');
  add(bar, css(Text(`1차 요괴병기 ${D.dogam.length}종 — 카드를 누르면 능력치 · 스킬 · 얻는 법`, 14, 'CSInk2'), 'white-space:nowrap'),
      SearchBox('이름 · 코드 · 스킬로 찾기', dg.query, q => { dg.query = q; dg.open = null; RefreshDogam(); }), (dogamCount = el('span', 'count')));
  add(top, bar);
  const fams = el('div', 'fams');
  add(fams, chip('전체 계열', !dg.family, () => { dg.family = 0; dg.open = null; RefreshDogam(); }, 'dfam'));
  D.families.forEach(f => add(fams, chip(f.name, dg.family == f.id, () => { dg.family = f.id; dg.open = null; RefreshDogam(); }, 'dfam')));
  add(top, fams); add(root, top);
  dogamBody = el('div', 'list scroll'); add(root, dogamBody);
  RefreshDogam();
  return root;
}
function DogamMatch(e) {
  const q = dg.query.toLowerCase();
  return (!dg.family || e.family == dg.family) && (!q || [e.name, e.code, e.type].concat(e.skills.map(s => s.name)).some(n => String(n).toLowerCase().includes(q)));
}
function RefreshDogam() {
  if (!dogamBody) return;
  dogamBody.innerHTML = ''; dogamBody.scrollTop = 0;
  const open = dg.open ? D.dogam.find(e => String(e.id) === dg.open) : null;
  if (open) { add(dogamBody, DogamDetail(open)); return; }
  dg.open = null;
  const list = D.dogam.filter(DogamMatch); dogamCount.textContent = `${list.length}종`;
  const wrap = el('div', 'dwrap');
  list.forEach(e => add(wrap, DogamCard(e)));
  if (!list.length) add(wrap, Text('찾는 조건에 맞는 요괴병기가 없습니다.', 15, 'CSMuted'));
  add(dogamBody, wrap);
}
function DogamCard(e) {
  const c = el('div', 'dcard'), pf = el('div', 'pf'); add(pf, Img(e.icon, 80, 80));
  add(c, pf, css(Text(e.name, 15, 'CSInk'), 'margin-top:8px'), css(Label(`${e.code} · ${FamilyName(e.family)}`, 12, 'CSMuted'), 'white-space:normal'),
      css(Label(`공격 ${e.atk}` + (e.def > 0 ? ` · 방어 ${e.def}` : '') + ` · Lv ${e.req_level}`, 12, 'CSInk2'), 'margin-top:2px;white-space:normal'));
  c.onclick = () => { dg.open = String(e.id); RefreshDogam(); };
  return c;
}
function DogamDetail(e) {
  const p = css(el('div'), 'margin:2px 24px 28px');
  add(p, css(LinkBtn('← 목록으로', () => { dg.open = null; RefreshDogam(); }), 'margin-bottom:10px'));
  const head = el('div', 'dhead'), pf = el('div', 'pf'); add(pf, Img(e.icon, 128, 128)); add(head, pf);
  const r = el('div'); add(r, Kicker(`${e.code}  ·  ${e.type}  ·  ${FamilyName(e.family)} 계열`), Text(e.name, 28, 'CSInk'));
  if (e.desc) add(r, css(Text(e.desc, 14, 'CSInk2'), 'margin-top:6px'));
  add(head, r); add(p, head);
  add(p, SubHead('능력치'));
  const stats = el('div', 'stats');
  const box = (l, v, b = 'CSInk') => { const s = el('div', 'stat'); add(s, Label(l, 12, 'CSMuted'), Label(v, 20, b)); add(stats, s); };
  box('공격', String(e.atk), 'CSCyan'); box('방어', String(e.def)); box('생성 Lv', e.req_level ? `${e.req_level}` : '-', 'CSLime'); box('얻을 때 Lv', `${e.base_level}`);
  e.stat.forEach(s => box(s.name, String(s.value)));
  add(p, stats, Text('공격 · 방어 = 장착 때 더하는 값, 힘 · 기 · 체 · 속 · 인 = 정보창 능력치 (원작 list_arm). 생성 Lv = 이 캐릭터 레벨부터 생성, 얻을 때 Lv = 요괴병기 자신의 처음 레벨.', 12, 'CSMuted'));
  if (e.skills.length) {
    add(p, SubHead('스킬'));
    const sk = el('div', 'skills');
    e.skills.forEach(s => { const row = el('div', 'skill'), t = css(el('div'), 'margin-left:12px'); add(t, Label(s.name, 15, 'CSInk'), Label(`GP ${s.gp} · 재사용 ${+s.cooldown.toFixed(1)}초`, 12, 'CSMuted')); add(row, KeyCap(s.key), t); add(sk, row); });
    add(p, sk);
  }
  if (e.evolve_to && e.evolve_to.name) {
    add(p, SubHead('진화'));
    const ev = e.evolve_to, row = css(el('div'), 'display:flex;align-items:baseline');
    add(row, css(Text(`요괴병기 Lv ${ev.level} 에 진화 →  `, 15, 'CSInk'), 'white-space:pre'));
    if (D.dogam.some(x => x.id == ev.id)) add(row, css(LinkBtn(`${ev.name} ›`, () => { dg.open = String(ev.id); RefreshDogam(); }), `font-size:${fs(14)}px`));
    else add(row, Text(`${ev.name} (2차)`, 15, 'CSMuted'));
    add(p, row);
  }
  add(p, SubHead('얻는 법'));
  if (!e.get.length) add(p, Text('1차 자료에 얻는 곳이 없습니다.', 14, 'CSMuted'));
  const gets = el('div', 'gets');
  e.get.forEach(g => {
    const br = g.how.includes('BP') ? 'CSCyan' : (g.how.startsWith('생성') || g.how.startsWith('합성')) ? 'CSLime' : 'CSMagenta';
    add(gets, css(Text(g.how, 14, br), 'margin:0 8px 8px 0'));
    const cell = css(el('div'), 'margin-bottom:8px'); add(cell, Text(g.text, 14, 'CSInk'));
    if (g.tab === 'combine' || g.tab === 'create') add(cell, LinkBtn(g.tab === 'create' ? '생성표에서 보기 ›' : '합성표에서 보기 ›', () => OpenCombine(e.name, g.tab === 'create')));
    else if (g.weapon && D.dogam.some(x => x.id == g.weapon)) add(cell, LinkBtn('진화 전 요괴병기 보기 ›', () => { dg.open = String(g.weapon); RefreshDogam(); }));
    add(gets, cell);
  });
  add(p, gets);
  if (e.used_in.length) {
    add(p, SubHead('합성 재료로'));
    e.used_in.forEach(u => add(p, Text(`${e.name} ＋ ${u.with} → ${u.result}`, 14, 'CSInk')));
    add(p, css(LinkBtn('합성표에서 보기 ›', () => OpenCombine(e.name, false)), 'margin-top:4px'));
  }
  return p;
}

// ================================================================ 도감 NPC · 몬스터 (#41) — ShowcaseView.DogamNpcMob.cs 와 같은 배치
function DogamPic(icon, size) { return icon ? Img(icon, size, size) : el('div', 'nopic', '그림 없음'); }
function DogamTop(kicker, title, intro, hint, query, onSearch, allLabel, chips, chosen, group, onPick) {
  const top = el('div', 'top');
  add(top, SectionTitle(kicker, title, 4));
  const bar = css(el('div', 'toolbar'), 'margin-top:0'), count = el('span', 'count');
  add(bar, css(Text(intro, 14, 'CSInk2'), 'white-space:nowrap'), SearchBox(hint, query, onSearch), count);
  add(top, bar);
  const w = el('div', 'fams');
  add(w, chip(allLabel, !chosen, () => onPick(''), group));
  chips.forEach(c => add(w, chip(c, chosen === c, () => onPick(c), group)));
  add(top, w);
  return [top, count];
}
function DogamEmpty(kicker, title, key) {
  const root = el('div', 'cmb'), top = el('div', 'top'), m = `전시 데이터에 ${title}(${key})이 없습니다 — gen_showcase.py 로 다시 만드세요.`;
  console.error(m); add(top, SectionTitle(kicker, title, 4), Text(m, 14, 'CSError')); add(root, top); return root;
}
function DogamCardFrame(icon, name, lines, open) {
  const c = el('div', 'dcard'), pf = el('div', 'pf'); add(pf, DogamPic(icon, 80));
  add(c, pf, css(Text(name, 15, 'CSInk'), 'margin-top:8px'));
  lines.forEach(([t, b]) => { if (t) add(c, css(el('div', 'ln t', t), `color:var(--${b});font-size:${fs(12)}px;line-height:normal`)); });
  c.onclick = open; return c;
}
function Badge(t, b = 'CSCyan') { return css(el('span', 'badge', t), `color:var(--${b});border-color:var(--${b})`); }
function Badges(ts, b) { const w = el('div', 'badges'); ts.forEach(t => add(w, Badge(t, b))); return w; }
function Lines(ls) { const s = el('div'); ls.forEach(l => add(s, css(Text('· ' + l, 14, 'CSInk'), 'margin-bottom:3px'))); return s; }
function DogamHead(icon, kicker, name, desc, badge) {
  const head = el('div', 'dhead'), pf = el('div', 'pf'); add(pf, DogamPic(icon, 128)); add(head, pf);
  const r = el('div'), nm = css(el('div'), 'display:flex;align-items:center');
  add(nm, css(Text(name, 28, 'CSInk'), 'white-space:nowrap')); if (badge) add(nm, css(Badge(badge, 'CSMagenta'), 'margin:6px 0 0 12px'));
  add(r, Kicker(kicker), nm); if (desc) add(r, css(Text(desc, 14, 'CSInk2'), 'margin-top:6px'));
  add(head, r); return head;
}
function OpenShopOf(npc) {
  const i = D.shops.findIndex(s => s.npc == npc); if (i < 0) { console.error(`상점 탭에 NPC ${npc} 상점이 없음`); return; }
  sh.index = i; sh.query = ''; if (pages[TAB_SHOPS]) { pages[TAB_SHOPS].remove(); pages[TAB_SHOPS] = null; } Show(TAB_SHOPS);
}

const nd = { query: '', fn: '', open: null };
let npcBody = null, npcCount = null;
function BuildNpcDogam() {
  if (!(D.npc_dogam || []).length) return DogamEmpty('NPC · ENCYCLOPEDIA', 'NPC 도감', 'npc_dogam');
  const root = el('div', 'cmb'), fns = [...new Set(D.npc_dogam.flatMap(e => e.fn))];
  const [top, cnt] = DogamTop('NPC · ENCYCLOPEDIA', 'NPC 도감', `1차 NPC ${D.npc_dogam.length}명 — 카드를 누르면 있는 곳 · 기능 · 인사말`, '이름 · 맵 · 기능으로 찾기', nd.query,
    q => { nd.query = q; nd.open = null; RefreshNpcDogam(); }, '전체 기능', fns, nd.fn, 'nfn', f => { nd.fn = f; nd.open = null; RefreshNpcDogam(); });
  npcCount = cnt; add(root, top);
  npcBody = el('div', 'list scroll'); add(root, npcBody);
  RefreshNpcDogam(); return root;
}
function NpcMatch(e) {
  const q = nd.query.toLowerCase();
  return (!nd.fn || e.fn.includes(nd.fn)) && (!q || [e.name].concat(e.fn, e.places.map(p => p.map), e.missions).some(n => String(n).toLowerCase().includes(q)));
}
function RefreshNpcDogam() {
  if (!npcBody) return;
  npcBody.innerHTML = ''; npcBody.scrollTop = 0;
  const open = nd.open ? D.npc_dogam.find(e => String(e.id) === nd.open) : null;
  if (open) { add(npcBody, NpcDetail(open)); return; }
  nd.open = null;
  const list = D.npc_dogam.filter(NpcMatch); npcCount.textContent = `${list.length}명`;
  const wrap = el('div', 'dwrap');
  list.forEach(e => {
    const where = e.places.length ? e.places[0].map + (e.places.length > 1 ? ` 외 ${e.places.length - 1}곳` : '') : e.missions.length ? `미션 ${e.missions.length}곳` : '';
    const fn = e.fn.length ? e.fn.slice(0, 3).join(' · ') + (e.fn.length > 3 ? ' …' : '') : '';
    add(wrap, DogamCardFrame(e.icon, e.name, [[where, 'CSMuted'], [fn, 'CSCyan']], () => { nd.open = String(e.id); RefreshNpcDogam(); }));
  });
  if (!list.length) add(wrap, Text('찾는 조건에 맞는 NPC 가 없습니다.', 15, 'CSMuted'));
  add(npcBody, wrap);
}
function NpcDetail(e) {
  const p = css(el('div'), 'margin:2px 24px 28px');
  add(p, css(LinkBtn('← 목록으로', () => { nd.open = null; RefreshNpcDogam(); }), 'margin-bottom:10px'));
  add(p, DogamHead(e.icon, 'NPC' + (e.places.length ? '  ·  ' + e.places[0].map : ''), e.name, e.desc));
  if (e.desc) add(p, css(Label('위 글 = 원작 NPC 인사말 (○○ = 내 캐릭터 이름)', 12, 'CSMuted'), 'margin:6px 0 0 150px'));
  if (e.places.length) {
    add(p, SubHead('있는 곳 · 기능'));
    const g = el('div', 'nplaces');
    e.places.forEach(pl => {
      add(g, css(Text(pl.map, 15, 'CSInk'), 'margin:0 8px 10px 0'));
      const cell = css(el('div'), 'margin-bottom:10px');
      add(cell, pl.fn.length ? Badges(pl.fn) : Text('대화 · 퀘스트', 14, 'CSMuted'));
      if (pl.shop) add(cell, LinkBtn('상점 판매 목록 보기 ›', () => OpenShopOf(pl.shop)));
      add(g, cell);
    });
    add(p, g, Text('기능 = 원작 NPC 대화 선택지 머리말 ([상점] · [창고] 등) 그대로.', 12, 'CSMuted'));
  }
  if (e.quest_count) add(p, SubHead(`주는 퀘스트 ${e.quest_count}개`), Text(e.quests.join(' · ') + (e.quest_count > e.quests.length ? ` 외 ${e.quest_count - e.quests.length}개` : ''), 14, 'CSInk'));
  if (e.missions.length) add(p, SubHead('미션에서 만남'), Lines(e.missions));
  return p;
}

const md = { query: '', kind: '', open: null };
let mobBody = null, mobCount = null;
function LvText(a, b) { return a === b ? `Lv ${a}` : `Lv ${a}~${b}`; }
function BpText(a, b) { return a === b ? `${a} BP` : `${a}~${b} BP`; }
function BuildMobDogam() {
  if (!(D.mob_dogam || []).length) return DogamEmpty('MONSTER · ENCYCLOPEDIA', '몬스터 도감', 'mob_dogam');
  const root = el('div', 'cmb');
  const [top, cnt] = DogamTop('MONSTER · ENCYCLOPEDIA', '몬스터 도감', `1차 몬스터 ${D.mob_dogam.length}종 — 카드를 누르면 나오는 곳 · 드롭 · BP`, '이름 · 맵 · 드롭 아이템으로 찾기', md.query,
    q => { md.query = q; md.open = null; RefreshMobDogam(); }, '전체', ['일반', '보스'], md.kind, 'mkind', k => { md.kind = k; md.open = null; RefreshMobDogam(); });
  mobCount = cnt; add(root, top);
  mobBody = el('div', 'list scroll'); add(root, mobBody);
  RefreshMobDogam(); return root;
}
function MobMatch(e) {
  const q = md.query.toLowerCase();
  return (!md.kind || (md.kind === '보스') === !!e.boss) && (!q || [e.name].concat(e.places, e.drops).some(n => String(n).toLowerCase().includes(q)));
}
function RefreshMobDogam() {
  if (!mobBody) return;
  mobBody.innerHTML = ''; mobBody.scrollTop = 0;
  const open = md.open ? D.mob_dogam.find(e => String(e.id) === md.open) : null;
  if (open) { add(mobBody, MobDetail(open)); return; }
  md.open = null;
  const list = D.mob_dogam.filter(MobMatch); mobCount.textContent = `${list.length}종`;
  const wrap = el('div', 'dwrap');
  list.forEach(e => {
    const where = e.places.length ? e.places[0] + (e.places.length > 1 ? ` 외 ${e.places.length - 1}곳` : '') : '';
    add(wrap, DogamCardFrame(e.icon, e.name, [[LvText(e.lv_min, e.lv_max) + (e.boss ? ' · 보스' : ''), e.boss ? 'CSMagenta' : 'CSInk2'], [where, 'CSMuted']],
      () => { md.open = String(e.id); RefreshMobDogam(); }));
  });
  if (!list.length) add(wrap, Text('찾는 조건에 맞는 몬스터가 없습니다.', 15, 'CSMuted'));
  add(mobBody, wrap);
}
function MobDetail(e) {
  const p = css(el('div'), 'margin:2px 24px 28px');
  add(p, css(LinkBtn('← 목록으로', () => { md.open = null; RefreshMobDogam(); }), 'margin-bottom:10px'));
  add(p, DogamHead(e.icon, 'MONSTER  ·  ' + (e.boss ? '보스' : '일반'), e.name, '', e.boss ? '보스' : null));
  add(p, SubHead('레벨 · BP'));
  const stats = el('div', 'stats');
  const box = (l, v, b = 'CSInk') => { const s = el('div', 'stat'); add(s, Label(l, 12, 'CSMuted'), Label(v, 20, b)); add(stats, s); };
  box('레벨', LvText(e.lv_min, e.lv_max), 'CSLime'); box('처치 BP', BpText(e.bp_min, e.bp_max), 'CSCyan'); box('종류', e.boss ? '보스' : '일반', e.boss ? 'CSMagenta' : 'CSInk');
  add(p, stats, Text('처치 BP = 잡을 때마다 이 범위 안에서 랜덤 (몬스터별 기본값).', 12, 'CSMuted'));
  if (e.places.length) add(p, SubHead(`나오는 곳 ${e.places.length}곳`), Lines(e.places));
  if (e.variants.length > 1) {
    add(p, SubHead(`같은 이름 ${e.variants.length}종류`));
    const g = el('div', 'mvars');
    e.variants.forEach(v => add(g, css(Text(`Lv ${v.level}` + (v.boss ? ' 보스' : ''), 14, v.boss ? 'CSMagenta' : 'CSLime'), 'margin:0 8px 8px 0'),
      css(Text(BpText(v.bp_min, v.bp_max), 14, 'CSCyan'), 'margin:0 8px 8px 0'), css(Text(v.places.join(' · '), 14, 'CSInk'), 'margin-bottom:8px')));
    add(p, g);
  }
  // 드롭 (#30): 같은 이름이라도 번호마다 드롭이 다르면 번호별로
  const vd = v => (v.drops || []).join(String.fromCharCode(1));
  if (e.variants.length > 1 && e.variants.some(v => vd(v) !== vd(e.variants[0]))) {
    add(p, SubHead(`드롭 ${e.drops.length}가지 — 레벨 · 나오는 곳마다 다름`));
    e.variants.forEach(v => {
      add(p, css(Text(`Lv ${v.level}` + (v.boss ? ' 보스' : '') + (v.places.length ? '  ·  ' + v.places.join(' · ') : ''), 14, v.boss ? 'CSMagenta' : 'CSLime'), 'margin:4px 0 6px'));
      add(p, (v.drops || []).length ? Badges(v.drops, 'CSInk2') : Text('드롭 없음', 14, 'CSMuted'));
    });
  } else if (e.drops.length) add(p, SubHead(`드롭 ${e.drops.length}가지`), Badges(e.drops, 'CSInk2'));
  if (e.drops.length) add(p, Text('원작 드롭표에 있는 아이템 전부 (요괴병기 · GX-Seed · 장비 먼저, 재료 · 기타는 뒤). 나오는 확률은 싣지 않습니다.', 12, 'CSMuted'));
  return p;
}
function OpenMobDogam(id) {
  if (!D.mob_dogam.some(m => String(m.id) === String(id))) { console.error(`몬스터 도감에 몬스터 ${id} 항목이 없음`); return; }
  md.open = String(id); ShowDogamKind(2); RefreshMobDogam();
}

// ================================================================ 아이템 드롭 찾기 (#30) — ShowcaseView.DogamItem.cs 와 같은 배치
const idg = { query: '', kind: '', open: null };
let itemBody = null, itemCount = null;
const ItemKey = e => e.kind + String.fromCharCode(1) + e.name;
const MobLv = f => `Lv ${f.level}` + (f.boss ? ' 보스' : '');
function BuildItemDogam() {
  if (!(D.drop_items || []).length) return DogamEmpty('ITEM · DROP', '아이템 드롭 찾기', 'drop_items');
  const root = el('div', 'cmb'), kinds = [...new Set(D.drop_items.map(e => e.kind))];
  const [top, cnt] = DogamTop('ITEM · DROP', '아이템 드롭 찾기', `몬스터가 떨어뜨리는 1차 아이템 ${D.drop_items.length}가지 — 누르면 떨어뜨리는 몬스터 · 나오는 곳`, '아이템 이름 · 몬스터 이름으로 찾기', idg.query,
    q => { idg.query = q; idg.open = null; RefreshItemDogam(); }, '전체 종류', kinds, idg.kind, 'ikind', k => { idg.kind = k; idg.open = null; RefreshItemDogam(); });
  itemCount = cnt; add(root, top);
  itemBody = el('div', 'list scroll'); add(root, itemBody);
  RefreshItemDogam(); return root;
}
function ItemMatch(e) {
  const q = idg.query.toLowerCase();
  return (!idg.kind || e.kind === idg.kind) && (!q || e.name.toLowerCase().includes(q) || e.from.some(f => f.name.toLowerCase().includes(q)));
}
function RefreshItemDogam() {
  if (!itemBody) return;
  itemBody.innerHTML = ''; itemBody.scrollTop = 0;
  const open = idg.open ? D.drop_items.find(e => ItemKey(e) === idg.open) : null;
  if (open) { add(itemBody, ItemDetail(open)); return; }
  idg.open = null;
  const list = D.drop_items.filter(ItemMatch); itemCount.textContent = `${list.length}가지`;
  const sp = css(el('div'), 'margin:4px 24px 24px');
  list.forEach(e => {
    const row = el('div', 'irow'), l = css(el('div'), 'margin-right:12px'), r = el('div');
    add(l, Text(e.name, 15, 'CSInk'), Label(`${e.kind} · 몬스터 ${e.from.length}종`, 12, 'CSMuted'));
    e.from.slice(0, 2).forEach(f => add(r, css(Text(`${f.name}  ${MobLv(f)}` + (f.places.length ? '  ·  ' + f.places[0] + (f.places.length > 1 ? ` 외 ${f.places.length - 1}곳` : '') : ''), 14, f.boss ? 'CSMagenta' : 'CSInk2'), 'line-height:normal;margin-bottom:2px')));
    if (e.from.length > 2) add(r, Label(`외 ${e.from.length - 2}종 — 누르면 전부`, 12, 'CSMuted'));
    add(row, l, r); row.onclick = () => { idg.open = ItemKey(e); RefreshItemDogam(); };
    add(sp, row);
  });
  if (!list.length) add(sp, Text('찾는 조건에 맞는 아이템이 없습니다. 몬스터가 떨어뜨리지 않는 아이템(상점 · 퀘스트 보상 등)은 여기 없습니다.', 15, 'CSMuted'));
  add(itemBody, sp);
}
function ItemDetail(e) {
  const p = css(el('div'), 'margin:2px 24px 28px');
  add(p, css(LinkBtn('← 목록으로', () => { idg.open = null; RefreshItemDogam(); }), 'margin-bottom:10px'));
  add(p, Kicker(`ITEM  ·  ${e.kind}`), Text(e.name, 28, 'CSInk'), SubHead(`떨어뜨리는 몬스터 ${e.from.length}종`));
  const g = el('div', 'ifrom');
  e.from.forEach(f => add(g, css(LinkBtn(`${f.name} ›`, () => OpenMobDogam(f.mob)), 'margin:0 8px 10px 0;align-self:start'),
    css(Text(MobLv(f), 14, f.boss ? 'CSMagenta' : 'CSLime'), 'margin:0 8px 10px 0'), css(Text(f.places.length ? f.places.join(String.fromCharCode(10)) : '-', 14, 'CSInk'), 'margin-bottom:10px;white-space:pre-line')));
  add(p, g, Text('이름이 비슷해도 레벨 · 나오는 곳이 다르면 다른 몬스터입니다 (예: 앨리오 · 징벌의 앨리오 · 미궁의 앨리오). 몬스터 이름을 누르면 몬스터 도감 상세. 나오는 확률은 싣지 않습니다.', 12, 'CSMuted'));
  return p;
}

// ================================================================ 재화 · 상점 (W8)
const sh = { query: '', index: 0 };
let shopList = null, shopCount = null;
const SHOP_MAX = 200;
function Bullets(title, lines) { const s = el('div'); add(s, Label(title, 13, 'CSMuted')); lines.forEach(l => add(s, css(Text('· ' + l, 14, 'CSInk'), 'margin-top:3px'))); return s; }
function BuildShops() {
  const p = css(el('div'), 'margin:0 36px 32px');
  add(p, SectionTitle('CURRENCY', '재화 — 원 · BP · GP', 24));
  const cur = D.currency;
  if (!cur) { const m = '전시 데이터에 재화 안내(currency)가 없습니다 — gen_showcase.py 로 다시 만드세요.'; console.error(m); add(p, Text(m, 14, 'CSError')); }
  else {
    if (cur.note) add(p, css(Text(cur.note, 14, 'CSInk2'), 'margin-bottom:12px'));
    cur.cards.forEach(c => {
      const card = el('div', 'ccard'), inn = css(el('div', 'in'), `border-left-color:var(--C${c.brush})`);
      const top = css(el('div'), 'display:flex;align-items:center');
      add(top, Label(c.name, 30, 'C' + c.brush), css(Kicker(c.kicker, 'C' + c.brush), 'margin:6px 0 0 12px'));
      const cols = el('div', 'ccols'); add(cols, Bullets('얻는 곳', c.earn), el('div'), Bullets('쓰는 곳', c.spend));
      add(inn, top, Text(c.what, 14, 'CSInk2'), cols); add(card, inn); add(p, card);
    });
  }
  add(p, SectionTitle('NPC SHOP', '상점 판매 목록'));
  if (!(D.shops || []).length) { add(p, Text('전시 데이터에 상점 목록(shops)이 없습니다.', 14, 'CSError')); return Scroll(p); }
  add(p, Text('원작 NPC 대화의 [상점] · [BP상점] 품목 그대로 (1차 · 한국판 NPC). 값은 1개 기준.', 14, 'CSInk2'));
  const bar = css(el('div', 'toolbar'), 'margin-left:-10px;margin-top:10px');
  add(bar, SearchBox('아이템 이름으로 찾기 (전체 상점에서)', sh.query, q => { sh.query = q; RefreshShops(); }), (shopCount = el('span', 'count')));
  add(p, bar);
  const chips = css(el('div', 'fams'), 'margin-top:10px');
  add(chips, chip('전체 상점', sh.index < 0, () => { sh.index = -1; RefreshShops(); }, 'shop'));
  D.shops.forEach((s, i) => { const c = chip(s.chip || `${s.name} · ${s.label}`, sh.index === i, () => { sh.index = i; RefreshShops(); }, 'shop'); c.title = `${s.name} (${s.map}) · ${s.label} ${s.items.length}가지`; add(chips, c); });
  add(p, chips);
  shopList = css(el('div'), 'margin-top:6px'); add(p, shopList);
  RefreshShops();
  return Scroll(p);
}
function RefreshShops() {
  if (!shopList) return;
  shopList.innerHTML = '';
  const q = sh.query.toLowerCase();
  const shops = sh.index >= 0 && !q ? [D.shops[sh.index]] : D.shops;
  const rows = [];
  shops.forEach(s => s.items.forEach(it => { if (!q || it.name.toLowerCase().includes(q) || it.kind.toLowerCase().includes(q)) rows.push([s, it]); }));
  shopCount.textContent = `${rows.length}가지`;
  if (shops.length === 1) add(shopList, css(Text(`${shops[0].name} (${shops[0].map}) · ${shops[0].label}`, 17, 'CSInk'), 'margin:4px 0 8px'));
  if (!rows.length) { add(shopList, Text('찾는 조건에 맞는 물건이 없습니다.', 15, 'CSMuted')); return; }
  const wrap = el('div', 'swrap');
  rows.slice(0, SHOP_MAX).forEach(([s, it]) => {
    const r = el('div', 'srow'), pf = el('div', 'pf'); add(pf, Img(it.icon, 46, 46));
    const mid = css(el('div'), 'margin-right:8px;min-width:0'); add(mid, Text(it.name, 14, 'CSInk'), Label(shops.length > 1 ? `${it.kind} · ${s.name} ${s.label}` : it.kind, 12, 'CSMuted'));
    const bp = s.currency === 'bp';
    add(r, pf, mid, Label(bp ? `${it.price.toLocaleString('ko-KR')} BP` : `${it.price.toLocaleString('ko-KR')}원`, 15, bp ? 'CSCyan' : 'CSLime'));
    add(wrap, r);
  });
  add(shopList, wrap);
  if (rows.length > SHOP_MAX) add(shopList, Text(`${rows.length}가지 중 ${SHOP_MAX}가지만 보입니다 — 상점을 고르거나 검색으로 좁혀 주세요.`, 14, 'CSMagenta'));
}

// ================================================================ 피드백 (W7) — 미리보기: 가짜 예시 글, 서버 동작 없음 (런처는 로그인 회원만 · /feedback API)
const FB_SAMPLE = [
  { id: 3, title: '2단 점프 높이가 조금 낮은 것 같아요', author: '예시회원A', comments: 2, date: '2026.11.29 21:10', mine: true,
    body: '수련의 방 마지막 단이 2단 점프로 아슬아슬하게 안 닿습니다.\n원작보다 조금 낮게 느껴져요.',
    cmts: [{ author: '예시회원B', date: '2026.11.29 21:20', body: '저도 같은 곳에서 막혔어요.', mine: false }, { author: '예시회원A', date: '2026.11.29 21:31', body: '확인 감사합니다!', mine: true }] },
  { id: 2, title: '합성표에서 바로 도감으로 가니까 편하네요', author: '예시회원B', comments: 0, date: '2026.11.29 20:02', mine: false, body: '예시 본문입니다.', cmts: [] },
  { id: 1, title: '런처 글자가 커져서 잘 보입니다', author: '예시회원C', comments: 1, date: '2026.11.28 23:45', mine: false, body: '예시 본문입니다.', cmts: [{ author: '예시회원A', date: '2026.11.29 09:00', body: '동의합니다.', mine: false }] },
];
let fbRoot = null;
function BuildFeedback() { const s = Scroll((fbRoot = css(el('div'), 'margin:0 36px 32px'))); FbList(); return s; }
function FbReset(title) { fbRoot.innerHTML = ''; add(fbRoot, SectionTitle('FEEDBACK', title, 24), el('div', 'pvnote', '미리보기 — 아래 글은 가짜 예시이고 동작(저장 · 삭제)은 없습니다. 런처에서는 로그인한 회원만 보고 쓸 수 있습니다.')); }
function FbOut() {
  FbReset('피드백');
  const b = el('div'); add(b, Text('로그인하면 피드백을 남길 수 있습니다', 20, 'CSInk'),
    css(Text('오른쪽 패널에서 로그인하면 피드백 글을 읽고 쓸 수 있습니다. 게시판은 로그인한 회원만 볼 수 있고, 내가 쓴 글 · 댓글만 고치거나 지울 수 있습니다.', 14, 'CSInk2'), 'margin-top:6px'));
  add(fbRoot, Card(b, '4px 0 0', 'CSCyan'));
}
function FbList() {
  FbReset('피드백');
  const top = css(el('div'), 'display:flex;align-items:center;margin:-6px 0 10px');
  add(top, css(Text('고칠 점 · 버그 · 바라는 점을 남겨 주세요. 수정 · 삭제는 쓴 사람만 할 수 있습니다.', 14, 'CSInk2'), 'flex:1;margin-right:12px'), Btn('글쓰기', '', FbForm));
  add(fbRoot, top);
  const t = el('div', 'fbtable');
  [['번호', 'c'], ['제목', ''], ['작성자', 'c'], ['날짜', 'c']].forEach(([h, c]) => { const d = el('div', 'h ' + c); add(d, Label(h, 13, 'CSMuted')); add(t, d); });
  FB_SAMPLE.forEach(p => {
    const cells = [el('div', 'c r'), el('div', 'r'), el('div', 'c r'), el('div', 'c r')];
    add(cells[0], Label(String(p.id), 13, 'CSMuted'));
    const tt = Text(p.title, 15, 'CSInk');
    if (p.comments) add(tt, css(el('span', null, `  [${p.comments}]`), 'color:var(--CSCyan);white-space:pre'));
    if (p.mine) add(tt, css(el('span', null, '  내 글'), `color:var(--CSLime);font-size:${fs(12)}px;white-space:pre`));
    add(cells[1], tt); add(cells[2], Label(p.author, 14, 'CSInk2')); add(cells[3], Label(p.date.slice(0, 10), 13, 'CSMuted'));
    cells.forEach(c => { c.onclick = () => FbPost(p); c.onmouseenter = () => cells.forEach(x => x.style.background = 'var(--CSCyanTint)'); c.onmouseleave = () => cells.forEach(x => x.style.background = ''); add(t, c); });
  });
  add(fbRoot, t);
  const pager = css(el('div'), 'display:flex;justify-content:center;align-items:center;margin-top:16px');
  add(pager, Btn('‹ 이전', 'second off'), css(Label('1 / 1', 15, 'CSInk2'), 'margin:0 16px'), Btn('다음 ›', 'second off'));
  add(fbRoot, pager, Text(`전체 ${FB_SAMPLE.length}개`, 12, 'CSMuted'));
}
function FbPost(p) {
  FbReset('피드백');
  add(fbRoot, css(LinkBtn('← 목록으로', FbList), 'margin:-6px 0 8px'));
  const h = el('div', 'fbhead'); add(h, Text(p.title, 22, 'CSInk'), Label(`${p.author}   ·   ${p.date}`, 13, 'CSMuted')); add(fbRoot, h);
  add(fbRoot, css(Text(p.body, 15, 'CSInk'), 'margin:16px 4px 20px'));
  if (p.mine) { const a = css(el('div'), 'display:flex;justify-content:flex-end;align-items:center;gap:8px'); add(a, Btn('수정', 'second', FbForm), Btn('삭제', 'danger')); add(fbRoot, a); }
  add(fbRoot, SubHead(`댓글 ${p.cmts.length}`, 10));
  p.cmts.forEach(c => {
    const b = css(el('div'), 'border-bottom:1px solid var(--CSLine);padding:10px 4px'), hd = css(el('div'), 'display:flex;justify-content:space-between;align-items:center');
    const who = css(el('div'), `font-size:${fs(14)}px;color:var(--CSInk)`); who.append(c.author); add(who, css(el('span', null, `   ${c.date}`), `font-size:${fs(12)}px;color:var(--CSMuted);white-space:pre`));
    add(hd, who); if (c.mine) { const a = el('div'); add(a, LinkBtn('수정'), css(LinkBtn('삭제'), 'margin-left:12px;color:var(--CSError)')); add(hd, a); }
    add(b, hd, css(Text(c.body, 14, 'CSInk2'), 'margin-top:4px')); add(fbRoot, b);
  });
  add(fbRoot, css(el('div', 'fbbox'), 'height:96px;margin-top:10px'));
  const row = css(el('div'), 'display:flex;justify-content:space-between;align-items:center;margin-top:8px'); add(row, Label('0 / 1000', 12, 'CSMuted'), Btn('댓글 쓰기')); add(fbRoot, row);
}
function FbForm() {
  FbReset('피드백 쓰기');
  add(fbRoot, Label('제목', 14, 'CSInk2'), css(el('div', 'fbbox'), 'height:42px;margin-top:6px'), css(Label('0 / 100', 12, 'CSMuted'), 'text-align:right;margin:4px 0 10px'),
      Label('내용', 14, 'CSInk2'), css(el('div', 'fbbox'), 'height:300px;margin-top:6px'), css(Label('0 / 4000', 12, 'CSMuted'), 'text-align:right;margin-top:4px'));
  const row = css(el('div'), 'display:flex;justify-content:flex-end;gap:8px;margin-top:12px'); add(row, Btn('등록'), Btn('취소', 'second', FbList)); add(fbRoot, row);
}

// ================================================================ 탭
// 공지사항 · 릴리즈 노트 (#40) — 런처는 로그인 뒤 API(/notices) · GitHub Releases 에서 받음 → 미리보기엔 데이터 없음, 메뉴 자리만 맞춤
function BuildNoticeStub(en, ko, note) { const root = el('div'); add(root, SectionTitle(en, ko, 4), css(Text(note, 14, 'CSMuted'), 'margin-top:8px')); return root; }
const BuildNotice = () => BuildNoticeStub('NOTICE', '공지사항', '미리보기 없음 — 런처에서 로그인하면 관리자가 쓴 공지(고정 먼저 · 최신순)가 보입니다 (ShowcaseView.Notice.cs).');
const BuildReleases = () => BuildNoticeStub('RELEASE NOTES', '릴리즈 노트', '미리보기 없음 — 런처가 GitHub Releases 에서 판별 변경 내용을 받아 보여 줍니다 (ShowcaseView.Releases.cs).');
const builders = [BuildHome, BuildDogam, BuildCombine, BuildStory, BuildShops, BuildSpecs, BuildFeedback, BuildNotice, BuildReleases];
const tabEls = TABS.map((name, i) => { const t = el('div', 'tab', name); t.onclick = () => Show(i); add(nav, t); return t; });
function Show(i) {
  tabEls.forEach((t, k) => t.classList.toggle('on', k === i));
  if (!pages[i]) { const pg = el('div', 'page'); add(pg, builders[i]()); add(host, pg); pages[i] = pg; }
  pages.forEach((pg, k) => pg && pg.classList.toggle('on', k === i));
  const sc = pages[i].querySelector('.scroll'); if (sc) sc.scrollTop = 0;
  return pages[i];
}
// #tab=2&s=50&q=블루&mode=create&fam=대검 · #tab=1&w=10002 · #tab=4&shop=2 · #tab=6&fb=post (캡처 · 비교용)
const hp = new URLSearchParams(location.hash.slice(1));
if (hp.get('q')) st.query = hp.get('q');
if (hp.get('mode') === 'create') st.create = true;
if (hp.get('fam')) { const f = D.families.find(x => x.name === hp.get('fam')); if (f) st.family = f.id; }
if (hp.get('w')) dg.open = hp.get('w');
if (hp.get('kind')) dogamKind = Math.max(0, Math.min(2, parseInt(hp.get('kind'), 10) || 0));   // 도감 종류 (#41)
if (hp.get('n')) nd.open = hp.get('n');
if (hp.get('m')) md.open = hp.get('m');
if (hp.get('shop')) sh.index = parseInt(hp.get('shop'), 10);
const pg = Show(Math.max(0, Math.min(TABS.length - 1, parseInt(hp.get('tab') || '0', 10) || 0)));
if (hp.get('fb') === 'post') FbPost(FB_SAMPLE[0]); else if (hp.get('fb') === 'form') FbForm(); else if (hp.get('fb') === 'out') FbOut();
if (hp.get('s')) { const sc = pg.querySelector('.cmb .list, .scroll'); const go = () => { sc.scrollTop = (sc.scrollHeight - sc.clientHeight) * parseFloat(hp.get('s')) / 100; };
  if (document.readyState === 'complete') go(); else window.addEventListener('load', go); }
})();
</script>
</body></html>
'''


if __name__ == '__main__':
    write_preview(None, sys.argv[1] if len(sys.argv) > 1 else DEFAULT_OUT)
