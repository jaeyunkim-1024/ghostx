-- 013 — 소마 결합·분리, 아이템 노란 옵션(아이템 강화 리매) (2026-11-28 NPCFN). 근거 01.Rebuild/03.원작_동작_분석/25-NPC_기능.md §소마 · §아이템 강화
--  - character_item_soma: 옷(분류 1~5) 한 벌에 소마 1개 (원작 s_01490 "기존에 결합된 소마가 있습니다. 진행하면 기존 소마는 사라지게 됩니다.")
--  - character_item_option: 아이템 한 개의 등급·노란 옵션 3줄 (원작 아이템 +0x278 등급, +0x514~516 옵션). 리매(210000001)도 추출한 옵션을 여기 담음
--    옵션 종류 = 도감 option_names 번호. 이 줄이 없는 아이템 = 일반 등급·옵션 없음
-- item_log.reason 60 = 교환(재료 −, 보상 +, ref = 교환 key) · 61 = 소마 결합(소마 −1, ref = 옷 uid) · 62 = 소마 분리(소마 +1, ref = 옷 uid)
--   63 = 증폭옥 생성(재료·촉매 −, 결과 +, ref = jewels.csv id) · 64 = 아이템 강화(리매 추출·강화, ref = 장비 uid)
CREATE TABLE character_item_soma (
    item_uid        BIGINT       NOT NULL COMMENT '옷 character_item.item_uid',
    char_id         BIGINT       NOT NULL,
    soma_item_id    INT          NOT NULL COMMENT 'data/somas.csv 소마',
    created_at      DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    PRIMARY KEY (item_uid),
    KEY ix_item_soma_char (char_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE character_item_option (
    item_uid        BIGINT       NOT NULL,
    char_id         BIGINT       NOT NULL,
    grade           TINYINT      NOT NULL DEFAULT 1 COMMENT '1 일반 2 고급 3 희귀 4 궁극 5 전설 (원작 s_00774~777)',
    opt1_type       TINYINT      NOT NULL DEFAULT 0,
    opt1_value      SMALLINT     NOT NULL DEFAULT 0,
    opt2_type       TINYINT      NOT NULL DEFAULT 0,
    opt2_value      SMALLINT     NOT NULL DEFAULT 0,
    opt3_type       TINYINT      NOT NULL DEFAULT 0,
    opt3_value      SMALLINT     NOT NULL DEFAULT 0,
    PRIMARY KEY (item_uid),
    KEY ix_item_option_char (char_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
