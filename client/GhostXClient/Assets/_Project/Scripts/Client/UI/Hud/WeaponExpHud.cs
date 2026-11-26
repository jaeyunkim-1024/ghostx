using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 왼쪽 위 요괴병기 레벨·경험치 (원작 userbar). 근거 01.Rebuild/03.원작_동작_분석/16-요괴병기_경험치_레벨.md
    ///  - LV: ID_USERBAR_TXT_PETLEVEL "LV %d" (원작 0x6fc090 이 레벨을 받으면 바로 씀)
    ///  - 경험치 고리: 초상 둘레 270° (9시 → 시계 방향 → 6시). 채운 각 = (현재 − 레벨 시작) / (다음 − 레벨 시작) × 270 (exe 0x6fc24d),
    ///    바뀔 때 1.5초 동안 이전 각에서 새 각으로 (0x743300 [+0x1100] = 1.5). 그림 = Ghost-x_ic2 의 색 고리 (노랑 → 주황 → 빨강)
    ///  - 대기 2칸: EXP1·EXP2 막대 (yogeect_03 1px 줄, 26px) — 대기 요괴병기 경험치 비율 (추정: 원작 채우는 코드 미확인, 자리·그림만 확인)
    /// </summary>
    public sealed class WeaponExpHud
    {
        /// <summary>색 고리 원작 좌표 (Ghost-x_ic2.png, 원 중심 436,297 반지름 약 66 — 그림에서 잰 값)</summary>
        const int RingX1 = 363, RingY1 = 224, RingX2 = 509, RingY2 = 370;
        /// <summary>고리 자리 = 원작 PETMAXEFFECT 칸 (21,21 146×145 — 초상 원 둘레)</summary>
        const float RingLeft = 21, RingTop = 21, RingSize = 146;
        const float AnimSeconds = 1.5f;
        const float WaitBarWidth = 26f;

        readonly OriginalPanel _bar;
        readonly RingGauge _ring;
        float _from, _to, _t = AnimSeconds;
        int _level = -1;

        public WeaponExpHud(OriginalPanel userbar)
        {
            _bar = userbar;
            var sp = HudArt.Crop("ghost-x_ic2", RingX1, RingY1, RingX2, RingY2);
            _ring = new RingGauge(sp) { pickingMode = PickingMode.Ignore, name = "weapon-exp-ring" };
            _ring.style.position = Position.Absolute;
            _ring.style.left = RingLeft; _ring.style.top = RingTop;
            _ring.style.width = RingSize; _ring.style.height = RingSize;
            userbar.Root.Add(_ring);
            // 초상·LV 글자보다 아래, 바탕(BACK) 위
            var portrait = userbar.Get("ID_USERBAR_SPR_PETSELECT");
            if (portrait != null) _ring.PlaceBehind(portrait);
            if (sp == null) Debug.LogError("[GhostX] 요괴병기 경험치 고리 그림(Ghost-x_ic2) 없음 → python -I tools/ui/import_hud_assets.py");
            _bar.Show("ID_USERBAR_TXT_PETLEVEL", false);
        }

        /// <summary>활성 요괴병기 (없으면 weaponId 0). need 0 = 최고 레벨</summary>
        public void SetActive(int weaponId, int level, long exp, long need)
        {
            bool has = weaponId != 0;
            _bar.Show("ID_USERBAR_TXT_PETLEVEL", has);
            _ring.style.display = has ? DisplayStyle.Flex : DisplayStyle.None;
            if (!has) { _level = -1; return; }
            if (level != _level) _bar.SetText("ID_USERBAR_TXT_PETLEVEL", $"LV {level}");
            float frac = need > 0 ? Mathf.Clamp01(exp / (float)need) : 1f;
            if (level != _level)
            {
                // 레벨이 바뀌면 원작도 새 시작·끝으로 다시 그림 (0x6fbf53) — 0 에서 새 값으로
                _from = 0f; _to = frac; _t = _level < 0 ? AnimSeconds : 0f;
                _level = level;
            }
            else if (!Mathf.Approximately(frac, _to)) { _from = Current; _to = frac; _t = 0f; }
        }

        /// <summary>대기 칸 1·2 (원작 EXP2 = 대기 1 초상 아래, EXP1 = 대기 2 초상 아래)</summary>
        public void SetWait(int slot, bool has, long exp, long need)
        {
            string bar = slot == 1 ? "ID_USERBAR_SPR_EXP2" : "ID_USERBAR_SPR_EXP1";
            string back = slot == 1 ? "ID_USERBAR_SPR_EXP2BACK" : "ID_USERBAR_SPR_EXP1BACK";
            _bar.Show(back, has);
            _bar.Show(bar, has);
            var e = _bar.Get(bar);
            if (e != null) e.style.width = WaitBarWidth * (need > 0 ? Mathf.Clamp01(exp / (float)need) : 1f);
        }

        float Current => Mathf.Lerp(_from, _to, Mathf.Clamp01(_t / AnimSeconds));

        public void Tick(float dt)
        {
            if (_t < AnimSeconds) _t += dt;
            _ring.Fill = Current;
            TickEvolve(dt);
        }

        // ------------------------------------------------------------------ 진화 단추 (원작 userbar BTN_EVOLUTION · SPR_EVOLEFT · SPR_CLICK)
        // 원작 xml 의 단추는 그림 한 칸(63px)을 150px 로 늘려 그려서 OriginalPanel(칸 높이 = 화면 높이로 자름)로는 잘못 잘림 →
        // 원작 자리·그림 좌표 그대로 여기서 직접 만듦 (OriginalHud 숨김 목록은 그대로 둠)

        VisualElement _evoGlow, _evoBtn, _evoClick;
        UnityEngine.Sprite[] _btnStates, _clickStates;
        bool _evoOn, _over, _down;
        float _evoT;
        /// <summary>진화 단추를 누름</summary>
        public Action OnEvolveClick;

        void BuildEvolve()
        {
            var root = _bar.Root;
            // SPR_EVOLEFT: Ghost-x_main 385,356~447,419 (초록 고리) → −17,−18 220×210
            var glowSp = HudArt.Crop("ghost-x_main", 385, 356, 447, 419);
            _evoGlow = Sprite(glowSp, -17, -18, 220, 210);
            // BTN_EVOLUTION: Ghost-x_main 447,230~511,482 = 4칸(63px) 유리 원 → 19,16 150×150
            _btnStates = new UnityEngine.Sprite[4];
            for (int i = 0; i < 4; i++) _btnStates[i] = HudArt.Crop("ghost-x_main", 447, 230 + i * 63, 511, 230 + (i + 1) * 63);
            _evoBtn = Sprite(_btnStates[0], 19, 16, 150, 150);
            _evoBtn.pickingMode = PickingMode.Position;
            _evoBtn.RegisterCallback<PointerEnterEvent>(_ => { _over = true; BtnArt(); });
            _evoBtn.RegisterCallback<PointerLeaveEvent>(_ => { _over = false; _down = false; BtnArt(); });
            _evoBtn.RegisterCallback<PointerDownEvent>(e => { if (e.button != 0) return; _down = true; BtnArt(); e.StopPropagation(); });
            _evoBtn.RegisterCallback<PointerUpEvent>(e =>
            {
                bool click = _down && _over; _down = false; BtnArt(); e.StopPropagation();
                if (click) { GhostX.Client.Audio.GxAudio.Play("ui_btn_01"); OnEvolveClick?.Invoke(); }
            });
            // SPR_CLICK: combo.png 367,155~454,221 = 2칸(33px, 흰·빨강 "CLICK!!") → 52,116 87×33
            _clickStates = new[] { HudArt.Crop("combo", 367, 155, 454, 188), HudArt.Crop("combo", 367, 188, 454, 221) };
            _evoClick = Sprite(_clickStates[0], 52, 116, 87, 33);
            foreach (var e in new[] { _evoGlow, _evoBtn, _evoClick }) { root.Add(e); e.style.display = DisplayStyle.None; }
            if (_btnStates[0] == null || _clickStates[0] == null || glowSp == null)
                Debug.LogError("[GhostX] 진화 단추 원작 그림(Ghost-x_main·combo) 없음 → python -I tools/ui/import_hud_assets.py");
        }

        static VisualElement Sprite(UnityEngine.Sprite sp, float x, float y, float w, float h)
        {
            var e = new VisualElement { pickingMode = PickingMode.Ignore };
            e.style.position = Position.Absolute;
            e.style.left = x; e.style.top = y; e.style.width = w; e.style.height = h;
            if (sp != null) e.style.backgroundImage = new StyleBackground(sp);
            e.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
            return e;
        }

        void BtnArt()
        {
            var s = _btnStates[_down && _over ? 2 : _over ? 1 : 0] ?? _btnStates[0];
            if (s != null) _evoBtn.style.backgroundImage = new StyleBackground(s);
        }

        /// <summary>진화 가능 여부 (원작 0x494a30 → 0x743aa0: 단추·고리 보임, CLICK 깜빡임)</summary>
        public void SetEvolvable(bool on)
        {
            if (_evoBtn == null) BuildEvolve();
            if (on == _evoOn) return;
            _evoOn = on; _evoT = 0f;
            var d = on ? DisplayStyle.Flex : DisplayStyle.None;
            _evoGlow.style.display = d; _evoBtn.style.display = d; _evoClick.style.display = d;
        }

        void TickEvolve(float dt)
        {
            if (!_evoOn) return;
            _evoT += dt;
            // 그래픽 개선(룩뎁): 초록 고리가 숨 쉬듯 밝아졌다 어두워지고 천천히 돎. CLICK!! 은 흰·빨강 번갈아 (원작 2칸 그림 — 바꾸는 간격 0.3초는 추정)
            float k = 0.65f + 0.35f * (0.5f + 0.5f * Mathf.Sin(_evoT * Mathf.PI * 2f * 0.8f));
            _evoGlow.style.opacity = k;
            _evoGlow.style.rotate = new Rotate(new Angle(_evoT * 20f, AngleUnit.Degree));
            var c = _clickStates[(int)(_evoT / 0.3f) % 2];
            if (c != null) _evoClick.style.backgroundImage = new StyleBackground(c);
        }

        /// <summary>고리 그림을 9시부터 시계 방향으로 Fill × 270° 만큼만 그리는 요소 (UI Toolkit 메시)</summary>
        sealed class RingGauge : VisualElement
        {
            readonly UnityEngine.Sprite _sp;
            float _fill = -1f;
            public float Fill
            {
                get => _fill;
                set { if (Mathf.Abs(value - _fill) > 0.0005f) { _fill = value; MarkDirtyRepaint(); } }
            }

            public RingGauge(UnityEngine.Sprite sp)
            {
                _sp = sp;
                generateVisualContent += Gen;
            }

            void Gen(MeshGenerationContext ctx)
            {
                if (_sp == null || _fill <= 0f) return;
                var r = contentRect;
                if (r.width <= 0 || r.height <= 0) return;
                var tex = _sp.texture;
                var tr = _sp.textureRect;
                float u0 = tr.xMin / tex.width, u1 = tr.xMax / tex.width, v0 = tr.yMin / tex.height, v1 = tr.yMax / tex.height;
                float sweep = _fill * 270f;
                int segs = Mathf.Max(2, Mathf.CeilToInt(sweep / 3f));
                var mesh = ctx.Allocate(segs + 2, segs * 3, tex);
                var c = new Vector2(r.width * 0.5f, r.height * 0.5f);
                float rad = r.width * 0.5f * 1.0f;
                Vertex V(Vector2 p)
                {
                    // 패널 좌표(아래로 +y) → 그림 uv (위가 v1)
                    float fx = p.x / r.width, fy = p.y / r.height;
                    return new Vertex { position = new Vector3(p.x, p.y, Vertex.nearZ), tint = Color.white, uv = new Vector2(Mathf.Lerp(u0, u1, fx), Mathf.Lerp(v1, v0, fy)) };
                }
                mesh.SetNextVertex(V(c));
                for (int i = 0; i <= segs; i++)
                {
                    // 9시(180°) 에서 시계 방향 = 화면 위쪽으로 — 화면 좌표 각 θ: x = cos, y = −sin (위가 −y)
                    float deg = 180f - sweep * i / segs;
                    float a = deg * Mathf.Deg2Rad;
                    // 사각 칸 안을 벗어나지 않게 반지름을 칸 경계까지 (원작 그림 고리는 칸 안 원)
                    var dir = new Vector2(Mathf.Cos(a), -Mathf.Sin(a));
                    float k = 1f / Mathf.Max(Mathf.Abs(dir.x), Mathf.Abs(dir.y));
                    var p = c + dir * rad * Mathf.Min(k, 1.0f / 0.7071f);
                    p.x = Mathf.Clamp(p.x, 0, r.width); p.y = Mathf.Clamp(p.y, 0, r.height);
                    mesh.SetNextVertex(V(p));
                }
                for (int i = 0; i < segs; i++)
                {
                    mesh.SetNextIndex(0);
                    mesh.SetNextIndex((ushort)(i + 1));
                    mesh.SetNextIndex((ushort)(i + 2));
                }
            }
        }
    }
}
