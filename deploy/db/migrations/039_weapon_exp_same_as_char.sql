-- 039 — 요괴병기 경험치 = 캐릭터와 같은 양 · 같은 표 + 요괴병기 레벨 하향 (2026-12-05 사용자 결정). 근거 01.Rebuild/00.설계/미션별_적정_레벨.md §8
--  새 data(같은 릴리스): weapon_exp.csv = exp.csv 와 같은 표 (tools/data/gen_weapon_levels.py), 서버 처치 몫 = 캐릭터 처치 몫 그대로(÷ exp.mob_k 없앰 — GameWorld.Combat.GiveExp).
--  dataVersion 이 바뀌므로 클라 릴리스와 같이 배포 (서버 단독 배포 금지).
--
-- 1) 기존 요괴병기 경험치 보정: character_item.arm_exp = "지금 레벨 안에서 모은 양". 표가 예전 50 × L^1.8 → exp.csv 로 커지므로
--    × 새 필요량 ÷ 예전 필요량 내림 → 레벨 그대로 · 레벨 안 진행 비율 유지 (migration 036 캐릭터 보정과 같은 방식). Lv59(최고) · arm_exp 0 은 그대로.
UPDATE character_item i
  JOIN (
          SELECT 1 AS lv, 50 AS old_need, 1250 AS new_need
          UNION ALL SELECT 2, 170, 4250
          UNION ALL SELECT 3, 360, 9000
          UNION ALL SELECT 4, 610, 15250
          UNION ALL SELECT 5, 910, 22750
          UNION ALL SELECT 6, 1260, 31500
          UNION ALL SELECT 7, 1660, 41500
          UNION ALL SELECT 8, 2110, 52750
          UNION ALL SELECT 9, 2610, 65250
          UNION ALL SELECT 10, 3150, 78750
          UNION ALL SELECT 11, 3750, 93750
          UNION ALL SELECT 12, 4380, 109500
          UNION ALL SELECT 13, 5060, 137042
          UNION ALL SELECT 14, 5780, 168583
          UNION ALL SELECT 15, 6550, 204688
          UNION ALL SELECT 16, 7350, 245000
          UNION ALL SELECT 17, 8200, 290417
          UNION ALL SELECT 18, 9090, 340875
          UNION ALL SELECT 19, 10020, 396625
          UNION ALL SELECT 20, 10990, 457917
          UNION ALL SELECT 21, 11990, 524563
          UNION ALL SELECT 22, 13040, 597667
          UNION ALL SELECT 23, 14130, 677063
          UNION ALL SELECT 24, 15250, 762500
          UNION ALL SELECT 25, 16420, 855208
          UNION ALL SELECT 26, 17620, 954417
          UNION ALL SELECT 27, 18850, 1060313
          UNION ALL SELECT 28, 20130, 1174250
          UNION ALL SELECT 29, 21440, 1295333
          UNION ALL SELECT 30, 22790, 1424375
          UNION ALL SELECT 31, 24180, 1561625
          UNION ALL SELECT 32, 25600, 1706667
          UNION ALL SELECT 33, 27060, 1860375
          UNION ALL SELECT 34, 28550, 2022292
          UNION ALL SELECT 35, 30080, 2193333
          UNION ALL SELECT 36, 31650, 2373750
          UNION ALL SELECT 37, 33250, 2563021
          UNION ALL SELECT 38, 34880, 2761333
          UNION ALL SELECT 39, 36550, 2969688
          UNION ALL SELECT 40, 38250, 3187500
          UNION ALL SELECT 41, 39990, 3415813
          UNION ALL SELECT 42, 41770, 3654875
          UNION ALL SELECT 43, 43570, 3903146
          UNION ALL SELECT 44, 45410, 4162583
          UNION ALL SELECT 45, 47290, 4433438
          UNION ALL SELECT 46, 49200, 4715000
          UNION ALL SELECT 47, 51140, 5007458
          UNION ALL SELECT 48, 53110, 5311000
          UNION ALL SELECT 49, 55120, 5626833
          UNION ALL SELECT 50, 57160, 10122083
          UNION ALL SELECT 51, 59240, 10700225
          UNION ALL SELECT 52, 61340, 11296783
          UNION ALL SELECT 53, 63480, 11915725
          UNION ALL SELECT 54, 65660, 12557475
          UNION ALL SELECT 55, 67860, 13218563
          UNION ALL SELECT 56, 70100, 13903167
          UNION ALL SELECT 57, 72370, 14609694
          UNION ALL SELECT 58, 74670, 15338463
       ) t ON i.arm_level = t.lv
   SET i.arm_exp = FLOOR(i.arm_exp * t.new_need / t.old_need)
 WHERE i.arm_exp > 0;

-- 2) 요괴병기 레벨 하향 확인 (사용자 결정 12-05): 백수의왕사자(6) · 모더니아(8) · 밤새서배포함(5) 는 12-05 운영 DB 에 직접 적용함
--    (백업 · 되돌리기 = 워크스페이스 04.DB_백업/20261205-요괴병기레벨). 같은 규칙(Shared WeaponLevelAdjustRules)을 서버 명령으로 한 번 더 돌려
--    배포 시점 값으로 다시 확인 → 바꿀 게 없으면 「바꾼 것 없음」, 그 사이 다시 넘었으면 내림. 결과 = server_command.result · 게임 로그 「요괴병기 레벨 조정」.
--    앞으로 캐릭터 레벨을 내리는 CHAR_LEVEL_ADJUST 는 요괴병기도 같이 처리함(GameWorld.LevelAdjust.cs). 이름 · 번호가 둘 다 맞을 때만 넣음.
INSERT INTO server_command (type, account_id, char_id, payload)
    SELECT 'CHAR_ARM_LEVEL_ADJUST', c.account_id, c.char_id,
           JSON_OBJECT('reason', '요괴병기 레벨 하향 — 캐릭터 레벨에 맞춤 (migration 039)')
    FROM `character` c
    JOIN (SELECT 6 AS cid, '백수의왕사자' AS nm
          UNION ALL SELECT 8, '모더니아'
          UNION ALL SELECT 5, '밤새서배포함') t
      ON c.char_id = t.cid AND c.name = t.nm
    WHERE c.deleted_at IS NULL;
