using System.Collections.Generic;
using GhostX.Client.View.Fx;
using GhostX.Shared.Net;
using UnityEngine;

namespace GhostX.Client.View
{
    /// <summary>
    /// GitHub #23 · 게시판 #61 (2026-12-02): 요괴병기 형태 전환 — 이도 「이도류합체/해제」(210000000, 활 형태) · 대검 「건슬링거」(310000000, 총 형태).
    /// 원작 근거 (중국판 hmzy.exe, 같은 엔진 — 01.Rebuild/03.원작_동작_분석/02-요괴병기_동작.md §형태 전환):
    ///  - 형태 전환 함수 0x433240: 이도 = 캐릭터 CA_X_2_COMBINE / CA_X_2_SEPARATE(보간 0.25, 상태 0x1d 잠금) + 무기 XA_COMBINE(합체 · 분리 둘 다) + 소리 ask_2_0_1 / ask_2_0_0,
    ///    대검 = CA_X_B_COMBINE / CA_X_B_SEPARATE + 무기 XA_B_COMBINE / XA_B_SEPARATE + ask_3_0_1 / ask_3_0_0 (음량 1.0)
    ///  - sap 이벤트 comb (0x41d846): 이도는 xb 부품을 "Bip01 R Finger1" 에 다시 붙임(0x4fa3b0 — 요괴병기별 pos · scale 표), 「Bip01 R Hand」 에 awt 이펙트, 형태 켬
    ///    sepr (0x41d995): xb 를 원래 부착(armsinfo, "Bip01 L Finger1")으로 되돌림(0x4faa50), R Hand · L Hand 에 dis_awt, 형태 끔
    ///  - 형태 중 동작 (0x4181a0): CA_X_STAND · CA_X_ATK_n · 달리기 · 전투 대기 → CA_X_2_* / CA_X_B_*, 이도 점프 공격 → CA_X_2_JATK_n, 대검 총 형태는 점프 공격 없음(0x427d7d)
    /// 쓸 수 있는 스킬 규칙은 Shared WeaponFormRules (서버와 같음). 형태는 서버가 정하고 S2C_SkillCast(TargetId = Cast* / Sync*)로 알림.
    /// </summary>
    public sealed partial class CharacterView
    {
        /// <summary>지금 형태 전환 상태 (이도 활 · 대검 총). 원작 요괴병기 상태 +0x1e73 = 3 · 5 (comb 이벤트에서 켜고 sepr 에서 끔)</summary>
        public bool InWeaponForm { get; private set; }

        /// <summary>대검 총 형태 = 점프 공격 없음 (원작 0x427d7d, 서버도 InAir 거절)</summary>
        public bool FormNoJumpAttack => InWeaponForm && WeaponFamily == 3;

        /// <summary>형태 전환 동작 보간 (원작 0x433240 → 0x4181a0 보간 인자 0.25 — 확인)</summary>
        const float FormChangeFade = 0.25f;
        const string FormAttachBone = "Bip01 R Finger1";

        int _formPending = -1;           // comb(1) · sepr(0) 이벤트를 기다리는 중
        float _formEventAt = -1f, _formRestAt = -1f;
        readonly Dictionary<AnimKind, List<string>> _picksForm = new Dictionary<AnimKind, List<string>>();
        static readonly HashSet<string> s_formWarned = new HashSet<string>();

        /// <summary>
        /// comb · sepr 이벤트 시각 = 클립 길이 비율 (한국판 sap — 남 · 여 같은 비율로 봄. 남 기준 초:
        /// CA_X_2_COMBINE 0.834 / 1.367 · CA_X_2_SEPARATE 1.033 / 2.033(여 2.067) · CA_X_B_COMBINE 0.333 / 1.533 · CA_X_B_SEPARATE 0.167 / 0.700)
        /// </summary>
        static float FormEventRatio(int family, bool on) =>
            family == 2 ? (on ? 0.834f / 1.367f : 1.033f / 2.033f) : (on ? 0.333f / 1.533f : 0.167f / 0.700f);

        /// <summary>
        /// 이도 합체 때 xb 다시 붙이기 (원작 0x4fa3b0, 키 = 원작 부착 번호 arm_assets attach_id). pos = Unity 축(원작 (x,y,z) → (−x,y,−z)), scale null = 크기 그대로.
        /// 20007 · 20011(스킬 없음) · 20021 · 20049 · 20050 · 20052 · 20059 · 20068(중국판 부착 번호)도 원작 표 그대로 둠
        /// </summary>
        static readonly Dictionary<int, (Vector3 pos, Vector3? scale)> DualCombineAttach = new Dictionary<int, (Vector3, Vector3?)>
        {
            { 20001, (new Vector3(-0.02f, 0f, 0f), new Vector3(0.5f, 1.5f, 0.5f)) },
            { 20002, (new Vector3(-0.02f, 0f, 0f), new Vector3(0.5f, 1.5f, 0.5f)) },
            { 20003, (Vector3.zero, new Vector3(0.5f, 1.0f, 0.5f)) },
            { 20021, (Vector3.zero, new Vector3(0.5f, 1.0f, 0.5f)) },
            { 20005, (new Vector3(-0.02f, 0.02f, -0.02f), new Vector3(1.0f, 1.2f, 1.0f)) },
            { 20007, (new Vector3(-0.02f, 0.02f, -0.02f), null) },
            { 20009, (new Vector3(-0.02f, 0.02f, -0.02f), null) },
            { 20011, (new Vector3(-0.02f, 0.02f, -0.02f), null) },
            { 20010, (new Vector3(-0.05f, 0.08f, -0.03f), null) },
            { 20068, (new Vector3(-0.05f, 0.08f, -0.03f), null) },
            { 20049, (new Vector3(-0.05f, 0.08f, -0.03f), null) },
            { 20050, (new Vector3(-0.05f, 0.08f, -0.03f), null) },
            { 20059, (new Vector3(-0.05f, 0.08f, -0.03f), null) },
            { 20012, (new Vector3(-0.03f, -0.05f, -0.03f), null) },
            { 20014, (new Vector3(-0.01f, 0f, -0.02f), null) },
            { 20052, (Vector3.zero, null) },
        };

        /// <summary>
        /// 형태 전환 동작 (내 V 키 — 서버 확인 전에 먼저, 남은 S2C_SkillCast CastOn/CastOff). on = 형태로 바꿈.
        /// 돌려줌 = 동작 길이(초, 그 동안 이동 · 공격 · 스킬 잠금 — IsTransforming). 클립이 없으면 Error 후 동작 없이 바로 바꿈
        /// </summary>
        public float PlayWeaponFormChange(bool on)
        {
            if (Kind != EntityKind.Player || _dead || _anim == null) return 0f;
            int fam = WeaponFamily;
            if (!Armed || (fam != 2 && fam != 3))
            {
                Debug.LogError($"[GhostX] 형태 전환: {DisplayName} 합체 상태 {Armed} · 계열 {fam} 에서는 형태 전환이 없음 (이도 2 · 대검 3 합체 중만) — 무시");
                return 0f;
            }
            string clip = fam == 2 ? (on ? "2_COMBINE" : "2_SEPARATE") : (on ? "B_COMBINE" : "B_SEPARATE");
            var picks = AnimClipPicker.PickSkill(_anim, clip, fam);
            if (picks.Count == 0)
            {
                if (s_formWarned.Add("clip|" + clip + "|" + IsFemaleSet))
                    Debug.LogError($"[GhostX] 형태 전환 동작 CA_X_{clip} 이 캐릭터 모델({(IsFemaleSet ? "여" : "남")} c{(IsFemaleSet ? 2 : 1)}000{fam})에 없음 → 동작 없이 형태만 바꿈 (캐릭터 glb 반입 확인)");
                SetWeaponFormInstant(on);
                return 0f;
            }
            EndAttack();
            _combatReady = false;
            _hitQueued = false;
            _comboStep = 0; _airStep = 0;
            float len = AnimClipPicker.Play(_anim, picks, AnimKind.Summon, FormChangeFade);   // Summon = 한 번 재생(ClampForever) · 속도 1
            _oneShotLeft = len > 0f ? len : 0f;
            _armLockUntil = Time.time + _oneShotLeft;   // 원작 상태 0x1d — 합체 · 해제와 같은 잠금 · 슈퍼아머
            PlayFormWeaponClip(fam, on, endPose: false);
            GhostX.Client.Audio.GxAudio.Play($"ask_{fam}_0_{(on ? 1 : 0)}", 1f, transform.position);
            _formPending = on ? 1 : 0;
            _formEventAt = Time.time + _oneShotLeft * FormEventRatio(fam, on);
            _formRestAt = on ? -1f : Time.time + _oneShotLeft;   // 분리 끝 = 무기 쉬는 자세 XA_STAND (원작 합체 상태 0x432124)
            return _oneShotLeft;
        }

        /// <summary>
        /// 동작 없이 형태 맞추기 — 맵 도착 · 남이 처음 보일 때(서버 Sync*), 서버가 형태 전환을 거절했을 때 되돌리기.
        /// 원작도 맵을 옮기면 요괴병기 상태(형태)를 서버 값으로 다시 그림 (0x432090 갈래 3 · 5)
        /// </summary>
        public void SetWeaponFormInstant(bool on)
        {
            if (Kind != EntityKind.Player) return;
            _formEventAt = -1f; _formPending = -1; _formRestAt = -1f;
            int fam = WeaponFamily;
            if (on && (!Armed || (fam != 2 && fam != 3)))
            {
                Debug.LogError($"[GhostX] 형태 맞추기: {DisplayName} 합체 상태 {Armed} · 계열 {fam} 인데 서버가 형태 켬을 보냄 — 형태 없이 둠 (합체 · 장착 알림 순서 확인)");
                return;
            }
            if (InWeaponForm != on) ApplyFormEvent(on, fx: false);
            if (on) PlayFormWeaponClip(fam, true, endPose: true);   // 형태 중 무기 = 합체 동작 끝 자세 (원작 형태 중 무기 동작은 미확인 — 추정)
            else if (Armed) PoseWeaponRest();
            if (!_dead && !IsJumping && _oneShotLeft <= 0f) PlayK(_loopKind);
        }

        /// <summary>합체 · 해제 · 무기 교체 — 형태 끝 (원작 합체 = 상태 1 에서 시작). restoreAttach = xb 를 원래 부착으로</summary>
        void ResetWeaponForm(bool restoreAttach)
        {
            _formEventAt = -1f; _formPending = -1; _formRestAt = -1f;
            if (!InWeaponForm) return;
            InWeaponForm = false;
            _comboStep = 0; _airStep = 0;
            if (restoreAttach && WeaponFamily == 2) AttachDualForm(false);
        }

        void UpdateWeaponForm()
        {
            if (_formEventAt >= 0f && Time.time >= _formEventAt)
            {
                _formEventAt = -1f;
                bool on = _formPending == 1;
                _formPending = -1;
                if (Armed && !_dead) ApplyFormEvent(on, fx: true);
            }
            if (_formRestAt >= 0f && Time.time >= _formRestAt)
            {
                _formRestAt = -1f;
                if (Armed && !InWeaponForm && !_dead) PoseWeaponRest();
            }
        }

        /// <summary>comb · sepr 이벤트 (원작 0x41d846 · 0x41d995)</summary>
        void ApplyFormEvent(bool on, bool fx)
        {
            InWeaponForm = on;
            _comboStep = 0; _airStep = 0;
            if (WeaponFamily == 2) AttachDualForm(on);
            if (!fx) return;
            if (on) FormFx("awt", "Bip01 R Hand");
            else { FormFx("dis_awt", "Bip01 R Hand"); FormFx("dis_awt", "Bip01 L Hand"); }
        }

        void FormFx(string pps, string bone)
        {
            var b = FindBone(bone);
            if (b == null)
            {
                if (s_formWarned.Add("bone|" + bone)) Debug.LogError($"[GhostX] 형태 전환 이펙트 {pps}: 캐릭터 뼈 '{bone}' 없음 → 이펙트 안 냄");
                return;
            }
            OriginalFx.Play(pps, b);   // 반입 안 됐으면 OriginalFx 가 Error (에디터 OriginalFxImporter Roots — awt · dis_awt)
        }

        /// <summary>
        /// 무기 동작 — 이도 XA_COMBINE(합체 · 분리 둘 다), 대검 XA_B_COMBINE / XA_B_SEPARATE (원작 0x433240).
        /// 원작에도 그 클립이 없는 무기(예 xa20003 켈베로스 — XA_COMBINE 없음)는 원작도 무기 동작 없음 → 안내 로그 한 번
        /// </summary>
        void PlayFormWeaponClip(int fam, bool on, bool endPose)
        {
            string wa = fam == 2 ? "XA_COMBINE" : on ? "XA_B_COMBINE" : "XA_B_SEPARATE";
            foreach (var w in _weaponParts)
            {
                if (w == null) continue;
                var a = w.GetComponentInChildren<Animation>(true);
                if (a == null || a.GetClipCount() == 0) continue;   // 동작 없는 부품 (xb · xc 대부분 — 원작도 sap 없음)
                float len = PlayNamed(a, wa, WrapMode.ClampForever);
                if (len <= 0f)
                {
                    if (s_formWarned.Add("wclip|" + w.name + "|" + wa)) Debug.Log($"[GhostX] 형태 전환: 무기 {w.name} 에 {wa} 동작이 없음 — 원작 무기 glb 에도 없음, 무기 동작 없이 진행");
                    continue;
                }
                if (endPose)
                    foreach (AnimationState s in a)
                        if (s.enabled && s.name.EndsWith(wa, System.StringComparison.OrdinalIgnoreCase)) s.time = s.length;
            }
        }

        /// <summary>이도 xb 부품: 형태 = 「Bip01 R Finger1」 에 원작 합체 표 값, 보통 = armsinfo 원래 부착 (원작 0x4fa3b0 · 0x4faa50)</summary>
        void AttachDualForm(bool on)
        {
            var entry = ArmAssets.Get(WeaponItemId);
            if (entry == null || string.IsNullOrEmpty(entry.Xb)) return;   // xb 없는 이도 = 다시 붙일 것 없음 (원작도 같음)
            string key = entry.ModelKey(entry.Xb);
            WeaponLook.Part part = null;
            foreach (var p in WeaponLook.For(WeaponItemId)) if (p.Model == key) { part = p; break; }
            GameObject go = null;
            foreach (var w in _weaponParts) if (w != null && w.name == "Weapon " + key) { go = w; break; }
            if (part == null || go == null) return;   // 모델 · 부착 표 없음 Error 는 SetWeapon 이 이미 냄
            var model = transform.Find("Model");
            if (model == null) return;
            if (on)
            {
                int attachId = entry.AttachId > 0 ? entry.AttachId : entry.OrigId;
                if (!DualCombineAttach.TryGetValue(attachId, out var t))
                {
                    if (s_formWarned.Add("attach|" + attachId))
                        Debug.LogError($"[GhostX] 형태 전환: 요괴병기 {WeaponItemId}(부착 번호 {entry.AttachSrc} {attachId}) 이 원작 이도 합체 부착 표(0x4fa3b0)에 없음 → 두 번째 무기를 다시 붙이지 않음");
                    return;
                }
                var bone = FindDeep(model, FormAttachBone);
                if (bone == null) { Debug.LogError($"[GhostX] 형태 전환: 캐릭터 뼈 '{FormAttachBone}' 없음 ({DisplayName}) → 두 번째 무기를 다시 붙이지 않음"); return; }
                go.transform.SetParent(bone, false);
                go.transform.localPosition = t.pos;
                go.transform.localRotation = Quaternion.identity;
                go.transform.localScale = t.scale ?? part.Scale;
            }
            else
            {
                var bone = string.IsNullOrEmpty(part.Bone) ? model : FindDeep(model, part.Bone);
                if (bone == null) return;
                go.transform.SetParent(bone, false);
                go.transform.localPosition = part.Pos;
                go.transform.localRotation = Quaternion.identity;
                go.transform.localScale = part.Scale;
            }
            if (_weaponBaseScale.ContainsKey(go)) _weaponBaseScale[go] = go.transform.localScale;   // 합체 자라남(ResetWeaponGrow)이 예전 크기로 되돌리지 않게
        }

        /// <summary>형태 중 동작 바꾸기 (원작 0x4181a0). 형태가 아니거나 바꿀 동작이 아니면 null</summary>
        List<string> FormPicks(AnimKind k)
        {
            if (!InWeaponForm || Kind != EntityKind.Player || !Armed || _anim == null) return null;
            int fam = WeaponFamily;
            string f = fam == 2 ? "2" : fam == 3 ? "B" : null;
            if (f == null) return null;
            string s;
            switch (k)
            {
                case AnimKind.ArmedIdle:  s = "STAND"; break;
                case AnimKind.ArmedRun:   s = "RUN"; break;
                case AnimKind.ArmedReady: s = "READY"; break;
                case AnimKind.Attack:     s = "ATK_1"; break;
                case AnimKind.Combo2:     s = "ATK_2"; break;
                case AnimKind.Combo3:     s = "ATK_3"; break;
                case AnimKind.Combo4:     s = "ATK_4"; break;
                case AnimKind.Combo5:     s = "ATK_5"; break;
                case AnimKind.JumpAttack: s = fam == 2 ? "JATK_1" : null; break;
                case AnimKind.JumpCombo2: s = fam == 2 ? "JATK_2" : null; break;
                default:                  s = null; break;
            }
            if (s == null) return null;
            if (!_picksForm.TryGetValue(k, out var l))
            {
                l = AnimClipPicker.PickSkill(_anim, f + "_" + s, fam);
                if (l.Count == 0)
                {
                    Debug.LogError($"[GhostX] 형태 동작 CA_X_{f}_{s} 이 캐릭터 모델({DisplayName})에 없음 → 보통 동작으로 보임 (캐릭터 glb 반입 확인)");
                    l = null;
                }
                _picksForm[k] = l;
            }
            return l;
        }
    }
}
