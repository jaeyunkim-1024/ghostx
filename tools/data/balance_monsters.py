"""몬스터 HP · 공격력 밸런스 (피드백 9, 2026-11-30 사용자 결정) — data/monsters.csv 의 hp · atk 만 다시 맞춤.

왜: 원작 몬스터 hp · atk 는 서버 값이라 원작 자료가 없음 → gen_monsters.py 가 "Lv10 캐릭터 ATK 37 + 무기 12 · HP 280" 기준 추정식으로 만들었는데,
    그 뒤 무기 공격력 = 원작 list_arm attack(79~95, 2026-11-26) · 캐릭터 HP = 영상 기준(Lv10 1535, 2026-11-27) · 레벨 ATK 대신 스탯 포인트(2026-11-28)로 바뀌어
    같은 레벨 일반 몬스터를 기본 공격 0.5대(한 방)에 잡고, 몬스터 한 대 = 캐릭터 HP 1.7% 가 됨 (사용자: 너무 쉬움 — 원작은 몬스터 잡기가 어려웠음).
목표 (사용자 결정 2026-11-30): 같은 레벨 일반 몬스터 = 기본 공격 HITS(6)대 · 몬스터 한 대 = 캐릭터 HP HIT_PCT(5%). 보스는 지금 배율(일반 대비) 그대로.

기준 캐릭터 Lv L (추정 — 원작 자료 없음, 근거: data/player.csv · char_stats.csv · weapon_levels.csv · items.csv):
  ATK = atk_base + str_atk × (스탯 포인트 5L 의 절반을 힘) + 무기 공격 × 요괴병기 배율 (14L + 86)/100 (요괴병기 레벨 = 캐릭터 레벨 — 11-30 실제 캐릭터 Lv4 · 요괴병기 Lv4)
        무기 공격 = 1차 요괴병기 중 base_level 이 (L−10, L] 인 것의 공격력 가운데 값 (없으면 L 이하 전부)
  HP  = hp_base + hp_per_lv × (L−1) (체 포인트 · 장비 없음) · DEF = def_base + def_per_lv × (L−1)
몬스터 Lv L 한 마리:
  새 hp  = 지금 hp  × [HITS × ATK × 100/(100+그 레벨 일반 def 가운데 값)] / (그 레벨 일반 hp 가운데 값)
  새 atk = 지금 atk × [HIT_PCT × HP × (100+DEF)/100] / (그 레벨 일반 atk 가운데 값)
  → 같은 레벨 일반 몬스터끼리의 차이는 레벨 목표 ±15%(SPREAD) 안으로 자름(사용자: 레벨대 기준 범위 — 레벨이 비슷하면 처치 횟수도 비슷), 보스는 같은 레벨 일반과 같은 배율(보스 배율 유지). def · exp · 골드 · BP · 속도는 안 건드림.
  일반 몬스터가 없는 레벨은 가장 가까운 레벨의 배율. 다시 돌려도 같은 값(가운데 값이 이미 목표면 배율 1).
순서: gen_monsters.py(전체 재생성 시) → 이 스크립트 → gen_drops.py → DataTool validate. 손으로 monsters.csv 를 고치지 말 것.
쓰는 법 (리포 루트 03.Dev/ghostx):  python -I tools/data/balance_monsters.py [--dry]
"""
import csv, io, os, statistics, sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
DATA = os.path.join(ROOT, "data")
HITS = 6          # 같은 레벨 일반 몬스터를 기본 공격 몇 대에 (사용자 결정 2026-11-30)
HIT_PCT = 0.05    # 몬스터 한 대 = 캐릭터 HP 의 몇 배 (사용자 결정 2026-11-30)
STR_SHARE = 0.5   # 스탯 포인트 중 힘 비율 (추정)
SPREAD = 0.15     # 같은 레벨 일반 몬스터끼리 hp · atk 차이 한도 (레벨 목표 ±15% — 사용자 2026-11-30 "레벨대 기준 범위")
NL = chr(10)
MARK = "# 밸런스 (피드백 9, 2026-11-30): hp · atk = tools/data/balance_monsters.py"


def rows(name):
    with open(os.path.join(DATA, name), encoding="utf-8") as f:
        return list(csv.DictReader([l for l in f if not l.startswith("#")]))


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    dry = "--dry" in sys.argv
    P = rows("player.csv")[0]; C = rows("char_stats.csv")[0]
    items = {r["id"]: r for r in rows("items.csv")}
    ws = [(int(w["base_level"]), int(items[w["weapon_id"]]["atk"])) for w in rows("weapon_levels.csv")
          if w["weapon_id"] in items and items[w["weapon_id"]]["phase"] == "1" and int(items[w["weapon_id"]]["atk"]) > 0]
    if not ws:
        print("오류: 1차 요괴병기 공격력을 못 찾음 (weapon_levels.csv · items.csv)"); sys.exit(1)

    def weapon_ref(L):
        c = [a for b, a in ws if L - 10 < b <= L] or [a for b, a in ws if b <= L] or [a for _, a in ws]
        return statistics.median(c)

    def char_atk(L):
        return float(P["atk_base"]) + float(C["str_atk"]) * STR_SHARE * 5 * L + weapon_ref(L) * ((14 * L + 86) / 100 if L > 1 else 1.0)

    char_hp = lambda L: float(P["hp_base"]) + float(P["hp_per_lv"]) * (L - 1)
    char_def = lambda L: float(P["def_base"]) + float(P["def_per_lv"]) * (L - 1)

    path = os.path.join(DATA, "monsters.csv")
    with open(path, encoding="utf-8") as f:
        lines = f.read().splitlines()
    head = [l for l in lines if l.startswith("#")]
    body = [l for l in lines if not l.startswith("#") and l.strip()]
    hdr = body[0].split(",")
    data = list(csv.DictReader(io.StringIO("\n".join(body))))
    by_lv = {}
    for m in data:
        if m["boss"] == "0":
            by_lv.setdefault(int(m["level"]), []).append(m)
    k, tgt, med = {}, {}, {}
    for L, ms in by_lv.items():
        mdef = statistics.median(float(m["def"]) for m in ms)
        hp_now = statistics.median(float(m["hp"]) for m in ms)
        atk_now = statistics.median(float(m["atk"]) for m in ms)
        hp_t = HITS * char_atk(L) * 100.0 / (100.0 + mdef)
        atk_t = HIT_PCT * char_hp(L) * (100.0 + char_def(L)) / 100.0
        k[L] = (hp_t / hp_now, atk_t / atk_now)
        tgt[L] = (hp_t, atk_t); med[L] = (hp_now, atk_now)
    levels = sorted(k)
    changed = 0
    for m in data:
        L = int(m["level"])
        if m["boss"] == "0":
            # 일반: 레벨 목표 × (그 레벨 가운데 값 대비 비율, ±SPREAD 로 자름) — 같은 레벨인데 처치 횟수가 크게 다르지 않게
            # (사용자 2026-11-30: 레벨대 기준 범위 — 예전 손 값 미글 · 앨리오 · 드라크 Lv11 이 4.3~8.5대로 벌어졌던 것)
            def one(cur, i):
                r = max(1 - SPREAD, min(1 + SPREAD, float(cur) / med[L][i]))
                return max(1, round(tgt[L][i] * r))
            hp, atk = one(m["hp"], 0), one(m["atk"], 1)
            if abs(hp - float(m["hp"])) <= max(1, 0.02 * hp): hp = int(float(m["hp"]))   # 이미 목표 (반올림 흔들림 방지)
            if abs(atk - float(m["atk"])) <= max(1, 0.02 * atk): atk = int(float(m["atk"]))
        else:
            # 보스: 같은 레벨 일반과 같은 배율 (보스 배율 유지)
            kh, ka = k[L] if L in k else k[min(levels, key=lambda x: abs(x - L))]
            if abs(kh - 1) < 0.02: kh = 1.0
            if abs(ka - 1) < 0.02: ka = 1.0
            hp, atk = max(1, round(float(m["hp"]) * kh)), max(1, round(float(m["atk"]) * ka))
        if str(hp) != m["hp"] or str(atk) != m["atk"]:
            changed += 1
        m["hp"], m["atk"] = str(hp), str(atk)
    for L in [1, 5, 11, 20, 40, 59]:
        if L in k:
            print(f"Lv{L:2d}: 기준 캐릭터 ATK {char_atk(L):.0f} · HP {char_hp(L):.0f} → 일반 hp ×{k[L][0]:.2f} · atk ×{k[L][1]:.2f}")
    print(f"몬스터 {len(data)}마리 중 {changed}마리 hp · atk 바뀜 (목표 기본 공격 {HITS}대 · 한 대 HP {HIT_PCT:.0%})")
    if dry:
        return
    # 줄 순서 · 주석 위치 그대로 두고 데이터 줄의 hp · atk 칸만 바꿈 (이전 MARK 줄은 지우고 머리줄 바로 위에 새로)
    vals = {m["id"]: m for m in data}
    out = io.StringIO(newline="")
    seen_hdr = False
    for l in lines:
        if l.startswith(MARK):
            continue
        if l.startswith("#") or not l.strip():
            out.write(l + NL); continue
        if not seen_hdr:
            seen_hdr = True
            out.write(f"{MARK} — 같은 레벨 일반 몬스터 = 기준 캐릭터 기본 공격 {HITS}대 · 한 대 = 캐릭터 HP {HIT_PCT:.0%} (레벨 평균만 맞춤, 보스 배율 · 몬스터끼리 차이 유지, 식은 스크립트 머리 주석)" + NL)
            out.write(l + NL); continue
        f = next(csv.reader([l]))
        m = vals[f[0]]
        f[hdr.index("hp")], f[hdr.index("atk")] = m["hp"], m["atk"]
        w = io.StringIO(newline=""); csv.writer(w, lineterminator="").writerow(f)
        out.write(w.getvalue() + NL)
    with open(path, "w", encoding="utf-8", newline="") as f:
        f.write(out.getvalue())
    print("저장:", path)


if __name__ == "__main__":
    main()
