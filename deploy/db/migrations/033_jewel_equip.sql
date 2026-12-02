-- 033 — 증폭옥 요괴병기 슬롯 장착 (2026-12-02 GitHub #17 · 런처 게시판 #55, 사용자 지정 「이번에 구현」, 프로토콜 37)
--  - 장착한 증폭옥 = character_item container 4 (slot 0~2 — 원작 한국판 G 창 phone_petinfo.xml PETEQUIP1~3). 캐릭터 공용 3칸 (추천안, 18-요괴병기_메뉴.md §9)
--  - jewel_used = 증폭옥 내구도를 쓴 횟수. 남은 내구도 = 원작 attr 마지막 값(물공 1500 · 요공 1000 · 물방 · 요방 200) − jewel_used, 0 이 되면 게임 서버가 줄을 지움.
--    기존 줄은 전부 0 (= 새것). 게임 서버가 메모리에서 깎고 10번마다 · 사라질 때 · 캐릭터 저장 때 씀 (Rules.JewelRules.SaveEvery)
ALTER TABLE character_item
    ADD COLUMN jewel_used INT NOT NULL DEFAULT 0 COMMENT '증폭옥 내구도 쓴 횟수 (증폭옥만, 033)' AFTER arm_skills;
