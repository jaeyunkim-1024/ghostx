"""캐릭터 경험치 표 → data/exp.csv 생성 (2026-11-28 PROPOSE — 사용자 결정 k = 15).

근거: 01.Rebuild/03.원작_동작_분석/19-캐릭터_HP_GP_레벨.md §3 · 01.Rebuild/00.설계/09-결정_적용_수치.md "경험치 표"
  - 원작 레벨별 필요 경험치 표는 원작 클라 자료에 없음(서버 값 — 한국판 raw · master · 중국판 Config · list_*.xml · 도감 · 중국판 exe 모두 확인).
  - 원작 숫자는 퀘스트 보상 EXP 뿐이고 예전 리메이크 표(50 × L^1.8)의 6~109배 → 사용자 결정: 예전 식 × k (k = data/tuning.csv exp.k = 15).
  - need(L) = 10 단위 반올림(50 × L^1.8) × k, Lv1~59 (만렙 60 = player.csv max_level).
  - 몬스터 처치 경험치도 같은 k 를 곱함 (tools/data/gen_monsters.py — 이 표를 먼저 만든 뒤 돌릴 것). 요괴병기 경험치(weapon_exp.csv)는 별개 (gen_weapon_levels.py).
  - k 를 바꾸면 기존 캐릭터 exp 도 같은 비율로 보정하는 마이그레이션이 필요 (022 = × 15, 030 = 15 → 25 — 2026-11-30 피드백 19 사용자 결정 k = 25).
쓰는 법: python -I tools/data/gen_exp.py → python -I -X utf8 tools/data/gen_monsters.py --exp-k-only <예전 k>  (몬스터 exp 열만, hp · atk 등 그대로)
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


def main():
    k = tuning_k()
    with open(os.path.join(DATA, "exp.csv"), "w", encoding="utf-8", newline="\n") as f:
        f.write("# 경험치 (설계 06 §6-4). tools/data/gen_exp.py 로 생성 — 손으로 고치지 말 것. need = 레벨 L → L+1 필요 EXP. 만렙 60 (player.csv max_level)\n")
        f.write(f"# need = 10 단위 반올림(50 × L^1.8) × k, k = {k} (data/tuning.csv exp.k — 사용자 결정 2026-11-28: 원작 표 없음 → 원작 퀘스트 EXP 규모에 맞춤, 09-결정_적용_수치.md)\n")
        f.write("level,need\n")
        for L in range(1, MAX_LEVEL):
            f.write(f"{L},{base_need(L) * k}\n")
    print(f"exp.csv Lv1~{MAX_LEVEL - 1} (k = {k}): Lv1 {base_need(1) * k} · Lv10 {base_need(10) * k} · Lv30 {base_need(30) * k} · Lv59 {base_need(59) * k}")


if __name__ == "__main__":
    main()
