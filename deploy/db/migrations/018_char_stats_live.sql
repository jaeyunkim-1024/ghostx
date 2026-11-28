-- 018 — 캐릭터 스탯 운영값 · 능력치 초기화 횟수 · 운영값 변경 이력 (2026-11-28 EQUIP — 사용자 결정 S1 · S2, 08-결정_답변_2026-11-28.md)
-- 근거 01.Rebuild/03.원작_동작_분석/28-장비_능력치_평판_도감.md §5-2
--  - S1: char_stats.csv 의 값 전부를 관리자 대시보드에서 조작 → 기존 운영값 표 live_override 에 키 "stat.{char_stats.csv 열 이름}" 으로 저장
--    (csv = 기본값, 줄이 있으면 덮어씀, 관리자 서버가 SETTINGS_RELOAD 명령을 넣으면 게임 서버가 재시작 없이 다시 읽음 — 운영값과 같은 방식).
--    새 표 live_override_log = 운영값을 바꾼 이력 (관리자 서버가 PUT · DELETE 때 한 줄씩).
--  - S2: 능력치 초기화 = 처음 1회 + 레벨 구간마다 1회 → 받은 횟수는 레벨에서 계산(저장 안 함), 쓴 횟수만 저장 (stat_reset_used).
--    stat_reset_count(010) 는 "추가 횟수"(원작 s_00688 아이템 "능력치 초기화 횟수 1회 상승")로 뜻을 바꿈. 남은 = 받은 + 추가 − 쓴.
--    기존 캐릭터 = 쓴 횟수 0 → 지금 레벨 기준으로 받은 횟수 그대로.
--  - 기존 캐릭터 스탯은 건드리지 않음 (메인 정정 2026-11-28): 개발 DB 는 고친 010(다섯 스탯 10)으로 적용된 뒤
--    사용자 결정 "기존 고레벨 캐릭터는 포인트를 골고루 다 넣기"로 스탯 = 10 + 레벨 을 손으로 넣어 둔 상태 → 되돌리면 그 결정이 지워짐.
--    stat_reset_count 는 뜻만 "추가 횟수"로 바뀜 — 기존 값(전부 0)을 그대로 둠.
ALTER TABLE `character`
    ADD COLUMN stat_reset_used INT NOT NULL DEFAULT 0 COMMENT '쓴 능력치 초기화 횟수 (018)',
    MODIFY COLUMN stat_reset_count INT NOT NULL DEFAULT 0 COMMENT '능력치 초기화 추가 횟수 (아이템 등 — 018 에서 뜻 바뀜)';

CREATE TABLE live_override_log (
    log_id          BIGINT       NOT NULL AUTO_INCREMENT,
    setting_key     VARCHAR(64)  NOT NULL,
    old_value       DOUBLE       NULL COMMENT 'NULL = 덮어쓴 값 없었음 (csv 기본값)',
    new_value       DOUBLE       NULL COMMENT 'NULL = 지움 (csv 기본값으로)',
    admin_login     VARCHAR(32)  NULL COMMENT '바꾼 관리자 admin_account.login_id',
    created_at      DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    PRIMARY KEY (log_id),
    KEY ix_live_override_log_key (setting_key, log_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
