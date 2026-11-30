-- 030 — 캐릭터 경험치 배수 k = 15 → 25 (2026-11-30 사용자 결정, 피드백 19 「경험치가 상당히 빨리 오르는 거 같긴 합니다」). 근거 data/tuning.csv exp.k · tools/data/gen_exp.py
--  - character.exp = "지금 레벨 안에서 모은 양"(레벨업 때 필요량만큼 빼고 넘김 — Shared ExpRules.Add). 누적 값이 아님.
--  - 필요 EXP 표(exp.csv) = 10 단위 반올림(50 × L^1.8) × k 라 모든 레벨이 정확히 25/15 배 → 레벨은 그대로, 레벨 안 진행 비율도 그대로 유지: exp × 25 / 15 (내림).
--    exp < 예전 필요량(base × 15) 이면 새 exp < base × 25 = 새 필요량 → 레벨이 깎이거나 오르지 않음. 만렙(60)은 exp 0 그대로.
--  - 요괴병기 경험치(character_item.arm_exp 등)는 별개라 안 건드림. 배포 때 새 data(exp.csv · monsters.csv)와 같이 적용 (서버 단독 배포 금지 — dataVersion).
UPDATE `character` SET exp = FLOOR(exp * 25 / 15) WHERE exp > 0;
