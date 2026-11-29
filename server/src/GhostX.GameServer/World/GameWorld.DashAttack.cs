using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// 대쉬 공격 (QA-27) — 대쉬 중 A. 근거 01.Rebuild/03.원작_동작_분석/37-조작법_키_대조.md §6 · Shared DashAttackRules (중국판 hmzy.exe).
/// 클라는 기존 C2S_UseSkill 에 리메이크 번호 3004~3007 (skills.csv 밖)을 실어 보냄 → 프로토콜 모양은 그대로, 판정은 기존 예약 타격(_skillHits) 재사용.
/// - 3004 세검 CA_X_WINDMILL: 대쉬 상태(MoveState.Dash)에서만. 원작 sap atk 0.167 · 0.500 초에 기본 공격 판정 두 번 (사거리 = 계열 기본 공격, 배율 = 기본 공격 — 추정)
/// - 3005 너클 CA_X_SEIZE: 대쉬 상태에서만. seize 0.300 초에 앞쪽 기본 공격 사거리 안 가장 가까운 몬스터(보스 제외 — 추정)를 잡음 →
///   잡으면 같은 방에 S2C_SkillCast(3005, 대상 = 잡힌 몬스터) 한 번 더 (원작 0xbd3 단계 0 응답에 대상 번호 — 0x440e60).
///   잡힌 몬스터: 행동 멈춤(AirborneUntil — AI 건너뜀) · 매 틱 캐릭터 앞 HoldFront 에 붙음 (원작 0x41214b), HoldSeconds(추정) 뒤 놓음
/// - 3006 잡고 치기 CA_X_SEIZE_ATK: 잡은 동안만, atk 0.533 초에 잡힌 몬스터 한 타 (기본 공격 배율 — 추정)
/// - 3007 던지기 CA_X_THROW: 잡은 동안만, throw 0.700 초에 한 타 + 띄우기(H1 · 800ms — 추정) 후 놓음
/// </summary>
public sealed partial class GameWorld
{
    sealed class SeizeHold
    {
        public Player P = null!;
        public Room Room = null!;
        public Monster? M;            // null = 아직 잡기 판정 전
        public DateTime GrabAt;       // 잡기 판정 시각 (sap seize)
        public DateTime Until;        // 놓는 시각
    }

    /// <summary>캐릭터 번호 → 잡기 (판정 대기 · 잡는 중)</summary>
    readonly Dictionary<long, SeizeHold> _seize = new();
    readonly Dictionary<int, SkillDef> _dashSkillDefs = new();

    static readonly SkillDef s_throwKnock = new() { KnockHeight = DashAttackRules.ThrowKnockHeight, KnockMs = DashAttackRules.ThrowKnockMs };

    /// <summary>판정용 스킬 값 — 기본 공격(3001)의 배율 · 고정치를 그대로 (추정, DashAttackRules.HitCoefMul). 사거리는 Basic 판정이 계열 기본 공격 사거리를 씀</summary>
    SkillDef DashSkillDef(int id)
    {
        if (_dashSkillDefs.TryGetValue(id, out var d)) return d;
        _data.Skills.TryGetValue(StatCalc.BasicAttackSkillId, out var basic);
        int hits = id == DashAttackRules.Windmill ? DashAttackRules.WindmillHits.Length : 1;
        d = new SkillDef
        {
            Id = id, Name = id == DashAttackRules.Windmill ? "대쉬 공격" : id == DashAttackRules.Seize ? "잡기" : id == DashAttackRules.SeizeAtk ? "잡고 치기" : "던지기",
            User = SkillUser.Player, Shape = SkillShape.Single,
            // 예약 타격은 한 타 = 전체 ÷ 타격 수 → 전체 = 한 타 × 타격 수 (한 타 = 기본 공격 한 타)
            Coef = (basic?.Coef ?? 1f) * DashAttackRules.HitCoefMul * hits, Flat = (basic?.Flat ?? 0f) * hits,
            Range = basic?.Range ?? 2f,
        };
        _dashSkillDefs[id] = d;
        return d;
    }

    /// <summary>OnUseSkill 의 대쉬 공격 갈래 (Ready · Dead · Armed 검사 뒤)</summary>
    void OnDashSkill(Player p, C2S_UseSkill u)
    {
        var now = DateTime.UtcNow;
        int id = u.SkillId;
        if (p.NextSkillAt.TryGetValue(id, out var next) && now < next.AddMilliseconds(-100)) { Fail(p, u, SkillFailReason.Cooldown); return; }
        bool holding = _seize.TryGetValue(p.CharId, out var hold) && hold.M != null && hold.M.Alive && now < hold.Until;
        switch (id)
        {
            case DashAttackRules.Windmill:
            case DashAttackRules.Seize:
                // 원작 0x41eea5: 대쉬 상태(0x1a)에서 A 만. 계열이 맞아야 (0x428964 스위치 — 그 밖 계열은 원작도 아무것도 안 함)
                if (p.State != MoveState.Dash || DashAttackRules.ForFamily(p.FamilyId) != id || holding || _seize.ContainsKey(p.CharId))
                { Fail(p, u, SkillFailReason.NotReady); return; }
                break;
            case DashAttackRules.SeizeAtk:
            case DashAttackRules.Throw:
                if (!holding || p.FamilyId != DashAttackRules.FamilyKnuckle) { Fail(p, u, SkillFailReason.NotReady); return; }
                break;
            default:
                Fail(p, u, SkillFailReason.NoSkill); return;
        }
        // 다음 입력은 동작이 끝난 뒤 (원작: 동작 중 상태 0xe · 0x1b · 0x1c 에서 같은 입력 없음)
        p.NextSkillAt[id] = now.AddSeconds(DashAttackRules.LengthOf(id));
        p.Dir = (short)(((u.Dir % 360) + 360) % 360);
        p.LastCombatAt = now;
        p.Room.Broadcast(new S2C_SkillCast { CasterId = p.CharId, SkillId = id, TargetId = 0, Dir = p.Dir, X = p.X, Z = p.Z });
        var sk = DashSkillDef(id);
        switch (id)
        {
            case DashAttackRules.Windmill:
                foreach (var t in DashAttackRules.WindmillHits)
                    _skillHits.Add(new PendingSkillHit { Caster = p, Room = p.Room, Skill = sk, At = now.AddSeconds(t), Dir = p.Dir, TargetId = 0, Split = DashAttackRules.WindmillHits.Length, Basic = true, Cancelable = true, CastAt = now });
                break;
            case DashAttackRules.Seize:
                _seize[p.CharId] = new SeizeHold { P = p, Room = p.Room, GrabAt = now.AddSeconds(DashHitAt(DashAttackRules.SeizeLen, DashAttackRules.SeizeAt)), Until = now.AddSeconds(DashAttackRules.SeizeLen) };
                break;
            case DashAttackRules.SeizeAtk:
                _skillHits.Add(new PendingSkillHit { Caster = p, Room = p.Room, Skill = sk, At = now.AddSeconds(DashHitAt(DashAttackRules.SeizeAtkLen, DashAttackRules.SeizeAtkHit)), Dir = p.Dir, TargetId = hold!.M!.EntityId, Split = 1, Basic = true, Cancelable = true, CastAt = now });
                break;
            case DashAttackRules.Throw:
                _pendingThrows.Add((p, hold!.M!, now.AddSeconds(DashHitAt(DashAttackRules.ThrowLen, DashAttackRules.ThrowAt))));
                break;
        }
    }

    readonly List<(Player P, Monster M, DateTime At)> _pendingThrows = new();

    /// <summary>
    /// QA-55 (2026-11-30 메인 결정): 대쉬 공격 한 타(잡기 3005 · 잡고 치기 3006 · 던지기 3007) 타격 = tuning basic.hit_at_pct 0(기본) 이면 원작 시각,
    /// 0 보다 크면 동작 길이 × %. 대쉬 연타 3004 는 한 동작에 원작 타격 두 번(0.167 · 0.500)이라 늘 원작 시각. 값이 없으면 Error 로그 후 원작 시각
    /// </summary>
    double DashHitAt(float len, float original)
    {
        var s = BasicAttackRules.HitAtSeconds(_data.Tuning, len, original);
        if (s >= 0) return s;
        _log.LogError("타격 시점: tuning.csv basic.hit_at_pct 가 없음 — 대쉬 공격을 원작 타격 시각 {Orig}초로 판정", original);
        return original;
    }

    /// <summary>틱마다 (UpdateSkillHits 앞에서): 잡기 판정 · 잡힌 몬스터 붙이기 · 놓기 · 던지기</summary>
    void UpdateDashAttack(DateTime now)
    {
        if (_seize.Count > 0)
        {
            List<long>? done = null;
            foreach (var (charId, h) in _seize)
            {
                var p = h.P;
                bool gone = p.Dead || p.Room != h.Room || !p.Armed || p.FamilyId != DashAttackRules.FamilyKnuckle;
                if (h.M == null)
                {
                    if (gone) { (done ??= new()).Add(charId); continue; }
                    if (now < h.GrabAt) continue;
                    var m = SeizeTarget(p);
                    if (m == null) { (done ??= new()).Add(charId); continue; }   // 헛잡기 — 원작도 대상이 없으면 동작만
                    h.M = m;
                    m.State = MoveState.Idle;   // 끌려가는 동안 달리기 동작이 안 나오게
                    h.Until = now.AddSeconds(DashAttackRules.HoldSeconds);
                    Freeze(m, h.Until);
                    if (m.AiPhase == Monster.Phase.Idle) Aggro(m, p, now);
                    p.Room.Broadcast(new S2C_SkillCast { CasterId = p.CharId, SkillId = DashAttackRules.Seize, TargetId = m.EntityId, Dir = p.Dir, X = p.X, Z = p.Z });
                    _log.LogInformation("대쉬 잡기 성공: {Name} → 몬스터 {Mob}({Id})", p.Name, m.Def.Name, m.EntityId);
                }
                if (gone || !h.M.Alive || now >= h.Until) { (done ??= new()).Add(charId); continue; }
                Attach(p, h.M, h.Until);
            }
            if (done != null) foreach (var id in done) _seize.Remove(id);
        }
        for (int i = _pendingThrows.Count - 1; i >= 0; i--)
        {
            var (p, m, at) = _pendingThrows[i];
            if (now < at) continue;
            _pendingThrows.RemoveAt(i);
            if (!_seize.TryGetValue(p.CharId, out var h) || h.M != m) continue;   // 그 사이 놓침
            _seize.Remove(p.CharId);
            if (p.Dead || !p.Armed || p.Room != m.Room || !m.Alive) continue;
            ThrowHit(p, m, now);
        }
    }

    /// <summary>잡을 대상: 앞쪽(몸 방향 ±90°) 기본 공격 사거리 안 가장 가까운 살아 있는 몬스터, 보스 제외 (추정)</summary>
    Monster? SeizeTarget(Player p)
    {
        var rad = p.Dir * MathF.PI / 180f;
        float fx = MathF.Sin(rad), fz = MathF.Cos(rad);
        float range = p.Stats.AttackRange + RangeSlack;
        Monster? best = null; float bestD = float.MaxValue;
        foreach (var m in p.Room.Monsters)
        {
            if (!m.Alive || m.Def.Boss) continue;
            float dx = m.X - p.X, dz = m.Z - p.Z;
            float d = MathF.Sqrt(dx * dx + dz * dz);
            if (d > range || dx * fx + dz * fz < -0.1f) continue;
            if (d < bestD) { best = m; bestD = d; }
        }
        return best;
    }

    /// <summary>잡힌 동안 몬스터 행동 멈춤 — 띄우기와 같은 칸(AirborneUntil, AI 가 건너뜀)</summary>
    static void Freeze(Monster m, DateTime until)
    {
        if (m.AirborneUntil < until) { m.AirborneFrom = DateTime.UtcNow; m.AirborneUntil = until; }
        if (m.SwingPhase != Monster.Swing.None) m.ClearSwing();
        if (m.NextAttackAt < until) m.NextAttackAt = until;
    }

    /// <summary>잡힌 몬스터를 캐릭터 앞에 붙임 (원작 0x41214b — 매 프레임 캐릭터 자리로)</summary>
    static void Attach(Player p, Monster m, DateTime until)
    {
        var rad = p.Dir * MathF.PI / 180f;
        float x = p.X + MathF.Sin(rad) * DashAttackRules.HoldFront, z = p.Z + MathF.Cos(rad) * DashAttackRules.HoldFront;
        short dir = (short)((p.Dir + 180) % 360);   // 캐릭터를 봄
        if (MathF.Abs(m.X - x) > 0.01f || MathF.Abs(m.Z - z) > 0.01f || m.Dir != dir) { m.X = x; m.Z = z; m.Dir = dir; m.Dirty = true; }
        Freeze(m, until);
    }

    /// <summary>던지기 타격 (throw 0.700 초): 한 타 + 띄우기 → 놓음</summary>
    void ThrowHit(Player p, Monster m, DateTime now)
    {
        var sk = DashSkillDef(DashAttackRules.Throw);
        var hit = CombatFormula.Roll(ArmAtk(p, now), sk.Coef, sk.Flat, m.Def.Def, p.Level, m.Def.Level, ArmCrit(p, now), p.Stats.CritMul, _rng);
        m.Hp = Math.Max(0, m.Hp - hit.Damage);
        m.Threat[p.CharId] = (m.Threat.TryGetValue(p.CharId, out var t) ? t : 0) + hit.Damage;
        var dh = new DamageHit { TargetId = m.EntityId, Damage = hit.Damage, Crit = hit.Crit, Hp = m.Hp, MaxHp = m.MaxHp };
        m.AirborneUntil = now;   // 잡기 멈춤을 풀고 띄우기 시간으로 다시
        if (m.Hp > 0) Knock(m, dh, s_throwKnock, now);
        var batch = new S2C_DamageBatch { ServerTick = _tick, SourceId = p.CharId, SkillId = DashAttackRules.Throw };
        batch.Hits.Add(dh);
        p.Room.Broadcast(batch);
        MissionOnHits(p, 1, now);
        PassiveOnBasicHit(p);
        ArmPassiveOnAttack(p, new List<Monster> { m }, true, now);
        if (m.Hp == 0) KillMonster(m, p, now);
    }
}
