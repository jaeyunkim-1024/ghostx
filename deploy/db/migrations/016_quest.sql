-- 016 — 퀘스트 진행 기록 · 완료 비트셋 (2026-11-28 QUEST). 근거 01.Rebuild/03.원작_동작_분석/22-퀘스트_시스템.md §4
--  - character_quest = 진행 중인 퀘스트 한 줄씩. state = 원작 상태값 그대로 (3 진행 중 · 4 목표 달성(보고 대기) · 5 실패(시간 초과)).
--    count1~3 = 목표 칸 1~3 의 현재 수 (원작 클라 기록 +0x386+i, 1바이트 — 목표 최대 100). 완료하거나 포기하면 줄을 지움.
--  - deadline_at = 시간 제한 퀘스트가 끝나는 때 (UTC, 시간 제한 없으면 NULL). 접속이 끊겨 있어도 시간은 흐름 (원작: 접속 때 남은 시간으로 복구 0x486469 — 서버 기준 시각, 추정)
--  - character_quest_done.bits = 완료 비트셋. 퀘스트 번호 n → 바이트 (n−1)>>3 의 비트 (n−1)&7 (원작 4,096비트 = 64비트 칸 배열과 같은 순서 — 리메이크는 중국판 재할당 번호 10248 까지 담게 2048바이트)
--  - 반복 퀘스트(repeatable)도 완료하면 비트를 켬 (다시 받을 수 있는지는 퀘스트 정의가 정함)
-- item_log.reason 70 = 퀘스트 보상 아이템 (받은 사람 +, ref = 퀘스트 번호)
CREATE TABLE character_quest (
    char_id         BIGINT       NOT NULL,
    quest_id        INT          NOT NULL,
    state           TINYINT      NOT NULL COMMENT '원작 상태값 3 진행 중 · 4 목표 달성 · 5 실패',
    count1          SMALLINT     NOT NULL DEFAULT 0,
    count2          SMALLINT     NOT NULL DEFAULT 0,
    count3          SMALLINT     NOT NULL DEFAULT 0,
    accepted_at     DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    deadline_at     DATETIME     NULL COMMENT '시간 제한 퀘스트 끝 시각 (UTC), 없으면 NULL',
    PRIMARY KEY (char_id, quest_id),
    CONSTRAINT fk_quest_character FOREIGN KEY (char_id) REFERENCES `character` (char_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE character_quest_done (
    char_id         BIGINT          NOT NULL,
    bits            VARBINARY(2048) NOT NULL COMMENT '완료 비트셋 (퀘스트 n → 바이트 (n−1)>>3, 비트 (n−1)&7)',
    PRIMARY KEY (char_id),
    CONSTRAINT fk_quest_done_character FOREIGN KEY (char_id) REFERENCES `character` (char_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
