# deploy

로컬 개발과 VM 배포(설계 06 §4-6, W13) 파일. **VM 배포는 아직 안 함** — Oracle 홈 리전·도메인 미정.

| 파일 | 내용 |
|------|------|
| `docker-compose.yml` | MySQL 8.4 + Redis 7 (127.0.0.1 전용) — 로컬·VM 공용 |
| `.env.example` → `.env` | 로컬 비밀값 (git 제외) |
| `dev-env.ps1` | 로컬: `.env` → 현재 PowerShell 세션 환경변수 (`. deploy/dev-env.ps1`) |
| `db/migrations/` | 스키마 (C# DbUp, 서버 시작 시 적용) |
| `systemd/ghostx-*.service` | VM 서비스 3개 (API·게임·관리자) |
| `systemd/ghostx.env.example` | VM `/etc/ghostx/env` 견본 (값 없음) |
| `Caddyfile` | 443 HTTPS 자동 인증서 → API 127.0.0.1:5000 |
| `admin-tunnel.ps1` | 내 PC → VM 관리자 서버 SSH 터널 (localhost:7900) |

## 로컬 실행

```powershell
docker compose -f deploy/docker-compose.yml up -d
. deploy/dev-env.ps1
dotnet run --project server/src/GhostX.Api          # http://127.0.0.1:5000
dotnet run --project server/src/GhostX.GameServer   # tcp 7777
cd admin-server; .\gradlew.bat bootRun               # http://127.0.0.1:7900 (관리자)
cd admin-web; npm run dev                            # http://localhost:3000 (대시보드)
```

관리자 첫 로그인: `.env` 에 `ADMIN_INITIAL_PASSWORD=` (10자 이상)을 넣고 `dev-env.ps1` 을 다시 실행하면, `admin_account` 가 비어 있을 때 관리자 서버가 `admin` 을 만든다.

## VM 배포 순서 (Oracle Cloud Always Free A1, Ubuntu 24.04 arm64 가정)

자리표시자: `<리전>` (미정, 문서는 아직 "서울"), `<도메인>` (무료 DuckDNS 등), `<VM_IP>`.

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
