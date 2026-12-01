-- 031 — 런처 「공지사항」 · 피드백 분류 QA / 정보공유 (2026-12-01 사용자 피드백 #40 · #42)
--  - notice: 관리자 웹(admin-web /notices)이 작성 · 수정 · 숨김 · 삭제, 런처는 로그인 회원이 게시(visible = 1) 글만 읽음 (API /notices)
--    작성자 = admin_account.login_id (런처에는 "관리자 ○○"). 고정(pinned = 1) 글은 목록 맨 위. 삭제 = 물리 삭제
--    길이: 제목 100자 · 본문 8000자 (관리자 서버가 먼저 거절)
--  - feedback_post.category: 0 QA (지금까지의 피드백 게시판 그대로) · 1 정보공유 (회원끼리 정보 공유). 기존 글은 전부 0 QA
--    처리 상태(028 status)는 QA 에만 의미 — 런처는 정보공유 글에 상태 칩을 숨기고, 관리자 서버는 정보공유 글 상태 변경을 거절
CREATE TABLE notice (
    notice_id       BIGINT       NOT NULL AUTO_INCREMENT,
    title           VARCHAR(100) NOT NULL,
    body            TEXT         NOT NULL,
    pinned          TINYINT      NOT NULL DEFAULT 0 COMMENT '1 = 목록 맨 위 고정',
    visible         TINYINT      NOT NULL DEFAULT 1 COMMENT '1 게시 · 0 숨김 (런처에 안 보임)',
    admin_login     VARCHAR(32)  NOT NULL COMMENT '작성한 관리자 admin_account.login_id',
    updated_admin   VARCHAR(32)  NULL COMMENT '마지막으로 고친 관리자 (NULL = 고친 적 없음)',
    created_at      DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at      DATETIME     NULL COMMENT '수정한 때 (NULL = 수정 안 함)',
    PRIMARY KEY (notice_id),
    KEY ix_notice_list (visible, pinned, notice_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci
  COMMENT='런처 공지사항 (031, 관리자 웹 작성)';

ALTER TABLE feedback_post
    ADD COLUMN category TINYINT NOT NULL DEFAULT 0 COMMENT '분류 0 QA · 1 정보공유 (031)',
    ADD KEY ix_feedback_post_category (category, post_id);
