using System;
using GhostX.Client.Audio;
using GhostX.Shared.Rules;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 크루 이름 창 (원작 crew_name.xml ID_PARTITION_CREWNAME 1801500) — 크루 창설 2단계 (26-거래_친구_마켓_크루.md §7).
    /// 제목 "2단계 : 크루 이름 결정" (s_00133) · 안내 "크루의 이름을 결정해 주십시오." (s_00134) · 이름 입력 18pt · [확인] · [취소].
    /// 클라 검사: 빈 이름 s_00141 · 김 s_00143 · 금지어 s_00144 (원작 list_rejection = 금지어 목록) — 서버도 같은 검사.
    /// </summary>
    public sealed class CrewNamePanel
    {
        const string Xml = "crew_name.xml";
        readonly VisualElement _layer;
        readonly OriginalPanel _p;
        readonly SocialMsgBox _box;

        public Action<string> OnOk;
        public bool Visible => _layer.style.display == DisplayStyle.Flex;
        public bool Typing => Visible && SocialKit.AnyFocused(_layer);

        public CrewNamePanel(VisualElement root, SocialMsgBox box)
        {
            _box = box;
            _layer = SocialKit.Layer(root, "crew-name");
            _p = new OriginalPanel(_layer, Xml);
            if (!_p.Loaded) { Debug.LogError("[GhostX] 원작 크루 이름 창(crew_name.xml) 없음 → python -I tools/ui/import_hud_assets.py"); return; }
            var bg = _p.Get("ID_CREWNAME_SPR_BG");
            if (bg != null) bg.pickingMode = PickingMode.Position;
            _p.SetText("ID_CREWNAME_TXT_TITLE", "2단계 : 크루 이름 결정");          // s_00133
            _p.SetText("ID_CREWNAME_TXT_MSG", "크루의 이름을 결정해 주십시오.");    // s_00134
            var edt = _p.Get<TextField>("ID_CREWNAME_EDT_CREW_NAME");
            if (edt != null)
            {
                edt.maxLength = 14;
                edt.RegisterCallback<KeyDownEvent>(e => { if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) { Ok(); e.StopPropagation(); } });
            }
            _p.OnClick("ID_CREWNAME_BTN_OK", Ok);
            _p.OnClick("ID_CREWNAME_BTN_CANCEL", () => { GxAudio.Play("ui_btn_01"); Close(); });
            SocialKit.AutoLayout(root, () => new[] { _p });
        }

        public void Open()
        {
            if (!_p.Loaded) return;
            var edt = _p.Get<TextField>("ID_CREWNAME_EDT_CREW_NAME");
            edt?.SetValueWithoutNotify("");
            _layer.style.display = DisplayStyle.Flex;
            _layer.BringToFront();
            edt?.Focus();
        }

        public void Close() => _layer.style.display = DisplayStyle.None;

        void Ok()
        {
            GxAudio.Play("ui_btn_01");
            var name = _p.Get<TextField>("ID_CREWNAME_EDT_CREW_NAME")?.value?.Trim() ?? "";
            var words = ClientData.Data?.ForbiddenWords ?? new System.Collections.Generic.List<string>();
            switch (SocialRules.CheckCrewName(name, words))
            {
                case SocialRules.NameResult.Empty: _box.Tell("크루 이름을 입력해주세요."); return;               // s_00141
                case SocialRules.NameResult.TooLong: _box.Tell("크루 이름이 너무 깁니다."); return;              // s_00143
                case SocialRules.NameResult.Forbidden: _box.Tell("크루 이름에 금지어가\n포함되어 있습니다."); return;   // s_00144
                case SocialRules.NameResult.BadChar: _box.Tell("크루 이름은 한글 · 영문 · 숫자만 쓸 수 있습니다."); return;   // 리메이크 안내 (원작 문구 없음)
            }
            Close();
            OnOk?.Invoke(name);
        }

        public void Tick()
        {
            if (!Visible || _box.Visible) return;
            var kb = Keyboard.current;
            if (kb != null && kb.escapeKey.wasPressedThisFrame) Close();
        }
    }
}
