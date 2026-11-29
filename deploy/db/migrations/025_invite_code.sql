-- 025 — 초대 코드 가입 (2026-11-29 BOARD — 사용자 결정 · 전시 피드백 W10: 링크를 아는 아무나가 아니라 친구만 가입)
--  - invite_code: 코드 하나를 여러 명이 씀 (max_uses 까지). expires_at NULL = 기한 없음. disabled 1 = 막음 (tools/admin/invite_code.ps1 -Disable)
--  - API /auth/email-code 가 메일 보내기 전에 검사(사용 안 함), /auth/register 가 트랜잭션 안에서 FOR UPDATE 로 검사 → used_count +1 → account.invite_code 기록
--  - 코드 만들기 = 사용자가 DB 에 직접 INSERT (사용자 결정 — 스크립트 없음, 나중에 관리자 웹에 붙임). 시드 없음
--    예: INSERT INTO invite_code (code, max_uses, expires_at, note) VALUES ('GX-FRND-2026', 10, NULL, '친구들');
--    막기: UPDATE invite_code SET disabled = 1 WHERE code = 'GX-FRND-2026';
--  - 이미 가입한 계정은 그대로 (account.invite_code NULL = 초대 코드 전에 가입)
CREATE TABLE invite_code (
    code            VARCHAR(32)  NOT NULL COMMENT '대문자로 넣을 것 (API 가 입력을 대문자로 바꿔 찾음, 콜레이션 ci 라 대소문자 무관)',
    max_uses        INT          NOT NULL COMMENT '가입에 쓸 수 있는 횟수',
    used_count      INT          NOT NULL DEFAULT 0,
    expires_at      DATETIME     NULL COMMENT 'NULL = 기한 없음',
    disabled        TINYINT      NOT NULL DEFAULT 0 COMMENT '1 = 막음 (그 코드로 더 가입 못 함)',
    note            VARCHAR(100) NOT NULL DEFAULT '' COMMENT '누구에게 줬는지 메모',
    created_at      DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    PRIMARY KEY (code),
    CONSTRAINT ck_invite_code_uses CHECK (max_uses >= 1 AND used_count >= 0)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci
  COMMENT='가입 초대 코드 (025)';

ALTER TABLE account
    ADD COLUMN invite_code VARCHAR(32) NULL COMMENT '가입 때 쓴 초대 코드 (025, NULL = 초대 코드 전 가입)',
    ADD KEY ix_account_invite_code (invite_code),
    ADD CONSTRAINT fk_account_invite_code FOREIGN KEY (invite_code) REFERENCES invite_code (code);
