#!/usr/bin/env bash
# GhostX VM 배포 스크립트 — DEPLOY 2026-11-30. VM 에는 /opt/ghostx/bin/gx-deploy 로 설치됨(gx-setup base).
# 내 PC 에서는 deploy/deploy-server.ps1 이 ssh 로 부른다 (tools/dist/release.ps1 ④ 도 그것을 부름).
#
#   sudo gx-deploy <ref> [--build-only]   ref = main(=origin/main) · 태그(v0.0.2-beta) · 커밋 해시
#   sudo gx-deploy --rollback             바로 전 릴리스로 되돌림
#   sudo gx-deploy --status               지금 · 전 릴리스, 컨테이너, /health
#   sudo gx-deploy --logs [game|api|admin|adminweb] [줄 수]
#
# 배포 순서: 잠금 → 사전 검사(app.env · DB 컨테이너 healthy · 디스크) → git fetch → ref 를 커밋으로
#   → /opt/ghostx/releases/<커밋12> 에 그 커밋의 server · deploy · data · admin-server · admin-web 을 풀기(git archive)
#   → 이미지 빌드 ghostx/{game,api,admin,adminweb}:<커밋12> (VM 안 arm64)        ← --build-only 는 여기까지 (기동 없음)
#   → DB 백업(mysqldump, 읽기 전용) /opt/ghostx/backup/predeploy/
#   → compose 프로젝트 ghostx-app 교체 기동 (DB 프로젝트 ghostx-db 는 건드리지 않음)
#   → 확인: API /health status ok · 프로토콜 = 그 커밋의 GxVersion.Protocol, 게임 7777 접속, (관리자 7900 응답), Caddy https(경고만)
#   → 실패하면 로그 출력 후 이전 릴리스로 되돌림(이미지 · data 폴더가 남아 있음). 처음 배포라 이전이 없으면 새 앱 컨테이너만 내림.
# 주의: 게임 서버 · API 가 시작할 때 DB 마이그레이션(DbUp, 앞으로만)을 적용한다 → 되돌려도 스키마는 그대로. 필요하면 위 백업으로 손 복구.
set -Eeuo pipefail

ROOT=/opt/ghostx
APP=$ROOT/app
REL=$ROOT/releases
STATE=$ROOT/state
ENVF=/etc/ghostx/app.env
CONF=/etc/ghostx/deploy.conf
PROJECT=ghostx-app
DBENV=$ROOT/db/.env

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

mkdir -p "$STATE"; chmod 700 "$STATE"
exec 9>"$STATE/deploy.lock"
flock -n 9 || die "다른 배포가 진행 중입니다 ($STATE/deploy.lock)."

# ------------------------------------------------------------------ 공용
# compose <release.env> <compose 인자...> — release.env 에 GX_TAG · GX_DATA · GX_VERSION · GX_COMPOSE
compose() {
  local envf=$1; shift
  local file
  file=$(grep '^GX_COMPOSE=' "$envf" | cut -d= -f2-)
  [[ -f $file ]] || die "compose 파일 없음: $file"
  local prof=()
  [[ $WITH_ADMIN == 1 ]] && prof=(--profile admin)
  docker compose -p "$PROJECT" -f "$file" --env-file "$envf" "${prof[@]}" "$@"
}
envval() { grep "^$2=" "$1" | cut -d= -f2-; }

db_healthy() {
  local c s
  for c in gx-mysql gx-redis; do
    s=$(docker inspect -f '{{.State.Health.Status}}' "$c" 2>/dev/null || echo "없음")
    [[ $s == healthy ]] || { echo "$c=$s"; return 1; }
  done
  return 0
}

# 확인: API /health · 게임 7777 · (관리자 7900). 성공 0, 실패 1. $1 = 기대 프로토콜(비면 확인 안 함)
check_health() {
  local want=${1:-} deadline=$((SECONDS + 150)) api="" game="" admin="" adminweb="" body proto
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
    if [[ $WITH_ADMIN == 1 && -z $admin ]]; then
      local code
      code=$(curl -s -o /dev/null -w '%{http_code}' --max-time 3 http://127.0.0.1:7900/v3/api-docs 2>/dev/null || true)
      if [[ $code != "000" && -n $code ]]; then admin="ok"; log "   관리자 서버 7900 응답 ok (HTTP $code)"; fi
    fi
    if [[ $WITH_ADMIN == 1 && -z $adminweb ]]; then
      local wcode
      wcode=$(curl -s -o /dev/null -w '%{http_code}' --max-time 3 http://127.0.0.1:3000/login 2>/dev/null || true)
      if [[ $wcode != "000" && -n $wcode ]]; then adminweb="ok"; log "   관리자 대시보드 3000 응답 ok (HTTP $wcode)"; fi
    fi
    if [[ -n $api && -n $game && ( $WITH_ADMIN != 1 || ( -n $admin && -n $adminweb ) ) ]]; then
      local h
      h=$(curl -sS -o /dev/null -w '%{http_code}' --max-time 8 --resolve "$DOMAIN:443:127.0.0.1" "https://$DOMAIN/health" 2>/dev/null || true)
      if [[ $h == 200 ]]; then log "   Caddy https://$DOMAIN/health 200"; else warn "Caddy https://$DOMAIN/health 응답 $h — Caddyfile 적용(gx-setup caddy) · 인증서 발급 확인 (journalctl -u caddy)"; fi
      if [[ $WITH_ADMIN == 1 ]]; then
        # VM 자신(127.0.0.1)은 허용 IP 가 아니므로 403 이 나와야 정상 = IP 제한이 걸려 있다는 확인
        h=$(curl -sS -o /dev/null -w '%{http_code}' --max-time 8 --resolve "admin.$DOMAIN:443:127.0.0.1" "https://admin.$DOMAIN/" 2>/dev/null || true)
        if [[ $h == 403 ]]; then log "   Caddy https://admin.$DOMAIN 허용 IP 외 403 (제한 정상)"; else warn "Caddy https://admin.$DOMAIN 이 VM 자신에게 $h — 403 이 아니면 IP 제한 확인 (gx-setup admin-ip · caddy)"; fi
      fi
      return 0
    fi
    sleep 3
  done
  log "   시간 초과(150초): API=${api:-실패} 게임=${game:-실패}$( [[ $WITH_ADMIN == 1 ]] && echo " 관리자 서버=${admin:-실패} 대시보드=${adminweb:-실패}")"
  return 1
}

show_logs() {
  local envf=$1
  log "---- 컨테이너 상태 · 최근 로그"
  compose "$envf" ps -a || true
  compose "$envf" logs --no-color --tail 60 || true
}

# ------------------------------------------------------------------ 상태 · 로그
do_status() {
  log "지금: $( [[ -f $STATE/current.env ]] && envval "$STATE/current.env" GX_VERSION || echo '없음')  /  전: $( [[ -f $STATE/previous.env ]] && envval "$STATE/previous.env" GX_VERSION || echo '없음')"
  if [[ -f $STATE/current.env ]]; then compose "$STATE/current.env" ps -a || true; fi
  log "API /health: $(curl -fsS --max-time 3 http://127.0.0.1:5000/health 2>/dev/null || echo '응답 없음')"
  log "DB: $(db_healthy && echo 'gx-mysql · gx-redis healthy' || echo "이상 — $(db_healthy || true)")"
  log "Caddy: $(systemctl is-active caddy 2>/dev/null || echo '없음') · 디스크 여유 $(df -h --output=avail / | tail -1 | tr -d ' ')"
  if [[ -f $STATE/history.log ]]; then log "최근 배포:"; tail -n 5 "$STATE/history.log"; fi
  return 0
}
do_logs() {
  local svc=${1:-game} n=${2:-200}
  docker logs --tail "$n" "gx-app-$svc" 2>&1
}

# ------------------------------------------------------------------ 되돌리기
do_rollback() {
  [[ -f $STATE/previous.env ]] || die "되돌릴 이전 릴리스가 없습니다."
  local cur=$STATE/current.env prev=$STATE/previous.env
  log "되돌리기: $(envval "$cur" GX_VERSION 2>/dev/null || echo '?') → $(envval "$prev" GX_VERSION)"
  db_healthy >/dev/null || die "DB 컨테이너가 healthy 가 아님 ($(db_healthy || true)) — 앱을 바꾸지 않음. DB 는 손대지 말고 보고."
  compose "$prev" up -d --remove-orphans
  [[ $WITH_ADMIN == 1 ]] || docker rm -f gx-app-admin gx-app-adminweb >/dev/null 2>&1 || true
  if check_health "$(envval "$prev" GX_PROTOCOL)"; then
    cp "$cur" "$STATE/rolledback.env" 2>/dev/null || true
    mv "$prev" "$STATE/current.env.new"; [[ -f $cur ]] && mv "$cur" "$prev"; mv "$STATE/current.env.new" "$cur"
    echo "$(date '+%F %T') rollback → $(envval "$cur" GX_VERSION)" >> "$STATE/history.log"
    log "되돌리기 완료: $(envval "$cur" GX_VERSION)"
  else
    show_logs "$prev"; die "되돌린 릴리스도 확인 실패 — 위 로그 확인"
  fi
}

# ------------------------------------------------------------------ 배포
do_deploy() {
  local ref=$1 build_only=$2
  log "=== GhostX 배포: $ref $( [[ $build_only == 1 ]] && echo '(빌드만 — 기동 없음)')"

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

  # 이 커밋의 VM 스크립트가 바뀌었으면 다음 배포부터 쓰게 설치
  local f
  for f in gx-deploy gx-setup; do
    if ! cmp -s "$dir/deploy/vm/$f.sh" "$ROOT/bin/$f"; then
      install -m 755 "$dir/deploy/vm/$f.sh" "$ROOT/bin/$f"; log "   $ROOT/bin/$f 갱신 (다음 실행부터 적용)"
    fi
  done

  log "== 3. 이미지 빌드 (VM 안 $(uname -m))"
  local t0=$SECONDS
  build_img() {   # build_img <이름> <Dockerfile> — 출력은 $STATE/build-<커밋>-<이름>.log, 실패하면 끝 40줄
    local name=$1 df=$2 blog="$STATE/build-$tag-$1.log" t1=$SECONDS
    if ! docker build --progress=plain -f "$dir/deploy/$df" -t "ghostx/$name:$tag" --label "io.ghostx.commit=$sha" "$dir" > "$blog" 2>&1; then
      tail -n 40 "$blog" >&2
      die "이미지 빌드 실패: ghostx/$name:$tag (전체 로그 $blog) — 지금 돌고 있는 앱은 그대로"
    fi
    log "   ghostx/$name:$tag ($((SECONDS - t1))초)"
  }
  build_img game gameserver.Dockerfile
  build_img api api.Dockerfile
  if [[ $WITH_ADMIN == 1 ]]; then build_img admin admin.Dockerfile; build_img adminweb adminweb.Dockerfile; fi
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
      if compose "$newenv" config --quiet; then log "   compose 설정 검사 ok"; else warn "compose 설정 검사 실패"; fi
    else
      log "   compose 설정 검사는 건너뜀 ($ENVF 아직 없음 — 2단계 gx-setup secrets 뒤)"
    fi
    docker image ls --filter "reference=ghostx/*:$tag" --format '   {{.Repository}}:{{.Tag}} {{.Size}}'
    log "=== 빌드만 끝 (기동 없음): $version"
    return 0
  fi

  log "== 4. DB 백업 (mysqldump, 읽기 전용)"
  local bdir=$ROOT/backup/predeploy out rp dbs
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

  log "== 5. 교체 기동 (compose 프로젝트 $PROJECT — DB 프로젝트 ghostx-db 와 무관)"
  local cur=$STATE/current.env prev=$STATE/previous.env
  [[ -f $cur ]] && log "   지금 $(envval "$cur" GX_VERSION) → 새 $version"
  compose "$newenv" up -d --remove-orphans
  [[ $WITH_ADMIN == 1 ]] || docker rm -f gx-app-admin gx-app-adminweb >/dev/null 2>&1 || true

  log "== 6. 확인"
  if check_health "$proto"; then
    if [[ -f $cur && $(envval "$cur" GX_TAG) != "$tag" ]]; then mv "$cur" "$prev"; fi
    cp "$newenv" "$cur"
    echo "$(date '+%F %T') deploy $version (프로토콜 $proto) 백업 $(basename "$out")" >> "$STATE/history.log"
    cleanup "$tag"
    log "=== 배포 완료: $version · https://$DOMAIN · 게임 $DOMAIN:7777"
    return 0
  fi

  show_logs "$newenv"
  if [[ -f $cur && $(envval "$cur" GX_TAG) != "$tag" ]]; then
    warn "새 릴리스 확인 실패 → 이전 릴리스 $(envval "$cur" GX_VERSION) 로 되돌림"
    compose "$cur" up -d --remove-orphans
    if check_health "$(envval "$cur" GX_PROTOCOL)"; then
      echo "$(date '+%F %T') FAILED $version → 되돌림 $(envval "$cur" GX_VERSION)" >> "$STATE/history.log"
      die "배포 실패 — 이전 릴리스로 되돌렸습니다 (위 로그 확인). 마이그레이션이 적용됐을 수 있음, 백업: $out"
    fi
    show_logs "$cur"
    die "배포 실패 + 되돌린 릴리스도 확인 실패 — 위 로그 확인. 백업: $out"
  fi
  warn "이전 릴리스가 없음(첫 배포) → 새 앱 컨테이너만 내림 (DB 는 그대로)"
  compose "$newenv" down || true
  echo "$(date '+%F %T') FAILED $version (첫 배포, 앱 내림)" >> "$STATE/history.log"
  die "배포 실패 — 위 로그 확인. 백업: $out"
}

# 지난 릴리스 정리: 지금 · 전 릴리스 + 최근 KEEP 개만 남김 (폴더 · ghostx 이미지). 다른 이미지 · DB 이미지는 건드리지 않음
cleanup() {
  local keep_tags=" $1 "
  [[ -f $STATE/previous.env ]] && keep_tags+="$(envval "$STATE/previous.env" GX_TAG) "
  local d n=0
  while IFS= read -r d; do
    local t; t=$(basename "$d")
    if [[ $keep_tags == *" $t "* ]]; then continue; fi
    n=$((n + 1))
    (( n <= KEEP )) && continue
    rm -rf "$d"; rm -f "$STATE/release-$t.env"
    docker image rm "ghostx/game:$t" "ghostx/api:$t" "ghostx/admin:$t" "ghostx/adminweb:$t" >/dev/null 2>&1 || true
    log "   정리: 릴리스 $t"
  done < <(ls -1dt "$REL"/*/ 2>/dev/null | sed 's:/$::')
  docker image prune -f --filter "label=io.ghostx.commit" >/dev/null 2>&1 || true
}

case "${1:-}" in
  --status) do_status ;;
  --logs) shift; do_logs "${1:-game}" "${2:-200}" ;;
  --rollback) do_rollback ;;
  ""|-h|--help) sed -n '2,20p' "$0"; exit 2 ;;
  -*) die "알 수 없는 옵션: $1" ;;
  *)
    ref=$1; shift
    bo=0
    [[ ${1:-} == --build-only ]] && bo=1
    do_deploy "$ref" "$bo"
    ;;
esac
