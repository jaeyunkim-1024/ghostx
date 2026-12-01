using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 원작 설정 창 option.xml (ID_PARTITION_OPTION 31000, 가운데 (−252,−346), 제목 그림 "게임설정") — 23-원작_UI_창.md §7.
    /// 여는 곳: ESC 시스템 메뉴 [옵션] 55005 (SysMenuPanel) · 시작화면 [옵션] 단추 (BootUI, 피드백 #25). 값 · 적용 = OptHelpSettings.
    /// - 그래픽: 화면 품질(안티엘리어싱) · 그림자 설정 · 시야거리 설정 · 해상도 설정 = 콤보(누를 때마다 다음 값, 원작 0x79c070),
    ///   화면 최대화 · 텍스쳐 품질 · 실루엣 표현 = 체크 (그림 petbank_01 201,111 14×28 — 윗줄 = 체크 표시, 아랫줄 = 빈 칸: 그림으로 확인)
    /// - 사운드: 배경음 · 효과음 막대(scrollbar 0~1, 손잡이 petbank_01 217,111 13×13 × 상태 4) + 값 "%.2f"
    /// - 기타: 대상 정보바 표시 체크 + 카메라 모드 콤보(원작에 없는 리메이크 줄, 기타 묶음 왼쪽 빈칸에 원작 콤보 모양 그대로)
    /// - [기본값] = 화면에만 기본값, [확인] = 저장 + 적용, [취소] · 닫기 · ESC = 저장 없이 닫기 (원작 0x79c010 · 0x49c940 · 0x49c820).
    ///   리메이크: 값을 바꾸면 바로 미리 반영(소리 · 그래픽 · 카메라 · 이름표), 해상도 · 화면 최대화만 [확인] 때. [취소]면 저장값으로 되돌림.
    /// - 숨김: 해상도 최적화(Stretch — 리메이크 UI 는 1080 기준 배율이라 뜻이 없음, 23 문서 §7 숨김 후보) — 그 체크 칸 자리는 QA-51 「수직동기」(리메이크 줄) · 쓰지 않는 history 2칸
    /// </summary>
    public sealed class OptionPanel
    {
        const string Id = "ID_OPTION_";
        static readonly string[] Hidden =
        {
            Id + "SPR_OPT87",   // 해상도 최적화 글 그림 — 그 줄(체크 SPR_CHECK2 · 틀 SPR_OPT103)은 QA-51 「수직동기」 로 씀 (VSyncRow)
            Id + "HIS_BGM", Id + "HIS_EFTM",                           // 원작 xml 에 있으나 쓰는 곳 없는 history (막대 누름을 가리지 않게)
        };

        readonly VisualElement _root, _layer;
        readonly OriginalPanel _p;
        OptHelpSettings.Values _edit;
        Action<float> _setBgm, _setEft;
        Label _camText;

        public bool Visible => _layer.style.display == DisplayStyle.Flex;

        public OptionPanel(VisualElement root)
        {
            _root = root;
            _layer = MapUiKit.Layer(root, "opthelp-option");
            _layer.style.display = DisplayStyle.None;
            _p = new OriginalPanel(_layer, "option.xml", Hidden);
            if (!_p.Loaded) { Debug.LogError("[GhostX] 설정 창(option.xml)을 만들지 못함 → python -I tools/ui/import_hud_assets.py"); return; }

            _p.SetText(Id + "TXT_GRPQUALITY_TITLE", "안티엘리어싱");   // 한국판 xml 원문
            _p.OnClick(Id + "BTN_GRPQUALITY", () => { _edit.Quality = (_edit.Quality + 1) % OptHelpSettings.QualityText.Length; Changed(); });
            _p.OnClick(Id + "BTN_COMBOSO", () =>
            {
                int i = Array.IndexOf(OptHelpSettings.ShadowValues, _edit.Shadow);
                _edit.Shadow = OptHelpSettings.ShadowValues[(i + 1) % OptHelpSettings.ShadowValues.Length];
                Changed();
            });
            _p.OnClick(Id + "BTN_COMBOSIGHT", () =>
            {
                int i = Array.IndexOf(OptHelpSettings.SightValues, _edit.Sight);
                _edit.Sight = OptHelpSettings.SightValues[(i + 1) % OptHelpSettings.SightValues.Length];
                Changed();
            });
            _p.OnClick(Id + "BTN_COMBODP", NextResolution);

            Check("SPR_CHECK1", new[] { "SPR_OPT86", "SPR_OPT102" }, () => _edit.Full = !_edit.Full);
            Check("SPR_TQUALITY", new[] { "SPR_OPT88", "SPR_OPT104" }, () => _edit.Texture = !_edit.Texture);
            Check("SPR_CHECKSILHTE", new[] { "SPR_OPT89", "SPR_OPT105" }, () => _edit.Silhouette = !_edit.Silhouette);
            Check("SPR_CHECK3", new[] { "SPR_OPT101", "SPR_OPT106" }, () => _edit.Tag = !_edit.Tag);
            VSyncRow();

            _setBgm = Scroll(60, 429, v => { _edit.Music = v; Changed(); });
            _setEft = Scroll(60, 484, v => { _edit.Sound = v; Changed(); });
            CameraRow();

            _p.OnClick(Id + "BTN_DEFAULT", () => { _edit = OptHelpSettings.Defaults(); Changed(); });
            _p.OnClick(Id + "BTN_OK", Ok);
            _p.OnClick(Id + "BTN_CANCEL", Cancel);
            _p.OnClick(Id + "BTN_CLOSE", Cancel);
            root.RegisterCallback<GeometryChangedEvent>(_ => Relayout());

            // QA 3-2 #24: 창이 열린 채 Alt+Enter 로 화면 모드를 바꾸면 "화면 최대화" 칸도 맞춤 ([확인] 때 옛 값으로 되돌리지 않게). 씬이 바뀌어 창이 떨어지면 구독 해제
            Action<bool> onMode = null;
            onMode = full =>
            {
                if (_layer.panel == null) { OptHelpSettings.ScreenModeChanged -= onMode; return; }
                if (_edit != null && Visible) { _edit.Full = full; Refresh(); }
            };
            OptHelpSettings.ScreenModeChanged += onMode;

            // 창을 연 채 씬이 바뀌어(맵 이동 · 로그아웃) 창이 떨어지면 [취소]처럼 미리 듣기 값을 저장값으로 되돌림 (#23 점검 2026-12-01 — 예전엔 미리 들은 볼륨이 그대로 남았음)
            _layer.RegisterCallback<DetachFromPanelEvent>(_ => { if (Visible) Cancel(); });
        }

        // ------------------------------------------------------------------ 열기 · 닫기

        public void Open()
        {
            if (!_p.Loaded) { Debug.LogError("[GhostX] 설정 창 자료가 없어 열지 못함 (option.xml)"); return; }
            _edit = OptHelpSettings.Current.Clone();
            _edit.Camera = OptHelpSettings.LiveCamera;   // ` 키로 바꾼 지금 모드 (시작화면에선 저장값 — 피드백 #25)
            _openCamera = _edit.Camera;
            _layer.BringToFront();
            _layer.style.display = DisplayStyle.Flex;
            Relayout();
            Refresh();
            Debug.Log("[GhostX] 설정 창 열림");
        }

        void Ok()
        {
            OptHelpSettings.Save(_edit);
            _layer.style.display = DisplayStyle.None;
        }

        /// <summary>[취소] · 닫기 · ESC: 저장 없이 닫고 미리 반영한 값을 저장값으로 되돌림</summary>
        public void Cancel()
        {
            if (!Visible) return;
            _layer.style.display = DisplayStyle.None;
            var saved = OptHelpSettings.Current.Clone();
            saved.Camera = _openCamera;
            OptHelpSettings.Preview(saved);
        }

        int _openCamera;

        void Relayout()
        {
            float w = _root.layout.width, h = _root.layout.height;
            if (float.IsNaN(w) || w <= 0 || h <= 0) return;
            _p.Layout(w, h, MapUiKit.HudScale(h));
        }

        // ------------------------------------------------------------------ 값 → 화면

        void Changed()
        {
            OptHelpSettings.Preview(_edit);
            Refresh();
        }

        void Refresh()
        {
            if (_edit == null) return;
            _p.SetText(Id + "TXT_GRPQUALITY", OptHelpSettings.QualityText[_edit.Quality]);
            int si = Mathf.Max(0, Array.IndexOf(OptHelpSettings.ShadowValues, _edit.Shadow));
            _p.SetText(Id + "TXT_SHADOWOP", OptHelpSettings.ShadowText[si]);
            int vi = Mathf.Max(0, Array.IndexOf(OptHelpSettings.SightValues, _edit.Sight));
            _p.SetText(Id + "TXT_SIGHTOP", OptHelpSettings.SightText[vi]);
            _p.SetText(Id + "TXT_DISPLAY", OptHelpSettings.ResText(_edit));
            SetCheck("SPR_CHECK1", _edit.Full);
            SetCheck("SPR_TQUALITY", _edit.Texture);
            SetCheck("SPR_CHECKSILHTE", _edit.Silhouette);
            SetCheck("SPR_CHECK3", _edit.Tag);
            SetCheck("SPR_CHECK2", _edit.VSync);   // QA-51 수직동기
            _p.SetText(Id + "TXT_BGM", _edit.Music.ToString("0.00", CultureInfo.InvariantCulture));   // 원작 "%.2f"
            _p.SetText(Id + "TXT_EFTM", _edit.Sound.ToString("0.00", CultureInfo.InvariantCulture));
            _setBgm?.Invoke(_edit.Music);
            _setEft?.Invoke(_edit.Sound);
            if (_camText != null) _camText.text = OptHelpSettings.CameraText[Mathf.Clamp(_edit.Camera, 0, 2)];
        }

        void NextResolution()
        {
            var list = OptHelpSettings.Resolutions();
            int w = _edit.ResW > 0 ? _edit.ResW : Screen.width, h = _edit.ResH > 0 ? _edit.ResH : Screen.height;
            int i = list.IndexOf(new Vector2Int(w, h));
            var next = list[(i + 1) % list.Count];
            _edit.ResW = next.x; _edit.ResH = next.y;
            Refresh();   // 해상도는 [확인] 때 (원작도 [확인] 때 적용)
        }

        // ------------------------------------------------------------------ 체크 · 막대 · 카메라 줄

        static readonly string CheckSheet = HudArt.Key("petbank_01.png");

        void SetCheck(string id, bool on) =>
            _p.SetSprite(Id + id, on ? HudArt.Crop(CheckSheet, 201, 111, 215, 125) : HudArt.Crop(CheckSheet, 201, 125, 215, 139));

        /// <summary>체크 그림 · 그 줄의 글 그림 · 체크 틀을 누르면 바뀜 (원작 체크 = sprite 누름)</summary>
        void Check(string id, string[] also, Action toggle)
        {
            Action a = () => { toggle(); Changed(); };
            _p.OnClick(Id + id, a);
            foreach (var x in also) _p.OnClick(Id + x, a);
        }

        /// <summary>
        /// QA-51 「수직동기」 줄 (리메이크 — 메인 결정 2026-11-30): 원작 그래픽 묶음의 숨긴 "해상도 최적화" 칸(체크 SPR_CHECK2 · 틀 SPR_OPT103) 자리를 씀.
        /// 글 = 원작 글 그림과 같은 자리(322,224~415,241) · 같은 하늘색(0,255,255). 바꾸면 바로 미리 반영, [확인] 때 저장(다음 실행 유지)
        /// </summary>
        void VSyncRow()
        {
            var label = new Label("수직동기") { pickingMode = PickingMode.Position, enableRichText = false, focusable = false };
            _p.OptHelpAdd(label, 322, 222, 430, 243);
            label.style.fontSize = 16;
            label.style.color = new Color(0f, 1f, 1f);
            label.style.unityFontStyleAndWeight = FontStyle.Bold;
            label.style.unityTextAlign = TextAnchor.MiddleLeft;
            label.style.whiteSpace = WhiteSpace.NoWrap;
            label.style.paddingLeft = 0; label.style.paddingRight = 0; label.style.paddingTop = 0; label.style.paddingBottom = 0;
            label.style.marginLeft = 0; label.style.marginRight = 0; label.style.marginTop = 0; label.style.marginBottom = 0;
            Action toggle = () => { _edit.VSync = !_edit.VSync; Changed(); };
            label.RegisterCallback<PointerDownEvent>(e => { if (e.button != 0) return; toggle(); e.StopPropagation(); });
            Check("SPR_CHECK2", new[] { "SPR_OPT103" }, () => _edit.VSync = !_edit.VSync);
        }

        /// <summary>원작 scrollbar (200×13, 손잡이 13×13) — 0~1. 반환 = 값으로 손잡이 놓기</summary>
        Action<float> Scroll(int x, int y, Action<float> onChange)
        {
            const int W = 200, H = 13, T = 13;
            var track = new VisualElement { pickingMode = PickingMode.Position, focusable = false };
            _p.OptHelpAdd(track, x, y, x + W, y + H);
            var thumb = new VisualElement { pickingMode = PickingMode.Ignore };
            thumb.style.position = Position.Absolute;
            thumb.style.top = 0; thumb.style.width = T; thumb.style.height = T;
            track.Add(thumb);
            var states = new UnityEngine.Sprite[3];
            for (int i = 0; i < 3; i++) states[i] = HudArt.Crop(CheckSheet, 217, 111 + i * T, 230, 111 + (i + 1) * T);   // 보통 · 올림 · 누름
            bool over = false, down = false;
            void Paint() => OriginalPanel.OptHelpImage(thumb, states[down ? 2 : over ? 1 : 0] ?? states[0]);
            float ValueAt(float lx) => Mathf.Clamp01((lx - T * 0.5f) / (W - T));
            void Place(float v) => thumb.style.left = Mathf.Round(Mathf.Clamp01(v) * (W - T));
            track.RegisterCallback<PointerEnterEvent>(_ => { over = true; Paint(); });
            track.RegisterCallback<PointerLeaveEvent>(_ => { over = false; Paint(); });
            track.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 0) return;
                down = true; Paint();
                track.CapturePointer(e.pointerId);
                var v = ValueAt(e.localPosition.x); Place(v); onChange(v);
                e.StopPropagation();
            });
            track.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (!down || !track.HasPointerCapture(e.pointerId)) return;
                var v = ValueAt(e.localPosition.x); Place(v); onChange(v);
                e.StopPropagation();
            });
            track.RegisterCallback<PointerUpEvent>(e =>
            {
                if (!down) return;
                down = false; Paint();
                if (track.HasPointerCapture(e.pointerId)) track.ReleasePointer(e.pointerId);
                e.StopPropagation();
            });
            Paint();
            return Place;
        }

        /// <summary>카메라 모드 줄 (리메이크): 원작 콤보 바탕 BGLIST(petbank_01 752,271 179×32) + 콤보 단추(233,93 26×26 × 4상태) + 글 18pt</summary>
        void CameraRow()
        {
            var bg = new VisualElement { pickingMode = PickingMode.Ignore };
            _p.OptHelpAdd(bg, 23, 573, 202, 605);
            OriginalPanel.OptHelpImage(bg, HudArt.Crop(CheckSheet, 752, 271, 931, 303));
            _camText = new Label { pickingMode = PickingMode.Ignore, enableRichText = false };
            _p.OptHelpAdd(_camText, 35, 579, 185, 599);
            _camText.style.fontSize = 18;
            _camText.style.color = Color.white;
            _camText.style.unityTextAlign = TextAnchor.MiddleLeft;
            _camText.style.whiteSpace = WhiteSpace.NoWrap;
            _camText.style.paddingLeft = 0; _camText.style.paddingRight = 0; _camText.style.paddingTop = 0; _camText.style.paddingBottom = 0;
            _camText.style.marginLeft = 0; _camText.style.marginRight = 0; _camText.style.marginTop = 0; _camText.style.marginBottom = 0;

            var btn = new VisualElement { pickingMode = PickingMode.Position, focusable = false };
            _p.OptHelpAdd(btn, 206, 576, 232, 602);
            var st = new UnityEngine.Sprite[3];
            for (int i = 0; i < 3; i++) st[i] = HudArt.Crop(CheckSheet, 233, 93 + i * 26, 259, 93 + (i + 1) * 26);
            bool over = false, down = false;
            void Paint() => OriginalPanel.OptHelpImage(btn, st[down && over ? 2 : over ? 1 : 0] ?? st[0]);
            btn.RegisterCallback<PointerEnterEvent>(_ => { over = true; Paint(); });
            btn.RegisterCallback<PointerLeaveEvent>(_ => { over = false; down = false; Paint(); });
            btn.RegisterCallback<PointerDownEvent>(e => { if (e.button != 0) return; down = true; Paint(); e.StopPropagation(); });
            btn.RegisterCallback<PointerUpEvent>(e =>
            {
                bool click = down && over;
                down = false; Paint();
                if (click) { _edit.Camera = (_edit.Camera + 1) % 3; Changed(); }
                e.StopPropagation();
            });
            Paint();
        }
    }
}
