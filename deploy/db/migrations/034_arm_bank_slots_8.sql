-- 034 — 요괴병기 창고 처음부터 8칸 전부 (2026-12-03 사용자 확정 「프리서버라 요괴병기 칸 다 품」)
--  - 원작은 처음 2칸 (q_08019 "요괴병기 보관은 2개까지 가능해") → 돈으로 5칸, 6~8 은 캐시 아이템. 리메이크는 새 캐릭터도 처음부터 8칸.
--  - character.arm_bank_slots 기본값 2 → 8 (API 캐릭터 생성도 Rules.ArmMenuRules.BankSlotsStart = 8 을 직접 넣음).
--  - 운영 DB 기존 캐릭터는 이미 8 — 혹시 8 보다 작은 줄이 남아 있으면 8 로 맞춤 (여러 번 돌려도 같은 결과).
--  - 창고 NPC [요괴병기창고] 확장은 8칸이라 늘 「더이상 확장이 불가능합니다.」(s_01557). NPC 대사의 "2개까지" 는 원작 대사 그대로.
ALTER TABLE `character`
    MODIFY COLUMN arm_bank_slots TINYINT NOT NULL DEFAULT 8 COMMENT '요괴병기 창고 열린 칸 (처음부터 8 — 사용자 결정 12-03, 원작 처음 2, 034)';

UPDATE `character` SET arm_bank_slots = 8 WHERE arm_bank_slots < 8;
