using System.Collections.Generic;
using GhostX.Client.UI;
using GhostX.Client.View;
using GhostX.Shared.Net;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 마을 화면 UI: 왼쪽 아래 채팅창(최근 50줄, Enter 로 입력·전송, 전체 채널), 시스템 알림(노란 글씨),
    /// 캐릭터 머리 위 이름표, 오른쪽 위 접속 정보.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class TownHud : MonoBehaviour
    {
        public const int MaxLines = 50;

        public Camera Cam;
        /// <summary>채팅 전송 (TownController 가 연결)</summary>
        public System.Action<string> OnSendChat;

        VisualElement _root, _tagLayer;
        ScrollView _log;
        TextField _input;
        Label _info;
        bool _typing;
        readonly Dictionary<CharacterView, Label> _tags = new Dictionary<CharacterView, Label>();

        public bool IsTyping => _typing;

        void Start() => EnsureBuilt();

        /// <summary>UI 만들기 — 다른 컴포넌트의 Start 가 먼저 불러도 되게 처음 쓸 때 만든다</summary>
        void EnsureBuilt()
        {
            if (_log != null) return;
            _root = GetComponent<UIDocument>().rootVisualElement;
            _root.Clear();
            _root.pickingMode = PickingMode.Ignore;
            UiKit.SetKoreanFont(_root);

            _tagLayer = new VisualElement { pickingMode = PickingMode.Ignore };
            _tagLayer.style.position = Position.Absolute;
            _tagLayer.style.left = 0; _tagLayer.style.top = 0; _tagLayer.style.right = 0; _tagLayer.style.bottom = 0;
            _root.Add(_tagLayer);

            var chat = new VisualElement();
            chat.style.position = Position.Absolute;
            chat.style.left = 12; chat.style.bottom = 12; chat.style.width = 460;
            chat.style.backgroundColor = new Color(0f, 0f, 0f, 0.45f);
            chat.style.borderTopLeftRadius = 6; chat.style.borderTopRightRadius = 6; chat.style.borderBottomLeftRadius = 6; chat.style.borderBottomRightRadius = 6;
            chat.style.paddingLeft = 8; chat.style.paddingRight = 8; chat.style.paddingTop = 6; chat.style.paddingBottom = 6;
            _root.Add(chat);

            _log = new ScrollView(ScrollViewMode.Vertical);
            _log.style.height = 180;
            _log.style.fontSize = 14;
            chat.Add(_log);

            _input = new TextField { maxLength = 100 };
            _input.textEdition.placeholder = "Enter 로 채팅 (전체)";
            _input.RegisterCallback<FocusInEvent>(_ => _typing = true);
            _input.RegisterCallback<FocusOutEvent>(_ => _typing = false);
            _input.RegisterCallback<KeyDownEvent>(OnInputKey, TrickleDown.TrickleDown);
            chat.Add(_input);

            _info = new Label();
            _info.style.position = Position.Absolute;
            _info.style.right = 12; _info.style.top = 10;
            _info.style.color = UiKit.Dim;
            _info.style.fontSize = 13;
            _root.Add(_info);
        }

        void OnInputKey(KeyDownEvent e)
        {
            if (e.keyCode != KeyCode.Return && e.keyCode != KeyCode.KeypadEnter) return;
            var text = _input.value?.Trim();
            if (!string.IsNullOrEmpty(text)) OnSendChat?.Invoke(text);
            _input.SetValueWithoutNotify("");
            _input.Blur();
            e.StopPropagation();
        }

        void Update()
        {
            if (_input == null) return;
            // 입력 중이 아닐 때 Enter → 채팅 입력칸으로
            var kb = Keyboard.current;
            if (kb != null && !_typing && kb.enterKey.wasPressedThisFrame) _input.Focus();
            if (kb != null && _typing && kb.escapeKey.wasPressedThisFrame) _input.Blur();
        }

        void LateUpdate()
        {
            if (Cam == null || _root == null || _root.panel == null) return;
            foreach (var kv in _tags)
            {
                var v = kv.Key;
                if (v == null) continue;
                var world = v.transform.position + Vector3.up * v.NameHeight;
                var inFront = Vector3.Dot(Cam.transform.forward, world - Cam.transform.position) > 0f;
                kv.Value.style.display = inFront ? DisplayStyle.Flex : DisplayStyle.None;
                if (!inFront) continue;
                var p = RuntimePanelUtils.CameraTransformWorldToPanel(_root.panel, world, Cam);
                kv.Value.style.left = p.x - 80;
                kv.Value.style.top = p.y - 12;
            }
        }

        public void SetInfo(string text) { EnsureBuilt(); _info.text = text; }

        public void AddTag(CharacterView v, bool self)
        {
            EnsureBuilt();
            var l = new Label(v.DisplayName) { pickingMode = PickingMode.Ignore };
            l.style.position = Position.Absolute;
            l.style.width = 160;
            l.style.unityTextAlign = TextAnchor.MiddleCenter;
            l.style.color = self ? new Color(0.6f, 0.95f, 0.6f) : Color.white;
            l.style.fontSize = 14;
            l.style.unityTextOutlineColor = Color.black;
            l.style.unityTextOutlineWidth = 1f;
            _tagLayer.Add(l);
            _tags[v] = l;
        }

        public void RemoveTag(CharacterView v)
        {
            if (v != null && _tags.TryGetValue(v, out var l)) { l.RemoveFromHierarchy(); _tags.Remove(v); }
        }

        public void AddChat(S2C_ChatBroadcast c) => AddLine($"{c.SenderName}: {c.Text}", UiKit.Text);

        public void AddNotice(string text) => AddLine(text, UiKit.Notice);

        /// <summary>남이 보낸 &lt;태그&gt; 가 서식으로 먹히지 않게 서식 해석 끔</summary>
        void AddLine(string text, Color color)
        {
            EnsureBuilt();
            var l = new Label(text) { enableRichText = false };
            l.style.whiteSpace = WhiteSpace.Normal;
            l.style.color = color;
            _log.Add(l);
            while (_log.contentContainer.childCount > MaxLines) _log.contentContainer.RemoveAt(0);
            _log.schedule.Execute(() => _log.scrollOffset = new Vector2(0, float.MaxValue));
        }
    }
}
