# Claude 에디터 브리지 (Unity 자동 조작)

열린 Unity 에디터를 파일로 조작한다. Claude(또는 사람)가 명령 파일을 넣으면, 에디터 안의 `ClaudeBridge` 가 실행하고 결과를 남긴다.
Unity 를 켜 둔 채로 쓴다. 외부 패키지는 쓰지 않는다.

- 에디터 쪽: `client/GhostXClient/Assets/_Project/Editor/Automation/ClaudeBridge.cs` (별도 어셈블리 `GhostX.Automation.Editor`, 게임 코드를 참조하지 않음 → 게임 코드가 깨져도 브리지는 살아 있음)
- 자동 시나리오: `client/GhostXClient/Assets/_Project/Scripts/Dev/AutoPlay/AutoPlayDriver.cs` (에디터·개발 빌드 전용)
- 게임 코드 훅(에디터·개발 빌드 전용): `TownController.Dev.cs`, `LocalPlayer.DevInputOverride`, `NetPump.DevTap`
- 작업 폴더: `client/GhostXClient/Automation/` (gitignore)

| 경로 | 내용 |
|---|---|
| `Automation/inbox/*.json` | 명령 (이름 순서대로 하나씩 실행) |
| `Automation/outbox/<id>.json` | 결과 (`status` ok/error, `message`, `seconds`, `data`, `shot`, `errors`) |
| `Automation/outbox/shots/` | 스크린샷 |
| `Automation/done/` | 처리한 명령 |
| `Automation/logs/editor.log` | 에디터·Play 로그 전부 (`[Error]`·`[Warning]`·`[Log]`, 오류는 스택 첫 줄 포함) |
| `Automation/logs/compile.json` | 마지막 컴파일 결과 (오류 파일:줄·메시지) |
| `Automation/heartbeat.json` | 1초마다 상태 (Play·컴파일 중·진행 중 명령) |
| `Automation/state.json` | 진행 중 명령 (도메인 리로드·Play 진입을 넘어 이어감) |
| `Automation/config.json` | 자동 시나리오용 테스트 계정 (로컬 전용, 커밋 금지) |

## 헬퍼 `uc.ps1`

```powershell
# 리포 루트(03.Dev/ghostx)에서
powershell -NoProfile -ExecutionPolicy Bypass -File tools/unity/uc.ps1 <명령> [인자] [인자2]
```

### 기본 흐름: `apply` (코드·데이터를 고친 뒤 이것 하나)

```powershell
uc.ps1 apply                                   # Refresh → 컴파일 → Boot 씬 Play
uc.ps1 apply "GhostX/Client/씬 만들기"           # … 컴파일 → 메뉴 → Play
uc.ps1 apply "GhostX/Client/몹 모델 반입;GhostX/Client/씬 만들기"   # 메뉴 여러 개는 ; 로
uc.ps1 apply -NoPlay                           # Play 하지 않고 적용만
```

1. 이미 Play 중이면 먼저 멈춘다.
2. `AssetDatabase.Refresh` → 컴파일이 끝날 때까지 기다린다.
3. **컴파일 오류가 있으면 여기서 멈추고** 오류 목록(파일:줄, 메시지)을 결과로 돌려준다. Play 하지 않는다.
4. 메뉴를 차례로 실행한다 (메뉴 뒤에 다시 컴파일되면 오류도 다시 확인).
5. **Boot 씬부터 Play 하고 켜 둔 채로 끝낸다.** 자동으로 멈추지 않는다 (사용자가 이어서 직접 플레이).
   - 열려 있는 씬은 바꾸지 않는다 (`playModeStartScene` 만 Boot 로, Play 가 끝나면 원래대로).
6. 결과에 이번 명령 이후 로그의 오류 줄을 붙인다.

### 그 밖의 명령

| 명령 | 하는 일 |
|---|---|
| `status` | Play·컴파일 중·컴파일 실패·마지막 컴파일 오류 수·열린 씬 |
| `refresh` | Refresh + 컴파일 대기 (오류면 목록) |
| `menu "<메뉴 경로>"` | 메뉴 하나 실행 (예: `"GhostX/Map/마을 조립"`) |
| `play [씬 경로\|current]` | Play (기본 Boot 씬부터). 이미 Play 중이면 그대로 |
| `stop` | Play 멈춤 — **자동 흐름에서는 쓰지 않는다** |
| `shot` | 스크린샷. Play 중이면 Game 화면, 아니면 메인 카메라를 1280×720 으로 |
| `log [errors] [줄수]` | `editor.log` 끝부분 (errors 면 오류 줄만) |
| `clear` | `editor.log` 비우기 |
| `test <시나리오>` | Play 중 자동 시나리오 (아래) |
| `wait <초>` | 기다리기 |
| `open "<씬>" [save\|discard]` | 씬 열기 (저장 안 한 변경이 있으면 save/discard 를 꼭 줌) |

옵션: `-Timeout <초>`, `-Raw` (결과 JSON 그대로), `-Num <값>`.
종료 코드: 0 성공, 1 명령 실패(컴파일 오류 등), 2 브리지 없음, 3 시간 초과.

## 자동 시나리오 `test`

Play 중일 때만. 사람이 키를 누를 때와 같은 함수를 부르고, 서버 응답은 엿봐서 센다. 단계마다 스크린샷을 남긴다.

| 시나리오 | 하는 일 |
|---|---|
| `login` | 테스트 계정 로그인 → 캐릭터 목록 (없으면 하나 만듦) |
| `enterTown` | 로그인 → 첫 캐릭터로 접속 → 마을 도착 |
| `combat` | 합체 전 A 가 무반응인지 → Tab 합체 → A 8번 (주변에 몬스터가 있으면 걸어가서) |
| `dungeon` | 쇼핑타운 시티맵 출구까지 걸어감 → 던전 입장 → 몬스터 수 → 가까운 몬스터와 싸움 (내 타격·처치·몬스터가 나를 공격·EXP·BP) |
| `all` | enterTown → dungeon |

테스트 계정이 필요하다. 가입은 메일 인증이라 자동으로 못 한다. 한 번 손으로 가입한 계정을 넣어 둔다:

```json
// client/GhostXClient/Automation/config.json  (gitignore)
{ "email": "test@example.com", "password": "…", "charName": "", "gender": 0 }
```

또는 환경변수 `GX_TEST_EMAIL`, `GX_TEST_PASSWORD`. 서버(API 5000, GameServer 7777)가 떠 있어야 한다.

## 한계

- 메뉴가 확인 창(EditorUtility.DisplayDialog)을 띄우면 사람이 눌러야 끝난다.
- Unity 창이 뒤에 있으면 에디터가 느리게 돈다. 새 스크립트를 처음 넣었을 때는 Unity 창이 앞으로 와야 Refresh 가 시작된다 (`apply` 는 직접 Refresh 하므로 상관없음).
- Play 중 손맛·그래픽 느낌은 스크린샷으로만 본다. 키 입력은 시나리오의 정해진 동작뿐이다.

## 개발 계정 (2026-11-25)

- `client/GhostXClient/Automation/config.json` 에 개발 계정 `{"email":"…","password":"…"}` 이 들어 있다. git 에서 빠져 있다.
- 게임(BootUI)과 `test login` 시나리오가 같은 경로(`LaunchAuth`)로 이 계정에 로그인한다. 게임 안에 로그인 창은 없다.
