using System.Collections.Generic;
using GhostX.Client.Town;
using GhostX.Client.View;
using GhostX.Shared.Net;
using UnityEngine;

namespace GhostX.Client.Audio
{
    /// <summary>
    /// 캐릭터·몬스터 동작에 맞춘 원작 효과음. GxAudio 가 CharacterView 마다 붙임 (CharacterView 코드는 안 고침).
    /// Animation 의 각 클립이 "시작"되는 순간과 footprint 프레임 이벤트를 매 프레임 지켜봄.
    /// 규칙 근거 (중국판 exe, 한국판과 같은 엔진 — 10-사운드.md):
    ///   footprint 이벤트 → c_run_1 (0x41d2d1, 바닥 종류 [+0x1f98] 1→c_run_2, 2→c_run_3, 그 밖 c_run_1. 바닥 종류 자료 없음 → c_run_1)
    ///   기본 공격 n타 → atk_&lt;계열&gt;_&lt;n&gt; (0x427c00 의 atk_%d_%d, 계열 = [+0x1f0c]). 맨손(계열 0) CA_X_ATK_0 → c_kick
    ///   점프 공격 → atk_&lt;계열&gt;_&lt;10+n&gt; (추정: 한국판 파일 atk_1_11~13·2_11~12·3_11~12·5_11~13 이 계열별 JATK 타수와 정확히 같음)
    ///   대시 → atk_&lt;계열&gt;_7 (0x421e70 — 대시 공격으로 추정) · 형태 전환 연타 X_2_ATK_n → +20, X_2_JATK_n → +40 (파일 21~23·41~42, 추정)
    ///   스킬 → ask_&lt;계열&gt;_&lt;스킬번호 % 100&gt; (0x424bb0) · 점프 CA_JUMP1 → c_jump_1, CA_JUMP2 → c_jump_2 (0x422160)
    ///   쓰러짐 CA_KO_1 → c_ko (0x423d50) · 합체 c_combine_&lt;계열&gt; (0x4328a0) · 해제 c_free (0x432b40) — 이 둘은 CharacterView.SetArmed 가 냄 (QA-50)
    ///   요괴병기 교체 → c_pet_change (0x431360 유일 참조, 확인 — TownController.SwapWeapon 에서 냄) · 피격 CA_ATKD_n·KB → c_atkd (추정)
    ///   몬스터: 예비 MA_SIGN_n → m_sign_&lt;모델번호&gt;_&lt;n&gt; · 공격 MA_ATK_n → m_atk_&lt;모델번호&gt;_&lt;n&gt; (0x528933) · 피격음은 HitFx (데미지 순간, 재질 1~4 — 0x52bad0)
    ///     몬스터별 소리가 원작에 없으면 무음 (원작 exe 는 몬스터 → 소리 묶음 표 0x88dfd4 를 쓰는데 그 표 파일은 못 찾음 — 10-사운드.md)
    /// </summary>
    public sealed class GxAnimSound : MonoBehaviour
    {
        static Dictionary<string, float[]> s_foot;
        static Dictionary<string, int> s_skillByAnim;

        CharacterView _v;
        Animation _anim;
        RemoteEntity _re;
        int _mobSound = -1;
        readonly Dictionary<string, float> _lastTime = new Dictionary<string, float>();
        readonly HashSet<string> _on = new HashSet<string>();

        void Awake() => _v = GetComponent<CharacterView>();

        static void LoadTables()
        {
            if (s_foot != null) return;
            s_foot = new Dictionary<string, float[]>();
            var ta = Resources.Load<TextAsset>("GhostXSoundData/anim_footprint");
            if (ta == null) Debug.LogError("[GhostX] footprint 표 없음 (Resources/GhostXSoundData/anim_footprint) → python -I tools/ui/import_sounds.py");
            else
                foreach (var raw in ta.text.Split('\n'))
                {
                    var l = raw.Trim();
                    if (l.Length == 0 || l[0] == '#') continue;
                    var p = l.Split(' ');
                    var r = new float[p.Length - 1];
                    for (int i = 1; i < p.Length; i++) float.TryParse(p[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out r[i - 1]);
                    s_foot[p[0]] = r;
                }
            s_skillByAnim = new Dictionary<string, int>();
            var data = ClientData.Data;
            if (data != null)
                foreach (var sk in data.Skills.Values)
                    if (!string.IsNullOrEmpty(sk.Anim))
                    {
                        var a = sk.Anim.ToUpperInvariant();
                        // 같은 동작을 여러 스킬이 쓰면 -1 (시전한 스킬 ID 로 고름 — OnStart)
                        s_skillByAnim[a] = s_skillByAnim.TryGetValue(a, out var prev) && prev != sk.Id ? -1 : sk.Id;
                    }
        }

        void LateUpdate()
        {
            if (_v == null) return;
            if (_anim == null) { _anim = GetComponentInChildren<Animation>(true); if (_anim == null) return; }
            LoadTables();
            foreach (AnimationState st in _anim)
            {
                var n = st.name;
                bool on = st.enabled && st.weight > 0.05f && _anim.gameObject.activeInHierarchy;
                float t = st.time;
                bool was = _on.Contains(n);
                float prev = _lastTime.TryGetValue(n, out var pv) ? pv : 0f;
                if (on)
                {
                    bool started = !was || t + 0.001f < prev;
                    if (started) OnStart(n);
                    Footprint(n, st, started ? -0.0001f : prev, t);
                    _on.Add(n);
                }
                else _on.Remove(n);
                _lastTime[n] = t;
            }
        }

        void Footprint(string clip, AnimationState st, float prevTime, float time)
        {
            if (_v.Kind != EntityKind.Player) return;   // 원작 footprint 소리는 캐릭터 쪽 처리 (0x41d2d1). 몬스터 발소리 규칙 미확인
            if (!s_foot.TryGetValue(clip, out var rs)) return;
            float len = st.length > 0.0001f ? st.length : 1f;
            float a = prevTime / len, b = time / len;
            if (b <= a) return;
            foreach (var r in rs)
            {
                // a < k + r <= b 인 정수 k 가 있으면 이벤트를 지남 (반복 클립은 여러 바퀴)
                float k = Mathf.Ceil(a - r);
                if (k + r <= a) k += 1f;
                if (k + r <= b) { Emit("c_run_1", true); break; }
            }
        }

        /// <summary>"c10001_CA_X_ATK_1" → "CA_X_ATK_1", "MA_ATK_1" 은 그대로</summary>
        static string Key(string clip)
        {
            int i = clip.IndexOf("CA_", System.StringComparison.Ordinal);
            if (i < 0) i = clip.IndexOf("MA_", System.StringComparison.Ordinal);
            return (i >= 0 ? clip.Substring(i) : clip).ToUpperInvariant();
        }

        static bool Num(string s, string prefix, out int n)
        {
            n = 0;
            return s.StartsWith(prefix, System.StringComparison.Ordinal) && int.TryParse(s.Substring(prefix.Length), out n);
        }

        void OnStart(string clip)
        {
            var k = Key(clip);
            if (_v.Kind == EntityKind.Monster) { MonsterStart(k); return; }
            if (_v.Kind != EntityKind.Player) return;
            int fam = Mathf.Max(0, _v.WeaponFamily);
            int n;
            // 탑승 합체 중 점프는 CA_JUMP1_4 · CA_JUMP2_4 (원작 소리는 점프 함수 0x422160 가 1단·2단으로 냄 — 클립 이름과 무관, 33-2단_점프.md §4)
            if (k == "CA_JUMP1" || k == "CA_JUMP1_4") Emit("c_jump_1", true);
            else if (k == "CA_JUMP2" || k == "CA_JUMP2_4") Emit("c_jump_2", true);
            else if (k == "CA_X_ATK_0" || k == "CA_ATK_0") Emit(fam > 0 && GxAudio.Has($"atk_{fam}_0") ? $"atk_{fam}_0" : "c_kick", true);
            else if (Num(k, "CA_X_ATK_", out n)) Emit($"atk_{fam}_{n}", true);
            else if (Num(k, "CA_X_JATK_", out n)) Emit($"atk_{fam}_{10 + n}", true);
            else if (Num(k, "CA_X_2_ATK_", out n)) Emit($"atk_{fam}_{20 + n}", true);
            else if (Num(k, "CA_X_2_JATK_", out n)) Emit($"atk_{fam}_{40 + n}", true);
            else if (k == "CA_X_DASH") Emit($"atk_{fam}_7", false);
            // 합체 CA_X_ARMS · 해제 CA_X_PET 소리는 동작이 아니라 원작 합체/해제 함수가 직접 냄 → CharacterView.SetArmed 에서 (QA-50 2026-11-30:
            // 원작 해제 0x432b40 도 0x432d69 에서 c_free 를 음량 0.9 로 냄 — 예전 "해제 소리 없음"은 잘못 본 것. 점프 중 Tab 처럼 동작이 안 걸려도 소리는 남)
            else if (k.StartsWith("CA_ATKD_", System.StringComparison.Ordinal) || k == "CA_KB") Emit("c_atkd", true);
            else if (k == "CA_KO_1") Emit("c_ko", true);
            else if (k.StartsWith("CA_X_", System.StringComparison.Ordinal) && s_skillByAnim.TryGetValue(k.Substring(5), out var skillId))
            {
                // 원작은 스킬 ID 로 소리를 고름 (0x424bb0). 한 동작을 여러 스킬이 쓰면(-1) 지금 시전한 스킬 ID 를 씀
                var cur = _v.CurrentSkillId;
                if (cur != 0 && ClientData.Data != null && ClientData.Data.Skills.TryGetValue(cur, out var cs)
                    && string.Equals(cs.Anim, k.Substring(5), System.StringComparison.OrdinalIgnoreCase)) skillId = cur;
                if (skillId < 0) { Debug.LogError($"스킬 소리: 동작 {k} 를 여러 스킬이 같이 쓰는데 지금 시전한 스킬 번호({cur})와 안 맞음 — 소리 안 냄"); return; }
                Emit($"ask_{fam}_{skillId % 100}", true);
            }
        }

        void MonsterStart(string k)
        {
            if (_mobSound < 0) _mobSound = MobSoundId();
            if (_mobSound <= 0) return;
            int n;
            // 원작에 그 몬스터 소리가 없으면 무음 (required=false)
            if (Num(k, "MA_SIGN_", out n)) Emit($"m_sign_{_mobSound}_{n}", false);
            else if (Num(k, "MA_ATK_", out n)) Emit($"m_atk_{_mobSound}_{n}", false);
            // 피격음은 동작이 아니라 데미지를 받은 순간 재질별 m_atkd_1~4(+10) 로 냄 → View/Fx/HitFx (중국판 exe 0x52bad0, FIX-4 정정)
        }

        /// <summary>몬스터 모델 번호 (m00008 → 8 = 원작 list_mob id). exe 는 이 번호로 m_atk_%d_%d 를 만듦</summary>
        int MobSoundId()
        {
            if (_re == null) _re = GetComponentInParent<RemoteEntity>();
            if (_re == null || ClientData.Data == null || !ClientData.Data.Monsters.TryGetValue(_re.MonsterId, out var def)) return 0;
            var digits = System.Text.RegularExpressions.Regex.Match(def.Model ?? "", @"\d+").Value;
            return int.TryParse(digits, out var id) ? id % 10000 : 0;
        }

        void Emit(string name, bool required) => GxAudio.Play(name, 1f, transform.position, required);
    }
}
