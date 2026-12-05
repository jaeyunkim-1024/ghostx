using System.Collections.Generic;
using GhostX.Client.UI.Hud;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.Quest
{
    /// <summary>
    /// 미션 안내 화살표 = 원작 Quest/guide.xml (data/mission_guide.csv). 근거 27-이벤트장면_트리거_연출.md §3 (중국판 hmzy.exe 0x729f80 · 0x72a0c0 · 0x72a350)
    /// - 맵에 들어올 때 그 맵 줄만. 매 프레임: 안내 대상 퀘스트 = quest, 안내 상태 = state 인 줄 중 내 위치가 x0 &lt; x &lt; x1, z0 &lt; z &lt; z1
    ///   (경계 제외, range 6칸이면 y0 &lt; y &lt; y1 도) 인 **첫 줄**의 dir. 없으면 끔.
    /// - 그림 arrow1~4.png 128×128: 1 위 · 2 아래 · 3 왼쪽 · 4 오른쪽. 1024×768 기준 칸 왼쪽 위 = 위 (448,200) · 아래 (448,448) · 왼쪽 (200,320) · 오른쪽 (696,320).
    /// - 깜빡임: 타이머 += dt, 6초 넘으면 0. 2초 이상이면 안 그림. 그 안에서 t' = t (1 넘으면 −1), 알파 = t' &lt; 0.5 ? t'×510 : (1−t')×510 (÷255).
    /// - **리메이크 깜빡임 (사용자 개선 12-02)**: 2초 주기 · 앞 1초 한 번 깜빡 (BlinkCycle · BlinkOn) — 원작 6초는 없는 것처럼 느껴짐.
    /// 리메이크: 자리는 화면 비율로 (가운데 기준 같은 비율), 크기는 세로 비율로 정사각 유지 (원작은 1024×768 고정이라 늘어남 — 넓은 화면에서 찌그러지지 않게).
    /// 그림 = 원작 그대로 (반입 ×2 업스케일판, tools/ui/import_hud_assets.py).
    /// </summary>
    public sealed class MissionGuideArrow
    {
        static readonly Vector2[] Cell = { Vector2.zero, new Vector2(448, 200), new Vector2(448, 448), new Vector2(200, 320), new Vector2(696, 320) };
        const float Size = 128f, BaseW = 1024f, BaseH = 768f;
        /// <summary>깜빡임 주기 · 그중 보이는 시간 (초). 원작 6 · 2 → 사용자 개선 12-02: 2 · 1 (보이는 1초 = 0.5초 밝아짐 + 0.5초 흐려짐)</summary>
        const float BlinkCycle = 2f, BlinkOn = 1f;

        readonly VisualElement _root;
        readonly VisualElement _img;
        readonly IReadOnlyList<QuestFxData.Guide> _rows;
        readonly Texture2D[] _tex = new Texture2D[5];
        float _timer;
        int _shownDir = -1;
        readonly bool _fallback;

        /// <summary>
        /// F-30 (게시판 #107 · #108, 사용자 결정 12-05 — 원작에 없는 리메이크 안내): 원작 안내 줄(guide.xml)이 하나도 없는 미션 방에서
        /// 퀘스트가 필요로 하는 다른 방으로 가는 열린 출구 자리 (TownController.GuideExitTarget, 없으면 null).
        /// 그 출구가 FallbackNear 보다 멀면 같은 원작 화살표 그림으로 화면 기준 방향(위 = 카메라 앞 · 아래 · 왼 · 오른)을 깜빡여 보여 줌
        /// </summary>
        public static System.Func<Vector3, Vector3?> FallbackTarget;
        /// <summary>
        /// F-07 (게시판 #86, 12-05 — 원작에 없는 리메이크 보정): 내 위치가 아직 닫힌 미션 문(서버 S2C_MissionGates) 가까이면 true → 원작 안내 화살표(GO)를 끔.
        /// 미션 6 승강장 퀘스트 118 원작 안내 범위(x −128 ~ −9 왼쪽)가 객실 문(x −126, 120 때 열림)까지 덮어 닫힌 문 앞에서도 GO 가 문을 가리켰음
        /// </summary>
        public static System.Func<Vector3, bool> NearClosedExit;
        public const float ClosedExitNear = 12f;
        /// <summary>이보다 가까우면 출구 표지(화살표 · 이름)가 보이므로 안내 안 함 (m)</summary>
        const float FallbackNear = 15f;

        public MissionGuideArrow(VisualElement uiRoot, int mapId)
        {
            _root = uiRoot;
            _rows = QuestFxData.GuideOf(mapId);
            _fallback = _rows.Count == 0 && ClientData.Data?.MissionOfMap(mapId) != null;
            _img = new VisualElement { name = "mission-guide-arrow", pickingMode = PickingMode.Ignore };
            _img.style.position = Position.Absolute;
            _img.style.display = DisplayStyle.None;
            if (_rows.Count > 0 || _fallback)
            {
                for (int d = 1; d <= 4; d++) _tex[d] = HudArt.Tex("arrow" + d);   // 없으면 HudArt 가 Error (반입 안내)
                uiRoot?.Add(_img);
            }
        }

        public int RowCount => _rows.Count;

        /// <summary>매 프레임. quest·state = 지금 안내 상태 (QuestFx.SetGuide), me = 내 위치 (게임 좌표)</summary>
        public void Tick(float dt, int quest, int state, Vector3 me, bool hidden)
        {
            if (_rows.Count == 0 && !_fallback) return;
            int dir = 0;
            if (!hidden)
                foreach (var g in _rows)
                {
                    if (g.Quest != quest || g.State != state) continue;
                    if (!(me.x > g.X0 && me.x < g.X1 && me.z > g.Z0 && me.z < g.Z1)) continue;
                    if (g.HasY && !(me.y > g.Y0 && me.y < g.Y1)) continue;
                    dir = g.Dir;
                    break;
                }
            if (!hidden && _fallback && FallbackTarget != null) dir = FallbackDir(me);
            if (dir != 0 && NearClosedExit != null && NearClosedExit(me)) dir = 0;   // F-07 닫힌 문 앞에서는 GO 끔
            // 원작 타이머는 표시 여부와 상관없이 매 프레임 돎 (0x72a0c0)
            // 사용자 개선 12-02 「너무 늦게 깜빡여 없는 것처럼 느껴짐 → 2초마다」: 원작 6초 주기(앞 2초 두 번 깜빡 · 4초 꺼짐) → 2초 주기(앞 1초 한 번 깜빡 · 1초 꺼짐)
            _timer += dt;
            if (_timer > BlinkCycle) _timer = 0f;
            if (dir < 1 || dir > 4 || _tex[dir] == null || _timer >= BlinkOn) { Hide(); return; }
            float t = _timer;
            float a = Mathf.Clamp01((t < 0.5f ? t * 510f : (1f - t) * 510f) / 255f);
            if (_shownDir != dir)
            {
                _shownDir = dir;
                _img.style.backgroundImage = new StyleBackground(_tex[dir]);
            }
            float w = _root.layout.width, h = _root.layout.height;
            if (float.IsNaN(w) || w <= 0 || h <= 0) return;
            float s = Size * h / BaseH;
            var c = Cell[dir] + new Vector2(Size * 0.5f, Size * 0.5f);
            _img.style.left = c.x / BaseW * w - s * 0.5f;
            _img.style.top = c.y / BaseH * h - s * 0.5f;
            _img.style.width = s; _img.style.height = s;
            _img.style.opacity = a;
            _img.style.display = DisplayStyle.Flex;
        }

        /// <summary>F-30: 출구 자리까지 방향 → 화살표 칸 (카메라 앞 = 1 위 · 뒤 = 2 아래 · 왼 = 3 · 오른 = 4). 없거나 가까우면 0</summary>
        static int FallbackDir(Vector3 me)
        {
            var t = FallbackTarget(me);
            var cam = Camera.main;
            if (t == null || cam == null) return 0;
            var v = t.Value - me;
            v.y = 0f;
            if (v.magnitude < FallbackNear) return 0;
            var fwd = cam.transform.forward; fwd.y = 0f;
            var right = cam.transform.right; right.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f || right.sqrMagnitude < 1e-4f) return 0;
            float f = Vector3.Dot(v, fwd.normalized), r = Vector3.Dot(v, right.normalized);
            return Mathf.Abs(f) >= Mathf.Abs(r) ? (f > 0 ? 1 : 2) : (r > 0 ? 4 : 3);
        }

        void Hide()
        {
            if (_img.style.display != DisplayStyle.None) _img.style.display = DisplayStyle.None;
        }

        public void Dispose() => _img.RemoveFromHierarchy();
    }
}
