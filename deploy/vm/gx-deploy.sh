#!/usr/bin/env bash
# GhostX VM 배포 스크립트 — DEPLOY 2026-11-30 (대상별 배포 A6 2026-11-30 ADMIN). VM 에는 /opt/ghostx/bin/gx-deploy 로 설치됨(gx-setup base).
# 내 PC 에서는 deploy/deploy-server.ps1 이 ssh 로 부른다 (tools/dist/release.ps1 ④ 도 그것을 부름).
# GX_DEPLOY_TARGETS_V1  ← deploy-server.ps1 이 대상별 배포를 지원하는지 이 표시로 확인함 (지우지 말 것)
#
#   sudo gx-deploy <ref> [--only game,api,admin] [--build-only]   ref = main(=origin/main) · 태그(v0.0.2-beta) · 커밋 해시
#   sudo gx-deploy --rollback [--only game,api,admin]               그 대상만 바로 전 버전으로 되돌림 (없으면 전부)
#   sudo gx-deploy --status                                         대상별 지금 · 전 버전, 컨테이너, /health
#   sudo gx-deploy --logs [game|api|admin|adminweb] [줄 수]
#
# 대상 (--only, 쉼표로 여럿 · 없으면 전부):
#   game  = 게임 서버 (gx-app-game, 7777)          api = 게임 API (gx-app-api, 5000 — 로그인 · 가입 · 캐릭터)
#   admin = 관리자 서버 + 관리자 대시보드 (gx-app-admin 7900 · gx-app-adminweb 3000)
#   대상만 빌드 · `compose up -d --no-deps <그 서비스>` → 다른 대상 컨테이너는 재시작하지 않음(접속자 안 끊김).
#   game · api 는 같은 프로토콜(GxVersion.Protocol)이어야 함 → 한쪽만 배포할 때 새 커밋 프로토콜이 다른 쪽 지금 프로토콜과 다르면 빌드 전에 멈춤.
#
# DB 마이그레이션: 게임 서버 · API 가 시작할 때만 DbUp 으로 적용 (관리자 서버는 스키마를 만들지도 검사하지도 않음 — application.yml sql.init never).
#   → admin 만 배포하면 마이그레이션 없음 · DB 백업도 건너뜀. 단 그 커밋에 아직 DB 에 적용 안 된 마이그레이션이 있으면 멈춤(먼저 api 배포).
#
# 배포 순서: 잠금 → 사전 검사(app.env · DB 컨테이너 healthy · 디스크) → git fetch → ref 를 커밋으로
#   → /opt/ghostx/releases/<커밋12> 에 그 커밋의 server · deploy · data · admin-server · admin-web 을 풀기(git archive)
#   → 대상 이미지만 빌드 ghostx/{game,api,admin,adminweb}:<커밋12> (VM 안 arm64)        ← --build-only 는 여기까지 (기동 없음)
#   → (game · api 가 대상이면) DB 백업(mysqldump, 읽기 전용) /opt/ghostx/backup/predeploy/
#   → compose 프로젝트 ghostx-app 의 대상 서비스만 교체 기동 (DB 프로젝트 ghostx-db 는 건드리지 않음)
#   → 확인(대상만): API /health status ok · 프로토콜, 게임 7777 접속, 관리자 7900 · 3000 응답, Caddy https(경고만)
#   → 실패하면 그 대상만 이전 버전으로 되돌림(이미지 · data 폴더가 남아 있음).
# 상태 파일: /opt/ghostx/state/target-<대상>.env (지금) · prev-<대상>.env (바로 전) — 예전 current.env · previous.env 는 처음 실행 때 대상별로 옮김.
# 관리자 그림(원작 아이콘 · 몬스터 렌더, 리포 밖): /opt/ghostx/admin-icons → 관리자 서버 /icons (deploy-server.ps1 -Icons 가 올림)
set -Eeuo pipefail

ROOT=/opt/ghostx
APP=$ROOT/app
REL=$ROOT/releases
STATE=$ROOT/state
ENVF=/etc/ghostx/app.env
CONF=/etc/ghostx/deploy.conf
PROJECT=ghostx-app
DBENV=$ROOT/db/.env
ICON_DIR=$ROOT/admin-icons

log()  { echo "[$(date '+%F %T')] $*"; }
warn() { echo "[$(date '+%F %T')] [경고] $*"; }
die()  { echo "[$(date '+%F %T')] [오류] $*" >&2; exit 1; }
[[ $EUID -eq 0 ]] || die "root 로 실행하세요 (sudo)."
[[ -f $CONF ]] || die "$CONF 없음 — 먼저 gx-setup base"
# shellcheck disable=SC1090
source "$CONF"
WITH_ADMIN=${GX_WITH_ADMIN:-1}
KEEP=${GX_KEEP_RELEASES:-3}
DOMAIN=${GX_DOMAIN:-129-225-183-134.sslip.io}
ALL_TARGETS="game api"
[[ $WITH_ADMIN == 1 ]] && ALL_TARGETS="game api admin"

mkdir -p "$STATE"; chmod 700 "$STATE"
exec 9>"$STATE/deploy.lock"
flock -n 9 || die "다른 배포가 진행 중입니다 ($STATE/deploy.lock)."

# ------------------------------------------------------------------ 공용
envval() { grep "^$2=" "$1" 2>/dev/null | cut -d= -f2- || true; }
up_name() { tr '[:lower:]' '[:upper:]' <<<"$1"; }
# 대상 → compose 서비스 · 이미지
services() { case $1 in game) echo game ;; api) echo api ;; admin) echo "admin adminweb" ;; *) die "모르는 대상: $1" ;; esac; }
images() { case $1 in game) echo "game:gameserver.Dockerfile" ;; api) echo "api:api.Dockerfile" ;; admin) echo "admin:admin.Dockerfile adminweb:adminweb.Dockerfile" ;; esac; }

# --only "game,api" → "game api" (검사)
parse_targets() {
  local raw=${1:-} t out=""
  [[ -z $raw ]] && { echo "$ALL_TARGETS"; return; }
  for t in ${raw//,/ }; do
    case $t in
      game|api) ;;
      admin) [[ $WITH_ADMIN == 1 ]] || die "deploy.conf GX_WITH_ADMIN=0 — admin 대상을 쓸 수 없음" ;;
      server) out+=" game api"; continue ;;   # 별칭: 게임 쪽 전부
      *) die "모르는 대상 '$t' — game · api · admin (쉼표로 여럿)" ;;
    esac
    [[ " $out " == *" $t "* ]] || out+=" $t"
  done
  echo "${out# }"
}

# 예전 상태(current.env · previous.env = 네 서비스 한 버전) → 대상별 파일로 (한 번만)
migrate_state() {
  local t
  for t in game api admin; do
    if [[ ! -f $STATE/target-$t.env && -f $STATE/current.env ]]; then
      cp "$STATE/current.env" "$STATE/target-$t.env"
      [[ -f $STATE/previous.env ]] && cp "$STATE/previous.env" "$STATE/prev-$t.env"
      log "   상태 옮김: current.env → target-$t.env"
    fi
  done
}

# compose 에 넘길 합친 env: 모든 대상의 지금 값 (GX_TAG_GAME · GX_DATA_GAME · GX_VERSION_GAME …) + 이번 대상의 새 값
#   + GX_TAG · GX_DATA · GX_VERSION = 이번 대상 값 (예전 형식 compose 파일로 되돌릴 때 — 그 서비스만 --no-deps 로 올리므로 맞음)
# merged_env <출력 파일> <대상> <그 대상 release env>
merged_env() {
  local out=$1 tgt=$2 src=$3 t f U
  : > "$out"; chmod 600 "$out"
  for t in game api admin; do
    f=$STATE/target-$t.env
    [[ $t == "$tgt" ]] && f=$src
    [[ -f $f ]] || f=$src   # 아직 한 번도 안 올린 대상 = 이번 값 (compose 변수 채우기용 — 그 서비스는 올리지 않음)
    U=$(up_name "$t")
    {
      echo "GX_TAG_$U=$(envval "$f" GX_TAG)"
      echo "GX_DATA_$U=$(envval "$f" GX_DATA)"
      echo "GX_VERSION_$U=$(envval "$f" GX_VERSION)"
    } >> "$out"
  done
  {
    echo "GX_TAG=$(envval "$src" GX_TAG)"
    echo "GX_DATA=$(envval "$src" GX_DATA)"
    echo "GX_VERSION=$(envval "$src" GX_VERSION)"
  } >> "$out"
}

# compose_target <대상> <그 대상 release env> <compose 인자...>  — 그 release 의 compose 파일로
compose_target() {
  local tgt=$1 src=$2; shift 2
  local file menv
  file=$(envval "$src" GX_COMPOSE)
  [[ -f $file ]] || die "compose 파일 없음: $file"
  menv=$STATE/compose-$tgt.env
  merged_env "$menv" "$tgt" "$src"
  local prof=()
  [[ $WITH_ADMIN == 1 ]] && prof=(--profile admin)
  docker compose -p "$PROJECT" -f "$file" --env-file "$menv" "${prof[@]}" "$@"
}

# 대상 서비스만 교체 (다른 서비스 재시작 없음)
up_target() {
  local tgt=$1 src=$2
  # shellcheck disable=SC2046
  compose_target "$tgt" "$src" up -d --no-deps $(services "$tgt")
}

db_healthy() {
  local c s
  for c in gx-mysql gx-redis; do
    s=$(docker inspect -f '{{.State.Health.Status}}' "$c" 2>/dev/null || echo "없음")
    [[ $s == healthy ]] || { echo "$c=$s"; return 1; }
  done
  return 0
}

mysql_root() {   # mysql_root <SQL> — 결과 탭 구분 (읽기 전용 질의만 씀)
  local rp
  rp=$(grep '^MYSQL_ROOT_PASSWORD=' "$DBENV" | cut -d= -f2-)
  docker exec -e MYSQL_PWD="$rp" gx-mysql mysql -uroot -N -B -e "$1"
}

# 그 커밋의 마이그레이션 중 DB 에 아직 적용 안 된 것 (DbUp 기록표 schemaversions.scriptname = GhostX.Migrations.<파일>)
pending_migrations() {
  local dir=$1 db applied f n out=""
  db=$(grep -oE "Database=[^;']+" "$ENVF" | head -1 | cut -d= -f2)
  [[ -n $db ]] || { echo "?DB이름없음"; return; }
  applied=$(mysql_root "SELECT scriptname FROM \`$db\`.schemaversions" 2>/dev/null || echo "?")
  for f in "$dir"/deploy/db/migrations/*.sql; do
    [[ -f $f ]] || continue
    n=$(basename "$f")
    grep -qxF "GhostX.Migrations.$n" <<<"$applied" || out+=" $n"
  done
  echo "${out# }"
}

# 확인 (대상만): 성공 0, 실패 1. check_targets "<대상들>" <기대 프로토콜(api 대상일 때)>
check_targets() {
  local targets=" $1 " want=${2:-} deadline=$((SECONDS + 150)) api="" game="" admin="" adminweb="" body proto
  [[ $targets == *" api "* ]] || api="skip"
  [[ $targets == *" game "* ]] || game="skip"
  if [[ $targets != *" admin "* ]]; then admin="skip"; adminweb="skip"; fi
  while (( SECONDS < deadline )); do
    if [[ -z $api ]]; then
      body=$(curl -fsS --max-time 3 http://127.0.0.1:5000/health 2>/dev/null || true)
      if [[ $body == *'"status":"ok"'* ]]; then
        proto=$(grep -oE '"protocol":[0-9]+' <<<"$body" | cut -d: -f2)
        if [[ -n $want && $proto != "$want" ]]; then
          log "   API /health 프로토콜 $proto ≠ 기대 $want — 아직 옛 API 이거나 버전 불일치"; return 1
        fi
        api="ok"; log "   API /health ok (프로토콜 $proto)"
      fi
    fi
    if [[ -z $game ]] && timeout 2 bash -c 'exec 3<>/dev/tcp/127.0.0.1/7777' 2>/dev/null; then
      game="ok"; log "   게임 7777 접속 ok"
    fi
    if [[ -z $admin ]]; then
      local code
      code=$(curl -s -o /dev/null -w '%{http_code}' --max-time 3 http://127.0.0.1:7900/v3/api-docs 2>/dev/null || true)
      if [[ $code != "000" && -n $code ]]; then admin="ok"; log "   관리자 서버 7900 응답 ok (HTTP $code)"; fi
    fi
    if [[ -z $adminweb ]]; then
      local wcode
      wcode=$(curl -s -o /dev/null -w '%{http_code}' --max-time 3 http://127.0.0.1:3000/login 2>/dev/null || true)
      if [[ $wcode != "000" && -n $wcode ]]; then adminweb="ok"; log "   관리자 대시보드 3000 응답 ok (HTTP $wcode)"; fi
    fi
    if [[ -n $api && -n $game && -n $admin && -n $adminweb ]]; then
      local h
      if [[ $api == ok ]]; then
        h=$(curl -sS -o /dev/null -w '%{http_code}' --max-time 8 --resolve "$DOMAIN:443:127.0.0.1" "https://$DOMAIN/health" 2>/dev/null || true)
        if [[ $h == 200 ]]; then log "   Caddy https://$DOMAIN/health 200"; else warn "Caddy https://$DOMAIN/health 응답 $h — Caddyfile 적용(gx-setup caddy) · 인증서 발급 확인 (journalctl -u caddy)"; fi
      fi
      if [[ $admin == ok ]]; then
        # VM 자신(127.0.0.1)은 허용 IP 가 아니므로 403 이 나와야 정상 = IP 제한이 걸려 있다는 확인
        h=$(curl -sS -o /dev/null -w '%{http_code}' --max-time 8 --resolve "admin.$DOMAIN:443:127.0.0.1" "https://admin.$DOMAIN/" 2>/dev/null || true)
        if [[ $h == 403 ]]; then log "   Caddy https://admin.$DOMAIN 허용 IP 외 403 (제한 정상)"; else warn "Caddy https://admin.$DOMAIN 이 VM 자신에게 $h — 403 이 아니면 IP 제한 확인 (gx-setup admin-ip · caddy)"; fi
      fi
      return 0
    fi
    sleep 3
  done
  log "   시간 초과(150초): API=${api:-실패} 게임=${game:-실패} 관리자 서버=${admin:-실패} 대시보드=${adminweb:-실패}"
  return 1
}

show_logs() {
  local svc
  log "---- 컨테이너 상태 · 최근 로그 ($*)"
  docker ps -a --filter "label=com.docker.compose.project=$PROJECT" --format '   {{.Names}}  {{.Status}}  {{.Image}}' || true
  for svc in "$@"; do docker logs --tail 60 "gx-app-$svc" 2>&1 | sed "s/^/   [$svc] /" || true; done
}

# ------------------------------------------------------------------ 상태 · 로그
do_status() {
  migrate_state
  local t
  log "대상별 버전 (지금 / 전):"
  for t in game api admin; do
    [[ $t == admin && $WITH_ADMIN != 1 ]] && continue
    printf '   %-6s 지금 %-28s 프로토콜 %-4s / 전 %s\n' "$t" \
      "$(envval "$STATE/target-$t.env" GX_VERSION || true)" "$(envval "$STATE/target-$t.env" GX_PROTOCOL || true)" "$(envval "$STATE/prev-$t.env" GX_VERSION || true)"
  done
  docker ps -a --filter "label=com.docker.compose.project=$PROJECT" --format '   {{.Names}}  {{.Status}}  {{.Image}}  (시작 {{.RunningFor}})' || true
  log "API /health: $(curl -fsS --max-time 3 http://127.0.0.1:5000/health 2>/dev/null || echo '응답 없음')"
  log "DB: $(db_healthy && echo 'gx-mysql · gx-redis healthy' || echo "이상 — $(db_healthy || true)")"
  log "관리자 그림: $( [[ -f $ICON_DIR/index.json ]] && echo "$ICON_DIR ($(du -sh "$ICON_DIR" | cut -f1))" || echo "없음 (deploy-server.ps1 -Icons)")"
  log "Caddy: $(systemctl is-active caddy 2>/dev/null || echo '없음') · 디스크 여유 $(df -h --output=avail / | tail -1 | tr -d ' ')"
  if [[ -f $STATE/history.log ]]; then log "최근 배포:"; tail -n 8 "$STATE/history.log"; fi
  return 0
}
do_logs() {
  local svc=${1:-game} n=${2:-200}
  docker logs --tail "$n" "gx-app-$svc" 2>&1
}

# ------------------------------------------------------------------ 되돌리기 (대상별)
do_rollback() {
  local targets=$1 t
  migrate_state
  db_healthy >/dev/null || die "DB 컨테이너가 healthy 가 아님 ($(db_healthy || true)) — 앱을 바꾸지 않음. DB 는 손대지 말고 보고."
  local todo=""
  for t in $targets; do
    if [[ -f $STATE/prev-$t.env ]]; then todo+=" $t"; else warn "$t: 되돌릴 이전 버전이 없음 — 건너뜀"; fi
  done
  [[ -n $todo ]] || die "되돌릴 대상이 없습니다."
  for t in $todo; do
    log "되돌리기 $t: $(envval "$STATE/target-$t.env" GX_VERSION) → $(envval "$STATE/prev-$t.env" GX_VERSION)"
    up_target "$t" "$STATE/prev-$t.env"
  done
  local want=""
  [[ " $todo " == *" api "* ]] && want=$(envval "$STATE/prev-api.env" GX_PROTOCOL)
  if check_targets "${todo# }" "$want"; then
    for t in $todo; do
      mv "$STATE/prev-$t.env" "$STATE/target-$t.env.new"
      [[ -f $STATE/target-$t.env ]] && mv "$STATE/target-$t.env" "$STATE/prev-$t.env"
      mv "$STATE/target-$t.env.new" "$STATE/target-$t.env"
      echo "$(date '+%F %T') rollback [$t] → $(envval "$STATE/target-$t.env" GX_VERSION)" >> "$STATE/history.log"
    done
    log "되돌리기 완료:${todo}"
  else
    # shellcheck disable=SC2046
    show_logs $(for t in $todo; do services "$t"; done); die "되돌린 버전도 확인 실패 — 위 로그 확인"
  fi
}

# ------------------------------------------------------------------ 배포
do_deploy() {
  local ref=$1 build_only=$2 targets=$3
  log "=== GhostX 배포: $ref · 대상 [$targets] $( [[ $build_only == 1 ]] && echo '(빌드만 — 기동 없음)')"
  migrate_state

  log "== 1. 사전 검사"
  docker buildx version >/dev/null 2>&1 || die "docker buildx 없음 — gx-setup base"
  local why; why=$(db_healthy) || die "DB 컨테이너가 healthy 가 아님 ($why) — 배포하지 않음. DB 는 손대지 말고 보고."
  local avail; avail=$(df --output=avail -k / | tail -1)
  (( avail > 3*1024*1024 )) || die "디스크 여유 3GB 미만 ($(df -h --output=avail / | tail -1 | tr -d ' '))"
  if [[ $build_only != 1 ]]; then
    [[ -f $ENVF ]] || die "$ENVF 없음 — gx-setup secrets (2단계)"
    [[ $(stat -c '%a %U' "$ENVF") == "600 root" ]] || die "$ENVF 권한이 600 root 가 아님"
    local k
    for k in ConnectionStrings__GhostX Jwt__Key GameServer__PublicHost; do
      grep -Eq "^$k='.+'" "$ENVF" || die "$ENVF 에 $k 값이 없음"
    done
  fi
  log "   DB healthy · 디스크 여유 $(df -h --output=avail / | tail -1 | tr -d ' ')"

  log "== 2. 소스 받기 (git fetch → $ref)"
  [[ -d $APP/.git ]] || die "$APP 체크아웃 없음 — gx-setup base"
  git -C "$APP" fetch --quiet --prune --tags --force origin '+refs/heads/*:refs/remotes/origin/*'
  local sha=""
  if   sha=$(git -C "$APP" rev-parse -q --verify "refs/tags/$ref^{commit}" 2>/dev/null); then :
  elif sha=$(git -C "$APP" rev-parse -q --verify "refs/remotes/origin/$ref^{commit}" 2>/dev/null); then :
  elif [[ $ref =~ ^[0-9a-f]{7,40}$ ]] && sha=$(git -C "$APP" rev-parse -q --verify "$ref^{commit}" 2>/dev/null); then :
  else die "ref '$ref' 를 찾지 못함 (main · 태그 · 커밋 해시). 푸시했는지 확인."; fi
  local tag=${sha:0:12}
  local version="$ref@$tag"
  git -C "$APP" -c advice.detachedHead=false checkout --quiet --force "$sha"
  log "   커밋 $tag — $(git -C "$APP" log -1 --format='%s' "$sha" | cut -c1-80)"

  local dir=$REL/$tag
  if [[ ! -f $dir/.complete ]]; then
    rm -rf "$dir" "$dir.tmp"; mkdir -p "$dir.tmp"
    git -C "$APP" archive "$sha" server deploy data admin-server admin-web | tar -x -C "$dir.tmp"
    touch "$dir.tmp/.complete"; mv "$dir.tmp" "$dir"
  fi
  local proto
  proto=$(grep -oE 'Protocol\s*=\s*[0-9]+' "$dir/server/src/GhostX.Shared/Version.cs" | grep -oE '[0-9]+$' || true)
  [[ -n $proto ]] || die "Version.cs 에서 Protocol 을 찾지 못함"
  log "   릴리스 폴더 $dir (프로토콜 $proto, data $(find "$dir/data" -type f | wc -l)개)"

  # 프로토콜: game · api 중 한쪽만 배포하면 다른 쪽 지금 프로토콜과 같아야 함 (클라 ↔ API /health · 게임 서버가 같은 버전)
  local t other
  for t in game api; do
    [[ " $targets " == *" $t "* ]] || continue
    other=$([[ $t == game ]] && echo api || echo game)
    [[ " $targets " == *" $other "* ]] && continue
    local op; op=$(envval "$STATE/target-$other.env" GX_PROTOCOL)
    if [[ -n $op && $op != "$proto" ]]; then
      die "$t 만 배포하는데 새 프로토콜 $proto ≠ 지금 $other 프로토콜 $op — game,api 를 같이 배포하세요 (--only game,api)"
    fi
  done
  # 관리자만: 마이그레이션 없음 — 그 커밋이 기대하는 마이그레이션이 DB 에 이미 있어야 함
  if [[ " $targets " != *" game "* && " $targets " != *" api "* && $build_only != 1 ]]; then
    local pend; pend=$(pending_migrations "$dir")
    if [[ $pend == \?* ]]; then
      warn "DB 마이그레이션 기록을 읽지 못함 ($pend) — 관리자만 배포는 계속 (관리자 서버는 스키마를 바꾸지 않음)"
    elif [[ -n $pend ]]; then
      die "관리자만 배포하는데 이 커밋에 DB 에 아직 없는 마이그레이션이 있음: $pend — 먼저 api 배포 (--only api 또는 game,api)"
    else
      log "   관리자만 — DB 마이그레이션 모두 적용돼 있음 (관리자 배포는 마이그레이션을 돌리지 않음)"
    fi
  fi

  # 이 커밋의 VM 스크립트가 바뀌었으면 다음 배포부터 쓰게 설치
  local f
  for f in gx-deploy gx-setup; do
    if ! cmp -s "$dir/deploy/vm/$f.sh" "$ROOT/bin/$f"; then
      install -m 755 "$dir/deploy/vm/$f.sh" "$ROOT/bin/$f"; log "   $ROOT/bin/$f 갱신 (다음 실행부터 적용)"
    fi
  done

  log "== 3. 이미지 빌드 (대상 [$targets], VM 안 $(uname -m))"
  local t0=$SECONDS
  build_img() {   # build_img <이름> <Dockerfile> — 출력은 $STATE/build-<커밋>-<이름>.log, 실패하면 끝 40줄
    local name=$1 df=$2 blog="$STATE/build-$tag-$1.log" t1=$SECONDS
    if ! docker build --progress=plain -f "$dir/deploy/$df" -t "ghostx/$name:$tag" --label "io.ghostx.commit=$sha" "$dir" > "$blog" 2>&1; then
      tail -n 40 "$blog" >&2
      die "이미지 빌드 실패: ghostx/$name:$tag (전체 로그 $blog) — 지금 돌고 있는 앱은 그대로"
    fi
    log "   ghostx/$name:$tag ($((SECONDS - t1))초)"
  }
  local spec
  for t in $targets; do
    for spec in $(images "$t"); do build_img "${spec%%:*}" "${spec#*:}"; done
  done
  find "$STATE" -name 'build-*.log' -mtime +14 -delete 2>/dev/null || true
  log "   빌드 합계 $((SECONDS - t0))초"

  local newenv=$STATE/release-$tag.env
  cat > "$newenv" <<EOF
GX_TAG=$tag
GX_DATA=$dir/data
GX_VERSION=$version
GX_PROTOCOL=$proto
GX_COMMIT=$sha
GX_COMPOSE=$dir/deploy/vm/docker-compose.app.yml
EOF
  if [[ $build_only == 1 ]]; then
    if [[ -f $ENVF ]]; then
      local first=${targets%% *}
      if compose_target "$first" "$newenv" config --quiet; then log "   compose 설정 검사 ok"; else warn "compose 설정 검사 실패"; fi
    else
      log "   compose 설정 검사는 건너뜀 ($ENVF 아직 없음 — 2단계 gx-setup secrets 뒤)"
    fi
    docker image ls --filter "reference=ghostx/*:$tag" --format '   {{.Repository}}:{{.Tag}} {{.Size}}'
    log "=== 빌드만 끝 (기동 없음): $version [$targets]"
    return 0
  fi

  local out="(건너뜀)"
  if [[ " $targets " == *" game "* || " $targets " == *" api "* ]]; then
    log "== 4. DB 백업 (mysqldump, 읽기 전용 — game · api 가 시작할 때 마이그레이션을 적용하므로)"
    local bdir=$ROOT/backup/predeploy rp dbs
    install -d -m 700 "$bdir"
    out=$bdir/ghostx-$(date +%Y%m%d-%H%M%S)-$tag.sql.gz
    rp=$(grep '^MYSQL_ROOT_PASSWORD=' "$DBENV" | cut -d= -f2-)
    dbs=$(docker exec -e MYSQL_PWD="$rp" gx-mysql mysql -uroot -N -e "SELECT schema_name FROM information_schema.schemata WHERE schema_name NOT IN ('mysql','sys','information_schema','performance_schema')" | tr '\n' ' ')
    # shellcheck disable=SC2086
    docker exec -e MYSQL_PWD="$rp" gx-mysql mysqldump -uroot --single-transaction --routines --triggers --events --set-gtid-purged=OFF \
      --no-tablespaces --default-character-set=utf8mb4 --databases $dbs | gzip -9 > "$out.tmp"
    zcat "$out.tmp" | tail -n 1 | grep -q 'Dump completed' || { rm -f "$out.tmp"; die "백업 파일이 완전하지 않음 — 배포 중단"; }
    mv "$out.tmp" "$out"; chmod 600 "$out"
    ls -1t "$bdir"/ghostx-*.sql.gz | tail -n +11 | xargs -r rm -f
    log "   $out ($(du -h "$out" | cut -f1), DB: $dbs)"
  else
    log "== 4. DB 백업 건너뜀 (관리자만 — 마이그레이션 없음)"
  fi

  log "== 5. 교체 기동 — 대상 서비스만 (compose 프로젝트 $PROJECT, --no-deps · DB 프로젝트 ghostx-db 와 무관)"
  for t in $targets; do
    log "   $t: $(envval "$STATE/target-$t.env" GX_VERSION) → $version ($(services "$t"))"
    up_target "$t" "$newenv"
  done

  log "== 6. 확인 (대상만)"
  local want=""
  [[ " $targets " == *" api "* ]] && want=$proto
  if check_targets "$targets" "$want"; then
    for t in $targets; do
      if [[ -f $STATE/target-$t.env && $(envval "$STATE/target-$t.env" GX_TAG) != "$tag" ]]; then mv "$STATE/target-$t.env" "$STATE/prev-$t.env"; fi
      cp "$newenv" "$STATE/target-$t.env"
    done
    echo "$(date '+%F %T') deploy [$targets] $version (프로토콜 $proto) 백업 $(basename "$out")" >> "$STATE/history.log"
    cleanup
    log "=== 배포 완료: $version [$targets]"
    return 0
  fi

  # shellcheck disable=SC2046
  show_logs $(for t in $targets; do services "$t"; done)
  local back="" fresh=""
  for t in $targets; do
    if [[ -f $STATE/target-$t.env && $(envval "$STATE/target-$t.env" GX_TAG) != "$tag" ]]; then
      warn "$t 확인 실패 → 이전 버전 $(envval "$STATE/target-$t.env" GX_VERSION) 로 되돌림"
      up_target "$t" "$STATE/target-$t.env"; back+=" $t"
    else
      fresh+=" $t"
    fi
  done
  if [[ -n $fresh ]]; then
    warn "이전 버전이 없는 대상(첫 배포):$fresh → 그 컨테이너만 내림 (DB 는 그대로)"
    local ff=${fresh# }; ff=${ff%% *}
    # shellcheck disable=SC2046
    compose_target "$ff" "$newenv" rm -sf $(for t in $fresh; do services "$t"; done) || true
  fi
  if [[ -n $back ]]; then
    local wantb=""
    [[ " $back " == *" api "* ]] && wantb=$(envval "$STATE/target-api.env" GX_PROTOCOL)
    if check_targets "${back# }" "$wantb"; then
      echo "$(date '+%F %T') FAILED [$targets] $version → 되돌림:$back" >> "$STATE/history.log"
      die "배포 실패 — 이전 버전으로 되돌렸습니다:$back (위 로그 확인). 마이그레이션이 적용됐을 수 있음, 백업: $out"
    fi
    # shellcheck disable=SC2046
    show_logs $(for t in $back; do services "$t"; done)
    die "배포 실패 + 되돌린 버전도 확인 실패:$back — 위 로그 확인. 백업: $out"
  fi
  echo "$(date '+%F %T') FAILED [$targets] $version (첫 배포, 내림)" >> "$STATE/history.log"
  die "배포 실패 — 위 로그 확인. 백업: $out"
}

# 지난 릴리스 정리: 어느 대상이든 지금 · 전 버전이 쓰는 것 + 최근 KEEP 개만 남김 (폴더 · ghostx 이미지). 다른 이미지 · DB 이미지는 건드리지 않음
cleanup() {
  local keep_tags=" " f t
  for f in "$STATE"/target-*.env "$STATE"/prev-*.env; do
    [[ -f $f ]] && keep_tags+="$(envval "$f" GX_TAG) "
  done
  local d n=0
  while IFS= read -r d; do
    t=$(basename "$d")
    if [[ $keep_tags == *" $t "* ]]; then continue; fi
    n=$((n + 1))
    (( n <= KEEP )) && continue
    rm -rf "$d"; rm -f "$STATE/release-$t.env"
    docker image rm "ghostx/game:$t" "ghostx/api:$t" "ghostx/admin:$t" "ghostx/adminweb:$t" >/dev/null 2>&1 || true
    log "   정리: 릴리스 $t"
  done < <(ls -1dt "$REL"/*/ 2>/dev/null | sed 's:/$::')
  docker image prune -f --filter "label=io.ghostx.commit" >/dev/null 2>&1 || true
}

# ------------------------------------------------------------------ 인자
ONLY=""; BO=0; ACTION=""; REF=""; LOGARGS=()
while (( $# )); do
  case $1 in
    --status) ACTION=status ;;
    --rollback) ACTION=rollback ;;
    --logs) ACTION=logs; shift; LOGARGS=("$@"); break ;;
    --only) shift; ONLY=${1:-}; [[ -n $ONLY ]] || die "--only 뒤에 대상 (game · api · admin)" ;;
    --only=*) ONLY=${1#--only=} ;;
    --build-only) BO=1 ;;
    -h|--help) sed -n '2,32p' "$0"; exit 2 ;;
    -*) die "알 수 없는 옵션: $1" ;;
    *) [[ -z $REF ]] || die "ref 가 둘: $REF $1"; REF=$1 ;;
  esac
  shift
done

case $ACTION in
  status) do_status ;;
  logs) do_logs "${LOGARGS[@]}" ;;
  rollback) do_rollback "$(parse_targets "$ONLY")" ;;
  *)
    [[ -n $REF ]] || { sed -n '2,32p' "$0"; exit 2; }
    do_deploy "$REF" "$BO" "$(parse_targets "$ONLY")"
    ;;
esac
