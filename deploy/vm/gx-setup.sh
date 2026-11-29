#!/usr/bin/env bash
# GhostX VM 기초 준비 (오라클 오사카 ghostx-server, Ubuntu 24.04 aarch64) — DEPLOY 2026-11-30
#
#   sudo bash gx-setup.sh base    [--from <스크립트 폴더>]   1단계: 패키지(caddy · docker-buildx · git) · iptables 80/443/7777 · 폴더 · 리포 체크아웃 · 스크립트 설치 · journald 상한
#   sudo bash gx-setup.sh caddy   [--from <폴더>]            Caddyfile(deploy/Caddyfile) → /etc/caddy/Caddyfile 검사 후 적용(reload)
#   sudo bash gx-setup.sh secrets [--force]                   /etc/ghostx/app.env 만들기 (root 600). 표준입력으로 GMAIL_USER= · GMAIL_APP_PASSWORD= · ADMIN_INITIAL_PASSWORD= 줄을 받을 수 있음
#   sudo bash gx-setup.sh admin-ip <IPv4[/CIDR]>              관리자 대시보드 https://admin.<도메인> 허용 IP (deploy.conf GX_ADMIN_ALLOW_IP → Caddy), 나머지 403
#   (설치 뒤에는 /opt/ghostx/bin/gx-setup 으로도 부를 수 있음. 내 PC 에서는 deploy/deploy-server.ps1 -Setup / -InitSecrets / -ApplyCaddy)
#
# 절대 규칙: DB(ghostx-db 프로젝트: gx-mysql · gx-redis · 볼륨 · /opt/ghostx/db)는 읽기만 — 멈추기 · 다시 만들기 · 지우기 없음.
#   - dockerd 를 재시작시킬 수 있는 패키지(docker.io · containerd · runc) 변경이 apt 모의 실행에 보이면 설치하지 않고 멈춘다.
#   - /etc/docker/daemon.json 은 건드리지 않는다(바꾸면 dockerd 재시작이 필요 → DB 컨테이너가 멈춤). 로그 회전은 앱 compose 에서 서비스별로.
#   - 비밀값은 화면 · 로그에 찍지 않는다(키 이름만).
set -Eeuo pipefail

ROOT=/opt/ghostx
ETC=/etc/ghostx
ENVF=$ETC/app.env
CONF=$ETC/deploy.conf
REPO_URL_DEFAULT=https://github.com/jaeyunkim-1024/ghostx.git
DOMAIN_DEFAULT=129-225-183-134.sslip.io

log() { echo "[$(date '+%F %T')] $*"; }
die() { echo "[$(date '+%F %T')] [오류] $*" >&2; exit 1; }
[[ $EUID -eq 0 ]] || die "root 로 실행하세요 (sudo)."

cmd=${1:-}; shift || true
FROM=""; FORCE=0; ADMIN_IP=""
while [[ $# -gt 0 ]]; do
  case "$1" in
    --from) FROM=$2; shift 2 ;;
    --force) FORCE=1; shift ;;
    -*) die "알 수 없는 인자: $1" ;;
    *) [[ $cmd == admin-ip && -z $ADMIN_IP ]] || die "알 수 없는 인자: $1"; ADMIN_IP=$1; shift ;;
  esac
done
[[ -n $FROM ]] || FROM=$ROOT/app/deploy/vm

write_conf_if_missing() {
  install -d -m 700 -o root -g root "$ETC"
  if [[ ! -f $CONF ]]; then
    umask 077
    cat > "$CONF" <<EOF
# GhostX 배포 설정 (비밀값 아님) — gx-deploy 가 읽음. 만든 때: $(date '+%F %T')
GX_REPO_URL=$REPO_URL_DEFAULT
GX_DOMAIN=$DOMAIN_DEFAULT
# 관리자 서버(Spring Boot, 127.0.0.1:7900 전용)도 같이 띄울지 1/0
GX_WITH_ADMIN=1
# 남겨 둘 지난 릴리스(폴더 · 이미지) 수 — 지금 것 · 바로 전 것은 항상 남김
GX_KEEP_RELEASES=3
EOF
    log "배포 설정 만듦: $CONF"
  fi
}

# ------------------------------------------------------------------ base
do_base() {
  log "== 폴더"
  install -d -m 755 "$ROOT" "$ROOT/bin" "$ROOT/releases"
  install -d -m 700 "$ROOT/state" "$ROOT/backup/predeploy"
  write_conf_if_missing
  # shellcheck disable=SC1090
  source "$CONF"

  log "== 패키지 (caddy · docker-buildx · git · curl)"
  local pkgs=()
  command -v git >/dev/null || pkgs+=(git)
  command -v curl >/dev/null || pkgs+=(curl)
  docker buildx version >/dev/null 2>&1 || pkgs+=(docker-buildx)
  if ! command -v caddy >/dev/null; then
    pkgs+=(caddy)
    if [[ ! -f /etc/apt/sources.list.d/caddy-stable.list ]]; then
      log "   Caddy 공식 저장소 추가 (dl.cloudsmith.io/public/caddy/stable)"
      curl -1sLf 'https://dl.cloudsmith.io/public/caddy/stable/gpg.key' | gpg --dearmor --yes -o /usr/share/keyrings/caddy-stable-archive-keyring.gpg
      curl -1sLf 'https://dl.cloudsmith.io/public/caddy/stable/debian.deb.txt' > /etc/apt/sources.list.d/caddy-stable.list
      chmod o+r /usr/share/keyrings/caddy-stable-archive-keyring.gpg /etc/apt/sources.list.d/caddy-stable.list
    fi
  fi
  if [[ ${#pkgs[@]} -gt 0 ]]; then
    apt-get update -q
    local sim
    sim=$(apt-get -s install -y --no-install-recommends "${pkgs[@]}")
    if grep -Eq '^(Inst|Remv|Conf) (docker\.io|containerd|runc|docker-ce|docker-ce-cli) ' <<<"$sim"; then
      grep -E '^(Inst|Remv) ' <<<"$sim" >&2
      die "설치하면 docker 엔진 패키지가 바뀜(dockerd 재시작 → DB 컨테이너 멈춤) — 설치하지 않음. 보고 후 결정."
    fi
    DEBIAN_FRONTEND=noninteractive apt-get install -y -q --no-install-recommends "${pkgs[@]}"
  fi
  log "   git $(git --version | awk '{print $3}') · $(docker buildx version | awk '{print $1, $2}') · caddy $(caddy version | awk '{print $1}')"

  log "== docker 엔진 패키지 고정 (apt-mark hold — 자동 보안 업데이트가 dockerd 를 재시작해 DB 컨테이너가 멈추는 것 방지, 메인 결정 11-30)"
  apt-mark hold docker.io containerd runc >/dev/null
  log "   고정: $(apt-mark showhold | tr '\n' ' ')(풀기: sudo apt-mark unhold docker.io containerd runc → 점검 시간에 수동 업데이트)"

  log "== rpcbind 끄기 (0.0.0.0:111 — 쓰지 않음, 메인 결정 11-30)"
  systemctl disable --now rpcbind.service rpcbind.socket >/dev/null 2>&1 || true
  log "   rpcbind: $(systemctl is-active rpcbind.service 2>/dev/null || true) / socket $(systemctl is-active rpcbind.socket 2>/dev/null || true)"

  log "== iptables: 80 · 443 · 7777 허용 (22 외 전부 막는 오라클 기본 규칙의 REJECT 앞에, 포트별로만 — 전체 허용 규칙은 넣지 않음)"
  local p rej
  for p in 80 443 7777; do
    if iptables -C INPUT -p tcp -m state --state NEW -m tcp --dport "$p" -j ACCEPT 2>/dev/null; then
      log "   $p 이미 허용"
    else
      rej=$(iptables -L INPUT --line-numbers -n | awk '$2=="REJECT"{print $1; exit}')
      [[ -n $rej ]] || die "INPUT 체인에 REJECT 줄이 없음 — 오라클 기본 규칙과 다름, 손으로 확인 필요"
      iptables -I INPUT "$rej" -p tcp -m state --state NEW -m tcp --dport "$p" -j ACCEPT
      log "   $p 허용 추가 (INPUT $rej 번째)"
    fi
  done
  # 영구 저장: netfilter-persistent save 는 docker 가 만든 체인까지 rules.v4 에 굳혀 버리므로 쓰지 않고,
  # 오라클 정적 파일 /etc/iptables/rules.v4 의 22 줄 바로 뒤에 같은 형식으로 끼워 넣는다(재부팅 때 docker 는 자기 규칙을 다시 만듦).
  local rules=/etc/iptables/rules.v4
  [[ -f $rules ]] || die "$rules 없음"
  if ! grep -q -- '--dport 7777 -j ACCEPT' "$rules"; then
    cp -a "$rules" "$rules.bak-ghostx-$(date +%Y%m%d%H%M%S)"
    awk '
      { print }
      /^-A INPUT -p tcp -m state --state NEW -m tcp --dport 22 -j ACCEPT$/ && !done {
        print "-A INPUT -p tcp -m state --state NEW -m tcp --dport 80 -j ACCEPT"
        print "-A INPUT -p tcp -m state --state NEW -m tcp --dport 443 -j ACCEPT"
        print "-A INPUT -p tcp -m state --state NEW -m tcp --dport 7777 -j ACCEPT"
        done = 1
      }' "$rules" > "$rules.new"
    grep -q -- '--dport 7777 -j ACCEPT' "$rules.new" || { rm -f "$rules.new"; die "rules.v4 에 22 줄이 예상 형식이 아님 — 손으로 확인"; }
    iptables-restore --test < "$rules.new" || { rm -f "$rules.new"; die "새 rules.v4 문법 검사 실패"; }
    mv "$rules.new" "$rules"
    log "   $rules 에 80 · 443 · 7777 추가 (백업 $rules.bak-ghostx-*)"
  else
    log "   $rules 이미 반영됨"
  fi

  log "== journald 상한 (500MB · 1달)"
  install -d /etc/systemd/journald.conf.d
  if [[ ! -f /etc/systemd/journald.conf.d/ghostx.conf ]]; then
    printf '[Journal]\nSystemMaxUse=500M\nMaxRetentionSec=1month\n' > /etc/systemd/journald.conf.d/ghostx.conf
    systemctl restart systemd-journald
    log "   적용"
  else
    log "   이미 있음"
  fi

  log "== 리포 체크아웃 자리 $ROOT/app (공개 GitHub 리포, 배포 때 gx-deploy 가 fetch)"
  if [[ ! -d $ROOT/app/.git ]]; then
    git clone --quiet "${GX_REPO_URL:-$REPO_URL_DEFAULT}" "$ROOT/app"
    log "   clone 완료 ($(git -C "$ROOT/app" rev-parse --short HEAD))"
  else
    git -C "$ROOT/app" fetch --quiet --prune --tags --force origin
    log "   이미 있음 → fetch ($(git -C "$ROOT/app" rev-parse --short origin/main))"
  fi

  log "== 스크립트 설치 ($FROM → $ROOT/bin)"
  [[ -f $FROM/gx-deploy.sh ]] || die "$FROM/gx-deploy.sh 없음"
  install -m 755 "$FROM/gx-deploy.sh" "$ROOT/bin/gx-deploy"
  install -m 755 "$FROM/gx-setup.sh" "$ROOT/bin/gx-setup"
  log "   /opt/ghostx/bin/gx-deploy · gx-setup"

  log "== 운영 비밀값 파일 $ENVF: $( [[ -f $ENVF ]] && echo '있음' || echo '아직 없음 (2단계: gx-setup secrets)')"
  log "base 끝 — DB 컨테이너: $(docker inspect -f '{{.Name}} {{.State.Health.Status}}' gx-mysql gx-redis | tr '\n' ' ')"
}

# ------------------------------------------------------------------ 관리자 허용 IP
# deploy.conf 의 GX_ADMIN_ALLOW_IP → /etc/ghostx/caddy.env + systemd drop-in(EnvironmentFile) → Caddyfile 의 {$GX_ADMIN_ALLOW_IP}
write_caddy_env() {
  write_conf_if_missing
  local ip
  ip=$(grep '^GX_ADMIN_ALLOW_IP=' "$CONF" | cut -d= -f2- || true)
  umask 077
  printf '# gx-setup 이 deploy.conf 에서 만듦 — 직접 고치지 말고 gx-setup admin-ip\nGX_ADMIN_ALLOW_IP=%s\n' "${ip:-127.0.0.1/32}" > "$ETC/caddy.env"
  chmod 600 "$ETC/caddy.env"
  install -d /etc/systemd/system/caddy.service.d
  local dropin=/etc/systemd/system/caddy.service.d/ghostx.conf
  if [[ ! -f $dropin ]]; then
    printf '[Service]\nEnvironmentFile=%s\n' "$ETC/caddy.env" > "$dropin"
    systemctl daemon-reload
    # 처음엔 환경변수를 새로 받도록 다시 시작 (reload 는 기존 프로세스 환경을 씀)
    systemctl is-active --quiet caddy && systemctl restart caddy
  fi
}

do_admin_ip() {
  local ip=${1:-}
  [[ -n $ip ]] || die "사용: gx-setup admin-ip <IPv4 또는 IPv4/CIDR>"
  [[ $ip == */* ]] || ip="$ip/32"
  [[ $ip =~ ^([0-9]{1,3}\.){3}[0-9]{1,3}/([0-9]|[12][0-9]|3[0-2])$ ]] || die "IPv4 형식이 아님: $ip"
  local o; for o in $(echo "${ip%/*}" | tr '.' ' '); do (( o <= 255 )) || die "IPv4 형식이 아님: $ip"; done
  write_conf_if_missing
  if grep -q '^GX_ADMIN_ALLOW_IP=' "$CONF"; then sed -i "s#^GX_ADMIN_ALLOW_IP=.*#GX_ADMIN_ALLOW_IP=$ip#" "$CONF"
  else printf '# 관리자 대시보드(https://admin.<도메인>) 허용 IP — 바꾸기: gx-setup admin-ip <IP> (내 PC: deploy-server.ps1 -AdminIp auto)\nGX_ADMIN_ALLOW_IP=%s\n' "$ip" >> "$CONF"; fi
  write_caddy_env
  if systemctl is-active --quiet caddy; then systemctl restart caddy; fi
  log "관리자 대시보드 허용 IP = $ip (나머지 403). Caddy 다시 시작함"
}

# ------------------------------------------------------------------ caddy
do_caddy() {
  local src
  src=$(cd "$FROM/.." && pwd)/Caddyfile
  [[ -f $src ]] || die "Caddyfile 없음: $src"
  command -v caddy >/dev/null || die "caddy 가 없음 — 먼저 gx-setup base"
  install -d -o caddy -g caddy /var/log/caddy
  chown -R caddy:caddy /var/log/caddy
  # 검사는 caddy 사용자로 (root 로 하면 검사 중 만든 로그 파일이 root 소유가 돼 서비스가 못 엶)
  local chk=/tmp/gx-Caddyfile.check
  install -m 644 "$src" "$chk"
  sudo -u caddy caddy validate --config "$chk" --adapter caddyfile >/dev/null 2>&1 || { sudo -u caddy caddy validate --config "$chk" --adapter caddyfile; rm -f "$chk"; die "Caddyfile 검사 실패"; }
  rm -f "$chk"
  [[ -f /etc/caddy/Caddyfile ]] && cp -a /etc/caddy/Caddyfile "/etc/caddy/Caddyfile.bak-$(date +%Y%m%d%H%M%S)"
  install -m 644 "$src" /etc/caddy/Caddyfile
  chown -R caddy:caddy /var/log/caddy
  write_caddy_env
  systemctl enable --quiet caddy
  if systemctl is-active --quiet caddy; then systemctl reload caddy; else systemctl start caddy; fi
  log "Caddy 적용: https://$DOMAIN_DEFAULT → 127.0.0.1:5000 (인증서 자동 발급 — 진행은 journalctl -u caddy, 도메인을 바꾸려면 Caddyfile 의 GX_DOMAIN 기본값)"
}

# ------------------------------------------------------------------ secrets
do_secrets() {
  write_conf_if_missing
  # shellcheck disable=SC1090
  source "$CONF"
  if [[ -f $ENVF && $FORCE -ne 1 ]]; then
    die "$ENVF 가 이미 있음 — 다시 만들려면 --force (JWT 키가 바뀌면 모든 로그인이 풀림)"
  fi
  local dbenv=/opt/ghostx/db/.env
  [[ -r $dbenv ]] || die "$dbenv 를 읽을 수 없음"
  local u pw
  u=$(grep '^MYSQL_USER=' "$dbenv" | cut -d= -f2-)
  pw=$(grep '^MYSQL_PASSWORD=' "$dbenv" | cut -d= -f2-)
  [[ -n $u && -n $pw ]] || die "$dbenv 에 MYSQL_USER / MYSQL_PASSWORD 가 없음"

  # 표준입력(내 PC 의 deploy/.env 에서 deploy-server.ps1 -InitSecrets 가 보냄)
  local gu="" gp="" ap=""
  if [[ ! -t 0 ]]; then
    local line
    while IFS= read -r line || [[ -n $line ]]; do
      line=${line%$'\r'}
      line=${line#$'\xef\xbb\xbf'}   # Windows PowerShell 이 파이프 첫 줄 앞에 붙이는 BOM
      case "$line" in
        GMAIL_USER=*) gu=${line#GMAIL_USER=} ;;
        GMAIL_APP_PASSWORD=*) gp=${line#GMAIL_APP_PASSWORD=} ;;
        ADMIN_INITIAL_PASSWORD=*) ap=${line#ADMIN_INITIAL_PASSWORD=} ;;
      esac
    done
  fi
  local jwt
  jwt=$(openssl rand -base64 64 | tr -d '\n=+/' | cut -c1-64)
  local apsrc="받은 값 (내 PC deploy/.env 의 ADMIN_INITIAL_PASSWORD)"
  [[ -n $ap ]] || { ap=$(openssl rand -base64 24 | tr -d '\n=+/' | cut -c1-20); apsrc="새로 생성 — 확인: sudo grep GX_ADMIN $ENVF"; }
  local v
  for v in "$u" "$pw" "$gu" "$gp" "$ap" "$jwt"; do
    [[ $v != *"'"* ]] || die "값에 작은따옴표가 있어 env 파일에 쓸 수 없음 (어느 값인지는 찍지 않음)"
  done

  umask 077
  local tmp
  tmp=$(mktemp "$ETC/app.env.XXXXXX")
  cat > "$tmp" <<EOF
# GhostX 운영 비밀값 — root 600. 만든 때 $(date '+%F %T') (gx-setup secrets). 견본: deploy/vm/app.env.example
ConnectionStrings__GhostX='Server=127.0.0.1;Port=3306;Database=ghostx;User ID=$u;Password=$pw;SslMode=None;AllowPublicKeyRetrieval=True;CharSet=utf8mb4'
Jwt__Key='$jwt'
GameServer__PublicHost='${GX_DOMAIN:-$DOMAIN_DEFAULT}'
GameServer__Port='7777'
Mail__GmailUser='$gu'
Mail__GmailAppPassword='$gp'
SPRING_DATASOURCE_USERNAME='$u'
SPRING_DATASOURCE_PASSWORD='$pw'
GX_ADMIN_INITIAL_PASSWORD='$ap'
EOF
  chown root:root "$tmp"; chmod 600 "$tmp"
  mv "$tmp" "$ENVF"
  log "만듦: $ENVF (root 600) — 키: ConnectionStrings__GhostX · Jwt__Key(새로 생성) · GameServer__PublicHost=${GX_DOMAIN:-$DOMAIN_DEFAULT} · GameServer__Port · Mail__GmailUser($( [[ -n $gu ]] && echo '채움' || echo '비움')) · Mail__GmailAppPassword($( [[ -n $gp ]] && echo '채움' || echo '비움'))$( [[ -n $gu && -n $gp ]] || echo ' ← 둘 중 하나라도 비면 메일 개발 모드') · SPRING_DATASOURCE_* · GX_ADMIN_INITIAL_PASSWORD($apsrc)"
}

case "$cmd" in
  base) do_base ;;
  caddy) do_caddy ;;
  secrets) do_secrets ;;
  admin-ip) do_admin_ip "$ADMIN_IP" ;;
  *) echo "사용: sudo bash gx-setup.sh base|caddy|secrets|admin-ip <IP> [--from <폴더>] [--force]"; exit 2 ;;
esac
