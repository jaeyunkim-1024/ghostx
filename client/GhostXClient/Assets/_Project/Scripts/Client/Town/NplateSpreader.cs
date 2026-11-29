using System.Collections.Generic;
using UnityEngine;

namespace GhostX.Client.Town
{
    /// <summary>
    /// QA #43 ② (2026-11-30 사용자 캡처 — 주인공 「밤새서배포함」 이름표와 NPC 「제노바」 이름표가 겹침): 화면에서 이름표끼리 겹치면 위/아래로 비켜 그림.
    /// 원작은 이름표 관리자 하나가 목록 순서대로 그대로 그림(중국판 exe 0x6d3a90, 03 문서 §5-1 — 비키는 처리 없음) → 사용자 요청으로 더한 리메이크 UI 개선.
    /// 규칙:
    /// - 카메라에 **가까운 이름표가 제자리**, 먼 쪽이 비킴(가까운 순서로 놓으며 앞서 놓인 것과 겹치면 위 또는 아래 중 덜 움직이는 쪽, 같으면 위).
    /// - 깜빡임 방지: ① 지난 프레임에 제자리였던 이름표는 순서 계산에서 PriorityHoldM 만큼 가깝게 쳐서, 깊이가 비슷한 두 이름표가 번갈아 비키지 않게
    ///   ② 지난번 비킨 방향(위/아래)을 다른 쪽이 SwitchPx 이상 덜 움직일 때만 바꿈 ③ 실제 위치는 목표로 부드럽게 따라감(SmoothRate) — 순간이동 없음.
    /// - 너무 많이 겹친 무리(MaxShiftPlates 줄 넘게 밀어야 함)는 비키지 않고 제자리 (화면 위로 탑처럼 쌓이지 않게).
    /// 좌표는 UI 패널 좌표(위가 0). 이 클래스는 계산만 — 배치는 TownHud.LateUpdate.
    /// </summary>
    public sealed class NplateSpreader
    {
        /// <summary>이름표 사이 최소 세로 틈 (px)</summary>
        public const float GapPx = 2f;
        /// <summary>제자리 이름표에 주는 순서 가산 (m) — 원작 숫자 없음, 깜빡임 방지용</summary>
        public const float PriorityHoldM = 0.4f;
        /// <summary>비킨 방향을 바꾸려면 다른 쪽이 이만큼 덜 움직여야 함 (px)</summary>
        public const float SwitchPx = 8f;
        /// <summary>목표 위치를 따라가는 속도 (1/초)</summary>
        public const float SmoothRate = 18f;
        /// <summary>이름표 높이의 이 배수보다 더 밀어야 하면 비키지 않음</summary>
        public const float MaxShiftPlates = 5f;

        public struct Item
        {
            public object Key;
            public float Left, Top, W, H;   // 겹침 판정 사각형 (이름 글자 + 막대 — 패널 좌표)
            public float Depth;            // 카메라 앞 거리 (m)
            public int Order;              // 같은 깊이일 때 순서 (고정 번호)
        }

        sealed class State { public float Shown; public float Target; public int Dir; public bool Seen; }

        readonly Dictionary<object, State> _state = new Dictionary<object, State>();
        readonly List<Item> _sorted = new List<Item>();
        readonly List<Rect> _placed = new List<Rect>();

        /// <summary>이번 프레임 보이는 이름표 목록 → 각 이름표의 세로 이동량(px, 위가 −). panelTop = 화면 위 한계</summary>
        public void Resolve(List<Item> items, float dt, float panelTop, Dictionary<object, float> result)
        {
            result.Clear();
            foreach (var s in _state.Values) s.Seen = false;
            _sorted.Clear();
            _sorted.AddRange(items);
            _sorted.Sort(_cmp ??= Compare);   // QA-51: 비교 함수를 한 번만 만듦 (예전 람다는 this 를 잡아 매 프레임 할당)
            _placed.Clear();
            float k = 1f - Mathf.Exp(-SmoothRate * Mathf.Max(0f, dt));
            foreach (var it in _sorted)
            {
                if (!_state.TryGetValue(it.Key, out var st)) { st = new State(); _state[it.Key] = st; }
                st.Seen = true;
                float target = 0f;
                if (Hits(it.Left, it.Top, it.W, it.H) >= 0)
                {
                    float up = Slide(it, -1, panelTop), down = Slide(it, +1, panelTop);
                    float du = float.IsNaN(up) ? float.MaxValue : it.Top - up;
                    float dd = float.IsNaN(down) ? float.MaxValue : down - it.Top;
                    int dir = st.Dir != 0 ? st.Dir : -1;   // 처음엔 위 우선 (이름표는 머리 위)
                    if (dir < 0 && dd + SwitchPx < du) dir = +1;
                    else if (dir > 0 && du + SwitchPx < dd) dir = -1;
                    float shift = dir < 0 ? du : dd;
                    if (shift <= it.H * MaxShiftPlates) { target = dir < 0 ? -du : dd; st.Dir = dir; }
                    else st.Dir = 0;
                }
                else st.Dir = 0;
                st.Target = target;
                st.Shown = Mathf.Abs(target - st.Shown) < 0.5f ? target : Mathf.Lerp(st.Shown, target, k);
                _placed.Add(new Rect(it.Left, it.Top + target, it.W, it.H));
                result[it.Key] = st.Shown;
            }
            // 사라진 이름표 상태 정리
            List<object> gone = null;
            foreach (var kv in _state) if (!kv.Value.Seen) (gone ??= new List<object>()).Add(kv.Key);
            if (gone != null) foreach (var g in gone) _state.Remove(g);
        }

        System.Comparison<Item> _cmp;

        int Compare(Item a, Item b)
        {
            float ka = a.Depth - (Held(a.Key) ? PriorityHoldM : 0f);
            float kb = b.Depth - (Held(b.Key) ? PriorityHoldM : 0f);
            int c = ka.CompareTo(kb);
            return c != 0 ? c : a.Order.CompareTo(b.Order);
        }

        bool Held(object key) => _state.TryGetValue(key, out var s) && s.Target == 0f;

        /// <summary>놓인 사각형 중 겹치는 첫 번호 (없으면 −1)</summary>
        int Hits(float x, float y, float w, float h)
        {
            for (int i = 0; i < _placed.Count; i++)
            {
                var p = _placed[i];
                if (x < p.xMax && x + w > p.xMin && y < p.yMax + GapPx && y + h + GapPx > p.yMin) return i;
            }
            return -1;
        }

        /// <summary>dir 방향(−1 위 · +1 아래)으로 겹치지 않을 때까지 민 윗변. 화면 위를 넘으면 NaN</summary>
        float Slide(Item it, int dir, float panelTop)
        {
            float y = it.Top;
            for (int guard = 0; guard < 32; guard++)
            {
                int i = Hits(it.Left, y, it.W, it.H);
                if (i < 0) return y;
                var p = _placed[i];
                y = dir < 0 ? p.yMin - GapPx - it.H : p.yMax + GapPx;
                if (dir < 0 && y < panelTop) return float.NaN;
            }
            return float.NaN;
        }
    }
}
