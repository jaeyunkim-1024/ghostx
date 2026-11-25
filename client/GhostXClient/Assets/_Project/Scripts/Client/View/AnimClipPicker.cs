using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace GhostX.Client.View
{
    /// <summary>대기·달리기는 반복, 나머지는 한 번 재생 (사망은 마지막 자세 유지)</summary>
    public enum AnimKind { Idle, Run, Attack, Attack2, Attack3, Hit, Die, Jump }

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
            { AnimKind.Jump,    new[] { "JUMP" } },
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
            { AnimKind.Jump, AnimKind.Idle },
            { AnimKind.Attack, AnimKind.Idle },
            { AnimKind.Attack2, AnimKind.Attack },
            { AnimKind.Attack3, AnimKind.Attack2 },
        };

        static readonly Regex CharSource = new Regex(@"^c\d+_", RegexOptions.Compiled);

        public static bool IsLoop(AnimKind k) => k == AnimKind.Idle || k == AnimKind.Run;

        public static List<string> Pick(IEnumerable<string> names, AnimKind kind)
        {
            var list = names.ToList();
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
                    var idx = head.LastIndexOf("_" + token, StringComparison.Ordinal);
                    var group = idx > 0 ? head.Substring(0, idx) : "";
                    if (CharSource.IsMatch(n)) group = "c";
                    if (!groups.ContainsKey(group)) groups[group] = n;
                }
                if (groups.Count > 0) { result.AddRange(groups.Values); break; }
            }
            return result;
        }

        public static List<string> PickFor(Animation anim, AnimKind kind)
        {
            var names = new List<string>();
            if (anim != null) foreach (AnimationState s in anim) names.Add(s.name);
            return Pick(names, kind);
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
            var wrap = IsLoop(kind) ? WrapMode.Loop : kind == AnimKind.Die ? WrapMode.ClampForever : WrapMode.Once;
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
