using System.Collections.Generic;
using GhostX.Client.View;
using GhostX.Shared.Net;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 전투 입력·연출 (설계 §3-5 (C)): 클라는 공격 모션을 먼저 재생하고, 판정·난수·기록은 서버만.
    /// - 왼쪽 클릭: 대상 선택 (몬스터면 자동 기본 공격 시작, 플레이어면 대상 창에 '파티 초대'), Esc 해제
    /// - 1 = 기본 공격(3001, 간격·사거리는 요괴병기 계열), 2 = 강타(3002, 대상 필요), 3 = 회전베기(3003, 내 주변 원형)
    /// - 서버 응답: SkillCast(남의 모션) · DamageBatch(숫자·HP) · EntityDie · Respawn · ExpGain · LevelUp · SkillWarning · SelfStats · SkillFail
    /// </summary>
    public sealed partial class TownController
    {
        const int BasicAttack = 3001;
        static readonly int[] SkillKeys = { 3001, 3002, 3003 };

        long _targetId;
        bool _autoAttack;
        uint _skillSeq;
        GroundMarker _ring;
        readonly Dictionary<int, float> _readyAt = new Dictionary<int, float>();
        readonly Dictionary<int, float> _cooldown = new Dictionary<int, float>();
        float _rangeNoticeAt;

        /// <summary>원작 keyinfo 순서: 기본 공격 A, 스킬 Q W E R Z X C V</summary>
        static readonly string[] SkillKeyLabels = { "A", "Q", "W", "E", "R", "Z", "X", "C", "V" };

        void InitCombat()
        {
            _ring = GroundMarker.Selection(ToonShader);
            if (Hud == null) return;
            var slots = new List<(string, string, int)>();
            for (int i = 0; i < SkillKeys.Length; i++)
            {
                var id = SkillKeys[i];
                if (!ClientData.Data.Skills.TryGetValue(id, out var sk)) continue;
                slots.Add((SkillKeyLabels[Mathf.Min(i, SkillKeyLabels.Length - 1)], sk.Name, sk.Mp));
                _cooldown[id] = CooldownOf(id);
            }
            Hud.SetSkills(slots);
        }

        /// <summary>기본 공격 간격·사거리는 장착 요괴병기 계열 값 (families.csv), 나머지는 skills.csv</summary>
        float CooldownOf(int skillId)
        {
            if (skillId == BasicAttack && ClientData.Data.Families.TryGetValue(S.FamilyId, out var f)) return f.AttackInterval;
            return ClientData.Data.Skills.TryGetValue(skillId, out var s) ? s.Cooldown : 1f;
        }

        float RangeOf(int skillId)
        {
            if (skillId == BasicAttack && ClientData.Data.Families.TryGetValue(S.FamilyId, out var f)) return f.AttackRange;
            if (!ClientData.Data.Skills.TryGetValue(skillId, out var s)) return 2f;
            return s.Shape == GhostX.Shared.Data.SkillShape.Circle ? s.Radius : s.Range;
        }

        bool IsCircle(int skillId) =>
            ClientData.Data.Skills.TryGetValue(skillId, out var s) && s.Shape == GhostX.Shared.Data.SkillShape.Circle;

        void Update()
        {
            if (_me == null || S == null) return;
            CombatInput();
            CooldownHud();
            UpdateItems();
            if (_targetId != 0 && Hud != null && _others.TryGetValue(_targetId, out var t))
                Hud.SetTarget(t.Name, t.Level, t.Hp, t.MaxHp, t.Kind == EntityKind.Player && !IsPartyMember(t.Id) && (!S.InParty || S.IsLeader));
        }

        void CombatInput()
        {
            if (S.Dead || (Hud != null && Hud.IsTyping)) return;
            var mouse = Mouse.current;
            var kb = Keyboard.current;

            if (mouse != null && mouse.leftButton.wasPressedThisFrame)
            {
                var pos = mouse.position.ReadValue();
                if (Hud == null || !Hud.IsPointerOverUi(pos)) PickTarget(pos);
            }
            if (kb != null)
            {
                if (kb.escapeKey.wasPressedThisFrame) ClearTarget();
                // 원작 keyinfo: A 공격, Q W E R Z X C V 스킬 1~8
                if (kb.aKey.wasPressedThisFrame) { _autoAttack = true; TryUse(BasicAttack, notice: true); }
                if (kb.qKey.wasPressedThisFrame) TryUse(3002, notice: true);
                if (kb.wKey.wasPressedThisFrame) TryUse(3003, notice: true);
            }

            if (_queuedSkill != 0 && Time.time >= _queuedAt)
            {
                var q = _queuedSkill;
                _queuedSkill = 0;
                TryUse(q, notice: true);
            }

            // 자동 기본 공격: 살아 있는 몬스터 대상이 사거리 안이고 쿨타임이 끝났으면
            if (_autoAttack && _targetId != 0)
            {
                if (!_others.TryGetValue(_targetId, out var t) || t.Dead || t.Kind != EntityKind.Monster) _autoAttack = false;
                else if (Ready(BasicAttack) && InRange(t, BasicAttack)) TryUse(BasicAttack, notice: false);
            }
        }

        void PickTarget(Vector2 screen)
        {
            var cam = FollowCam != null ? FollowCam.Cam : Camera.main;
            if (cam == null) return;
            var ray = cam.ScreenPointToRay(screen);
            var hits = Physics.RaycastAll(ray, 300f, ~0, QueryTriggerInteraction.Collide);
            System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            foreach (var h in hits)
            {
                // 바닥 드롭을 누르면 줍기 (W10)
                var drop = h.collider.GetComponent<DropView>();
                if (drop != null) { if (!S.Dead) Pickup(drop); return; }
                var v = h.collider.GetComponentInParent<CharacterView>();
                if (v == null || v == _meView) continue;
                if (!_others.TryGetValue(v.EntityId, out var r) || r.Dead) continue;
                SelectTarget(r);
                return;
            }
        }

        void SelectTarget(RemoteEntity r)
        {
            _targetId = r.Id;
            _autoAttack = r.Kind == EntityKind.Monster;
            _ring?.Follow(r.transform, r.View.Radius);
        }

        void ClearTarget()
        {
            _targetId = 0;
            _autoAttack = false;
            _ring?.Follow(null, 0f);
            Hud?.ClearTarget();
        }

        bool Ready(int skillId) => !_readyAt.TryGetValue(skillId, out var t) || Time.time >= t;

        bool InRange(RemoteEntity t, int skillId)
        {
            var a = _meView.transform.position; var b = t.transform.position;
            a.y = 0f; b.y = 0f;
            return Vector3.Distance(a, b) <= RangeOf(skillId) + 0.3f;
        }

        /// <summary>스킬 사용 (클라 검사 후 모션 먼저, 판정은 서버)</summary>
        int _queuedSkill;
        float _queuedAt;
        /// <summary>펫 상태에서 공격 키 → 소환 동작이 손에 무기를 쥘 때까지 기다렸다가 공격</summary>
        const float SummonThenAttack = 0.45f;

        void TryUse(int skillId, bool notice)
        {
            if (!ClientData.Data.Skills.TryGetValue(skillId, out var sk)) return;
            if (!_meView.Armed && S.WeaponItemId != 0)
            {
                _meView.SetArmed(true, animate: true);
                _pump.Send(new C2S_SetArmed { Armed = true });
                _queuedSkill = skillId;
                _queuedAt = Time.time + SummonThenAttack;
                return;
            }
            if (!Ready(skillId)) return;
            if (S.Mp < sk.Mp) { if (notice) Hud?.AddNotice("MP 가 부족합니다."); return; }

            // 원작식 액션: 대상이 없어도 휘두른다. 고른 대상이 사거리 안이면 그쪽, 아니면 서버가 사거리 안 가장 가까운 몬스터(없으면 헛손질)
            long target = 0;
            if (!IsCircle(skillId) && _targetId != 0 && _others.TryGetValue(_targetId, out var t)
                && !t.Dead && t.Kind == EntityKind.Monster && InRange(t, skillId))
            {
                target = t.Id;
                FaceMe(t.transform.position);
            }

            _readyAt[skillId] = Time.time + _cooldown[skillId];
            _meView.PlayOnce(AttackAnim(skillId));
            _pump.Send(new C2S_UseSkill
            {
                Seq = ++_skillSeq, SkillId = skillId, TargetId = target,
                Dir = CharacterView.RotationToDir(_meView.transform.rotation),
            });
        }

        void FaceMe(Vector3 target)
        {
            var d = target - _meView.transform.position; d.y = 0f;
            if (d.sqrMagnitude > 0.001f) _meView.transform.rotation = Quaternion.LookRotation(d.normalized, Vector3.up);
        }

        static AnimKind AttackAnim(int skillId) =>
            skillId == 3002 ? AnimKind.Attack2 : skillId == 3003 || skillId == 3901 ? AnimKind.Attack3 : AnimKind.Attack;

        void CooldownHud()
        {
            if (Hud == null) return;
            for (int i = 0; i < SkillKeys.Length; i++)
            {
                var id = SkillKeys[i];
                float frac = 0f;
                if (_readyAt.TryGetValue(id, out var t) && _cooldown.TryGetValue(id, out var cd) && cd > 0f)
                    frac = Mathf.Clamp01((t - Time.time) / cd);
                Hud.SetCooldown(i, frac);
            }
        }

        // ------------------------------------------------------------------ 서버 메시지

        void HandleCombat(object msg)
        {
            switch (msg)
            {
                case S2C_SkillCast c:
                    if (c.CasterId == S.CharId) break;   // 내 모션은 이미 재생함
                    if (_others.TryGetValue(c.CasterId, out var caster) && !caster.Dead)
                    {
                        if (c.TargetId != 0 && TryPos(c.TargetId, out var tp)) caster.Face(tp);
                        caster.View.PlayOnce(AttackAnim(c.SkillId));
                    }
                    break;

                case S2C_DamageBatch d:
                    foreach (var h in d.Hits) OnHit(h);
                    break;

                case S2C_EntityDie die:
                    OnDie(die.EntityId);
                    break;

                case S2C_Respawn rs:
                    OnRespawn(rs);
                    break;

                case S2C_ExpGain e:
                    S.Exp = e.Exp; S.Level = e.Level; S.Need = e.Need;
                    if (e.Gained > 0) Hud?.AddNotice($"경험치 +{e.Gained}");
                    Hud?.SetSelf(S);
                    break;

                case S2C_LevelUp lv:
                    if (lv.EntityId == S.CharId)
                    {
                        S.Level = lv.Level; S.Hp = lv.Hp; S.MaxHp = lv.MaxHp; S.Mp = lv.Mp; S.MaxMp = lv.MaxMp;
                        S.Need = System.Math.Max(0, ClientData.Data.ExpToNext(lv.Level));
                        Hud?.SetSelf(S);
                        Hud?.Banner($"LEVEL UP!  Lv.{lv.Level}", new Color(1f, 0.9f, 0.35f));
                    }
                    else if (_others.TryGetValue(lv.EntityId, out var o))
                    {
                        o.Level = lv.Level; o.Hp = lv.Hp; o.MaxHp = lv.MaxHp;
                        Hud?.SetTagText(o.View, TagText(o));
                        Hud?.SetTagHp(o.View, o.Hp, o.MaxHp);
                    }
                    if (S.InParty) Hud?.SetParty(S, PartyHp);
                    break;

                case S2C_SkillWarning w:
                    var y = GroundHeight.Sample(w.X, w.Z, 0f);
                    GroundMarker.Warning(ToonShader, new Vector3(w.X, y, w.Z), w.Radius, w.DelayMs / 1000f);
                    if (_others.TryGetValue(w.CasterId, out var boss)) boss.View.PlayOnce(AnimKind.Attack3);
                    break;

                case S2C_SelfStats st:
                    S.Hp = st.Hp; S.MaxHp = st.MaxHp; S.Mp = st.Mp; S.MaxMp = st.MaxMp;
                    Hud?.SetSelf(S);
                    if (S.InParty) Hud?.SetParty(S, PartyHp);
                    break;

                case S2C_SkillFail f:
                    _readyAt.Remove(f.SkillId);   // 거부됐으니 쿨타임 표시 되돌림
                    if (f.SkillId != BasicAttack || f.Reason != SkillFailReason.Cooldown) Hud?.AddNotice(FailText(f.Reason));
                    if (f.Reason == SkillFailReason.NoTarget || f.Reason == SkillFailReason.Dead) _autoAttack = false;
                    break;
            }
        }

        bool TryPos(long id, out Vector3 pos)
        {
            if (id == S.CharId) { pos = _meView.transform.position; return true; }
            if (_others.TryGetValue(id, out var r)) { pos = r.transform.position; return true; }
            pos = default;
            return false;
        }

        void OnHit(DamageHit h)
        {
            if (h.TargetId == S.CharId)
            {
                S.Hp = h.Hp; if (h.MaxHp > 0) S.MaxHp = h.MaxHp;
                Hud?.ShowDamage(_meView.transform.position + Vector3.up * _meView.NameHeight * 0.8f, h.Damage, h.Crit, toSelf: true);
                if (h.Hp > 0) _meView.PlayOnce(AnimKind.Hit);
                Hud?.SetSelf(S);
                if (S.InParty) Hud?.SetParty(S, PartyHp);
                return;
            }
            if (!_others.TryGetValue(h.TargetId, out var r)) return;
            r.Hp = h.Hp; if (h.MaxHp > 0) r.MaxHp = h.MaxHp;
            Hud?.ShowDamage(r.transform.position + Vector3.up * r.View.NameHeight * 0.8f, h.Damage, h.Crit, toSelf: false);
            Hud?.SetTagHp(r.View, r.Hp, r.MaxHp);
            if (h.Hp > 0) r.View.PlayOnce(AnimKind.Hit);
            if (r.Kind == EntityKind.Player && IsPartyMember(r.Id)) Hud?.SetParty(S, PartyHp);
        }

        void OnDie(long id)
        {
            if (id == S.CharId)
            {
                S.Dead = true; S.Hp = 0;
                _meView.PlayDie();
                _autoAttack = false;
                Hud?.SetSelf(S);
                Hud?.ShowRevive(InDungeon);
                Hud?.AddNotice("쓰러졌습니다.");
                return;
            }
            if (!_others.TryGetValue(id, out var r)) return;
            r.Dead = true; r.Hp = 0;
            r.View.PlayDie();
            r.HideAfterDeath = r.Kind == EntityKind.Monster ? 2.5f : -1f;   // 몬스터는 사망 모션 뒤 사라짐 (리스폰 때 다시)
            if (_targetId == id) ClearTarget();
        }

        void OnRespawn(S2C_Respawn rs)
        {
            if (rs.EntityId == S.CharId)
            {
                S.Dead = false; S.Hp = rs.Hp; if (rs.MaxHp > 0) S.MaxHp = rs.MaxHp;
                var y = GroundHeight.Sample(rs.X, rs.Z, 0f);
                _meView.transform.position = new Vector3(rs.X, y, rs.Z);
                _meView.Revive();
                Hud?.HideRevive();
                Hud?.SetSelf(S);
                return;
            }
            if (!_others.TryGetValue(rs.EntityId, out var r)) return;
            r.Dead = false; r.HideAfterDeath = -1f;
            r.Hp = rs.Hp; if (rs.MaxHp > 0) r.MaxHp = rs.MaxHp;
            r.Teleport(rs.X, rs.Z, r.transform.eulerAngles.y, MoveState.Idle);
            r.View.Revive();
            Hud?.SetTagHp(r.View, r.Hp, r.MaxHp);
        }

        static string FailText(SkillFailReason r)
        {
            switch (r)
            {
                case SkillFailReason.Cooldown: return "아직 쓸 수 없습니다 (쿨타임).";
                case SkillFailReason.NoMp: return "MP 가 부족합니다.";
                case SkillFailReason.OutOfRange: return "사거리 밖입니다.";
                case SkillFailReason.NoTarget: return "대상이 없습니다.";
                case SkillFailReason.Dead: return "쓰러진 상태에서는 쓸 수 없습니다.";
                case SkillFailReason.NotReady: return "아직 준비되지 않았습니다.";
                case SkillFailReason.NoSkill: return "배우지 않은 스킬입니다.";
                default: return "스킬을 쓸 수 없습니다.";
            }
        }
    }
}
