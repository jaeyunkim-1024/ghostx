"""원작 몬스터 공격 동작(sap) → data/monster_attacks.csv 생성 (공통-6 몬스터 변환기 · 공격 순서, 2026-11-28 CONV).

근거: 01.Rebuild/03.원작_동작_분석/03-몬스터_전투_UI.md §2 · 24-몬스터_아이템_드롭_데이터.md §1-4
  - 원작 순서: 예비 동작 MA_SIGN_n → 공격 동작 MA_ATK_n → 동작 안의 atk 이벤트 시각에 데미지 (확인: EventScene es62·es101·es102)
  - sign = MA_SIGN_n 길이(초, 없으면 0), len = MA_ATK_n 길이(초), hits = MA_ATK_n 의 atk 이벤트 시각(초, 비율 × len, ';' 구분)
  - 파서 = tools/anim/sapev.py (예전 손 표 4모델 10행과 같은 값이 나오는 것 확인 — 아래 CHECK)
  - 대상 = data/monsters.csv 가 쓰는 모델 전부. sap 은 한국판 raw/Animation 우선, 없으면 중국판 (같은 엔진·같은 모델 번호).
    atk 이벤트가 없는 공격 동작은 뺌 (데미지 시각을 알 수 없음 — 그 모델은 서버가 예전처럼 바로 때림).
  - 어느 번호를 언제 쓰는지는 자료에 없음 → 서버가 고르게 무작위 (추정, 예전과 같음). 보스 패턴 스킬(skills 3901 등)은 따로.
  - (2026-11-29 FIN-B) 모델 → 동작 묶음(sap) 대응표 중국판 interface/mobsmdtosap.xml `<face face=모델 sap=동작>`:
    원작은 몬스터 생성 때 모델 번호로 이 표를 찾아 있으면 그 sap 번호, 없으면 모델 번호 (확인: 중국판 exe 0x517a1a~0x517a6a
    — 0x88dfd4 표 find → 찾으면 항목 +8 = sap, 아니면 모델 번호. 한국판 클라엔 이 표 파일이 없음 → 같은 엔진 규칙으로 중국판 표).
    m00023 · m00030 · m00133 … 처럼 자기 sap 파일이 없는 모델 50여 개가 이 표로 남의 sap(m00003 · m00007 …)을 씀 — 변환 glb 도
    같은 sap 의 동작(이름 · 길이)이 들어 있음(확인: m00023.glb = m00003 동작). sap 열 = 실제로 읽은 sap 모델.
    자기 sap 파일이 있으면 그걸 씀(예전 결과 그대로): 표가 다른 sap 을 가리키는 m00028(→ m00009) · m00064(→ m00006) 두 모델은
    원작 규칙이면 표 쪽이지만 변환 glb 가 자기 sap 동작이라 클라 동작과 맞추려고 유지 (메인 결정 11-29 — HANDOFF FIN-B 절).
    표로도 MA_ATK_n 이 없는 모델(m00083 · m00118 · m00119 수레바퀴 = sap 83, m00117 빼마 대포, m00116 피망치 로기통)은
    원작 동작 자체에 공격이 없음(sap 클립 = STAND · WARMODE · ATKD · KO 뿐, 한국판 · 중국판 같음) → 행 없음 · 아래 출력 목록.
쓰는 법: python -I tools/data/gen_monsters.py 뒤에 python -I tools/data/gen_monster_attacks.py
손으로 고치지 말 것 — 이 스크립트를 고친 뒤 다시 생성.
"""
import csv, importlib.util, os, re, sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))       # 03.Dev/ghostx
WS = os.path.dirname(os.path.dirname(ROOT))
DATA = os.path.join(ROOT, "data")
SAP_DIRS = [("KR", os.path.join(WS, "02.Content", "00.Blender", "00.원본모델", "raw", "Animation")),
            ("CN", os.path.join(WS, "02.Content", "00.Blender", "02.중국판원본모델", "raw", "Animation"))]
MOBSMDTOSAP = os.path.join(WS, "02.Content", "00.Blender", "02.중국판원본모델", "raw", "interface", "mobsmdtosap.xml")
# 예전 손 표 (2026-11-26, 03 문서 §2) — 파서가 같은 값을 내는지 확인용
CHECK = {("m00008", 1): "1.033,1.300,0.066", ("m00008", 2): "0.967,1.233,0.133", ("m00026", 1): "0.467,1.200,0.334",
         ("m00026", 2): "0.700,1.200,0.200;0.667", ("m00007", 1): "1.033,1.700,1.567", ("m00007", 2): "1.033,0.633,0.134",
         ("m00007", 3): "1.233,1.833,0.200", ("m00060", 1): "0.600,0.800,0.100", ("m00060", 2): "1.100,2.967,0.733",
         ("m00060", 3): "1.200,2.200,0.400"}


def load_sapev():
    spec = importlib.util.spec_from_file_location("sapev", os.path.join(ROOT, "tools", "anim", "sapev.py"))
    m = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(m)
    return m


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    sapev = load_sapev()
    with open(os.path.join(DATA, "monsters.csv"), encoding="utf-8") as f:
        models = sorted({r["model"] for r in csv.DictReader(l for l in f if not l.startswith("#")) if r["model"]})
    # 모델 → sap 대응 (중국판 mobsmdtosap.xml, exe 0x517a1a: 표에 있으면 그 sap, 없으면 모델 번호)
    with open(MOBSMDTOSAP, encoding="utf-8") as f:
        smd2sap = {int(a): int(b) for a, b in re.findall(r'<face face="(\d+)" sap="(\d+)"', f.read())}

    def find_sap(name):
        return next(((o, os.path.join(d, name + ".sap")) for o, d in SAP_DIRS if os.path.exists(os.path.join(d, name + ".sap"))), None)

    rows, no_sap, no_atk, mapped, no_motion = [], [], 0, [], []
    for model in models:
        sap_name = model
        src = find_sap(model)
        if not src and re.fullmatch(r"m\d{5}", model) and int(model[1:]) in smd2sap:
            sap_name = f"m{smd2sap[int(model[1:])]:05d}"
            src = find_sap(sap_name)
            if src:
                mapped.append(f"{model}→{sap_name}")
        if not src:
            no_sap.append(model)
            continue
        clips = {n: (ln, evs) for n, fps, fr, ln, evs, slots in sapev.parse(src[1])}
        if not any(re.fullmatch(r"MA_ATK_\d+", n) for n in clips):
            no_motion.append(f"{model}(sap {sap_name}: {' · '.join(sorted(clips))})")
        for n in sorted(clips, key=lambda x: (len(x), x)):
            m = re.fullmatch(r"MA_ATK_(\d+)", n)
            if not m:
                continue
            no = int(m.group(1))
            ln, evs = clips[n]
            hits = [round(r * ln, 3) for r, _, t in evs if t == "atk"]
            if not hits:
                no_atk += 1
                continue
            sign = clips.get(f"MA_SIGN_{no}", (0.0, []))[0]
            rows.append((model, no, f"{sign:.3f}", f"{ln:.3f}", ";".join(f"{h:.3f}" for h in hits), src[0], sap_name))
    bad = [k for k, v in CHECK.items() if not any((r[0], r[1]) == k and ",".join(r[2:5]) == v for r in rows)]
    if bad:
        print(f"오류 — 예전 손 표와 값이 다름: {bad}")
        sys.exit(1)
    with open(os.path.join(DATA, "monster_attacks.csv"), "w", encoding="utf-8", newline="\n") as f:
        f.write("# 몬스터 공격 동작 (원작 sap 그대로). tools/data/gen_monster_attacks.py 로 생성 — 손으로 고치지 말 것. 근거: 01.Rebuild/03.원작_동작_분석/03-몬스터_전투_UI.md §2, tools/anim/sapev.py\n")
        f.write("# 원작 순서: 예비 동작 MA_SIGN_n → 공격 동작 MA_ATK_n → 동작 안의 atk 이벤트 시각에 데미지 (확인: EventScene es62·es101·es102)\n")
        f.write("# sign = MA_SIGN_n 길이(초), len = MA_ATK_n 길이(초), hits = MA_ATK_n 의 atk 이벤트 시각(초, ';' 로 여러 타). sap 이벤트는 길이 비율 → 초로 바꾼 값\n")
        f.write("# 어느 번호를 언제 쓰는지는 자료에 없음 → 서버가 고르게 무작위 (추정). 보스 내려찍기 패턴(skills 3901)은 따로. src = sap 출처 판 (한국판 우선)\n")
        f.write("# sap = 실제로 읽은 sap 모델: 자기 sap 파일이 없으면 중국판 interface/mobsmdtosap.xml 의 모델 → sap 대응 (원작 exe 0x517a1a 규칙 — 표에 있으면 그 sap)\n")
        f.write(f"# 원작 sap 에 공격 동작(MA_ATK_n)이 아예 없는 모델 = 행 없음: {', '.join(m.split('(')[0] for m in no_motion)}\n")
        f.write("model,no,sign,len,hits,src,sap\n")
        for r in rows:
            f.write(",".join(str(x) for x in r) + "\n")
    print(f"monster_attacks.csv: {len(rows)}행 · 모델 {len({r[0] for r in rows})}/{len(models)} (한국판 sap {len({r[0] for r in rows if r[5] == 'KR'})} · 중국판 {len({r[0] for r in rows if r[5] == 'CN'})})")
    print(f"  sap 없음 {len(no_sap)}모델 · atk 이벤트 없는 공격 동작 {no_atk}개 뺌 (예전 손 표 10행 값 일치 확인)")
    print(f"  mobsmdtosap 대응으로 찾은 sap {len(mapped)}모델: {' '.join(mapped)}")
    print(f"  원작 sap 에 공격 동작 없음 {len(no_motion)}모델: {' / '.join(no_motion)}")
    if no_sap:
        print(f"  sap 없음 모델: {' '.join(no_sap)}")


if __name__ == "__main__":
    main()
