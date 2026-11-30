-- 029 — 옷에 박은 소마의 등급 · 노란 옵션을 옷 줄로 옮김 (2026-11-30 피드백 16 「소마의 진 박으면 능력치가 표기되어야」)
--  근거: 01.Rebuild/03.원작_동작_분석/40-아이템_설명창_능력치.md — 원작 설명창(중국판 exe 0x7248e6~0x725aa4)은 옷의 +0x2a4 덩어리 =
--        박힌 소마의 등급(+0x511) · 노란 옵션(+0x514~) 을 그림. 옷은 강화 대상이 아님(0x761ec8) → 옷의 옵션 = 박힌 소마의 옵션.
--  - 이제부터 게임 서버가 결합 때 소마 줄 → 옷 줄, 분리 때 옷 줄 → 빼낸 소마 줄로 옮긴다 (GameWorld.NpcFn.cs MoveSomaOptionsToCloth).
--  - 이 파일은 그 전에 결합해서 소마 줄이 옷으로 안 옮겨진 것을 되살린다: 지금 박힌 소마(character_item_soma)마다
--    마지막 결합 기록(item_log reason 61, ref = 옷 uid, item_uid = 쓴 소마 uid)의 소마 줄이 남아 있고 그 소마 칸은 없어졌으면(1개짜리를 박음) 옷 줄로 복사.
--    옷에 이미 줄이 있으면 건드리지 않음. 옮긴 뒤 원래 소마 줄(주인 없는 줄)은 지움.
INSERT INTO character_item_option (item_uid, char_id, grade, opt1_type, opt1_value, opt2_type, opt2_value, opt3_type, opt3_value, enchant_used)
SELECT s.item_uid, s.char_id, o.grade, o.opt1_type, o.opt1_value, o.opt2_type, o.opt2_value, o.opt3_type, o.opt3_value, o.enchant_used
FROM character_item_soma s
JOIN item_log l ON l.log_id = (SELECT MAX(l2.log_id) FROM item_log l2
                               WHERE l2.char_id = s.char_id AND l2.reason = 61 AND l2.ref = s.item_uid AND l2.delta < 0)
JOIN character_item_option o ON o.item_uid = l.item_uid AND o.char_id = s.char_id
WHERE l.item_id = s.soma_item_id
  AND NOT EXISTS (SELECT 1 FROM character_item ci WHERE ci.item_uid = l.item_uid)
  AND NOT EXISTS (SELECT 1 FROM character_item_option co WHERE co.item_uid = s.item_uid);

DELETE o FROM character_item_option o
JOIN item_log l ON l.item_uid = o.item_uid AND l.char_id = o.char_id AND l.reason = 61 AND l.delta < 0
JOIN character_item_option co ON co.item_uid = l.ref AND co.char_id = l.char_id
WHERE NOT EXISTS (SELECT 1 FROM character_item ci WHERE ci.item_uid = o.item_uid);
