-- 024 — 런처 전시 페이지 「피드백」 게시판 (2026-11-29 BOARD — 전시 피드백 W7, 사용자 요구: 로그인한 회원이 피드백을 남김)
--  - 모든 회원이 모든 글 · 댓글을 봄, 수정 · 삭제는 작성자만 (API FeedbackEndpoints 가 account_id 로 검사 → 남의 것 403)
--  - 댓글만 (대댓글 없음). 삭제 = 물리 삭제, 글을 지우면 댓글도 같이 지움 (ON DELETE CASCADE)
--  - 작성자 표시 = account.name (읽을 때 JOIN — 이름이 바뀌면 지난 글도 새 이름)
--  - 길이: 제목 100자 · 본문 4000자 · 댓글 1000자 (API 가 먼저 거절, 열은 그 이상 담을 수 있게)
CREATE TABLE feedback_post (
    post_id         BIGINT       NOT NULL AUTO_INCREMENT,
    account_id      BIGINT       NOT NULL COMMENT '작성자',
    title           VARCHAR(100) NOT NULL,
    body            TEXT         NOT NULL,
    created_at      DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at      DATETIME     NULL COMMENT '수정한 때 (NULL = 수정 안 함)',
    PRIMARY KEY (post_id),
    KEY ix_feedback_post_account (account_id),
    CONSTRAINT fk_feedback_post_account FOREIGN KEY (account_id) REFERENCES account (account_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci
  COMMENT='런처 피드백 게시판 글 (024)';

CREATE TABLE feedback_comment (
    comment_id      BIGINT        NOT NULL AUTO_INCREMENT,
    post_id         BIGINT        NOT NULL,
    account_id      BIGINT        NOT NULL COMMENT '작성자',
    body            VARCHAR(1000) NOT NULL,
    created_at      DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at      DATETIME      NULL COMMENT '수정한 때 (NULL = 수정 안 함)',
    PRIMARY KEY (comment_id),
    KEY ix_feedback_comment_post (post_id, comment_id),
    KEY ix_feedback_comment_account (account_id),
    CONSTRAINT fk_feedback_comment_post FOREIGN KEY (post_id) REFERENCES feedback_post (post_id) ON DELETE CASCADE,
    CONSTRAINT fk_feedback_comment_account FOREIGN KEY (account_id) REFERENCES account (account_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci
  COMMENT='런처 피드백 게시판 댓글 (024, 대댓글 없음)';
