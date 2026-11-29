<!-- 전시 페이지 (사용자 2026-11-29: 전시 홈페이지 = 이 README).
     그림 = tools/site/render_banners.py (템플릿 tools/site/banner_src/) → docs/showcase/img/
     합성표 · 스토리 · 아이콘 = tools/site/gen_showcase.py → docs/showcase/ · 개발 문서는 docs/DEV.md -->

<p align="center">
  <picture>
    <source media="(max-width: 640px)" srcset="docs/showcase/img/hero_m.png">
    <img src="docs/showcase/img/hero.png" width="880" alt="고스트X 리메이크 — 요괴병기와 합체하라. Windows · Lv 1–49 · 미션 45 · 요괴병기 101">
  </picture>
</p>

<p align="center">
  <a href="../../releases/latest"><img src="docs/showcase/img/btn_download.png" width="300" alt="게임 다운로드 (GhostX_Setup.exe)"></a>
  <a href="docs/showcase/합성표.md"><img src="docs/showcase/img/btn_combine.png" width="270" alt="요괴병기 합성표"></a>
  <a href="docs/showcase/스토리.md"><img src="docs/showcase/img/btn_story.png" width="270" alt="대략적인 스토리"></a>
</p>

<p align="center"><sub>Windows 전용 · 친구 초대 비공개 서버 · 비상업 — 원작 그림과 데이터의 권리는 JoyCity 에 있습니다. 링크와 파일을 밖으로 퍼뜨리지 말아 주세요.</sub></p>

<br>

<picture>
  <source media="(max-width: 640px) and (prefers-color-scheme: dark)" srcset="docs/showcase/img/sec_about_m_dark.png">
  <source media="(max-width: 640px)" srcset="docs/showcase/img/sec_about_m_light.png">
  <source media="(prefers-color-scheme: dark)" srcset="docs/showcase/img/sec_about_dark.png">
  <img src="docs/showcase/img/sec_about_light.png" width="880" alt="01 게임 소개">
</picture>

<picture>
  <source media="(max-width: 640px) and (prefers-color-scheme: dark)" srcset="docs/showcase/img/features_m_dark.png">
  <source media="(max-width: 640px)" srcset="docs/showcase/img/features_m_light.png">
  <source media="(prefers-color-scheme: dark)" srcset="docs/showcase/img/features_dark.png">
  <img src="docs/showcase/img/features_light.png" width="880" alt="요괴병기 101종 · 원작 그대로의 손맛 · 미션 45개">
</picture>

옛 온라인 액션 게임 **고스트X** 를 Unity 로 다시 만든 친구들끼리의 서버입니다. 퀘스트 · 대사 · 조작 · 액션 타이밍 · 카메라는 **원작 그대로**, 그래픽만 새로 다듬었습니다. 직업은 없고, 장착한 요괴병기의 계열이 싸우는 방식을 정합니다.

<br>

<picture>
  <source media="(max-width: 640px) and (prefers-color-scheme: dark)" srcset="docs/showcase/img/sec_install_m_dark.png">
  <source media="(max-width: 640px)" srcset="docs/showcase/img/sec_install_m_light.png">
  <source media="(prefers-color-scheme: dark)" srcset="docs/showcase/img/sec_install_dark.png">
  <img src="docs/showcase/img/sec_install_light.png" width="880" alt="02 설치 · 실행">
</picture>

<picture>
  <source media="(max-width: 640px) and (prefers-color-scheme: dark)" srcset="docs/showcase/img/install_m_dark.png">
  <source media="(max-width: 640px)" srcset="docs/showcase/img/install_m_light.png">
  <source media="(prefers-color-scheme: dark)" srcset="docs/showcase/img/install_dark.png">
  <img src="docs/showcase/img/install_light.png" width="880" alt="01 받기 → 02 설치 → 03 런처 로그인 → 04 게임 시작">
</picture>

1. **[Releases](../../releases/latest)** 에서 `GhostX_Setup.exe` 를 받습니다 — [바로 받기](../../releases/latest/download/GhostX_Setup.exe). 비공개 리포라 **초대받은 GitHub 계정으로 로그인**해야 보입니다.
2. 설치하면 바탕화면에 **GhostX** 아이콘이 생깁니다. 지울 때는 Windows **설정 → 앱** 에서 제거합니다.
3. 아이콘을 누르면 **런처 창**이 뜹니다. 런처에서 **가입 → 로그인** (게임 안에는 로그인 화면이 없습니다).
4. **게임 시작**. 새 캐릭터는 X파크 튜토리얼부터 시작합니다.

> Windows 가 "PC 보호" 창을 띄우면 **추가 정보 → 실행** 을 누르세요. 서명하지 않은 개인 제작 프로그램이라 뜨는 안내입니다.

| 키 | 동작 |
|:---:|---|
| 방향키 | 이동 (8방향) |
| **S** | 점프 · 한 번 더 누르면 2단 점프 |
| **A** | 공격 |
| **Tab** | 요괴병기 합체 |
| **D** | 대화 · 출구 · 조사 |
| **M** | 미니맵 |
| **Esc** | 이벤트 장면 건너뛰기 |

<br>

<picture>
  <source media="(max-width: 640px) and (prefers-color-scheme: dark)" srcset="docs/showcase/img/sec_changes_m_dark.png">
  <source media="(max-width: 640px)" srcset="docs/showcase/img/sec_changes_m_light.png">
  <source media="(prefers-color-scheme: dark)" srcset="docs/showcase/img/sec_changes_dark.png">
  <img src="docs/showcase/img/sec_changes_light.png" width="880" alt="03 원작과 다른 점">
</picture>

<picture>
  <source media="(max-width: 640px) and (prefers-color-scheme: dark)" srcset="docs/showcase/img/changes_m_dark.png">
  <source media="(max-width: 640px)" srcset="docs/showcase/img/changes_m_light.png">
  <source media="(prefers-color-scheme: dark)" srcset="docs/showcase/img/changes_dark.png">
  <img src="docs/showcase/img/changes_light.png" width="880" alt="BP 는 사냥으로 · 결제 없음 · 부드러운 8방향 · D 로 대화 · 페이드 전환 · [메인스토리] · 가방 90칸 · 선명한 그래픽">
</picture>

리메이크에서 일부러 바꾼 것만 적었습니다. 여기 없는 것은 원작 그대로입니다. 화면 표기도 원작처럼 돈은 **원**, 기력은 **GP**.

<details>
<summary><b>바뀐 점 전체 보기</b></summary>

<br>

**운영 · 경제**

| 원작 | 리메이크 |
|---|---|
| PvP 대전으로 BP 를 모음 | **PvP 없음.** BP 는 몬스터 사냥으로 얻습니다. 몬스터마다 정해진 범위에서 랜덤, 보스는 더 많이. |
| 캐시(유료) 상점 | **결제 없음.** 원작 캐시 상점 물건(봉인 큐브 · 탈것 요괴병기 · 부활의 생령 등)은 BP 상점에서 BP 로. |
| 캐시로만 얻던 요괴병기 | 게임 안에서 얻는 길(합성 · 진화 · BP 상점 · 드롭 · 퀘스트)을 붙였습니다. |
| 가방 · 창고 확장 | 모든 캐릭터가 처음부터 가방 90칸 · 창고 90칸 (30칸 × 3쪽). |
| 치유 NPC 유료 | 치유 무료 (HP · GP 가득). |

**조작 · 화면**

| 원작 | 리메이크 |
|---|---|
| 4 · 8방향 딱딱한 이동 | 키보드 8방향 + 부드러운 회전 · 가속. 카메라는 원작 그대로, 패드는 지원하지 않습니다. |
| NPC 앞에 서면 자동으로 대화 | 근처에 가면 「D 대화한다」 안내 → **D** 를 눌러야 대화창과 얼굴 카메라가 열립니다. |
| 맵 이동 때 화면이 확 깜빡임 | 마을 · 필드 사이 이동은 천천히 어두워졌다가 새 맵 준비가 끝나면 밝아집니다. 던전 입장 · 귀환은 원작처럼 바로. |
| 퀘스트 목록에 줄기 구분 없음 | 이야기 줄기 퀘스트 · 미션 제목 앞에 **[메인스토리]** 표시. 이야기 내용은 원작 그대로. |
| 이벤트 장면 | 언제든 Esc 로 건너뛰기. |
| 고정된 창 · 작은 글자 | 창 위쪽을 끌어 옮길 수 있고, 창 · 글자를 조금 크게. 장비 창에 요괴병기 칸, 시티맵에 던전 바로가기 버튼. |
| 게임 안 로그인 화면 | 가입 · 로그인은 런처 창에서. |

**그래픽** — 동작은 원작, 그래픽은 개선. 원작 텍스처를 AI 로 업스케일(2 ~ 4배)하고 Unity(URP)로 선명한 외곽선 · 그림자를 입혔습니다. 원작의 진한 색감과 만화풍 명암은 그대로, 글꼴은 게임 전체 도현체.

**원작 숫자가 남아 있지 않아 새로 정한 것** — 원작 서버 값이라 클라이언트에 없던 숫자들입니다. 플레이하면서 조정합니다.
- 스탯 포인트: 새 캐릭터는 힘 · 기 · 체 · 속 · 인 모두 10, 처음 포인트 5, 레벨업마다 +5. 능력치 초기화는 처음 1번 + 10레벨마다 1번.
- 경험치 표 · 몬스터 능력치, 미션 점수 · 결과 경험치, 아이템 강화 · 증폭옥 확률, 요괴병기 패시브 발동 확률.

</details>

| 1차 · 지금 | 2차 · 업데이트 예정 |
|---|---|
| 원작 **한국판** 콘텐츠 전부 | 중국판 「고스트X 얼티밋」 에만 나온 콘텐츠를 **한국어로** |
| 미션 45 · 퀘스트 1,000여 개 · 요괴병기 101 · 맵 244 (섬 · 요괴왕의 탑 포함) | 사막도시 권역 2부 이야기 · 새 요괴병기 · 미궁 |
| Lv 1 ~ 49 | 레벨 상한 60 |

<sub>겹치는 내용은 한국판 값을 씁니다. 중국판 전용 칭호는 넣지 않습니다.</sub>

<br>

<picture>
  <source media="(max-width: 640px) and (prefers-color-scheme: dark)" srcset="docs/showcase/img/sec_guide_m_dark.png">
  <source media="(max-width: 640px)" srcset="docs/showcase/img/sec_guide_m_light.png">
  <source media="(prefers-color-scheme: dark)" srcset="docs/showcase/img/sec_guide_dark.png">
  <img src="docs/showcase/img/sec_guide_light.png" width="880" alt="04 합성표 · 스토리">
</picture>

<p align="center">
  <a href="docs/showcase/합성표.md"><img src="docs/showcase/img/guide_combine.png" width="430" alt="요괴병기 합성표 — 합성 45개 · 생성 101종"></a>
  <a href="docs/showcase/스토리.md"><img src="docs/showcase/img/guide_story.png" width="430" alt="대략적인 스토리 — 서울 · 빼마 · 히말라야"></a>
</p>

<br>

---

<p align="center"><sub>개발 문서(구조 · 빠른 시작 · 규칙) → <a href="docs/DEV.md">docs/DEV.md</a></sub></p>
