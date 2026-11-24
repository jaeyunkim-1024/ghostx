using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace GhostX.Client.View
{
    public enum AnimKind { Idle, Run, Attack }

    /// <summary>
    /// 원작 glb 클립 이름에서 대기·달리기·공격을 고른다 (룩뎁 LookdevAnimPlayer 와 같은 규칙, 런타임 공용).
    /// 예: "c10001_CA_STAND", "c10001_CA_X_STAND+xa10001_XA_STAND", "본체_XA_STAND", "MA_RUN", "NA_WAIT".
    /// 부품별 클립(요괴병기)은 부품마다 하나씩, 캐릭터 원본 파일(c1000N)이 여럿이면 하나만.
    /// </summary>
    public static class AnimClipPicker
    {
        static readonly Dictionary<AnimKind, string[]> Tokens = new Dictionary<AnimKind, string[]>
        {
            { AnimKind.Idle,   new[] { "STAND", "WAIT" } },
            { AnimKind.Run,    new[] { "RUN", "WALK" } },
            { AnimKind.Attack, new[] { "ATK_1", "ATK1", "ATK" } },
        };

        static readonly Regex CharSource = new Regex(@"^c\d+_", RegexOptions.Compiled);

        public static List<string> Pick(IEnumerable<string> names, AnimKind kind)
        {
            var list = names.ToList();
            var r = PickOnly(list, kind);
            if (r.Count == 0 && kind != AnimKind.Idle) r = PickOnly(list, AnimKind.Idle);
            return r;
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

        /// <summary>Legacy Animation 에서 고른 클립들을 함께 반복 재생</summary>
        public static bool Play(Animation anim, AnimKind kind)
        {
            if (anim == null) return false;
            var names = new List<string>();
            foreach (AnimationState s in anim) names.Add(s.name);
            var picks = Pick(names, kind);
            if (picks.Count == 0) return false;
            anim.Stop();
            foreach (var n in picks)
            {
                var st = anim[n];
                st.wrapMode = WrapMode.Loop;
                st.time = 0f;
                st.weight = 1f;
                st.enabled = true;
            }
            return true;
        }
    }
}
