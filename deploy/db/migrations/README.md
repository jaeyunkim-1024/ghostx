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
| `026_potion_to_original_food.sql` | QA-43(원작 우선): 리메이크 물약 2001 · 2002 폐기 → 원작 삼각김밥 100010001 · 소다수 100020001. 가방 · 창고는 원작 칸 먼저 20 씩 다시 채우고(남은 옛 칸 지움) 모자라면 빈 칸, 빈 칸도 없으면 남는 개수를 쪽지(31일)로. 쪽지 첨부 · 마켓 · 퀵슬롯(kind 2) · item_log 도 원작 번호로 |
| `028_feedback_status.sql` | 피드백 처리 상태(관리자 메뉴 「피드백」): feedback_post.status(0 요청 · 1 진행 중 · 2 처리 완료 · 3 거절) · status_updated_at · status_admin, feedback_comment 관리자 댓글(account_id NULL · admin_login) — 거절 사유 자동 댓글 |
| `029_soma_option_to_cloth.sql` | 피드백 16: 옷에 박은 소마의 등급 · 노란 옵션(character_item_option)을 옷 줄로 — 그 전에 결합해 소마 줄만 남은 것을 결합 기록(item_log 61)으로 찾아 옮기고 주인 없는 소마 줄은 지움. 이후는 게임 서버가 결합 · 분리 때 옮김 |
| `030_exp_k25.sql` | 피드백 19(사용자 결정 11-30): 경험치 배수 k 15 → 25 — character.exp(레벨 안 값) × 25/15 내림, 레벨 · 레벨 안 진행 비율 유지 (exp.csv · monsters.csv exp 도 같은 배율로 재생성) |
| `031_notice_feedback_category.sql` | 런처 「공지사항」(#40): notice(제목 · 본문 · pinned 고정 · visible 게시/숨김 · admin_login 작성 관리자 · updated_admin · 작성/수정 시각) — 관리자 웹 작성, API `/notices`. 피드백 분류(#42): feedback_post.category 0 QA · 1 정보공유(기존 글 전부 0) |
| `032_arm_dogam_backfill.sql` | 이슈 #9(피드백 #51, 사용자 지정 12-02): 얻은 요괴병기 도감 자동 등록의 기존 캐릭터 보정 1회 — 가진 요괴병기(가방 · 장비 · 창고, 임시 시작 10001 제외) + 과거 진화 기록(item_log reason 10 +1) → character_arm_dogam INSERT IGNORE. 이후는 게임 서버가 지급 때 등록 |
| `033_jewel_equip.sql` | GitHub #17(게시판 #55, 사용자 지정 12-02): 증폭옥 요괴병기 슬롯 장착 — character_item.jewel_used(내구도 쓴 횟수, 기존 0 = 새것). 장착한 증폭옥 = container 4 · slot 0~2 (G 창 PETEQUIP1~3) |
| `034_arm_bank_slots_8.sql` | 사용자 확정 12-03 「프리서버라 요괴병기 칸 다 품」: character.arm_bank_slots 기본값 2 → 8 (새 캐릭터도 처음부터 8칸, 원작 처음 2) + 8 보다 작은 줄 8 로 (운영 DB 기존 캐릭터는 이미 8). 창고 NPC 확장은 늘 s_01557 |
| `035_player_resume_state.sql` | 사용자 요청 12-03 접속 이어하기: player_resume_state(char_id PK · state JSON · saved_at UTC · server_version · reason) — 배포 종료(server_command SHUTDOWN_NOTICE) · 서버 정상 종료 때 게임 서버가 미션 진행 · 시간 제한 퀘스트 남은 시간 · 입장권 문 · 요괴병기 버프를 쓰고, 새 서버가 시작 때 읽어 다시 세움 · 접속 때 붙이고 지움(1회용, 24시간 넘으면 버림). 설계 01.Rebuild/00.설계/운영_배포안내_이어하기.md |
| `036_exp_curve_b.sql` | B안 경험치 곡선(사용자 결정 12-04 착수): ① Lv13+ character.exp × L/12 내림(새 exp.csv 곡선 — 레벨 · 레벨 안 비율 유지) ② 운영값 exp.mult 줄 지움(0.475 → csv 기본 1.0, live_override_log 기록) ③ 앞선 세 캐릭터(백수의왕사자 31 · 밤새서배포함 15 · 모더니아 13) server_command `CHAR_LEVEL_ADJUST` — 게임 서버가 Shared LevelAdjustRules 로 레벨 · 경험치 + 넘친 스탯 · 스킬트리 초기화(초기화 남은 횟수 유지). 새 data(exp.csv · monsters.csv · tuning)와 같은 릴리스로만 |
| `037_feedback_image.sql` | 피드백 게시판 사진 첨부 + 인게임 리포트 스크린샷(사용자 요청 12-04): feedback_image(post_id · mime · size_bytes · data MEDIUMBLOB) — 글당 4장 · 한 장 3MB · PNG/JPEG/GIF(앞 바이트 판정)는 API 가 검사, 글 삭제 = CASCADE. API `/feedback/form` · `/feedback/{id}/images` · `/feedback/images/{iid}`, 관리자 웹은 읽기만 |
| `039_weapon_exp_same_as_char.sql` | 요괴병기 경험치 = 캐릭터와 같은 양 · 같은 표(사용자 결정 12-05): ① 모든 요괴병기 arm_exp × 새 필요량(exp.csv) ÷ 예전(50 × L^1.8) 내림(레벨 · 레벨 안 비율 유지) ② 백수의왕사자 · 모더니아 · 밤새서배포함 server_command `CHAR_ARM_LEVEL_ADJUST`(12-05 운영 DB 직접 적용분 재확인 — Shared WeaponLevelAdjustRules). 새 data(weapon_exp.csv)와 같은 릴리스로만 |
| `027_character_scene.sql` | QA-40: 캐릭터가 이미 본 이벤트 장면 character_scene(char_id · scene_id · seen_at) — 원작 서버가 보내던 장면(맵 첫 입장 트리거)을 캐릭터마다 한 번만 |
