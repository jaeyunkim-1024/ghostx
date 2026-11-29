"""런처 전시 페이지 로컬 HTML 미리보기 생성기 (QA 3-2 #22 추가 요청, 사용자 2026-11-29).

사용: python -I -X utf8 tools/site/gen_showcase_preview.py [출력.html]
      (gen_showcase.py 가 showcase.json 을 만든 뒤 자동으로 이것도 부름 — 다시 만들기 명령 하나로 둘이 같이 갱신)

목적: 전시 페이지 피드백 · 수정 때마다 런처를 빌드해 켜지 않고, 브라우저로 이 HTML 을 열어 보고 피드백 → 런처(ShowcaseView.cs)에도 반영.
  - 내용 = 런처와 같은 launcher/GhostX.Launcher/Showcase/showcase.json (HTML 안에 그대로 넣음).
  - 색 = 런처 App.xaml 의 <Color x:Key="C…"> 값을 그대로 읽어 CSS 변수로 (색은 App.xaml 한 곳에서만 고침).
  - 배치 · 글자 크기 · 간격 = ShowcaseView.cs 의 WPF 값(DIP = px)을 그대로 옮김. 창 = 1280×760 (왼쪽 전시 848 · 오른쪽 패널 430).
  - 그림 = 리포 docs/showcase/{img,icons} 를 상대 경로로, 글꼴 = 클라 Fonts 폴더 도현체 · Orbitron (외부 CDN 없음 → 더블클릭으로 열림).
  - 오른쪽 로그인 패널은 모양만(입력 · 버튼 동작 없음) — 전시 영역과의 경계 · 어울림을 같이 보려고 둠.
  - 주소 뒤 #tab=2&s=50&q=블루&mode=create&fam=대검 로 탭 · 스크롤(%) · 검색 · 합성/생성 · 계열을 바로 고름 (캡처 · 비교용).
ShowcaseView.cs 의 화면을 바꾸면 이 파일의 같은 부분도 같이 고칠 것 (각 함수 이름을 C# 과 같게 둠).
"""
import json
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
    font_or = rel_url(os.path.join(FONTS, 'Orbitron-Black.ttf'), out_dir)
    icon = rel_url(ICON, out_dir)
    css_vars = '\n'.join(f'  --{k}: {v};' for k, v in sorted(cols.items()))
    blob = json.dumps(data, ensure_ascii=False).replace('</', '<\\/')
    html = (TEMPLATE
            .replace('/*@VARS@*/', css_vars)
            .replace('@FONT_DO@', font_do).replace('@FONT_OR@', font_or).replace('@ICON@', icon)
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
@font-face { font-family: "GxOrbitron"; src: url("@FONT_OR@"); }
:root {
/*@VARS@*/
}
* { box-sizing: border-box; margin: 0; padding: 0; }
html, body { height: 100%; }
body { background: #3a3f47; font-family: "GxDoHyeon", "Malgun Gothic", sans-serif; display: flex; align-items: center; justify-content: center; min-height: 760px; }
.win { width: 1280px; height: 760px; border: 1px solid #1A2638; display: flex; overflow: hidden; flex: none; }
.tech { font-family: "GxOrbitron", "GxDoHyeon", sans-serif; }
img { display: block; }

/* ---------- 왼쪽 전시 (밝은 테마) ---------- */
.left { flex: 1; min-width: 0; background: var(--CSPage); color: var(--CSInk); display: flex; flex-direction: column; }
.nav { height: 40px; flex: none; display: flex; align-items: stretch; border-bottom: 1px solid var(--CSLine); }
.nav .ico { width: 22px; height: 22px; margin: 9px 8px 0 14px; }
.nav .brand { font-size: 13px; margin-right: 22px; align-self: center; color: var(--CSInk); }
.nav .tab { font-size: 15px; color: var(--CSMuted); padding: 2px 14px 0; margin-right: 4px; cursor: pointer; display: flex; align-items: center; position: relative; user-select: none; }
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
.kicker { font-family: "GxOrbitron", "GxDoHyeon", sans-serif; font-size: 11px; margin-bottom: 4px; color: var(--CSCyan); }
.sec { margin: 30px 0 14px; }
.sec .ttl { font-size: 26px; line-height: 39px; color: var(--CSInk); }
.sec .bar { width: 56px; height: 3px; background: var(--CSCyan); margin-top: 6px; }
.card { background: var(--CSPage); border: 1px solid var(--CSLine); padding: 14px 16px; margin-bottom: 10px; }
.grid { display: grid; margin: 0 -5px; }
.grid > .card, .grid > .tile { margin: 0 5px 10px; }
.row { display: flex; justify-content: space-between; align-items: flex-start; }
.num { font-family: "GxOrbitron", sans-serif; font-size: 13px; color: var(--CSMuted); }
.err { color: var(--CSError); font-size: 11px; }

/* 홈 대문 (어두운 키 비주얼 그대로) */
.hero { height: 560px; position: relative; overflow: hidden; background-size: cover; background-position: left top; }
.hero .shade { position: absolute; inset: 0; background: linear-gradient(180deg, rgba(5,7,12,0) 45%, rgba(5,7,12,.949) 100%); }
.hero .over { position: absolute; left: 40px; right: 40px; bottom: 26px; }
.hero .title { font-size: 46px; color: var(--CText); text-shadow: 0 0 16px rgba(0,0,0,.9), 0 0 6px rgba(0,0,0,.7); line-height: 1.25; }
.hero .title b { font-weight: normal; color: var(--CLime); }
.hero .meta { display: flex; flex-wrap: wrap; align-items: center; margin-top: 12px; }
.hero .meta .sq { width: 10px; height: 10px; background: var(--CLime); margin-right: 18px; }
.hero .meta .it { display: flex; align-items: center; margin: 0 26px 4px 0; }
.hero .meta .lb { font-family: "GxOrbitron", "GxDoHyeon", sans-serif; font-size: 11px; color: var(--CMuted); margin-right: 8px; }
.hero .meta .vl { font-size: 17px; color: var(--CText); }
.tile { border: 1px solid transparent; cursor: pointer; }
.tile:hover { border-color: var(--CSCyan); }
.tile img { width: 100%; }
.keys { display: flex; flex-wrap: wrap; }
.key { width: 360px; display: flex; align-items: center; margin: 0 18px 10px 0; }
.cap { min-width: 64px; padding: 4px 10px; border: 1px solid var(--CSEdge); border-bottom-width: 3px; background: var(--CSSub); font-size: 15px; text-align: center; color: var(--CSInk); line-height: 20px; }
.key .act { font-size: 14px; margin-left: 12px; line-height: 21px; color: var(--CSInk); }

/* 표 */
table.tbl { width: 100%; border-collapse: collapse; margin: 6px 0 18px; }
table.tbl td { border-bottom: 1px solid var(--CSLine); padding: 9px 12px; vertical-align: top; font-size: 14px; line-height: 21px; }
table.tbl tr.head td { background: var(--CSHead); font-size: 13px; color: var(--CSCyan); }
table.tbl tr.z td { background: var(--CSSub); }

/* 합성표 */
.cmb { display: flex; flex-direction: column; height: 100%; }
.cmb .top { flex: none; margin: 14px 24px 6px; }
.cmb .list { flex: 1; min-height: 0; }
.cmb .list .in { margin: 4px 24px 24px; }
.toolbar { display: flex; align-items: center; margin-top: 12px; }
.chip { font-size: 14px; color: var(--CSInk2); background: var(--CSPage); border: 1px solid var(--CSEdge); padding: 5px 12px; margin-right: 6px; cursor: pointer; user-select: none; line-height: 18px; }
.chip:hover { border-color: var(--CSCyan); background: var(--CSCyanTint); }
.chip.on { background: var(--CSCyan); border-color: var(--CSCyan); color: var(--CSPage); }
.search { flex: 1; height: 32px; margin-left: 10px; font-family: inherit; font-size: 14px; color: var(--CSInk); background: var(--CSPage); border: 1px solid var(--CSEdge); padding: 0 12px; outline: none; }
.search:hover { border-color: var(--CSCyan); }
.search:focus { border: 2px solid var(--CSCyan); padding: 0 11px; }
.search::placeholder { color: var(--CSMuted); opacity: 1; }
.count { font-size: 13px; color: var(--CSMuted); margin-left: 10px; min-width: 36px; }
.fams { display: flex; flex-wrap: wrap; margin-top: 10px; }
.crow { display: grid; grid-template-columns: 3fr .45fr 3fr .55fr 3.4fr .9fr; align-items: center; }
.wcell { display: flex; align-items: center; }
.frame { border: 1px solid var(--CSLine); background: var(--CSSub); display: flex; align-items: center; justify-content: center; flex: none; }
.frame.strong { border: 2px solid var(--CSCyan); }
.wtxt { margin: 0 4px 0 8px; max-width: 130px; }
.wtxt .nm { font-size: 14px; line-height: 21px; color: var(--CSInk); }
.wtxt .nm.s { font-size: 15px; line-height: 23px; }
.wtxt .fm { font-size: 11px; color: var(--CSMuted); }
.sym { font-size: 18px; color: var(--CSCyan); text-align: center; }
.chance { font-size: 14px; text-align: right; white-space: nowrap; }
.mrow { display: grid; grid-template-columns: 200px 62px 1fr; align-items: center; }
.lv { font-family: "GxOrbitron", sans-serif; font-size: 13px; color: var(--CSLime); }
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

/* ---------- 오른쪽 패널 (모양만, 어두운 테마) ---------- */
.right { width: 430px; flex: none; background: var(--CBg); color: var(--CText); position: relative; display: flex; flex-direction: column; border-left: 1px solid #22324A; }
.right .cap1 { height: 40px; flex: none; display: flex; align-items: center; justify-content: space-between; }
.right .cap1 .lt { font-size: 11px; color: var(--CMuted); margin-left: 21px; }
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
.right .foot .gb { height: 32px; padding: 0 14px; border: 1px solid var(--CCyan); color: var(--CCyan); font-size: 13px; display: flex; align-items: center; background: rgba(12,26,42,.078); }
.pv { position: absolute; left: 28px; right: 28px; top: 48px; font-size: 12px; color: var(--CMuted); border: 1px dashed #2A3446; padding: 6px 10px; line-height: 18px; }
</style></head>
<body>
<div class="win">
  <div class="left">
    <div class="nav"><img class="ico" src="@ICON@" alt=""><span class="brand tech">GHOST X</span><div id="nav" style="display:flex"></div></div>
    <div class="host" id="host"></div>
  </div>
  <div class="right">
    <div class="cap1"><span class="lt tech">LAUNCHER</span><span class="bt"><span>—</span><span>✕</span></span></div>
    <div class="pv">미리보기 — 오른쪽 패널은 모양만 보여 줍니다(로그인 · 게임 받기 동작 없음).</div>
    <div class="body"><div class="lp">
      <h2>로그인</h2><div class="nbar"></div>
      <div class="lab2">이메일</div><div class="box"></div>
      <div class="lab2">비밀번호</div><div class="box"></div>
      <div class="chk"><i></i>로그인 유지</div>
      <div class="glow"><div class="pbtn">로그인</div></div>
      <div class="sign">계정이 없나요?<b>회원가입</b></div>
    </div></div>
    <div class="foot"><div><div class="st"><i></i>서버 확인 안 함 (미리보기)</div><div class="ver">런처 동작 없음 · showcase.json 그대로</div></div><div class="gb">홈페이지</div></div>
  </div>
</div>
<script id="data" type="application/json">@DATA@</script>
<script>
// ShowcaseView.cs 와 같은 순서 · 같은 값. 함수 이름도 C# 과 같게.
(function () {
'use strict';
const D = JSON.parse(document.getElementById('data').textContent);
const A = '@ASSET@/';
const TABS = ['홈', '원작과 다른 점', '요괴병기 합성표', '대략적인 스토리', '실행 사양'];
const pages = [];
const nav = document.getElementById('nav'), host = document.getElementById('host');

function el(tag, cls, text) { const e = document.createElement(tag); if (cls) e.className = cls; if (text != null) e.textContent = text; return e; }
function css(e, s) { e.style.cssText += s; return e; }
function add(p, ...cs) { cs.forEach(c => c && p.appendChild(c)); return p; }
// Text(s, size, brush) — WPF LineHeight = round(size * 1.5)
function Text(s, size = 15, brush = 'CSInk') { return css(el('div', 't', s), `font-size:${size}px;line-height:${Math.round(size * 1.5)}px;color:var(--${brush})`); }
function Kicker(s, brush = 'CSCyan') { return css(el('div', 'kicker', s), `color:var(--${brush})`); }
function SectionTitle(k, title, top = 30) { const p = css(el('div', 'sec'), `margin-top:${top}px`); add(p, Kicker(k), el('div', 'ttl', title), el('div', 'bar')); return p; }
function Img(rel, w, h) { if (!rel) return null; const i = el('img'); i.src = A + rel; if (w) i.style.width = w + 'px'; if (h) i.style.height = h + 'px'; i.onerror = () => { const e = el('div', 'err', '그림 없음: ' + rel); i.replaceWith(e); console.error('그림 없음: ' + rel); }; return i; }
function Card(child, margin, border) { const c = el('div', 'card'); if (margin) c.style.margin = margin; if (border) c.style.borderColor = `var(--${border})`; add(c, child); return c; }
function Scroll(content) { const s = el('div', 'scroll'); add(s, content); return s; }
function readableOnWhite(hex) {  // ShowcaseView.ReadableOnWhite 와 같은 식
  let r = parseInt(hex.slice(-6, -4), 16), g = parseInt(hex.slice(-4, -2), 16), b = parseInt(hex.slice(-2), 16);
  const F = v => { const s = v / 255; return s <= 0.03928 ? s / 12.92 : Math.pow((s + 0.055) / 1.055, 2.4); };
  const L = () => 0.2126 * F(r) + 0.7152 * F(g) + 0.0722 * F(b);
  for (let i = 0; i < 40 && 1.05 / (L() + 0.05) < 4.5; i++) { r = Math.floor(r * 0.93); g = Math.floor(g * 0.93); b = Math.floor(b * 0.93); }
  return `rgb(${r},${g},${b})`;
}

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
  if ((h.meta || []).length) {
    const meta = el('div', 'meta'); if (h.lead && h.lead.trim()) meta.style.marginTop = '18px';
    add(meta, el('i', 'sq'));
    h.meta.forEach(m => { const it = el('div', 'it'); add(it, el('span', 'lb', m.label), el('span', 'vl', m.value)); add(meta, it); });
    add(over, meta);
  }
  add(hero, over); add(root, hero);

  const body = css(el('div'), 'margin:0 36px 32px');
  if (h.about && h.about.trim()) add(body, SectionTitle('ABOUT', '고스트X 리메이크'), Text(h.about, 15, 'CSInk2'));
  if ((h.features || []).length) {
    add(body, SectionTitle('FEATURES', '이런 게임입니다'));
    const g = css(el('div', 'grid'), `grid-template-columns:repeat(${Math.min(3, h.features.length)},1fr)`);
    h.features.forEach(f => {
      const sp = el('div'), top = el('div', 'row');
      add(top, Kicker(f.en), el('span', 'num', f.no)); add(sp, top, Text(f.title, 19));
      if (f.image) { const im = Img(f.image); css(im, 'margin:8px 0 4px;max-height:110px'); add(sp, im); }
      if ((f.icons || []).length) { const ic = css(el('div'), 'display:flex;margin:8px 0 4px'); f.icons.forEach(x => add(ic, css(Img(x, 44, 44), 'margin-right:6px'))); add(sp, ic); }
      add(sp, Text(f.text, 13, 'CSInk2'));
      add(g, Card(sp));
    });
    add(body, g);
  }
  const tiles = css(el('div', 'grid'), 'grid-template-columns:1fr 1fr;margin-top:10px');
  [['combine', 2], ['story', 3]].forEach(([k, tab]) => {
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

// ================================================================ 원작과 다른 점
function BuildChanges() {
  const c = D.changes, p = css(el('div'), 'margin:0 36px 32px');
  add(p, SectionTitle('ORIGINAL → REMAKE', '원작과 다른 점', 24));
  if (c.note && c.note.trim()) add(p, Text(c.note, 15, 'CSInk2'));
  const g = css(el('div', 'grid'), 'grid-template-columns:1fr 1fr;margin-top:14px');
  c.highlights.forEach((hl, i) => {
    const accent = i % 2 === 0 ? 'CSCyan' : 'CSMagenta', sp = el('div');
    add(sp, css(el('div'), `height:3px;width:40px;background:var(--${accent});margin-bottom:10px`));
    const top = el('div', 'row'), orig = css(el('div'), 'font-size:13px;color:var(--CSMuted)');
    orig.append('원작  '); add(orig, css(el('span', null, hl.before), 'text-decoration:line-through;color:var(--CSOrange)'));
    add(top, css(orig, 'white-space:pre'), el('span', 'num', String(i + 1).padStart(2, '0')));
    const t = css(Text(hl.title, 23, accent), 'margin:4px 0 2px');
    if (hl.color) t.style.color = readableOnWhite(hl.color);
    add(sp, top, t, Text(hl.text, 14, 'CSInk2'));
    add(g, Card(sp));
  });
  add(p, g);
  if ((c.details || []).length) add(p, SectionTitle('DETAILS', '바뀐 점 전체'));
  (c.details || []).forEach(gr => {
    add(p, Text(gr.group, 18, 'CSInk'));
    const tb = el('table', 'tbl'); let r = 0;
    const Row = (a, b, head) => {
      const tr = el('tr', head ? 'head' : (r % 2 === 0 ? 'z' : ''));
      const ta = css(el('td', 't', a), `width:40%;${head ? '' : 'color:var(--CSInk2)'}`), tbb = css(el('td', 't', b), head ? '' : 'color:var(--CSInk)');
      add(tr, ta, tbb); add(tb, tr); r++;
    };
    Row('원작', '리메이크', true); gr.rows.forEach(x => Row(x.before, x.after, false));
    add(p, tb);
  });
  if (c.decided) {
    const sp = el('div');
    add(sp, Kicker('NEW NUMBERS', 'CSMagenta'), Text(c.decided.title, 18), Text(c.decided.text, 14, 'CSInk2'));
    c.decided.items.forEach(it => add(sp, css(Text('·  ' + it, 14, 'CSInk'), 'margin-top:6px')));
    add(p, Card(sp, '6px 0 0', 'CSMagenta'));
  }
  return Scroll(p);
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
  add(sp, tx); return sp;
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
  const s = el('input', 'search'); s.placeholder = '요괴병기 · 재료 이름으로 찾기'; s.value = st.query;
  s.oninput = () => { st.query = s.value.trim(); RefreshCombine(); };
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
  const g = css(el('div', 'spec'), `grid-template-columns:112px repeat(${heads.length},1fr)`);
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

// ================================================================ 탭
const builders = [BuildHome, BuildChanges, BuildCombine, BuildStory, BuildSpecs];
const tabEls = TABS.map((name, i) => { const t = el('div', 'tab', name); t.onclick = () => Show(i); add(nav, t); return t; });
function Show(i) {
  tabEls.forEach((t, k) => t.classList.toggle('on', k === i));
  if (!pages[i]) { const pg = el('div', 'page'); add(pg, builders[i]()); add(host, pg); pages[i] = pg; }
  pages.forEach((pg, k) => pg && pg.classList.toggle('on', k === i));
  const sc = pages[i].querySelector('.scroll'); if (sc) sc.scrollTop = 0;
  return pages[i];
}
// #tab=2&s=50&q=블루&mode=create&fam=대검 (캡처 · 비교용)
const hp = new URLSearchParams(location.hash.slice(1));
if (hp.get('q')) st.query = hp.get('q');
if (hp.get('mode') === 'create') st.create = true;
if (hp.get('fam')) { const f = D.families.find(x => x.name === hp.get('fam')); if (f) st.family = f.id; }
const pg = Show(Math.max(0, Math.min(4, parseInt(hp.get('tab') || '0', 10) || 0)));
if (hp.get('s')) { const sc = pg.querySelector('.cmb .list, .scroll'); const go = () => { sc.scrollTop = (sc.scrollHeight - sc.clientHeight) * parseFloat(hp.get('s')) / 100; };
  if (document.readyState === 'complete') go(); else window.addEventListener('load', go); }
})();
</script>
</body></html>
'''


if __name__ == '__main__':
    write_preview(None, sys.argv[1] if len(sys.argv) > 1 else DEFAULT_OUT)
