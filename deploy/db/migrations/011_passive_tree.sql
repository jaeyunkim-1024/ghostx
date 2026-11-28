-- 011 — 캐릭터 패시브 트리 (2026-11-28 PTREE). 원작 interface/passive_skill_tree.xml 창 · passiveskill.xml · passiveskillmap.xml.
-- 근거 01.Rebuild/03.원작_동작_분석/29-캐릭터_패시브_트리.md
--  - 구조 변경 없음: 배운 패시브 = character_skill 에 지금 레벨의 원작 효과 번호(passiveskillmap, 예 근육단련 Lv3 = 800020003)를 skill_id, 레벨을 level 로 한 줄.
--    원작 0xd48 이 배운 효과 번호 목록을 보내는 것과 같고, 요괴병기 스킬 트리 3Lv 의 REQPASSKILL(무기형태 최종 마스터리 80X170001)이 이 번호를 봄.
--  - 포인트는 저장하지 않음: 전체 = 캐릭터 레벨 ÷ 2 (추정, 결정 필요), 쓴 포인트 = 레벨 × CONSUMEPOINT 합 (PassiveTreeRules)
-- item_log.reason 16 = 캐릭터 스킬 트리 초기화 (원작 아이템 「스킬의 재계약」 240000002 −1)
ALTER TABLE character_skill
    COMMENT = '배운 캐릭터 스킬. 기본 공격 3001 등 + 캐릭터 패시브(원작 passiveskillmap 효과 번호, level = 패시브 레벨 — 011)';
