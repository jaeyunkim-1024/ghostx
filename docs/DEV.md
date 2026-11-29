# GhostX Remake — 개발

> 비상업 리메이크 (친구 7명용 프리서버). 원작 에셋·데이터의 권리는 JoyCity 에 있습니다. 비밀값(.env · 키 · 계정 설정)은 커밋하지 않습니다.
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

# 3) 실행 아이콘 = 원작 고스트X 클라이언트 아이콘 (99.AS-IS Client 의 원작 exe 아이콘 리소스를 읽기만 함)
#    → launcher/Art/ghostx.ico (런처 exe · 창 · 바로가기 · 제거 항목) + client/.../Art/OriginalUI/AppIcon/*.png (Unity 배포 빌드 메뉴가 게임 exe 아이콘으로)
python -I -X utf8 tools/dist/gen_icon.py
```

## 규칙

- 비밀값(.env, 키, 비밀번호)은 커밋하지 않는다.
- 아트·사운드 바이너리는 Git LFS로 올린다 (`.gitattributes`).
- `GhostX.Shared`는 C# 9 / netstandard2.1 유지 (Unity 호환). 빌드하면 `client/GhostXClient/Assets/Plugins/GhostX/`로 자동 복사된다.
