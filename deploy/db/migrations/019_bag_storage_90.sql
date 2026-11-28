-- 019 — 창고 · 가방 처음부터 90칸 (사용자 결정 2026-11-28 N1 · N2 · B1, NPCFN). 근거 01.Rebuild/03.원작_동작_분석/25-NPC_기능.md §4-1 · §4-2, 31-가방_창.md
--  - 창고: 계약 · 확장 없이 처음부터 90칸 (bank.xml 한 쪽 5열 × 6줄 × 탭 3). 기존 캐릭터 포함 storage_slots = 90, 새 캐릭터 기본값 90
--  - 가방: 칸 0~89 (한 쪽 30칸 × 탭 Ⅰ·Ⅱ·Ⅲ) — character_item.slot 은 SMALLINT 라 열 변경 없음 (서버 BagPlanner.BagSlots = 90)
ALTER TABLE `character`
    MODIFY COLUMN storage_slots TINYINT NOT NULL DEFAULT 90 COMMENT '캐릭터 창고 열린 칸 (2026-11-28 결정: 처음부터 90 = 탭 3 전부, 확장 없음)';
UPDATE `character` SET storage_slots = 90 WHERE storage_slots < 90;
