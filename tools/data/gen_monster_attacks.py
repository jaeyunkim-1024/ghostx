"""원작 몬스터 공격 동작(sap) → data/monster_attacks.csv 생성 (공통-6 몬스터 변환기 · 공격 순서, 2026-11-28 CONV).

근거: 01.Rebuild/03.원작_동작_분석/03-몬스터_전투_UI.md §2 · 24-몬스터_아이템_드롭_데이터.md §1-4
  - 원작 순서: 예비 동작 MA_SIGN_n → 공격 동작 MA_ATK_n → 동작 안의 atk 이벤트 시각에 데미지 (확인: EventScene es62·es101·es102)
  - sign = MA_SIGN_n 길이(초, 없으면 0), len = MA_ATK_n 길이(초), hits = MA_ATK_n 의 atk 이벤트 시각(초, 비율 × len, ';' 구분)
  - 파서 = tools/anim/sapev.py (예전 손 표 4모델 10행과 같은 값이 나오는 것 확인 — 아래 CHECK)
  - 대상 = data/monsters.csv 가 쓰는 모델 전부. sap 은 한국판 raw/Animation 우선, 없으면 중국판 (같은 엔진·같은 모델 번호).
    atk 이벤트가 없는 공격 동작은 뺌 (데미지 시각을 알 수 없음 — 그 모델은 서버가 예전처럼 바로 때림).
  - 어느 번호를 언제 쓰는지는 자료에 없음 → 서버가 고르게 무작위 (추정, 예전과 같음). 보스 패턴 스킬(skills 3901 등)은 따로.
쓰는 법: python -I tools/data/gen_monsters.py 뒤에 python -I tools/data/gen_monster_attacks.py
손으로 고치지 말 것 — 이 스크립트를 고친 뒤 다시 생성.
"""
import csv, importlib.util, os, re, sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))       # 03.Dev/ghostx
WS = os.path.dirname(os.path.dirname(ROOT))
DATA = os.path.join(ROOT, "data")
SAP_DIRS = [("KR", os.path.join(WS, "02.Content", "00.Blender", "00.원본모델", "raw", "Animation")),
            ("CN", os.path.join(WS, "02.Content", "00.Blender", "02.중국판원본모델", "raw", "Animation"))]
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
    rows, no_sap, no_atk = [], [], 0
    for model in models:
        src = next(((o, os.path.join(d, model + ".sap")) for o, d in SAP_DIRS if os.path.exists(os.path.join(d, model + ".sap"))), None)
        if not src:
            no_sap.append(model)
            continue
        clips = {n: (ln, evs) for n, fps, fr, ln, evs, slots in sapev.parse(src[1])}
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
            rows.append((model, no, f"{sign:.3f}", f"{ln:.3f}", ";".join(f"{h:.3f}" for h in hits), src[0]))
    bad = [k for k, v in CHECK.items() if not any((r[0], r[1]) == k and ",".join(r[2:5]) == v for r in rows)]
    if bad:
        print(f"오류 — 예전 손 표와 값이 다름: {bad}")
        sys.exit(1)
    with open(os.path.join(DATA, "monster_attacks.csv"), "w", encoding="utf-8", newline="\n") as f:
        f.write("# 몬스터 공격 동작 (원작 sap 그대로). tools/data/gen_monster_attacks.py 로 생성 — 손으로 고치지 말 것. 근거: 01.Rebuild/03.원작_동작_분석/03-몬스터_전투_UI.md §2, tools/anim/sapev.py\n")
        f.write("# 원작 순서: 예비 동작 MA_SIGN_n → 공격 동작 MA_ATK_n → 동작 안의 atk 이벤트 시각에 데미지 (확인: EventScene es62·es101·es102)\n")
        f.write("# sign = MA_SIGN_n 길이(초), len = MA_ATK_n 길이(초), hits = MA_ATK_n 의 atk 이벤트 시각(초, ';' 로 여러 타). sap 이벤트는 길이 비율 → 초로 바꾼 값\n")
        f.write("# 어느 번호를 언제 쓰는지는 자료에 없음 → 서버가 고르게 무작위 (추정). 보스 내려찍기 패턴(skills 3901)은 따로. src = sap 출처 판 (한국판 우선)\n")
        f.write("model,no,sign,len,hits,src\n")
        for r in rows:
            f.write(",".join(str(x) for x in r) + "\n")
    print(f"monster_attacks.csv: {len(rows)}행 · 모델 {len({r[0] for r in rows})}/{len(models)} (한국판 sap {len({r[0] for r in rows if r[5] == 'KR'})} · 중국판 {len({r[0] for r in rows if r[5] == 'CN'})})")
    print(f"  sap 없음 {len(no_sap)}모델 · atk 이벤트 없는 공격 동작 {no_atk}개 뺌 (예전 손 표 10행 값 일치 확인)")


if __name__ == "__main__":
    main()
