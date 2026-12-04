using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace GhostX.Shared.Data
{
    /// <summary>
    /// 리메이크 조정값 (data/tuning.csv — 원작에 숫자가 없어 정한 값, 사용자가 플레이하며 고침). 근거 01.Rebuild/00.설계/09-결정_적용_수치.md
    /// 아이템 강화(리매 강화) · 증폭옥 등급 확률 · BP상점 추가 품목 값.
    /// </summary>
    public sealed class TuningDef
    {
        /// <summary>장비 등급(2 고급 ~ 5 전설) → 강화 시도 가능 횟수 (내구력)</summary>
        public Dictionary<int, int> EnchantDurability { get; } = new Dictionary<int, int>();
        /// <summary>n 번째 시도 성공률(%) — 인덱스 0 = 1번째. 표보다 많이 시도하면 마지막 값</summary>
        public List<int> EnchantRates { get; } = new List<int>();
        public int EnchantUpPct { get; set; }
        public int EnchantDownPct { get; set; }
        public bool EnchantAllowNegative { get; set; }
        /// <summary>증폭옥 등급 1~5 확률(%) — 인덱스 0 = 하급</summary>
        public int[] JewelGradePct { get; } = new int[5];
        public long JewelCost { get; set; }
        /// <summary>캐릭터 경험치 배수 k (사용자 결정 2026-11-28 = 15) — exp.csv · monsters.csv exp 는 생성기가 이미 곱해 둠</summary>
        public int ExpK { get; set; } = 1;
        /// <summary>몬스터 처치 경험치 배수 (tuning.csv exp.mob_k — 2026-11-30 피드백 19 B: 레벨 표 k 25 와 따로 15 → 2026-12-04 B안 적용 4). 요괴병기 경험치는 12-05 부터 처치 경험치와 같은 양(이것으로 나누지 않음 — 원작 「같은 양 · 같은 식」)</summary>
        public int MobExpK { get; set; } = 0;
        /// <summary>BP상점 추가 품목 → 값 (gen_npcs.py 가 npc_shops.csv 에 넣음 — 서버는 검사만)</summary>
        public Dictionary<int, int> BpShop { get; } = new Dictionary<int, int>();
        /// <summary>mission.* = 미션 점수 · 결과 EXP (MISSION, 09 문서 M1 · M2 — MissionRules.Score · Exp). −1 = 파일에 없음(검사기가 잡음)</summary>
        public MissionTuning Mission { get; } = new MissionTuning();
        /// <summary>drop.* = 드롭 상자 시간 · 자동 줍기 (QA-35 — DropPickupRules, 원작 값 + 사용자 지정 반경). −1 = 파일에 없음(검사기가 잡음)</summary>
        public int DropPopMs { get; set; } = -1;
        public int DropPopDelayMsPerM { get; set; } = -1;
        public int DropPickupRangeCm { get; set; } = -1;
        public int DropPickupHeightCm { get; set; } = -1;
        public int DropSuckMs { get; set; } = -1;
        /// <summary>drop.instant_pick 1 = 처치 순간 막타 캐릭터 몫으로 바로 (QA-45 사용자 지정 — 이벤트 방식), 0 = 원작식 근접 자동 줍기. −1 = 없음</summary>
        public int DropInstantPick { get; set; } = -1;
        /// <summary>basic.* = 기본 공격 타격 범위 (QA-46 — BasicAttackRules, 원작 서버 유실로 원작 숫자 없음). 각도 −1 = 파일에 없음(검사기가 잡음)</summary>
        public int BasicArcDeg { get; set; } = -1;
        /// <summary>0 = 범위 안 전부</summary>
        public int BasicMaxTargets { get; set; } = -1;
        /// <summary>basic.overlap_cm = 몸 겹침 거리(cm) — 이 안의 몬스터는 기본 공격 · 스킬 방향과 상관없이 맞음 (피드백 #35, 원작 숫자 없음). −1 = 없음</summary>
        public int BasicOverlapCm { get; set; } = -1;
        /// <summary>skill.max_targets = 요괴병기 스킬 한 타에 맞는 최대 몬스터 수 — 0 = 범위 안 전부 (피드백 #35, 원작 스킬 패킷 0xc1f 에 대상 목록 없음 · 원작 숫자 없음). −1 = 없음</summary>
        public int SkillMaxTargets { get; set; } = -1;
        /// <summary>basic.hit_at_pct = 기본 공격 · 대쉬 공격(한 타) 타격 시점 — 0 = 원작 sap atk 시각(QA-55 메인 결정 기본), 1~100 = 그 동작 길이의 %. −1 = 없음</summary>
        public int BasicHitAtPct { get; set; } = -1;
        /// <summary>skill.after_ms = 스킬(대쉬 공격 포함)을 쓴 뒤 다음 행동(기본 공격 · 스킬 · 이동 · 점프)까지 잠금 ms (QA-54 사용자 지정 500 — 원작은 동작 끝까지). −1 = 없음</summary>
        public int SkillAfterMs { get; set; } = -1;
        /// <summary>skill.dmg_pct = 요괴병기 스킬 데미지 배율 % (기본 공격 · 대쉬 공격 3001~3007 제외) — 피드백 9 후속 2026-11-30 사용자 「스킬은 기본공격보다 많이」. −1 = 없음(검사 오류)</summary>
        public int SkillDmgPct { get; set; } = -1;
        /// <summary>basic.dmg_pct = 기본 공격 계열(3001~3007 — 기본 · 점프 · 대쉬 연타 · 잡고 치기) 데미지 배율 % (#12 12-02 사용자 확정 400). −1 = 없음(검사 오류)</summary>
        public int BasicDmgPct { get; set; } = -1;
        /// <summary>skill.falloff_min_pct = 요괴병기 스킬 범위 끝 데미지 배율 % — 캐릭터 위치 100 → 범위 끝 이 값까지 직선 감소 (#14 12-02 사용자 확정 40, 100 = 감소 없음). −1 = 없음(검사 오류)</summary>
        public int SkillFalloffMinPct { get; set; } = -1;
        /// <summary>
        /// combat.player_var_min_pct · max_pct = 플레이어가 주는 피해 편차 % (#25 12-02 사용자 확정 80 ~ 120 · 예전 90 ~ 110 상수),
        /// combat.mob_var_min_pct · max_pct = 몬스터가 주는 피해 편차 % (80 ~ 100 — 최대 1.0배). DamageVarianceRules. live_override 로 덮어씀. −1 = 없음(검사 오류)
        /// </summary>
        public int PlayerVarMinPct { get; set; } = -1;
        public int PlayerVarMaxPct { get; set; } = -1;
        public int MobVarMinPct { get; set; } = -1;
        public int MobVarMaxPct { get; set; } = -1;
    }

    /// <summary>미션 점수식 가중치 · 시간 기준 · 결과 EXP 비율 (data/tuning.csv mission.*)</summary>
    public sealed class MissionTuning
    {
        public int ScoreKill { get; set; } = -1;
        public int ScoreBoss { get; set; } = -1;
        public int ScoreTime { get; set; } = -1;
        public int ScoreCombo { get; set; } = -1;
        public int ScoreNoDeath { get; set; } = -1;
        public int ScoreDeath { get; set; } = -1;
        public int ScoreRound { get; set; } = -1;
        public int ComboFull { get; set; } = -1;
        public int DefaultScore { get; set; } = -1;
        public int TimeFullPct { get; set; } = -1;
        public int TimeZeroPct { get; set; } = -1;
        public int SecPerMob { get; set; } = -1;
        public int ExpCompletePct { get; set; } = -1;
        public int ExpPerfectPct { get; set; } = -1;
        /// <summary>
        /// mission.overlevel_pct = 미션 안 권장 레벨(cap_level) 초과 1레벨마다 플레이어가 주는 피해 감소 % (이슈 #16 사용자 결정 12-02 · 3, 원작에 없음).
        /// live_override 로 덮어씀(RuntimeSettings.TuningPct). −1 = 없음(검사 오류)
        /// </summary>
        public int OverLevelPct { get; set; } = -1;
        /// <summary>mission.overlevel_min_pct = 위 감소의 바닥 % (이슈 #16 · 70 = 아무리 넘어도 70% 아래로는 안 내려감). −1 = 없음(검사 오류)</summary>
        public int OverLevelMinPct { get; set; } = -1;
    }

    /// <summary>요괴병기 패시브 효과 종류 (원작 설명의 조건 · 버프 종류 — 20-요괴병기_패시브_스킬.md)</summary>
    public enum ArmPassiveKind
    {
        /// <summary>공격 시 · 크리티컬 +value%p (원작 버프 16001~3)</summary>
        Crit = 1,
        /// <summary>공격 시 · 물리공격 +value% (11001~3)</summary>
        PhysAtk = 2,
        /// <summary>피격 시 · 물리/요력공격 +value% (17001~3)</summary>
        AllAtk = 3,
        /// <summary>피격 시 · 그 공격 막기 (31001)</summary>
        Guard = 4,
        /// <summary>피격 시 · 막고 튕겨냄 (32001)</summary>
        GuardKnock = 5,
        /// <summary>피격 시 · duration 동안 막고 튕겨냄 (32002)</summary>
        GuardWall = 6,
        /// <summary>피격 시 · 최대 HP value% 회복 (51001~3)</summary>
        Heal = 7,
        /// <summary>기본공격 시 · 중독 지속 피해</summary>
        Poison = 8,
        /// <summary>기본공격 시 · 화염 지속 피해</summary>
        Burn = 9,
    }

    /// <summary>arm_passives.csv 한 줄</summary>
    public sealed class ArmPassiveDef
    {
        public int SkillId { get; set; }
        public string Name { get; set; } = "";
        public ArmPassiveKind Kind { get; set; }
        /// <summary>발동 확률 %</summary>
        public float Chance { get; set; }
        public float Value { get; set; }
        public float Flat { get; set; }
        /// <summary>지속 초 (0 = 즉시)</summary>
        public float Duration { get; set; }
    }

    public sealed partial class GameData
    {
        public TuningDef Tuning { get; } = new TuningDef();
        /// <summary>스킬 번호 → 요괴병기 패시브 효과</summary>
        public Dictionary<int, ArmPassiveDef> ArmPassives { get; } = new Dictionary<int, ArmPassiveDef>();

        /// <summary>GameData.Load 가 부름 (스킬 · 아이템 뒤)</summary>
        static void LoadTuning(GameData d, Dictionary<string, string> texts)
        {
            var t = d.Tuning;
            var rates = new SortedDictionary<int, int>();
            foreach (var r in Table(texts, "tuning.csv").Rows)
            {
                var key = r.Str("key");
                var s = r.Str("value");
                if (!long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v))
                    throw new GameDataException($"{r.Where}: '{key}' 값 '{s}' 은(는) 정수여야 함");
                var parts = key.Split('.');
                int Sub() => parts.Length == 3 && int.TryParse(parts[2], out var n) ? n
                    : throw new GameDataException($"{r.Where}: '{key}' 의 마지막 칸은 번호여야 함");
                switch (parts.Length >= 2 ? parts[0] + "." + parts[1] : key)
                {
                    case "enchant.durability": t.EnchantDurability[Sub()] = (int)v; break;
                    case "enchant.rate": rates[Sub()] = (int)v; break;
                    case "enchant.up_pct": t.EnchantUpPct = (int)v; break;
                    case "enchant.down_pct": t.EnchantDownPct = (int)v; break;
                    case "enchant.allow_negative": t.EnchantAllowNegative = v != 0; break;
                    case "jewel.grade_pct":
                        {
                            int g = Sub();
                            if (g < 1 || g > 5) throw new GameDataException($"{r.Where}: 증폭옥 등급 {g} (1~5)");
                            t.JewelGradePct[g - 1] = (int)v; break;
                        }
                    case "jewel.cost": t.JewelCost = v; break;
                    case "exp.k": t.ExpK = (int)v; break;   // 생성기(gen_exp.py)가 씀 — 서버는 검사만
                    case "exp.mob_k": t.MobExpK = (int)v; break;   // 생성기 gen_monsters.py (요괴병기 경험치엔 12-05 부터 안 씀)
                    // 미션 점수 · 결과 EXP (MISSION — MissionRules)
                    case "mission.score_kill": t.Mission.ScoreKill = (int)v; break;
                    case "mission.score_boss": t.Mission.ScoreBoss = (int)v; break;
                    case "mission.score_time": t.Mission.ScoreTime = (int)v; break;
                    case "mission.score_combo": t.Mission.ScoreCombo = (int)v; break;
                    case "mission.score_nodeath": t.Mission.ScoreNoDeath = (int)v; break;
                    case "mission.score_death": t.Mission.ScoreDeath = (int)v; break;
                    case "mission.score_round": t.Mission.ScoreRound = (int)v; break;
                    case "mission.combo_full": t.Mission.ComboFull = (int)v; break;
                    case "mission.default_score": t.Mission.DefaultScore = (int)v; break;
                    case "mission.time_full_pct": t.Mission.TimeFullPct = (int)v; break;
                    case "mission.time_zero_pct": t.Mission.TimeZeroPct = (int)v; break;
                    case "mission.sec_per_mob": t.Mission.SecPerMob = (int)v; break;
                    case "mission.exp_complete_pct": t.Mission.ExpCompletePct = (int)v; break;
                    case "mission.exp_perfect_pct": t.Mission.ExpPerfectPct = (int)v; break;
                    case "mission.overlevel_pct": t.Mission.OverLevelPct = (int)v; break;          // 이슈 #16 미션 안 권장 레벨 초과 피해 감소 (MissionLevelCapRules)
                    case "mission.overlevel_min_pct": t.Mission.OverLevelMinPct = (int)v; break;
                    // 드롭 상자 시간 · 자동 줍기 (QA-35 — DropPickupRules)
                    case "drop.pop_ms": t.DropPopMs = (int)v; break;
                    case "drop.pop_delay_ms_per_m": t.DropPopDelayMsPerM = (int)v; break;
                    case "drop.pickup_range_cm": t.DropPickupRangeCm = (int)v; break;
                    case "drop.pickup_height_cm": t.DropPickupHeightCm = (int)v; break;
                    case "drop.suck_ms": t.DropSuckMs = (int)v; break;
                    case "drop.instant_pick": t.DropInstantPick = (int)v; break;
                    // 기본 공격 타격 범위 (QA-46 — BasicAttackRules)
                    case "basic.arc_deg": t.BasicArcDeg = (int)v; break;
                    case "basic.max_targets": t.BasicMaxTargets = (int)v; break;
                    case "basic.hit_at_pct": t.BasicHitAtPct = (int)v; break;
                    case "basic.overlap_cm": t.BasicOverlapCm = (int)v; break;   // 피드백 #35 몸 겹침 (BasicAttackRules.Overlap)
                    case "skill.max_targets": t.SkillMaxTargets = (int)v; break;   // 피드백 #35 스킬 최대 타격 수 (SkillAreaRules)   // QA-55 타격 시점 (클라 연타 · 서버 대쉬 공격)
                    case "skill.after_ms": t.SkillAfterMs = (int)v; break;
                    case "skill.dmg_pct": t.SkillDmgPct = (int)v; break;   // 요괴병기 스킬 데미지 배율 (SkillAfterRules.DamageMul)   // QA-54 스킬 뒤 행동 잠금 (클라 CharacterView)
                    case "basic.dmg_pct": t.BasicDmgPct = (int)v; break;   // #12 기본 공격 계열 데미지 배율 (PlayerDamageRules.BasicMul)
                    case "skill.falloff_min_pct": t.SkillFalloffMinPct = (int)v; break;   // #14 스킬 거리별 감소 끝 배율 (SkillAreaRules.Falloff)
                    // #25 데미지 랜덤 범위 (DamageVarianceRules)
                    case "combat.player_var_min_pct": t.PlayerVarMinPct = (int)v; break;
                    case "combat.player_var_max_pct": t.PlayerVarMaxPct = (int)v; break;
                    case "combat.mob_var_min_pct": t.MobVarMinPct = (int)v; break;
                    case "combat.mob_var_max_pct": t.MobVarMaxPct = (int)v; break;
                    default:
                        if (parts.Length == 2 && parts[0] == "bpshop" && int.TryParse(parts[1], out var item)) { t.BpShop[item] = (int)v; break; }
                        d.LoadIssues.Add($"{r.Where}: 모르는 조정값 '{key}'");
                        break;
                }
            }
            int expect = 1;
            foreach (var kv in rates)
            {
                if (kv.Key != expect) d.LoadIssues.Add($"tuning.csv: enchant.rate.{expect} 이 없음 (1부터 빠짐없이)");
                expect = kv.Key + 1;
                t.EnchantRates.Add(kv.Value);
            }

            foreach (var r in Table(texts, "arm_passives.csv").Rows)
            {
                var a = new ArmPassiveDef
                {
                    SkillId = r.Int("skill_id"), Name = r.Str("name"), Kind = r.Enum<ArmPassiveKind>("kind"),
                    Chance = r.Float("chance"), Value = r.Float("value"), Flat = r.Float("flat"), Duration = r.Float("duration"),
                };
                d.Put(d.ArmPassives, a.SkillId, a, r);
            }
        }

        /// <summary>GameDataValidator 가 부름</summary>
        internal static void ValidateTuning(GameData d, List<string> e)
        {
            var t = d.Tuning;
            for (int g = 2; g <= 5; g++)
                if (!t.EnchantDurability.TryGetValue(g, out var n) || n < 1 || n > 100) e.Add($"tuning.csv: enchant.durability.{g} 는 1~100 이어야 함");
            if (t.EnchantRates.Count == 0) e.Add("tuning.csv: enchant.rate.1 이 없음");
            if (t.EnchantRates.Any(x => x < 0 || x > 100)) e.Add("tuning.csv: enchant.rate 는 0~100 %");
            if (t.EnchantUpPct < 0 || t.EnchantDownPct < 0) e.Add("tuning.csv: enchant.up_pct · down_pct 는 0 이상");
            if (t.JewelGradePct.Any(x => x < 0) || t.JewelGradePct.Sum() != 100) e.Add($"tuning.csv: jewel.grade_pct 1~5 합은 100 이어야 함 (지금 {t.JewelGradePct.Sum()})");
            if (t.JewelCost < 0) e.Add("tuning.csv: jewel.cost < 0");
            if (t.MobExpK < 1) e.Add("tuning.csv: exp.mob_k(몬스터 처치 경험치 배수) 가 없거나 1 미만");
            if (t.ExpK < 1) e.Add("tuning.csv: exp.k 는 1 이상");
            else if (d.ExpRows.Count > 0 && d.ExpRows[0].Level == 1 && d.ExpRows[0].Need != 50L * t.ExpK)
                e.Add($"tuning.csv: exp.k {t.ExpK} 와 exp.csv Lv1 {d.ExpRows[0].Need} 가 안 맞음 (50 × k) — python -I tools/data/gen_exp.py · gen_monsters.py 다시");
            var mt = t.Mission;   // 미션 점수 · 결과 EXP (MISSION)
            foreach (var (k, v) in new[] { ("score_kill", mt.ScoreKill), ("score_boss", mt.ScoreBoss), ("score_time", mt.ScoreTime), ("score_combo", mt.ScoreCombo),
                                           ("score_nodeath", mt.ScoreNoDeath), ("score_death", mt.ScoreDeath), ("score_round", mt.ScoreRound), ("combo_full", mt.ComboFull),
                                           ("default_score", mt.DefaultScore), ("time_full_pct", mt.TimeFullPct), ("time_zero_pct", mt.TimeZeroPct), ("sec_per_mob", mt.SecPerMob),
                                           ("exp_complete_pct", mt.ExpCompletePct), ("exp_perfect_pct", mt.ExpPerfectPct) })
                if (v < 0) e.Add($"tuning.csv: mission.{k} 이 없거나 0 미만");
            if (mt.ScoreRound == 0 || mt.ComboFull == 0) e.Add("tuning.csv: mission.score_round · combo_full 은 1 이상");
            if (mt.TimeZeroPct <= mt.TimeFullPct) e.Add("tuning.csv: mission.time_zero_pct 는 time_full_pct 보다 커야 함");
            // 이슈 #16 미션 안 권장 레벨 초과 제한 (live_override 범위와 같음 — RuntimeSettings.Apply · admin OverrideController)
            if (mt.OverLevelPct < 0 || mt.OverLevelPct > 100) e.Add($"tuning.csv: mission.overlevel_pct 이 없거나 0~100 밖 (지금 {mt.OverLevelPct})");
            if (mt.OverLevelMinPct < 0 || mt.OverLevelMinPct > 100) e.Add($"tuning.csv: mission.overlevel_min_pct 이 없거나 0~100 밖 (지금 {mt.OverLevelMinPct})");
            // 드롭 상자 (QA-35): 범위 밖 · 없음
            foreach (var (k, v, lo, hi) in new[] { ("pop_ms", t.DropPopMs, 50, 3000), ("pop_delay_ms_per_m", t.DropPopDelayMsPerM, 0, 2000),
                                                   ("pickup_range_cm", t.DropPickupRangeCm, 10, 1000), ("pickup_height_cm", t.DropPickupHeightCm, 0, 200),
                                                   ("suck_ms", t.DropSuckMs, 50, 3000), ("instant_pick", t.DropInstantPick, 0, 1) })
                if (v < lo || v > hi) e.Add($"tuning.csv: drop.{k} 이 없거나 {lo}~{hi} 밖 (지금 {v})");
            // 기본 공격 범위 (QA-46)
            if (t.BasicArcDeg < 1 || t.BasicArcDeg > 360) e.Add($"tuning.csv: basic.arc_deg 이 없거나 1~360 밖 (지금 {t.BasicArcDeg})");
            if (t.BasicMaxTargets < 0 || t.BasicMaxTargets > 100) e.Add($"tuning.csv: basic.max_targets 이 없거나 0~100 밖 (지금 {t.BasicMaxTargets})");
            if (t.BasicHitAtPct < 0 || t.BasicHitAtPct > 100) e.Add($"tuning.csv: basic.hit_at_pct 이 없거나 0~100 밖 (지금 {t.BasicHitAtPct})");
            if (t.BasicOverlapCm < 0 || t.BasicOverlapCm > 300) e.Add($"tuning.csv: basic.overlap_cm 이 없거나 0~300 밖 (지금 {t.BasicOverlapCm})");
            if (t.SkillMaxTargets < 0 || t.SkillMaxTargets > 100) e.Add($"tuning.csv: skill.max_targets 이 없거나 0~100 밖 (지금 {t.SkillMaxTargets})");
            if (t.SkillDmgPct < 1 || t.SkillDmgPct > 10000) e.Add($"tuning.csv: skill.dmg_pct 이 없거나 1~10000 밖 (지금 {t.SkillDmgPct})");
            if (t.SkillAfterMs < 0 || t.SkillAfterMs > 20000) e.Add($"tuning.csv: skill.after_ms 이 없거나 0~20000 밖 (지금 {t.SkillAfterMs})");
            if (t.BasicDmgPct < 1 || t.BasicDmgPct > 10000) e.Add($"tuning.csv: basic.dmg_pct 이 없거나 1~10000 밖 (지금 {t.BasicDmgPct})");   // #12
            if (t.SkillFalloffMinPct < 0 || t.SkillFalloffMinPct > 100) e.Add($"tuning.csv: skill.falloff_min_pct 이 없거나 0~100 밖 (지금 {t.SkillFalloffMinPct})");   // #14
            // #25 데미지 랜덤 범위 (live_override 범위와 같음 — RuntimeSettings.Apply · admin OverrideController)
            foreach (var (k, lo, hi) in new[] { ("player", t.PlayerVarMinPct, t.PlayerVarMaxPct), ("mob", t.MobVarMinPct, t.MobVarMaxPct) })
                if (!Rules.DamageVarianceRules.Valid(lo, hi))
                    e.Add($"tuning.csv: combat.{k}_var_min_pct · max_pct 이 없거나 {Rules.DamageVarianceRules.PctMin}~{Rules.DamageVarianceRules.PctMax} 밖이거나 최소 > 최대 (지금 {lo} ~ {hi})");
            foreach (var kv in t.BpShop)
            {
                if (!d.Items.ContainsKey(kv.Key)) e.Add($"tuning.csv: bpshop.{kv.Key} 아이템이 items.csv 에 없음");
                if (kv.Value <= 0) e.Add($"tuning.csv: bpshop.{kv.Key} 값 {kv.Value} ≤ 0");
            }
            foreach (var a in d.ArmPassives.Values)
            {
                string w = $"arm_passives.csv {a.SkillId} {a.Name}";
                if (!d.Skills.ContainsKey(a.SkillId)) e.Add($"{w}: skills.csv · skills_tree.csv 에 없는 스킬");
                if (a.Chance < 0 || a.Chance > 100) e.Add($"{w}: chance 는 0~100 %");
                if (a.Value < 0 || a.Flat < 0 || a.Duration < 0) e.Add($"{w}: value · flat · duration 은 0 이상");
                if ((a.Kind == ArmPassiveKind.Poison || a.Kind == ArmPassiveKind.Burn || a.Kind == ArmPassiveKind.GuardWall
                     || a.Kind == ArmPassiveKind.Crit || a.Kind == ArmPassiveKind.PhysAtk || a.Kind == ArmPassiveKind.AllAtk) && a.Duration <= 0)
                    e.Add($"{w}: {a.Kind} 는 duration > 0 이어야 함");
            }
        }
    }
}
