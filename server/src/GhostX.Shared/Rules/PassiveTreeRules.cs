using System;
using System.Collections.Generic;
using System.Linq;
using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 패시브 찍기 결과 — 원작 0xd4c 의 byte 결과 그대로 (중국판 exe 0x5ab150, 점프표 0x5ab6f0). 음수 = 원작 문구, 양수 = 리메이크 서버 사정
    /// (원작은 그 밖 코드를 s_02091 "케릭터 스킬 에러!\n코드 %d" 로 보여 줌)
    /// </summary>
    public enum PassiveResult : sbyte
    {
        Ok = 0,
        /// <summary>s_02086 "이미 스킬레벨이 MAX 입니다."</summary>
        MaxLevel = -1,
        /// <summary>s_02087 "이미 획득한 스킬 입니다."</summary>
        AlreadyHave = -2,
        /// <summary>s_00528 "스킬 포인트가 부족합니다."</summary>
        NoPoints = -3,
        /// <summary>s_00530 "레벨이 부족합니다."</summary>
        LowLevel = -4,
        /// <summary>s_02088 "선행스킬이 필요합니다."</summary>
        NeedPrereq = -5,
        /// <summary>s_02089 "선행 포인트가 부족합니다."</summary>
        NeedUsedPoints = -6,
        /// <summary>s_02090 "궁극 스킬은 하나만 선택하실 수 있습니다." (무기형태 최종 마스터리 4종)</summary>
        OneUltimate = -7,
        /// <summary>리메이크: 없는 효과 번호이거나 다음 레벨 번호가 아님</summary>
        BadSkill = 1,
        /// <summary>리메이크: 다른 가방·스킬 저장 작업 중</summary>
        Busy = 2,
        /// <summary>리메이크: DB 저장 실패</summary>
        DbError = 3,
        /// <summary>리메이크: 초기화 아이템(스킬의 재계약)이 가방에 없음</summary>
        NoResetItem = 4,
        /// <summary>리메이크: 사망 중</summary>
        Dead = 5,
        /// <summary>리메이크: 2차(중국판 추가) 패시브 — 아직 열지 않음</summary>
        NotOpen = 6,
        /// <summary>리메이크: 정보 창 [스킬트리초기화] 남은 횟수 없음 (능력치 초기화 "능력치 초기화 횟수가 없습니다." 와 같은 규칙)</summary>
        NoResetCount = 7,
        /// <summary>리메이크: 배운 패시브가 없어 초기화할 것 없음 (능력치 초기화와 같은 원작 s_01872 "이미 초기화 상태입니다.")</summary>
        AlreadyReset = 8,
    }

    /// <summary>패시브 효과 종류 (원작 passiveskillmap 셋째 열, 29 문서 §5)</summary>
    public enum PassiveEffect
    {
        YoAtk = 1, PhysAtk = 2, FamilyAtk = 3, AutoGuard = 4, IgnoreDef = 5, IgnoreGuard = 6, GpCost = 7, StatusResist = 8, IgnoreEvade = 9,
        ArmAutoSkill = 10, Cooldown = 11, ArmDefRate = 12, IgnoreKnockdown = 13, GpAbsorb = 14, ArmExp = 15, CritDamage = 16, Mastery = 17,
        EquipYoAtk = 18, EquipPhysAtk = 19, EquipGuard = 20, EquipCrit = 21,
    }

    /// <summary>S2C_PassiveInfo 를 보내는 이유</summary>
    public enum PassiveInfoReason : byte
    {
        /// <summary>접속</summary>
        Load = 0,
        /// <summary>찍기 성공 (원작 0xd48 + 소리 ui_btn_02)</summary>
        Learn = 1,
        /// <summary>초기화 (원작 0xd4d — 창을 엶)</summary>
        Reset = 2,
        /// <summary>레벨업 — 남은 포인트가 늘어남 (원작 0xd4a short 남은 포인트, 추정: 레벨업 때)</summary>
        LevelUp = 3,
    }

    /// <summary>배운 패시브의 효과 합 (지금 레벨 효과 행만)</summary>
    public sealed class PassiveBonus
    {
        public static readonly PassiveBonus Empty = new PassiveBonus();
        /// <summary>종류(1~21)별 값 합 (계열 효과는 계열 상관없이 더한 값 — 계열 구분은 FamilyAtkPct)</summary>
        public readonly int[] Value = new int[22];
        public readonly int[] Value2 = new int[22];
        /// <summary>효과 3 계열 공격 n차 — 원작 계열 → n (적용: 같은 계열 무기면 물리공격 × (1 + n × 10%) — #12 12-02 사용자 확정)</summary>
        public readonly Dictionary<int, int> FamilyAtkPct = new Dictionary<int, int>();

        public int this[PassiveEffect e] => Value[(int)e];
    }

    /// <summary>
    /// 캐릭터 패시브 트리 규칙 (원작). 근거 01.Rebuild/03.원작_동작_분석/29-캐릭터_패시브_트리.md
    /// - 저장: character_skill 에 지금 레벨의 효과 번호(passiveskillmap) 한 줄 (원작 0xd48 이 번호 목록을 보냄). 메모리 Player.Skills 에는 1레벨~지금 레벨 번호 전부
    ///   → 요괴병기 스킬 트리 3Lv 의 REQPASSKILL(80X170001) 검사가 그대로 맞음 (SkillTreeRules.Check 의 hasCharacterSkill)
    /// - 포인트: 전체 = 캐릭터 레벨 ÷ 2 (원작 숫자 없음 — 원작 표 REQLEV↔REQPOINT 관계로 추정, 결정 필요 · 29 §4), 쓴 포인트 = 레벨 × CONSUMEPOINT 합
    /// - 찍기 검사 순서 = 원작 클라 0x6f6e20 (포인트 → 레벨 0 일 때만 레벨·선행·사용 포인트) + 서버 결과 코드 (서버 순서 자체는 자료 없음 — 추정)
    /// </summary>
    public static class PassiveTreeRules
    {
        /// <summary>원작 아이템 「스킬의 재계약」 (s_00691 "캐릭터의 스킬트리를 초기화")</summary>
        public const int ResetItemId = 240000002;
        /// <summary>U 키 · 휴대폰 메뉴로 열 수 있는 레벨 (중국판 exe 0x474c5a · 0x47faa6). 정보 창 [스킬트리] 는 검사 없음</summary>
        public const int OpenLevel = 10;
        /// <summary>열린 콘텐츠 단계 (1 = 한국판만). 2차 때 2 로</summary>
        public const int MaxPhase = 1;
        /// <summary>레벨당 포인트 나눗수 (추정 — 결정 필요)</summary>
        public const int LevelsPerPoint = 2;

        public static int PointsTotal(int charLevel) => Math.Max(0, charLevel) / LevelsPerPoint;

        /// <summary>
        /// 정보 창 [스킬트리초기화] 받은 횟수 = passive_reset_first + ⌊L ÷ passive_reset_every_levels⌋ (사용자 요청 2026-11-29: 능력치 초기화와 같은 조건 —
        /// EquipRules.ResetsGranted 와 같은 식, 운영값 키만 따로). 원작에 없는 리메이크 기능
        /// </summary>
        public static int ResetsGranted(CharStatsDef c, int level) =>
            c.PassiveResetFirst + (c.PassiveResetEveryLevels > 0 ? Math.Max(0, level) / c.PassiveResetEveryLevels : 0);

        /// <summary>남은 횟수 = 받은 − 쓴 (character.passive_reset_used, migration 023)</summary>
        public static int ResetsLeft(CharStatsDef c, int level, int used) => Math.Max(0, ResetsGranted(c, level) - used);

        public static int Spent(GameData d, IReadOnlyDictionary<int, int> levels)
        {
            int s = 0;
            foreach (var kv in levels)
                if (d.Passives.TryGetValue(kv.Key, out var p)) s += kv.Value * p.Cost;
            return s;
        }

        public static int Remaining(GameData d, int charLevel, IReadOnlyDictionary<int, int> levels) =>
            Math.Max(0, PointsTotal(charLevel) - Spent(d, levels));

        static int LevelOf(IReadOnlyDictionary<int, int> levels, int passive) => levels.TryGetValue(passive, out var l) ? l : 0;

        /// <summary>
        /// 찍기 검사. mapId = 원작 0xd4b 그대로 (다음 레벨 효과 번호). 성공이면 def·newLevel 채움
        /// </summary>
        public static PassiveResult Check(GameData d, int charLevel, IReadOnlyDictionary<int, int> levels, int mapId, out PassiveSkillDef? def, out int newLevel)
        {
            def = null; newLevel = 0;
            if (!d.PassiveEffects.TryGetValue(mapId, out var e) || !d.Passives.TryGetValue(e.Passive, out var p)) return PassiveResult.BadSkill;
            def = p;
            if (p.Phase > MaxPhase) return PassiveResult.NotOpen;
            int cur = LevelOf(levels, p.Id);
            if (cur >= p.MaxLevel) return PassiveResult.MaxLevel;
            if (e.Level <= cur) return PassiveResult.AlreadyHave;
            if (e.Level != cur + 1) return PassiveResult.BadSkill;
            if (Remaining(d, charLevel, levels) < p.Cost) return PassiveResult.NoPoints;
            if (cur == 0)
            {
                if (charLevel < p.ReqLevel) return PassiveResult.LowLevel;
                if (p.ReqSkill != 0 && LevelOf(levels, p.ReqSkill) < p.ReqSkillLevel) return PassiveResult.NeedPrereq;
                if (Spent(d, levels) < p.ReqPoint) return PassiveResult.NeedUsedPoints;
                if (p.IsMastery && levels.Any(kv => kv.Value > 0 && kv.Key != p.Id && d.Passives.TryGetValue(kv.Key, out var o) && o.IsMastery))
                    return PassiveResult.OneUltimate;
            }
            newLevel = cur + 1;
            return PassiveResult.Ok;
        }

        /// <summary>그 패시브 그 레벨의 효과 번호 (없으면 0)</summary>
        public static int MapIdOf(GameData d, int passive, int level) =>
            d.Passives.TryGetValue(passive, out var p) && level >= 1 && level <= p.Levels.Count ? p.Levels[level - 1].MapId : 0;

        /// <summary>캐릭터 스킬 번호 목록 → 패시브 레벨 (효과 번호가 아닌 것은 건너뜀). 같은 패시브가 둘이면 높은 레벨 + issue</summary>
        public static Dictionary<int, int> LevelsFromSkills(GameData d, IEnumerable<int> skillIds, Action<string>? issue = null)
        {
            var r = new Dictionary<int, int>();
            foreach (var id in skillIds)
            {
                if (!d.PassiveEffects.TryGetValue(id, out var e)) continue;
                if (r.TryGetValue(e.Passive, out var had))
                {
                    if (had == e.Level) continue;   // 메모리에 1~지금 레벨 번호를 다 넣는 경우와 겹침 없음 확인용
                    issue?.Invoke($"패시브 {e.Passive} 레벨이 둘 ({had}·{e.Level}) — 높은 쪽");
                    r[e.Passive] = Math.Max(had, e.Level);
                }
                else r[e.Passive] = e.Level;
            }
            return r;
        }

        /// <summary>저장할 번호 = 패시브마다 지금 레벨 효과 번호 하나 (원작 0xd48 목록)</summary>
        public static int[] CurrentMapIds(GameData d, IReadOnlyDictionary<int, int> levels) =>
            levels.Where(kv => kv.Value > 0).Select(kv => MapIdOf(d, kv.Key, kv.Value)).Where(x => x != 0).OrderBy(x => x).ToArray();

        /// <summary>캐릭터 스킬 목록(메모리)에 넣을 번호 = 1레벨부터 지금 레벨까지 전부 (80X170001 판정이 몇 레벨이든 맞게)</summary>
        public static IEnumerable<int> MapIdsUpTo(GameData d, IReadOnlyDictionary<int, int> levels)
        {
            foreach (var kv in levels)
                for (int l = 1; l <= kv.Value; l++)
                {
                    int id = MapIdOf(d, kv.Key, l);
                    if (id != 0) yield return id;
                }
        }

        /// <summary>효과 합 (지금 레벨 효과 행)</summary>
        public static PassiveBonus Bonus(GameData d, IReadOnlyDictionary<int, int> levels)
        {
            if (levels.Count == 0) return PassiveBonus.Empty;
            var b = new PassiveBonus();
            foreach (var kv in levels)
            {
                if (kv.Value <= 0 || !d.Passives.TryGetValue(kv.Key, out var p) || kv.Value > p.Levels.Count) continue;
                var e = p.Levels[kv.Value - 1];
                if (e.Effect < 1 || e.Effect > 21) continue;
                b.Value[e.Effect] += e.Value;
                b.Value2[e.Effect] += e.Value2;
                if (e.Effect == (int)PassiveEffect.FamilyAtk)
                    b.FamilyAtkPct[e.Family] = (b.FamilyAtkPct.TryGetValue(e.Family, out var f) ? f : 0) + e.Value;
            }
            return b;
        }

        /// <summary>계열 수련 「n차」 1단계 = 물리공격 +10% (#12 12-02 사용자 확정 — 원작 단위 자체가 없음, Lv5 = +50%)</summary>
        public const int FamilyAtkStepPct = 10;

        /// <summary>
        /// StatCalc 결과에 패시브 반영 (29 §5, #12 안 B 2026-12-02 사용자 확정):
        ///   효과 3 계열 수련 = 같은 계열 무기면 물리공격(기본 + 힘 몫) × (1 + n × 10%) ·
        ///   효과 2 근육단련 = 물리공격 × (1 + 값%) (원작 설명 「물리공격력 20 증가」의 20 을 % 로 읽는 리메이크 결정 — 리메이크 공격력이 수백~수천이라 고정값은 2~4% 로 체감 없음) ·
        ///   효과 1 차크라 활성화 = 요력공격 × (1 + 값%) (같은 결정) · 효과 16 치명적 손상 = 치명 배율 + 값/10000 (속 배율 상한 crit_mul_max <b>위에</b> 더함 → 최대 ×2.7).
        ///   계열 수련 · 근육단련은 곱으로 겹침. 효과 12 요괴병기 방어율은 저장만
        /// </summary>
        public static PlayerStats Apply(PlayerStats st, PassiveBonus b)
        {
            if (ReferenceEquals(b, PassiveBonus.Empty)) return st;
            float phys = 1f;
            if (st.FamilyId != 0 && b.FamilyAtkPct.TryGetValue(st.FamilyId, out var n)) phys *= 1f + n * FamilyAtkStepPct / 100f;
            phys *= 1f + b[PassiveEffect.PhysAtk] / 100f;
            st.Atk *= phys;
            st.StrAtk *= phys;
            st.MagAtk *= 1f + b[PassiveEffect.YoAtk] / 100f;
            st.CritMul += b[PassiveEffect.CritDamage] / 10000f;
            return st;
        }

        /// <summary>효과 7 GP 소비 감소 (원작 값 1/100 %, 반올림 — 반올림 방식은 추정)</summary>
        public static int MpCost(int mp, PassiveBonus b) =>
            mp <= 0 ? mp : Math.Max(0, (int)Math.Round(mp * (1 - Math.Min(10000, b[PassiveEffect.GpCost]) / 10000.0), MidpointRounding.AwayFromZero));

        /// <summary>효과 11 쿨타임 감소 (스킬만 — 기본 공격 간격은 그대로)</summary>
        public static float Cooldown(float cooldown, PassiveBonus b) =>
            cooldown * (float)(1 - Math.Min(10000, b[PassiveEffect.Cooldown]) / 10000.0);

        /// <summary>효과 15 요괴병기 경험치 (반올림 — 추정)</summary>
        public static int WeaponExp(int amount, PassiveBonus b) =>
            amount <= 0 || b[PassiveEffect.ArmExp] == 0 ? amount : (int)Math.Round(amount * (1 + b[PassiveEffect.ArmExp] / 10000.0), MidpointRounding.AwayFromZero);

        /// <summary>효과 14 GP 흡수: 기본 공격 타격마다 확률 값/10000 으로 GP + 값2 (원작 값 기준 2·5·10% — 설명 20·40·60% 와 다름, 결정 필요). 안 터지면 0</summary>
        public static int GpAbsorb(PassiveBonus b, Random rng) =>
            b[PassiveEffect.GpAbsorb] > 0 && rng.NextDouble() < b[PassiveEffect.GpAbsorb] / 10000.0 ? b.Value2[(int)PassiveEffect.GpAbsorb] : 0;

        /// <summary>
        /// 초기화 때 요괴병기 스킬 되돌리기 (원작 s_01410 "보유 요괴병기의 현재 스킬 중 캐릭터 선행스킬이 필요한 경우 이전 단계의 스킬로"):
        /// 칸마다 REQPASSKILL 이 있는 스킬이면 선행 사슬을 따라 없는 단계로 (기본 스킬이면 0). 바뀐 게 없으면 null
        /// </summary>
        public static int[]? StripMastery(GameData d, int weaponId, IReadOnlyList<int>? learned)
        {
            if (learned == null || learned.Count == 0) return null;
            var r = new int[SkillTreeRules.Slots];
            bool changed = false;
            d.WeaponSkills.TryGetValue(weaponId, out var bases);
            for (int i = 0; i < r.Length; i++)
            {
                int cur = i < learned.Count ? learned[i] : 0;
                var tree = cur != 0 ? d.TreeOf(weaponId, i) : null;
                for (int guard = 0; tree != null && cur != 0 && guard < 16; guard++)
                {
                    var n = tree.FirstOrDefault(x => x.SkillId == cur);
                    if (n == null || n.ReqPassive == 0) break;
                    cur = n.ReqSkill;
                    changed = true;
                }
                if (bases != null && cur == bases[i]) cur = 0;
                r[i] = cur;
            }
            return changed ? r : null;
        }
    }
}
