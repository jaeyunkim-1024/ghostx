using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace GhostX.Lookdev
{
    /// <summary>
    /// 샘플 모델(glTFast Legacy 애니메이션)의 대기·달리기·공격 동작을 재생한다.
    /// 클립 이름 예: 캐릭터 "c10001_CA_STAND", 무기 부착 "c10001_CA_X_STAND+xa10001_XA_STAND",
    /// 요괴병기 통합세트 "본체_XA_STAND"·"무기_XA_STAND", 몬스터 "MA_STAND", NPC "NA_WAIT".
    /// 한 파일에 부품별 클립이 따로 있으면(요괴병기) 부품마다 하나씩 같이 재생한다.
    /// 캐릭터 원본 파일(c10001~c1000N)이 여럿이면 가장 앞 번호 하나만 쓴다(같은 뼈에 겹치지 않게).
    /// </summary>
    public class LookdevAnimPlayer : MonoBehaviour
    {
        public enum Kind { Idle, Run, Attack }

        private static readonly List<LookdevAnimPlayer> s_All = new List<LookdevAnimPlayer>();
        public static Kind CurrentKind { get; private set; } = Kind.Idle;

        private static readonly Dictionary<Kind, string[]> Tokens = new Dictionary<Kind, string[]>
        {
            { Kind.Idle,   new[] { "STAND", "WAIT" } },
            { Kind.Run,    new[] { "RUN", "WALK" } },
            { Kind.Attack, new[] { "ATK_1", "ATK1", "ATK" } },
        };

        private static readonly Regex CharSource = new Regex(@"^c\d+_", RegexOptions.Compiled);

        [Tooltip("동작 재생 후 모델 맨 아래가 부모(자리) 높이보다 낮으면 그만큼 올린다. 요괴병기 통합세트는 원점이 캐릭터 기준이라 부품이 바닥 아래로 내려감")]
        public bool liftToGround = true;

        private Animation _anim;
        private Vector3 _baseLocalPos;
        private int _liftFrames = -1;

        private void OnEnable() => s_All.Add(this);
        private void OnDisable() => s_All.Remove(this);

        private void LateUpdate()
        {
            if (_liftFrames < 0) return;
            if (_liftFrames-- > 0) return;   // 애니가 자세를 잡은 뒤 (몇 프레임 후) 잰다
            LiftNow();
        }

        private void LiftNow()
        {
            if (!liftToGround) return;
            float minY = float.PositiveInfinity;
            foreach (var r in GetComponentsInChildren<Renderer>())
                if (r.enabled) minY = Mathf.Min(minY, r.bounds.min.y);
            if (float.IsInfinity(minY)) return;
            float groundY = transform.parent != null ? transform.parent.position.y : 0f;
            float delta = groundY - minY;
            if (delta > 0.001f) transform.position += Vector3.up * delta;
        }

        private void Start()
        {
            _baseLocalPos = transform.localPosition;
            _anim = GetComponentInChildren<Animation>(true);
            if (_anim == null) { _liftFrames = 1; }
            if (_anim == null)
            {
                if (GetComponentInChildren<Animator>(true) != null)
                    Debug.LogWarning($"[Lookdev] {name}: Animator(메카님) 로 임포트됨 — glb 임포트 설정 Animation Method 를 Legacy 로 바꾸세요.");
                return;
            }
            Play(CurrentKind);
        }

        public static void PlayAll(Kind kind)
        {
            CurrentKind = kind;
            foreach (var p in s_All) p.Play(kind);
        }

        public void Play(Kind kind)
        {
            if (_anim == null) return;
            var names = new List<string>();
            foreach (AnimationState s in _anim) names.Add(s.name);
            var picks = Pick(names, kind);
            if (picks.Count == 0 && kind != Kind.Idle) picks = Pick(names, Kind.Idle);
            if (picks.Count == 0) return;

            _anim.Stop();
            transform.localPosition = _baseLocalPos;
            _liftFrames = 3;
            foreach (var n in picks)
            {
                var st = _anim[n];
                st.wrapMode = WrapMode.Loop;
                st.time = 0f;
                st.weight = 1f;
                st.enabled = true;
            }
        }

        /// <summary>부품(그룹)마다 동작 토큰에 가장 잘 맞는 클립 하나씩.</summary>
        private static List<string> Pick(List<string> names, Kind kind)
        {
            var result = new List<string>();
            foreach (var token in Tokens[kind])
            {
                var groups = new Dictionary<string, string>();
                foreach (var n in names.OrderBy(x => x.Length).ThenBy(x => x, System.StringComparer.Ordinal))
                {
                    var u = n.ToUpperInvariant();
                    // 끝이 토큰으로 끝나거나 "+..." 앞부분이 토큰으로 끝나는 것만 (ATK_1 이 ATKD_1 에 걸리지 않게)
                    var head = u.Split('+')[0];
                    if (!(head.EndsWith("_" + token) || head == token)) continue;
                    var idx = head.LastIndexOf("_" + token, System.StringComparison.Ordinal);
                    var group = idx > 0 ? head.Substring(0, idx) : "";
                    if (CharSource.IsMatch(n)) group = "c";   // 캐릭터 원본 파일 여러 개 → 하나만
                    if (!groups.ContainsKey(group)) groups[group] = n;
                }
                if (groups.Count > 0) { result.AddRange(groups.Values); break; }
            }
            return result;
        }
    }
}
