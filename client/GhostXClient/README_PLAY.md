# 클라 실행·확인 순서

밤사이 작업(W7~W10 클라, L2 마을)은 Unity DLL 을 붙인 따로 빌드로만 확인했다. Unity 에디터에서 아래 순서로 처음 확인한다.

## 1. 준비 (리포 루트, PowerShell)

```powershell
docker compose -f deploy/docker-compose.yml up -d      # MySQL·Redis
dotnet build server/src/GhostX.Shared                  # 최신 Shared DLL·data csv 를 Unity 로 복사 (프로토콜 버전 맞추기)
```

## 2. Unity 에디터

1. Unity 창을 클릭 → 컴파일이 끝날 때까지 기다리고 **Console 에 빨간 오류가 없는지** 확인
2. 메뉴를 차례로 (원작 에셋을 `02.Content` 에서 리포 밖 폴더로 가져옴 — 한 번만 하면 됨)

| 순서 | 메뉴 | 하는 일 |
|---|---|---|
| 1 | `GhostX → Lookdev → 샘플 모델 반입·배치` | 남·여 캐릭터 모델 (없으면 캐릭터가 캡슐) |
| 2 | `GhostX → Client → 몹 모델 반입` | 몬스터 4종 (없으면 캡슐) |
| 3 | `GhostX → Client → 무기 모델 반입` | 계열별 손에 드는 무기 6개 (없으면 맨손) |
| 4 | `GhostX → Map → 마을 조립 (쇼핑타운 120)` | 원작 시작 마을 (없으면 임시 평지) |
| 5 | `GhostX → Client → 씬 만들기` | Boot·Town·Dungeon 씬 + Build Settings. **1~4 를 한 뒤에 다시 실행**해야 연결됨 |

아이템 아이콘 반입 메뉴는 없다 — 원작 아이콘 묶음(`raw/interface/icon_item_*.png`)과 아이템 번호의 대응을 찾지 못해 종류별 색 칸 + 글자로 그린다.

## 3. 서버 (터미널마다 `. deploy/dev-env.ps1` 먼저)

```powershell
dotnet run --project server/src/GhostX.Api          # 가입·로그인·캐릭터 (127.0.0.1:5000)
dotnet run --project server/src/GhostX.GameServer   # 게임 서버 (7777)
# (선택) 관리자: cd admin-server; .\gradlew.bat bootRun   /   cd admin-web; npm run dev
```

## 4. Play

1. `Assets/_Project/Scenes/Boot.unity` 를 열고 Play
2. 가입(메일로 온 6자리 코드) 또는 로그인 → 캐릭터 만들기(성별·요괴병기 계열) → 입장
3. 두 명이 서로 보이는지는 두 번째 클라가 필요: `File → Build Profiles` 에서 Windows 빌드 → 만든 exe 를 띄워 다른 계정으로 접속

## 조작

| 키·마우스 | 동작 |
|---|---|
| W A S D (방향키) | 이동 (카메라 기준) |
| 왼쪽 클릭 | 대상 선택 (몬스터면 자동 기본 공격) · 바닥 아이템이면 줍기 |
| 1 / 2 / 3 | 기본 공격 / 강타 / 회전베기 |
| 4 ~ 7 | 아이템 퀵바 (물약) |
| Z | 가장 가까운 바닥 아이템 줍기 |
| I | 가방 (더블클릭 = 사용·장착, 오른쪽 클릭 = 메뉴: 퀵슬롯 등록·버리기, 장비 칸 더블클릭 = 해제) |
| Enter | 채팅 (`/p` 파티, `/a` 전체) |
| Esc | 대상 선택 해제 · 가방 닫기 |
| 오른쪽 위 버튼 | 던전 입장(마을: 던전 포털 근처에서만 켜짐) / 던전 나가기 |

원작 단축키 정의는 찾지 못해 위 키 배치는 임시다. 아이템 퀵바 4칸은 원작 `quick.xml`(아이템 칸 4개, 개수 표시, 화면 아래 가운데)을 따랐다.

## 알아 둘 것

- 마을 = 원작 120 쇼핑타운. 이동 판정은 서버와 같은 공용 `WalkArea` (원작 rangelist + keepoutlist).
- 던전 1(101)은 원작 던전 조립 전이라 임시 바닥.
- 무기 모습은 계열마다 대표 원작 무기 하나 (MVP 무기 아이템이 원작 무기와 1:1 이 아님). 탑승 계열은 탈것을 캐릭터 원점에 두기만 하고 올라타는 모션은 아직 없음.
