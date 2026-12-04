using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 인게임 리포트 창 (사용자 요청 2026-12-04 — 원작에 없는 리메이크 기능, TownController.Report).
    /// [리포트] 를 누른 순간 화면을 찍은 뒤 뜸: 자동 제목(읽기만) · 본문 입력칸 · [보내기] [취소]. Esc = 취소.
    /// 모양 = 인게임 리메이크 HUD 판과 같은 계열(튜토리얼 안내 판 TutorialGuidePanel — 어두운 남색 반투명 0.78 + 왼쪽 청록 세로 줄 · 위아래 가는 청록 선, 도현체 흰 글자 + 외곽선).
    /// 열려 있는 동안 화면 전체를 덮는 투명 층이 클릭을 받아(뒤 월드 · 창이 안 눌림), 키 잠금은 TownHud.TypingSources(창이 보이는 동안 내내)로.
    /// </summary>
    public sealed class ReportPanel
    {
        static readonly Color PanelBg = new Color(0.02f, 0.05f, 0.09f, 0.92f);
        static readonly Color Neon = new Color(0.22f, 0.88f, 0.84f, 1f);
        static readonly Color FieldBg = new Color(0f, 0f, 0f, 0.45f);

        readonly VisualElement _layer, _box;
        readonly Label _title, _status;
        readonly TextField _text;
        readonly Button _send, _cancel;
        bool _busy;

        /// <summary>[보내기] — 사용자가 쓴 본문</summary>
        public Action<string> OnSend;
        /// <summary>[취소] · Esc</summary>
        public Action OnCancel;

        public bool Visible => _layer.style.display == DisplayStyle.Flex;

        public ReportPanel(VisualElement root)
        {
            _layer = new VisualElement { name = "report-layer", pickingMode = PickingMode.Position };
            var ls = _layer.style;
            ls.position = Position.Absolute;
            ls.left = 0; ls.top = 0; ls.right = 0; ls.bottom = 0;
            ls.alignItems = Align.Center;
            ls.justifyContent = Justify.Center;
            ls.display = DisplayStyle.None;
            root.Add(_layer);

            _box = new VisualElement { name = "report-box", pickingMode = PickingMode.Position };
            var s = _box.style;
            s.width = 560;
            s.backgroundColor = PanelBg;
            s.borderTopLeftRadius = s.borderTopRightRadius = s.borderBottomLeftRadius = s.borderBottomRightRadius = 2;
            s.borderLeftWidth = 3; s.borderTopWidth = 1; s.borderBottomWidth = 1; s.borderRightWidth = 0;
            s.borderLeftColor = Neon;
            s.borderTopColor = new Color(Neon.r, Neon.g, Neon.b, 0.55f);
            s.borderBottomColor = new Color(Neon.r, Neon.g, Neon.b, 0.25f);
            s.paddingLeft = 18; s.paddingRight = 16; s.paddingTop = 14; s.paddingBottom = 14;
            _layer.Add(_box);

            var head = MakeLabel("리포트", 22, Neon);
            head.style.marginBottom = 8;
            _box.Add(head);
            _title = MakeLabel("", 16, new Color(0.85f, 0.88f, 0.92f));
            _title.style.whiteSpace = WhiteSpace.Normal;
            _title.style.marginBottom = 8;
            _box.Add(_title);

            _text = new TextField { multiline = true, maxLength = GhostX.Shared.Rules.ReportRules.UserTextMax };
            _text.style.height = 170;
            _text.style.fontSize = 17;
            _text.style.whiteSpace = WhiteSpace.Normal;
            _text.style.marginLeft = 0; _text.style.marginRight = 0;
            var input = _text.Q(TextField.textInputUssName);
            if (input != null)
            {
                input.style.backgroundColor = FieldBg;
                input.style.color = Color.white;
                input.style.borderTopColor = input.style.borderBottomColor = input.style.borderLeftColor = input.style.borderRightColor = new Color(Neon.r, Neon.g, Neon.b, 0.35f);
                input.style.unityTextAlign = TextAnchor.UpperLeft;
            }
            _text.textEdition.placeholder = "무엇이 문제였는지 적어 주세요 (비워 두면 스크린샷만)";
            _box.Add(_text);

            _status = MakeLabel("", 15, UiKit.Dim);
            _status.style.whiteSpace = WhiteSpace.Normal;
            _status.style.marginTop = 6;
            _status.text = "스크린샷 1장과 진단 정보 · 최근 로그가 함께 피드백 게시판(QA)에 올라갑니다.";
            _box.Add(_status);

            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.justifyContent = Justify.FlexEnd;
            row.style.marginTop = 10;
            _send = MakeButton("보내기", () => { if (!_busy) OnSend?.Invoke(_text.value ?? ""); }, true);
            _cancel = MakeButton("취소", () => { if (!_busy) OnCancel?.Invoke(); }, false);
            _cancel.style.marginLeft = 8;
            row.Add(_send);
            row.Add(_cancel);
            _box.Add(row);
            UiKit.SetKoreanFont(_layer);
        }

        static Label MakeLabel(string text, int size, Color color)
        {
            var l = new Label(text) { pickingMode = PickingMode.Ignore };
            l.style.fontSize = size;
            l.style.color = color;
            l.style.unityTextOutlineColor = new Color(0f, 0f, 0f, 0.85f);
            l.style.unityTextOutlineWidth = 1f;
            return l;
        }

        static Button MakeButton(string text, Action click, bool primary)
        {
            var b = new Button(click) { text = text, focusable = false };
            var s = b.style;
            s.width = 110; s.height = 36;
            s.fontSize = 18;
            s.color = Color.white;
            s.backgroundColor = primary ? new Color(Neon.r * 0.35f, Neon.g * 0.35f, Neon.b * 0.35f, 0.95f) : new Color(0.08f, 0.1f, 0.14f, 0.95f);
            s.borderTopLeftRadius = s.borderTopRightRadius = s.borderBottomLeftRadius = s.borderBottomRightRadius = 2;
            s.borderLeftWidth = s.borderRightWidth = s.borderTopWidth = s.borderBottomWidth = 1;
            var bc = new Color(Neon.r, Neon.g, Neon.b, primary ? 0.9f : 0.45f);
            s.borderLeftColor = s.borderRightColor = s.borderTopColor = s.borderBottomColor = bc;
            s.unityTextOutlineColor = new Color(0f, 0f, 0f, 0.85f);
            s.unityTextOutlineWidth = 1f;
            s.marginLeft = s.marginRight = s.marginTop = s.marginBottom = 0;
            return b;
        }

        /// <summary>창 열기 — 제목 = 찍은 순간의 자동 제목. 본문 칸 비우고 포커스</summary>
        public void Open(string title)
        {
            _busy = false;
            _send.SetEnabled(true); _cancel.SetEnabled(true);
            _title.text = "제목: " + title;
            _status.style.color = UiKit.Dim;
            _status.text = "스크린샷 1장과 진단 정보 · 최근 로그가 함께 피드백 게시판(QA)에 올라갑니다.";
            _text.SetValueWithoutNotify("");
            _text.SelectRange(0, 0);   // 값만 비우면 커서가 옛 길이에 남아 한글 입력 예외 (TownHud.ClearChatInput 과 같은 이유)
            Relayout();
            _layer.style.display = DisplayStyle.Flex;
            _layer.BringToFront();
            _text.schedule.Execute(() => { if (Visible) _text.Focus(); });
        }

        public void Close()
        {
            _busy = false;
            _text.Blur();
            _layer.style.display = DisplayStyle.None;
        }

        /// <summary>보내는 중 — 단추 잠금 · 안내</summary>
        public void SetBusy(string text)
        {
            _busy = true;
            _send.SetEnabled(false); _cancel.SetEnabled(false);
            _status.style.color = UiKit.Dim;
            _status.text = text;
        }

        /// <summary>실패 — 창은 둔 채(쓴 글 그대로) 단추 풀고 이유 (위 알림과 같이)</summary>
        public void SetFailed(string text)
        {
            _busy = false;
            _send.SetEnabled(true); _cancel.SetEnabled(true);
            _status.style.color = UiKit.Error;
            _status.text = text;
        }

        /// <summary>화면 높이 1080 기준 배율 (원작 HUD OriginalHud 와 같은 기준)</summary>
        void Relayout()
        {
            float h = _layer.parent != null ? _layer.parent.resolvedStyle.height : 1080f;
            float k = float.IsNaN(h) || h <= 0 ? 1f : Mathf.Clamp(h / 1080f, 0.75f, 2f);
            _box.style.scale = new Scale(new Vector3(k, k, 1f));
        }

        /// <summary>매 프레임 (TownController.UpdateReport): Esc = 취소</summary>
        public void Tick()
        {
            if (!Visible || _busy) return;
            var kb = Keyboard.current;
            if (kb != null && kb.escapeKey.wasPressedThisFrame) OnCancel?.Invoke();
        }
    }
}
