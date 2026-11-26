# admin-server

GhostX 관리자 서버 (설계 06 §4-8, W15). Kotlin 2.4 · Spring Boot 4.2 · JDK 21 · Gradle 9.9 (wrapper).

- **127.0.0.1:7900 에만** 뜬다. VM 에서는 내 PC 가 SSH 터널(`deploy/admin-tunnel.ps1`)로만 닿는다.
- 게임 서버와 직접 통신하지 않는다. `account`·`admin_account`·`live_override` 는 직접 쓰고,
  캐릭터 변경(이동·이름·아이템)과 킥·설정 재로드는 `server_command` 에 넣어 게임 서버가 처리한다 (§2-3).
- 스키마는 C# DbUp(`deploy/db/migrations`)이 관리 — 여기서는 만들지도 검사하지도 않음.
- 로그인: `admin_account` + BCrypt(work 11), 서버 세션 쿠키 `GXADMIN`.

## 실행 (로컬)

```powershell
. ..\deploy\dev-env.ps1      # SPRING_DATASOURCE_USERNAME/PASSWORD, GX_ADMIN_INITIAL_PASSWORD
.\gradlew.bat bootRun         # http://127.0.0.1:7900  (OpenAPI: /v3/api-docs)
.\gradlew.bat test            # ghostx_test_admin DB 필요 (001·002·005 적용됨 — 005 = character.bp)
.\gradlew.bat bootJar         # build/libs/admin-server-0.1.0.jar
```

첫 `admin` 계정: `admin_account` 가 비어 있고 `GX_ADMIN_INITIAL_PASSWORD`(10자 이상)가 있으면 기동 때 만든다.
로컬은 `deploy/.env` 에 `ADMIN_INITIAL_PASSWORD=...` 를 넣고 `dev-env.ps1` 을 다시 실행.

## API

| 경로 | 내용 |
|------|------|
| `POST /admin/auth/login` · `logout` · `GET me` · `POST password` | 관리자 로그인·비밀번호 변경 |
| `GET /admin/accounts?q=` · `GET /{id}` | 계정 검색(이메일/이름)·상세(캐릭터 포함) |
| `PATCH /admin/accounts/{id}` · `POST /{id}/password` | 이름 수정·비밀번호 재설정 |
| `POST /admin/accounts/{id}/disable` · `enable` · `kick` | 비활성화(접속 중이면 ACCOUNT_KICK)·해제·접속 끊기 |
| `GET /admin/characters?q=` · `GET /{id}` | 캐릭터 검색·상세(아이템) |
| `POST /admin/characters/{id}/move` · `rename` · `grant-item` | CHAR_MOVE / CHAR_RENAME / ITEM_GRANT 명령 |
| `GET /admin/commands?status=&charId=` | 명령 기록 |
| `GET/PUT/DELETE /admin/overrides/{key}` · `POST /reload` | 운영값 + SETTINGS_RELOAD |
| `GET /admin/meta` | data/*.csv 의 아이템·몬스터·맵 이름 |

명령 payload: `CHAR_MOVE {"mapId":1,"x"?,"z"?}`, `CHAR_RENAME {"name":"..."}`, `ITEM_GRANT {"itemId":2001,"count":5}`.
운영값 키: `drop.mult`, `drop.{몬스터}.g{그룹}`, `respawn.mult`, `respawn.{몬스터}`, `exp.mult`, `gold.mult` (임시 규칙 — 게임 서버 W14 와 맞출 것).
