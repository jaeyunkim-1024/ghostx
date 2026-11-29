# deploy

로컬 개발과 VM 배포(설계 06 §4-6, W13 · 3-3) 파일. 운영 = **오라클 클라우드 오사카(ap-osaka-1) VM `ghostx-server`**(A1 2 OCPU/12GB, Ubuntu 24.04 aarch64, 고정 IP `129.225.183.134`),
API = **`https://129-225-183-134.sslip.io`**, 게임 TCP = 같은 호스트 `:7777`, 관리자 대시보드 = `https://admin.129-225-183-134.sslip.io`(허용 IP 만). 배포 방식은 아래 "VM 배포 (3-3)".
DB: **개발도 운영 DB `ghostx` 직접 사용 (사용자 결정 11-30)** — 로컬 · 개발계 DB 없음.

| 파일 | 내용 |
|------|------|
| `docker-compose.yml` | **로컬 개발용** MySQL 8.4 + Redis 7 + 게임 서버 `game`(profile) — 2026-11-29~ DB 는 클라우드라 로컬 mysql·redis 는 안 켬 |
| `gameserver.Dockerfile`, `game-*.ps1` | 게임 서버 컨테이너 이미지(로컬 · VM 공용)·로컬 켜기/끄기/다시 빌드/로그 |
| `api.Dockerfile` · `admin.Dockerfile` · `adminweb.Dockerfile` (+ `.dockerignore`) | API(ASP.NET, 127.0.0.1:5000) · 관리자 서버(Spring Boot, 127.0.0.1:7900) · 관리자 대시보드(Next.js, 127.0.0.1:3000) 이미지 — VM 이 arm64 로 빌드 |
| `vm/docker-compose.app.yml` | **VM 운영 앱** compose (프로젝트 `ghostx-app`: game · api · admin, network_mode host) — DB 프로젝트 `ghostx-db` 와 분리 |
| `vm/gx-deploy.sh` | VM 배포 스크립트 (`/opt/ghostx/bin/gx-deploy`): fetch → 빌드 → DB 백업 → 교체 → 확인 → 실패 시 되돌림 |
| `vm/gx-setup.sh` | VM 기초 준비 (`/opt/ghostx/bin/gx-setup base · caddy · secrets`) |
| `vm/app.env.example` | VM `/etc/ghostx/app.env`(root 600) 견본 — 값 없음 |
| `deploy-server.ps1` | **내 PC → VM 배포 한 줄** (ssh 로 gx-deploy 실행). `tools/dist/release.ps1` ④ 가 부름 |
| `Caddyfile` | 443 HTTPS 자동 인증서(Let's Encrypt) `129-225-183-134.sslip.io` → API 127.0.0.1:5000 |
| `db-tunnel.ps1` · `db-tunnel-toggle.ps1` | 내 PC → 클라우드 MySQL · Redis SSH 터널 (127.0.0.1:3306/6379) |
| `admin-tunnel.ps1` | 내 PC → VM 관리자 서버 SSH 터널 (localhost:7900) |
| `.env.example` → `.env` | 로컬 비밀값 (git 제외) |
| `dev-env.ps1` | 로컬: `.env` → 현재 PowerShell 세션 환경변수 (`. deploy/dev-env.ps1`) |
| `db/migrations/` | 스키마 (C# DbUp, 게임 서버 · API 시작 시 적용 — 앞으로만) |
| `systemd/*` | 옛 계획(self-contained + systemd) — **안 씀**, Docker 방식으로 바뀜(참고용으로만 남김) |

## 로컬 실행

```powershell
# 2026-11-29~ DB·Redis = 오라클 클라우드: 터널 창을 켜 둠 (로컬 mysql·redis 컨테이너는 끈 채 — "docker compose up -d" 금지)
powershell -ExecutionPolicy Bypass -File deploy/db-tunnel.ps1
. deploy/dev-env.ps1
dotnet run --project server/src/GhostX.Api          # http://127.0.0.1:5000
dotnet run --project server/src/GhostX.GameServer   # tcp 7777
cd admin-server; .\gradlew.bat bootRun               # http://127.0.0.1:7900 (관리자)
cd admin-web; npm run dev                            # http://localhost:3000 (대시보드)
```

## 게임 서버 컨테이너 (gx-game, 2026-11-26)

게임 서버(TCP 7777)는 Docker 컨테이너로도 돌릴 수 있다. `dotnet run` 방식도 그대로 됨 — **둘 중 하나만** (같은 7777).

| 할 일 | 명령 (리포 루트) |
|------|------|
| 켜기 (이미지 없으면 빌드) | `.\deploy\game-start.ps1` |
| data/*.csv·maps json 고친 뒤 | `.\deploy\game-start.ps1 -Restart` (이미지 빌드 없음) |
| 서버 코드 고친 뒤 | `.\deploy\game-rebuild.ps1` |
| 로그 (한글 UTF-8, Ctrl+C 로 나감) | `.\deploy\game-logs.ps1` · `-Tail 50 -NoFollow` |
| 끄기 (정상 종료·저장) | `.\deploy\game-stop.ps1` → 이후 `dotnet run` 가능 |

- 파일: `gameserver.Dockerfile`(SDK 빌드 → dotnet/runtime:10.0, 사용자 app UID 1654), `gameserver.Dockerfile.dockerignore`(허용 목록), `docker-compose.yml` 의 `game` 서비스(profile `game` → 그냥 `docker compose up -d` 는 예전처럼 MySQL·Redis 만), `game-*.ps1`.
- 비밀값: compose 가 `deploy/.env`(git 제외)의 `MYSQL_USER`·`MYSQL_PASSWORD`·`JWT_KEY` 를 환경변수로 넣음. 이미지·compose 파일엔 값 없음.
- 컨테이너 안 접속 대상: DB `mysql:3306`, Redis `redis:6379` (서비스 이름, 네트워크 ghostx_default). API 는 호스트 그대로(`dotnet run`), 같은 JWT_KEY 로 입장권 검증.
- data: `../data` → `/data` 읽기 전용 바인드 마운트 (이미지에 안 넣음). 클라 StreamingAssets 와 같은 원본이라 dataVersion 같음.
- 문화권 en-US(호스트와 같음)·TZ Asia/Seoul·UTF-8 콘솔. 포트 `7777` 모든 인터페이스. `restart: unless-stopped`, 헬스체크 = 7777 TCP 접속, `stop_grace_period: 40s`(SIGTERM → Ctrl+C 와 같은 종료).
- 다른 점: 서버 로그의 접속 주소가 127.0.0.1 이 아니라 Docker 게이트웨이 주소로 보임(디버그 로그만, 동작 영향 없음). 컨테이너가 시작 중일 때는 접속이 "거부" 대신 "붙었다 바로 끊김"으로 보일 수 있음.

관리자 첫 로그인: `.env` 에 `ADMIN_INITIAL_PASSWORD=` (10자 이상)을 넣고 `dev-env.ps1` 을 다시 실행하면, `admin_account` 가 비어 있을 때 관리자 서버가 `admin` 을 만든다.

## VM 배포 (3-3, DEPLOY 2026-11-30)

**구성** (오사카 VM `ghostx-server`, `ssh -i ~/.ssh/ghostx_oci ubuntu@129.225.183.134` — 22 는 집 IP/32 만)

| 무엇 | 어디 | 비고 |
|------|------|------|
| MySQL 8.4 · Redis 7 | compose 프로젝트 `ghostx-db` (`/opt/ghostx/db`, 컨테이너 gx-mysql · gx-redis, 127.0.0.1:3306/6379) | 11-29 가동 · **유일한 원본 DB — 배포가 건드리지 않음**(읽기 · 백업만). 일일 백업 cron 05:00 → `/opt/ghostx/backup/daily/` 7일 |
| 게임 · API · 관리자 | compose 프로젝트 `ghostx-app` (`deploy/vm/docker-compose.app.yml`, 컨테이너 gx-app-game · gx-app-api · gx-app-admin · gx-app-adminweb) | network_mode host: 게임 0.0.0.0:7777 · API 127.0.0.1:5000 · 관리자 서버 127.0.0.1:7900 · 대시보드 127.0.0.1:3000, DB 는 127.0.0.1 |
| Caddy 2.11 (apt) | `/etc/caddy/Caddyfile` ← `deploy/Caddyfile` | 443 → API, `admin.` → 대시보드(허용 IP 만, 나머지 403 — 실제 접속 IP `remote_ip` 로 판정), 80 → 443, 인증서 Let's Encrypt 두 이름 다 발급 확인(11-30) |
| 관리자 허용 IP | `/etc/ghostx/deploy.conf` 의 `GX_ADMIN_ALLOW_IP` → `/etc/ghostx/caddy.env` → Caddy(systemd drop-in) | **집 IP 가 바뀌면**: 오라클 보안 목록 22번 소스 IP 먼저 → `deploy-server.ps1 -AdminIp auto`(SSH 로 붙은 IP 로). 리포는 공개라 IP 를 파일에 안 씀. 예비: `admin-tunnel.ps1` |
| 패키지 고정 · 끈 것 | `apt-mark hold docker.io containerd runc` · rpcbind 끔 (11-30 메인 결정) | 자동 보안 업데이트가 dockerd 를 재시작해 DB 가 멈추는 것 방지 — docker 업데이트는 점검 때 손으로(unhold) |
| 비밀값 | `/etc/ghostx/app.env` (root 600) | DB 계정(= /opt/ghostx/db/.env) · JWT 키(VM 에서 생성) · Gmail · 관리자 첫 비밀번호. 리포 · 로그엔 값 없음 |
| 배포 설정 | `/etc/ghostx/deploy.conf` | GX_DOMAIN · GX_WITH_ADMIN(1) · GX_KEEP_RELEASES(3) |
| 소스 · 릴리스 | `/opt/ghostx/app`(공개 GitHub 리포 체크아웃) · `/opt/ghostx/releases/<커밋12>/`(그 커밋의 server · deploy · data · admin-server) | 이미지 `ghostx/{game,api,admin}:<커밋12>` 를 VM 안에서 arm64 빌드 |
| 배포 상태 | `/opt/ghostx/state/` (current.env · previous.env · history.log · build-*.log) | 배포 전 DB 백업 `/opt/ghostx/backup/predeploy/` 10개 |
| 방화벽 | VCN 보안 목록 22(집 IP) · 80 · 443 · 7777 + VM iptables 80/443/7777 (`/etc/iptables/rules.v4` 에 영구) | 3306 · 6379 · 5000 · 7900 은 127.0.0.1 전용 |
| 로그 | `docker logs gx-app-<game\|api\|admin>` (서비스마다 10MB×5 회전) · `journalctl -u caddy` · `/var/log/caddy/ghostx-access.log` · journald 500MB/1달 | `deploy-server.ps1 -Logs game` |

**배포 = 내 PC 에서 한 줄** (로컬 스크립트 CI/CD — GitHub Actions 는 VM 의 22 가 집 IP 전용이라 러너가 접속 못 해서 안 씀)

```powershell
# 먼저 커밋 · push (VM 은 GitHub 에서 받는다)
powershell -ExecutionPolicy Bypass -File deploy/deploy-server.ps1 -Ref main           # origin/main 최신
powershell -ExecutionPolicy Bypass -File deploy/deploy-server.ps1 -Ref v0.0.2-beta    # 태그 (tools/dist/release.ps1 ④ 가 이렇게 부름)
powershell -ExecutionPolicy Bypass -File deploy/deploy-server.ps1 -Status             # 지금 · 전 릴리스, 컨테이너, /health
powershell -ExecutionPolicy Bypass -File deploy/deploy-server.ps1 -Rollback           # 바로 전 릴리스로
powershell -ExecutionPolicy Bypass -File deploy/deploy-server.ps1 -Logs api -Tail 100
powershell -ExecutionPolicy Bypass -File deploy/deploy-server.ps1 -Ref <커밋> -BuildOnly   # 빌드만 (기동 없음)
```

VM 의 `gx-deploy <ref>` 순서: 잠금 → 사전 검사(app.env 600 · 필수 키, **gx-mysql · gx-redis healthy 가 아니면 멈춤**, 디스크 3GB) → `git fetch` → ref(main · 태그 · 커밋)를 커밋으로
→ `/opt/ghostx/releases/<커밋12>` 에 `git archive` → 이미지 빌드(실패하면 지금 앱 그대로) → **DB 백업**(mysqldump `--single-transaction`, 끝 줄 확인)
→ `docker compose -p ghostx-app up -d --remove-orphans`(DB 프로젝트와 무관) → 확인(API `/health` status ok · 프로토콜 = 그 커밋 `GxVersion.Protocol`, 게임 7777, 관리자 7900, Caddy https — 150초)
→ 성공: current/previous 기록 · 지난 릴리스 정리(지금 · 전 + 3개 남김) / 실패: 로그 출력 → 이전 릴리스로 되돌림(첫 배포면 새 앱 컨테이너만 내림).
※ 게임 서버 · API 는 시작할 때 DB 마이그레이션(DbUp, 앞으로만)을 적용한다 → 되돌려도 스키마는 그대로. 필요하면 predeploy 백업으로 손 복구.

**처음 한 번** (1단계 11-30 에 base · caddy 끝, secrets 는 2단계)

```powershell
powershell -ExecutionPolicy Bypass -File deploy/deploy-server.ps1 -Setup         # gx-setup base: caddy · docker-buildx · git · iptables 80/443/7777(+rules.v4) · 폴더 · /opt/ghostx/app clone · 스크립트 · journald 상한
powershell -ExecutionPolicy Bypass -File deploy/deploy-server.ps1 -ApplyCaddy    # Caddyfile 적용 (-FromLocal: 이 PC 파일로)
powershell -ExecutionPolicy Bypass -File deploy/deploy-server.ps1 -InitSecrets   # /etc/ghostx/app.env (DB 계정은 VM 에서, JWT 는 VM openssl 생성, Gmail · 관리자 첫 비밀번호는 이 PC deploy/.env → ssh 표준입력)
```
- apt 설치 전에 모의 실행으로 docker.io · containerd · runc 가 바뀌면 멈춤(dockerd 재시작 = DB 컨테이너 멈춤 방지). `/etc/docker/daemon.json` 은 건드리지 않음.
- 관리자 접속: 브라우저로 **https://admin.129-225-183-134.sslip.io** (허용 IP 에서만, 터널 없음). 로그인 = `admin` / 내 PC `deploy/.env` 의 ADMIN_INITIAL_PASSWORD(운영 admin_account 가 비어 있어 관리자 서버 첫 기동 때 그 값으로 만듦 — 11-30 확인: VM app.env 값이 로컬과 같음).
  허용 IP 바꾸기: `deploy-server.ps1 -AdminIp auto`(또는 `-AdminIp 1.2.3.4`). 세션 쿠키 GXADMIN 은 운영에서 Secure(compose `SERVER_SERVLET_SESSION_COOKIE_SECURE`).
  예비(터널): `.\deploy\admin-tunnel.ps1 -VmHost 129.225.183.134 -KeyPath $HOME\.ssh\ghostx_oci` → `cd admin-web; npm run dev` → http://localhost:3000

### (옛 계획 — 안 씀) self-contained + systemd 순서

1. **VM 만들기** — A1.Flex (OCPU 2 / RAM 12GB 이내면 무료), Ubuntu 24.04 aarch64, SSH 공개키 등록.
   예산 알림 $1 설정 (설계 §4-6).
2. **열 포트** (OCI 보안 목록 + VM 안 방화벽 둘 다):
   - 22: **집 공인 IP/32 만**, SSH 키 전용 (`/etc/ssh/sshd_config`: `PasswordAuthentication no`)
   - 443, 7777: 전체 허용 (친구 접속)
   - 3306·6379·5000·7900 은 열지 않음 (127.0.0.1 전용)
   - Oracle Ubuntu 이미지는 iptables 규칙이 기본으로 막혀 있음:
     `sudo iptables -I INPUT 6 -p tcp --dport 443 -j ACCEPT`, `7777` 도 같게, `sudo netfilter-persistent save`
3. **패키지**: Docker(+compose), Caddy, OpenJDK 21 (`openjdk-21-jre-headless`). .NET 은 self-contained 로 올려 런타임 설치 불필요.
4. **사용자·폴더**: `sudo useradd -r -m -d /opt/ghostx ghostx`, `/opt/ghostx/{api,game,admin,data}`, `/etc/ghostx/env` (견본: `systemd/ghostx.env.example`, `chmod 600`, `chown root:ghostx`).
5. **DB**: VM 에 `deploy/docker-compose.yml` + `.env` 복사 → `docker compose up -d`. 스키마는 API 가 첫 기동 때 DbUp 으로 적용.
6. **빌드 (내 PC)**:
   ```powershell
   dotnet publish server/src/GhostX.Api        -c Release -r linux-arm64 --self-contained -o out/api
   dotnet publish server/src/GhostX.GameServer -c Release -r linux-arm64 --self-contained -o out/game
   cd admin-server; .\gradlew.bat bootJar      # build/libs/admin-server-*.jar → admin-server.jar 로 이름 바꿔 올림
   ```
   `data/*.csv` 는 `/opt/ghostx/data` 로 (게임·API·관리자 서버가 같이 읽음).
7. **올리기**: `scp -r out/api/* ubuntu@<VM_IP>:/tmp/api` → `sudo rsync` 로 `/opt/ghostx/api` (게임·관리자도 같게), `chown -R ghostx:ghostx /opt/ghostx`.
8. **서비스**: `systemd/*.service` → `/etc/systemd/system/`, `sudo systemctl daemon-reload && sudo systemctl enable --now ghostx-api ghostx-game ghostx-admin`.
9. **Caddy**: `Caddyfile` → `/etc/caddy/Caddyfile`, `GX_DOMAIN=<도메인>` (`sudo systemctl edit caddy` 에 `Environment=GX_DOMAIN=...`), `sudo systemctl reload caddy`. DuckDNS 가 `<VM_IP>` 를 가리켜야 인증서 발급됨.
10. **확인**: `curl https://<도메인>/health`, 클라 설정의 API 주소를 `https://<도메인>` 으로, `GameServer__PublicHost=<도메인>`.
11. **백업** (설계 §4-6: 매일 mysqldump 7일 보관): `/etc/cron.daily/ghostx-backup`
    ```sh
    #!/bin/sh
    d=/opt/ghostx/backup; mkdir -p $d
    docker exec gx-mysql sh -c 'exec mysqldump -uroot -p"$MYSQL_ROOT_PASSWORD" --single-transaction ghostx' | gzip > $d/ghostx-$(date +%F).sql.gz
    find $d -name 'ghostx-*.sql.gz' -mtime +7 -delete
    ```
12. **관리자 접속 (내 PC)**: `.\deploy\admin-tunnel.ps1 -VmHost <VM_IP> -KeyPath <키>` → `cd admin-web; npm run dev` → http://localhost:3000

로그: `journalctl -u ghostx-api -f` (설계 문서의 Serilog → /var/log 는 아직 안 함 — journald 로 대신, 임시).
