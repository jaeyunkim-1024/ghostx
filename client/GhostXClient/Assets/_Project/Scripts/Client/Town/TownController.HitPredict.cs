using System.Collections.Generic;
using GhostX.Client.View;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using UnityEngine;

namespace GhostX.Client.Town
{
    /// <summary>
    /// QA-55 (2026-11-30 메인 결정 — 사용자 "공격 모션이 끝나고 나서야 상호작용, 반박자 느림" · 원칙 "통신 기다리지 말고 이벤트 기반"):
    /// 내 공격의 원작 타격 시각(sap atk — 기본 공격 연타 · 점프 · 대쉬 공격 · 스킬 Hits)에 서버 판정과 같은 범위 규칙(Shared BasicAttackRules —
    /// 앞 180° · 계열 반지름 + 여유, 대쉬 연타 WINDMILL 360°, 스킬 직선 InLine · 원 · 단일)으로 맞을 몬스터를 클라가 골라
    /// <b>피격 동작 · 몸 번쩍임 · 히트 이펙트 · 피격음을 서버 왕복 없이 바로</b> 재생(예측). 데미지 숫자 · HP · 처치 · 띄우기 · 치명은 서버 결과(S2C_DamageBatch)가 권위 —
    /// 서버가 안 맞았다고 하면 숫자 없음(이미 낸 연출은 그대로), 같은 타는 (몬스터, 스킬 번호)로 짝지어 다시 재생하지 않음(OnHit → ConsumePredictedHit).
    /// 끊긴 스킬(QA-54 — 0.5초 뒤 다른 행동)의 남은 예측은 버림(서버도 남은 타격 취소). 프로토콜 변경 없음(클라 단독 연출).
    /// </summary>
    public sealed partial class TownController
    {
        enum PredictShape : byte { Fan, Circle, Line, Single, Held }

        sealed class PendingPredict
        {
            public float At;
            public int SkillId;
            public short Dir;
            public PredictShape Shape;
            public float Range, Width, Arc;
            public long Target;
            /// <summary>스킬 · 대쉬 연타 · 잡고 치기 — 그 동작이 끊기면(지금 동작 스킬 번호가 다르면) 버림</summary>
            public bool Cancelable;
        }

        readonly List<PendingPredict> _predictQueue = new List<PendingPredict>();
        /// <summary>예측 연출을 낸 (몬스터, 스킬 번호, 서버 결과를 기다릴 마감 시각)</summary>
        readonly List<(long Target, int SkillId, float Until)> _predicted = new List<(long, int, float)>();
        /// <summary>예측 연출 뒤 서버 결과를 짝지을 수 있는 시간 (서버 왕복 · 틱 여유, 초 — 원작 값 아님)</summary>
        const float PredictMatchWindow = 1.2f;
        readonly List<(float X, float Z)> _predictPos = new List<(float, float)>();
        readonly List<RemoteEntity> _predictMobs = new List<RemoteEntity>();

        short MyDir() => CharacterView.RotationToDir(_meView.transform.rotation);

        float BasicRange()
        {
            if (ClientData.Data.Families.TryGetValue(S.FamilyId, out var f)) return f.AttackRange;
            return ClientData.Data.Skills.TryGetValue(BasicAttack, out var b) ? b.Range : 2f;
        }

        /// <summary>기본 공격 한 타 (땅 · 점프 · 연타 단계) — delay = 서버로 보낸 HitDelayMs 와 같은 원작 타격 시각</summary>
        void PredictBasicHit(float delay)
        {
            if (_meView == null) return;
            var t = ClientData.Data.Tuning;
            _predictQueue.Add(new PendingPredict { At = Time.time + delay, SkillId = BasicAttack, Dir = MyDir(), Shape = PredictShape.Fan,
                Range = BasicRange() + BasicAttackRules.RangeSlack, Arc = BasicAttackRules.ArcDeg(t) });
        }

        /// <summary>대쉬 공격 (서버 GameWorld.DashAttack 과 같은 시각 · 범위). 잡기 3005 는 데미지 없음 → 예측 없음</summary>
        void PredictDashHit(int skillId, long held)
        {
            if (_meView == null) return;
            var t = ClientData.Data.Tuning;
            float range = BasicRange() + BasicAttackRules.RangeSlack;
            switch (skillId)
            {
                case DashAttackRules.Windmill:
                    foreach (var at in DashAttackRules.WindmillHits)
                        _predictQueue.Add(new PendingPredict { At = Time.time + at, SkillId = skillId, Dir = MyDir(), Shape = PredictShape.Fan,
                            Range = range, Arc = BasicAttackRules.ArcDeg(t, skillId), Cancelable = true });
                    break;
                case DashAttackRules.SeizeAtk:
                    _predictQueue.Add(new PendingPredict { At = Time.time + DashAt(DashAttackRules.SeizeAtkLen, DashAttackRules.SeizeAtkHit), SkillId = skillId, Dir = MyDir(),
                        Shape = PredictShape.Fan, Range = range, Arc = BasicAttackRules.ArcDeg(t, skillId), Cancelable = true });
                    break;
                case DashAttackRules.Throw:
                    if (held != 0)
                        _predictQueue.Add(new PendingPredict { At = Time.time + DashAt(DashAttackRules.ThrowLen, DashAttackRules.ThrowAt), SkillId = skillId, Shape = PredictShape.Held, Target = held });
                    break;
            }
        }

        static float DashAt(float len, float original)
        {
            var s = BasicAttackRules.HitAtSeconds(ClientData.Data.Tuning, len, original);
            return s >= 0 ? (float)s : original;
        }

        /// <summary>요괴병기 스킬 — 원작 타격 시각(skills.csv hits = sap atk)마다, 스킬 모양대로. 타격 시각이 없는 스킬은 서버도 시전 즉시 판정</summary>
        void PredictSkillHits(SkillDef sk, long target)
        {
            if (_meView == null || sk == null) return;
            var shape = sk.Shape == SkillShape.Line ? PredictShape.Line : sk.Shape == SkillShape.Circle ? PredictShape.Circle : PredictShape.Single;
            float range = sk.Shape == SkillShape.Circle ? sk.Radius + BasicAttackRules.RangeSlack : sk.Range + (shape == PredictShape.Single ? BasicAttackRules.RangeSlack : 0f);
            var dir = MyDir();
            if (sk.Hits.Count == 0)
            {
                _predictQueue.Add(new PendingPredict { At = Time.time, SkillId = sk.Id, Dir = dir, Shape = shape, Range = range, Width = sk.Radius, Target = target });
                return;
            }
            foreach (var at in sk.Hits)
                _predictQueue.Add(new PendingPredict { At = Time.time + at, SkillId = sk.Id, Dir = dir, Shape = shape, Range = range, Width = sk.Radius, Target = target, Cancelable = true });
        }

        /// <summary>매 프레임 (TownController.Combat.Update)</summary>
        void UpdateHitPredict()
        {
            float now = Time.time;
            for (int i = _predicted.Count - 1; i >= 0; i--) if (_predicted[i].Until < now) _predicted.RemoveAt(i);
            if (_predictQueue.Count == 0) return;
            for (int i = 0; i < _predictQueue.Count; i++)
            {
                var p = _predictQueue[i];
                if (now < p.At) continue;
                _predictQueue.RemoveAt(i--);
                if (_meView == null || S.Dead || !_meView.Armed) continue;
                // QA-54: 0.5초 뒤 다른 행동으로 끊긴 스킬 · 대쉬 공격이면 남은 타격 예측도 버림 (서버도 취소)
                if (p.Cancelable && (!_meView.IsAttacking || _meView.CurrentSkillId != p.SkillId)) continue;
                FirePredict(p, now);
            }
        }

        void FirePredict(PendingPredict p, float now)
        {
            var me = _meView.transform.position;
            _predictMobs.Clear(); _predictPos.Clear();
            foreach (var r in _others.Values)
            {
                if (r == null || r.Dead || r.Kind != EntityKind.Monster || r.View == null) continue;
                _predictMobs.Add(r);
                var q = r.transform.position;
                _predictPos.Add((q.x, q.z));
            }
            if (_predictMobs.Count == 0) return;
            switch (p.Shape)
            {
                case PredictShape.Fan:
                    foreach (var i in BasicAttackRules.Pick(_predictPos, me.x, me.z, p.Dir, p.Range, p.Arc, BasicAttackRules.MaxTargets(ClientData.Data.Tuning)))
                        PlayPredicted(_predictMobs[i], p.SkillId, now);
                    break;
                case PredictShape.Circle:
                    for (int i = 0; i < _predictMobs.Count; i++)
                        if (BasicAttackRules.InFan(me.x, me.z, 0, _predictPos[i].X, _predictPos[i].Z, p.Range, 360f)) PlayPredicted(_predictMobs[i], p.SkillId, now);
                    break;
                case PredictShape.Line:
                    for (int i = 0; i < _predictMobs.Count; i++)
                        if (BasicAttackRules.InLine(me.x, me.z, p.Dir, _predictPos[i].X, _predictPos[i].Z, p.Range, p.Width)) PlayPredicted(_predictMobs[i], p.SkillId, now);
                    break;
                case PredictShape.Single:
                {
                    // 서버와 같음: 고른 대상이 살아 있고 사거리 안이면 그것, 아니면 사거리 안 가장 가까운 몬스터
                    int pick = -1; float best = float.MaxValue;
                    for (int i = 0; i < _predictMobs.Count; i++)
                    {
                        float dx = _predictPos[i].X - me.x, dz = _predictPos[i].Z - me.z, d = Mathf.Sqrt(dx * dx + dz * dz);
                        if (d > p.Range) continue;
                        if (_predictMobs[i].Id == p.Target) { pick = i; break; }
                        if (d < best) { best = d; pick = i; }
                    }
                    if (pick >= 0) PlayPredicted(_predictMobs[pick], p.SkillId, now);
                    break;
                }
                case PredictShape.Held:
                    if (_others.TryGetValue(p.Target, out var held) && held != null && !held.Dead && held.View != null) PlayPredicted(held, p.SkillId, now);
                    break;
            }
        }

        /// <summary>예측 피격 연출: 피격 동작(MA_ATKD) · 몸 번쩍임 · 히트 이펙트 · 피격음 (치명 · 숫자 · HP 는 서버 결과 때)</summary>
        void PlayPredicted(RemoteEntity r, int skillId, float now)
        {
            r.View.PlayHit();
            GhostX.Client.View.Fx.HitFx.MonsterHit(r.View.transform, false, true, MonsterModelNo(r));
            _predicted.Add((r.Id, skillId, now + PredictMatchWindow));
        }

        /// <summary>서버 결과의 이 타를 이미 예측 연출했으면 짝을 지우고 true (OnHit — 같은 연출 반복 금지)</summary>
        bool ConsumePredictedHit(long targetId, int skillId)
        {
            for (int i = 0; i < _predicted.Count; i++)
                if (_predicted[i].Target == targetId && _predicted[i].SkillId == skillId) { _predicted.RemoveAt(i); return true; }
            return false;
        }
    }
}
