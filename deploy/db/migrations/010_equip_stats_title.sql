-- 010 — 장비 10칸 · 스탯 포인트 · 명예칭호 (2026-11-28 EQUIP). 근거 01.Rebuild/03.원작_동작_분석/28-장비_능력치_평판_도감.md
--  - 스탯: 원작 phone_info STR · SPR · VIT · DEX · PAT (힘 · 기 · 체 · 속 · 인), 시작·초기화 = 10 (원작 s_00800).
--    남은 포인트는 저장하지 않음 = char_stats.csv start_points + points_per_level × (레벨 − 1) − Σ(스탯 − 10) (EquipRules.PointsLeft)
--  - 사용자 결정 2026-11-28 (확정): 첫 생성 = 다섯 스탯 10 + 포인트 5, 레벨업마다 +5 (총 5 + 5 × (레벨 − 1)).
--    기존 캐릭터도 같게: 다섯 스탯 10 (열 기본값) + 미사용 포인트 5 + 5 × (레벨 − 1) — 따로 옮기는 UPDATE 없음
--    (예전 자동 공격 성장 atk_per_lv 3 → 0 이라 스탯을 찍기 전엔 공격력이 레벨당 3 낮아짐 — 28 문서 §5-2)
--  - stat_reset_count = 남은 능력치 초기화 횟수 (원작 "남은 횟수 %d회" s_00798 — 서버 값, 원작은 아이템으로만 +1 · s_00688)
--  - title_id = 장착한 명예칭호 (0 = 없음, data/titles.csv). character_title = 가진 칭호 (standby 1 = 원작 "대기 명예칭호" HIS_STANDBY)
--  - 장비 칸 = 원작 칸 + 10 (EquipRules: 11 모자 ~ 20 반지B). 리메이크 전용 방어구 칸 1 → 12(상의) · 장신구 칸 2 → 16(악세서리)
--    0 활성 요괴병기 · 3·4 대기 요괴병기는 그대로
ALTER TABLE `character`
    ADD COLUMN stat_str         SMALLINT NOT NULL DEFAULT 10 COMMENT '힘 (원작 STR) — 분배값',
    ADD COLUMN stat_spr         SMALLINT NOT NULL DEFAULT 10 COMMENT '기 (원작 SPR)',
    ADD COLUMN stat_vit         SMALLINT NOT NULL DEFAULT 10 COMMENT '체 (원작 VIT)',
    ADD COLUMN stat_dex         SMALLINT NOT NULL DEFAULT 10 COMMENT '속 (원작 DEX)',
    ADD COLUMN stat_pat         SMALLINT NOT NULL DEFAULT 10 COMMENT '인 (원작 PAT)',
    ADD COLUMN stat_reset_count INT      NOT NULL DEFAULT 0  COMMENT '남은 능력치 초기화 횟수 (char_stats.csv reset_count_start)',
    ADD COLUMN title_id         INT      NOT NULL DEFAULT 0  COMMENT '장착한 명예칭호 (data/titles.csv, 0 = 없음)';

CREATE TABLE character_title (
    char_id         BIGINT       NOT NULL,
    title_id        INT          NOT NULL COMMENT 'data/titles.csv',
    standby         TINYINT      NOT NULL DEFAULT 0 COMMENT '1 = 대기 명예칭호 (목록이 가득 찼을 때 받은 것)',
    expires_at      DATETIME     NULL COMMENT '기한 (NULL = 무기한 — 원작 기한 길이는 서버 값)',
    created_at      DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    PRIMARY KEY (char_id, title_id),
    CONSTRAINT fk_title_character FOREIGN KEY (char_id) REFERENCES `character` (char_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

UPDATE character_item SET slot = 12 WHERE container = 1 AND slot = 1;
UPDATE character_item SET slot = 16 WHERE container = 1 AND slot = 2;

ALTER TABLE character_item
    MODIFY COLUMN slot SMALLINT NOT NULL COMMENT '가방 0~29 / 장비 0 활성 요괴병기 · 3·4 대기 요괴병기 · 11~20 원작 장비 10칸 (원작 칸 + 10 — 010) / 창고 칸';
