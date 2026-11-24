-- 001_init — MVP 동적 테이블 (설계 06 §2-2). 정적 데이터는 data/*.csv (DB 아님)
-- 적용: 서버 시작 시 DbUp (GhostX.Server.Core.Db.DbMigrator). 이미 적용한 파일은 고치지 말고 002_… 로 추가.
-- `character` 는 MySQL 예약어라 항상 백틱으로 감쌈 (테이블 이름은 설계 그대로 유지).
-- 직업 없음 (2026-11-24 결정): character 에 class_id 없음, gender 만. 전투 성격은 장착 무기 계열(data/families.csv).

CREATE TABLE account (
    account_id      BIGINT       NOT NULL AUTO_INCREMENT,
    email           VARCHAR(254) NOT NULL COMMENT '로그인 ID 겸 인증 코드 수신처 (소문자로 정규화)',
    name            VARCHAR(20)  NOT NULL COMMENT '가입 시 받는 이름 (캐릭터 이름과 별개)',
    password_hash   VARCHAR(255) NOT NULL COMMENT 'BCrypt(work 11)',
    status          TINYINT      NOT NULL DEFAULT 0 COMMENT '0 정상 1 비활성',
    online_char_id  BIGINT       NULL COMMENT '소켓 서버가 입장/퇴장 시 기록',
    created_at      DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    last_login_at   DATETIME     NULL,
    PRIMARY KEY (account_id),
    UNIQUE KEY uq_account_email (email)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE email_verification (
    email           VARCHAR(254) NOT NULL,
    code_hash       VARCHAR(255) NOT NULL COMMENT '6자리 숫자 코드의 해시',
    expires_at      DATETIME     NOT NULL COMMENT '발송 후 10분',
    attempts        TINYINT      NOT NULL DEFAULT 0 COMMENT '5회 틀리면 무효',
    sent_at         DATETIME     NOT NULL COMMENT '재발송은 60초 뒤부터',
    PRIMARY KEY (email)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci
  COMMENT='가입 인증 코드. 인증 완료 후 account 생성하고 행 삭제. FK 없음';

CREATE TABLE `character` (
    char_id         BIGINT       NOT NULL AUTO_INCREMENT,
    account_id      BIGINT       NOT NULL,
    slot            TINYINT      NOT NULL COMMENT '0~2',
    name            VARCHAR(16)  NOT NULL,
    gender          TINYINT      NOT NULL COMMENT '0 남 1 여. 직업 없음 — 계열은 장착 무기에서 계산',
    appearance_id   INT          NOT NULL DEFAULT 0 COMMENT '외형 프리셋',
    level           SMALLINT     NOT NULL DEFAULT 1,
    exp             BIGINT       NOT NULL DEFAULT 0,
    gold            BIGINT       NOT NULL DEFAULT 0,
    hp              INT          NOT NULL,
    mp              INT          NOT NULL,
    map_id          INT          NOT NULL COMMENT '마지막 영속 맵(마을). 던전 안에서 끊기면 마을로',
    pos_x           FLOAT        NOT NULL DEFAULT 0,
    pos_z           FLOAT        NOT NULL DEFAULT 0,
    dir             SMALLINT     NOT NULL DEFAULT 0 COMMENT '0~359',
    play_seconds    INT          NOT NULL DEFAULT 0,
    created_at      DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at      DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
    deleted_at      DATETIME     NULL COMMENT '소프트 삭제 (이름은 7일 뒤 해제)',
    PRIMARY KEY (char_id),
    UNIQUE KEY uq_character_slot (account_id, slot),
    UNIQUE KEY uq_character_name (name),
    CONSTRAINT fk_character_account FOREIGN KEY (account_id) REFERENCES account (account_id),
    CONSTRAINT ck_character_slot CHECK (slot BETWEEN 0 AND 2),
    CONSTRAINT ck_character_gender CHECK (gender IN (0, 1))
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE character_item (
    item_uid        BIGINT       NOT NULL AUTO_INCREMENT,
    char_id         BIGINT       NOT NULL,
    item_id         INT          NOT NULL COMMENT 'data/items.csv',
    container       TINYINT      NOT NULL COMMENT '0 가방 1 장비 (★2 창고)',
    slot            SMALLINT     NOT NULL COMMENT '가방 0~29 / 장비 0무기 1방어구 2장신구',
    count           INT          NOT NULL DEFAULT 1,
    enhance         TINYINT      NOT NULL DEFAULT 0 COMMENT '★강화',
    created_at      DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    PRIMARY KEY (item_uid),
    UNIQUE KEY uq_item_slot (char_id, container, slot),
    CONSTRAINT fk_item_character FOREIGN KEY (char_id) REFERENCES `character` (char_id),
    CONSTRAINT ck_item_count CHECK (count >= 1)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE character_skill (
    char_id         BIGINT       NOT NULL,
    skill_id        INT          NOT NULL,
    level           TINYINT      NOT NULL DEFAULT 1,
    PRIMARY KEY (char_id, skill_id),
    CONSTRAINT fk_skill_character FOREIGN KEY (char_id) REFERENCES `character` (char_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE character_quickslot (
    char_id         BIGINT       NOT NULL,
    slot            TINYINT      NOT NULL COMMENT '0~9',
    kind            TINYINT      NOT NULL COMMENT '1 스킬 2 아이템',
    ref_id          BIGINT       NOT NULL COMMENT 'skill_id 또는 item_id',
    PRIMARY KEY (char_id, slot),
    CONSTRAINT fk_quickslot_character FOREIGN KEY (char_id) REFERENCES `character` (char_id),
    CONSTRAINT ck_quickslot_slot CHECK (slot BETWEEN 0 AND 9)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

-- INSERT 만 (2차 목표 버그 추적). 캐릭터·아이템이 지워져도 기록은 남도록 FK 없이 인덱스만
CREATE TABLE item_log (
    log_id          BIGINT       NOT NULL AUTO_INCREMENT,
    char_id         BIGINT       NOT NULL,
    item_uid        BIGINT       NOT NULL,
    item_id         INT          NOT NULL,
    delta           INT          NOT NULL COMMENT '+획득 -소모',
    reason          TINYINT      NOT NULL COMMENT '1 드롭 2 사용 3 삭제 4 관리자 지급 ★5 상점 6 거래',
    ref             BIGINT       NULL COMMENT '몬스터 id 등',
    created_at      DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    PRIMARY KEY (log_id),
    KEY ix_item_log_char (char_id, log_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

-- 관리자 전용 계정 (게임 account 와 분리). 'admin' 행은 관리자 서버 첫 기동 때 GX_ADMIN_INITIAL_PASSWORD 로 생성 — 여기서 넣지 않음
CREATE TABLE admin_account (
    admin_id        INT          NOT NULL AUTO_INCREMENT,
    login_id        VARCHAR(32)  NOT NULL,
    password_hash   VARCHAR(255) NOT NULL,
    created_at      DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    last_login_at   DATETIME     NULL,
    PRIMARY KEY (admin_id),
    UNIQUE KEY uq_admin_login (login_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

-- 관리자 서버 → 게임 서버 명령 대기열 (둘이 직접 통신하지 않음)
CREATE TABLE server_command (
    cmd_id          BIGINT       NOT NULL AUTO_INCREMENT,
    type            VARCHAR(32)  NOT NULL COMMENT 'CHAR_MOVE / CHAR_RENAME / ITEM_GRANT / ACCOUNT_KICK / SETTINGS_RELOAD',
    account_id      BIGINT       NULL,
    char_id         BIGINT       NULL,
    payload         JSON         NULL,
    status          TINYINT      NOT NULL DEFAULT 0 COMMENT '0 대기 1 완료 2 실패',
    result          VARCHAR(255) NULL COMMENT '실패 사유 등',
    created_at      DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    processed_at    DATETIME     NULL,
    PRIMARY KEY (cmd_id),
    KEY ix_server_command_status (status, cmd_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

-- 대시보드에서 바꾼 운영값 (CSV 기본값 위에 덮어씀). 예: drop.mult / drop.1001.g2 / respawn.mult / respawn.1001
CREATE TABLE live_override (
    setting_key     VARCHAR(64)  NOT NULL,
    value           DOUBLE       NOT NULL COMMENT '배율 또는 확률(0~1) 또는 초',
    updated_at      DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
    PRIMARY KEY (setting_key)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
