using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace GhostX.Client.View
{
    /// <summary>대기·달리기는 반복, 나머지는 한 번 재생 (사망은 마지막 자세 유지)</summary>
    public enum AnimKind { Idle, Run, Attack, Attack2, Attack3, Hit, Die, JumpUp, Fall, Land, JumpAttack, ArmedIdle, ArmedRun, Summon, Unsummon, Combo2, Combo3, Combo4, JumpCombo2, JumpCombo3, Hit2, Hit3, Hit4, MountHit1, MountHit2, MountHit3, MountHit4, ArmedReady, Fall2, Land2, MonWarMode, MonSign1, MonSign2, MonSign3, MonSign4, MonSign5, MonAtk2, MonAtk3, MonAtk4, MonAtk5, MonKb,
        JumpUp2, MountJumpUp, MountJumpUp2, MountFall, MountFall2, MountLand, MountLand2,
        Dash, Emote1, Emote2, Emote3, Emote4, MountEmote1, MountEmote2, MountEmote3, MountEmote4,
        /// <summary>연타 5타 — 대검 총 형태 CA_X_B_ATK_5 만 (#23, CharacterView.WeaponForm 이 형태 클립으로 바꿈)</summary>
        Combo5 }

    /// <summary>
    /// 원작 glb 클립 이름에서 동작을 고른다 (룩뎁 LookdevAnimPlayer 와 같은 규칙, 런타임 공용).
    /// 예: 캐릭터 "c10001_CA_STAND"·"c10001_CA_X_ATK_1"·"c10001_CA_ATKD_1"·"c10001_CA_KO_1",
    /// 몬스터 "MA_STAND"·"MA_RUN"·"MA_ATK_1"·"MA_ATKD"·"MA_KO"·"MA_DIE", 요괴병기 "본체_XA_STAND", NPC "NA_WAIT".
    /// 부품별 클립(요괴병기)은 부품마다 하나씩, 캐릭터 원본 파일(c1000N)이 여럿이면 하나만.
    /// </summary>
    public static class AnimClipPicker
    {
        static readonly Dictionary<AnimKind, string[]> Tokens = new Dictionary<AnimKind, string[]>
        {
            { AnimKind.Idle,    new[] { "STAND", "WAIT" } },
            { AnimKind.Run,     new[] { "RUN", "WALK" } },
            // 점프: 원작 CA_JUMP1 → CA_FALL1 → CA_LANDING1, 공중 공격 CA_X_JATK_1 (요괴병기 든 자세)
            // 요괴병기를 든 상태(소환): CA_X_STAND·CA_X_RUN, 소환 CA_X_ARMS, 회수 CA_X_PET (원작 sap)
            { AnimKind.ArmedIdle,  new[] { "X_STAND", "X_READY" } },
            // 공격·스킬이 끝난 뒤 무장 대기 = CA_X_READY (원작 exe 0x4231d9: 무장이면 CA_X_READY, 보간 0.3초, 반복 — 확인)
            { AnimKind.ArmedReady, new[] { "X_READY", "X_STAND" } },
            // 낙하 CA_FALL2 = 2단 점프 오름이 끝난 뒤, 착지 CA_LANDING2 = 낙하 0.9초 이상 (중국판 exe 0x4223fc · 0x4228a5 — 33-2단_점프.md §5·§7).
            // (예전엔 "점프 공격 뒤 FALL2 → LANDING2" 로 썼음 — glb 자세가 비슷하다는 근거였는데 exe 는 점프 공격 뒤 FALL1)
            // 사용자 결정 J2 (2026-11-28): 점프 공격 뒤 낙하는 다시 FALL2 (자세가 이어져 부드러움, CharacterView.Update). 착지는 낙하 시간 규칙 그대로
            { AnimKind.Fall2,      new[] { "FALL2" } },
            { AnimKind.Land2,      new[] { "LANDING2" } },
            { AnimKind.ArmedRun,   new[] { "X_RUN" } },
            { AnimKind.Summon,     new[] { "X_ARMS" } },
            { AnimKind.Unsummon,   new[] { "X_PET" } },
            { AnimKind.JumpUp,     new[] { "JUMP1", "JUMP" } },
            { AnimKind.Fall,       new[] { "FALL1", "FALL" } },
            { AnimKind.Land,       new[] { "LANDING1", "LANDING" } },
            // 2단 점프 CA_JUMP2 (33-2단_점프.md — 남 0.867 · 남 대검·여 0.800초). 낙하 FALL2·착지 LANDING2 는 위 Fall2·Land2
            { AnimKind.JumpUp2,    new[] { "JUMP2" } },
            // 탑승 계열(4) 합체 중 점프 동작 = _4 판 (원작 동작 재생 0x4182fd~0x418405 가 CA_JUMP1 → CA_JUMP1_4 등으로 바꿈 — 확인)
            { AnimKind.MountJumpUp,  new[] { "JUMP1_4" } },
            { AnimKind.MountJumpUp2, new[] { "JUMP2_4" } },
            { AnimKind.MountFall,    new[] { "FALL1_4" } },
            { AnimKind.MountFall2,   new[] { "FALL2_4" } },
            { AnimKind.MountLand,    new[] { "LANDING1_4" } },
            { AnimKind.MountLand2,   new[] { "LANDING2_4" } },
            { AnimKind.JumpAttack, new[] { "X_JATK_1", "JATK_1" } },
            { AnimKind.Attack,  new[] { "ATK_1", "ATK1", "ATK" } },
            { AnimKind.Attack2, new[] { "ATK_2", "ATK2" } },
            { AnimKind.Attack3, new[] { "ATK_3", "ATK3", "WINDMILL" } },
            // 기본 공격 연타 2~4타 (원작 CA_X_ATK_2~4, 1타는 Attack). 계열마다 길이가 다름 (세검 4, 대검 3)
            { AnimKind.Combo2,  new[] { "X_ATK_2" } },
            { AnimKind.Combo3,  new[] { "X_ATK_3" } },
            { AnimKind.Combo4,  new[] { "X_ATK_4" } },
            { AnimKind.Combo5,  new[] { "X_ATK_5" } },
            // 점프 공격 연타 2~3타 (원작 CA_X_JATK_2~3, 1타는 JumpAttack)
            { AnimKind.JumpCombo2, new[] { "X_JATK_2" } },
            { AnimKind.JumpCombo3, new[] { "X_JATK_3" } },
            // 피격: 몬스터 MA_ATKD, 캐릭터 CA_ATKD_1, 없으면 넉백
            { AnimKind.Hit,     new[] { "ATKD", "ATKD_1", "KB" } },
            // 캐릭터 피격 2~4 (원작 CA_ATKD_1~4, 남녀·5계열 세트 모두 있음 — 확인: glb). 탑승 계열은 _4 판 CA_ATKD_n_4 (확인: 01-캐릭터_조작_액션.md)
            { AnimKind.Hit2,    new[] { "ATKD_2" } },
            { AnimKind.Hit3,    new[] { "ATKD_3" } },
            { AnimKind.Hit4,    new[] { "ATKD_4" } },
            { AnimKind.MountHit1, new[] { "ATKD_1_4" } },
            { AnimKind.MountHit2, new[] { "ATKD_2_4" } },
            { AnimKind.MountHit3, new[] { "ATKD_3_4" } },
            { AnimKind.MountHit4, new[] { "ATKD_4_4" } },
            // 몬스터 (원작 MA_*, 03-몬스터_전투_UI.md §2 — 확인): 대상을 잡으면 MA_WARMODE 전투 태세,
            // 공격은 예비 동작 MA_SIGN_n → 공격 동작 MA_ATK_n (1번 공격 동작은 Attack 의 ATK_1)
            { AnimKind.MonWarMode, new[] { "WARMODE" } },
            { AnimKind.MonSign1, new[] { "SIGN_1" } },
            { AnimKind.MonSign2, new[] { "SIGN_2" } },
            { AnimKind.MonSign3, new[] { "SIGN_3" } },
            { AnimKind.MonSign4, new[] { "SIGN_4" } },
            { AnimKind.MonSign5, new[] { "SIGN_5" } },
            { AnimKind.MonAtk2, new[] { "ATK_2" } },
            { AnimKind.MonAtk3, new[] { "ATK_3" } },
            { AnimKind.MonAtk4, new[] { "ATK_4" } },
            { AnimKind.MonAtk5, new[] { "ATK_5" } },
            // 띄우기·넉백 (원작 MA_KB — 중국판 exe 0x524e0e)
            { AnimKind.MonKb, new[] { "KB" } },
            // 사망: 보스 MA_DIE, 몬스터 MA_KO, 캐릭터 CA_KO_1
            { AnimKind.Die,     new[] { "DIE", "KO", "KO_1" } },
            // QA-25 대쉬 이동 CA_X_DASH (세검 · 이도 · 대검 · 너클만 — 탑승 c1000 4/c2000 4 세트엔 없음, 원작도 계열 4 는 대쉬 안 함 0x41ef55)
            { AnimKind.Dash,    new[] { "X_DASH" } },
            // QA-25 감정 표현 F5~F8 (원작 0x420fe0: CA_HI · CA_THANKS · CA_HAPPY · CA_SORRY, 탑승 합체 중 _4 판 — 0x4181a0 이 바꿈)
            { AnimKind.Emote1,  new[] { "HI" } },
            { AnimKind.Emote2,  new[] { "THANKS" } },
            { AnimKind.Emote3,  new[] { "HAPPY" } },
            { AnimKind.Emote4,  new[] { "SORRY" } },
            { AnimKind.MountEmote1, new[] { "HI_4" } },
            { AnimKind.MountEmote2, new[] { "THANKS_4" } },
            { AnimKind.MountEmote3, new[] { "HAPPY_4" } },
            { AnimKind.MountEmote4, new[] { "SORRY_4" } },
        };

        /// <summary>찾는 클립이 없을 때 대신 쓸 동작</summary>
        static readonly Dictionary<AnimKind, AnimKind> Fallback = new Dictionary<AnimKind, AnimKind>
        {
            { AnimKind.Hit2, AnimKind.Hit },
            { AnimKind.Hit3, AnimKind.Hit },
            { AnimKind.Hit4, AnimKind.Hit },
            { AnimKind.MountHit1, AnimKind.Hit },
            { AnimKind.MountHit2, AnimKind.Hit2 },
            { AnimKind.MountHit3, AnimKind.Hit3 },
            { AnimKind.MountHit4, AnimKind.Hit4 },
            { AnimKind.Run, AnimKind.Idle },
            { AnimKind.ArmedIdle, AnimKind.Idle },
            { AnimKind.ArmedReady, AnimKind.ArmedIdle },
            { AnimKind.Fall2, AnimKind.Fall },
            { AnimKind.Land2, AnimKind.Land },
            { AnimKind.ArmedRun, AnimKind.Run },
            { AnimKind.JumpUp, AnimKind.Idle },
            { AnimKind.JumpUp2, AnimKind.JumpUp },
            { AnimKind.MountJumpUp, AnimKind.JumpUp },
            { AnimKind.MountJumpUp2, AnimKind.JumpUp2 },
            { AnimKind.MountFall, AnimKind.Fall },
            { AnimKind.MountFall2, AnimKind.Fall2 },
            { AnimKind.MountLand, AnimKind.Land },
            { AnimKind.MountLand2, AnimKind.Land2 },
            { AnimKind.Fall, AnimKind.JumpUp },
            { AnimKind.Land, AnimKind.Idle },
            { AnimKind.JumpAttack, AnimKind.Attack },
            { AnimKind.Attack, AnimKind.Idle },
            { AnimKind.Attack2, AnimKind.Attack },
            { AnimKind.Attack3, AnimKind.Attack2 },
            { AnimKind.Combo2, AnimKind.Attack },
            { AnimKind.Combo3, AnimKind.Attack },
            { AnimKind.Combo4, AnimKind.Attack },
            { AnimKind.Combo5, AnimKind.Attack },
            { AnimKind.JumpCombo2, AnimKind.JumpAttack },
            { AnimKind.JumpCombo3, AnimKind.JumpAttack },
            { AnimKind.MonWarMode, AnimKind.Idle },
            { AnimKind.MonAtk2, AnimKind.Attack },
            { AnimKind.MonAtk3, AnimKind.Attack },
            { AnimKind.MonAtk4, AnimKind.Attack },
            { AnimKind.MonAtk5, AnimKind.Attack },
            { AnimKind.MonKb, AnimKind.Hit },
            { AnimKind.MountEmote1, AnimKind.Emote1 },
            { AnimKind.MountEmote2, AnimKind.Emote2 },
            { AnimKind.MountEmote3, AnimKind.Emote3 },
            { AnimKind.MountEmote4, AnimKind.Emote4 },
        };

        static readonly Regex CharSource = new Regex(@"^c\d+_", RegexOptions.Compiled);

        public static bool IsLoop(AnimKind k) => k == AnimKind.Idle || k == AnimKind.Run || k == AnimKind.ArmedIdle || k == AnimKind.ArmedRun || k == AnimKind.ArmedReady || k == AnimKind.MonWarMode;

        /// <summary>
        /// family = 들고 있는 요괴병기 계열 (원작: 캐릭터 동작 세트 c1000&lt;계열&gt;, 여자 c2000&lt;계열&gt;, 공통 c10000).
        /// 같은 동작이 여러 세트에 있으면 그 계열 세트를 먼저 고른다. 0 이하면 예전처럼 가장 짧은 이름.
        /// </summary>
        public static List<string> Pick(IEnumerable<string> names, AnimKind kind, int family = 0)
        {
            var list = names.ToList();
            s_family = family;
            var k = kind;
            for (int guard = 0; guard < 4; guard++)
            {
                var r = PickOnly(list, k);
                if (r.Count > 0) return r;
                if (!Fallback.TryGetValue(k, out var next)) break;
                k = next;
            }
            return new List<string>();
        }

        static List<string> PickOnly(List<string> names, AnimKind kind)
        {
            var result = new List<string>();
            foreach (var token in Tokens[kind])
            {
                var groups = new Dictionary<string, string>();
                foreach (var n in names.OrderBy(x => x.Length).ThenBy(x => x, StringComparer.Ordinal))
                {
                    var head = n.ToUpperInvariant().Split('+')[0];
                    if (!(head.EndsWith("_" + token) || head == token)) continue;
                    if (Unarmed(kind) && head.Contains("_X_")) continue;   // 맨손 대기·달리기에 무기 든 자세(CA_X_STAND)가 섞이지 않게
                    var idx = head.LastIndexOf("_" + token, StringComparison.Ordinal);
                    var group = idx > 0 ? head.Substring(0, idx) : "";
                    if (CharSource.IsMatch(n)) group = "c";
                    if (!groups.TryGetValue(group, out var had)) groups[group] = n;
                    else if (group == "c" && s_family > 0 && FamilyRank(n) < FamilyRank(had)) groups[group] = n;
                }
                if (groups.Count > 0) { result.AddRange(groups.Values); break; }
            }
            return result;
        }

        [ThreadStatic] static int s_family;

        static bool Unarmed(AnimKind k) =>
            k == AnimKind.Idle || k == AnimKind.Run || k == AnimKind.JumpUp || k == AnimKind.Fall || k == AnimKind.Land
            || k == AnimKind.Fall2 || k == AnimKind.Land2;

        /// <summary>0 = 그 계열 세트, 1 = 공통(c10000/c20000), 2 = 다른 계열</summary>
        static int FamilyRank(string n)
        {
            if (n.Length < 7 || n[6] != '_') return 2;
            if (n[5] - '0' == s_family) return 0;
            return n[5] == '0' ? 1 : 2;
        }

        /// <summary>
        /// 원작 스킬 동작 CA_X_&lt;suffix&gt; (예 "W_SONIC" → c10001_CA_X_W_SONIC). 장착 계열 세트(c1000N/c2000N)를 먼저 고름.
        /// 근거: 중국판 Config/list_skillinfo.xml anim 속성, 01.Rebuild/03.원작_동작_분석/08-스킬.md
        /// </summary>
        public static List<string> PickSkill(Animation anim, string suffix, int family)
        {
            var r = new List<string>();
            if (anim == null || string.IsNullOrEmpty(suffix)) return r;
            var want = "CA_X_" + suffix.ToUpperInvariant();
            s_family = family;
            string best = null; int bestRank = int.MaxValue;
            foreach (AnimationState s in anim)
            {
                var head = s.name.ToUpperInvariant().Split('+')[0];
                if (!(head.EndsWith("_" + want) || head == want)) continue;
                int rank = CharSource.IsMatch(s.name) ? FamilyRank(s.name) : 1;
                if (rank < bestRank) { bestRank = rank; best = s.name; }
            }
            if (best != null) r.Add(best);
            return r;
        }

        public static List<string> PickFor(Animation anim, AnimKind kind, int family = 0)
        {
            var names = new List<string>();
            if (anim != null) foreach (AnimationState s in anim) names.Add(s.name);
            return Pick(names, kind, family);
        }

        /// <summary>
        /// 반복 동작은 Loop, 한 번 동작(공격·피격·착지·합체 등)은 ClampForever.
        /// Once 를 쓰면 클립이 끝나는 프레임에 Unity 가 상태를 꺼 버려, 그 순간 CA_X_READY 로 0.3초 섞어 넘어가려 해도
        /// 섞을 앞 동작이 없어 한 프레임에 확 바뀜 (사용자: "공격 1번 하고 되돌아오는 액션이 없음"). 끝 자세를 잡아 두고
        /// CharacterView 가 _oneShotLeft 가 끝날 때 다음 동작으로 섞어 넘긴다 (원작 0x423020 대기 복귀 — 01 문서 부록 B)
        /// </summary>
        public static WrapMode WrapOf(AnimKind kind) => IsLoop(kind) ? WrapMode.Loop : WrapMode.ClampForever;

        /// <summary>
        /// 고른 클립들을 함께 재생. 반복 동작은 Loop, 한 번 동작은 ClampForever (WrapOf).
        /// 돌려주는 값 = 가장 긴 클립 길이(초), 클립이 없으면 0.
        /// </summary>
        public static float Play(Animation anim, IList<string> picks, AnimKind kind)
        {
            if (anim == null || picks == null || picks.Count == 0) return 0f;
            anim.Stop();
            float len = 0f;
            var wrap = WrapOf(kind);
            foreach (var n in picks)
            {
                var st = anim[n];
                if (st == null) continue;
                st.wrapMode = wrap;
                st.time = 0f;
                st.weight = 1f;
                st.enabled = true;
                len = Mathf.Max(len, st.length);
            }
            return len;
        }

        // ---- 원작 엔진의 동작 전환 (중국판 hmzy.exe 디스어셈블, 근거: 01.Rebuild/03.원작_동작_분석/01-캐릭터_조작_액션.md 부록 B)
        // 동작 재생 함수(0x4181a0)에 이름·속도·보간(초)·반복을 넘김. 남녀·5계열 공통(이름에 c1000N 이 없는 엔진 규칙)

        /// <summary>이 동작으로 바뀔 때 앞 동작에서 섞어 넘어가는 시간(초)</summary>
        public static float FadeOf(AnimKind k)
        {
            switch (k)
            {
                case AnimKind.ArmedReady: return 0.3f;    // 공격·스킬 끝 → CA_X_READY 0.3 (0x4231d9, 0x420c77 — 확인)
                case AnimKind.Idle:       return 0.08f;   // 맨손 대기 복귀 CA_STAND 0.08 (0x423233 — 확인)
                case AnimKind.ArmedIdle:  return 0.12f;   // 무장 중 CA_STAND 요청 → CA_X_STAND, 가장 흔한 값 0.12 (CA_STAND 호출 15곳 중 10곳 — 확인, 어느 호출이 이동 멈춤인지는 추정)
                case AnimKind.Summon:     return 0.25f;   // CA_X_ARMS 0.25 (0x432a4d — 확인)
                case AnimKind.Hit: case AnimKind.Hit2: case AnimKind.Hit3: case AnimKind.Hit4:
                case AnimKind.MountHit1: case AnimKind.MountHit2: case AnimKind.MountHit3: case AnimKind.MountHit4:
                case AnimKind.Die:        return 0.2f;    // 0x420be0 기본값 0.2 (CA_ATKD_2 호출 0x578789 — 확인, 사망은 같은 함수로 봄 — 추정)
                default:                  return 0f;      // 공격 ATK·JATK·달리기·점프·낙하·착지·해제(X_PET) 모두 0 (확인)
            }
        }

        /// <summary>재생 속도 배율 — CA_JUMP1(탑승 CA_JUMP1_4 도 같은 호출) 만 1.5 (0x4222cc — 확인), 나머지 1.0 (CA_JUMP2 0x42224b 1.0)</summary>
        public static float SpeedOf(AnimKind k) => k == AnimKind.JumpUp || k == AnimKind.MountJumpUp ? 1.5f : 1f;

        /// <summary>
        /// 원작 보간을 쓰는 재생. fade 가 0 이거나 클립이 여럿이면 즉시 전환(위 Play).
        /// 반복 동작이 이미 재생 중이면 이어서, 한 번 동작은 처음부터. 돌려주는 값 = 실제 재생 시간(초, 속도 반영)
        /// </summary>
        public static float Play(Animation anim, IList<string> picks, AnimKind kind, float fade)
        {
            float speed = SpeedOf(kind);
            if (anim == null || picks == null || picks.Count == 0) return 0f;
            if (fade <= 0f || picks.Count != 1 || anim[picks[0]] == null)
            {
                var len = Play(anim, picks, kind);
                foreach (var n in picks) { var s0 = anim[n]; if (s0 != null) s0.speed = speed; }
                return len / speed;
            }
            var st = anim[picks[0]];
            bool loop = IsLoop(kind);
            st.wrapMode = WrapOf(kind);
            st.speed = speed;
            if (!loop || !st.enabled) st.time = 0f;
            anim.CrossFade(picks[0], fade, PlayMode.StopAll);
            return st.length / speed;
        }

        /// <summary>예전 호출 호환 (룩뎁): 고르고 바로 재생</summary>
        public static bool Play(Animation anim, AnimKind kind) => Play(anim, PickFor(anim, kind), kind) > 0f;
    }
}
