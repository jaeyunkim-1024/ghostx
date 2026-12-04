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
    ///   대검 총 형태 연타 CA_X_B_ATK_1~5 → 시작 무음(atk_3_21~25 원작 파일 없음), 타격 프레임(sap atk)에 atk_3_9 + 5타 ask_3_0_2 (0x41d05e · 0x41d076, #70 — AtkEvent)
    ///   스킬 → ask_&lt;계열&gt;_&lt;스킬번호 % 100&gt; (0x424bb0) · 점프 CA_JUMP1 → c_jump_1, CA_JUMP2 → c_jump_2 (0x422160)
    ///   쓰러짐 CA_KO_1 → c_ko (0x423d50) · 합체 c_combine_&lt;계열&gt; (0x4328a0) · 해제 c_free (0x432b40) — 이 둘은 CharacterView.SetArmed 가 냄 (QA-50)
    ///   요괴병기 교체 → c_pet_change (0x431360 유일 참조, 확인 — TownController.SwapWeapon 에서 냄) · 피격 CA_ATKD_n·KB → c_atkd (추정)
    ///   몬스터 (#23 2026-12-01 정정): 예비 MA_SIGN_n · 공격 MA_ATK_n 시작 때 원작 모델별 표 그대로 (Resources/GhostXSoundData/mob_sound.txt —
    ///     tools/ui/extract_exe_sounds.py 가 exe 0x525500(예비) · 0x5271c0 → 0x52bad0(2)(공격) 의 모델 번호 분기를 따라가 뽑음: 소리 이름(공용 묶음 m_atk_0_3_2 등) · 음량(대부분 0.5) · 최대 거리(대부분 6)).
    ///     표에 없는 조합은 원작도 무음. 예전 "m_atk_&lt;모델&gt;_&lt;n&gt; 음량 1.0" 은 원작보다 크고(0.5 → 1.0) 공용 묶음 소리는 빠졌었음.
    ///     피격음은 HitFx (데미지 순간, 재질 1~4 — 0x52bad0 종류 3 · 5)
    ///   남의 캐릭터 소리 = 3D (0x41e470 종류 2 · 3 → 0x548dc0 최대 거리 6), 내 캐릭터 = 2D (종류 1) — GxAudio.Play 가 내 캐릭터와의 거리로 처리 (내 소리는 거리 0)
    /// </summary>
    public sealed class GxAnimSound : MonoBehaviour
    {
        static Dictionary<string, float[]> s_foot;
        static Dictionary<string, float[]> s_atk;
        static readonly HashSet<string> s_atkMissing = new HashSet<string>();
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
            s_foot = LoadEventTable("anim_footprint", "footprint 표");
            s_atk = LoadEventTable("anim_atk", "타격 프레임(atk) 표 — 대검 총 형태 총소리 안 남");
            s_skillByAnim = new Dictionary<string, int>();
            var data = ClientData.Data;
            if (data != null)
                foreach (var sk in data.Skills.Values)
                    // 형태 전환(form 9 — CA_X_2_COMBINE · CA_X_B_COMBINE)은 소리를 동작이 아니라 형태 전환 함수가 ask_<계열>_0_1 / _0_0 로 직접 냄 (원작 0x433240 → CharacterView.PlayWeaponFormChange)
                    if (!string.IsNullOrEmpty(sk.Anim) && sk.Form != 9)
                    {
                        var a = sk.Anim.ToUpperInvariant();
                        // 같은 동작을 여러 스킬이 쓰면 -1 (시전한 스킬 ID 로 고름 — OnStart)
                        s_skillByAnim[a] = s_skillByAnim.TryGetValue(a, out var prev) && prev != sk.Id ? -1 : sk.Id;
                    }
        }

        /// <summary>"c10003_CA_X_B_RUN 0.3889 0.8889" 꼴 표 (tools/ui/import_sounds.py 가 원작 sap 에서 생성, 클립 길이 비율)</summary>
        static Dictionary<string, float[]> LoadEventTable(string file, string what)
        {
            var d = new Dictionary<string, float[]>();
            var ta = Resources.Load<TextAsset>("GhostXSoundData/" + file);
            if (ta == null) { Debug.LogError($"[GhostX] {what} 없음 (Resources/GhostXSoundData/{file}) → python -I tools/ui/import_sounds.py"); return d; }
            foreach (var raw in ta.text.Split('\n'))
            {
                var l = raw.Trim();
                if (l.Length == 0 || l[0] == '#') continue;
                var p = l.Split(' ');
                var r = new float[p.Length - 1];
                for (int i = 1; i < p.Length; i++)
                    if (!float.TryParse(p[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out r[i - 1]))
                        Debug.LogError($"[GhostX] {file} 표 줄을 못 읽음: {l}");
                d[p[0]] = r;
            }
            return d;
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
                    AtkEvent(n, st, started ? -0.0001f : prev, t);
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

        /// <summary>
        /// 대검 총 형태 연타 총소리 (#70). 원작 동작 이벤트 atk(타격 프레임) 처리 0x41c8ac~0x41d0ee: 타격 처리 다음, 클립이 CA_X_B_ATK_1~5 면
        /// atk_3_9 (0x41d05e), CA_X_B_ATK_5 면 ask_3_0_2 추가 (0x41d076~0x41d0ee) — 둘 다 0x41e470 음량 1.0 (내 캐릭터 2D, 남 3D 6m, 좌우는 가운데 — GxAudio.Play).
        /// 시각 = 원작 sap atk 이벤트 (anim_atk.txt, 남 c10003 · 여 c20003 따로). 공격 시작 소리 atk_3_21~25 는 원작 Sound 에도 없어 무음(OnStart).
        /// 한 번 재생 클립이라 첫 바퀴의 타격 프레임만 (클립 길이를 넘겨 멈춰 있어도 다시 안 냄)
        /// </summary>
        void AtkEvent(string clip, AnimationState st, float prevTime, float time)
        {
            if (_v.Kind != EntityKind.Player) return;
            var k = Key(clip);
            if (!Num(k, "CA_X_B_ATK_", out var n) || n < 1 || n > 5) return;
            if (!s_atk.TryGetValue(clip, out var rs))
            {
                if (s_atkMissing.Add(clip)) Debug.LogError($"[GhostX] 대검 총 형태 타격 프레임 표에 「{clip}」 없음 (Resources/GhostXSoundData/anim_atk) → python -I tools/ui/import_sounds.py — 이 클립 총소리 안 남");
                return;
            }
            float len = st.length > 0.0001f ? st.length : 1f;
            float a = prevTime / len, b = time / len;
            if (b <= a) return;
            foreach (var r in rs)
            {
                if (a < r && r <= b)
                {
                    Emit("atk_3_9", true);
                    if (n == 5) Emit("ask_3_0_2", true);
                }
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
            // 대검 총 형태 연타: 원작 시작 소리 atk_3_21~25(0x428307 +20)는 한국판 · 중국판 Sound 모두 없음 → 무음. 총소리는 타격 프레임에서 (AtkEvent, #70)
            else if (Num(k, "CA_X_B_ATK_", out n)) { }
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
            if (Num(k, "MA_SIGN_", out n)) MobEmit("sign", n);
            else if (Num(k, "MA_ATK_", out n)) MobEmit("atk", n);
            // 피격음은 동작이 아니라 데미지를 받은 순간 재질별 m_atkd_1~4(+10) 로 냄 → View/Fx/HitFx (중국판 exe 0x52bad0, FIX-4 정정)
        }

        struct MobSnd { public bool ThreeD; public string Name; public float Vol, MaxDist; }
        static Dictionary<(string, int, int), List<MobSnd>> s_mob;

        static void LoadMobTable()
        {
            if (s_mob != null) return;
            s_mob = new Dictionary<(string, int, int), List<MobSnd>>();
            var ta = Resources.Load<TextAsset>("GhostXSoundData/mob_sound");
            if (ta == null) { Debug.LogError("[GhostX] 몬스터 소리 표 없음 (Resources/GhostXSoundData/mob_sound) → 03.Dev/ghostx 에서 python tools/ui/extract_exe_sounds.py — 몬스터 공격 · 예비 소리 안 남"); return; }
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var fs = System.Globalization.NumberStyles.Float;
            foreach (var raw in ta.text.Split('\n'))
            {
                var l = raw.Trim();
                if (l.Length == 0 || l[0] == '#') continue;
                var p = l.Split(' ');
                if (p.Length < 7 || !int.TryParse(p[1], out var model) || !int.TryParse(p[2], out var n)
                    || !float.TryParse(p[5], fs, inv, out var vol) || !float.TryParse(p[6], fs, inv, out var dist))
                { Debug.LogError($"[GhostX] 몬스터 소리 표 줄을 못 읽음: {l}"); continue; }
                var key = (p[0], model, n);
                if (!s_mob.TryGetValue(key, out var list)) s_mob[key] = list = new List<MobSnd>();
                list.Add(new MobSnd { ThreeD = p[3] == "3D", Name = p[4], Vol = vol, MaxDist = dist });
            }
        }

        /// <summary>원작 표의 소리를 원작 음량 · 최대 거리로 (표에 없으면 원작도 무음). 표의 소리가 한국판 Sound 에 없으면(중국판 전용 몬스터) 무음 — required=false</summary>
        void MobEmit(string kind, int n)
        {
            LoadMobTable();
            if (!s_mob.TryGetValue((kind, _mobSound, n), out var list)) return;
            foreach (var s in list)
            {
                if (s.ThreeD) GxAudio.Play(s.Name, s.Vol, transform.position, false, s.MaxDist);
                else GxAudio.Play(s.Name, s.Vol, null, false);
            }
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
