# GhostX Remake — 개발

> 비상업 리메이크 (친구 7명용 프리서버). 비밀값(.env · 키 · 계정 설정)은 커밋하지 않습니다.
> (2026-11-29 리포 첫 화면 README.md 를 전시 페이지로 바꾸면서 기존 개발용 내용을 이 문서로 옮김)

[← 처음으로 (README)](../README.md)

## 구조 (설계 06)

| 폴더 | 내용 |
|---|---|
| `server/` | .NET 10 솔루션 — Shared(netstandard2.1, MemoryPack) · Server.Core · Api · GameServer · DataTool · tests |
| `client/` | Unity 6.3 LTS 프로젝트 (`client/GhostXClient`, URP) |
| `data/` | DataTool이 뽑은 게임 데이터 CSV |
| `admin-server/` | 관리자 API (Spring Boot / Kotlin) |
| `admin-web/` | 관리자 화면 (Next.js) |
| `deploy/` | docker-compose (MySQL 8.4 + Redis 7), 배포 스크립트 |
| `docs/` | 개발 메모 · 전시 페이지 부속 문서(`docs/showcase/`) |
| `tools/` | 데이터 생성기 · 검사 도구 · 진행표 · 전시 페이지 생성기(`tools/site/gen_showcase.py`) |

## 빠른 시작

```powershell
# 서버 빌드·테스트
cd server
dotnet build
dotnet test

# DB·Redis = 오라클 클라우드 (2026-11-29~, 원본은 클라우드 VM)
cd ..
copy deploy\.env.example deploy\.env   # 비밀번호 수정 (계정 gx)
powershell -ExecutionPolicy Bypass -File deploy/db-tunnel.ps1   # SSH 터널 창 켜 둔 채 개발 → 127.0.0.1:3306 · 6379
# 로컬 mysql·redis 를 켜는 "docker compose up -d" 금지 (포트 충돌). 게임 서버 컨테이너는 deploy/game-rebuild.ps1 · game-start.ps1
```

## 전시 페이지 데이터 다시 만들기

전시 페이지 = 런처 창 왼쪽 대문 (UI 는 `launcher/GhostX.Launcher`), README = 런처 다운로드 페이지.

```powershell
# 1) 그림 (HTML/CSS 템플릿 tools/site/banner_src/ → 헤드리스 Chrome → docs/showcase/img/, 2배)
#    런처 대문 키 아트 · README 배너 · [런처 다운로드] 버튼 · 합성표/스토리 타일 · 문서 머리 그림
#    원작 재료(_art/, gitignore)는 처음 한 번 또는 --prep 때 만듦: 원작 로비 동영상 로고 · HUD 그림 (ffmpeg · Real-ESRGAN 필요)
python -I -X utf8 tools/site/render_banners.py                 # 전부
python -I -X utf8 tools/site/render_banners.py launcher_hero   # 일부만

# 2) 데이터 · 문서 · 아이콘: data/*.csv → launcher/GhostX.Launcher/Showcase/showcase.json · docs/showcase/합성표.md · 스토리.md · icons/*.png
#    (원작 아이콘 시트는 클라에 반입된 HUD 그림을 씀 — 없으면 먼저 python -I tools/ui/import_hud_assets.py)
python -I -X utf8 tools/site/gen_showcase.py
#    「실행 사양」 탭의 저장 공간 · 받기 크기는 build/dist(make_release 결과) 실측 — 새 배포 빌드 뒤 다시 돌리면 갱신
#    같이 갱신: 런처 전시 화면과 같은 로컬 HTML 미리보기 ../../01.Rebuild/00.설계/전시페이지_미리보기.html (브라우저로 열어 피드백)
#    전시 화면 색 = launcher/GhostX.Launcher/App.xaml 의 CS* 색 한 곳 (미리보기도 거기서 읽음). 화면 배치를 바꾸면
#    ShowcaseView.cs 와 tools/site/gen_showcase_preview.py 를 같이 고칠 것. 미리보기만 다시: python -I -X utf8 tools/site/gen_showcase_preview.py
#    탭 7개: 홈 · 요괴병기 도감(dogam) · 요괴병기 합성표 · 대략적인 스토리 · 재화 · 상점(currency · shops) · 실행 사양 · 피드백(로그인 회원 게시판 — API /feedback).
#    글자 크기 = 코드 숫자(기준값) × ShowcaseView.FontScale 1.25 (미리보기 FS 같은 값) — 크기를 바꿀 땐 배율 하나만 고치면 런처 · HTML 같이 바뀜
#    (App.xaml 의 전시용 스타일 NavTab · Chip · SBox · SArea · SLinkButton · SPrimary · SSecondary 는 배율 적용된 값을 직접 적음).
#    도감 · 상점 숫자는 data/*.csv(weapon_levels · weapon_skills · skills · arm_create/combine · drops · npc_shops · quest_rewards · missions · npc_exchanges · monsters) 와
#    서버 규칙 상수(CityZones.FlightFare · SocialRules)를 생성기가 읽음 — 손으로 적지 않음, 1차(phase 1 · 한국판 NPC)만.

# 3) 실행 아이콘 = 원작 고스트X 클라이언트 아이콘 (99.AS-IS Client 의 원작 exe 아이콘 리소스를 읽기만 함)
#    → launcher/Art/ghostx.ico (런처 exe · 창 · 바로가기 · 제거 항목) + client/.../Art/OriginalUI/AppIcon/*.png (Unity 배포 빌드 메뉴가 게임 exe 아이콘으로)
python -I -X utf8 tools/dist/gen_icon.py
```

## 이 PC 의 런처 · 게임에 반영 (원클릭 업데이트)

바탕화면 `GhostX 업데이트.bat` 더블클릭 = `tools/dist/local_update.ps1`: Unity Windows 배포 빌드(메뉴와 같은 함수 · 모델 반입 검사) → `make_release.ps1 -Source local` → 설치된 런처 무인 설치/업데이트(`--silent-install`, 바로가기 다시 만듦) → `--update-game` → 런처 실행.
Unity 에디터가 프로젝트를 열고 있으면 `client/GhostXClient/Logs/ExternalBuild/request.json` 으로 열린 에디터(`Editor/ExternalBuildRequest.cs`)가 빌드, 닫혀 있으면 batchmode. 서버(gx-game · API)는 건드리지 않음.

```powershell
powershell -ExecutionPolicy Bypass -File tools/dist/local_update.ps1                 # 기본: 빌드 → 패키징 → 업데이트 → 런처 실행
powershell -ExecutionPolicy Bypass -File tools/dist/local_update.ps1 -SkipBuild      # 지금 Build/Windows 로 패키징 · 업데이트만
powershell -ExecutionPolicy Bypass -File tools/dist/local_update.ps1 -Maps "11 12"   # 맵 일괄 조립 + 씬 만들기 뒤 빌드
powershell -ExecutionPolicy Bypass -File tools/dist/local_update.ps1 -Scenes         # 씬 만들기 뒤 빌드
# 로그: build/local_update/<시각>/ (local_update.log · unity_batch.log · make_release.log · launcher.log)
```

## 접속 주소 = 운영 서버 (2026-11-30~) · 로컬 서버로 개발할 때 덮어쓰기

클라(에디터 Play 포함) · 런처 기본 API = `https://129-225-183-134.sslip.io`(오라클 VM, 게임 TCP 는 API 입장 응답의 같은 호스트 :7777). 로컬 API(127.0.0.1:5000)로 개발할 때는 `client/GhostXClient/Automation/config.json` 에 `"apiBase": "http://127.0.0.1:5000"` 한 줄(에디터 · 개발 빌드, git 제외) 또는 환경변수 `GX_API_BASE` 또는 게임 실행 인자 `-api http://127.0.0.1:5000`, 런처는 exe 옆 `launcher.json` 의 `apiBase`.

DB: **개발도 운영 DB `ghostx` 직접 사용 (사용자 결정 11-30)** — 로컬 · 개발계 DB 없음(`dev-env.ps1` · 로컬 game 컨테이너 모두 클라우드 `ghostx`, 터널 경유). 테스트만 `ghostx_test*`.
관리자 대시보드: `https://admin.129-225-183-134.sslip.io` (터널 없이, 허용 IP 만 — 나머지 403). 집 IP 가 바뀌면 오라클 보안 목록 22번 소스 IP 를 고친 뒤 `deploy/deploy-server.ps1 -AdminIp auto` 한 번. 예비 통로 `deploy/admin-tunnel.ps1`.

## 서버 배포 · 릴리스 (3-3)

```powershell
powershell -ExecutionPolicy Bypass -File deploy/deploy-server.ps1 -Ref main      # 서버만 (VM 이 GitHub 커밋을 받아 빌드 · 교체 · 확인 · 실패 시 되돌림) — 자세히 deploy/README.md
powershell -ExecutionPolicy Bypass -File tools/dist/release.ps1 -Version 0.0.2-beta -Notes "바뀐 점"   # 게임 · 런처 GitHub 릴리스(SemVer, '-' 있으면 Pre-release) + 서버 배포
```

## 규칙

- 비밀값(.env, 키, 비밀번호)은 커밋하지 않는다.
- 아트·사운드 바이너리는 Git LFS로 올린다 (`.gitattributes`).
- `GhostX.Shared`는 C# 9 / netstandard2.1 유지 (Unity 호환). 빌드하면 `client/GhostXClient/Assets/Plugins/GhostX/`로 자동 복사된다.
