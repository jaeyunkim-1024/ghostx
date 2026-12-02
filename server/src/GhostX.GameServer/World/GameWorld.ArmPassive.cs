using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// 요괴병기 패시브(자동발동) 효과 — 원작 틀(조건 공격시/피격시/기본공격시 · 습득 레벨 · 재사용 · 버프 종류)은 원작 그대로,
/// 확률 · 크기 · 지속은 리메이크 수치(data/arm_passives.csv, 사용자 결정 2026-11-28 P1 추천안).
/// 근거 01.Rebuild/03.원작_동작_분석/20-요괴병기_패시브_스킬.md · 01.Rebuild/00.설계/09-결정_적용_수치.md
/// - 대상 스킬 = 장착(활성) 요괴병기의 지금 스킬 칸(기본 + 스킬 트리로 올린 2Lv·3Lv) 중 표에 있고 습득 레벨 ≤ 요괴병기 레벨인 것
/// - 재사용 = skills.csv cooldown(원작 cooltime × 0.0875) — 재사용 중엔 굴리지 않음. 같은 종류 버프는 시간만 새로 고침(원작 클라 0x504ea0)
/// - 원작은 서버가 버프 번호 + 시간만 보내 이펙트를 붙임(§3) — 이펙트 패킷은 아직 없음(효과 · 숫자만 적용)
/// </summary>
public sealed partial class GameWorld
{
    sealed class ArmPassiveState
    {
        /// <summary>스킬 → 다시 굴릴 수 있는 때</summary>
        public readonly Dictionary<int, DateTime> ReadyAt = new();
        public DateTime CritUntil, PhysUntil, AllUntil, WallUntil;
        public float CritPct, PhysPct, AllPct;
    }

    sealed class ArmDot
    {
        public Player Src = null!;
        public Monster Target = null!;
        public Room Room = null!;
        public int SkillId;
        /// <summary>틱 한 번 기대 피해 (감쇄 · 레벨차 · 제한까지, 편차 전) — #25 틱마다 플레이어 범위로 굴림</summary>
        public double PerTick;
        public int TicksLeft;
        public DateTime NextAt;
    }

    readonly Dictionary<long, ArmPassiveState> _armPassive = new();
    readonly List<ArmDot> _armDots = new();

    ArmPassiveState ArmState(Player p)
    {
        if (!_armPassive.TryGetValue(p.CharId, out var s)) _armPassive[p.CharId] = s = new ArmPassiveState();
        return s;
    }

    /// <summary>지금 쓸 수 있는 요괴병기 패시브 (활성 요괴병기 스킬 칸 · 습득 레벨)</summary>
    IEnumerable<(ArmPassiveDef Def, SkillDef Skill)> ArmPassivesOf(Player p)
    {
        if (p.WeaponItemId == 0) yield break;
        int wl = ActiveWeaponLevel(p);
        foreach (var id in ActiveWeaponSkills(p))
        {
            if (id == 0 || !_data.ArmPassives.TryGetValue(id, out var d) || !_data.Skills.TryGetValue(id, out var sk)) continue;
            if (!DevSkillAnyLevel && wl < sk.Level) continue;
            yield return (d, sk);
        }
    }

    /// <summary>재사용이 끝났으면 굴림 → 발동이면 재사용 시작</summary>
    bool ArmTryProc(Player p, ArmPassiveState s, ArmPassiveDef d, SkillDef sk, DateTime now)
    {
        if (s.ReadyAt.TryGetValue(d.SkillId, out var ready) && now < ready) return false;
        if (!ArmPassiveRules.Roll(d, p.PassiveBonus, _rng)) return false;
        s.ReadyAt[d.SkillId] = now.AddSeconds(Math.Max(0, sk.Cooldown));
        _log.LogDebug("요괴병기 패시브 발동: {Name} {Skill} ({Kind})", p.Name, d.Name, d.Kind);
        return true;
    }

    // 전투 ATK 배율(선풍연격 물리공격% · 열혈 물리/요력공격%)은 #12 부터 물리 · 요력 몫을 나눠 GameWorld.DamageBalance.cs ArmMul

    /// <summary>전투 치명 확률 = 스탯 + 냉정한눈빛 %p</summary>
    float ArmCrit(Player p, DateTime now)
    {
        if (!_armPassive.TryGetValue(p.CharId, out var s) || now >= s.CritUntil) return p.Stats.CritRate;
        return Math.Min(1f, p.Stats.CritRate + s.CritPct / 100f);
    }

    /// <summary>
    /// 공격이 맞은 뒤 (스킬 · 기본공격 공통, 한 번 공격 = 한 번 굴림): 공격시(냉정한눈빛 · 선풍연격) 버프,
    /// 기본공격시(중독 · 초열) 맞은 대상 중 살아 있는 첫 몬스터에 지속 피해.
    /// </summary>
    void ArmPassiveOnAttack(Player p, IReadOnlyList<Monster> hit, bool basic, DateTime now)
    {
        if (hit.Count == 0) return;
        ArmPassiveState? s = null;
        foreach (var (d, sk) in ArmPassivesOf(p))
        {
            var trig = ArmPassiveRules.TriggerOf(d.Kind);
            if (trig == ArmPassiveRules.Trigger.Hurt || (trig == ArmPassiveRules.Trigger.BasicAttack && !basic)) continue;
            s ??= ArmState(p);
            if (trig == ArmPassiveRules.Trigger.BasicAttack)
            {
                var target = hit.FirstOrDefault(m => m.Alive);
                if (target == null || !ArmTryProc(p, s, d, sk, now)) continue;
                ArmStartDot(p, target, d, now);
                continue;
            }
            if (!ArmTryProc(p, s, d, sk, now)) continue;
            var until = now.AddSeconds(d.Duration);
            if (d.Kind == ArmPassiveKind.Crit) { s.CritPct = d.Value; s.CritUntil = until; }
            else { s.PhysPct = d.Value; s.PhysUntil = until; }
        }
    }

    /// <summary>
    /// 몬스터에게 맞기 직전: 금강벽 지속 중이면 막기, 아니면 막는 패시브(호신강기 · 반탄강기 · 금강벽)를 굴림.
    /// true = 이 공격 피해 0. 튕겨냄 = 그 몬스터의 다음 공격을 늦춤(리메이크 표현)
    /// </summary>
    bool ArmPassiveBlock(Player p, Monster m, DateTime now)
    {
        ArmPassiveState? s = _armPassive.TryGetValue(p.CharId, out var have) ? have : null;
        bool blocked = s != null && now < s.WallUntil, knock = blocked;
        if (!blocked)
            foreach (var (d, sk) in ArmPassivesOf(p))
            {
                if (!ArmPassiveRules.IsGuard(d.Kind)) continue;
                s ??= ArmState(p);
                if (!ArmTryProc(p, s, d, sk, now)) continue;
                blocked = true;
                knock = d.Kind != ArmPassiveKind.Guard;
                if (d.Kind == ArmPassiveKind.GuardWall) s.WallUntil = now.AddSeconds(d.Duration);
                break;
            }
        if (blocked && knock)
        {
            var later = now.AddSeconds(ArmPassiveRules.StaggerSeconds);
            if (m.NextAttackAt < later) m.NextAttackAt = later;
        }
        return blocked;
    }

    /// <summary>몬스터에게 맞은 뒤 (살아 있으면, 피해 패킷을 보낸 다음): 피격시 열혈(공격 버프) · 치유의빛(HP 회복)</summary>
    void ArmPassiveOnHurt(Player p, DateTime now)
    {
        if (p.Dead) return;
        ArmPassiveState? s = null;
        bool healed = false;
        foreach (var (d, sk) in ArmPassivesOf(p))
        {
            if (d.Kind != ArmPassiveKind.AllAtk && d.Kind != ArmPassiveKind.Heal) continue;
            s ??= ArmState(p);
            if (!ArmTryProc(p, s, d, sk, now)) continue;
            if (d.Kind == ArmPassiveKind.AllAtk) { s.AllPct = d.Value; s.AllUntil = now.AddSeconds(d.Duration); }
            else if (p.Hp < p.MaxHp) { p.Hp = Math.Min(p.MaxHp, p.Hp + ArmPassiveRules.Heal(p.MaxHp, d.Value)); healed = true; }
        }
        if (healed) SendSelfStats(p);
    }

    /// <summary>
    /// 중독 · 초열: 총 피해 = (물리공격 × value% + flat) × basic.dmg_pct (#12, GameWorld.DamageBalance.cs ArmDotRaw) → 몬스터 방어 · 레벨 보정, 치명 없음 → 1초마다 나눠서. 같은 대상 · 같은 스킬은 새로 고침.
    /// #25 (2026-12-02): 예전엔 시작 때 총량을 한 번 굴려 틱마다 고정 → 지금은 틱 기대값만 정해 두고 틱마다 플레이어 범위(80 ~ 120%)로 굴림 (평균 같음)
    /// </summary>
    void ArmStartDot(Player p, Monster m, ArmPassiveDef d, DateTime now)
    {
        int ticks = ArmPassiveRules.DotTicks(d.Duration);
        var total = CombatFormula.Expected(ArmDotRaw(p, d, now), 1, 0, m.Def.Def, PlayerAttackLevel(p), m.Def.Level);   // #16 미션 안 레벨 차 = min(레벨, cap_level)
        _armDots.RemoveAll(x => x.Target == m && x.SkillId == d.SkillId);
        _armDots.Add(new ArmDot { Src = p, Target = m, Room = m.Room, SkillId = d.SkillId, PerTick = ArmPassiveRules.DotPerTickExpected(total, ticks), TicksLeft = ticks, NextAt = now.AddSeconds(1) });
    }

    /// <summary>틱마다: 지속 피해. 몬스터가 죽었거나 시전자가 맵을 떠났으면 끝</summary>
    void UpdateArmPassives(DateTime now)
    {
        if (_armDots.Count == 0) return;
        List<(Monster M, Player Src)>? killed = null;
        for (int i = _armDots.Count - 1; i >= 0; i--)
        {
            var x = _armDots[i];
            var m = x.Target;
            if (!m.Alive || m.Hp <= 0 || x.Src.Room != x.Room || m.Room != x.Room || x.Src.Dead) { _armDots.RemoveAt(i); continue; }
            // 시전자가 대화 · 장면 · 전화 · 진화 보호 중이면 남은 지속 피해 취소 (예약 다단 타격 취소와 같은 규칙 — 그동안 몬스터 상호작용 없음, 피드백 #39 12-01)
            if (x.Src.Safe(now)) { _armDots.RemoveAt(i); continue; }
            if (now < x.NextAt) continue;
            x.NextAt = x.NextAt.AddSeconds(1);
            if (--x.TicksLeft <= 0) _armDots.RemoveAt(i);
            var (vMin, vMax) = DamageVarianceRules.Player(_data.Tuning);
            int dmg = CombatFormula.RollScaled(x.PerTick, vMin, vMax, _rng);   // #25 틱마다 플레이어 편차
            m.Hp = Math.Max(0, m.Hp - dmg);
            m.Threat[x.Src.CharId] = (m.Threat.TryGetValue(x.Src.CharId, out var t) ? t : 0) + dmg;
            // SourceId 0 = 콤보 · 내 타격 연출에 안 셈 (지속 피해는 원작 eff_poisoned · eff_burn 상태 — 이펙트 패킷은 아직 없음)
            var batch = new S2C_DamageBatch { ServerTick = _tick, SourceId = 0, SkillId = x.SkillId };
            batch.Hits.Add(new DamageHit { TargetId = m.EntityId, Damage = dmg, Crit = false, Hp = m.Hp, MaxHp = m.MaxHp });
            m.Room.Broadcast(batch);
            if (m.Hp == 0) (killed ??= new()).Add((m, x.Src));
            else if (m.AiPhase == Monster.Phase.Idle) Aggro(m, x.Src, now);
        }
        if (killed == null) return;
        foreach (var (m, src) in killed)
        {
            _armDots.RemoveAll(d => d.Target == m);
            if (m.AiPhase != Monster.Phase.Dead) KillMonster(m, src, now);
        }
    }

    // ------------------------------------------------------------------ 테스트용

    internal (float Crit, float Phys, float All, bool Wall) DebugArmBuffs(long charId)
    {
        var now = DateTime.UtcNow;
        if (!_armPassive.TryGetValue(charId, out var s)) return (0, 0, 0, false);
        return (now < s.CritUntil ? s.CritPct : 0, now < s.PhysUntil ? s.PhysPct : 0, now < s.AllUntil ? s.AllPct : 0, now < s.WallUntil);
    }

    internal int DebugArmDots(long charId) => _armDots.Count(x => x.Src.CharId == charId);
}
