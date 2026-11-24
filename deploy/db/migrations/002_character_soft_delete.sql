-- 002 — 캐릭터 소프트 삭제가 슬롯·이름을 막지 않게 (W4)
-- 001 은 UNIQUE(account_id, slot)·UNIQUE(name) 에 삭제된 캐릭터도 포함돼, 지운 캐릭터가 슬롯을 영원히 차지했음.
-- 삭제 시: slot = NULL (MySQL UNIQUE 는 NULL 여러 개 허용) → 슬롯 바로 재사용
-- 이름: 설계대로 삭제 후 7일간 유지, 그 뒤 name = NULL 로 풀어줌 (API 가 캐릭터 생성 전에 정리)

ALTER TABLE `character`
    DROP CHECK ck_character_slot,
    MODIFY slot TINYINT NULL COMMENT '0~2. 삭제된 캐릭터는 NULL',
    MODIFY name VARCHAR(16) NULL COMMENT '삭제 후 7일 지나면 NULL (이름 재사용 허용)',
    ADD CONSTRAINT ck_character_slot CHECK (slot IS NULL OR slot BETWEEN 0 AND 2),
    ADD CONSTRAINT ck_character_deleted CHECK ((deleted_at IS NULL AND slot IS NOT NULL AND name IS NOT NULL) OR deleted_at IS NOT NULL);
