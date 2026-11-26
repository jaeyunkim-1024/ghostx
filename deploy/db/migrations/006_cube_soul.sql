-- 006 — 큐브 요혼 충전량 (2026-11-26 CUBE). 원작 연성 창에서 큐브마다 채운 요혼 양 ("충전: %d/%d").
-- 큐브(data/items.csv type=cube) 칸에만 쓰고, 그 밖의 아이템은 0. 근거 01.Rebuild/03.원작_동작_분석/14-큐브_요혼.md
-- item_log.reason 7 = 연성 (큐브 −1 · 요괴병기 +1), 8 = 요혼 충전 (요혼 −n), 9 = 요혼 순도 낮추기 (−1 / +100)
ALTER TABLE character_item
    ADD COLUMN soul INT NOT NULL DEFAULT 0 COMMENT '큐브에 충전된 요혼 양 (큐브만)' AFTER enhance;
