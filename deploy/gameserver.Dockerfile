# syntax=docker/dockerfile:1
# GhostX 게임 서버 (TCP 7777) 컨테이너 이미지 — 2026-11-26
#   빌드 컨텍스트 = 리포 루트 (docker-compose.yml 의 game 서비스가 context: .. 로 지정)
#   허용 목록은 gameserver.Dockerfile.dockerignore (server/ 와 deploy/db/migrations 만 들어감)
#   data/ (csv·maps json) 는 이미지에 넣지 않음 → 실행할 때 /data 로 바인드 마운트 (편집 후 컨테이너 재시작만 하면 됨)
#   비밀값(DB 비밀번호·JWT 키)은 이미지에 넣지 않음 → compose 가 deploy/.env(gitignore) 에서 환경변수로 넣음
#   global.json(SDK 10.0.404 고정)은 일부러 복사하지 않음 — 공식 SDK 이미지의 기능 대역과 달라 빌드가 막힘. 대상 프레임워크는 csproj 의 net10.0 그대로

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
# 1) 패키지 복원 (csproj 만 먼저 → 소스만 바뀌면 이 층은 캐시)
COPY server/Directory.Build.props server/
COPY server/src/GhostX.Shared/GhostX.Shared.csproj server/src/GhostX.Shared/
COPY server/src/GhostX.Server.Core/GhostX.Server.Core.csproj server/src/GhostX.Server.Core/
COPY server/src/GhostX.GameServer/GhostX.GameServer.csproj server/src/GhostX.GameServer/
RUN dotnet restore server/src/GhostX.GameServer/GhostX.GameServer.csproj
# 2) 소스 + 마이그레이션 SQL (Server.Core 가 ../../../deploy/db/migrations/*.sql 을 어셈블리에 넣음)
COPY server/src/GhostX.Shared/ server/src/GhostX.Shared/
COPY server/src/GhostX.Server.Core/ server/src/GhostX.Server.Core/
COPY server/src/GhostX.GameServer/ server/src/GhostX.GameServer/
COPY deploy/db/migrations/ deploy/db/migrations/
RUN dotnet publish server/src/GhostX.GameServer/GhostX.GameServer.csproj -c Release -o /out --no-restore -p:UseAppHost=false

# 런타임: ASP.NET 불필요(일반 호스트 + 소켓) → dotnet/runtime. Debian 기반이라 ICU(문화권)·tzdata(시간대)·bash(헬스체크) 포함
FROM mcr.microsoft.com/dotnet/runtime:10.0 AS final
# 호스트(Windows) 실행과 같게: 문화권 en-US(호스트 Get-Culture), 시간대 KST, 콘솔 UTF-8
ENV LANG=en_US.UTF-8 \
    TZ=Asia/Seoul \
    DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false \
    Data__Dir=/data \
    GameServer__Bind=0.0.0.0 \
    GameServer__Port=7777
WORKDIR /app
COPY --from=build /out .
# 루트 아님 (.NET 8+ 공식 이미지의 app 사용자, UID 1654)
USER $APP_UID
EXPOSE 7777
# exec 형식 → dotnet 이 PID 1 로 SIGTERM 을 직접 받음 (Ctrl+C 와 같은 정상 종료: 접속자 Kick → 남은 캐릭터 저장)
ENTRYPOINT ["dotnet", "GhostX.GameServer.dll"]
