-- 036 — B안 경험치 곡선 적용 (2026-11-30 사용자 확정 · 2026-12-04 착수 결정). 근거 01.Rebuild/00.설계/미션별_적정_레벨.md §4 · §5, 원인 분석 경험치_과속_원인분석_2026-12-04.md
--  새 data(같은 릴리스): exp.csv Lv13 부터 × (L ÷ 12) 곡선 · Lv50~59 는 × 1.7 더(12-04 후속 §6)(tools/data/gen_exp.py) · tuning exp.mob_k 15 → 4 · monsters.csv exp ÷ 15 × 4 · mission.exp_perfect_pct 60 → 30.
--  dataVersion 이 바뀌므로 클라 릴리스와 같이 배포 (서버 단독 배포 금지). game 이 먼저 바뀌고(gx-deploy ALL_TARGETS "game api") 배포 종료 안내로 모두 나간 뒤 적용됨.
--
-- 1) 기존 캐릭터 경험치 보정 (§4-7 방침): character.exp = "지금 레벨 안에서 모은 양". Lv13 이상은 필요량이 × L/12 (반올림) 로 늘어 → exp × L/12 내림.
--    레벨은 그대로, 레벨 안 진행 비율 유지. exp < 예전 필요량이면 새 exp < 새 필요량 (L/12 > 1) → 레벨이 깎이거나 오르지 않음. Lv1~12 · 만렙 60(exp 0)은 그대로.
--    아래 3) 의 세 캐릭터도 여기서 먼저 바뀌지만 3) 명령이 레벨 · 경험치를 다시 정함.
--    12-04 후속(같은 릴리스, 미션 23~37 원작 권고 레벨 — 미션별_적정_레벨.md §6): exp.csv Lv50~59 는 × L/12 에 × 1.7 더 → 그 레벨은 exp × L × 17 / 120 내림.
UPDATE `character` SET exp = FLOOR(exp * level / 12) WHERE level >= 13 AND level < 50 AND exp > 0;
UPDATE `character` SET exp = FLOOR(exp * level * 17 / 120) WHERE level >= 50 AND level < 60 AND exp > 0;

-- 2) 운영값 exp.mult 0.475(11-30 임시값) → 1.0 복귀 (사용자 결정 12-04 — 요괴병기 성장 감속도 풀림). csv 기본값 = 1 이므로 덮어쓴 줄을 지움 + 변경 이력.
--    게임 서버는 이 마이그레이션 뒤 시작할 때 live_override 를 읽음 (GameServerApp → GameWorld.LoadOverridesAtStartAsync).
INSERT INTO live_override_log (setting_key, old_value, new_value, admin_login)
    SELECT setting_key, value, NULL, 'migration-036' FROM live_override WHERE setting_key = 'exp.mult';
DELETE FROM live_override WHERE setting_key = 'exp.mult';

-- 3) 앞서 나간 세 캐릭터 레벨 조정 (사용자 결정 12-04): 미션 진행도까지 B안 · exp.mult 1.0 · 결과 30% 로 일반 플레이(그 구간 일반 퀘스트 포함)했을 때 레벨로.
--    시뮬레이션 표 = 미션별_적정_레벨.md §5-3. 스탯 · 스킬트리(캐릭터 패시브)가 새 레벨 포인트를 넘으면 초기화, 초기화 남은 횟수 유지 = 게임 서버 규칙
--    Shared LevelAdjustRules (명령 CHAR_LEVEL_ADJUST, GameWorld.LevelAdjust.cs) — SQL 로 다 하지 않는 이유: 패시브 초기화 때 요괴병기 스킬 마스터리 단계 되돌리기(StripMastery)가 데이터 표를 봄.
--    게임 서버 폴러가 시작 뒤 5초 안에 실행 → server_command.result 에 바뀐 값 기록. 이름 · 번호가 둘 다 맞고 지금 레벨이 목표보다 높을 때만 넣음.
--    백수의왕사자(char 6): 미션 1~15 클리어 · 16 진행 → Lv31 (미션 16 진입 31 · 적정 31~32), 경험치 0
--    밤새서배포함(char 5): 미션 1~5 클리어 → Lv15 (미션 6 진입 15 · 적정 15~16), 경험치 58,663 (15.29)
--    모더니아(char 8): 미션 1~4 클리어(5 · 6 진행 중, 7 은 파티로 클리어) → Lv13 (미션 5 진입 13 · 적정 13~14), 경험치 32,067 (13.23)
INSERT INTO server_command (type, account_id, char_id, payload)
    SELECT 'CHAR_LEVEL_ADJUST', c.account_id, c.char_id,
           JSON_OBJECT('level', t.lv, 'exp', t.ex, 'reason', 'B안 경험치 곡선 — 미션 진행도 레벨 (migration 036)')
    FROM `character` c
    JOIN (SELECT 6 AS cid, '백수의왕사자' AS nm, 31 AS lv, 0 AS ex
          UNION ALL SELECT 5, '밤새서배포함', 15, 58663
          UNION ALL SELECT 8, '모더니아', 13, 32067) t
      ON c.char_id = t.cid AND c.name = t.nm
    WHERE c.deleted_at IS NULL AND c.level > t.lv;
