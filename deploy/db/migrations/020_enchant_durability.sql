-- 020 — 아이템 강화(리매 강화) 내구력 (2026-11-28 PROPOSE — 사용자 결정 N5 추천안 적용). 근거 01.Rebuild/03.원작_동작_분석/25-NPC_기능.md §4-5 · 01.Rebuild/00.설계/09-결정_적용_수치.md
--  - 원작 −30 "내구력이 소진되어 더이상 강화를 할수없습니다."(s_02084) — 장비마다 강화를 시도한 횟수(성공 · 실패 모두 +1). 최대 = data/tuning.csv enchant.durability.등급
--  - item_log.reason 64 = 아이템 강화: 강화 때 리매 −1 (ref = 장비 uid)
ALTER TABLE character_item_option
    ADD COLUMN enchant_used TINYINT NOT NULL DEFAULT 0 COMMENT '리매 강화를 시도한 횟수 (내구력 사용량)';
