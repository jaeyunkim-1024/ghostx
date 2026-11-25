using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace GhostX.Client.View
{
    /// <summary>대기·달리기는 반복, 나머지는 한 번 재생 (사망은 마지막 자세 유지)</summary>
    public enum AnimKind { Idle, Run, Attack, Attack2, Attack3, Hit, Die, JumpUp, Fall, Land, JumpAttack, ArmedIdle, ArmedRun, Summon, Unsummon }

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
            { AnimKind.ArmedRun,   new[] { "X_RUN" } },
            { AnimKind.Summon,     new[] { "X_ARMS" } },
            { AnimKind.Unsummon,   new[] { "X_PET" } },
            { AnimKind.JumpUp,     new[] { "JUMP1", "JUMP" } },
            { AnimKind.Fall,       new[] { "FALL1", "FALL" } },
            { AnimKind.Land,       new[] { "LANDING1", "LANDING" } },
            { AnimKind.JumpAttack, new[] { "X_JATK_1", "JATK_1" } },
            { AnimKind.Attack,  new[] { "ATK_1", "ATK1", "ATK" } },
            { AnimKind.Attack2, new[] { "ATK_2", "ATK2" } },
            { AnimKind.Attack3, new[] { "ATK_3", "ATK3", "WINDMILL" } },
            // 피격: 몬스터 MA_ATKD, 캐릭터 CA_ATKD_1, 없으면 넉백
            { AnimKind.Hit,     new[] { "ATKD", "ATKD_1", "KB" } },
            // 사망: 보스 MA_DIE, 몬스터 MA_KO, 캐릭터 CA_KO_1
            { AnimKind.Die,     new[] { "DIE", "KO", "KO_1" } },
        };

        /// <summary>찾는 클립이 없을 때 대신 쓸 동작</summary>
        static readonly Dictionary<AnimKind, AnimKind> Fallback = new Dictionary<AnimKind, AnimKind>
        {
            { AnimKind.Run, AnimKind.Idle },
            { AnimKind.ArmedIdle, AnimKind.Idle },
            { AnimKind.ArmedRun, AnimKind.Run },
            { AnimKind.JumpUp, AnimKind.Idle },
            { AnimKind.Fall, AnimKind.JumpUp },
            { AnimKind.Land, AnimKind.Idle },
            { AnimKind.JumpAttack, AnimKind.Attack },
            { AnimKind.Attack, AnimKind.Idle },
            { AnimKind.Attack2, AnimKind.Attack },
            { AnimKind.Attack3, AnimKind.Attack2 },
        };

        static readonly Regex CharSource = new Regex(@"^c\d+_", RegexOptions.Compiled);

        public static bool IsLoop(AnimKind k) => k == AnimKind.Idle || k == AnimKind.Run || k == AnimKind.ArmedIdle || k == AnimKind.ArmedRun;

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
            k == AnimKind.Idle || k == AnimKind.Run || k == AnimKind.JumpUp || k == AnimKind.Fall || k == AnimKind.Land;

        /// <summary>0 = 그 계열 세트, 1 = 공통(c10000/c20000), 2 = 다른 계열</summary>
        static int FamilyRank(string n)
        {
            if (n.Length < 7 || n[6] != '_') return 2;
            if (n[5] - '0' == s_family) return 0;
            return n[5] == '0' ? 1 : 2;
        }

        public static List<string> PickFor(Animation anim, AnimKind kind, int family = 0)
        {
            var names = new List<string>();
            if (anim != null) foreach (AnimationState s in anim) names.Add(s.name);
            return Pick(names, kind, family);
        }

        /// <summary>
        /// 고른 클립들을 함께 재생. 반복 동작은 Loop, 한 번 동작은 Once(사망은 ClampForever).
        /// 돌려주는 값 = 가장 긴 클립 길이(초), 클립이 없으면 0.
        /// </summary>
        public static float Play(Animation anim, IList<string> picks, AnimKind kind)
        {
            if (anim == null || picks == null || picks.Count == 0) return 0f;
            anim.Stop();
            float len = 0f;
            var wrap = IsLoop(kind) ? WrapMode.Loop : kind == AnimKind.Die || kind == AnimKind.Fall ? WrapMode.ClampForever : WrapMode.Once;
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

        /// <summary>예전 호출 호환 (룩뎁): 고르고 바로 재생</summary>
        public static bool Play(Animation anim, AnimKind kind) => Play(anim, PickFor(anim, kind), kind) > 0f;
    }
}
