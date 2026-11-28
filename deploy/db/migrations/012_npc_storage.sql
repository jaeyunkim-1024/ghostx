-- 012 — NPC [창고] · [창고확장] (2026-11-28 NPCFN). 근거 01.Rebuild/03.원작_동작_분석/25-NPC_기능.md §창고
--  - 캐릭터 창고 = character_item container 2 (001_init 예약 그대로), slot 0~89 (원작 bank.xml 한 쪽 5열 × 6줄 = 30칸 × 탭 3)
--  - storage_slots = 열린 창고 칸. 0 = 아직 계약 안 함 (원작 s_01988 "창고를 계약하는데, 150원이 필요합니다.")
--    계약 → 30칸(원작 숫자 없음, 추정 = 한 쪽) → [창고확장] 5000 / 20000 / 50000원 (s_01398~s_01400) 마다 +5칸(추정 1줄) → 최대 45 (s_01401)
--  - 캐릭터별 (원작 캐쉬 문구 "캐릭터 창고" s_00732 — 추정)
-- item_log.reason 65 = 창고 넣기(가방 −, ref = 창고 칸) / 빼기(가방 +)는 남기지 않음 (같은 캐릭터 안 이동 — 아이템 uid 그대로)
ALTER TABLE `character`
    ADD COLUMN storage_slots TINYINT NOT NULL DEFAULT 0 COMMENT '캐릭터 창고 열린 칸 (0 = 계약 안 함, 계약 30 → 확장 +5 씩 최대 45)' AFTER arm_bank_slots;
