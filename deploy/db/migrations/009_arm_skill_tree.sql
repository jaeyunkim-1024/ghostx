-- 009 — 요괴병기 스킬 트리 (2026-11-28 SKTREE). 원작 interface/pet_skill_tree.xml 창 · petskilltree.xml · petskillslot.xml.
-- 근거 01.Rebuild/03.원작_동작_분석/21-요괴병기_스킬트리.md
--  - arm_skills = 요괴병기 스킬 칸 1~8 에 트리로 배운 스킬 번호 8개 (공백 구분, 0 = 그 칸 기본 스킬 = data/weapon_skills.csv). NULL = 전부 기본.
--    원작도 요괴병기 칸마다 스킬 칸 8개에 스킬 번호 하나씩 (중국판 exe 0x6fb2a0), 배우면 그 칸 스킬이 2Lv·3Lv·갈래 스킬로 바뀜.
--  - 포인트는 저장하지 않음: 전체 = 요괴병기 레벨 ÷ 4 (exe 0x6aff11), 쓴 포인트 = 지금 스킬의 선행 사슬 소모 포인트 합 (SkillTreeRules)
-- item_log.reason 15 = 요괴병기 스킬 트리 초기화 (원작 아이템 「요괴병기 스킬의 재계약」 240000003 −1)
ALTER TABLE character_item
    ADD COLUMN arm_skills VARCHAR(96) NULL COMMENT '요괴병기 스킬 트리로 배운 스킬 8칸 (0 = 기본, NULL = 전부 기본)' AFTER arm_name;
