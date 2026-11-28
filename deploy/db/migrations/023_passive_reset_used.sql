-- 023 — 캐릭터 정보 창 [스킬트리초기화] 쓴 횟수 (2026-11-29 PTREE — 사용자 요청: [능력치초기화]와 같은 조건)
-- 근거 01.Rebuild/03.원작_동작_분석/29-캐릭터_패시브_트리.md §11
--  - 받은 횟수 = char_stats.csv passive_reset_first + ⌊레벨 ÷ passive_reset_every_levels⌋ (운영값 stat.passive_reset_* 로 조정) → 저장 안 함, 쓴 횟수만 저장.
--  - 남은 = 받은 − 쓴 (능력치 초기화의 stat_reset_count 같은 "추가 횟수"는 아직 없음).
--  - 원작 아이템 「스킬의 재계약」(240000002) 초기화는 이 횟수를 쓰지 않음 (item_log reason 16 그대로).
--  - 기존 캐릭터 = 0 → 지금 레벨 기준 받은 횟수 그대로.
ALTER TABLE `character`
    ADD COLUMN passive_reset_used INT NOT NULL DEFAULT 0 COMMENT '쓴 스킬트리(캐릭터 패시브) 초기화 횟수 (023)';
