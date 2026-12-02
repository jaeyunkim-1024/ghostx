using System.Collections.Generic;
using GhostX.Client.Audio;
using UnityEngine;

namespace GhostX.Client.View.Fx
{
    /// <summary>
    /// 원작 타격 연출 (FIX-4). 근거 전부: 01.Rebuild/03.원작_동작_분석/13-타격_연출_영상분석.md
    /// (중국판 hmzy.exe — 한국판 exe 는 보호돼 정적 분석 불가, 같은 엔진 / 영상 kFnlcPcfxOk 로 대조).
    ///
    ///  - 기본 공격 휘두름: 동작 시작과 함께 atk_&lt;계열&gt;_&lt;n&gt;_sl (점프 공격 n = 30+타) 을 캐릭터에 붙여 재생.
    ///    베기 궤적이 나오는 시각은 이펙트 안의 키 시각(0.16초 등 = sap atk)에 이미 들어 있음 (exe 0x427c00 → 0x429df0)
    ///  - 몬스터가 맞음: 데미지를 받은 그 순간 (exe 0x527960)
    ///      내가 친 치명타 → critical (몸 기준 +1.5m), 그 밖 → atkd_5_4 (exe 0x528290 종류 1·10)
    ///      피격음 m_atkd_&lt;재질 1~4&gt; (반반 확률로 +10), 내가 친 것이면 2D, 남이 친 것이면 3D (exe 0x52bad0, 표 0x530cf3)
    ///  - 몬스터 사망: 사망 동작(MA_DIE/MA_KO)이 끝나는 순간 mob_die 를 Bip01 위치에 재생하고 사라짐 (exe 0x523427·0x528790)
    ///  - 내 캐릭터가 맞음: 카메라 흔들림 0.16초 (exe 0x429702 → 0x667ff0). 이펙트는 없음 (exe 에 피격 이펙트 호출 없음)
    ///  - (2026-11-26 영상 xcsyicgiPtw) 몬스터 몸 붉은 번쩍임 0.25초(HitFlash) · 히트 이펙트는 깊이 무시(몸에 가려 안 보이던 원인)
    /// 그리는 품질(셰이더·텍스처)은 OriginalFx/SkillFx 와 같은 프로젝트 렌더 기준.
    /// </summary>
    public static class HitFx
    {
        // ------------------------------------------------------------------ 휘두름

        /// <summary>
        /// 기본 공격 n타 휘두름 이펙트. air = 점프 공격 (원작 exe 는 점프 타 번호 10+n 에 상태 값 +20 을 더해 30+n.
        /// 한국판 파일 atk_1_31~33 · 2_31~32 · 3_31~32 · 5_31~33 이 계열별 점프 타수와 정확히 같음 — 확인: 파일 목록)
        /// </summary>
        public static void Swing(CharacterView v, int step, bool air)
        {
            if (v == null || step <= 0) return;
            int fam = v.WeaponFamily;
            if (fam <= 0 || fam == 4) return;   // 맨손·탑승: 원작 파일 없음 (atk_4_* 없음)
            // #23 형태 전환 중(이도 활 · 대검 총): 원작 0x429df0 이 타 번호 +10 → 땅 atk_2_11~13 · atk_3_11~15, 이도 형태 점프 = 상태 0x14 +20 더해 atk_2_51~52 (확인: 한국판 파일).
            // 대검은 버프 0x13(19001~19003)이면 +100/200/300 을 더 더하지만 리메이크에 그 버프가 없어 기본 이펙트
            int no = v.InWeaponForm ? (air ? 50 + step : 10 + step) : (air ? 30 + step : step);
            var name = $"atk_{fam}_{no}_sl";
            if (!s_swingFiles.Contains(name)) return;   // 원작에도 이 타의 휘두름 이펙트가 없음 (예: 세검 점프 4타) → 원작도 안 보임
            if (OriginalFx.LoadActor(name) == null)
            {
                if (s_missing.Add(name)) Debug.LogError($"[GhostX] 기본 공격 휘두름 이펙트 {name} 없음 (반입 안 됨) → 메뉴 GhostX/Client/원작 타격 이펙트 반입");
                return;
            }
            ScaleTrail(SkillFx.Play(name, v.transform), v);
        }

        /// <summary>
        /// 궤적 배율 (사용자 결정 12-01 "기본 공격 및 스킬 궤적 = 좀 키워", 룩뎁 프로필 effects.trailFxScale 기본 1.3 · 원작 재현 1).
        /// 기본 공격 휘두름(Swing — 땅 · 점프 타, 5계열 × 남녀, 나 · 남)과 대쉬 공격 궤적 atk_1_21_sl(CharacterView.StartDashAttack)이 부름.
        /// 플레이어만 (몬스터 공격 이펙트 m_atk_* 는 원작 크기). 캐릭터 중심(루트 x·z, 골반 높이) 기준으로 바깥으로 비례해 커짐 — OriginalFx.ScaleAroundCaster.
        /// 그림 크기만 바꿈: 타격 판정 · 데미지 · 타격 시각은 서버 · 원작 sap 그대로
        /// </summary>
        public static void ScaleTrail(OriginalFx fx, CharacterView v)
        {
            if (fx == null || v == null || v.Kind != GhostX.Shared.Net.EntityKind.Player) return;
            float k = OriginalFx.TrailSizeScale;
            if (Mathf.Approximately(k, 1f)) return;
            float h = v.TrailPivotHeight();
            if (h < 0f)
            {
                h = TrailPivotFallback;
                if (s_missing.Add("trailpivot|" + v.DisplayName))
                    Debug.LogError($"[GhostX] 궤적 배율 중심: {v.DisplayName} 모델에서 골반 뼈(Bip01)를 못 찾음 → 원작 세검 대기 골반 높이 {TrailPivotFallback}m 를 중심으로 키움 (모델 반입 확인)");
            }
            fx.ScaleAroundCaster(k, h);
        }

        /// <summary>골반 뼈를 못 찾을 때 중심 높이 = 원작 세검 대기 자세 골반(Bip01) 높이 0.80m (CharacterView 공중 공격 주석 — glb 확인)</summary>
        const float TrailPivotFallback = 0.8f;

        /// <summary>한국판 raw/effect 에 있는 기본 공격 휘두름 이펙트 (HitFxImporter 가 반입하는 목록과 같음)</summary>
        static readonly HashSet<string> s_swingFiles = new HashSet<string>
        {
            "atk_1_0_sl", "atk_1_1_sl", "atk_1_2_sl", "atk_1_3_sl", "atk_1_4_sl", "atk_1_21_sl", "atk_1_31_sl", "atk_1_32_sl", "atk_1_33_sl",
            "atk_2_0_sl", "atk_2_1_sl", "atk_2_2_sl", "atk_2_3_sl", "atk_2_4_sl", "atk_2_11_sl", "atk_2_12_sl", "atk_2_13_sl",
            "atk_2_31_sl", "atk_2_32_sl", "atk_2_43_sl", "atk_2_51_sl", "atk_2_52_sl",
            "atk_3_1_sl", "atk_3_2_sl", "atk_3_3_sl", "atk_3_11_sl", "atk_3_12_sl", "atk_3_13_sl", "atk_3_14_sl", "atk_3_15_sl", "atk_3_31_sl", "atk_3_32_sl",
            "atk_5_0_sl", "atk_5_1_sl", "atk_5_2_sl", "atk_5_3_sl", "atk_5_4_sl", "atk_5_31_sl", "atk_5_32_sl", "atk_5_33_sl",
        };

        /// <summary>반입 목록 (에디터 HitFxImporter 와 공유)</summary>
        public static IEnumerable<string> ImportNames()
        {
            foreach (var s in s_swingFiles) yield return s;
            yield return HitNormal;
            yield return HitCritical;
            yield return MobDie;
        }

        public const string HitNormal = "atkd_5_4", HitCritical = "critical", MobDie = "mob_die";

        // ------------------------------------------------------------------ 몬스터 피격

        /// <summary>
        /// QA-55: 타격 예측으로 보통 히트 연출을 이미 낸 뒤 서버가 내 치명타라고 알려 오면 치명 섬광만 더함 (번쩍임 · 피격음은 반복하지 않음).
        /// 원작 critical 은 위치 + (0, 1.5, 0) (exe 0x528290 종류 10), 모델 0x73 은 히트 이펙트 없음 (0x5282df)
        /// </summary>
        public static void CritBurst(Transform mon, int model)
        {
            if (mon == null || model == 0x73) return;
            var fx = OriginalFx.Play(HitCritical, mon, new Vector3(0f, 1.5f, 0f));
            if (fx == null)
            {
                if (s_missing.Add(HitCritical)) Debug.LogError($"[GhostX] 몬스터 히트 이펙트 {HitCritical} 재생 실패 (반입 안 됨) → 메뉴 GhostX/Client/원작 타격 이펙트 반입");
                return;
            }
            fx.OnTop = true;   // MonsterHit 의 치명 섬광과 같게 (몸에 가리지 않게)
            fx.SizeScale = OriginalFx.HitSizeScale;   // 사용자 결정(12-01, 피드백 #34): 타격 이펙트 조금 크게 (룩뎁 프로필 effects.hitFxScale)
        }

        /// <summary>
        /// 몬스터가 맞은 순간 (죽는 타도 같음 — exe 는 처치 타에도 같은 이펙트·피격음). myCrit = 내가 친 치명타
        /// (원작: 남의 치명타는 보통 히트로 보임), mine = 내가 친 타격, model = 원작 몬스터 모델 번호
        /// </summary>
        public static void MonsterHit(Transform mon, bool myCrit, bool mine, int model)
        {
            if (mon == null) return;
            // 이펙트: pps 키 오프셋(atkd_5_4 는 y +1m)은 OriginalFx 가 적용. critical 은 exe 가 위치에 (0, 1.5, 0) 을 더함
            // exe 0x5282df: 몬스터 모델 0x73(115) 은 히트 이펙트를 내지 않음
            if (model != 0x73)
            {
                var name = myCrit ? HitCritical : HitNormal;
                var fx = myCrit ? OriginalFx.Play(HitCritical, mon, new Vector3(0f, 1.5f, 0f)) : OriginalFx.Play(HitNormal, mon);
                if (fx == null)
                {
                    if (s_missing.Add(name)) Debug.LogError($"[GhostX] 몬스터 히트 이펙트 {name} 재생 실패 (반입 안 됨) → 메뉴 GhostX/Client/원작 타격 이펙트 반입");
                }
                else
                {
                    // 2026-11-26 원인 수정: 이 이펙트는 몸 가운데(y+1m)에서 터지는 판이라 깊이 검사를 하면 몬스터 몸에 거의 다 가려져
                    // 화면에 안 보였음. 원작 영상 xcsyicgiPtw 3:10.800~3:10.900 은 별 섬광이 몸 위에 그대로 보임 → 깊이 무시
                    fx.OnTop = true;
                    // 사용자 결정(12-01, 피드백 #34 "딜 들어가는 이펙트 조금 키워서"): 원작 크기 × 타격 이펙트 배율 (룩뎁 프로필 effects.hitFxScale, 기본 1.3).
                    // 기본 공격 · 스킬 · 대쉬 공격 타격 모두 이 함수(또는 CritBurst)를 지나므로 5계열 × 남녀 전부 같음. 위치(y+1m · +1.5m)는 원작 그대로
                    fx.SizeScale = OriginalFx.HitSizeScale;
                    if (!s_firstLogged) { s_firstLogged = true; fx.gameObject.AddComponent<FirstHitLog>(); }
                }
            }
            // 몸 붉은 번쩍임 0.25초 (exe 0x522c30 타이머 + 영상 색) — HitFlash
            HitFlash.Play(mon);
            HitSound(mon.position, mine, model);
        }

        /// <summary>
        /// 캐릭터(나·남 모두)가 치명타를 맞음 → critical 을 몸 +1.5m 에 (보라·파랑 빛줄기 + 노랑 별 폭발).
        /// 확인: 중국판 hmzy.exe 캐릭터 피격 0x429600 → 0x429c3b~0x429ca9: 맞은 종류(+0x3a) 가 2(치명)·4·0xf 이면 공격자와 무관하게 "critical" (0, 1.5, 0).
        /// 영상 xcsyicgiPtw 3:09.633 · 3:11.967 빨간 숫자 34 와 같은 프레임의 보라·노랑 폭발이 이것 (critical_2 = critical01 파랑 빛줄기, critical_3 = atkd_6 노랑 별)
        /// 리메이크 서버는 4·0xf 종류가 없어 치명(Crit)만
        /// </summary>
        public static void CharacterCrit(Transform ch)
        {
            if (ch == null) return;
            var fx = OriginalFx.Play(HitCritical, ch, new Vector3(0f, 1.5f, 0f));
            if (fx == null) { if (s_missing.Add(HitCritical)) Debug.LogError($"[GhostX] 캐릭터 치명 피격 이펙트 {HitCritical} 재생 실패 (반입 안 됨) → 메뉴 GhostX/Client/원작 타격 이펙트 반입"); return; }
            fx.OnTop = true;   // 몸 가운데에서 터짐 — 몬스터 히트와 같은 이유로 몸에 가리지 않게
        }

        /// <summary>
        /// 몬스터 공격 이펙트: MA_ATK_n 동작 시작과 함께 m_atk_&lt;모델&gt;_&lt;n&gt; 을 몬스터 발(Bip01 Footsteps)에 붙여 몬스터 방향으로.
        /// 확인: 중국판 exe 몬스터 공격 0x5272e0("MA_ATK_%d") → 0x52739b → 0x528290 종류 0 → 0x528932 sprintf("m_atk_%d_%d", 모델, n),
        /// 위치 = 모델 번호 분기 0x52898d: 리메이크 몬스터 7·8·26·60 은 모두 "Bip01 Footsteps" 기준(0x528af1). 파일이 없는 몬스터는 원작도 안 보임
        /// </summary>
        public static void MonsterAttack(Transform mon, int model, int n)
        {
            if (mon == null || model <= 0 || n <= 0) return;
            var name = $"m_atk_{model}_{n}";
            if (!s_mobAtkKnown.TryGetValue(name, out var have))
            {
                var ta = Resources.Load<TextAsset>("GhostXFx/" + name + ".pps");
                have = ta != null;
                s_mobAtkKnown[name] = have;
                // 반입 목록(GhostXFx/m_atk_list)에 있는데 파일이 없으면 반입 실패 → Error. 목록에도 없으면 원작에 없는 것(무음·무이펙트 그대로)
                if (!have && MobAtkListed(name)) Debug.LogError($"[GhostX] 몬스터 공격 이펙트 {name} 반입 안 됨 → 메뉴 GhostX/Client/원작 타격 이펙트 반입");
            }
            if (!have) return;
            SkillFx.Play(name, mon);
        }

        static readonly Dictionary<string, bool> s_mobAtkKnown = new Dictionary<string, bool>();
        static HashSet<string> s_mobAtkList;

        static bool MobAtkListed(string name)
        {
            if (s_mobAtkList == null)
            {
                s_mobAtkList = new HashSet<string>();
                var ta = Resources.Load<TextAsset>("GhostXFx/m_atk_list");
                if (ta != null) foreach (var l in ta.text.Split('\n')) { var t = l.Trim(); if (t.Length > 0) s_mobAtkList.Add(t); }
                else Debug.LogError("[GhostX] 몬스터 공격 이펙트 목록(Resources/GhostXFx/m_atk_list) 없음 → 메뉴 GhostX/Client/원작 타격 이펙트 반입");
            }
            return s_mobAtkList.Contains(name);
        }

        static readonly HashSet<string> s_missing = new HashSet<string>();
        static bool s_firstLogged;

        /// <summary>첫 타격 때 한 번만: 실제로 입자가 만들어졌는지 Console 에 남김 (사용자가 Unity 에서 확인할 수 있게)</summary>
        sealed class FirstHitLog : MonoBehaviour
        {
            float _t;
            void Update()
            {
                _t += Time.deltaTime;
                if (_t < 0.2f) return;
                var fx = GetComponent<OriginalFx>();
                int n = fx != null ? fx.SpawnCount : 0;
                if (n > 0) Debug.Log($"[GhostX] 타격 연출 확인: 첫 히트 이펙트 입자 {n}개 생성 (몸에 가리지 않게 그림) · 몸 붉은 번쩍임 {HitFlash.Seconds}초");
                else Debug.LogError("[GhostX] 타격 연출: 첫 히트 이펙트가 입자를 하나도 만들지 못함 → 원작 이펙트 그림·스크립트 반입 확인 (메뉴 GhostX/Client/원작 타격 이펙트 반입)");
                Destroy(this);
            }
        }

        /// <summary>원작 몬스터 피격음 (exe 0x52bad0, 맞을 때·죽을 때 같은 규칙)</summary>
        static void HitSound(Vector3 at, bool mine, int model)
        {
            int cls = HitSoundClass(model);
            if (Random.value < 0.5f) cls += 10;   // exe: rand() 홀수면 +10 (m_atkd_11~14)
            Emit($"m_atkd_{cls}", mine, at);
            // 모델별로 하나 더 (exe 0x52bc3c~0x52bd3d)
            if (model == 0x4b) Emit("m_atkd_3", false, at, 1.1f);          // 원작 3D 음량 1.1 (옵션 곱한 뒤 1 로 자름 — GxAudio)
            else if (model == 0x53 || model == 0x76 || model == 0x77) Emit("m_atkd_83_1", mine, at);
            else if (model == 0x75) Emit("m_atkd_33", false, at, 1.1f);    // 원작 3D 음량 1.1
        }

        static void Emit(string name, bool twoD, Vector3 at, float vol3d = 0.5f)
        {
            if (twoD) GxAudio.Play(name, 1f);
            else GxAudio.Play(name, vol3d, at);   // 남이 친 3D 피격음 = 원작 음량 0.5, 모델별 추가음 일부 1.1 (피드백 #23 12-01, 10-사운드.md §9)
        }

        /// <summary>exe 표 0x530cf3 (모델 번호 1~241 → 1~4, 표에 없으면 1). 확인: 중국판 hmzy.exe</summary>
        static int HitSoundClass(int model)
        {
            if (System.Array.IndexOf(Class3, model) >= 0) return 3;
            if (System.Array.IndexOf(Class4, model) >= 0) return 4;
            if (System.Array.IndexOf(Class2, model) >= 0) return 2;
            return 1;
        }

        static readonly int[] Class3 = { 1, 10, 15, 27, 29, 33, 47, 50, 66, 72, 83, 84, 86, 88, 95, 103, 117, 118, 119, 120, 128, 170 };
        static readonly int[] Class4 = { 2, 4, 14, 16, 18, 24, 37, 61, 62, 74, 81, 99, 134, 149, 158, 162, 167, 176, 241 };
        static readonly int[] Class2 = { 5, 6, 26, 32, 39, 64, 85, 89, 91, 150, 169 };

        // ------------------------------------------------------------------ 몬스터 사망

        /// <summary>사망 동작이 끝나는 순간(delay 초 뒤) mob_die 를 몸(Bip01) 위치에 재생</summary>
        public static void MobDieAfter(Transform mon, float delay)
        {
            if (mon == null) return;
            var go = new GameObject("HitFx MobDie");
            go.AddComponent<DelayedMobDie>().Init(mon, delay);
        }

        sealed class DelayedMobDie : MonoBehaviour
        {
            Transform _mon; float _left;
            public void Init(Transform mon, float delay) { _mon = mon; _left = delay; }
            void Update()
            {
                _left -= Time.deltaTime;
                if (_left > 0f) return;
                if (_mon != null)
                {
                    var bip = FindDeep(_mon, "Bip01");
                    if (bip == null) Debug.LogError($"[GhostX] 사망 이펙트 위치(Bip01 뼈)를 {_mon.name} 에서 못 찾음 — 몬스터 뿌리 위치에 냄");
                    var at = bip != null ? bip.position : _mon.position;
                    var fx = OriginalFx.Play(MobDie, null, at);
                    if (fx == null) Debug.LogError($"[GhostX] 원작 이펙트 {MobDie} 재생 실패 → 메뉴 GhostX/Client/원작 타격 이펙트 반입");
                }
                Destroy(gameObject);
            }
        }

        static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name) return t;
            foreach (Transform c in t)
            {
                var r = FindDeep(c, name);
                if (r != null) return r;
            }
            return null;
        }

        // ------------------------------------------------------------------ 내 캐릭터 피격 → 카메라 흔들림

        /// <summary>
        /// 내 캐릭터가 맞았을 때 카메라 흔들림. 원작 exe 0x429702: (0.16초, (280,280,280), (0.04,0.04,0.04)) → 0x667ff0 가
        /// 축마다 무작위 위상(0~6.28)을 잡아 흔듦. 0.04 = 흔들림 크기(m), 280 = 각속도(rad/s) 로 해석 (추정: 두 값의 뜻)
        /// </summary>
        public static void ShakeCamera()
        {
            var cam = Camera.main;
            if (cam == null) { Debug.LogError("[GhostX] 카메라 흔들림: Camera.main 없음"); return; }
            var s = cam.GetComponent<CameraShake>();
            if (s == null) s = cam.gameObject.AddComponent<CameraShake>();
            s.Begin(0.16f, 0.04f, 280f);
        }

        /// <summary>따라가는 카메라(FollowCamera)가 위치를 정한 뒤에 흔들림만 더함 (FollowCamera 는 매 프레임 자기 상태로 위치를 다시 씀)</summary>
        [DefaultExecutionOrder(10000)]
        sealed class CameraShake : MonoBehaviour
        {
            float _left, _dur, _amp, _w;
            Vector3 _phase, _applied, _setPos;

            public void Begin(float dur, float amp, float w)
            {
                _dur = _left = dur; _amp = amp; _w = w;
                _phase = new Vector3(Random.Range(0f, 6.28f), Random.Range(0f, 6.28f), Random.Range(0f, 6.28f));
            }

            void LateUpdate()
            {
                // 지난 프레임에 더한 흔들림이 그대로 남아 있으면(카메라가 위치를 다시 안 썼으면) 먼저 뺌
                if (_applied != Vector3.zero && transform.position == _setPos) transform.position -= _applied;
                _applied = Vector3.zero;
                if (_left <= 0f) return;
                _left -= Time.deltaTime;
                float t = _dur - _left;
                var o = new Vector3(Mathf.Sin(_w * t + _phase.x), Mathf.Sin(_w * t + _phase.y), Mathf.Sin(_w * t + _phase.z)) * _amp;
                transform.position += o;
                _applied = o;
                _setPos = transform.position;
            }
        }
    }
}
