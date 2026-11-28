-- 017 — 미션 기록 (2026-11-28 MISSION). 근거 01.Rebuild/03.원작_동작_분석/30-미션_진행.md · 23-원작_UI_창.md §4-1
--  - character_mission = 캐릭터 · 미션마다 한 줄. 원작 미션 조회 응답 0x598 = 클리어 · 점수 · 시간 · 노데쓰 달성(byte×4) + 보상 체크(byte×3)
--    score_ok·time_ok·nodeath_ok = 퍼펙트 조건 3줄 중 한 번이라도 달성한 것 (미션 창 빨간 줄 REDLINE1~3)
--    reward_got = 받은 PERFECT CLEAR 보상 칸 비트 (1·2·4, 미션 창 REDCHECK1~3)
--  - best_score·best_seconds = 랭킹(원작 0x588)용 최고 기록. 미션 점수 계산식은 원작에 없어(MissionRules.Score) 지금은 0 → 같은 점수면 빠른 시간 순
CREATE TABLE character_mission (
    char_id         BIGINT       NOT NULL,
    mission_id      INT          NOT NULL,
    cleared         TINYINT      NOT NULL DEFAULT 0,
    score_ok        TINYINT      NOT NULL DEFAULT 0,
    time_ok         TINYINT      NOT NULL DEFAULT 0,
    nodeath_ok      TINYINT      NOT NULL DEFAULT 0,
    reward_got      TINYINT      NOT NULL DEFAULT 0 COMMENT '받은 보상 칸 비트 1·2·4',
    best_score      INT          NOT NULL DEFAULT 0,
    best_seconds    INT          NOT NULL DEFAULT 0 COMMENT '가장 빠른 클리어 초 (0 = 없음)',
    clear_count     INT          NOT NULL DEFAULT 0,
    updated_at      DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
    PRIMARY KEY (char_id, mission_id),
    KEY ix_mission_rank (mission_id, best_score, best_seconds),
    CONSTRAINT fk_mission_character FOREIGN KEY (char_id) REFERENCES `character` (char_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
