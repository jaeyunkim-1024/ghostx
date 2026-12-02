-- 035 — 접속 이어하기 (사용자 요청 2026-12-03 「강제 종료 후 다시 접속 시 강제 종료되었던 상태에서 이어서 — 퀘스트 · 미션 · 시간」).
--  - 배포 종료(server_command SHUTDOWN_NOTICE → 10초 뒤) · 서버 정상 종료(SIGTERM) 때 게임 서버가 캐릭터마다 한 줄: DB 에 없던 메모리 상태 JSON
--    (미션 진행 · 방 · 몬스터 · 처치 · 보스 · 다시 돌기 · 경과 시간 · 시간 제한 퀘스트 남은 시간 · 입장권 문 · 요괴병기 패시브 버프 — Shared Rules/ResumeStateRules.cs).
--  - 새 게임 서버가 시작할 때 읽어 미션 진행을 다시 세우고, 그 캐릭터가 접속하면 나머지를 붙인 뒤 줄을 지움(1회용).
--  - saved_at(UTC) 이 24시간보다 오래되면 Warn 로그 후 지우고 원래 규칙(저장 맵 · 미션 시작 맵부터)으로.
--  - 설명: 01.Rebuild/00.설계/운영_배포안내_이어하기.md
CREATE TABLE player_resume_state (
    char_id         BIGINT       NOT NULL,
    state           JSON         NOT NULL COMMENT 'ResumeState JSON (Shared ResumeStateRules.Format)',
    saved_at        DATETIME     NOT NULL COMMENT '저장 시각 (UTC)',
    server_version  VARCHAR(64)  NOT NULL DEFAULT '' COMMENT '저장한 서버 protocol · dataVersion (기록용)',
    reason          VARCHAR(32)  NOT NULL DEFAULT '' COMMENT '배포 종료 · 서버 종료',
    PRIMARY KEY (char_id),
    CONSTRAINT fk_resume_character FOREIGN KEY (char_id) REFERENCES `character` (char_id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
