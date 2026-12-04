using GhostX.Shared.Net;
using UnityEngine;

namespace GhostX.Client.View
{
    /// <summary>
    /// QA-25 조작법 키: 대쉬 이동(→→) · 감정 표현(F5~F8) 동작. 근거 01.Rebuild/03.원작_동작_분석/37-조작법_키_대조.md §3 · §4 (중국판 hmzy.exe)
    /// </summary>
    public sealed partial class CharacterView
    {
        // ---------------------------------------------------------------- 대쉬 (원작 상태 0x1a, 0x421e70)
        //   방향(8방향 중 4)으로 몸을 돌리고(vtable +0x88) 이동 속도 = 땅 속도(+0x1f44) × 2 (0x421f0a~0x421f19 — 탑승 합체 1.6 배 없음, MountRules.DashSpeed), CA_X_DASH 속도 1.0 · 보간 0 (0x421f3d~0x421f7c).
        //   sap "stop" 이벤트(0x41d26f → 0x42b4c0)에서 이동이 멈추고 클립 끝에서 대기로. 대쉬 중엔 방향키 · 점프 · 스킬 무시(0x41eea5: 상태 0x1a 면 공격 키만 봄)
        //   → 리메이크는 스킬처럼 이동 잠금 + 내딛기 구간(LungeSpeedNow)으로 움직임 (LocalPlayer 가 앞 방향으로 적용)
        bool _dashing;

        /// <summary>대쉬 동작 중 (방향키 · 점프 · 공격 · 스킬 무시 — 원작 상태 0x1a)</summary>
        public bool IsDashing => _dashing && _attacking && !_dead;

        /// <summary>
        /// CA_X_DASH sap "stop" 이벤트 시각(초) — 남녀 세트 c1000N · c2000N 을 각각 뽑음 (tools/anim/sapev.py, 이벤트 비율 × 클립 길이).
        /// 세검 0.654×0.867 · 이도 0.625×0.800 · 대검 0.619×0.700 · 너클 남 0.700×0.667 / 여 0.667×0.700. 탑승(4)은 클립 없음
        /// </summary>
        static float DashStop(int family, bool female) =>
            family == 1 ? 0.567f : family == 2 ? 0.500f : family == 3 ? 0.433f : family == 5 ? 0.467f : 0f;

        /// <summary>
        /// 내 캐릭터 대쉬 시작 (dashSpeed = 대쉬 이동 속도 = ClientData.DashSpeed — Shared MountRules.DashSpeed, 서버 검사와 같은 값).
        /// 돌려줌: 시작했는지 (클립이 없으면 Error 후 false)
        /// </summary>
        public bool StartDash(float dashSpeed)
        {
            if (_dead || _anim == null || Kind != EntityKind.Player || IsJumping || IsTransforming || IsSkillCasting || IsDashing) return false;
            float stop = DashStop(WeaponFamily, IsFemaleSet);
            var picks = Picks(AnimKind.Dash);
            if (stop <= 0f || picks.Count == 0)
            {
                Debug.LogError($"[GhostX] 대쉬 동작(CA_X_DASH)이 계열 {WeaponFamily} 세트에 없음 — 대쉬하지 않음");
                return false;
            }
            if (IsAttacking) CancelAttack();   // 땅 공격(0xe) 중에도 대쉬는 됨 (원작 대쉬 검사 0x41ef1e 앞 제외 목록에 0xe 없음)
            PlayDashClip();
            _lungeFrom = Time.time; _lungeTo = Time.time + stop; _lungeSpeed = dashSpeed;
            return true;
        }

        void PlayDashClip()
        {
            var len = PlayK(AnimKind.Dash);
            _oneShotLeft = len > 0f ? len : 0f;
            _combatReady = false;
            _skillSegs = null;
            _attacking = _oneShotLeft > 0f;
            _skillCasting = _attacking;          // 이동 · 점프 잠금 (LocalPlayer transforming 갈래)
            _cancelAt = float.MaxValue;
            _lungeTo = 0f;
            _dashing = _attacking;
        }

        /// <summary>남의 대쉬 (서버 MoveState.Dash — 원작 이동 패킷 종류 2 → 0x440710 → 0x421e70). 자리는 서버 보간이라 동작만</summary>
        void RemoteDash()
        {
            if (_dead || _anim == null || IsJumping || IsTransforming || IsDashing) return;
            if (Picks(AnimKind.Dash).Count == 0) return;
            if (IsAttacking) CancelAttack();
            PlayDashClip();
        }

        // ---------------------------------------------------------------- 감정 표현 (원작 0x420fe0, 상태 0x66)
        static readonly AnimKind[] EmoteKinds = { AnimKind.Emote1, AnimKind.Emote2, AnimKind.Emote3, AnimKind.Emote4 };
        static readonly AnimKind[] MountEmoteKinds = { AnimKind.MountEmote1, AnimKind.MountEmote2, AnimKind.MountEmote3, AnimKind.MountEmote4 };
        string _emoteClip;
        float _emoteUntil;

        /// <summary>감정 동작 중 — 방향만 바뀌고 달리지 않음 (원작: 달리기 시작은 상태 1 · 0xd · 0xc 에서만, 0x41f618)</summary>
        public bool IsEmoting => !_dead && _anim != null && _emoteClip != null && Time.time < _emoteUntil && !IsAttacking && !IsJumping
                                 && _anim[_emoteClip] != null && _anim[_emoteClip].enabled;

        /// <summary>
        /// 감정 표현 동작 no = 1 인사(CA_HI) · 2 감사(CA_THANKS) · 3 응원(CA_HAPPY) · 4 사과(CA_SORRY). 탑승 합체 중이면 _4 판.
        /// 원작 0x420fe0: 스킬 상태(0x11)면 동작 없이 글만, 아니면 지금 동작을 멈추고(vtable +0x84) 보간 0.25 · 속도 1.0 (0x42107a)
        /// </summary>
        public void PlayEmote(int no)
        {
            if (_dead || _anim == null || Kind != EntityKind.Player || no < 1 || no > 4) return;
            if (IsSkillCasting || IsDashing || IsJumping || IsTransforming) return;
            var k = Armed && WeaponFamily == 4 ? MountEmoteKinds[no - 1] : EmoteKinds[no - 1];
            var picks = Picks(k);
            if (picks.Count == 0) { Debug.LogError($"[GhostX] 감정 표현 동작 {k} 클립이 없음 ({DisplayName})"); return; }
            if (IsAttacking) CancelAttack();
            _combatReady = false;
            var len = AnimClipPicker.Play(_anim, picks, k, EmoteFade);
            _oneShotLeft = len > 0f ? len : 0f;
            _emoteClip = picks[0];
            _emoteUntil = Time.time + _oneShotLeft;
        }

        /// <summary>감정 동작 보간 (원작 0x42107a push 0.25)</summary>
        const float EmoteFade = 0.25f;

        /// <summary>SetState 에서: 대쉬 상태면 처리하고 true (MoveState.Dash)</summary>
        bool SetStateDash(MoveState s)
        {
            if (s != MoveState.Dash) return false;
            if (!IsDashing && _state != MoveState.Dash) RemoteDash();   // 대쉬로 바뀌는 순간만 (내 캐릭터는 StartDash 가 먼저 켰음)
            _state = s;
            return true;
        }
    }
}
