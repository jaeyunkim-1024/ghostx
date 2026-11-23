# GhostX Remake

> 비공개·비상업 리메이크 (친구 7명용). 원작 에셋·데이터는 JoyCity 소유이며 이 리포는 **공개 금지**.

## 구조 (설계 06)

| 폴더 | 내용 |
|---|---|
| `server/` | .NET 10 솔루션 — Shared(netstandard2.1, MemoryPack) · Server.Core · Api · GameServer · DataTool · tests |
| `client/` | Unity 6.3 LTS 프로젝트 (`client/GhostXClient`, URP) |
| `data/` | DataTool이 뽑은 게임 데이터 CSV |
| `admin-server/` | 관리자 API (Spring Boot / Kotlin) |
| `admin-web/` | 관리자 화면 (Next.js) |
| `deploy/` | docker-compose (MySQL 8.4 + Redis 7), 배포 스크립트 |
| `docs/` | 개발 메모 |

## 빠른 시작

```powershell
# 서버 빌드·테스트
cd server
dotnet build
dotnet test

# 로컬 DB·Redis
cd ..\deploy
copy .env.example .env   # 비밀번호 수정
docker compose up -d
```

## 규칙

- 비밀값(.env, 키, 비밀번호)은 커밋하지 않는다.
- 아트·사운드 바이너리는 Git LFS로 올린다 (`.gitattributes`).
- `GhostX.Shared`는 C# 9 / netstandard2.1 유지 (Unity 호환). 빌드하면 `client/GhostXClient/Assets/Plugins/GhostX/`로 자동 복사된다.
