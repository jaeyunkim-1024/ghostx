-- 028 — 피드백 처리 상태 + 관리자 댓글 (2026-11-30 사용자 요청: 관리자 메뉴 「피드백」 · 런처 제목 옆 상태 칩)
--  - feedback_post.status: 0 요청 · 1 진행 중 · 2 처리 완료 · 3 거절. 기존 글은 전부 0 요청으로 시작
--  - 거절할 때 관리자가 입력한 사유는 그 관리자 이름(admin_account.login_id)으로 댓글을 자동으로 단다 → feedback_comment 에 관리자 댓글
--    (account_id NULL · admin_login 채움). 둘 중 정확히 하나만 채워야 함 (CHECK)
--  - 관리자 댓글은 런처에서 수정 · 삭제할 수 없음 (API 가 작성자 account_id 로 검사 → 관리자 댓글은 남의 것 403)
ALTER TABLE feedback_post
    ADD COLUMN status            TINYINT  NOT NULL DEFAULT 0 COMMENT '처리 상태 0 요청 · 1 진행 중 · 2 처리 완료 · 3 거절',
    ADD COLUMN status_updated_at DATETIME NULL COMMENT '상태를 바꾼 때 (NULL = 바꾼 적 없음)',
    ADD COLUMN status_admin      VARCHAR(32) NULL COMMENT '상태를 바꾼 관리자 admin_account.login_id',
    ADD KEY ix_feedback_post_status (status, post_id);

ALTER TABLE feedback_comment
    MODIFY COLUMN account_id BIGINT NULL COMMENT '작성자 회원 (관리자 댓글이면 NULL)',
    ADD COLUMN admin_login VARCHAR(32) NULL COMMENT '관리자 댓글이면 그 관리자 admin_account.login_id (028)',
    ADD CONSTRAINT ck_feedback_comment_author CHECK ((account_id IS NULL) <> (admin_login IS NULL));
