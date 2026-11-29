-- 027 — 캐릭터가 이미 본 이벤트 장면 (2026-11-30 QA-40). 근거 01.Rebuild/00.설계/QA_3-1/이벤트장면_원작대조.md §6
--  - 원작에서 서버가 장면 번호를 보내 틀던 장면(중국판 exe 패킷 처리 0x591dd5 — 결과 1 → 서버가 준 번호)은 원작 서버 규칙이 남아 있지 않음.
--    리메이크는 장면마다 무대 방(맵)을 정해 그 방에 처음 들어갈 때 틀고(data/quest_fx_scenes.csv when enter), 캐릭터마다 한 번만 → 본 장면을 여기 남김.
--  - 클라가 장면을 틀기 시작할 때 C2S_SceneSeen 으로 알림 → 한 줄. 접속 때 S2C_SceneSeenList 로 목록을 보냄.
CREATE TABLE character_scene (
    char_id         BIGINT       NOT NULL,
    scene_id        INT          NOT NULL COMMENT '이벤트 장면 번호 (EventScene/es<번호>.xml)',
    seen_at         DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    PRIMARY KEY (char_id, scene_id),
    CONSTRAINT fk_scene_character FOREIGN KEY (char_id) REFERENCES `character` (char_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
