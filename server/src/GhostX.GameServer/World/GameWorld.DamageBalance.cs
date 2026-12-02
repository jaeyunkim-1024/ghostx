using GhostX.Shared.Data;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// #12 능력치 반영 · 데미지 밸런스 + #14 요괴병기 스킬 거리별 감소 (2026-12-02 사용자 확정 — GitHub 이슈 #12 · #14, 런처 피드백 #50).
/// 식은 Shared PlayerDamageRules (기본 공격 계열 = 물리공격 × basic.dmg_pct, 스킬 = (스킬 물리 몫 + 요력 몫) × skill.dmg_pct × 거리 배율)
/// · SkillAreaRules.Falloff. 서버 전투 4곳(GameWorld.Combat.cs 즉시 · 다단 타격, GameWorld.DashAttack.cs 던지기, GameWorld.ArmPassive.cs 지속 피해)이 이걸 씀.
/// 운영값: basic.dmg_pct · skill.dmg_pct · skill.falloff_min_pct 는 tuning.csv 기본값 위에 live_override 로 덮어쓸 수 있음 (배포 없이 조절 — RuntimeSettings.TuningPct).
/// #16 (2026-12-02 사용자 결정): 미션 방 안 권장 레벨(cap_level) 초과 제한 ① 레벨 차 보정 레벨 = min(레벨, cap) ② 피해 × (1 − 3% × 초과), 바닥 70% — 위 4곳 모두 여기서.
/// #25 (2026-12-02 사용자 확정): 데미지 랜덤 범위 — 플레이어 → 몬스터 combat.player_var_* (80 ~ 120%, 위 4곳 · 지속 피해는 틱마다),
/// 몬스터 → 플레이어 combat.mob_var_* (80 ~ 100%, GameWorld.Combat.cs MonsterHit). Shared DamageVarianceRules · 운영값으로 조절.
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
        JewelOnDeal(p, sk);   // #17 증폭옥 내구도 (GameWorld.Jewel.cs)
        var (phys, mag) = ArmMul(p, now);
        float falloff = PlayerDamageRules.IsBasic(sk.Id) ? 1f : SkillAreaRules.Falloff(sk, p.X, p.Z, dir, m.X, m.Z, _data.Tuning);
        double raw = PlayerDamageRules.Raw(p.Stats, sk, _data.Tuning, phys, mag, falloff, split) * MissionOverLevelMul(p);   // #16 제한 ②
        var (vMin, vMax) = DamageVarianceRules.Player(_data.Tuning);   // #25 플레이어 편차 80 ~ 120% (다단은 한 타씩 여기로 와서 따로 굴림)
        return CombatFormula.RollRaw(raw, m.Def.Def, PlayerAttackLevel(p), m.Def.Level, ArmCrit(p, now), p.Stats.CritMul, vMin, vMax, _rng);   // #16 제한 ①
    }

    /// <summary>
    /// 요괴병기 패시브 지속 피해(중독 · 초열) 총량 raw = (물리공격 × value% + flat) × basic.dmg_pct — 「기본공격시」 효과라 기본 공격과 같은 배율
    /// (#12 메인 판단: 기본 공격을 4배로 올린 만큼 같이 올리지 않으면 HP 1.86배 몬스터에 지속 피해가 거의 안 보임). 거리 감소 없음 · 치명 없음.
    /// #16: 미션 안 권장 레벨 초과 제한 ② 도 곱함 (레벨 차 ① 은 GameWorld.ArmPassive.cs ArmStartDot 이 PlayerAttackLevel 로)
    /// </summary>
    double ArmDotRaw(Player p, ArmPassiveDef d, DateTime now) =>
        (p.Stats.Atk * ArmMul(p, now).Phys * d.Value / 100.0 + d.Flat) * PlayerDamageRules.BasicMul(_data.Tuning) * MissionOverLevelMul(p);

    // ------------------------------------------------------------------ #16 미션 안 권장 레벨 초과 제한 (Shared MissionLevelCapRules)

    /// <summary>
    /// 지금 미션 방(본편 · 미궁 진행 MissionRun)이면 그 미션 cap_level, 아니면 0 (일반 맵 · 던전 · 튜토리얼 = 제한 없음).
    /// 관리자 「미션 보정」에서 「보정 없음」(운영값 mission.overlevel.{미션} = 0)이면 0 → 제한 ① ② 둘 다 없음
    /// </summary>
    int MissionCapOf(Player p) => MissionCapOf(MissionOf(p.Room)?.Def);

    int MissionCapOf(MissionDef? m) => m == null || Settings.MissionCapOff.Contains(m.Id) ? 0 : m.CapLevel;

    /// <summary>
    /// 미션 시작(S2C_MissionEnter First 직후 — GameWorld.Mission.cs OnMissionInstanceCreated) 때 그 사람이 제한 대상이면 노란 알림 한 줄.
    /// 서버가 판단(보정 없음 미션 · cap 이하는 안 보냄) · 기존 S2C_SystemNotice(노랑) 재사용 — 프로토콜 변경 없음. 클라는 이 문장이면 맵 이동 알림과 같은 일시 알림으로 띄움
    /// </summary>
    void SendMissionOverLevelNotice(Player p, MissionDef m)
    {
        int cap = MissionCapOf(m);
        if (!MissionLevelCapRules.Over(p.Level, cap)) return;
        _log.LogInformation("미션 {Mission} 권장 레벨 초과: {Name} 레벨 {Level} > 기준 {Cap} → 능력치 제한 · 안내", m.Id, p.Name, p.Level, cap);
        p.Session.Send(new GhostX.Shared.Net.S2C_SystemNotice { Text = MissionLevelCapRules.NoticeText, Color = MissionLevelCapRules.NoticeColor });
    }

    /// <summary>제한 ①: 레벨 차 보정에 넣을 플레이어 레벨 = 미션 방이면 min(레벨, cap_level)</summary>
    int PlayerAttackLevel(Player p) => MissionLevelCapRules.AttackLevel(p.Level, MissionCapOf(p));

    /// <summary>제한 ②: 플레이어가 주는 피해 배율 = 1 − mission.overlevel_pct% × 초과 레벨, 바닥 mission.overlevel_min_pct% (미션 방 아니거나 안 넘었으면 1)</summary>
    double MissionOverLevelMul(Player p) => MissionLevelCapRules.DamageMul(p.Level, MissionCapOf(p), _data.Tuning.Mission);

    // ------------------------------------------------------------------ 운영값 (tuning 데미지 배율 · #16 미션 제한 · #25 랜덤 범위)

    (int Basic, int Skill, int Falloff, int OverPct, int OverMin, int PMin, int PMax, int MMin, int MMax)? _tuningCsv;

    /// <summary>
    /// live_override 를 다시 읽은 뒤 (GameWorld.Commands.cs ApplyOverrides): tuning.csv 기본값 위에 basic.dmg_pct · skill.dmg_pct · skill.falloff_min_pct
    /// · #16 mission.overlevel_pct · mission.overlevel_min_pct 운영값 (키를 지우면 tuning.csv 값으로 돌아감)
    /// </summary>
    void OnDamageTuningOverridesApplied()
    {
        var t = _data.Tuning;
        _tuningCsv ??= (t.BasicDmgPct, t.SkillDmgPct, t.SkillFalloffMinPct, t.Mission.OverLevelPct, t.Mission.OverLevelMinPct,
                        t.PlayerVarMinPct, t.PlayerVarMaxPct, t.MobVarMinPct, t.MobVarMaxPct);
        var csvv = _tuningCsv.Value;
        int Pick(string key, int csv) => Settings.TuningPct.TryGetValue(key, out var v) ? v : csv;
        t.BasicDmgPct = Pick("basic.dmg_pct", csvv.Basic);
        t.SkillDmgPct = Pick("skill.dmg_pct", csvv.Skill);
        t.SkillFalloffMinPct = Pick("skill.falloff_min_pct", csvv.Falloff);
        t.Mission.OverLevelPct = Pick("mission.overlevel_pct", csvv.OverPct);
        t.Mission.OverLevelMinPct = Pick("mission.overlevel_min_pct", csvv.OverMin);
        // #25 데미지 랜덤 범위 — 최소 · 최대를 따로 덮어쓰므로 합친 결과가 최소 > 최대면 그 쪽(플레이어 / 몬스터)만 tuning.csv 값으로 두고 Error 로그
        (t.PlayerVarMinPct, t.PlayerVarMaxPct) = PickVar("player", csvv.PMin, csvv.PMax);
        (t.MobVarMinPct, t.MobVarMaxPct) = PickVar("mob", csvv.MMin, csvv.MMax);
        (int, int) PickVar(string who, int csvMin, int csvMax)
        {
            int lo = Pick($"combat.{who}_var_min_pct", csvMin), hi = Pick($"combat.{who}_var_max_pct", csvMax);
            if (DamageVarianceRules.Valid(lo, hi)) return (lo, hi);
            _log.LogError("데미지 랜덤 범위 운영값 오류: {Who} 최소 {Min}% > 최대 {Max}% — 운영값을 고칠 때까지 tuning.csv {CMin}% ~ {CMax}% 로 계산",
                who == "player" ? "플레이어 → 몬스터" : "몬스터 → 플레이어", lo, hi, csvMin, csvMax);
            return (csvMin, csvMax);
        }
        if (Settings.TuningPct.Count > 0)
            _log.LogInformation("데미지 운영값 적용: 기본 공격 {Basic}% · 스킬 {Skill}% · 스킬 범위 끝 {Falloff}% · 미션 권장 레벨 초과 레벨당 −{Over}% 바닥 {Min}% · 랜덤 범위 플레이어 {PMin}~{PMax}% 몬스터 {MMin}~{MMax}% (tuning.csv {CB}% · {CS}% · {CF}% · {CO}% · {CM}% · {CPMin}~{CPMax}% · {CMMin}~{CMMax}%)",
                t.BasicDmgPct, t.SkillDmgPct, t.SkillFalloffMinPct, t.Mission.OverLevelPct, t.Mission.OverLevelMinPct,
                t.PlayerVarMinPct, t.PlayerVarMaxPct, t.MobVarMinPct, t.MobVarMaxPct,
                csvv.Basic, csvv.Skill, csvv.Falloff, csvv.OverPct, csvv.OverMin, csvv.PMin, csvv.PMax, csvv.MMin, csvv.MMax);
        if (Settings.MissionCapOff.Count > 0)
            _log.LogInformation("미션 능력치 제한 보정 없음: 미션 {Missions}", string.Join(", ", Settings.MissionCapOff.OrderBy(x => x)));
    }
}
