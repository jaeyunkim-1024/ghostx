-- 015 마켓 · 크루 (2026-11-28 SOCIAL). 근거 01.Rebuild/03.원작_동작_분석/26-거래_친구_마켓_크루.md §6·§7
--  - character.market_contract: [마켓등록] 계약 (원작 3000원 s_02022, 한 번만 — "이미 계약되어 있습니다" s_02023)
--  - character.market_gains: 판매수익 (원작은 팔려도 바로 들어오지 않고 [인출] — s_02027 · s_02020)
--  - market_listing: 내 판매 칸 (원작 market_mypage). selling 0 = 올려만 둠([올리기] 9712), 1 = 판매 중(판매 시작 때 수수료 5% s_00279).
--    올린 아이템은 가방에서 빠져 이 표에 있음 (내리면 가방으로 — 9716)
--  - crew / crew_member: 크루 (원작 크루장 1 · 부크루장 2 (3명까지 s_01287) · 크루원 3). 한 캐릭터는 크루 하나
-- item_log.reason 42 = 마켓 올리기 (판매자 −, ref = listing_id) · 43 = 마켓 구입 (구입자 +, ref = listing_id) · 44 = 마켓 내리기 (판매자 +, ref = listing_id)

ALTER TABLE `character`
    ADD COLUMN market_contract TINYINT NOT NULL DEFAULT 0 COMMENT '마켓 시스템 계약 (원작 3000원)',
    ADD COLUMN market_gains BIGINT NOT NULL DEFAULT 0 COMMENT '마켓 판매수익 (인출 전)';

CREATE TABLE market_listing (
    listing_id      BIGINT       NOT NULL AUTO_INCREMENT,
    seller_id       BIGINT       NOT NULL,
    item_id         INT          NOT NULL,
    count           INT          NOT NULL,
    enhance         TINYINT      NOT NULL DEFAULT 0,
    soul            INT          NOT NULL DEFAULT 0,
    price           BIGINT       NOT NULL DEFAULT 0 COMMENT '개당 값 (원작 "판매액: 개당 %s" s_00787)',
    selling         TINYINT      NOT NULL DEFAULT 0 COMMENT '0 올려만 둠 · 1 판매 중',
    created_at      DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    PRIMARY KEY (listing_id),
    KEY ix_market_seller (seller_id),
    KEY ix_market_selling (selling, listing_id),
    CONSTRAINT fk_market_seller FOREIGN KEY (seller_id) REFERENCES `character` (char_id),
    CONSTRAINT ck_market_count CHECK (count >= 1)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE crew (
    crew_id         BIGINT       NOT NULL AUTO_INCREMENT,
    name            VARCHAR(16)  NOT NULL,
    notice          VARCHAR(200) NOT NULL DEFAULT '' COMMENT '크루 알림말 (phone_crew EDT_MESSAGE)',
    created_at      DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    PRIMARY KEY (crew_id),
    UNIQUE KEY uq_crew_name (name)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE crew_member (
    char_id         BIGINT       NOT NULL,
    crew_id         BIGINT       NOT NULL,
    grade           TINYINT      NOT NULL COMMENT '1 크루장 · 2 부크루장 · 3 크루원',
    joined_at       DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    PRIMARY KEY (char_id),
    KEY ix_crew_member_crew (crew_id),
    CONSTRAINT fk_crew_member_char FOREIGN KEY (char_id) REFERENCES `character` (char_id),
    CONSTRAINT fk_crew_member_crew FOREIGN KEY (crew_id) REFERENCES crew (crew_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
