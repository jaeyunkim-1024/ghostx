-- 008 — 요괴병기 메뉴 (2026-11-26 PETMENU). 원작 pet_menu.xml 생성·연성·합성·관리 + NPC [요괴병기창고] + GX-Seed 도감.
-- 근거 01.Rebuild/03.원작_동작_분석/18-요괴병기_메뉴.md
--  - 요괴병기 창고 = character_item container 3 (slot 0~7, 원작 petbank BANKSLOT1~8). 연성·생성·합성 결과가 들어가는 곳 (원작 "관리창에서 확인해주십시오").
--  - arm_bank_slots = 열린 창고 칸 수. 처음 2 (원작 q_08019), 제노바 [요괴병기창고] 로 5 까지 (1500 / 2만 / 10만 원, s_01972~74).
--  - arm_name = 요괴병기 이름 (원작 관리 [이름변경] pet_name.xml, 영문 14자·한글 7자)
--  - character_arm_dogam = GX-Seed 로 도감에 등록한 요괴병기 (원작 q_01511·q_01512: 등록된 요괴병기만 재료로 생성)
-- item_log.reason 11 = 생성(재료 −·요괴병기 +) · 12 = 합성(재료 요괴병기 −2 · 결과 +1) · 13 = 환원(요괴병기 −1 · 요혼 +) · 14 = 시드 도감 등록(시드 −1)
ALTER TABLE `character`
    ADD COLUMN arm_bank_slots TINYINT NOT NULL DEFAULT 2 COMMENT '요괴병기 창고 열린 칸 (처음 2, 원으로 5까지)' AFTER bp;

ALTER TABLE character_item
    ADD COLUMN arm_name VARCHAR(16) NULL COMMENT '요괴병기 이름 (NULL = 원래 이름)' AFTER arm_exp;

CREATE TABLE character_arm_dogam (
    char_id         BIGINT       NOT NULL,
    weapon_id       INT          NOT NULL COMMENT 'data/items.csv 요괴병기',
    created_at      DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    PRIMARY KEY (char_id, weapon_id),
    CONSTRAINT fk_arm_dogam_character FOREIGN KEY (char_id) REFERENCES `character` (char_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
