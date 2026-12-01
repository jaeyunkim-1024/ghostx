-- 032 — 얻은 요괴병기 도감 자동 등록: 기존 캐릭터 보정 1회 (2026-12-02 이슈 #9 · 런처 피드백 #51 「진화해서 얻은 요괴병기가 생성 · 도감에 등록 안 됨」)
--  - 사용자 지정 12-02, 원작 근거 없음: 진화 · 합성 · 큐브 연성 · 드롭 · 퀘스트 보상 · 상점 등 요괴병기를 얻는 모든 경로에서 character_arm_dogam 에 등록.
--    앞으로는 게임 서버가 지급 트랜잭션에서 등록 (GameWorld.ArmDogam.cs — item_log +지급 줄을 쓰는 공통 지점). 이 파일은 그 전에 얻은 것만 채움.
--  - 대상 ① 지금 가진 요괴병기: character_item container 0 가방 · 1 장비(활성 · 대기) · 3 요괴병기 창고 (삭제 안 된 캐릭터)
--         단 캐릭터 생성 때 받은 임시 시작 요괴병기(player.csv start_weapon 10001 세검 로렐라이 — 튜토리얼 고르기에서 바뀜, item_log 없음)는 뺌.
--         같은 10001 이라도 드롭 · 지급 등으로 얻은 기록(item_log +줄)이 있으면 넣음. (게임 서버도 생성 지급은 등록하지 않음 — API 생성은 item_log 를 안 남김)
--       ② 과거 진화 기록: item_log reason 10(진화) delta +1 줄의 item_id (그 뒤 합성 재료로 쓰는 등 지금은 없어도)
--  - 요괴병기 = data/items.csv type weapon 103종 (2026-12-02 기준, gen_items.py 생성물). INSERT IGNORE — 이미 등록(시드 · 12-02 운영 수동 2건)과 겹쳐도 안전.
--  - 「N레벨에 요괴병기 M개 등록」 칭호는 다음 접속 때 게임 서버가 등록 수(DogamCount)로 확인해 지급 (정상).
INSERT IGNORE INTO character_arm_dogam (char_id, weapon_id)
SELECT DISTINCT ci.char_id, ci.item_id
FROM character_item ci
JOIN `character` ch ON ch.char_id = ci.char_id AND ch.deleted_at IS NULL
WHERE ci.container IN (0, 1, 3)
  AND ci.item_id IN (
    10001, 10002, 10003, 10004, 10005, 10006, 10007, 10008, 10009, 10010, 10011, 10012,
    10013, 10014, 10015, 10016, 10017, 10018, 10019, 10020, 10021, 10022, 10023, 10024,
    10025, 10026, 20001, 20002, 20003, 20004, 20005, 20006, 20007, 20008, 20009, 20010,
    20011, 20012, 20013, 20014, 20015, 20016, 20017, 20018, 20019, 20020, 30001, 30002,
    30003, 30004, 30005, 30006, 30007, 30008, 30009, 30010, 30011, 30012, 30013, 30014,
    30015, 30016, 30017, 30018, 30019, 30020, 30021, 30022, 30023, 30024, 30025, 30026,
    30069, 40001, 40002, 40003, 40004, 50001, 50002, 50003, 50004, 50005, 50006, 50007,
    50008, 50009, 50010, 50011, 50012, 50013, 50014, 50015, 50016, 50017, 50018, 50019,
    50020, 50021, 50022, 50023, 50024, 50025, 50026)
  AND NOT (ci.item_id = 10001 AND NOT EXISTS (
    SELECT 1 FROM item_log l WHERE l.item_uid = ci.item_uid AND l.item_id = 10001 AND l.delta > 0))
UNION
SELECT DISTINCT l.char_id, l.item_id
FROM item_log l
JOIN `character` ch ON ch.char_id = l.char_id AND ch.deleted_at IS NULL
WHERE l.reason = 10 AND l.delta > 0;
