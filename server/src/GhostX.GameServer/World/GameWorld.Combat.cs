using Dapper;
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
    public const float RangeSlack = BasicAttackRules.RangeSlack;   // 클라 타격 예측과 같은 값 (QA-55)
    /// <summary>몬스터 공격 사거리 안으로 붙을 때 멈추는 비율</summary>
    const float ChaseStopRatio = 0.85f;
    /// <summary>몬스터 치명 (설계에 없음 — 플레이어 기본값과 같게, 임시)</summary>
    const float MonsterCritRate = 0.05f, MonsterCritMul = 1.5f;
    /// <summary>보스 HP 파티 배율 (설계 §6-3): × (1 + 0.6(n−1))</summary>
    public const double BossHpPerExtraMember = 0.6;
    /// <summary>부활 HP 비율 (설계 §6-4, 원작 값 미확인 — DeathRules)</summary>
    public const double ReviveHpRatio = DeathRules.ReviveHpRatio;

    readonly Random _rng = new();

    // ------------------------------------------------------------------ 스탯

    /// <summary>장착 장비 기준으로 최종 스탯 다시 계산 (입장·레벨업 — 장비 변경은 W10)</summary>
    void ApplyStats(Player p, IEnumerable<int> equippedItemIds)
    {
        var ids = equippedItemIds.ToList();
        if (!ReferenceEquals(ids, p.Equipped)) { p.Equipped.Clear(); p.Equipped.AddRange(ids); }
        var st = StatCalc.Compute(_data, p.Level, p.Equipped, ActiveWeaponLevel(p), EquipStatInput(p));   // 요괴병기 레벨 공격 배율 (GameWorld.WeaponExp.cs) · 스탯 분배 · 장비 옵션 · 세트 · 칭호 (GameWorld.Equip.cs)
        st = PassiveTreeRules.Apply(st, p.PassiveBonus);   // 캐릭터 패시브 ATK·치명 배율 (GameWorld.PassiveTree.cs)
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
        EndPhoneSafe(p, "공격 · 스킬 요청 (전화 창을 닫고 싸움)");
        if (!p.Ready || p.Safe(DateTime.UtcNow)) { Fail(p, u, SkillFailReason.NotReady); return; }   // 미션 자동 나가기 · 퀘스트 대화 · 이벤트 장면 중 공격 · 스킬 무시 (사용자 결정 2026-11-30, GameWorld.SafeState.cs)
        if (p.Dead) { Fail(p, u, SkillFailReason.Dead); return; }
        // 요괴병기를 합체(소환)하지 않은 상태(본체가 옆에 떠 있음)에서는 공격·스킬 없음 (사용자 결정 2026-11-25). 합체는 Tab(C2S_SetArmed)으로만
        if (!p.Armed) { Fail(p, u, SkillFailReason.NotArmed); return; }
        CancelSkillHitsOnAction(p);   // QA-54: 0.5초 뒤 기본 공격 · 다른 스킬 · 대쉬 공격으로 끊으면 앞 스킬의 남은 타격 취소 (GameWorld.SkillCancel.cs)
        if (GhostX.Shared.Rules.DashAttackRules.Is(u.SkillId)) { OnDashSkill(p, u); return; }   // QA-27 대쉬 공격 3004~3007 (GameWorld.DashAttack.cs)
        if (!_data.Skills.TryGetValue(u.SkillId, out var sk) || sk.User != SkillUser.Player)
        { Fail(p, u, SkillFailReason.NoSkill); return; }
        bool basic = sk.Id == StatCalc.BasicAttackSkillId;
        // 원작: 스킬은 장착 요괴병기에 붙음 (list_arm.xml skill 8칸 → weapon_skills.csv). 습득 레벨 이상, 보통 스킬(form 0)만
        if (!basic && !CanUseWeaponSkill(p, sk)) { Fail(p, u, SkillFailReason.NoSkill); return; }
        // 점프 중에는 스킬 금지 — 기본 공격(점프 공격)만 (사용자 결정 2026-11-29, 공중 스킬 글리치 방지). 클라도 막지만 서버가 최종 판정
        if (!basic && (p.State == MoveState.Jump || p.State == MoveState.Jump2)) { Fail(p, u, SkillFailReason.InAir); return; }

        var now = DateTime.UtcNow;
        var cooldown = basic ? p.Stats.AttackInterval : PassiveTreeRules.Cooldown(sk.Cooldown, p.PassiveBonus);   // 패시브 차크라 가속
        int mpCost = PassiveTreeRules.MpCost(sk.Mp, p.PassiveBonus);   // 패시브 차크라 회전 (GP 소비 감소)
        // 쿨타임: 지연 묶임 대비 100ms 여유 (기본 공격 연타는 클라가 간격 그대로 보냄)
        if (p.NextSkillAt.TryGetValue(sk.Id, out var next) && now < next.AddMilliseconds(-100)) { Fail(p, u, SkillFailReason.Cooldown); return; }
        if (p.Mp < mpCost) { Fail(p, u, SkillFailReason.NoMp); return; }

        // 원작 스킬: 동작의 타격 시각(sap atk)마다 판정 → 예약 (기본 공격은 아래처럼 바로)
        if (!basic && sk.Hits.Count > 0)
        {
            p.NextSkillAt[sk.Id] = now.AddSeconds(cooldown);
            if (mpCost > 0) { p.Mp -= mpCost; SendSelfStats(p); }
            p.Dir = (short)(((u.Dir % 360) + 360) % 360);
            p.LastCombatAt = now;
            p.Room.Broadcast(new S2C_SkillCast { CasterId = p.CharId, SkillId = sk.Id, TargetId = u.TargetId, Dir = p.Dir, X = p.X, Z = p.Z });
            foreach (var t in sk.Hits)
                _skillHits.Add(new PendingSkillHit { Caster = p, Room = p.Room, Skill = sk, At = now.AddSeconds(t), Dir = p.Dir, TargetId = u.TargetId, Split = sk.Hits.Count, Cancelable = true, CastAt = now });
            return;
        }

        // 기본 공격 타격 시각 (13-타격_연출_영상분석.md): 원작은 숫자·히트 이펙트·피격음이 동작의 타격 순간(sap atk)에 함께 뜸.
        // 클라가 보낸 지연(그 타의 atk 초)만큼 뒤에 판정 → 동작(SkillCast)은 바로 모두에게, 데미지는 타격 순간에.
        // 지금 고른 대상이 없거나 사거리 밖이면 바로 거부(원래 규칙), 타격 순간에는 그때 위치로 다시 판정 (UpdateSkillHits)
        if (basic && u.HitDelayMs > 0)
        {
            if (sk.Shape == SkillShape.Single && u.TargetId != 0)
            {
                var m = p.Room.FindMonster(u.TargetId);
                if (m == null || !m.Alive) { Fail(p, u, SkillFailReason.NoTarget); return; }
                if (Dist(p.X, p.Z, m.X, m.Z) > p.Stats.AttackRange + RangeSlack) { Fail(p, u, SkillFailReason.OutOfRange); return; }
            }
            p.NextSkillAt[sk.Id] = now.AddSeconds(cooldown);
            if (mpCost > 0) { p.Mp -= mpCost; SendSelfStats(p); }
            p.Dir = (short)(((u.Dir % 360) + 360) % 360);
            p.LastCombatAt = now;
            p.Room.Broadcast(new S2C_SkillCast { CasterId = p.CharId, SkillId = sk.Id, TargetId = u.TargetId, Dir = p.Dir, X = p.X, Z = p.Z });
            var delay = Math.Min((int)u.HitDelayMs, MaxBasicHitDelayMs);
            _skillHits.Add(new PendingSkillHit { Caster = p, Room = p.Room, Skill = sk, At = now.AddMilliseconds(delay), Dir = p.Dir, TargetId = u.TargetId, Split = 1, Basic = true });
            return;
        }

        var targets = new List<Monster>();
        if (sk.Shape == SkillShape.Line)
            targets.AddRange(LineTargets(p.Room, p.X, p.Z, p.Dir, sk.Range, sk.Radius));
        else if (basic && sk.Shape == SkillShape.Single)
        {
            // QA-46: 기본 공격 = 캐릭터 앞 부채꼴 안 몬스터 전부 (원작 패킷 0xbcd 에 대상 목록 없음 — Shared BasicAttackRules, GameWorld.BasicAttack.cs).
            // 고른 대상이 있으면 사거리 검사만 원래대로 (클라가 그쪽을 보고 휘두름)
            if (u.TargetId != 0)
            {
                var m = p.Room.FindMonster(u.TargetId);
                if (m == null || !m.Alive) { Fail(p, u, SkillFailReason.NoTarget); return; }
                if (Dist(p.X, p.Z, m.X, m.Z) > p.Stats.AttackRange + RangeSlack) { Fail(p, u, SkillFailReason.OutOfRange); return; }
            }
            targets.AddRange(BasicTargets(p, (short)(((u.Dir % 360) + 360) % 360)));
        }
        else if (sk.Shape == SkillShape.Single && u.TargetId == 0)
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

        p.NextSkillAt[sk.Id] = now.AddSeconds(cooldown);
        if (mpCost > 0)
        {
            p.Mp -= mpCost;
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
            double sm = SkillAfterRules.DamageMul(_data.Tuning, sk.Id);   // 요괴병기 스킬 데미지 배율 (피드백 9 후속, tuning skill.dmg_pct)
            var hit = CombatFormula.Roll(ArmAtk(p, now), sk.Coef * sm, sk.Flat * sm, m.Def.Def, p.Level, m.Def.Level, ArmCrit(p, now), p.Stats.CritMul, _rng);   // 요괴병기 패시브 버프 (GameWorld.ArmPassive.cs)
            m.Hp = Math.Max(0, m.Hp - hit.Damage);
            m.Threat[p.CharId] = (m.Threat.TryGetValue(p.CharId, out var t) ? t : 0) + hit.Damage;
            batch.Hits.Add(new DamageHit { TargetId = m.EntityId, Damage = hit.Damage, Crit = hit.Crit, Hp = m.Hp, MaxHp = m.MaxHp });
            if (m.Hp == 0) killed.Add(m);
            else if (m.AiPhase == Monster.Phase.Idle) Aggro(m, p, now);
        }
        p.Room.Broadcast(batch);
        MissionOnHits(p, batch.Hits.Count, now);   // 미션 콤보 (GameWorld.Mission.cs)
        if (basic) PassiveOnBasicHit(p);   // 패시브 요력흡수 (GameWorld.PassiveTree.cs)
        ArmPassiveOnAttack(p, targets, basic, now);   // 요괴병기 패시브 공격시 · 기본공격시 (GameWorld.ArmPassive.cs)
        foreach (var m in killed) KillMonster(m, p, now);
    }

    // ------------------------------------------------------------------ 원작 요괴병기 스킬 (다단 타격 예약)

    sealed class PendingSkillHit
    {
        public Player Caster = null!;
        public Room Room = null!;
        public SkillDef Skill = null!;
        public DateTime At;
        public short Dir;
        public long TargetId;
        public int Split = 1;
        /// <summary>기본 공격 (사거리 = 캐릭터 공격 사거리)</summary>
        public bool Basic;
        /// <summary>QA-54: 스킬 · 대쉬 공격 타격 — 시전 skill.after_ms 뒤 다른 행동이 오면 남은 타격 취소 (GameWorld.SkillCancel.cs)</summary>
        public bool Cancelable;
        public DateTime CastAt;
    }

    /// <summary>기본 공격 타격 지연 상한 (원작 연타 atk 최대 0.533초 = 대검 3타 + 여유). 넘으면 잘라냄</summary>
    const int MaxBasicHitDelayMs = 700;

    readonly List<PendingSkillHit> _skillHits = new();

    /// <summary>개발용: 습득 레벨 무시 (환경변수 GX_DEV_SKILL_ANY_LEVEL=1, deploy/dev-env.ps1 이 켬). 운영에서는 끔</summary>
    static readonly bool DevSkillAnyLevel = Environment.GetEnvironmentVariable("GX_DEV_SKILL_ANY_LEVEL") == "1";

    bool CanUseWeaponSkill(Player p, SkillDef sk)
    {
        // 원작: 스킬 습득 레벨은 요괴병기 레벨과 비교 (중국판 exe 0x5aba43 — 스킬 [+4] ≤ 요괴병기 칸 레벨 [+0x38c])
        if (!sk.Usable || (!DevSkillAnyLevel && ActiveWeaponLevel(p) < sk.Level)) return false;
        // 스킬 칸 = 기본(weapon_skills.csv) + 스킬 트리로 배운 2Lv·3Lv·갈래 스킬 (GameWorld.SkillTree.cs, 21 문서) — 1Lv 를 2Lv 로 올리면 1Lv 는 더 못 씀
        return Array.IndexOf(ActiveWeaponSkills(p), sk.Id) >= 0;
    }

    /// <summary>전방 직선 (길이 len, 폭 width). dir = 도(°), 0 = +z (클라 RotationToDir 와 같은 기준)</summary>
    static IEnumerable<Monster> LineTargets(Room room, float x, float z, short dir, float len, float width)
    {
        foreach (var m in room.Monsters)   // 판정 수학 = Shared BasicAttackRules.InLine (클라 타격 예측과 같음 — QA-55)
            if (m.Alive && BasicAttackRules.InLine(x, z, dir, m.X, m.Z, len, width)) yield return m;
    }

    /// <summary>예약된 스킬 타격 처리 (틱마다). 타격 시점의 위치로 다시 판정</summary>
    void UpdateSkillHits(DateTime now)
    {
        UpdateDashAttack(now);   // QA-27 대쉬 잡기 판정 · 잡힌 몬스터 붙이기 · 던지기 (GameWorld.DashAttack.cs)
        if (_skillHits.Count == 0) return;
        for (int i = _skillHits.Count - 1; i >= 0; i--)
        {
            var h = _skillHits[i];
            if (now < h.At) continue;
            _skillHits.RemoveAt(i);
            var p = h.Caster;
            if (p.Dead || p.Room != h.Room || !p.Armed) continue;   // 맵 이동·사망·해제되면 남은 타격 취소
            if (p.Safe(now)) continue;   // 대화 · 장면 보호가 시작되면 남은 타격 취소 (사용자 결정 2026-11-30 — 그동안 상호작용 없음)
            var sk = h.Skill;
            var targets = new List<Monster>();
            switch (sk.Shape)
            {
                case SkillShape.Line: targets.AddRange(LineTargets(p.Room, p.X, p.Z, h.Dir, sk.Range, sk.Radius)); break;
                case SkillShape.Circle: targets.AddRange(p.Room.Monsters.Where(m => m.Alive && Dist(p.X, p.Z, m.X, m.Z) <= sk.Radius + RangeSlack)); break;
                // QA-46: 기본 공격 · 점프 공격 · 대쉬 연타(3004) · 잡고 치기(3006) = 타격 순간 위치 · 방향 기준 앞 부채꼴 안 전부 (예전엔 가장 가까운 1마리)
                case SkillShape.Single when h.Basic: targets.AddRange(BasicTargets(p, h.Dir, sk.Id)); break;   // WINDMILL 3004 = 둘레 360° (메인 결정 11-30)
                default:
                    var range = h.Basic ? p.Stats.AttackRange : sk.Range;
                    var picked = h.TargetId != 0 ? p.Room.FindMonster(h.TargetId) : null;
                    if (picked == null || !picked.Alive || Dist(p.X, p.Z, picked.X, picked.Z) > range + RangeSlack)
                        picked = p.Room.Monsters.Where(m => m.Alive && Dist(p.X, p.Z, m.X, m.Z) <= range + RangeSlack)
                                                .OrderBy(m => Dist(p.X, p.Z, m.X, m.Z)).FirstOrDefault();
                    if (picked != null) targets.Add(picked);
                    break;
            }
            if (targets.Count == 0) continue;
            var batch = new S2C_DamageBatch { ServerTick = _tick, SourceId = p.CharId, SkillId = sk.Id };
            var killed = new List<Monster>();
            // 여러 번 때리는 스킬은 한 타 = 전체 ÷ 타격 수 (추정)
            float sm = h.Basic ? 1f : (float)SkillAfterRules.DamageMul(_data.Tuning, sk.Id);   // 요괴병기 스킬 데미지 배율 (피드백 9 후속)
            float coef = sk.Coef * sm / h.Split, flat = sk.Flat * sm / h.Split;
            foreach (var m in targets)
            {
                var hit = CombatFormula.Roll(ArmAtk(p, now), coef, flat, m.Def.Def, p.Level, m.Def.Level, ArmCrit(p, now), p.Stats.CritMul, _rng);   // 요괴병기 패시브 버프 (GameWorld.ArmPassive.cs)
                m.Hp = Math.Max(0, m.Hp - hit.Damage);
                m.Threat[p.CharId] = (m.Threat.TryGetValue(p.CharId, out var t) ? t : 0) + hit.Damage;
                var dh = new DamageHit { TargetId = m.EntityId, Damage = hit.Damage, Crit = hit.Crit, Hp = m.Hp, MaxHp = m.MaxHp };
                if (!h.Basic && sk.KnockHeight > 0) Knock(m, dh, sk, now);
                batch.Hits.Add(dh);
                if (m.Hp == 0) killed.Add(m);
                else if (m.AiPhase == Monster.Phase.Idle) Aggro(m, p, now);
            }
            p.Room.Broadcast(batch);
            MissionOnHits(p, batch.Hits.Count, now);   // 미션 콤보 (GameWorld.Mission.cs)
            if (h.Basic) PassiveOnBasicHit(p);   // 패시브 요력흡수 (GameWorld.PassiveTree.cs)
            ArmPassiveOnAttack(p, targets, h.Basic, now);   // 요괴병기 패시브 공격시 · 기본공격시 (GameWorld.ArmPassive.cs)
            foreach (var m in killed) KillMonster(m, p, now);
        }
    }

    /// <summary>
    /// 스킬 띄우기 (skill_knock.csv — 영상 기준 추정, 사용자 결정 2026-11-26). 패킷에 높이·시간을 실어 보냄 = 원작 넉백 패킷 (exe 0x527c73 → 0x524d50).
    /// 체공 중 또 맞으면 원작 클라 규칙(0x524e70~: 내려오는 중이면 남은 시간 r = T − r/3, 오르는 중이면 그대로)과 같게 서버도 행동 금지 시간을 늘림.
    /// 띄우는 동안 하던 공격(예비·공격 동작)은 끊음 (클라가 MA_KB 로 바꿔 그림 — 서버 규칙은 추정)
    /// </summary>
    static void Knock(Monster m, DamageHit dh, SkillDef sk, DateTime now)
    {
        dh.KnockHeight = (byte)Math.Clamp(sk.KnockHeight, 1, 255);
        dh.KnockMs = (ushort)Math.Clamp(sk.KnockMs, 1, 65535);
        var T = TimeSpan.FromMilliseconds(sk.KnockMs);
        if (now < m.AirborneUntil)
        {
            var r = m.AirborneUntil - now;
            if (r.TotalSeconds < 0.75 * T.TotalSeconds) m.AirborneUntil = now + (T - TimeSpan.FromTicks(r.Ticks / 3));
        }
        else
        {
            m.AirborneFrom = now;
            m.AirborneUntil = now + T;
        }
        if (m.SwingPhase != Monster.Swing.None) m.ClearSwing();
        if (m.NextAttackAt < m.AirborneUntil) m.NextAttackAt = m.AirborneUntil;
    }

    /// <summary>요괴병기 소환·회수. 무기가 없으면 소환할 것이 없음</summary>
    void SetArmed(Player p, bool armed)
    {
        if (armed && (p.WeaponItemId == 0 || p.Dead)) armed = false;
        if (p.Armed == armed) return;
        p.Armed = armed;
        OnArmTransform(p, armed, DateTime.UtcNow);   // QA-49 합체 · 해제 동작 동안 피해 없음 (GameWorld.ArmTransform.cs)
        p.Room?.Broadcast(new S2C_ArmedChanged { EntityId = p.CharId, Armed = armed });
    }

    void SendSelfStats(Player p) =>
        p.Session.Send(new S2C_SelfStats { Hp = p.Hp, MaxHp = p.MaxHp, Mp = p.Mp, MaxMp = p.MaxMp });

    // ------------------------------------------------------------------ 처치·경험치

    void KillMonster(Monster m, Player killer, DateTime now)
    {
        m.AiPhase = Monster.Phase.Dead;
        m.State = MoveState.Idle;
        m.ClearSwing();
        m.Threat.Clear();
        m.TargetId = 0;
        m.PatternPending = false;
        var baseRespawn = m.Spawn?.Respawn ?? m.Def.Respawn;           // spawns.csv respawn(배치별 원작 mobregentime) → 없으면 monsters.csv (C7 2026-11-29)
        var respawn = Settings.RespawnFor(m.Def.Id, baseRespawn);     // 운영값 respawn.{몬스터} / respawn.mult
        // 리젠: CSV 0(원작 한 번만) 배치도 운영값 respawn.{몬스터} 가 있으면 그 초로 리젠 (2026-11-30 사용자 「젠률도 어드민에서」) · 운영값 0 = 리젠 안 함
        bool overridden = Settings.RespawnSeconds.ContainsKey(m.Def.Id);
        m.RespawnAt = (baseRespawn > 0 || overridden) && respawn > 0 ? now.AddSeconds(respawn) : DateTime.MaxValue;
        m.Room.Broadcast(new S2C_EntityDie { EntityId = m.EntityId, KillerId = killer.CharId });
        if (IsTutorialRoom(m.Room)) return;   // 튜토리얼 몬스터 = 원작 클라 몬스터 → 경험치 · BP · 드롭 · 퀘스트 없음 (GameWorld.Tutorial.cs — C1)

        GiveExp(m, killer);
        GiveBp(m, killer);
        OnMonsterLoot(m, killer);
        QuestOnKill(m, killer);   // 퀘스트 처치·드롭 수집·맵 몬스터 (GameWorld.Quest.cs)

        MissionOnKill(m, killer);   // 미션 처치 수 (GameWorld.Mission.cs) — 클리어 판정보다 먼저
        if (m.Def.Boss) OnBossKilled(m);   // 다중 보스 미션은 클리어 퀘스트 / 마지막 보스 판정 (GameWorld.MissionBoss.cs, C4)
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
            // 요괴병기 경험치 + 녹색 구슬 (GameWorld.WeaponExp.cs) · 패시브 맹훈련! — 몬스터 처치 경험치 배수 k(tuning.csv exp.mob_k = 15 — 11-30 피드백 19 B 로 레벨 표 exp.k 와 분리)는 빼서
            // 요괴병기 성장 속도는 예전 그대로 (요괴병기 경험치 표 weapon_exp.csv 는 별개 — 사용자 지시)
            GrantWeaponExp(p, m, PassiveTreeRules.WeaponExp((int)Math.Max(1, Math.Round((double)amount / Math.Max(1, _data.Tuning.MobExpK), MidpointRounding.AwayFromZero)), p.PassiveBonus));
        }
    }

    /// <summary>
    /// 처치 BP (2026-11-25 사용자 결정: PvP 없음, BP = 사냥). 경험치를 받는 사람(막타 + 같은 룸·30m 안 살아 있는 파티원)이
    /// 각자 [min, max] 균등 랜덤으로 따로 굴림 — 나누지 않음 (리메이크 결정, 추정 아님·사용자 지시의 기본안).
    /// 범위 = monsters.csv bp_min/bp_max → 운영값 bp.{몬스터}.min/max → × bp.mult
    /// </summary>
    void GiveBp(Monster m, Player killer)
    {
        var (min, max) = Settings.BpRangeFor(m.Def.Id, m.Def.BpMin, m.Def.BpMax);
        if (max <= 0) return;
        foreach (var p in ShareMembers(m, killer))
        {
            var amount = DropRoller.RollBp(min, max, m.Room.Rng, Settings.BpMult);
            if (amount <= 0) continue;
            p.Bp += amount;
            p.Session.Send(new S2C_BpDelta { Delta = amount, Bp = p.Bp, MonsterId = m.Def.Id });
            // 저장: W11 주기 저장 (Snapshot 에 Bp 포함 — 값이 바뀐 캐릭터만). 처치 BP 는 작아서 즉시 저장 안 함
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
            SendPassiveInfo(p, PassiveInfoReason.LevelUp);   // 캐릭터 패시브 남은 포인트 (원작 0xd4a, GameWorld.PassiveTree.cs)
            OnEquipLevelUp(p);   // 스탯 포인트 · 정보창 · 도감 칭호 (GameWorld.Equip.cs)
        }
        var need = p.Level >= _data.Player.MaxLevel ? 0 : _data.ExpToNext(p.Level);
        p.Session.Send(new S2C_ExpGain { Gained = (int)amount, Exp = p.Exp, Level = p.Level, Need = Math.Max(0, need) });
    }

    // ------------------------------------------------------------------ 몬스터 AI (틱마다)

    void Aggro(Monster m, Player p, DateTime now)
    {
        if (m.AiPhase == Monster.Phase.Return || !m.Alive) return;
        if (p.Safe(now)) return;   // 미션 자동 나가기 · 퀘스트 대화 · 이벤트 장면 중 = 몬스터 상호작용 없음 (사용자 결정 2026-11-30)
        if (!m.Threat.ContainsKey(p.CharId)) m.Threat[p.CharId] = 0;
        if (m.AiPhase == Monster.Phase.Idle)
        {
            m.AiPhase = Monster.Phase.Chase;
            m.NextAttackAt = now;   // 붙자마자 한 대 (원작 동작이 있으면 예비 동작부터)
            // 원작: 공격 대상을 잡으면 MA_WARMODE 전투 태세 (EventScene 56회)
            m.Room.Broadcast(new S2C_MonsterAction { EntityId = m.EntityId, Kind = MonsterActionKind.WarMode, TargetId = p.CharId, Dir = m.Dir });
            if (m.Def.Boss && m.NextPatternAt == DateTime.MaxValue && _data.Skills.TryGetValue(m.Def.SkillId, out var sk))
                m.NextPatternAt = now.AddSeconds(sk.Cooldown);
        }
    }

    /// <summary>위협이 가장 큰 살아 있는 같은 룸 플레이어</summary>
    static Player? PickTarget(Monster m, DateTime now)
    {
        Player? best = null; double bestT = -1;
        foreach (var (id, t) in m.Threat)
        {
            var p = m.Room.FindPlayer(id);
            if (p == null || p.Dead || !p.Ready || p.Safe(now)) continue;   // 미션 자동 나가기 · 대화 · 장면 중이면 노리지 않음 (다른 대상, 없으면 복귀)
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

            // 띄워진 동안은 행동 없음 (추정 — 원작 서버 규칙 자료 없음)
            if (now < m.AirborneUntil) continue;

            if (m.AiPhase == Monster.Phase.Idle)
            {
                // 어그로 범위 안 가장 가까운 플레이어
                Player? near = null; float nd = float.MaxValue;
                foreach (var p in room.Players)
                {
                    if (p.Dead || !p.Ready || p.Safe(now)) continue;   // 대화 · 장면 보호 중인 사람은 어그로 후보에서 뺌 (옆 사람은 그대로 노림)
                    var d = Dist(p.X, p.Z, m.X, m.Z);
                    if (d <= m.Def.AggroRange && d < nd) { near = p; nd = d; }
                }
                if (near != null) Aggro(m, near, now);
                continue;
            }

            if (m.AiPhase == Monster.Phase.Return)
            {
                bool home = StepToward(m, m.HomeX, m.HomeZ, m.Def.MoveSpeed * 1.5f * dt, 0.2f);
                // 걷기 판정에 완전히 막혀 못 돌아가면 제자리로 옮김 (멈춰 버리지 않게)
                if (!home && m.State == MoveState.Idle) { m.X = m.HomeX; m.Z = m.HomeZ; home = true; }
                if (home)
                {
                    m.AiPhase = Monster.Phase.Idle;
                    m.State = MoveState.Idle;
                    m.Dirty = true;
                }
                continue;
            }

            // 원작 공격 진행 중 (예비 동작·공격 동작): 이동하지 않음
            if (m.SwingPhase != Monster.Swing.None)
            {
                UpdateSwing(m, now);
                continue;
            }

            // Chase
            var target = PickTarget(m, now);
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
                    if (_data.MonsterAttacks.TryGetValue(m.Def.Model, out var swings) && swings.Count > 0)
                        StartSwing(m, target, swings[m.Room.Rng.Next(swings.Count)], now);
                    else
                    {
                        m.NextAttackAt = now.AddSeconds(m.Def.AttackInterval);
                        MonsterHit(m, new[] { target }, 1.0, 0, 0, now);
                    }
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
        m.ClearSwing();
        m.Room.Broadcast(new S2C_MonsterAction { EntityId = m.EntityId, Kind = MonsterActionKind.Calm, Dir = m.Dir });
        m.PatternPending = false;
        if (m.Def.Boss) m.NextPatternAt = DateTime.MaxValue;
        m.Hp = m.MaxHp;   // 복귀하면 회복 (리시)
    }

    /// <summary>
    /// 한 틱만큼 이동. stopAt 안으로 들어오면 true.
    /// 맵 걷기 판정(원작 rangelist·keepout) 밖으로는 나가지 않음 — 막히면 x·z 한 축씩 미끄러지고, 그래도 막히면 제자리.
    /// 이미 칸 밖에 서 있으면(배치 자료가 칸 밖) 막지 않음 — 안으로 들어오는 움직임은 그대로
    /// </summary>
    bool StepToward(Monster m, float tx, float tz, float step, float stopAt)
    {
        var d = Dist(m.X, m.Z, tx, tz);
        if (d <= stopAt) return true;
        var move = Math.Min(step, d - stopAt);
        float nx = m.X + (tx - m.X) / d * move, nz = m.Z + (tz - m.Z) / d * move;
        int map = m.Room.Map.Id;
        FaceToward(m, tx, tz);
        if (Walkable(map, m.X, m.Z) && !Walkable(map, nx, nz))
        {
            if (Walkable(map, nx, m.Z)) nz = m.Z;
            else if (Walkable(map, m.X, nz)) nx = m.X;
            else
            {
                if (m.State != MoveState.Idle) { m.State = MoveState.Idle; m.Dirty = true; }
                return false;
            }
        }
        m.X = nx; m.Z = nz;
        m.State = MoveState.Run;
        m.Dirty = true;
        return Dist(m.X, m.Z, tx, tz) <= stopAt + 0.001f;
    }

    // ---- 원작 공격 순서: MA_SIGN_n(예비) → MA_ATK_n(공격) → atk 이벤트 시각에 데미지 (monster_attacks.csv) ----

    void StartSwing(Monster m, Player target, MonsterAttackDef a, DateTime now)
    {
        m.SwingPhase = Monster.Swing.Sign;
        m.SwingDef = a;
        m.SwingTargetId = target.CharId;
        m.SwingHitsDone = 0;
        m.SwingPhaseEndAt = now.AddSeconds(a.Sign);
        // 다음 공격: 이번 동작(예비+공격)이 끝난 뒤. monsters.csv attack_interval 보다 짧지 않게
        m.NextAttackAt = now.AddSeconds(Math.Max(m.Def.AttackInterval, a.Sign + a.Len));
        m.Room.Broadcast(new S2C_MonsterAction { EntityId = m.EntityId, Kind = MonsterActionKind.Sign, No = (byte)a.No, TargetId = target.CharId, Dir = m.Dir });
    }

    void UpdateSwing(Monster m, DateTime now)
    {
        var a = m.SwingDef;
        if (a == null) { m.ClearSwing(); return; }
        if (m.SwingPhase == Monster.Swing.Sign)
        {
            if (now < m.SwingPhaseEndAt) return;
            m.SwingPhase = Monster.Swing.Attack;
            m.SwingAttackAt = now;
            m.SwingPhaseEndAt = now.AddSeconds(a.Len);
            m.Room.Broadcast(new S2C_MonsterAction { EntityId = m.EntityId, Kind = MonsterActionKind.Attack, No = (byte)a.No, TargetId = m.SwingTargetId, Dir = m.Dir });
        }
        // 공격 동작 안의 atk 시각마다: 그 순간 대상이 사거리 안에 있어야 맞음 (예비 동작 동안 피할 수 있음)
        while (m.SwingHitsDone < a.Hits.Count && now >= m.SwingAttackAt.AddSeconds(a.Hits[m.SwingHitsDone]))
        {
            m.SwingHitsDone++;
            var t = m.Room.FindPlayer(m.SwingTargetId);
            if (t != null && !t.Dead && t.Ready && !t.Safe(now) && Dist(m.X, m.Z, t.X, t.Z) <= m.Def.AttackRange + RangeSlack)
                MonsterHit(m, new[] { t }, 1.0 / a.Hits.Count, 0, 0, now, castAnim: false);   // 여러 타면 나눠서 한 번 공격 총량 유지 (추정)
        }
        if (now >= m.SwingPhaseEndAt && m.SwingHitsDone >= a.Hits.Count) m.ClearSwing();
    }

    /// <summary>Dir 규칙: 0 = +Z, 시계 방향(+X = 90)</summary>
    static void FaceToward(Monster m, float tx, float tz)
    {
        var dx = tx - m.X; var dz = tz - m.Z;
        if (dx * dx + dz * dz < 1e-6f) return;
        var deg = (short)(((int)Math.Round(Math.Atan2(dx, dz) * 180 / Math.PI) % 360 + 360) % 360);
        if (deg != m.Dir) { m.Dir = deg; m.Dirty = true; }
    }

    void MonsterHit(Monster m, IReadOnlyList<Player> targets, double coef, double flat, int skillId, DateTime now, bool castAnim = true)
    {
        if (castAnim) m.Room.Broadcast(new S2C_SkillCast { CasterId = m.EntityId, SkillId = skillId, TargetId = targets.Count == 1 ? targets[0].CharId : 0, Dir = m.Dir, X = m.X, Z = m.Z });
        var batch = new S2C_DamageBatch { ServerTick = _tick, SourceId = m.EntityId, SkillId = skillId };
        var died = new List<Player>();
        List<Player>? hurt = null;
        foreach (var p in targets)
        {
            if (p.Dead) continue;
            if (p.Safe(now)) continue;   // 미션 자동 나가기 · 퀘스트 대화 · 이벤트 장면 중 = 피해 0 · 피격 반응 없음 (패킷에 안 넣음, 사용자 결정 2026-11-30)
            if (ArmTransforming(p, now)) continue;   // QA-49: 합체 · 해제 동작 중 = 피해 · 숫자 · 피격 반응 · 패시브 없음 (패킷에 안 넣음 — 클라는 서버 결과대로)
            (hurt ??= new()).Add(p);
            var hit = CombatFormula.Roll(m.Def.Atk, coef, flat, p.Stats.Def, m.Def.Level, p.Level, MonsterCritRate, MonsterCritMul, _rng);
            // 방어율 (원작 스탯 인 · 옵션 14 — 28 문서 §5-2, 단위 · 상한 char_stats.csv 결정 필요): 데미지 × (1 − 방어율)
            if (p.Stats.DefRate > 0f) hit = new HitResult(Math.Max(1, (int)Math.Round(hit.Damage * (1.0 - p.Stats.DefRate), MidpointRounding.AwayFromZero)), hit.Crit);
            if (ArmPassiveBlock(p, m, now)) hit = new HitResult(0, false);   // 요괴병기 패시브 호신강기 · 반탄강기 · 금강벽 (GameWorld.ArmPassive.cs)
            hit = TutorialClampHit(p, hit);   // 튜토리얼에서는 HP 1 아래로 안 내려감 (GameWorld.Tutorial.cs — C1)
            p.Hp = Math.Max(0, p.Hp - hit.Damage);
            p.LastCombatAt = now;
            batch.Hits.Add(new DamageHit { TargetId = p.CharId, Damage = hit.Damage, Crit = hit.Crit, Hp = p.Hp, MaxHp = p.MaxHp });
            if (p.Hp == 0) died.Add(p);
        }
        if (batch.Hits.Count > 0) m.Room.Broadcast(batch);
        if (hurt != null) foreach (var p in hurt) if (!p.Dead && p.Hp > 0) ArmPassiveOnHurt(p, now);   // 요괴병기 패시브 열혈 · 치유의빛 (피해 패킷 뒤에 회복)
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
        m.ClearSwing();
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
        MissionOnDeath(p);   // 미션 DEATH (GameWorld.Mission.cs)
        SaveCharacter(p);   // W11 이벤트 저장: 사망
    }

    /// <summary>
    /// 원작 사망 처리 (중국판 hmzy.exe 패킷 0xc85, 03-몬스터_전투_UI.md §7):
    /// UseItem = 가방의 부활 아이템(부활의 생령) 1개를 쓰고 그 자리에서 일어남, 아니면 후송 = 마을(기지) 입장 위치로.
    /// 경험치 손실 없음 (설계 §6-4). 부활 HP 비율은 원작 값 미확인 → 50% (DeathRules)
    /// </summary>
    void OnRevive(Player p, bool useItem)
    {
        if (!p.Dead) return;
        if (useItem) ReviveWithItem(p);
        else Evacuate(p);
    }

    void StandUp(Player p)
    {
        p.Dead = false;
        p.Hp = Math.Max(1, (int)Math.Round(p.MaxHp * ReviveHpRatio));
        p.LastCombatAt = DateTime.UtcNow;
        p.LastMoveAt = DateTime.UtcNow;
    }

    /// <summary>후송: 마을 입장 위치에서 일어남 (원작 "N초 후 후송됩니다" / 중국판 글 "回到基地复活")</summary>
    void Evacuate(Player p)
    {
        StandUp(p);
        var town = DefaultTown();
        if (p.Room != town)
        {
            MovePlayerTo(p, town, town.Map.SpawnX, town.Map.SpawnZ, (short)town.Map.Dir);   // 저장은 MovePlayerTo 가
            p.Party?.Send(p.Party.ToState());
            return;
        }
        p.X = town.Map.SpawnX; p.Z = town.Map.SpawnZ; p.Dir = (short)town.Map.Dir;
        p.Room.Broadcast(new S2C_Respawn { EntityId = p.CharId, X = p.X, Z = p.Z, Hp = p.Hp, MaxHp = p.MaxHp });
        SendSelfStats(p);
        SaveCharacter(p);   // W11 이벤트 저장: 부활
    }

    /// <summary>부활 아이템 1개를 쓰고 쓰러진 자리에서 일어남. 없거나 실패하면 쓰러진 채로 두고 이유를 알림 (클라가 후송 창으로 넘어감)</summary>
    void ReviveWithItem(Player p)
    {
        if (p.InvBusy) { ItemResult(p, ItemResultCode.Busy, "잠시 후 다시 시도해 주세요."); return; }
        var item = p.Items.Values
            .Where(i => i.Container == 0 && _data.Items.TryGetValue(i.ItemId, out var d) && d.Type == ItemType.Revive)
            .OrderBy(i => i.Slot).FirstOrDefault();
        if (item == null) { ItemResult(p, ItemResultCode.NotFound, "부활 아이템이 없습니다."); return; }

        var charId = p.CharId; var uid = item.Uid; var itemId = item.ItemId; var left = item.Count - 1;
        p.InvBusy = true;
        RunDb(p, "revive", async (c, tx) =>
        {
            if (left <= 0) await c.ExecuteAsync("DELETE FROM character_item WHERE item_uid = @uid AND char_id = @charId", new { uid, charId }, tx);
            else await c.ExecuteAsync("UPDATE character_item SET count = @left WHERE item_uid = @uid AND char_id = @charId", new { left, uid, charId }, tx);
            await InsertLog(c, tx, charId, uid, itemId, -1, 2, null);
            return null;
        },
        (ok, _) =>
        {
            p.InvBusy = false;
            if (!ok) { ItemResult(p, ItemResultCode.DbError, "부활 아이템을 쓰지 못했습니다."); return; }
            var delta = new S2C_InventoryDelta { Reason = InventoryReason.Use };
            if (left <= 0) { p.Items.Remove(uid); delta.Removed.Add(uid); }
            else { item.Count = left; delta.Changed.Add(item.ToInfo()); }
            p.Session.Send(delta);
            if (!p.Dead || p.Room == null) return;   // 그사이 다른 경로로 일어났거나 나감
            StandUp(p);
            p.Room.Broadcast(new S2C_Respawn { EntityId = p.CharId, X = p.X, Z = p.Z, Hp = p.Hp, MaxHp = p.MaxHp });
            SendSelfStats(p);
            SaveCharacter(p);   // W11 이벤트 저장: 부활
        });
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

    /// <summary>테스트용: 플레이어 룸의 입장 위치 기준 (x,z) 에 몬스터 하나 (hp 지정 가능) → 개체 id</summary>
    internal long DebugSpawn(long charId, int monsterId, float x, float z, int? hp = null)
    {
        var p = _players[charId];
        var def = _data.Monsters[monsterId];
        x += p.Room.Map.SpawnX; z += p.Room.Map.SpawnZ;
        var m = new Monster(def, null, p.Room, x, z, hp ?? def.Hp);
        if (hp.HasValue) m.MaxHp = Math.Max(m.MaxHp, def.Hp);
        if (def.Boss) m.NextPatternAt = DateTime.MaxValue;
        p.Room.AddMonster(m);
        p.Room.Broadcast(new S2C_EntitySpawn { Entity = m.ToInfo() });
        return m.EntityId;
    }

    internal void DebugSetPlayer(long charId, int? hp = null, long? exp = null, short? level = null)
    {
        var p = _players[charId];
        if (level.HasValue) p.Level = level.Value;
        if (hp.HasValue) p.Hp = hp.Value;
        if (exp.HasValue) p.Exp = exp.Value;
    }

    /// <summary>테스트용: 손에 든 요괴병기만 바꿈 (스킬 슬롯 확인용 — 가방·저장은 그대로)</summary>
    internal void DebugSetWeapon(long charId, int weaponItemId)
    {
        var p = _players[charId];
        p.WeaponItemId = weaponItemId;
        if (_data.Items.TryGetValue(weaponItemId, out var it)) p.FamilyId = it.Family;
    }

    /// <summary>테스트용: 몬스터가 띄워져 행동 못 하는 남은 시간(초, 0 = 땅)</summary>
    internal double DebugAirborneLeft(long charId, long monsterEntityId)
    {
        var m = _players[charId].Room.FindMonster(monsterEntityId);
        return m == null ? -1 : Math.Max(0, (m.AirborneUntil - DateTime.UtcNow).TotalSeconds);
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
