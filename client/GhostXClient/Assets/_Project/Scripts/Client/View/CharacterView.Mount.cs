using System.Collections.Generic;
using GhostX.Shared.Net;
using UnityEngine;

namespace GhostX.Client.View
{
    /// <summary>
    /// GitHub #59 (12-05): 탑승(계열 4) 합체 중 탈것(xa4xxxx 부품) 동작 — 예전엔 합체 순간 자세로 굳어 미끄러지듯 움직였음.
    /// 원작 근거 (중국판 hmzy.exe, 같은 엔진 — 01.Rebuild/03.원작_동작_분석/02-요괴병기_동작.md §탑승 탈것 동작):
    ///  모든 갈래가 「합체(0x432460) + 계열 4(+0x1f0c) + 탈것 개체(+0x1f04) 있음」 일 때 탈것에 0x509a60(이름, 부품 1, 반복) 으로 XA 를 같이 튼다.
    ///  - 동작 재생 0x4181a0: CA_STAND→CA_X_STAND + <b>XA_STAND(반복)</b> 0x41831f · CA_JUMP1/2 · FALL1/2 · LANDING1/2 · BUMPFALL · BUMPLANDING · HI · THANKS · HAPPY · SORRY
    ///    → 캐릭터 _4 판 + 탈것 XA_ 같은 이름 (0x4183e7 ~ 0x418c06)
    ///  - 대기 복귀 0x4230b1 XA_STAND(반복) · 달리기 0x421de7 XA_RUN(반복) · 사다리 0x422cec/0x422d05 XA_CLIMBUP/DOWN · 위 끝 0x4220e6 XA_HANG2JUMP · 매달림 0x422b67 XA_HANG
    ///  - 막힘 0x422640 XA_BUMP · 방어 0x423b42 XA_DEFENSE · 피격 0x4236e2~0x42383e <b>XA_ATKD_1 (피격 1~4 모두 XA_ATKD_1)</b> · 넘어짐 0x423e69 XA_KO_1 · 기절 0x424086 XA_GROGGY · 일어남 0x4247c0 XA_GETUP
    ///  - 공격 · 스킬(0x427c54 CA_X_ATK_0 등)은 탈것 XA 를 틀지 않음(0x418c24 형태 갈래는 계열 2 · 3 만) → 탈것은 앞 동작 그대로
    ///  - 합체 XA_ARMS · 해제 XA_PET 은 원래 경로(SetArmed · UpdateWeaponGrow) 그대로
    /// 구현: 캐릭터 Animation 에서 새로 시작한 동작을 보고 위 표의 짝 XA 를 탈것에 같은 보간으로 튼다 — 내 캐릭터 · 남의 캐릭터 모두 이 한 곳(공용 CharacterView).
    /// 재생 속도: 원작 0x509a60 엔 속도 인자가 없어 1.0 (캐릭터 CA_JUMP1_4 1.5배속과 다름 — 원작 그대로). 반복 동작(대기 · 달리기 · 사다리)만 캐릭터 배율을 따라감
    /// (MOVE360 느린 달리기 재생 · 사다리 멈춤 0 — 리메이크 쪽 규칙이라 탈것도 같이, 사다리 멈춤은 추정).
    /// 클립이 없으면 대신 틀지 않고 탈것 · 동작마다 Error 한 번 (2차 중국판 탈것의 원작 오타 이름은 별칭으로 찾음).
    /// </summary>
    public sealed partial class CharacterView
    {
        const int MountFamily = 4;
        /// <summary>PlayK 를 거치지 않은 동작(사다리 CrossFade 0.1 등)으로 바뀔 때 탈것 보간</summary>
        const float MountDefaultFade = 0.1f;

        GameObject _mountGo;
        Animation _mountAnim;
        string _mountSrc;          // 지금 탈것이 따라가는 캐릭터 클립 이름
        float _mountSrcTime;       // 그 클립의 지난 프레임 시각 (다시 처음부터 튼 것 알아보기)
        AnimationState _mountState; // 지금 탈것에 튼 XA 상태 (반복 동작이면 속도를 캐릭터에 맞춤)
        bool _mountLoop;
        bool _mountSrcPaired;      // 따라가는 캐릭터 클립에 짝 XA 가 있음
        bool _mountActive;
        float _mountFadeHint = -1f;
        int _mountFadeFrame = -1;
        readonly HashSet<string> _mountPrevEnabled = new HashSet<string>();
        readonly List<string> _mountNowEnabled = new List<string>();
        static readonly HashSet<string> s_mountClipMissing = new HashSet<string>();

        /// <summary>원작 탈것 동작 이름 (캐릭터 동작 이름에서 cNNNNN_ · CA_ / CA_X_ · _4 를 뗀 것 → XA_)</summary>
        static readonly Dictionary<string, string> MountPairs = new Dictionary<string, string>
        {
            { "STAND", "XA_STAND" }, { "READY", "XA_STAND" },   // 합체 대기 · 전투 대기 → XA_STAND (0x41831f · 0x4230b1)
            { "RUN", "XA_RUN" },                                 // 0x421de7
            { "JUMP1", "XA_JUMP1" }, { "JUMP2", "XA_JUMP2" }, { "FALL1", "XA_FALL1" }, { "FALL2", "XA_FALL2" },
            { "LANDING1", "XA_LANDING1" }, { "LANDING2", "XA_LANDING2" },
            { "BUMP", "XA_BUMP" }, { "BUMPFALL", "XA_BUMPFALL" }, { "BUMPLANDING", "XA_BUMPLANDING" },
            { "HI", "XA_HI" }, { "THANKS", "XA_THANKS" }, { "HAPPY", "XA_HAPPY" }, { "SORRY", "XA_SORRY" },
            { "CLIMBUP", "XA_CLIMBUP" }, { "CLIMBDOWN", "XA_CLIMBDOWN" }, { "HANG", "XA_HANG" }, { "HANG2JUMP", "XA_HANG2JUMP" },
            { "DEFENSE", "XA_DEFENSE" },
            { "ATKD_1", "XA_ATKD_1" }, { "ATKD_2", "XA_ATKD_1" }, { "ATKD_3", "XA_ATKD_1" }, { "ATKD_4", "XA_ATKD_1" },   // 원작: 피격 1~4 모두 XA_ATKD_1
            { "KO_1", "XA_KO_1" }, { "GROGGY", "XA_GROGGY" }, { "GETUP", "XA_GETUP" },
        };

        /// <summary>2차 중국판 탈것 glb 의 원작 철자 (이슈 #59 클립 표: 41001~44002)</summary>
        static readonly Dictionary<string, string[]> MountAliases = new Dictionary<string, string[]>
        {
            { "XA_CLIMBDOWN", new[] { "XA_CLTMBDOWN" } },
            { "XA_ATKD_1", new[] { "XA_ATKD1" } },
            { "XA_BUMPLANDING", new[] { "XA_BUMPLADING" } },
        };

        void SetMountPart(GameObject go, Animation anim)
        {
            _mountGo = go;
            _mountAnim = go != null ? anim : null;
            _mountSrc = null; _mountState = null; _mountActive = false;
            _mountPrevEnabled.Clear();
            if (go != null && anim == null && s_mountClipMissing.Add(go.name + "|Animation"))
                Debug.LogError($"[GhostX] 탑승 요괴병기 {go.name} 에 Animation 이 없음 → 탑승 중 탈것 동작을 틀 수 없음. 무기 모델 반입(glb 동작) 확인");
        }

        void NoteMountFade(float fade) { _mountFadeHint = fade; _mountFadeFrame = Time.frameCount; }

        /// <summary>캐릭터 클립 이름 → 짝 XA 이름 (없으면 null = 원작도 탈것 동작을 바꾸지 않음)</summary>
        static string MountPairOf(string charClip)
        {
            var head = charClip.ToUpperInvariant().Split('+')[0];
            int us = head.IndexOf('_');
            if (us == 6 && head[0] == 'C') head = head.Substring(7);   // c10004_ · c20004_ · c10000_ 세트 머리
            if (head.StartsWith("CA_X_", System.StringComparison.Ordinal)) head = head.Substring(5);
            else if (head.StartsWith("CA_", System.StringComparison.Ordinal)) head = head.Substring(3);
            else return null;
            if (MountPairs.TryGetValue(head, out var xa)) return xa;   // CA_X_STAND · CA_X_RUN · CA_ATKD_4(피격 4) 등 그대로 맞는 이름
            if (head.EndsWith("_4", System.StringComparison.Ordinal) && MountPairs.TryGetValue(head.Substring(0, head.Length - 2), out xa)) return xa;   // 탑승 _4 판 (JUMP1_4 · ATKD_1_4 · KO_1_4 …)
            return null;
        }

        AnimationState FindMountState(string xa)
        {
            AnimationState hit = null;
            foreach (AnimationState s in _mountAnim)
            {
                if (string.Equals(s.name, xa, System.StringComparison.OrdinalIgnoreCase)) return s;
                if (hit == null && s.name.EndsWith(xa, System.StringComparison.OrdinalIgnoreCase)) hit = s;
            }
            if (hit != null) return hit;
            if (MountAliases.TryGetValue(xa, out var al))
                foreach (var a in al)
                    foreach (AnimationState s in _mountAnim)
                        if (s.name.EndsWith(a, System.StringComparison.OrdinalIgnoreCase)) return s;
            return null;
        }

        void PlayMount(AnimationState src, string xa)
        {
            var st = FindMountState(xa);
            if (st == null)
            {
                if (s_mountClipMissing.Add((_mountGo != null ? _mountGo.name : "?") + "|" + xa))
                    Debug.LogError($"[GhostX] 탑승 요괴병기 {(_mountGo != null ? _mountGo.name : "?")} 에 원작 탈것 동작 {xa} 클립이 없음 (캐릭터 {src.name}) → 탈것은 앞 동작 그대로. 무기 glb 동작 확인");
                return;
            }
            _mountLoop = src.wrapMode == WrapMode.Loop;
            st.wrapMode = _mountLoop ? WrapMode.Loop : WrapMode.ClampForever;   // 한 번 동작은 끝 자세 유지 (Once 는 끝에서 첫 프레임으로 돌아감 — 12-02 용아 규칙과 같음)
            st.speed = _mountLoop ? src.speed : 1f;
            // 반복 동작은 캐릭터와 같은 위상(달리기 CA_X_RUN 0.67 ↔ XA_RUN 0.67), 한 번 동작은 처음부터
            st.time = _mountLoop && src.length > 0f ? Mathf.Repeat(src.time / src.length, 1f) * st.length : 0f;
            float fade = _mountFadeFrame == Time.frameCount && _mountFadeHint >= 0f ? _mountFadeHint : MountDefaultFade;
            if (fade > 0f && _mountAnim.isPlaying) _mountAnim.CrossFade(st.name, fade, PlayMode.StopAll);
            else { _mountAnim.Stop(); _mountAnim.Play(st.name); }
            _mountState = st;
        }

        /// <summary>LateUpdate: 탑승 합체 중이면 캐릭터가 새로 튼 동작의 짝 XA 를 탈것에</summary>
        void SyncMountLate()
        {
            bool active = Kind == EntityKind.Player && Mounted && !_dead && _anim != null && _mountAnim != null && _mountGo != null;
            if (!active)
            {
                if (_mountActive) { _mountActive = false; _mountSrc = null; _mountState = null; _mountPrevEnabled.Clear(); }
                return;
            }
            bool justOn = !_mountActive;
            _mountActive = true;

            _mountNowEnabled.Clear();
            AnimationState pick = null, pickAny = null, heaviest = null, srcState = null;
            foreach (AnimationState s in _anim)
            {
                if (!s.enabled) continue;
                _mountNowEnabled.Add(s.name);
                if (s.name == _mountSrc) srcState = s;
                if (heaviest == null || s.weight > heaviest.weight) heaviest = s;
                if (justOn || _mountPrevEnabled.Contains(s.name)) continue;
                // 이번 프레임에 새로 시작한 동작 — 여러 개면 짝 XA 가 있는 것 먼저
                if (pick == null && MountPairOf(s.name) != null) pick = s;
                if (pickAny == null) pickAny = s;
            }
            pick ??= pickAny;
            // 같은 동작을 다시 처음부터 튼 경우 (착지 · 피격 연속 등 — AnimClipPicker.Play 가 Stop 뒤 time 0)
            if (pick == null && srcState != null && srcState.time + 1e-4f < _mountSrcTime) pick = srcState;
            // 처음 켜짐(연출 없는 합체 · 남이 처음 보임) 또는 따라가던 동작이 꺼짐 → 지금 가장 센 동작
            if (pick == null && (justOn || srcState == null)) pick = heaviest;

            if (pick != null)
            {
                _mountSrc = pick.name;
                var xa = MountPairOf(pick.name);
                _mountSrcPaired = xa != null;
                if (xa != null) PlayMount(pick, xa);   // 짝이 없는 동작(공격 · 스킬 · 합체/해제 · 사망)은 원작처럼 탈것 그대로
                srcState = pick;
            }
            _mountSrcTime = srcState != null ? srcState.time : 0f;

            // 반복 동작 속도 = 캐릭터 (MOVE360 느린 달리기 · 사다리 멈춤)
            if (_mountLoop && _mountSrcPaired && _mountState != null && srcState != null) _mountState.speed = srcState.speed;

            _mountPrevEnabled.Clear();
            foreach (var n in _mountNowEnabled) _mountPrevEnabled.Add(n);
        }
    }
}
