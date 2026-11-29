# syntax=docker/dockerfile:1
# GhostX 게임 API (가입 · 로그인 · 캐릭터 · 피드백, HTTP 127.0.0.1:5000) 컨테이너 이미지 — DEPLOY 2026-11-30
#   빌드 컨텍스트 = 리포 루트(또는 VM 의 /opt/ghostx/releases/<커밋>). 허용 목록 = api.Dockerfile.dockerignore
#   gameserver.Dockerfile 과 같은 방식: data/ 는 이미지에 넣지 않고 /data 로 읽기 전용 마운트, 비밀값은 실행 환경변수(/etc/ghostx/app.env)로만.
#   global.json(SDK 10.0.404 고정)은 일부러 복사하지 않음 — 공식 SDK 이미지의 기능 대역과 달라 빌드가 막힘(gameserver.Dockerfile 과 같은 이유)
#   arm64(오라클 A1) · amd64 둘 다 같은 파일로 빌드됨 (공식 이미지가 다중 아키텍처)

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
# 1) 패키지 복원 (csproj 만 먼저 → 소스만 바뀌면 이 층은 캐시)
COPY server/Directory.Build.props server/
COPY server/src/GhostX.Shared/GhostX.Shared.csproj server/src/GhostX.Shared/
COPY server/src/GhostX.Server.Core/GhostX.Server.Core.csproj server/src/GhostX.Server.Core/
COPY server/src/GhostX.Api/GhostX.Api.csproj server/src/GhostX.Api/
RUN dotnet restore server/src/GhostX.Api/GhostX.Api.csproj
# 2) 소스 + 마이그레이션 SQL (Server.Core 가 ../../../deploy/db/migrations/*.sql 을 어셈블리에 넣음 — API 도 시작할 때 DbUp 적용)
COPY server/src/GhostX.Shared/ server/src/GhostX.Shared/
COPY server/src/GhostX.Server.Core/ server/src/GhostX.Server.Core/
COPY server/src/GhostX.Api/ server/src/GhostX.Api/
COPY deploy/db/migrations/ deploy/db/migrations/
RUN dotnet publish server/src/GhostX.Api/GhostX.Api.csproj -c Release -o /out --no-restore -p:UseAppHost=false

# 런타임: ASP.NET Core (Debian 기반 — ICU 문화권 · tzdata 포함)
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
# appsettings.json 의 Urls(127.0.0.1:5000)를 그대로 씀 — 운영 compose 는 network_mode: host 라 VM 의 127.0.0.1:5000 = Caddy 가 넘겨주는 곳.
# ASPNETCORE_FORWARDEDHEADERS_ENABLED: Caddy 가 넣는 X-Forwarded-For 로 실제 접속 IP 를 씀 → /auth 분당 20회 제한이 사람마다 따로 걸림
#   (안 켜면 모든 친구가 127.0.0.1 하나로 묶여 제한을 같이 씀). API 는 127.0.0.1 에만 열려 있어 Caddy 만 헤더를 넣을 수 있음.
ENV LANG=en_US.UTF-8 \
    TZ=Asia/Seoul \
    DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false \
    DOTNET_ENVIRONMENT=Production \
    ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_FORWARDEDHEADERS_ENABLED=true \
    Data__Dir=/data
WORKDIR /app
COPY --from=build /out .
USER $APP_UID
EXPOSE 5000
ENTRYPOINT ["dotnet", "GhostX.Api.dll"]
