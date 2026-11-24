# data

정적 데이터 원본 (설계 06 §2-1). 서버와 클라가 `GhostX.Shared.Data.GameData` 로더로 같은 파일을 읽는다.
원작 데이터 파생물이 들어올 수 있어 리포는 비공개 유지.

| 파일 | 내용 |
|------|------|
| `player.csv` | 플레이어 공통 기본 스탯(base + per_lv × (레벨-1)), 회복, 공통 시작 아이템. **직업 없음** — 남녀 동일 |
| `families.csv` | 요괴병기 계열 5종(세검·이도·대검·탑승·너클): 공격·HP·방어·치명·이동 배율, 기본 공격 간격·사거리, 시작 무기 |
| `exp.csv` | 레벨 → 다음 레벨 필요 EXP |
| `skills.csv` | 스킬 계수·고정값·MP·쿨타임·시전·범위 (플레이어·몬스터) |
| `items.csv` | 소비·장비·재료 |
| `monsters.csv` | 몬스터 스탯·보상·리스폰·패턴 스킬·임시 외형 |
| `drops.csv` | 몬스터별 드롭 그룹 (그룹 확률 1회 → 가중치로 1개) |
| `maps.csv` | 마을·던전, 입장·부활 위치 |
| `spawns.csv` | 맵별 몬스터 배치 구역 |
| `render_profile.json` | 렌더 프로파일 (L1 룩뎁, 별도) |

- 현재 값은 **MVP 수치 초안** (설계 06 §6). 원작 XML → CSV 변환은 나중(★).
- 맵 좌표·스폰 위치는 임시 — L2 맵 조립 때 교체.
- 형식: UTF-8, 첫 줄 헤더, `#` 줄은 주석, 쉼표 구분(칸 안 쉼표는 큰따옴표). 열은 이름으로 찾으므로 순서 무관.

## 검증

```powershell
dotnet run --project server/src/GhostX.DataTool -- validate   # 형식·참조·범위 검사, dataVersion 출력
dotnet run --project server/src/GhostX.DataTool -- hash       # dataVersion 만
```

- `dataVersion` = 파일 내용 SHA-256 (줄바꿈 LF 로 맞춤). 서버·클라 값이 다르면 접속 거부.
- `GhostX.Shared` 빌드 시 `*.csv` 가 `client/GhostXClient/Assets/StreamingAssets/data/` 로 자동 복사됨 (gitignore).
- 테스트 `GameDataTests` 가 설계 §6 값(Lv10 스탯, 계열 5종·기본 공격 효율, 누적 EXP 9,740, 던전 1 배치·EXP 1,755, 드롭 비율)을 확인한다.
