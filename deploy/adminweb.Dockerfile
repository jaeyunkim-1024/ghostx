# syntax=docker/dockerfile:1
# GhostX 관리자 대시보드 (admin-web, Next.js 16) 컨테이너 이미지 — DEPLOY 2026-11-30 (사용자 지시: 터널 없이 내 IP 에서 바로 접속)
#   빌드 컨텍스트 = 리포 루트(또는 VM 의 /opt/ghostx/releases/<커밋>). 허용 목록 = adminweb.Dockerfile.dockerignore
#   VM 에서는 network_mode: host 로 127.0.0.1:3000 에만 뜸 → Caddy 의 https://admin.129-225-183-134.sslip.io 가 허용 IP(deploy.conf GX_ADMIN_ALLOW_IP)만 넘겨줌.
#   브라우저 → admin-web(서버 쪽 Route Handler /api/admin/*) → 관리자 서버 http://127.0.0.1:7900 (VM 안 통신, 7900 은 밖에 안 엶)
#   arm64(오라클 A1) · amd64 둘 다 같은 파일로 빌드됨 (node 공식 이미지가 다중 아키텍처)

FROM node:22-bookworm-slim AS build
WORKDIR /app
ENV NEXT_TELEMETRY_DISABLED=1
# 1) 의존성 (package-lock.json 그대로 — 소스만 바뀌면 이 층은 캐시)
COPY admin-web/package.json admin-web/package-lock.json ./
RUN npm ci --no-audit --no-fund
# 2) 소스 → 빌드 → 실행에 필요 없는 개발 의존성 제거
COPY admin-web/ ./
RUN npm run build && npm prune --omit=dev --no-audit --no-fund

FROM node:22-bookworm-slim AS final
ENV NODE_ENV=production \
    NEXT_TELEMETRY_DISABLED=1 \
    TZ=Asia/Seoul \
    GX_ADMIN_API=http://127.0.0.1:7900
WORKDIR /app
COPY --from=build --chown=node:node /app ./
# 루트 아님 (node 이미지의 node 사용자)
USER node
EXPOSE 3000
ENTRYPOINT ["node", "node_modules/next/dist/bin/next", "start", "-H", "127.0.0.1", "-p", "3000"]
