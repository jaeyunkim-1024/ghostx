-- 003 — 마을을 원작 시작 마을 120 쇼핑타운으로 (L2·W10, 2026-11-25)
-- 임시 마을 1(원점 평지)에 있던 캐릭터를 120 의 입장 위치(기지 문 앞)로 옮긴다. 근거: data/maps.csv · data/maps/map_120_walk.json
UPDATE `character`
SET map_id = 120, pos_x = -53.5, pos_z = -11.0, dir = 0
WHERE map_id = 1;
