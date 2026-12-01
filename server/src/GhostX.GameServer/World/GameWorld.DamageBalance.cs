using GhostX.Shared.Data;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// #12 능력치 반영 · 데미지 밸런스 + #14 요괴병기 스킬 거리별 감소 (2026-12-02 사용자 확정 — GitHub 이슈 #12 · #14, 런처 피드백 #50).
/// 식은 Shared PlayerDamageRules (기본 공격 계열 = 물리공격 × basic.dmg_pct, 스킬 = (스킬 물리 몫 + 요력 몫) × skill.dmg_pct × 거리 배율)
/// · SkillAreaRules.Falloff. 서버 전투 4곳(GameWorld.Combat.cs 즉시 · 다단 타격, GameWorld.DashAttack.cs 던지기, GameWorld.ArmPassive.cs 지속 피해)이 이걸 씀.
/// 운영값: basic.dmg_pct · skill.dmg_pct · skill.falloff_min_pct 는 tuning.csv 기본값 위에 live_override 로 덮어쓸 수 있음 (배포 없이 조절 — RuntimeSettings.TuningPct).
/// </summary>
public sealed partial class GameWorld
{
    /// <summary>요괴병기 패시브 배율 — 물리 = 1 + 선풍연격% + 열혈%, 요력 = 1 + 열혈% (열혈 = 물리/요력공격)</summary>
    (double Phys, double Mag) ArmMul(Player p, DateTime now)
    {
        if (!_armPassive.TryGetValue(p.CharId, out var s)) return (1.0, 1.0);
        float phys = now < s.PhysUntil ? s.PhysPct : 0f, all = now < s.AllUntil ? s.AllPct : 0f;
        return (ArmPassiveRules.AtkMul(phys, all), ArmPassiveRules.AtkMul(0f, all));
    }

    /// <summary>
    /// 플레이어 한 타 (기본 공격 계열 · 요괴병기 스킬 공용). dir = 시전 방향(거리 배율의 직선 방향), split = 타격 수.
    /// 거리 배율은 요괴병기 스킬만 · 지금(타격 순간) 캐릭터 · 몬스터 위치로
    /// </summary>
    HitResult PlayerRoll(Player p, SkillDef sk, Monster m, DateTime now, short dir, int split = 1)
    {
        var (phys, mag) = ArmMul(p, now);
        float falloff = PlayerDamageRules.IsBasic(sk.Id) ? 1f : SkillAreaRules.Falloff(sk, p.X, p.Z, dir, m.X, m.Z, _data.Tuning);
        double raw = PlayerDamageRules.Raw(p.Stats, sk, _data.Tuning, phys, mag, falloff, split);
        return CombatFormula.RollRaw(raw, m.Def.Def, p.Level, m.Def.Level, ArmCrit(p, now), p.Stats.CritMul, _rng);
    }

    /// <summary>
    /// 요괴병기 패시브 지속 피해(중독 · 초열) 총량 raw = (물리공격 × value% + flat) × basic.dmg_pct — 「기본공격시」 효과라 기본 공격과 같은 배율
    /// (#12 메인 판단: 기본 공격을 4배로 올린 만큼 같이 올리지 않으면 HP 1.86배 몬스터에 지속 피해가 거의 안 보임). 거리 감소 없음 · 치명 없음
    /// </summary>
    double ArmDotRaw(Player p, ArmPassiveDef d, DateTime now) =>
        (p.Stats.Atk * ArmMul(p, now).Phys * d.Value / 100.0 + d.Flat) * PlayerDamageRules.BasicMul(_data.Tuning);

    // ------------------------------------------------------------------ 운영값 (tuning 데미지 배율 3개)

    (int Basic, int Skill, int Falloff)? _tuningCsv;

    /// <summary>live_override 를 다시 읽은 뒤 (GameWorld.Commands.cs ApplyOverrides): tuning.csv 기본값 위에 basic.dmg_pct · skill.dmg_pct · skill.falloff_min_pct 운영값</summary>
    void OnDamageTuningOverridesApplied()
    {
        var t = _data.Tuning;
        _tuningCsv ??= (t.BasicDmgPct, t.SkillDmgPct, t.SkillFalloffMinPct);
        var csvv = _tuningCsv.Value;
        int Pick(string key, int csv) => Settings.TuningPct.TryGetValue(key, out var v) ? v : csv;
        t.BasicDmgPct = Pick("basic.dmg_pct", csvv.Basic);
        t.SkillDmgPct = Pick("skill.dmg_pct", csvv.Skill);
        t.SkillFalloffMinPct = Pick("skill.falloff_min_pct", csvv.Falloff);
        if (Settings.TuningPct.Count > 0)
            _log.LogInformation("데미지 운영값 적용: 기본 공격 {Basic}% · 스킬 {Skill}% · 스킬 범위 끝 {Falloff}% (tuning.csv {CB}% · {CS}% · {CF}%)",
                t.BasicDmgPct, t.SkillDmgPct, t.SkillFalloffMinPct, csvv.Basic, csvv.Skill, csvv.Falloff);
    }
}
