using GhostX.Shared.Data;
using GhostX.Shared.Rules;

namespace GhostX.GameServer.World;

/// <summary>
/// QA-46 (2026-11-30) 기본 공격 타격 범위 — 몰려 있으면 여러 마리 동시에, 범위 밖은 안 맞음.
/// 원작 패킷 0xbcd 는 위치 · 방향만 보냄(대상 목록 없음) → 서버 범위 판정. 수학은 Shared BasicAttackRules,
/// 반지름 = 계열 기본 공격 사거리(families.csv attack_range) + 지연 여유, 각도 · 최대 수 = data/tuning.csv basic.*.
/// 근거 01.Rebuild/03.원작_동작_분석/38-기본공격_타격범위.md
/// </summary>
public sealed partial class GameWorld
{
    /// <summary>캐릭터 지금 위치 · 방향 dir(도) 기준 기본 공격에 맞는 살아 있는 몬스터 (가까운 순). skillId = 대쉬 연타 WINDMILL(3004)이면 둘레 360°</summary>
    List<Monster> BasicTargets(Player p, short dir, int skillId = 0)
    {
        var alive = new List<Monster>();
        var pos = new List<(float X, float Z)>();
        foreach (var m in p.Room.Monsters)
        {
            if (!m.Alive) continue;
            alive.Add(m);
            pos.Add((m.X, m.Z));
        }
        var t = _data.Tuning;
        var idx = BasicAttackRules.Pick(pos, p.X, p.Z, dir, p.Stats.AttackRange + RangeSlack, BasicAttackRules.ArcDeg(t, skillId), BasicAttackRules.MaxTargets(t),
                                        BasicAttackRules.Overlap(t));   // 피드백 #35: 몸이 겹친 몬스터는 방향과 상관없이
        var r = new List<Monster>(idx.Count);
        foreach (var i in idx) r.Add(alive[i]);
        return r;
    }

    /// <summary>
    /// 피드백 #35 (2026-12-01): 요괴병기 스킬 한 타에 맞는 살아 있는 몬스터 (가까운 순) — Shared SkillAreaRules (클라 타격 예측과 같은 수학).
    /// 원작 스킬 패킷 0xc1f 에 대상 목록이 없음 → 고른 대상과 상관없이 범위 안 전부(tuning skill.max_targets). 도는 동작 = 둘레 원, single = 앞 반원, line = 앞 직선
    /// </summary>
    List<Monster> SkillTargets(Player p, SkillDef sk, short dir)
    {
        var alive = new List<Monster>();
        var pos = new List<(float X, float Z)>();
        foreach (var m in p.Room.Monsters)
        {
            if (!m.Alive) continue;
            alive.Add(m);
            pos.Add((m.X, m.Z));
        }
        var idx = SkillAreaRules.Pick(sk, pos, p.X, p.Z, dir, _data.Tuning);
        var r = new List<Monster>(idx.Count);
        foreach (var i in idx) r.Add(alive[i]);
        return r;
    }
}
