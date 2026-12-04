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
        /// <summary>HUD 칸 0 = 기본 공격(A), 1~8 = 장착 요괴병기 스킬 슬롯 (원작 list_arm.xml skill 8칸 → weapon_skills.csv). 0 = 빈 칸</summary>
        int[] SkillKeys = { 3001 };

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
            RefreshSkillSlots();
        }

        /// <summary>
        /// 지금 Q~V 에 붙어 있는 스킬의 요괴병기 (-1 = 아직 안 붙임). S.WeaponItemId 와 따로 둠 — 무기를 바꾸면
        /// S2C_InventoryDelta(ApplyDelta 가 S.WeaponItemId 를 먼저 바꿈)가 S2C_EquipChanged 보다 먼저 와서,
        /// S.WeaponItemId 로 "바뀌었나" 를 보면 늘 같다고 나와 슬롯이 처음 무기 그대로 남았음 (2026-11-27 버그)
        /// </summary>
        int _skillsWeaponId = -1;

        /// <summary>장착 요괴병기의 원작 스킬 슬롯을 Q W E R Z X C V 에 붙임 (무기를 바꾸면 다시 부름)</summary>
        void RefreshSkillSlots()
        {
            _skillsWeaponId = S.WeaponItemId;
            var ids = new List<int> { BasicAttack };
            // 기본 스킬 + 스킬 트리로 배운 2Lv·3Lv·갈래 스킬 (TownController.SkillTree.cs, 21-요괴병기_스킬트리.md)
            var act = S.Equipped(GhostX.Shared.Rules.BagPlanner.EquipWeapon);
            var arr = GhostX.Shared.Rules.SkillTreeRules.Effective(ClientData.Data, S.WeaponItemId, act != null && act.ItemId == S.WeaponItemId ? act.ArmSkills : null);
            for (int i = 0; i < 8; i++) ids.Add(arr[i]);
            SkillKeys = ids.ToArray();
            // QA-32: 습득 레벨이 요괴병기 레벨보다 높은 칸은 비움 (원작 중국판 exe 0x5aba3e~0x5aba87 — 스킬 [+4] > 요괴병기 레벨이면 HUD 칸에 0)
            _skillOpenLevel = SkillOpenLevel();
            if (Hud == null) return;
            Hud.Original?.SetSkillOpenLevel(_skillOpenLevel);
            var slots = new List<(string, string, int)>();
            for (int i = 0; i < SkillKeys.Length; i++)
            {
                var id = SkillKeys[i];
                string key = SkillKeyLabels[Mathf.Min(i, SkillKeyLabels.Length - 1)];
                if (id == 0 || !ClientData.Data.Skills.TryGetValue(id, out var sk)) { slots.Add((key, "", 0)); continue; }
                if (i > 0 && sk.Level > _skillOpenLevel) { slots.Add((key, "", 0)); continue; }   // 잠긴 칸 = 빈 칸 (원작)
                // 패시브(form 8)만 꼬리표. 형태 전환(9) · 형태 전용(1)은 #23 (2026-12-02)부터 씀 — 지금 형태에서 못 쓰는 칸은 CooldownHud 가 어둡게
                string name = sk.Form == 8 ? sk.Name + " (패시브)" : sk.Name;
                slots.Add((key, name, sk.Mp));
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

        /// <summary>둘레 원 판정 스킬(원 · 원작 동작이 한 바퀴 이상 도는 스킬 — 피드백 #35 SkillAreaRules) — 대상 쪽으로 돌 필요 없음</summary>
        bool IsCircle(int skillId) =>
            ClientData.Data.Skills.TryGetValue(skillId, out var s) && GhostX.Shared.Rules.SkillAreaRules.AreaOf(s) == GhostX.Shared.Rules.SkillArea.Circle;

        void Update()
        {
            if (_me == null || S == null) return;
            CombatInput();
            UpdateHitPredict();   // QA-55 예약된 타격 예측 연출 (TownController.HitPredict.cs)
            UpdateSkillLock();   // QA-32 레벨이 닿은 스킬 칸 바로 채움
            CooldownHud();
            UpdateItems();
            UpdateWeaponExp();   // 요괴병기 경험치 구슬·레벨 (TownController.WeaponExp.cs)
            UpdateSafeLocks();   // 진화 장면 · 튜토리얼 잠금 동안 서버 보호 알림 (TownController.QuestFx.cs, 사용자 지정 2026-11-30)
            UpdateMission();     // 미션 제목 · 결과 연출 · 결과 창 · 랭킹 (TownController.Mission.cs)
            UpdateSocial();      // 소셜 창 · 대상 메뉴 · O/I/H 키 (TownController.Social.cs)
            UpdatePassiveTree();   // 캐릭터 패시브 트리 U 키·창 (TownController.PassiveTree.cs)
            UpdateQuest();         // 퀘스트 대화 · 진행창 · L 휴대폰 퀘스트 · 시계 · NPC 표시 · 조사 (TownController.Quest.cs)
            UpdatePartyQ();        // 파티매칭 창 · 퀘스트 상세 창 ESC (TownController.PartyQ.cs)
            UpdateOption();        // ESC 시스템 메뉴 · 설정 · 도움말 F1 (TownController.Option.cs)
            UpdateKeys();          // F11 스크린샷 · F5~F8 감정 표현 · P 파티 수락 · J (TownController.Keys.cs, QA-25)
            UpdateReport();        // [리포트] 단추 자리 · 리포트 창 Esc (TownController.Report.cs, 12-04)
            if (_targetId != 0 && Hud != null && _others.TryGetValue(_targetId, out var t))
                Hud.SetTarget(t.Name, t.Level, t.Hp, t.MaxHp, t.Kind == EntityKind.Player && !IsPartyMember(t.Id) && (!S.InParty || S.IsLeader));
        }

        void CombatInput()
        {
            if (ReportActive) { _attackBufferedAt = -10f; _autoAttack = false; return; }   // [리포트] 찍기 · 창이 열린 동안 공격 · 스킬 잠금 (서버도 거절 — SafeKind.Report, 사용자 지정 12-04)
            if (S.Dead || (Hud != null && Hud.IsTyping)) return;
            if (_evolveScene != null) return;   // 진화 장면 중 (TownController.WeaponExp.cs)
            if (MissionLeaving) { _attackBufferedAt = -10f; _autoAttack = false; return; }   // 미션 클리어 뒤 자동 나가기 중 공격 · 스킬 · 대상 선택 잠금 (TownController.Mission, 사용자 결정 2026-11-30)
            if (NpcTalkActive) { _attackBufferedAt = -10f; _autoAttack = false; return; }   // NPC · 퀘스트 대화 중 공격 · 스킬 잠금 (서버도 거절 — GameWorld.SafeState.cs, 사용자 지정 2026-11-30)
            if (_questDlg != null && _questDlg.Visible) { _attackBufferedAt = -10f; _autoAttack = false; return; }   // 휴대폰 전화 대화창도 (피드백 #39 12-01 — 창이 열린 채 공격이 나가 몬스터에 피해 · 전화 보호가 풀렸음)
            if (GhostX.Client.QuestFx.Busy) { _attackBufferedAt = -10f; return; }   // 이벤트 장면 · 조사 성공 카메라 중 입력 잠금 (원작 0x4316e0(1), TownController.QuestFx.cs)
            // 합체·해제 동작 중: 공격·스킬·대상 클릭·예약된 A 모두 무시 (사용자 규칙 2026-11-25, 원작 상태 0x1d)
            if (_meView != null && _meView.IsTransforming) { _attackBufferedAt = -10f; return; }
            var mouse = Mouse.current;
            var kb = Keyboard.current;
            // 공중 공격 대기는 착지하면 끝 (사용자 피드백 2026-11-29: 공중 2타 → 착지 → 바로 A 가 늦게 먹음). 착지와 함께 공중 연타는 원작도 취소
            // (CharacterView 착지 0x422760 _airStep = 0). QA #19: 예전엔 이 검사가 TryUse 안에 있어 Ready 검사(아래)에 먼저 막혀 실제론 안 먹었음 → Ready 앞으로
            if (_lastBasicAir && _meView != null && !_meView.IsJumping) { _readyAt.Remove(BasicAttack); _lastBasicAir = false; }

            if (mouse != null && mouse.leftButton.wasPressedThisFrame)
            {
                var pos = mouse.position.ReadValue();
                if (Hud == null || !Hud.IsPointerOverUi(pos)) PickTarget(pos);
            }
            // QA-25 대쉬 중엔 공격 · 스킬 키 무시 (원작 0x41eea5: 상태 0x1a 면 공격 키로 대쉬 공격만) → QA-27 대쉬 공격 · 너클 잡기 후속 (TownController.DashAttack.cs)
            if (DashAttackInput(Keyboard.current)) return;
            // QA-25 왼쪽 Ctrl · Alt 를 누르고 있으면 행동 키 없음 (원작 0x4e9559~0x4e957d — Ctrl+A 채팅 보기 등 단축키와 안 겹치게)
            if (LocalPlayer.CtrlAltHeld(kb)) return;
            if (kb != null)
            {
                if (kb.escapeKey.wasPressedThisFrame) ClearTarget();
                // 원작 keyinfo: A 공격, Q W E R Z X C V 스킬 1~8
                // A: 한 번 누를 때마다 한 타 (누르고 있어도 자동으로 이어지지 않음 — 사용자 결정 2026-11-25, 글리치 방지).
                // 연타 중 combo 지점 전에 누른 A 는 잠깐 예약돼 다음 타로 이어짐 (누른 횟수만큼만)
                // QA #19 (사용자 개선 2026-11-29): 공격 동작 중(마지막 타 포함) 누른 A 는 다음 타를 받을 수 있을 때까지 기억했다가 그 순간 바로 나감
                // (원작은 combo 지점 전 · 마지막 타 중 A 를 버림 — 중국판 exe 0x41f6f2 · 0x41f8d1). 기억 시간 = max(지금, 다음 타 가능 시각) + AttackBuffer
                if (kb.aKey.wasPressedThisFrame)
                {
                    _attackBufferedAt = Time.time;
                    _attackBufferUntil = (_readyAt.TryGetValue(BasicAttack, out var ra) && ra > Time.time ? ra : Time.time) + AttackBuffer;
                }
                if (_attackBufferedAt > 0f && Time.time <= _attackBufferUntil && Ready(BasicAttack)) { _attackBufferedAt = -10f; TryUse(BasicAttack, notice: true); }
                // 원작 keyinfo: Q W E R Z X C V = 스킬 1~8 (장착 요괴병기 슬롯)
                var sKeys = new[] { kb.qKey, kb.wKey, kb.eKey, kb.rKey, kb.zKey, kb.xKey, kb.cKey, kb.vKey };
                for (int i = 0; i < sKeys.Length && i + 1 < SkillKeys.Length; i++)
                    if (sKeys[i].wasPressedThisFrame && SkillKeys[i + 1] != 0) TryUse(SkillKeys[i + 1], notice: true);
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
            _autoAttack = false;   // 클릭은 대상 선택만. 자동 연속 공격 없음 (사용자 결정 2026-11-25, 글리치 방지)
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

        /// <summary>연타 중 A 를 미리 눌러 두면 이 시간 안에 다음 타로 이어짐</summary>
        const float AttackBuffer = 0.4f;
        float _attackBufferedAt = -10f;
        /// <summary>예약된 A 가 유효한 마지막 시각 (QA #19 — 공격 동작 중 누른 A 는 다음 타 가능 시각까지 기억)</summary>
        float _attackBufferUntil = -10f;
        /// <summary>마지막 기본 공격이 공중 공격이었는지 — 착지 뒤 첫 A 는 공중 대기 시간을 기다리지 않음</summary>
        bool _lastBasicAir;

        /// <summary>스킬 사용 (클라 검사 후 모션 먼저, 판정은 서버)</summary>
        void TryUse(int skillId, bool notice)
        {
            if (!ClientData.Data.Skills.TryGetValue(skillId, out var sk)) return;
            // 요괴병기 합체(Tab) 전에는 공격·스킬 키에 아무 반응 없음 (사용자 결정 2026-11-25)
            if (!_meView.Armed) return;
            // 피드백 #37: 사다리에 매달림 · 오르내림 · 올라서기 중엔 A · 스킬 키 없음 — 원작(중국판 exe) 0x41f181~0x41f198 · 0x41f6c7~0x41f6df: 상태 9(CA_HANG) · 0xb(CA_CLIMB*)면
            // 스킬 키(0x420020) · A 처리를 건너뜀, 올라서기(0xa)는 키 처리 전체를 건너뜀(0x41eaaa) — 문구 · 소리 없음. 동작 · 이펙트 · 예측을 내기 전에 막음 (서버도 Climbing 거절)
            if (_climbing) { _attackBufferedAt = -10f; return; }
            // 스킬 동작 중에는 다른 스킬·기본 공격 입력 무시 (확인: 중국판 exe 0x41eec9 — 상태 0x11(스킬)이면 키 처리 전체를 건너뜀.
            // 예외: 일부 스킬의 A 후속타(0x41f990, combo 플래그 + 스킬 번호별) — 미구현)
            if (_meView.IsSkillCasting) { _attackBufferedAt = -10f; return; }
            // 2단 점프 오름 중에는 A 무시 — 예약도 남기지 않음 (원작 0x41f705: 상태 7 이면 공격 키 처리 끝. 33-2단_점프.md §8)
            if (skillId == BasicAttack && _meView.AirAttackBlocked) { _attackBufferedAt = -10f; return; }
            // 점프 중에는 스킬(Q W E R Z) 금지 — 기본 공격(점프 공격)만 (사용자 결정 2026-11-29, 글리치 방지 · 서버도 InAir 로 거절)
            if (skillId != BasicAttack && _meView.IsJumping) return;
            // 착지 뒤 공중 공격 대기 지우기는 CombatInput 맨 앞 (QA #19 — Ready 검사보다 먼저)
            // 스킬(Q~V)은 기본 공격 연타 중 언제든 나감 = 원작 그대로 (확인: 중국판 exe 0x41f1ae~0x41f264 → 0x420020 은 스킬 상태 0x11~0x13 만 막고,
            // 0x424bb0 은 합체 0x1d 만 막음. 땅 공격 상태 0xe · combo 플래그는 안 봄 — 마지막 타 중에도 바로)
            if (!Ready(skillId)) return;
            if (skillId != BasicAttack)
            {
                // 원작: 스킬 습득 레벨 ≤ 요괴병기 레벨 (중국판 exe 0x5aba43, 16-요괴병기_경험치_레벨.md). 모자라면 HUD 칸이 비어 있고,
                // 빈 칸 키 = s_01229 "스킬이 등록되지 않았습니다." 빨강 (0x73e0e0 칸 상태 0 → −2 → 0x4201d5, 색 0xffff0000) — QA-32
                if (sk.Level > SkillOpenLevel()) { if (notice) SkillLockedNotice(); return; }
                if (sk.Form == 8) { if (notice) Hud?.AddNotice("패시브 스킬입니다."); return; }
                // #23 · 게시판 #61: 형태(이도 활 · 대검 총)에 따라 쓸 수 있는 스킬이 갈림 — 원작 칸 상태 0x73ff50 (Shared WeaponFormRules, 서버와 같은 규칙).
                // 못 쓰는 칸 = 상태 2 → −3 → s_01230 「아직은 사용할 수 없습니다.」 빨강 (0x420288, 색 0xffff0000)
                if (!GhostX.Shared.Rules.WeaponFormRules.CanUse(sk, _meView.InWeaponForm)) { if (notice) FormLockedNotice(); return; }
            }
            // 대검 총 형태는 점프 공격 없음 (원작 0x427d7d — 서버도 InAir 거절)
            if (skillId == BasicAttack && _meView.IsJumping && _meView.FormNoJumpAttack) { _attackBufferedAt = -10f; return; }
            if (S.Mp < sk.Mp) { if (notice) Hud?.AddNotice("GP 부족 상태 입니다."); return; }   // 원작 문장 그대로 (list_armsay.xml)

            // 원작식 액션: 대상이 없어도 휘두른다. 고른 대상이 사거리 안이면 그쪽을 바라봄 — 판정은 서버가 범위 안 전부(피드백 #35 — 원작 0xbcd · 0xc1f 패킷에 대상 없음, 없으면 헛손질)
            long target = 0;
            if (!IsCircle(skillId) && _targetId != 0 && _others.TryGetValue(_targetId, out var t)
                && !t.Dead && t.Kind == EntityKind.Monster && InRange(t, skillId))
            {
                target = t.Id;
                FaceMe(t.transform.position);
            }

            ushort hitDelayMs = 0;
            if (skillId == BasicAttack)
            {
                // 연타 (원작 sap): 다음 타는 이번 타의 combo 지점부터.
                // 땅 마지막 타: 원작은 클립 끝까지 재생 후 1타(세검 1.53초 대기) → QA #19 사용자 개선: 휘두르기가 끝나면(Hit.Restart, 세검 0.30초) 바로 1타.
                // 공중 마지막 타는 그대로 클립 끝까지 (공중에서 연타가 다시 이어지면 체공 글리치 — 착지하면 위에서 지움). 서버 최소 간격(_cooldown)보다 빨리는 안 보냄
                _lastBasicAir = _meView.IsJumping;
                var (step, hit) = _meView.PlayComboHit();
                // #23 대검 총 형태 연타 간격 = 원작 sap combo 0.166 (서버 WeaponFormRules.BasicInterval 과 같음)
                float basicCd = GhostX.Shared.Rules.WeaponFormRules.BasicInterval(_meView.WeaponFamily, _meView.InWeaponForm, _cooldown[skillId]);
                _readyAt[skillId] = Time.time + Mathf.Max(basicCd, hit.Last ? (_lastBasicAir ? hit.Len : hit.Restart) : hit.Combo);
                // 휘두름 이펙트는 동작 시작과 함께 (베기 궤적 시각은 이펙트 안에 있음), 판정은 이 타의 atk 시각에 서버가 (13-타격_연출_영상분석.md)
                GhostX.Client.View.Fx.HitFx.Swing(_meView, step, _meView.IsJumping);
                // QA-55 (메인 결정 2026-11-30): 타격 = 원작 sap atk 시각(tuning basic.hit_at_pct 0) — 0 보다 크면 그 타 동작 길이 × %
                int hitMs = GhostX.Shared.Rules.BasicAttackRules.HitDelayMs(ClientData.Data.Tuning, hit.Len, hit.Atk);
                if (hitMs < 0) { hitMs = Mathf.RoundToInt(hit.Atk * 1000f); Debug.LogError("[GhostX] 타격 시점: StreamingAssets/data/tuning.csv 에 basic.hit_at_pct 가 없음 — 원작 sap atk 시각으로 보냄. GhostX.Shared 다시 빌드(데이터 복사) 필요"); }
                hitDelayMs = (ushort)Mathf.Clamp(hitMs, 0, 700);
                PredictBasicHit(hitDelayMs / 1000f);   // QA-55 서버 왕복을 기다리지 않는 타격 연출 (TownController.HitPredict.cs)
            }
            else if (sk.Form == 9)
            {
                // #23 형태 전환 (이도류합체/해제 · 건슬링거): 판정 · 타격 없음, 동작 · 무기 · 소리 · 이펙트는 CharacterView.WeaponForm (원작 0x433240)
                _readyAt[skillId] = Time.time + _cooldown[skillId];
                _formBeforeCast = _meView.InWeaponForm;
                _meView.PlayWeaponFormChange(!_meView.InWeaponForm);
            }
            else
            {
                _readyAt[skillId] = Time.time + _cooldown[skillId];
                PlaySkillVisual(_meView, sk);
                PredictSkillHits(sk, target);   // QA-55 원작 타격 시각마다 예측 연출 (TownController.HitPredict.cs)
            }
            _pump.Send(new C2S_UseSkill
            {
                Seq = ++_skillSeq, SkillId = skillId, TargetId = target,
                Dir = CharacterView.RotationToDir(_meView.transform.rotation),
                HitDelayMs = hitDelayMs,
            });
        }

        void FaceMe(Vector3 target)
        {
            var d = target - _meView.transform.position; d.y = 0f;
            if (d.sqrMagnitude > 0.001f) _meView.transform.rotation = Quaternion.LookRotation(d.normalized, Vector3.up);
        }

        /// <summary>
        /// 개발용 습득 레벨 무시 — 서버(GX_DEV_SKILL_ANY_LEVEL=1)와 같은 규칙. 에디터·개발 빌드에서, 환경변수가 켜져 있을 때만.
        /// QA-32 (2026-11-29): 기본은 끔 — 운영과 같게 습득 레벨을 지킴(사용자가 실사용자처럼 테스트). 예전엔 개발 계정 파일
        /// (Automation/config.json)만 있어도 켜져 Lv1 에서도 스킬이 써졌음 → 그 조건 삭제.
        /// 다시 켜려면: deploy/dev-env.ps1 · docker-compose.yml game 의 GX_DEV_SKILL_ANY_LEVEL 주석을 풀고, 같은 변수를 둔 셸에서 Unity 실행
        /// </summary>
        static readonly bool DevSkillAnyLevel = (Application.isEditor || Debug.isDebugBuild)
                                                && System.Environment.GetEnvironmentVariable("GX_DEV_SKILL_ANY_LEVEL") == "1";

        /// <summary>HUD Q~V 에 지금 붙어 있는 열림 레벨 (이 값보다 습득 레벨이 높은 칸은 빈 칸)</summary>
        int _skillOpenLevel;

        /// <summary>
        /// 스킬 칸이 열리는 요괴병기 레벨 (QA-32). 서버 값(가방 ArmLevel)을 쓰되, 레벨업 구슬이 아직 날아가는 중이면 화면 레벨까지만 —
        /// 원작은 레벨업을 구슬이 닿을 때 적용(16 문서 §1, 0x448bce)하므로 칸도 "요괴병기 레벨이 N 되었습니다" 와 함께 열림
        /// </summary>
        int SkillOpenLevel()
        {
            if (DevSkillAnyLevel) return int.MaxValue;
            int lv = ActiveWeaponLevel();
            var w = S?.Equipped(GhostX.Shared.Rules.BagPlanner.EquipWeapon);
            if (w != null && _pendingBatches > 0 && w.ItemUid == _shownUid && _shownLevel > 0 && _shownLevel < lv) lv = _shownLevel;
            return lv;
        }

        /// <summary>잠긴(빈) 칸 키 — 원작 s_01229 빨강 시스템 문구</summary>
        void SkillLockedNotice()
        {
            if (_loot != null) _loot.System("스킬이 등록되지 않았습니다.", new Color(1f, 0f, 0f));
            else Debug.LogError("[GhostX] 시스템 메시지 칸(LootFx)이 없어 '스킬이 등록되지 않았습니다.' 문구를 못 띄움");
        }

        /// <summary>#23 내가 형태 전환을 보내기 전 형태 (서버 거절 때 되돌릴 값)</summary>
        bool _formBeforeCast;

        /// <summary>
        /// #23 형태 전환 알림 (S2C_SkillCast, 스킬 = 210000000 · 310000000, TargetId = WeaponFormRules.Cast* / Sync*). 처리했으면 true.
        /// CastOn/CastOff = 남만 동작 재생(내 동작은 키를 누를 때 이미 틂), SyncOn/SyncOff = 맵 도착 때 나 · 남 모두 동작 없이 맞춤 (서버 WeaponFormOnMapReady)
        /// </summary>
        bool HandleWeaponFormCast(S2C_SkillCast c)
        {
            if (!GhostX.Shared.Rules.WeaponFormRules.IsFormChange(c.SkillId)) return false;
            var view = c.CasterId == S.CharId ? _meView : _others.TryGetValue(c.CasterId, out var o) && !o.Dead ? o.View : null;
            if (view == null) return true;
            switch (c.TargetId)
            {
                case GhostX.Shared.Rules.WeaponFormRules.CastOn:
                case GhostX.Shared.Rules.WeaponFormRules.CastOff:
                    bool on = c.TargetId == GhostX.Shared.Rules.WeaponFormRules.CastOn;
                    if (c.CasterId == S.CharId) { if (view.InWeaponForm != on && !view.IsTransforming) view.SetWeaponFormInstant(on); }   // 내 동작은 이미 — 어긋났으면 서버 값으로
                    else { view.transform.rotation = CharacterView.DirToRotation(c.Dir); view.PlayWeaponFormChange(on); }
                    break;
                case GhostX.Shared.Rules.WeaponFormRules.SyncOn:
                case GhostX.Shared.Rules.WeaponFormRules.SyncOff:
                    view.SetWeaponFormInstant(c.TargetId == GhostX.Shared.Rules.WeaponFormRules.SyncOn);
                    break;
                default:
                    Debug.LogError($"[GhostX] 형태 전환 알림: 모르는 종류 {c.TargetId} (스킬 {c.SkillId}, 캐릭터 {c.CasterId}) — 무시");
                    break;
            }
            return true;
        }

        /// <summary>#23 지금 형태에서 못 쓰는 스킬 — 원작 s_01230 「아직은 사용할 수 없습니다.」 빨강 (중국판 exe 0x420288, 칸 상태 2 → −3)</summary>
        void FormLockedNotice()
        {
            if (_loot != null) _loot.System("아직은 사용할 수 없습니다.", new Color(1f, 0f, 0f));
            else Debug.LogError("[GhostX] 시스템 메시지 칸(LootFx)이 없어 '아직은 사용할 수 없습니다.' 문구를 못 띄움");
        }

        /// <summary>
        /// 매 프레임: 요괴병기 레벨이 올라 습득 레벨에 닿은 칸을 바로 채움 + 원작 노란 문구 (QA-32).
        /// 원작 0x484ea0: 새로 열린 칸마다 HUD 칸 설정(0x742be0) + s_01542/s_01543 "요괴병기 스킬 [%s]를(을) 사용할 수 있습니다." (0xffffff00)
        /// 요괴병기 교체 · 합체 해제 · 진화는 OnEquipChanged → RefreshSkillSlots 가 다시 붙임 (문구 없음)
        /// </summary>
        void UpdateSkillLock()
        {
            if (S == null || _skillsWeaponId != S.WeaponItemId) return;
            // 원작 HUD 가 늦게 생기거나 새로 만들어졌으면 지금 값을 다시 넣음 (넣기 전엔 전부 빈 칸)
            var orig = Hud != null ? Hud.Original : null;
            if (orig != null && orig.SkillOpenLevel != _skillOpenLevel) orig.SetSkillOpenLevel(_skillOpenLevel);
            int lv = SkillOpenLevel();
            if (lv == _skillOpenLevel) return;
            int old = _skillOpenLevel;
            RefreshSkillSlots();
            if (lv <= old) return;
            for (int i = 1; i < SkillKeys.Length; i++)
            {
                if (SkillKeys[i] == 0 || !ClientData.Data.Skills.TryGetValue(SkillKeys[i], out var sk)) continue;
                if (sk.Level <= old || sk.Level > lv) continue;
                if (_loot != null) _loot.System($"요괴병기 스킬 [{sk.Name}]{SkillObjJosa(sk.Name)} 사용할 수 있습니다.", new Color(1f, 1f, 0f));
                else Debug.LogError($"[GhostX] 시스템 메시지 칸(LootFx)이 없어 스킬 개방 문구를 못 띄움 ({sk.Name})");
            }
        }

        /// <summary>s_01542 "를" / s_01543 "을" — 이름 끝 글자 받침으로 고름 (한글 아니면 숫자 읽기, 그 밖 "를")</summary>
        static string SkillObjJosa(string name)
        {
            if (string.IsNullOrEmpty(name)) return "를";
            char c = name[name.Length - 1];
            if (c >= '가' && c <= '힣') return (c - '가') % 28 != 0 ? "을" : "를";
            if (c >= '0' && c <= '9') return "013678".IndexOf(c) >= 0 ? "을" : "를";
            return "를";
        }

        /// <summary>원작 스킬 동작(CA_X_&lt;anim&gt;) + 원작 이펙트(effect/&lt;fx&gt;.pps). 없으면 3타 동작으로 대신</summary>
        static void PlaySkillVisual(CharacterView v, GhostX.Shared.Data.SkillDef sk)
        {
            if (v == null) return;
            // 동작 없는 원작 특수 연출 스킬 (C7 2026-11-29 — 절대중력결계 · 붉은혜성): 원작 exe 0x424c49 기본 갈래 = 캐릭터 동작 없음,
            // 0x508c60 = 발밑 이펙트 2개(fx 칸 ';') + 소리 gx_<특수 연출 번호>. 몰래 3타 동작으로 대신하지 않음
            if (string.IsNullOrEmpty(sk.Anim) && !string.IsNullOrEmpty(sk.Fx) && sk.Usable)
            {
                foreach (var f in sk.Fx.Split(';'))
                    if (f.Trim().Length > 0) GhostX.Client.View.Fx.SkillFx.PlaySkill(f.Trim(), v.transform, sk.Name);
                if (s_specialSound.TryGetValue(sk.Id, out var snd)) GhostX.Client.Audio.GxAudio.Play(snd, 1f, v.transform.position);
                else Debug.LogError($"[GhostX] 동작 없는 스킬 {sk.Name}({sk.Id}) 의 원작 소리 대응 없음 (TownController.Combat s_specialSound)");
                return;
            }
            if (string.IsNullOrEmpty(sk.Anim) || v.PlaySkill(sk.Anim, sk.Id) <= 0f) v.PlayOnce(AnimKind.Attack3);
            if (!string.IsNullOrEmpty(sk.Fx)) GhostX.Client.View.Fx.SkillFx.PlaySkill(sk.Fx, v.transform, sk.Name);
            else if (!string.IsNullOrEmpty(sk.Anim) && s_noFxWarned.Add(sk.Id))
                Debug.LogError($"[GhostX] 스킬 {sk.Name}({sk.Id}) 의 원작 이펙트(skills.csv fx)가 비어 있음 → 이펙트 없이 나감 (tools/data/gen_weapon_skills.py 확인)");
        }

        static readonly HashSet<int> s_noFxWarned = new HashSet<int>();

        /// <summary>동작 없는 특수 연출 스킬 → 원작 소리 (중국판 exe 0x508f4c "gx_91001" · 0x509011 "gx_91002" — 원작도 연출 번호로 고정)</summary>
        static readonly Dictionary<int, string> s_specialSound = new Dictionary<int, string> { { 990002001, "gx_91001" }, { 990001001, "gx_91002" } };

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
                // #23 지금 형태(보통 ↔ 이도 활 · 대검 총)에서 못 쓰는 칸은 어둡게 (원작 칸 상태 2 — 0x73ff50)
                if (i > 0 && id != 0 && _meView != null && ClientData.Data.Skills.TryGetValue(id, out var fsk) && fsk.Form != 8
                    && !GhostX.Shared.Rules.WeaponFormRules.CanUse(fsk, _meView.InWeaponForm)) frac = 1f;
                Hud.SetCooldown(i, frac);
            }
        }

        // ------------------------------------------------------------------ 서버 메시지

        void HandleCombat(object msg)
        {
            switch (msg)
            {
                case S2C_SkillCast c:
                    if (HandleDashCast(c)) break;        // QA-27 대쉬 공격 3004~3007 (TownController.DashAttack.cs)
                    if (HandleWeaponFormCast(c)) break;  // #23 형태 전환 (이도류합체/해제 · 건슬링거)
                    if (c.CasterId == S.CharId) break;   // 내 모션은 이미 재생함
                    if (_others.TryGetValue(c.CasterId, out var caster) && !caster.Dead)
                    {
                        if (c.TargetId != 0 && TryPos(c.TargetId, out var tp)) caster.Face(tp);
                        if (c.SkillId == BasicAttack)
                        {
                            // 남의 기본 공격도 같은 연출: 동작 + 휘두름 이펙트 바로, 데미지는 서버가 그 타의 atk 시각에 보냄
                            var (rstep, _) = caster.View.PlayComboHit();
                            GhostX.Client.View.Fx.HitFx.Swing(caster.View, rstep, caster.View.IsJumping);
                        }
                        else if (ClientData.Data.Skills.TryGetValue(c.SkillId, out var csk) && (!string.IsNullOrEmpty(csk.Anim) || !string.IsNullOrEmpty(csk.Fx))) PlaySkillVisual(caster.View, csk);
                        else caster.View.PlayOnce(AttackAnim(c.SkillId));
                    }
                    break;

                case S2C_DamageBatch d:
                    {
                        // 원작 콤보 카운터: 내가 맞힌 타수 (여러 마리면 한꺼번에), 치명타면 콤보 위 CRITICAL
                        int myHits = 0; bool myCrit = false;
                        foreach (var h in d.Hits)
                        {
                            OnHit(d, h);
                            if (d.SourceId == S.CharId && h.TargetId != S.CharId) { myHits++; myCrit |= h.Crit; MapUiBossHit(h.TargetId); }   // 원작 보스 정보 (TownController.MapUi.cs)
                        }
                        if (myHits > 0) Hud?.ShowComboHits(myHits, myCrit);
                    }
                    break;

                case S2C_EntityDie die:
                    OnDie(die.EntityId);
                    break;

                case S2C_Respawn rs:
                    OnRespawn(rs);
                    break;

                case S2C_ExpGain e:
                    S.Exp = e.Exp; S.Level = e.Level; S.Need = e.Need;
                    if (e.Gained > 0) Hud?.AddCombatInfo($"경험치 +{e.Gained}");   // 콤보 밑 (사용자 결정 2026-11-26)
                    Hud?.SetSelf(S);
                    break;

                case S2C_LevelUp lv:
                    if (lv.EntityId == S.CharId)
                    {
                        S.Level = lv.Level; S.Hp = lv.Hp; S.MaxHp = lv.MaxHp; S.Mp = lv.Mp; S.MaxMp = lv.MaxMp;
                        S.Need = System.Math.Max(0, ClientData.Data.ExpToNext(lv.Level));
                        Hud?.SetSelf(S);
                        Hud?.Banner($"LEVEL UP!  Lv.{lv.Level}", new Color(1f, 0.9f, 0.35f));
                        GhostX.Client.Audio.GxAudio.Play("c_levelup");   // 원작 exe 0x431d14 (10-사운드.md)
                    }
                    else if (_others.TryGetValue(lv.EntityId, out var o))
                    {
                        o.Level = lv.Level; o.Hp = lv.Hp; o.MaxHp = lv.MaxHp;
                        Hud?.SetTagText(o.View, TagText(o));
                        Hud?.SetTagHp(o.View, o.Hp, o.MaxHp);
                    }
                    if (S.InParty) Hud?.SetParty(S, PartyHp);
                    break;

                case S2C_MonsterAction ma:
                    // 원작 몬스터 동작: WARMODE 전투 태세 · SIGN_n 예비 동작 → ATK_n 공격 (데미지는 DamageBatch 로 따로)
                    if (_others.TryGetValue(ma.EntityId, out var mon) && !mon.Dead)
                    {
                        if (ma.TargetId != 0 && TryPos(ma.TargetId, out var mtp)) mon.Face(mtp);
                        switch (ma.Kind)
                        {
                            case MonsterActionKind.Calm: mon.View.SetWarMode(false); break;
                            case MonsterActionKind.WarMode: mon.View.SetWarMode(true); break;
                            case MonsterActionKind.Sign: mon.View.PlayMonsterSwing(true, ma.No); break;
                            case MonsterActionKind.Attack:
                                mon.View.PlayMonsterSwing(false, ma.No);
                                // 원작: 공격 동작과 함께 m_atk_<모델>_<n> 이펙트 (exe 0x52739b — HitFx.MonsterAttack)
                                GhostX.Client.View.Fx.HitFx.MonsterAttack(mon.View.transform, MonsterModelNo(mon), ma.No);
                                break;
                        }
                    }
                    break;

                case S2C_SkillWarning w:
                    var y = GroundHeight.SampleArrival(w.X, w.Z);   // #28: 도착 칸 원작 바닥 기준
                    GroundMarker.Warning(ToonShader, new Vector3(w.X, y, w.Z), w.Radius, w.DelayMs / 1000f);
                    if (_others.TryGetValue(w.CasterId, out var boss)) boss.View.PlayOnce(AnimKind.Attack3);
                    break;

                case S2C_SelfStats st:
                    // HP 가 늘면 초록 숫자 (원작 atkd_num_hp — 쓰임은 파일 이름으로 본 추정)
                    // 자리·모양은 사용자 확정 시안 07: 이름 옆, 애니메이션 없음 (TownHud.ShowVitalNumber)
                    if (!S.Dead && st.Hp > S.Hp && _meView != null)
                        Hud?.ShowVitalNumber(_meView, st.Hp - S.Hp, heal: true);
                    // GP 가 오르면 주황 숫자 (원작 atkd_num_gp = GP 상승, 사용자 결정 2026-11-26). 모양·움직임은 시안 08 (C 바꿔치기)
                    if (!S.Dead && st.Mp > S.Mp && _meView != null)
                        Hud?.ShowTargetNumber(_meView, st.Mp - S.Mp, TownHud.NumKind.Gp);
                    S.Hp = st.Hp; S.MaxHp = st.MaxHp; S.Mp = st.Mp; S.MaxMp = st.MaxMp;
                    Hud?.SetSelf(S);
                    if (S.InParty) Hud?.SetParty(S, PartyHp);
                    break;

                case S2C_SkillFail f:
                    bool basicCd = f.SkillId == BasicAttack && f.Reason == SkillFailReason.Cooldown;
                    if (!basicCd) _readyAt.Remove(f.SkillId);   // 거부됐으니 쿨타임 표시 되돌림 (연타 간격 거부는 그대로 둬야 누르고 있을 때 연속 거부가 안 남)
                    if (GhostX.Shared.Rules.DashAttackRules.Is(f.SkillId)) { Debug.LogWarning($"[GhostX] 대쉬 공격 {f.SkillId} 서버 거절: {f.Reason}"); if (f.SkillId == GhostX.Shared.Rules.DashAttackRules.SeizeAtk || f.SkillId == GhostX.Shared.Rules.DashAttackRules.Throw) _meView?.SetSeize(0, 0f); break; }   // QA-27 (원작도 거절 안내 문구 없음)
                    // #23 형태 전환을 서버가 거절 → 먼저 틀어 둔 형태를 되돌림 (서버 형태가 기준, 동작 없이)
                    if (GhostX.Shared.Rules.WeaponFormRules.IsFormChange(f.SkillId) && _meView != null) _meView.SetWeaponFormInstant(_formBeforeCast);
                    if (!basicCd && f.Reason != SkillFailReason.NotArmed && f.Reason != SkillFailReason.Climbing) Hud?.AddNotice(FailText(f.Reason));   // 사다리 중 = 원작도 문구 없음 (피드백 #37)
                    if (f.Reason == SkillFailReason.NoTarget || f.Reason == SkillFailReason.Dead) _autoAttack = false;
                    break;
            }
        }

        /// <summary>
        /// 보스 데미지 숫자 기준점 = 타격 지점 (사용자 12-03 "보스는 커서 숫자가 잘 안 보임 → 캐릭터 공격이 타격하는 위치에"). 서버 데미지 패킷엔 접점이 없으므로 규칙:
        /// 높이 = 히트 이펙트 높이(보스 발 + 1m — HitFx.MonsterHit 의 atkd_5_4 pps 오프셋, 원작 exe 와 같은 자리),
        /// 수평 = 보스 중심에서 공격자 쪽으로 몸 반지름(CharacterView.Radius = 모델 경계 x·z 최대, 선택 원과 같은 값)만큼 = 공격자를 향한 몸 표면.
        /// 공격자가 몸 안이면 그 자리, 공격자 위치를 모르면(시야 밖 등) 보스가 바라보는 쪽 표면 + Warn(보스마다 한 번).
        /// 스킬 범위타도 공격자 → 보스 방향 규칙 같음 (범위 모양과 무관하게 공격자를 향한 면)
        /// </summary>
        const float BossHitHeight = 1f;
        static readonly HashSet<string> s_bossHitWarned = new HashSet<string>();

        Vector3 BossHitPoint(RemoteEntity boss, long sourceId)
        {
            var bt = boss.View.transform;
            Vector3 c = bt.position;
            Vector3 dir;
            float reach = boss.View.Radius;
            if (TryPos(sourceId, out var src))
            {
                dir = src - c; dir.y = 0f;
                float dist = dir.magnitude;
                if (dist < 0.01f) dir = bt.forward;
                else { reach = Mathf.Min(reach, dist); dir /= dist; }
            }
            else
            {
                if (s_bossHitWarned.Add(boss.View.DisplayName ?? boss.MonsterId.ToString()))
                    Debug.LogWarning($"[GhostX] 보스 데미지 숫자: 공격자({sourceId}) 위치를 몰라 '{boss.View.DisplayName}' 이(가) 바라보는 쪽 몸 표면에 띄움 (보스마다 한 번만 알림)");
                dir = bt.forward;
            }
            dir.y = 0f;
            if (dir.sqrMagnitude < 1e-6f) dir = Vector3.forward;
            return c + dir.normalized * reach + Vector3.up * BossHitHeight;
        }

        bool TryPos(long id, out Vector3 pos)
        {
            if (id == S.CharId) { pos = _meView.transform.position; return true; }
            if (_others.TryGetValue(id, out var r)) { pos = r.transform.position; return true; }
            pos = default;
            return false;
        }

        /// <summary>
        /// 데미지 숫자 글꼴 (원작 atkd_num_*): 캐릭터가 맞으면 빨강(char), 몬스터가 기본 공격에 맞으면 흰색(mob),
        /// 스킬에 맞으면 자홍(skill). char·skill 의 쓰임은 파일 이름·영상으로 본 추정
        /// </summary>
        static DamageFont FontFor(S2C_DamageBatch d, bool toPlayer) =>
            toPlayer ? DamageFont.Char : d.SkillId != 0 && d.SkillId != BasicAttack && !GhostX.Shared.Rules.DashAttackRules.Is(d.SkillId) ? DamageFont.Skill : DamageFont.Mob;   // QA-27 대쉬 공격 = 기본 공격 패킷(0xbcd)이라 기본 공격 글꼴

        void OnHit(S2C_DamageBatch d, DamageHit h)
        {
            if (h.TargetId == S.CharId)
            {
                S.Hp = h.Hp; if (h.MaxHp > 0) S.MaxHp = h.MaxHp;
                Hud?.ShowVitalNumber(_meView, h.Damage, heal: false);   // 내가 받은 데미지(빨강) — 시안 07 확정
                // 원작 슈퍼아머 (exe 0x429928~0x429a00): 스킬·공격·합체 중엔 피격 동작 없이 숫자·몸 빨강만, 스킬은 끝까지 (CharacterView.HitArmor)
                bool armor = _meView.HitArmor;
                if (h.Hp > 0) _meView.PlayHit(h.Crit);
                GhostX.Client.View.Fx.HitFx.ShakeCamera();   // 원작: 내 캐릭터가 맞으면 카메라 0.16초 흔들림 (exe 0x429702 — 슈퍼아머 검사보다 앞)
                // 원작 영상 xcsyicgiPtw 3:11.967~3:12.200: 맞은 캐릭터 몸도 빨갛게 번쩍임 (약 7프레임@30fps ≈ 0.23초 — 몬스터와 같은 0.25초로 둠)
                GhostX.Client.View.Fx.HitFlash.Play(_meView.transform);
                if (h.Crit && !armor) GhostX.Client.View.Fx.HitFx.CharacterCrit(_meView.transform);   // exe 0x429ca9 치명 피격 critical +1.5m (슈퍼아머 중엔 건너뜀)
                Hud?.SetSelf(S);
                if (S.InParty) Hud?.SetParty(S, PartyHp);
                return;
            }
            if (!_others.TryGetValue(h.TargetId, out var r)) return;
            r.Hp = h.Hp; if (h.MaxHp > 0) r.MaxHp = h.MaxHp;
            // 다른 플레이어가 받은 데미지 = 캐릭터 체력 숫자(빨강, 시안 07 확정).
            // 몬스터가 받은 숫자 = 사용자 확정 시안 08 (C 바꿔치기 · −12° · 몸통 위쪽에서 시작) — TownHud.ShowTargetNumber
            if (r.Kind == EntityKind.Player)
            {
                Hud?.ShowVitalNumber(r.View, h.Damage, heal: false);
                GhostX.Client.View.Fx.HitFlash.Play(r.View.transform);
                if (h.Crit && !r.View.HitArmor) GhostX.Client.View.Fx.HitFx.CharacterCrit(r.View.transform);   // 남이 치명 피격해도 같음 (exe 0x429ca9, 슈퍼아머 중엔 없음)
            }
            else Hud?.ShowTargetNumber(r.View, h.Damage,
                h.Crit ? TownHud.NumKind.Crit : FontFor(d, false) == DamageFont.Skill ? TownHud.NumKind.Skill : TownHud.NumKind.Mob,
                r.Kind == EntityKind.Monster && IsBoss(r) ? BossHitPoint(r, d.SourceId) : (Vector3?)null);
            Hud?.SetTagHp(r.View, r.Hp, r.MaxHp);
            // 원작 넉백 패킷이면 MA_KB + 띄우기 (exe 0x527c73 → 0x524d50), 아니면 MA_ATKD. 처치 타도 띄움 (영상 3:09.300 처치된 몬스터가 떠오름)
            // QA-55: 내 타격을 이미 원작 타격 시각에 예측 연출(피격 동작 · 번쩍임 · 이펙트 · 소리)했으면 같은 타는 다시 재생하지 않음 — 숫자 · HP · 띄우기 · 치명만 서버 결과로
            bool predicted = r.Kind == EntityKind.Monster && d.SourceId == S.CharId && ConsumePredictedHit(h.TargetId, d.SkillId);
            if (r.Kind == EntityKind.Monster && h.KnockHeight > 0) r.View.KnockUp(h.KnockHeight, h.KnockMs / 1000f);
            else if (h.Hp > 0 && !predicted) r.View.PlayHit();
            // 원작 히트 이펙트·피격음: 데미지를 받은 이 순간 (숫자와 같은 프레임). 내가 친 치명타만 critical (13-타격_연출_영상분석.md)
            if (r.Kind == EntityKind.Monster)
            {
                bool mine = d.SourceId == S.CharId;
                if (!predicted) GhostX.Client.View.Fx.HitFx.MonsterHit(r.View.transform, mine && h.Crit, mine, MonsterModelNo(r));
                else if (h.Crit) GhostX.Client.View.Fx.HitFx.CritBurst(r.View.transform, MonsterModelNo(r));   // 예측은 보통 섬광이었으니 치명 섬광만 더함
            }
            if (r.Kind == EntityKind.Player && IsPartyMember(r.Id)) Hud?.SetParty(S, PartyHp);
        }

        /// <summary>원작 몬스터 모델 번호 (m00008 → 8). exe 는 이 번호로 피격음 재질·m_atk 소리를 고름</summary>
        static int MonsterModelNo(RemoteEntity r)
        {
            if (ClientData.Data == null || !ClientData.Data.Monsters.TryGetValue(r.MonsterId, out var def)) return 0;
            var digits = System.Text.RegularExpressions.Regex.Match(def.Model ?? "", @"\d+").Value;
            return int.TryParse(digits, out var id) ? id % 10000 : 0;
        }

        void OnDie(long id)
        {
            if (id == S.CharId)
            {
                S.Dead = true; S.Hp = 0;
                _meView.PlayDie();
                _autoAttack = false;
                Hud?.SetSelf(S);
                // 원작 사망 창 (03-몬스터_전투_UI.md §7): 부활 아이템이 있으면 물음, 없으면 파티원 구원 대기 또는 후송 안내
                Hud?.ShowDeath(ReviveItemCount(), S.InParty && S.Party.Members.Count > 1);
                return;
            }
            if (!_others.TryGetValue(id, out var r)) return;
            r.Dead = true; r.Hp = 0;
            float dieLen = r.View.PlayDie();
            r.HideAfterDeath = -1f;
            if (r.Kind == EntityKind.Monster)
            {
                // 원작: 사망 동작(MA_DIE/MA_KO)이 끝나는 순간 mob_die 이펙트와 함께 사라짐 (중국판 exe 0x523427 → 0x528790 — 13-타격_연출_영상분석.md)
                if (dieLen <= 0f) { Debug.LogError($"[GhostX] 몬스터 {r.MonsterId} 사망 동작 없음 — 2.5초 뒤 사라지게 함"); dieLen = 2.5f; }
                dieLen = Mathf.Max(dieLen, r.View.KnockLeft);   // 띄워진 채 죽으면 내려온 뒤 사라짐
                r.HideAfterDeath = dieLen;
                GhostX.Client.View.Fx.HitFx.MobDieAfter(r.View.transform, dieLen);
            }
            if (_targetId == id) ClearTarget();
        }

        /// <summary>가방의 부활 아이템(부활의 생령, items.csv type=revive) 개수</summary>
        int ReviveItemCount()
        {
            int n = 0;
            foreach (var it in S.Items.Values)
                if (it.Container == 0 && ClientData.Data.Items.TryGetValue(it.ItemId, out var d) && d.Type == GhostX.Shared.Data.ItemType.Revive) n += it.Count;
            return n;
        }

        void OnRespawn(S2C_Respawn rs)
        {
            if (rs.EntityId == S.CharId)
            {
                S.Dead = false; S.Hp = rs.Hp; if (rs.MaxHp > 0) S.MaxHp = rs.MaxHp;
                var y = GroundHeight.SampleArrival(rs.X, rs.Z);   // #28: 도착 칸 원작 바닥 기준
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
                case SkillFailReason.NoMp: return "GP 부족 상태 입니다.";
                case SkillFailReason.OutOfRange: return "사거리 밖입니다.";
                case SkillFailReason.NoTarget: return "대상이 없습니다.";
                case SkillFailReason.Dead: return "쓰러진 상태에서는 쓸 수 없습니다.";
                case SkillFailReason.NotReady: return "아직 준비되지 않았습니다.";
                case SkillFailReason.NoSkill: return "스킬이 등록되지 않았습니다.";   // 원작 s_01229 (QA-32 — 서버가 습득 레벨 모자람도 이걸로 거절)
                default: return "스킬을 쓸 수 없습니다.";
            }
        }
    }
}
