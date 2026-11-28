using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 원작 HP 경고 hpwarn.xml (3200) — 23-원작_UI_창.md §1-2 (중국판 exe 0x745d80~0x745ec7).
    /// - 모양: hpwarn.png 128×128(빨간 가장자리)을 화면 전체로 늘림 (xml 0 0 1024 768)
    /// - 조건: 내 HP ≤ 최대 × 25% (0.25 @0x838a48)
    /// - 깜빡임: HP ≤ 10% → 0.5초 주기 (0.25초 0→1, 0.25초 1→0) · 10~25% → 0.9초 주기 (0.25초 0→1, 0.65초 1→0)
    /// - 소리: 경고 중 c_danger 를 2.4초마다, 처음은 0.2초 뒤
    /// - 안 띄움: 원작 상태 플래그(뜻 못 찾음 — 추정: 사망 · 이벤트 장면) → 리메이크는 쓰러짐 · 사망 창이 떠 있을 때
    /// HUD 아래 층 (화면 가장자리만 붉게, 창을 가리지 않음). 클릭은 통과
    /// </summary>
    public sealed class MapUiHpWarn
    {
        public const float WarnFrac = 0.25f, DangerFrac = 0.10f;
        const float SoundFirst = 0.2f, SoundEvery = 2.4f;

        readonly OriginalPanel _p;
        readonly VisualElement _root, _bg;
        float _t, _soundAt;
        bool _on;

        public MapUiHpWarn(VisualElement root)
        {
            _root = root;
            var layer = new VisualElement { name = "mapui-hpwarn", pickingMode = PickingMode.Ignore };
            layer.style.position = Position.Absolute;
            layer.style.left = 0; layer.style.top = 0; layer.style.right = 0; layer.style.bottom = 0;
            root.Insert(0, layer);   // HUD 보다 아래
            _p = new OriginalPanel(layer, "hpwarn.xml");
            _bg = _p.Get("ID_HPWARN_SPR_BG");
            if (!_p.Loaded || _bg == null) { Debug.LogError("[GhostX] HP 경고(hpwarn.xml)를 만들지 못함 → python -I tools/ui/import_hud_assets.py"); return; }
            _bg.pickingMode = PickingMode.Ignore;
            _bg.style.display = DisplayStyle.None;
            root.RegisterCallback<GeometryChangedEvent>(_ => Relayout());
            Relayout();
        }

        void Relayout()
        {
            float w = _root.layout.width, h = _root.layout.height;
            if (_bg == null || float.IsNaN(w) || w <= 0 || h <= 0) return;
            // 원작 1024×768 전체 → 지금 화면 전체 (비율 무시하고 늘림 — 원작도 화면 전체)
            _p.Root.style.left = 0; _p.Root.style.top = 0; _p.Root.style.scale = new Scale(Vector3.one);
            _bg.style.left = 0; _bg.style.top = 0; _bg.style.width = w; _bg.style.height = h;
        }

        /// <param name="blocked">쓰러짐 · 사망 창 등 경고를 안 띄울 때</param>
        public void Tick(int hp, int maxHp, bool blocked, float dt)
        {
            if (_bg == null) return;
            float frac = maxHp > 0 ? hp / (float)maxHp : 1f;
            bool on = !blocked && hp > 0 && frac <= WarnFrac;
            if (on != _on)
            {
                _on = on;
                _t = 0f;
                _soundAt = SoundFirst;
                _bg.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            }
            if (!on) return;
            _t += dt;
            float period = frac <= DangerFrac ? 0.5f : 0.9f;
            float p = _t % period;
            _bg.style.opacity = p < 0.25f ? p / 0.25f : 1f - (p - 0.25f) / (period - 0.25f);
            if (_t >= _soundAt)
            {
                _soundAt += SoundEvery;
                GhostX.Client.Audio.GxAudio.Play("c_danger");
            }
        }
    }
}
