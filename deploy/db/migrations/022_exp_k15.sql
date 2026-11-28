-- 022 — 캐릭터 경험치 배수 k = 15 (2026-11-28 PROPOSE — 사용자 결정). 근거 01.Rebuild/00.설계/09-결정_적용_수치.md "경험치 표" · 19-캐릭터_HP_GP_레벨.md §3
--  - 원작 레벨별 필요 경험치 표는 원작 클라 자료에 없음 → 예전 리메이크 표(50 × L^1.8) × 15 로 원작 퀘스트 EXP 규모에 맞춤 (data/exp.csv · monsters.csv exp, data/tuning.csv exp.k)
--  - 기존 캐릭터는 레벨 그대로, 지금 레벨 안에서 모은 경험치도 같은 비율 → exp × 15 (요괴병기 경험치 character_item.arm_exp 등은 별개라 안 건드림)
UPDATE `character` SET exp = exp * 15;
