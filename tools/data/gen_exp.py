"""캐릭터 경험치 표 → data/exp.csv 생성 (2026-11-28 PROPOSE — 사용자 결정 k = 15).

근거: 01.Rebuild/03.원작_동작_분석/19-캐릭터_HP_GP_레벨.md §3 · 01.Rebuild/00.설계/09-결정_적용_수치.md "경험치 표"
  - 원작 레벨별 필요 경험치 표는 원작 클라 자료에 없음(서버 값 — 한국판 raw · master · 중국판 Config · list_*.xml · 도감 · 중국판 exe 모두 확인).
  - 원작 숫자는 퀘스트 보상 EXP 뿐이고 예전 리메이크 표(50 × L^1.8)의 6~109배 → 사용자 결정: 예전 식 × k (k = data/tuning.csv exp.k = 15).
  - need(L) = 10 단위 반올림(50 × L^1.8) × k, Lv1~59 (만렙 60 = player.csv max_level).
  - 몬스터 처치 경험치도 같은 k 를 곱함 (tools/data/gen_monsters.py — 이 표를 먼저 만든 뒤 돌릴 것). 요괴병기 경험치(weapon_exp.csv)는 별개 (gen_weapon_levels.py).
  - k 를 바꾸면 기존 캐릭터 exp 도 같은 비율로 보정하는 마이그레이션이 필요 (022 = × 15, 030 = 15 → 25 — 2026-11-30 피드백 19 사용자 결정 k = 25).
  - **B안 (2026-11-30 사용자 확정 · 2026-12-04 적용)**: Lv13 부터 레벨대 곡선 × (L ÷ 12) — need(L) = 반올림(10 단위 반올림(50 × L^1.8) × k × max(1, L ÷ 12)).
    Lv1~12 는 예전과 같음. 몬스터 처치 경험치는 레벨 표와 따로 exp.mob_k 4 (gen_monsters.py) → 같은 레벨 사냥 레벨당 Lv10 386 · Lv20 642 · Lv30 964 · Lv40 1,285마리.
    근거 · 시뮬레이션 01.Rebuild/00.설계/미션별_적정_레벨.md §4 · §5. 기존 캐릭터 보정 = migration 036 (Lv13+ exp × L ÷ 12 내림 — 레벨 · 레벨 안 진행 비율 유지).
  - **12-04 후속 (미션 23~37 원작 권고 레벨 — 사용자 정리, §1 · §6)**: Lv50~59 만 × 1.7 더 → need = 반올림(… × L ÷ 12 × 1.7).
    원작 중국판 사막 도시(미션 30~37) 퀘스트 EXP 가 구간 필요량의 1.4~2.6배라 일반 퀘스트까지 하면 미션 35 에 만렙 → × 1.7 로 미션 1~37 적정 37/37 (Lv49 이하 그대로 — 1~29 결과 변화 0).
    migration 036 이 Lv50~59 캐릭터 exp 를 × L × 1.7 ÷ 12 로 같이 보정.
쓰는 법: python -I tools/data/gen_exp.py → python -I -X utf8 tools/data/gen_monsters.py --exp-k-only <예전 mob_k>  (몬스터 exp 열만, hp · atk 등 그대로)
"""
import csv, os

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))   # 03.Dev/ghostx
DATA = os.path.join(ROOT, "data")
MAX_LEVEL = 60


def tuning_k():
    with open(os.path.join(DATA, "tuning.csv"), encoding="utf-8-sig") as f:
        for r in csv.DictReader(l for l in f if not l.startswith("#")):
            if r["key"] == "exp.k":
                return int(r["value"])
    raise SystemExit("tuning.csv 에 exp.k 가 없음")


def base_need(level):
    return int(round(50 * level ** 1.8 / 10)) * 10


CURVE_DIV = 12   # B안: Lv13 부터 × (L ÷ 12) — Lv1~12 는 × 1
HIGH_FROM, HIGH_NUM, HIGH_DEN = 50, 17, 10   # 12-04 후속: Lv50~59 만 × 1.7 더 (중국판 사막 도시 미션 30~37 원작 퀘스트 EXP 규모 — 미션별_적정_레벨.md §6)


def need(level, k):
    b = base_need(level) * k
    if level <= CURVE_DIV:
        return b
    num, den = level, CURVE_DIV
    if level >= HIGH_FROM:
        num, den = num * HIGH_NUM, den * HIGH_DEN
    return (b * num + den // 2) // den   # 정수 반올림(0.5 올림 — 테스트 C# AwayFromZero 와 같음)


def main():
    k = tuning_k()
    with open(os.path.join(DATA, "exp.csv"), "w", encoding="utf-8", newline="\n") as f:
        f.write("# 경험치 (설계 06 §6-4). tools/data/gen_exp.py 로 생성 — 손으로 고치지 말 것. need = 레벨 L → L+1 필요 EXP. 만렙 60 (player.csv max_level)\n")
        f.write(f"# need = 반올림(10 단위 반올림(50 × L^1.8) × k × max(1, L ÷ {CURVE_DIV})), k = {k} (data/tuning.csv exp.k — 사용자 결정 2026-11-28: 원작 표 없음 → 원작 퀘스트 EXP 규모에 맞춤, 09-결정_적용_수치.md)\n")
        f.write(f"# B안 (2026-11-30 사용자 확정 · 2026-12-04 적용): Lv13 부터 × (L ÷ {CURVE_DIV}) 레벨대 곡선 — 미션별_적정_레벨.md §4 · §5\n")
        f.write(f"# 12-04 후속 (미션 23~37 원작 권고 레벨, 미션별_적정_레벨.md §1 · §6): Lv{HIGH_FROM}~59 는 × {HIGH_NUM / HIGH_DEN} 더 (중국판 사막 도시 원작 퀘스트 EXP 규모)\n")
        f.write("level,need\n")
        for L in range(1, MAX_LEVEL):
            f.write(f"{L},{need(L, k)}\n")
    print(f"exp.csv Lv1~{MAX_LEVEL - 1} (k = {k}, B안 L/{CURVE_DIV}): Lv1 {need(1, k)} · Lv10 {need(10, k)} · Lv20 {need(20, k)} · Lv30 {need(30, k)} · Lv40 {need(40, k)} · Lv59 {need(59, k)}")


if __name__ == "__main__":
    main()
