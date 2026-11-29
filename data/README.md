# data

정적 데이터 원본 (설계 06 §2-1). 서버와 클라가 `GhostX.Shared.Data.GameData` 로더로 같은 파일을 읽는다.
원작 데이터 파생물이 들어올 수 있어 리포는 비공개 유지.

| 파일 | 내용 |
|------|------|
| `player.csv` | 플레이어 공통 기본 스탯(base + per_lv × (레벨-1)), 회복, 공통 시작 아이템. **직업 없음** — 남녀 동일 |
| `families.csv` | 요괴병기 계열 5종(세검·이도·대검·탑승·너클): 공격·HP·방어·치명·이동 배율, 기본 공격 간격·사거리 |
| `exp.csv` | 레벨 → 다음 레벨 필요 EXP |
| `skills.csv` | 스킬 계수·고정값·MP·쿨타임·시전·범위 (플레이어·몬스터) |
| `items.csv` | 원작 아이템 전부(1차·2차) + 유지 행(물약·요괴병기·큐브·요혼…) — `tools/data/gen_items.py` 로 생성 (근거 `01.Rebuild/03.원작_동작_분석/24-몬스터_아이템_드롭_데이터.md`). 원작 종류·가격·레벨·출처·아이콘·attr 열 |
| `monsters.csv` | 원작 몬스터 전부(1차·2차) + 유지 1001~1004 — `tools/data/gen_monsters.py` 로 생성. 스탯·보상(경험치·골드·**BP** `bp_min`~`bp_max`)·리스폰·크기·출처 (원작에 없는 스탯은 FIX-5 기준 추정, note 열) |
| `drops.csv` | 몬스터별 드롭 그룹 (그룹 확률 1회 → 가중치로 1개, 개수 count~count_max) — `tools/data/gen_drops.py` 로 생성 (한국판 서버 드롭 · 중국판 세트 + 규칙 · 획득 루트 결정) |
| `monster_attacks.csv` | 몬스터 모델별 공격 동작 (원작 sap) — `tools/data/gen_monster_attacks.py` 로 생성 |
| `maps.csv` | 마을·던전, 입장·부활 위치 |
| `spawns.csv` | 맵별 몬스터 배치 구역 |
| `map_routes.csv` | 원작 맵 출구 표지(이름·위치) — `tools/maps/export_map_routes.py` 로 생성, 클라 표시 전용 (dataVersion 해시 밖, 서버 안 읽음) |
| `arm_assets.csv` | 요괴병기 에셋 매핑 (리메이크 ID → 출처 → 원작 ID → 모델·부착·초상) — `tools/data/gen_arm_assets.py` 로 생성, 검사 `tools/data/check_arm_assets.py`, 클라 표시 전용 (dataVersion 해시 밖) |
| `arm_dogam.csv` | J 요괴병기 도감 창 「얻는 법」 (QA-27) — 도감 data.js remake.detail, 1차 101종. `tools/data/gen_arm_dogam.py` 로 생성, 클라 표시 전용 (dataVersion 해시 밖) |
| `skill_assets.csv` | 스킬 아이콘 에셋 매핑 (리메이크 ID → 출처 → 원작 ID → 아이콘 시트·칸, 56×50·시트당 20줄) — `tools/data/gen_skill_assets.py` 로 생성, 검사 `tools/data/check_arm_assets.py`, 클라 표시 전용 (dataVersion 해시 밖) |
| `cubes.csv` | 큐브 (원작 list_cube.xml): 채울 요혼 양·결과 후보 5칸·원작 출처·아이콘 칸 — 검사 `tools/data/check_cube_assets.py` |
| `weapon_levels.csv` | 요괴병기 레벨·성장: 얻었을 때 레벨(원작 list_arm level)·힘기체속인 stat/statplus·진화(표만)·정보창 코드·타입 — `tools/data/gen_weapon_levels.py` 로 생성 (근거 `01.Rebuild/03.원작_동작_분석/16-요괴병기_경험치_레벨.md`) |
| `weapon_exp.csv` | 요괴병기 레벨 L → L+1 필요 경험치 (1~51, 최고 52). 원작 표는 서버 자료라 없음 → 캐릭터 exp.csv 와 같은 식 (추정) — 같은 스크립트가 생성 |
| `souls.csv` | 요혼 1개가 큐브에 넣는 양 (원작 번호 − 130000000)·원작 출처·아이콘 칸 |
| `arm_create.csv` | 요괴병기 생성 (원작 list_arm level·item·itemcnt·comment, GX-Seed) — `tools/data/gen_arm_menu.py` 로 생성 (근거 `01.Rebuild/03.원작_동작_분석/18-요괴병기_메뉴.md`) |
| `arm_combine.csv` | 요괴병기 합성 조합 (도감 확정 조합표, 같은 재료 결과가 여럿이면 무기 90 : 탑승 10) — 같은 스크립트 |
| `arm_items.csv` | 생성 재료·GX-Seed 아이템 (이름·묶음·아이콘 = master item.csv) — 같은 스크립트. items.csv 와 같은 아이템 표로 합쳐 읽음 |
| `skill_trees.csv` | 요괴병기 스킬 트리 칸 (원작 petskilltree.xml: 스킬·선행 스킬·요괴병기 레벨·소모 포인트·선행 캐릭터 스킬) — `tools/data/gen_skill_tree.py` 로 생성 (근거 `01.Rebuild/03.원작_동작_분석/21-요괴병기_스킬트리.md`) |
| `weapon_skill_trees.csv` | 요괴병기 스킬 칸 1~8 → 트리 (원작 petskillslot.xml, visible) — 같은 스크립트 |
| `skills_tree.csv` | 스킬 트리로만 얻는 2Lv·3Lv·갈래 스킬 (skills.csv 와 같은 열, 함께 읽음) — 같은 스크립트 |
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
