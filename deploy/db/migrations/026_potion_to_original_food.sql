-- 026 — 리메이크 물약 2001 체력 물약(소) · 2002 마력 물약(소) 폐기 → 원작 삼각김밥 100010001 · 소다수 100020001 (QA-43, 2026-11-30 결정 — 원작 우선)
-- 근거 01.Rebuild/00.설계/QA_3-1/QA_목록.md 43 · 44, HANDOFF "QA-43" 절. 원작 묶음 20 · 회복량 · 재사용은 data/items.csv 원작 행 그대로 (tools/data/gen_items.py)
--  - 가방(container 0, 칸 0~89) · 창고(container 2, 칸 0 ~ storage_slots−1): 캐릭터 · 칸 묶음마다 원작 아이템 칸 먼저(칸 번호 순) → 옛 물약 칸(칸 번호 순)
--    차례로 합계를 20 씩 다시 채움 (같은 아이템 묶음 합치기 = 서버 BagPlanner 와 같은 규칙). 비게 된 옛 칸은 지움.
--    20 칸으로 다 안 들어가면 그 묶음의 빈 칸(번호 작은 순)에 새 칸. 빈 칸도 없으면 남는 개수를 쪽지(character_mail, 아이템 첨부 31일 — 원작 s_00395)로 보냄
--    (이 경우를 위한 원작 · 기존 규칙은 없음 — 쪽지 받기는 서버 PlanReceive 가 묶음 20 으로 나눠 넣음). 11-30 개발 DB 확인: 넘치는 캐릭터 없음.
--  - 쪽지 첨부 · 마켓 판매 칸 · 퀵슬롯(kind 2 아이템 = item_id) · item_log 기록도 원작 번호로 (004 와 같은 방식)
--  - 작업용 표 m026_* 는 끝에서 지움
DROP TABLE IF EXISTS m026_pair, m026_num, m026_row, m026_tot, m026_free, m026_need, m026_put;

CREATE TABLE m026_pair (old_id INT NOT NULL PRIMARY KEY, new_id INT NOT NULL);
INSERT INTO m026_pair (old_id, new_id) VALUES (2001, 100010001), (2002, 100020001);

CREATE TABLE m026_num (n SMALLINT NOT NULL PRIMARY KEY);
INSERT INTO m026_num (n)
SELECT a.d * 10 + b.d FROM
    (SELECT 0 AS d UNION ALL SELECT 1 UNION ALL SELECT 2 UNION ALL SELECT 3 UNION ALL SELECT 4 UNION ALL SELECT 5 UNION ALL SELECT 6 UNION ALL SELECT 7 UNION ALL SELECT 8 UNION ALL SELECT 9) a
    CROSS JOIN
    (SELECT 0 AS d UNION ALL SELECT 1 UNION ALL SELECT 2 UNION ALL SELECT 3 UNION ALL SELECT 4 UNION ALL SELECT 5 UNION ALL SELECT 6 UNION ALL SELECT 7 UNION ALL SELECT 8 UNION ALL SELECT 9) b
WHERE a.d * 10 + b.d < 90;

-- 옛 물약이 하나라도 있는 (캐릭터, 가방/창고, 원작 번호) 묶음의 칸 전부 — rk = 채우는 순서 (원작 칸 먼저, 그다음 칸 번호)
CREATE TABLE m026_row AS
SELECT i.item_uid, i.char_id, i.container, i.slot, i.count, p.new_id,
       ROW_NUMBER() OVER (PARTITION BY i.char_id, i.container, p.new_id ORDER BY (i.item_id = p.new_id) DESC, i.slot) AS rk
FROM character_item i
JOIN m026_pair p ON i.item_id = p.old_id OR i.item_id = p.new_id
WHERE i.container IN (0, 2)
  AND EXISTS (SELECT 1 FROM character_item o WHERE o.char_id = i.char_id AND o.container = i.container AND o.item_id = p.old_id);

CREATE TABLE m026_tot AS
SELECT char_id, container, new_id, SUM(count) AS total, COUNT(*) AS nrows
FROM m026_row GROUP BY char_id, container, new_id;

-- 기존 칸: 20 씩 다시 채움 (원작 번호로)
UPDATE character_item i
JOIN m026_row r ON r.item_uid = i.item_uid
JOIN m026_tot t ON t.char_id = r.char_id AND t.container = r.container AND t.new_id = r.new_id
SET i.item_id = r.new_id, i.count = LEAST(20, t.total - (r.rk - 1) * 20)
WHERE t.total - (r.rk - 1) * 20 > 0;

-- 다 채우고 남은 칸 (합쳐져서 빈 옛 칸) 지움
DELETE i FROM character_item i
JOIN m026_row r ON r.item_uid = i.item_uid
JOIN m026_tot t ON t.char_id = r.char_id AND t.container = r.container AND t.new_id = r.new_id
WHERE t.total - (r.rk - 1) * 20 <= 0;

-- 기존 칸으로 모자란 몫 (칸당 20) — 같은 묶음 안 두 아이템은 원작 번호 순으로 빈 칸을 나눠 씀 (base = 앞 아이템이 쓴 빈 칸 수)
CREATE TABLE m026_need AS
SELECT char_id, container, new_id, total - nrows * 20 AS extra, CEIL((total - nrows * 20) / 20) AS need,
       SUM(CEIL((total - nrows * 20) / 20)) OVER (PARTITION BY char_id, container ORDER BY new_id) - CEIL((total - nrows * 20) / 20) AS base
FROM m026_tot WHERE total > nrows * 20;

-- 빈 칸 (위에서 지운 칸 포함) — 가방 90칸 · 창고 storage_slots 칸
CREATE TABLE m026_free AS
SELECT c.char_id, c.container, m.n AS slot,
       ROW_NUMBER() OVER (PARTITION BY c.char_id, c.container ORDER BY m.n) AS fk
FROM (SELECT DISTINCT char_id, container FROM m026_need) c
JOIN `character` ch ON ch.char_id = c.char_id
JOIN m026_num m ON m.n < IF(c.container = 0, 90, ch.storage_slots)
WHERE NOT EXISTS (SELECT 1 FROM character_item x WHERE x.char_id = c.char_id AND x.container = c.container AND x.slot = m.n);

CREATE TABLE m026_put AS
SELECT d.char_id, d.container, d.new_id, f.slot, LEAST(20, d.extra - m.n * 20) AS cnt
FROM m026_need d
JOIN m026_num m ON m.n < d.need
JOIN m026_free f ON f.char_id = d.char_id AND f.container = d.container AND f.fk = d.base + m.n + 1;

INSERT INTO character_item (char_id, item_id, container, slot, count)
SELECT char_id, new_id, container, slot, cnt FROM m026_put;

-- 빈 칸도 없어 못 넣은 개수 → 쪽지 첨부 (31일)
INSERT INTO character_mail (to_char_id, from_char_id, from_name, text, item_id, count, created_at, expires_at)
SELECT d.char_id, 0, 'GhostX',
       '리메이크 물약이 원작 삼각김밥 · 소다수로 바뀌면서 가방 · 창고에 자리가 없어 남은 개수를 쪽지로 보냅니다.',
       d.new_id, d.extra - COALESCE(SUM(u.cnt), 0), UTC_TIMESTAMP(), UTC_TIMESTAMP() + INTERVAL 31 DAY
FROM m026_need d
LEFT JOIN m026_put u ON u.char_id = d.char_id AND u.container = d.container AND u.new_id = d.new_id
GROUP BY d.char_id, d.container, d.new_id, d.extra
HAVING d.extra - COALESCE(SUM(u.cnt), 0) > 0;

-- 쪽지 첨부 · 마켓 판매 칸 · 퀵슬롯 · 기록
UPDATE character_mail SET item_id = CASE item_id WHEN 2001 THEN 100010001 WHEN 2002 THEN 100020001 END WHERE item_id IN (2001, 2002);
UPDATE market_listing SET item_id = CASE item_id WHEN 2001 THEN 100010001 WHEN 2002 THEN 100020001 END WHERE item_id IN (2001, 2002);
UPDATE character_quickslot SET ref_id = CASE ref_id WHEN 2001 THEN 100010001 WHEN 2002 THEN 100020001 END WHERE kind = 2 AND ref_id IN (2001, 2002);
UPDATE item_log SET item_id = CASE item_id WHEN 2001 THEN 100010001 WHEN 2002 THEN 100020001 END WHERE item_id IN (2001, 2002);

-- 남은 옛 번호 (가방 · 창고 밖 — 원래 없음)도 원작 번호로
UPDATE character_item SET item_id = CASE item_id WHEN 2001 THEN 100010001 WHEN 2002 THEN 100020001 END WHERE item_id IN (2001, 2002);

DROP TABLE m026_pair, m026_num, m026_row, m026_tot, m026_free, m026_need, m026_put;
