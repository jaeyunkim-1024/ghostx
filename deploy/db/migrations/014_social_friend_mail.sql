-- 014 친구 · 그룹 · 쪽지 (2026-11-28 SOCIAL). 근거 01.Rebuild/03.원작_동작_분석/26-거래_친구_마켓_크루.md §4·§5
--  - friend: 원작 친구 신청 → 수락이면 둘 다 목록에 들어감 (한 사람당 한 행씩, 서로 두 행). group_name 기본 '친구' (원작 기본 그룹, 삭제 불가 s_01306)
--  - friend_group: 사용자가 만든 그룹 (원작 최대 10개 s_01304 — 기본 '친구' 포함). 기본 그룹은 행 없이 항상 있음
--  - character_mail: 쪽지 (원작 메시지 탭 phone_msgtab31/32). 받는 사람이 접속해 있지 않아도 저장.
--    첨부 아이템 1칸 (item_id NULL = 글만). 자동 삭제 = 글만 3일 (s_00394) · 아이템 31일 (s_00395) → expires_at
-- item_log.reason 40 = 쪽지 첨부 보냄 (보낸 사람 −, ref = mail_id) · 41 = 쪽지 아이템 받음 (받은 사람 +, ref = mail_id)
-- item_log.reason 6 = 플레이어 거래 (001_init 설계값, ref = 상대 char_id)

CREATE TABLE friend (
    char_id         BIGINT       NOT NULL,
    friend_id       BIGINT       NOT NULL,
    group_name      VARCHAR(16)  NOT NULL DEFAULT '친구' COMMENT '원작 기본 그룹 = 친구',
    created_at      DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    PRIMARY KEY (char_id, friend_id),
    KEY ix_friend_friend (friend_id),
    CONSTRAINT fk_friend_char FOREIGN KEY (char_id) REFERENCES `character` (char_id),
    CONSTRAINT fk_friend_friend FOREIGN KEY (friend_id) REFERENCES `character` (char_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE friend_group (
    char_id         BIGINT       NOT NULL,
    name            VARCHAR(16)  NOT NULL,
    created_at      DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    PRIMARY KEY (char_id, name),
    CONSTRAINT fk_friend_group_char FOREIGN KEY (char_id) REFERENCES `character` (char_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE character_mail (
    mail_id         BIGINT       NOT NULL AUTO_INCREMENT,
    to_char_id      BIGINT       NOT NULL,
    from_char_id    BIGINT       NOT NULL,
    from_name       VARCHAR(16)  NOT NULL COMMENT '보낸 때 이름 (나중에 이름이 바뀌어도 그대로)',
    text            VARCHAR(400) NOT NULL,
    item_id         INT          NULL COMMENT '첨부 아이템 (NULL = 글만)',
    count           INT          NOT NULL DEFAULT 0,
    enhance         TINYINT      NOT NULL DEFAULT 0,
    soul            INT          NOT NULL DEFAULT 0,
    is_read         TINYINT      NOT NULL DEFAULT 0,
    created_at      DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    expires_at      DATETIME     NOT NULL COMMENT '글만 3일 · 아이템 31일 (원작 s_00394 · s_00395)',
    PRIMARY KEY (mail_id),
    KEY ix_mail_to (to_char_id, mail_id),
    CONSTRAINT fk_mail_to FOREIGN KEY (to_char_id) REFERENCES `character` (char_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
