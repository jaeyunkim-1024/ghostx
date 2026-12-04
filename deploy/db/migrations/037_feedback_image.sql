-- 037 — 피드백 게시판 사진 첨부 + 인게임 리포트 스크린샷 (사용자 요청 2026-12-04)
--  - 글 하나에 그림 최대 4장 · 한 장 3MB (API FeedbackEndpoints 가 먼저 거절). 형식은 파일 앞 바이트로 판정한 PNG · JPEG · GIF 만 (mime 열 = 판정 결과)
--  - 저장 = 이 표(MEDIUMBLOB) — 서버가 오라클 VM 한 대라 디스크 폴더 · 볼륨을 따로 두지 않고 DB 한 곳에 (글 삭제 = 그림도 CASCADE 로 같이 지움)
--  - 런처 글쓰기는 큰 그림을 올리기 전에 긴 변 1920px JPEG 로 줄이고, 인게임 리포트는 화면을 JPEG(긴 변 1920px)로 보냄 → 보통 한 장 수백 KB
--  - 보기 = 로그인한 회원 누구나 (글과 같음), 지우기 = 글 작성자만 · 관리자 웹은 읽기만
CREATE TABLE feedback_image (
    image_id        BIGINT       NOT NULL AUTO_INCREMENT,
    post_id         BIGINT       NOT NULL,
    mime            VARCHAR(20)  NOT NULL COMMENT 'image/png · image/jpeg · image/gif (파일 앞 바이트로 판정)',
    size_bytes      INT          NOT NULL,
    data            MEDIUMBLOB   NOT NULL,
    created_at      DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    PRIMARY KEY (image_id),
    KEY ix_feedback_image_post (post_id, image_id),
    CONSTRAINT fk_feedback_image_post FOREIGN KEY (post_id) REFERENCES feedback_post (post_id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci
  COMMENT='피드백 게시판 첨부 그림 (037, 글당 4장 · 3MB)';
