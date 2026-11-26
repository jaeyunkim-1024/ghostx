-- 005 — 캐릭터 BP (2026-11-25 사용자 결정): PvP 없음, BP 는 몬스터 사냥으로 얻음.
-- 몬스터별 BP 범위는 정적 데이터 data/monsters.csv bp_min/bp_max + 운영값 live_override bp.{몬스터}.min/max · bp.mult (관리자 대시보드)
ALTER TABLE `character`
    ADD COLUMN bp BIGINT NOT NULL DEFAULT 0 COMMENT 'BP (사냥으로 획득, 상점 시드·큐브 구매)' AFTER gold;
