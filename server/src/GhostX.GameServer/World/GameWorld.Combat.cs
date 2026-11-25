using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// W9 전투·몬스터 (설계 06 §3-5 (C), §4-2 틱 3~6, §6-2·§6-3·§6-4). 전부 로직 스레드.
/// </summary>
public sealed partial class GameWorld
{
    /// <summary>판정 거리 여유 (지연으로 클라가 본 위치와 어긋나는 몫, m) — 임시</summary>
    public const float RangeSlack = 0.5f;
    /// <summary>몬스터 공격 사거리 안으로 붙을 때 멈추는 비율</summary>
    const float ChaseStopRatio = 0.85f;
    /// <summary>몬스터 치명 (설계에 없음 — 플레이어 기본값과 같게, 임시)</summary>
    const float MonsterCritRate = 0.05f, MonsterCritMul = 1.5f;
    /// <summary>보스 HP 파티 배율 (설계 §6-3): × (1 + 0.6(n−1))</summary>
    public const double BossHpPerExtraMember = 0.6;
    /// <summary>부활 HP 비율 (설계 §6-4)</summary>
    public const double ReviveHpRatio = 0.5;

    readonly Random _rng = new();

    // ------------------------------------------------------------------ 스탯

    /// <summary>장착 장비 기준으로 최종 스탯 다시 계산 (입장·레벨업 — 장비 변경은 W10)</summary>
    void ApplyStats(Player p, IEnumerable<int> equippedItemIds)
    {
        var ids = equippedItemIds.ToList();
        if (!ReferenceEquals(ids, p.Equipped)) { p.Equipped.Clear(); p.Equipped.AddRange(ids); }
        var st = StatCalc.Compute(_data, p.Level, p.Equipped);
        p.Stats = st;
        p.MaxHp = st.MaxHp;
        p.MaxMp = st.MaxMp;
        p.MoveSpeed = st.MoveSpeed;
        if (st.FamilyId != 0) p.FamilyId = st.FamilyId;
    }

    static IEnumerable<int> EquippedIds(Player p) => p.Equipped.ToList();

    // ------------------------------------------------------------------ 스폰

    /// <summary>인스턴스 생성 때 spawns.csv 대로 (구역 안 무작위 위치, 인스턴스 시드). 보스 HP 는 파티 인원 배율</summary>
    void SpawnMonsters(Room room, int partySize)
    {
        foreach (var sp in room.Map.Spawns)
        {
            if (!_data.Monsters.TryGetValue(sp.MonsterId, out var def)) continue;
            for (int i = 0; i < sp.Count; i++)
            {
                var (x, z) = RandomPointIn(room.Rng, sp.X, sp.Z, sp.Radius);
                var hp = def.Boss ? (int)Math.Round(def.Hp * (1 + BossHpPerExtraMember * (Math.Max(1, partySize) - 1))) : def.Hp;
                var m = new Monster(def, sp, room, x, z, hp) { Dir = (short)room.Rng.Next(360) };
                if (def.Boss) m.NextPatternAt = DateTime.MaxValue;   // 전투 시작 때 정함
                room.AddMonster(m);
            }
        }
    }

    static (float, float) RandomPointIn(Random rng, float cx, float cz, float radius)
    {
        if (radius <= 0) return (cx, cz);
        var a = rng.NextDouble() * Math.PI * 2;
        var r = radius * Math.Sqrt(rng.NextDouble());
        return (cx + (float)(r * Math.Cos(a)), cz + (float)(r * Math.Sin(a)));
    }

    // ------------------------------------------------------------------ 플레이어 스킬

    static float Dist(float x1, float z1, float x2, float z2)
    {
        var dx = x1 - x2; var dz = z1 - z2;
        return MathF.Sqrt(dx * dx + dz * dz);
    }

    static void Fail(Player p, C2S_UseSkill u, SkillFailReason r) =>
        p.Session.Send(new S2C_SkillFail { Seq = u.Seq, SkillId = u.SkillId, Reason = r });

    /// <summary>설계 §3-5 (C): 쿨타임·MP·사거리·대상 생존 검사 → CombatFormula (난수는 서버만)</summary>
    void OnUseSkill(Player p, C2S_UseSkill u)
    {
        if (!p.Ready) { Fail(p, u, SkillFailReason.NotReady); return; }
        if (p.Dead) { Fail(p, u, SkillFailReason.Dead); return; }
        if (!_data.Skills.TryGetValue(u.SkillId, out var sk) || sk.User != SkillUser.Player || !p.Skills.Contains(sk.Id))
        { Fail(p, u, SkillFailReason.NoSkill); return; }

        var now = DateTime.UtcNow;
        bool basic = sk.Id == StatCalc.BasicAttackSkillId;
        var cooldown = basic ? p.Stats.AttackInterval : sk.Cooldown;
        // 쿨타임: 지연 묶임 대비 50ms 여유
        if (p.NextSkillAt.TryGetValue(sk.Id, out var next) && now < next.AddMilliseconds(-50)) { Fail(p, u, SkillFailReason.Cooldown); return; }
        if (p.Mp < sk.Mp) { Fail(p, u, SkillFailReason.NoMp); return; }

        var targets = new List<Monster>();
        if (sk.Shape == SkillShape.Single && u.TargetId == 0)
        {
            // 원작식 액션: 대상 없이 눌러도 휘두름. 사거리 안에서 가장 가까운 몬스터를 맞히고, 없으면 헛손질 (쿨타임은 돔)
            var range = basic ? p.Stats.AttackRange : sk.Range;
            var near = p.Room.Monsters.Where(m => m.Alive && Dist(p.X, p.Z, m.X, m.Z) <= range + RangeSlack)
                                      .OrderBy(m => Dist(p.X, p.Z, m.X, m.Z)).FirstOrDefault();
            if (near != null) targets.Add(near);
        }
        else if (sk.Shape == SkillShape.Single)
        {
            var m = p.Room.FindMonster(u.TargetId);
            if (m == null || !m.Alive) { Fail(p, u, SkillFailReason.NoTarget); return; }
            var range = basic ? p.Stats.AttackRange : sk.Range;
            if (Dist(p.X, p.Z, m.X, m.Z) > range + RangeSlack) { Fail(p, u, SkillFailReason.OutOfRange); return; }
            targets.Add(m);
        }
        else
        {
            targets.AddRange(p.Room.Monsters.Where(m => m.Alive && Dist(p.X, p.Z, m.X, m.Z) <= sk.Radius + RangeSlack));
        }

        SetArmed(p, true);   // 펫 상태에서 공격하면 소환부터 (클라도 같은 순서로 연출)
        p.NextSkillAt[sk.Id] = now.AddSeconds(cooldown);
        if (sk.Mp > 0)
        {
            p.Mp -= sk.Mp;
            SendSelfStats(p);
        }
        p.Dir = (short)(((u.Dir % 360) + 360) % 360);
        p.LastCombatAt = now;

        p.Room.Broadcast(new S2C_SkillCast { CasterId = p.CharId, SkillId = sk.Id, TargetId = u.TargetId, Dir = p.Dir, X = p.X, Z = p.Z });
        if (targets.Count == 0) return;   // 헛손질 (빈 원형 스킬, 대상 없는 공격)

        var batch = new S2C_DamageBatch { ServerTick = _tick, SourceId = p.CharId, SkillId = sk.Id };
        var killed = new List<Monster>();
        foreach (var m in targets)
        {
            var hit = CombatFormula.Roll(p.Stats.Atk, sk.Coef, sk.Flat, m.Def.Def, p.Level, m.Def.Level, p.Stats.CritRate, p.Stats.CritMul, _rng);
            m.Hp = Math.Max(0, m.Hp - hit.Damage);
            m.Threat[p.CharId] = (m.Threat.TryGetValue(p.CharId, out var t) ? t : 0) + hit.Damage;
            batch.Hits.Add(new DamageHit { TargetId = m.EntityId, Damage = hit.Damage, Crit = hit.Crit, Hp = m.Hp, MaxHp = m.MaxHp });
            if (m.Hp == 0) killed.Add(m);
            else if (m.AiPhase == Monster.Phase.Idle) Aggro(m, p, now);
        }
        p.Room.Broadcast(batch);
        foreach (var m in killed) KillMonster(m, p, now);
    }

    /// <summary>요괴병기 소환·회수. 무기가 없으면 소환할 것이 없음</summary>
    void SetArmed(Player p, bool armed)
    {
        if (armed && (p.WeaponItemId == 0 || p.Dead)) armed = false;
        if (p.Armed == armed) return;
        p.Armed = armed;
        p.Room?.Broadcast(new S2C_ArmedChanged { EntityId = p.CharId, Armed = armed });
    }

    void SendSelfStats(Player p) =>
        p.Session.Send(new S2C_SelfStats { Hp = p.Hp, MaxHp = p.MaxHp, Mp = p.Mp, MaxMp = p.MaxMp });

    // ------------------------------------------------------------------ 처치·경험치

    void KillMonster(Monster m, Player killer, DateTime now)
    {
        m.AiPhase = Monster.Phase.Dead;
        m.State = MoveState.Idle;
        m.Threat.Clear();
        m.TargetId = 0;
        m.PatternPending = false;
        var respawn = Settings.RespawnFor(m.Def.Id, m.Def.Respawn);   // 운영값 respawn.{몬스터} / respawn.mult
        m.RespawnAt = m.Def.Respawn > 0 && respawn > 0 ? now.AddSeconds(respawn) : DateTime.MaxValue;
        m.Room.Broadcast(new S2C_EntityDie { EntityId = m.EntityId, KillerId = killer.CharId });

        GiveExp(m, killer);
        OnMonsterLoot(m, killer);

        if (m.Def.Boss) OnDungeonCleared(m.Room);
    }

    /// <summary>W10: 드롭 굴림(drops.csv)·골드(gold_min~max)·소유권(막타 파티 10초) — GameWorld.Items.cs</summary>
    partial void OnMonsterLootPartial(Monster m, Player killer);
    void OnMonsterLoot(Monster m, Player killer) => OnMonsterLootPartial(m, killer);

    /// <summary>파티 중 같은 룸·30m 안·살아 있는 인원 (막타 친 사람이 항상 첫 번째) — 경험치·골드 분배 공용</summary>
    List<Player> ShareMembers(Monster m, Player killer)
    {
        var list = new List<Player> { killer };
        if (killer.Party != null)
            list.AddRange(killer.Party.Members.Where(x => x != killer && x.Room == m.Room && !x.Dead && Dist(x.X, x.Z, m.X, m.Z) <= ExpRules.PartyShareRange));
        return list;
    }

    /// <summary>설계 §6-4: 막타 친 사람의 파티 중 같은 룸·30m 안 인원에게 균등 (보너스 1+0.1(n−1)), 5레벨 이상 낮은 몹 ×0.5</summary>
    void GiveExp(Monster m, Player killer)
    {
        var members = killer.Party != null
            ? killer.Party.Members.Where(x => x.Room == m.Room && !x.Dead && Dist(x.X, x.Z, m.X, m.Z) <= ExpRules.PartyShareRange).ToList()
            : new List<Player>();
        if (!members.Contains(killer)) members.Add(killer);

        var baseExp = (int)Math.Round(m.Def.Exp * Settings.ExpMult, MidpointRounding.AwayFromZero);   // 운영값 exp.mult
        foreach (var p in members)
        {
            var amount = ExpRules.ForMember(baseExp, members.Count, p.Level, m.Def.Level);
            if (amount <= 0) continue;
            AddExp(p, amount);
        }
    }

    void AddExp(Player p, long amount)
    {
        var g = ExpRules.Add(_data, p.Level, p.Exp, amount);
        p.Exp = g.Exp;
        if (g.LevelsGained > 0)
        {
            p.Level = (short)g.Level;
            ApplyStats(p, EquippedIds(p));
            p.Hp = p.MaxHp;   // 레벨업 시 가득 (원작 동작 미확인 — 일반적 관례, 임시)
            p.Mp = p.MaxMp;
            p.Room.Broadcast(new S2C_LevelUp { EntityId = p.CharId, Level = p.Level, Hp = p.Hp, MaxHp = p.MaxHp, Mp = p.Mp, MaxMp = p.MaxMp });
            SaveCharacter(p);   // W11 이벤트 저장: 레벨업
        }
        var need = p.Level >= _data.Player.MaxLevel ? 0 : _data.ExpToNext(p.Level);
        p.Session.Send(new S2C_ExpGain { Gained = (int)amount, Exp = p.Exp, Level = p.Level, Need = Math.Max(0, need) });
    }

    // ------------------------------------------------------------------ 몬스터 AI (틱마다)

    void Aggro(Monster m, Player p, DateTime now)
    {
        if (m.AiPhase == Monster.Phase.Return || !m.Alive) return;
        if (!m.Threat.ContainsKey(p.CharId)) m.Threat[p.CharId] = 0;
        if (m.AiPhase == Monster.Phase.Idle)
        {
            m.AiPhase = Monster.Phase.Chase;
            m.NextAttackAt = now;   // 붙자마자 한 대
            if (m.Def.Boss && m.NextPatternAt == DateTime.MaxValue && _data.Skills.TryGetValue(m.Def.SkillId, out var sk))
                m.NextPatternAt = now.AddSeconds(sk.Cooldown);
        }
    }

    /// <summary>위협이 가장 큰 살아 있는 같은 룸 플레이어</summary>
    static Player? PickTarget(Monster m)
    {
        Player? best = null; double bestT = -1;
        foreach (var (id, t) in m.Threat)
        {
            var p = m.Room.FindPlayer(id);
            if (p == null || p.Dead || !p.Ready) continue;
            if (t > bestT) { best = p; bestT = t; }
        }
        return best;
    }

    void UpdateMonsters(Room room, DateTime now)
    {
        var dt = (float)TickInterval.TotalSeconds;
        foreach (var m in room.Monsters)
        {
            if (m.AiPhase == Monster.Phase.Dead)
            {
                if (now >= m.RespawnAt) RespawnMonster(m);
                continue;
            }

            // 보스 패턴: 예고한 자리 치기
            if (m.PatternPending && now >= m.PatternHitAt) ResolvePattern(m, now);

            if (m.AiPhase == Monster.Phase.Idle)
            {
                // 어그로 범위 안 가장 가까운 플레이어
                Player? near = null; float nd = float.MaxValue;
                foreach (var p in room.Players)
                {
                    if (p.Dead || !p.Ready) continue;
                    var d = Dist(p.X, p.Z, m.X, m.Z);
                    if (d <= m.Def.AggroRange && d < nd) { near = p; nd = d; }
                }
                if (near != null) Aggro(m, near, now);
                continue;
            }

            if (m.AiPhase == Monster.Phase.Return)
            {
                if (StepToward(m, m.HomeX, m.HomeZ, m.Def.MoveSpeed * 1.5f * dt, 0.2f))
                {
                    m.AiPhase = Monster.Phase.Idle;
                    m.State = MoveState.Idle;
                    m.Dirty = true;
                }
                continue;
            }

            // Chase
            var target = PickTarget(m);
            if (target == null || Dist(m.X, m.Z, m.HomeX, m.HomeZ) > m.LeashRange)
            {
                StartReturn(m);
                continue;
            }
            m.TargetId = target.CharId;
            var dist = Dist(m.X, m.Z, target.X, target.Z);
            if (dist > m.Def.AttackRange)
            {
                StepToward(m, target.X, target.Z, m.Def.MoveSpeed * dt, m.Def.AttackRange * ChaseStopRatio);
            }
            else
            {
                if (m.State != MoveState.Idle) { m.State = MoveState.Idle; m.Dirty = true; }
                FaceToward(m, target.X, target.Z);
                if (now >= m.NextAttackAt)
                {
                    m.NextAttackAt = now.AddSeconds(m.Def.AttackInterval);
                    MonsterHit(m, new[] { target }, 1.0, 0, 0, now);
                }
            }

            if (m.Def.Boss && !m.PatternPending && now >= m.NextPatternAt) StartPattern(m, target, now);
        }
    }

    void StartReturn(Monster m)
    {
        m.AiPhase = Monster.Phase.Return;
        m.Threat.Clear();
        m.TargetId = 0;
        m.PatternPending = false;
        if (m.Def.Boss) m.NextPatternAt = DateTime.MaxValue;
        m.Hp = m.MaxHp;   // 복귀하면 회복 (리시)
    }

    /// <summary>한 틱만큼 이동. stopAt 안으로 들어오면 true</summary>
    static bool StepToward(Monster m, float tx, float tz, float step, float stopAt)
    {
        var d = Dist(m.X, m.Z, tx, tz);
        if (d <= stopAt) return true;
        var move = Math.Min(step, d - stopAt);
        m.X += (tx - m.X) / d * move;
        m.Z += (tz - m.Z) / d * move;
        FaceToward(m, tx, tz);
        m.State = MoveState.Run;
        m.Dirty = true;
        return d - move <= stopAt + 0.001f;
    }

    /// <summary>Dir 규칙: 0 = +Z, 시계 방향(+X = 90)</summary>
    static void FaceToward(Monster m, float tx, float tz)
    {
        var dx = tx - m.X; var dz = tz - m.Z;
        if (dx * dx + dz * dz < 1e-6f) return;
        var deg = (short)(((int)Math.Round(Math.Atan2(dx, dz) * 180 / Math.PI) % 360 + 360) % 360);
        if (deg != m.Dir) { m.Dir = deg; m.Dirty = true; }
    }

    void MonsterHit(Monster m, IReadOnlyList<Player> targets, double coef, double flat, int skillId, DateTime now)
    {
        m.Room.Broadcast(new S2C_SkillCast { CasterId = m.EntityId, SkillId = skillId, TargetId = targets.Count == 1 ? targets[0].CharId : 0, Dir = m.Dir, X = m.X, Z = m.Z });
        var batch = new S2C_DamageBatch { ServerTick = _tick, SourceId = m.EntityId, SkillId = skillId };
        var died = new List<Player>();
        foreach (var p in targets)
        {
            if (p.Dead) continue;
            var hit = CombatFormula.Roll(m.Def.Atk, coef, flat, p.Stats.Def, m.Def.Level, p.Level, MonsterCritRate, MonsterCritMul, _rng);
            p.Hp = Math.Max(0, p.Hp - hit.Damage);
            p.LastCombatAt = now;
            batch.Hits.Add(new DamageHit { TargetId = p.CharId, Damage = hit.Damage, Crit = hit.Crit, Hp = p.Hp, MaxHp = p.MaxHp });
            if (p.Hp == 0) died.Add(p);
        }
        if (batch.Hits.Count > 0) m.Room.Broadcast(batch);
        foreach (var p in died) KillPlayer(p, m.EntityId);
    }

    // ---- 보스 패턴 (설계 §6-3: 10초마다 내려찍기, 반경 5m, 계수 2.0, 1.5초 전 바닥 표시) ----

    void StartPattern(Monster m, Player target, DateTime now)
    {
        if (!_data.Skills.TryGetValue(m.Def.SkillId, out var sk)) { m.NextPatternAt = DateTime.MaxValue; return; }
        m.PatternPending = true;
        m.PatternX = target.X;
        m.PatternZ = target.Z;
        m.PatternHitAt = now.AddSeconds(sk.Cast);
        m.NextPatternAt = now.AddSeconds(sk.Cooldown);
        m.Room.Broadcast(new S2C_SkillWarning
        {
            CasterId = m.EntityId, SkillId = sk.Id, X = m.PatternX, Z = m.PatternZ, Radius = sk.Radius, DelayMs = (int)(sk.Cast * 1000),
        });
    }

    void ResolvePattern(Monster m, DateTime now)
    {
        m.PatternPending = false;
        if (!_data.Skills.TryGetValue(m.Def.SkillId, out var sk)) return;
        var hits = m.Room.Players.Where(p => !p.Dead && p.Ready && Dist(p.X, p.Z, m.PatternX, m.PatternZ) <= sk.Radius).ToList();
        MonsterHit(m, hits, sk.Coef, sk.Flat, sk.Id, now);
    }

    void RespawnMonster(Monster m)
    {
        var sp = m.Spawn;
        var (x, z) = sp != null ? RandomPointIn(m.Room.Rng, sp.X, sp.Z, sp.Radius) : (m.HomeX, m.HomeZ);
        m.HomeX = m.X = x; m.HomeZ = m.Z = z;
        m.Hp = m.MaxHp;
        m.AiPhase = Monster.Phase.Idle;
        m.State = MoveState.Idle;
        m.Dirty = false;
        m.Room.Broadcast(new S2C_EntitySpawn { Entity = m.ToInfo() });
    }

    // ------------------------------------------------------------------ 플레이어 사망·부활·회복

    void KillPlayer(Player p, long killerId)
    {
        p.Dead = true;
        p.Hp = 0;
        p.State = MoveState.Idle;
        p.Room.Broadcast(new S2C_EntityDie { EntityId = p.CharId, KillerId = killerId });
        foreach (var m in p.Room.Monsters) m.Threat.Remove(p.CharId);
        SaveCharacter(p);   // W11 이벤트 저장: 사망
    }

    /// <summary>설계 §6-4: 경험치 손실 없음, 마을 또는 던전 입구에서 HP 50%</summary>
    void OnRevive(Player p, bool toTown)
    {
        if (!p.Dead) return;
        p.Dead = false;
        p.Hp = Math.Max(1, (int)Math.Round(p.MaxHp * ReviveHpRatio));
        p.LastCombatAt = DateTime.UtcNow;
        if (toTown && p.Room.IsInstance)
        {
            var town = DefaultTown();
            MovePlayerTo(p, town, town.Map.SpawnX, town.Map.SpawnZ, (short)town.Map.Dir);
            p.Party?.Send(p.Party.ToState());
            return;
        }
        // 지금 맵 입구 (던전 입구 / 마을 입장 위치)
        p.X = p.Room.Map.SpawnX; p.Z = p.Room.Map.SpawnZ; p.Dir = (short)p.Room.Map.Dir;
        p.LastMoveAt = DateTime.UtcNow;
        p.Room.Broadcast(new S2C_Respawn { EntityId = p.CharId, X = p.X, Z = p.Z, Hp = p.Hp, MaxHp = p.MaxHp });
        SendSelfStats(p);
        SaveCharacter(p);   // W11 이벤트 저장: 부활 (마을로 가는 경우는 MovePlayerTo 가 저장)
    }

    /// <summary>1초마다: 비전투 regen_delay(5초) 지난 플레이어 HP·MP 를 최대치의 regen_rate(2%) 씩</summary>
    void Regen(DateTime now)
    {
        var delay = TimeSpan.FromSeconds(_data.Player.RegenDelay);
        var rate = _data.Player.RegenRate;
        foreach (var p in _players.Values)
        {
            if (p.Dead || now - p.LastCombatAt < delay) continue;
            if (p.Hp >= p.MaxHp && p.Mp >= p.MaxMp) continue;
            p.Hp = Math.Min(p.MaxHp, p.Hp + Math.Max(1, (int)Math.Ceiling(p.MaxHp * rate)));
            p.Mp = Math.Min(p.MaxMp, p.Mp + Math.Max(1, (int)Math.Ceiling(p.MaxMp * rate)));
            SendSelfStats(p);
        }
    }

    // ------------------------------------------------------------------ 로직 스레드 호출 (테스트·운영 도구)

    /// <summary>다음 틱에 로직 스레드에서 실행하고 결과를 돌려준다</summary>
    internal Task<T> InvokeAsync<T>(Func<T> f)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _inputs.Writer.TryWrite(new InvokeInput(() =>
        {
            try { tcs.TrySetResult(f()); } catch (Exception ex) { tcs.TrySetException(ex); }
        }));
        return tcs.Task;
    }

    /// <summary>테스트용: 플레이어가 있는 인스턴스의 몬스터를 모두 치움</summary>
    internal void DebugClearMonsters(long charId)
    {
        if (!_players.TryGetValue(charId, out var p)) return;
        foreach (var m in p.Room.Monsters.ToList())
        {
            p.Room.RemoveMonster(m);
            p.Room.Broadcast(new S2C_EntityDespawn { EntityId = m.EntityId });
        }
    }

    /// <summary>테스트용: 플레이어 룸의 (x,z) 에 몬스터 하나 (hp 지정 가능) → 개체 id</summary>
    internal long DebugSpawn(long charId, int monsterId, float x, float z, int? hp = null)
    {
        var p = _players[charId];
        var def = _data.Monsters[monsterId];
        var m = new Monster(def, null, p.Room, x, z, hp ?? def.Hp);
        if (hp.HasValue) m.MaxHp = Math.Max(m.MaxHp, def.Hp);
        if (def.Boss) m.NextPatternAt = DateTime.MaxValue;
        p.Room.AddMonster(m);
        p.Room.Broadcast(new S2C_EntitySpawn { Entity = m.ToInfo() });
        return m.EntityId;
    }

    internal void DebugSetPlayer(long charId, int? hp = null, long? exp = null)
    {
        var p = _players[charId];
        if (hp.HasValue) p.Hp = hp.Value;
        if (exp.HasValue) p.Exp = exp.Value;
    }

    /// <summary>테스트용: 보스 패턴을 지금 시작</summary>
    internal void DebugBossPatternNow(long monsterEntityId, long charId)
    {
        var p = _players[charId];
        var m = p.Room.FindMonster(monsterEntityId)!;
        Aggro(m, p, DateTime.UtcNow);
        m.NextPatternAt = DateTime.UtcNow;
    }
}
