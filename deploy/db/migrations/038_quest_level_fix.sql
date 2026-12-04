-- 038 — 레벨을 내린 세 캐릭터의 퀘스트를 새 레벨에 맞게 되돌림 (2026-12-04 사용자 지시 — 036 CHAR_LEVEL_ADJUST 후속).
--  「진행 중인 퀘스트들도 레벨에 맞게 조정 … 이미 완료된 거는 보상은 회수 못하지만, 퀘스트는 안 깬 것처럼 … 다시 레벨 되면 퀘스트 받거나 수락해서 깰 수 있게」
--  + 「보상 중 아이템 같은 건 회수해도 됨」(EXP · 원은 회수 안 함).
--  규칙 = Shared QuestLevelFixRules (명령 CHAR_QUEST_LEVEL_FIX, GameWorld.QuestLevelFix.cs) — 근거 · 미리 계산한 목록 01.Rebuild/00.설계/미션별_적정_레벨.md §7:
--   수락 레벨 > 지금 레벨인 퀘스트 + 선행 · 진행 조건 연쇄 → 진행 줄 지움 · 완료 비트 끔 · 완료를 지운 퀘스트의 보상 아이템 회수(item_log 70 지급 기록 기준,
--   장착 중 · 손댄 장비는 회수 안 함, 없으면 건너뜀) · item_log 71 기록. SQL 로 다 하지 않는 이유: 수락 레벨 · 연쇄 · 보상이 data/quests.csv 에 있음.
--  게임 서버 폴러가 시작 뒤 5초 안에 실행 → server_command.result 에 요약, 게임 로그 「퀘스트 레벨 정리 …」에 전체 목록. 접속 중이면 끊고 처리.
--  이름 · 번호가 둘 다 맞을 때만 넣음. 판정 레벨 = 명령을 실행하는 순간의 캐릭터 레벨 (배포 전에 레벨이 올랐으면 되돌릴 목록이 그만큼 줄어듦).
--  앞으로의 CHAR_LEVEL_ADJUST 는 같은 정리를 같은 트랜잭션에서 함께 함 (이 명령을 따로 넣을 필요 없음).
INSERT INTO server_command (type, account_id, char_id, payload)
    SELECT 'CHAR_QUEST_LEVEL_FIX', c.account_id, c.char_id,
           JSON_OBJECT('reason', '레벨 조정 뒤 퀘스트 정리 (migration 038)')
    FROM `character` c
    JOIN (SELECT 6 AS cid, '백수의왕사자' AS nm
          UNION ALL SELECT 5, '밤새서배포함'
          UNION ALL SELECT 8, '모더니아') t
      ON c.char_id = t.cid AND c.name = t.nm
    WHERE c.deleted_at IS NULL;
