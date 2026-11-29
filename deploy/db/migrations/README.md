# migrations

DB 스키마 마이그레이션 SQL (설계 06 §2-4). 이 폴더 한 곳에서만 관리한다 (관리자 서버 Spring 은 Flyway 를 쓰지 않음).

- 파일 이름: `NNN_설명.sql` (예: `001_init.sql`, `002_add_xxx.sql`). 번호 순으로 적용.
- `GhostX.Server.Core` 빌드 때 어셈블리에 들어가고(`GhostX.Migrations.<파일명>`), API·게임 서버가 시작할 때 DbUp 으로 적용한다.
  적용 기록은 DB 의 `schemaversions` 테이블. 두 서버가 동시에 떠도 MySQL `GET_LOCK` 으로 한쪽만 적용.
- **이미 적용한 파일은 고치지 않는다.** 바꿀 일은 새 번호 파일로.
- `character` 는 MySQL 예약어 → 쿼리에서 항상 `` `character` `` 로 감싼다.

## 로컬에서 적용

```powershell
docker compose -f deploy/docker-compose.yml up -d      # MySQL·Redis
. deploy/dev-env.ps1                                    # deploy/.env → ConnectionStrings__GhostX (앞의 점 필수)
dotnet run --project server/src/GhostX.Api -- --migrate # 적용만 하고 끝
dotnet run --project server/src/GhostX.Api              # 적용 후 API 실행 → http://127.0.0.1:5000/health
```

| 파일 | 내용 |
|------|------|
| `001_init.sql` | account, email_verification, character(직업 없음 · gender), character_item/skill/quickslot, item_log, admin_account, server_command, live_override |
| `002_character_soft_delete.sql` | 삭제된 캐릭터가 슬롯·이름을 막지 않게: slot·name NULL 허용(삭제 시 slot NULL, 이름은 7일 뒤 NULL) |
| `024_feedback_board.sql` | 런처 「피드백」 게시판(전시 피드백 W7): feedback_post · feedback_comment (작성자 account_id, 물리 삭제 · 글 삭제 시 댓글 CASCADE) — API `/feedback` |
| `025_invite_code.sql` | 초대 코드 가입(전시 피드백 W10): invite_code(code · max_uses · used_count · expires_at · disabled · note) + account.invite_code. 코드는 DB 에 직접 INSERT(시드 없음) |
