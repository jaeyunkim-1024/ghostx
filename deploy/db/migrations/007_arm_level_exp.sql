-- 007 — 요괴병기 레벨·경험치 (2026-11-26 PETEXP). 원작: 데리고 있는 요괴병기마다 레벨·경험치가 따로 있음
-- (중국판 exe userbar 칸 [+0x38c] 레벨, [+0x390] 경험치 — 3칸 각각). 사냥으로 활성 칸 요괴병기에 경험치가 쌓임.
-- 요괴병기(data/items.csv type=weapon) 행에만 씀. arm_level 0 = 아직 안 정함 → 원작 list_arm level (data/weapon_levels.csv base_level).
-- 근거 01.Rebuild/03.원작_동작_분석/16-요괴병기_경험치_레벨.md
ALTER TABLE character_item
    ADD COLUMN arm_level SMALLINT NOT NULL DEFAULT 0 COMMENT '요괴병기 레벨 (0 = base_level)' AFTER soul,
    ADD COLUMN arm_exp BIGINT NOT NULL DEFAULT 0 COMMENT '요괴병기 이번 레벨에서 쌓인 경험치 (weapon_exp.csv)' AFTER arm_level;
