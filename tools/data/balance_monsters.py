"""몬스터 HP 밸런스 — data/monsters.csv 의 hp 만 다시 맞춤 (#12 2026-12-02 부터. atk 는 피드백 9 때 맞춘 값 그대로 · def · exp 도 그대로).

#12 (GitHub 이슈 #12 「수정 방안」 5번, 2026-12-02 사용자 확정 — 기준 레벨 = 01.Rebuild/00.설계/미션별_적정_레벨.md, 경험치 배율은 그대로):
  목표 = 같은 레벨 일반 몬스터 HP = 고른 배분 캐릭터(패시브 · 장비 옵션 없음)의 **기본 공격 2타 + 요괴병기 스킬 0.5회** (편차 · 치명 기대값 빼고, × 100/(100+def))
  기준 캐릭터 Lv L: 스탯 포인트 5L 을 다섯 스탯에 20% 씩 · 요괴병기 레벨 = 캐릭터 레벨 · 요괴병기 = 1차 요괴병기 중 base_level 이 (L−10, L] 인 것의
     공격력 가운데(정렬 가운데 한 개 — 그 병기의 stat 도 더함, 없으면 L 이하 전부)
     기본 몫 = atk_base + 요괴병기 공격 × (14L+86)/100 · 힘 몫 = (힘−10) × str_atk · 요력공격 = atk_base + (기−10) × spr_matk + 요괴병기 공격
     기본 1타 = (기본 몫 + 힘 몫) × 3001 coef × basic.dmg_pct
     스킬 1회 = ((기본 몫 + 힘 몫 × str_skill_pct) × coef + flat + 요력공격 × elem_coef + elem_flat) × skill.dmg_pct
       (coef · flat · elem_coef · elem_flat = skills.csv 요괴병기 공격 스킬(9자리 · form 0 · coef > 0) 각 열 가운데 값 — Shared PlayerDamageRules 와 같은 식)
  보스 배율 · 같은 레벨 일반끼리 차이 ±15% 는 아래 피드백 9 규칙 그대로.

(아래는 피드백 9 2026-11-30 당시 설명 — hp · atk 를 함께 맞추던 때. atk 쪽은 #12 부터 다시 계산하지 않음)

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
순서: gen_monsters.py(전체 재생성 시) → 이 스크립트(--with-atk) → gen_drops.py → DataTool validate. 손으로 monsters.csv 를 고치지 말 것.
쓰는 법 (리포 루트 03.Dev/ghostx):  python -I tools/data/balance_monsters.py [--dry] [--with-atk]
  --with-atk = gen_monsters.py 로 전체 재생성한 뒤에만: atk 도 피드백 9 목표(한 대 = 캐릭터 HP HIT_PCT)로 다시 맞춤 (#12 평소 실행은 hp 만)
"""
import csv, io, os, statistics, sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
DATA = os.path.join(ROOT, "data")
BASIC_HITS = 2.0  # #12 (12-02 사용자 확정): 같은 레벨 일반 몬스터 = 고른 배분 기본 공격 2타 +
SKILL_HITS = 0.5  #   요괴병기 스킬 0.5회
SHARE = 0.2       # 고른 배분 — 스탯 포인트 5L 을 다섯 스탯에 20% 씩
SPREAD = 0.15     # 같은 레벨 일반 몬스터끼리 hp 차이 한도 (레벨 목표 ±15% — 사용자 2026-11-30 "레벨대 기준 범위")
HIT_PCT = 0.05    # --with-atk 때만: 몬스터 한 대 = 캐릭터 HP 의 몇 배 (피드백 9 사용자 결정 2026-11-30)
NL = chr(10)
MARK = "# 밸런스 (피드백 9, 2026-11-30): hp · atk = tools/data/balance_monsters.py"
MARK12 = "# 밸런스 (#12, 2026-12-02): hp = tools/data/balance_monsters.py"


def rows(name):
    with open(os.path.join(DATA, name), encoding="utf-8") as f:
        return list(csv.DictReader([l for l in f if not l.startswith("#")]))


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    dry = "--dry" in sys.argv
    with_atk = "--with-atk" in sys.argv
    P = rows("player.csv")[0]; C = rows("char_stats.csv")[0]
    T = {r["key"]: float(r["value"]) for r in rows("tuning.csv")}
    items = {r["id"]: r for r in rows("items.csv")}
    ws = [(int(w["base_level"]), int(items[w["weapon_id"]]["atk"]), [int(x) for x in w["stat"].split()])
          for w in rows("weapon_levels.csv")
          if w["weapon_id"] in items and items[w["weapon_id"]]["phase"] == "1" and int(items[w["weapon_id"]]["atk"]) > 0]
    if not ws:
        print("오류: 1차 요괴병기 공격력을 못 찾음 (weapon_levels.csv · items.csv)"); sys.exit(1)
    for k in ("basic.dmg_pct", "skill.dmg_pct"):
        if k not in T:
            print(f"오류: tuning.csv 에 {k} 가 없음"); sys.exit(1)
    skills = rows("skills.csv")
    basic = next((s for s in skills if s["id"] == "3001"), None)
    atk_sk = [s for s in skills if s["user"] == "player" and len(s["id"]) == 9 and s["form"] == "0" and float(s["coef"]) > 0]
    if basic is None or not atk_sk or "elem_coef" not in atk_sk[0]:
        print("오류: skills.csv 에 3001 · 요괴병기 공격 스킬 · elem_coef 열이 없음 (python -I tools/data/gen_weapon_skills.py)"); sys.exit(1)
    SC, SF, EC, EF = (statistics.median(float(s[k]) for s in atk_sk) for k in ("coef", "flat", "elem_coef", "elem_flat"))
    BC, BF = float(basic["coef"]), float(basic["flat"])
    KB, KS = T["basic.dmg_pct"] / 100.0, T["skill.dmg_pct"] / 100.0
    STR, SPR, STRS = float(C["str_atk"]), float(C["spr_matk"]), float(C["str_skill_pct"]) / 100.0
    A0 = float(P["atk_base"])

    def weapon_ref(L):
        """그 레벨대 1차 요괴병기 공격력 가운데 (정렬 가운데 한 개 — stat 도 그 병기 것)"""
        c = [w for w in ws if L - 10 < w[0] <= L] or [w for w in ws if w[0] <= L] or ws
        c = sorted(c, key=lambda w: w[1])
        return c[len(c) // 2]

    def char_hits(L):
        """고른 배분 기준 캐릭터의 (기본 1타 raw, 스킬 1회 raw) — Shared PlayerDamageRules 와 같은 식 (패시브 · 장비 옵션 · 편차 · 치명 없음)"""
        _, watk0, wst = weapon_ref(L)
        watk = watk0 * ((14 * L + 86) / 100 if L > 1 else 1.0)
        # 12-02: 포인트 = char_stats.csv start_points + points_per_level × (L−1) (예전 5L 고정 — 레벨당 2 로 바뀌며 계수 ×2.5 A안, 그래서 지금 hp 는 다시 안 돌림)
        pts = float(C["start_points"]) + float(C["points_per_level"]) * (L - 1)
        st = [10 + SHARE * pts + wst[i] for i in range(5)]
        base, strp = A0 + watk, (st[0] - 10) * STR
        mag = A0 + (st[1] - 10) * SPR + watk
        b = ((base + strp) * BC + BF) * KB
        s = ((base + strp * STRS) * SC + SF + mag * EC + EF) * KS
        return b, s

    def char_atk(L):   # 목표 raw (몬스터 def 감쇄 전)
        b, s = char_hits(L)
        return BASIC_HITS * b + SKILL_HITS * s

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
        hp_t = char_atk(L) * 100.0 / (100.0 + mdef)
        k[L] = hp_t / hp_now
        tgt[L] = hp_t; med[L] = hp_now
    levels = sorted(k)
    changed = 0
    for m in data:
        L = int(m["level"])
        if m["boss"] == "0":
            # 일반: 레벨 목표 × (그 레벨 가운데 값 대비 비율, ±SPREAD 로 자름) — 같은 레벨인데 처치 횟수가 크게 다르지 않게
            # (사용자 2026-11-30: 레벨대 기준 범위 — 예전 손 값 미글 · 앨리오 · 드라크 Lv11 이 4.3~8.5대로 벌어졌던 것)
            r = max(1 - SPREAD, min(1 + SPREAD, float(m["hp"]) / med[L]))
            hp = max(1, round(tgt[L] * r))
            if abs(hp - float(m["hp"])) <= max(1, 0.02 * hp): hp = int(float(m["hp"]))   # 이미 목표 (반올림 흔들림 방지)
        else:
            # 보스: 같은 레벨 일반과 같은 배율 (보스 배율 유지)
            kh = k[L] if L in k else k[min(levels, key=lambda x: abs(x - L))]
            if abs(kh - 1) < 0.02: kh = 1.0
            hp = max(1, round(float(m["hp"]) * kh))
        if str(hp) != m["hp"]:
            changed += 1
        m["hp"] = str(hp)
    if with_atk:
        # 피드백 9 (2026-11-30) atk 목표 — gen_monsters.py 전체 재생성 뒤에만 (#12 평소 실행은 atk 그대로)
        char_hp = lambda L: float(P["hp_base"]) + float(P["hp_per_lv"]) * (L - 1)
        char_def = lambda L: float(P["def_base"]) + float(P["def_per_lv"]) * (L - 1)
        ka, atgt, amed = {}, {}, {}
        for L, ms in by_lv.items():
            amed[L] = statistics.median(float(m["atk"]) for m in ms)
            atgt[L] = HIT_PCT * char_hp(L) * (100.0 + char_def(L)) / 100.0
            ka[L] = atgt[L] / amed[L]
        for m in data:
            L = int(m["level"])
            if m["boss"] == "0":
                r = max(1 - SPREAD, min(1 + SPREAD, float(m["atk"]) / amed[L]))
                atk = max(1, round(atgt[L] * r))
                if abs(atk - float(m["atk"])) <= max(1, 0.02 * atk): atk = int(float(m["atk"]))
            else:
                f = ka[L] if L in ka else ka[min(levels, key=lambda x: abs(x - L))]
                atk = max(1, round(float(m["atk"]) * (1.0 if abs(f - 1) < 0.02 else f)))
            m["atk"] = str(atk)
        print("atk 도 피드백 9 목표로 다시 맞춤 (--with-atk)")
    print(f"기준 스킬(가운데): coef {SC:.2f} · flat {SF:.1f} · elem_coef {EC:.2f} · elem_flat {EF:.1f} · 기본 ×{KB:.2f} · 스킬 ×{KS:.2f}")
    for L in [1, 5, 11, 20, 40, 59]:
        if L in k:
            b, s = char_hits(L)
            print(f"Lv{L:2d}: 기준 캐릭터 기본 1타 {b:.0f} · 스킬 1회 {s:.0f} → 일반 hp ×{k[L]:.2f}")
    print(f"몬스터 {len(data)}마리 중 {changed}마리 hp 바뀜 (목표 고른 배분 기본 {BASIC_HITS:g}타 + 스킬 {SKILL_HITS:g}회 · def · exp 그대로"
          + (")" if with_atk else " · atk 그대로)"))
    if dry:
        return
    # 줄 순서 · 주석 위치 그대로 두고 데이터 줄의 hp · atk 칸만 바꿈 (이전 MARK 줄은 지우고 머리줄 바로 위에 새로)
    vals = {m["id"]: m for m in data}
    out = io.StringIO(newline="")
    seen_hdr = False
    for l in lines:
        if l.startswith(MARK12):
            continue
        if l.startswith("#") or not l.strip():
            out.write(l + NL); continue
        if not seen_hdr:
            seen_hdr = True
            out.write(f"{MARK12} — 같은 레벨 일반 몬스터 = 고른 배분 캐릭터(패시브 없음) 기본 공격 {BASIC_HITS:g}타 + 요괴병기 스킬 {SKILL_HITS:g}회"
                      f" (레벨 평균만 맞춤, 보스 배율 · 몬스터끼리 차이 유지 · atk 는 위 피드백 9 값 그대로, 식은 스크립트 머리 주석)" + NL)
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
