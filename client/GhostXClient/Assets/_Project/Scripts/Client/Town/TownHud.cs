using System;
using System.Collections.Generic;
using GhostX.Client.Net;
using GhostX.Client.UI;
using GhostX.Client.View;
using GhostX.Shared.Net;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace GhostX.Client.Town
{
    public enum TagStyle { Self, Player, Party, Monster }

    /// <summary>
    /// 필드(마을·던전) 화면 UI.
    /// 왼쪽 위 내 정보(HP·MP), 그 아래 파티창, 위 가운데 선택 대상, 아래 가운데 스킬 바 + 경험치 바,
    /// 왼쪽 아래 채팅(전체/파티), 오른쪽 위 접속 정보·던전 버튼, 가운데 알림 배너·초대 창·부활 창,
    /// 머리 위 이름표(몬스터·파티원은 HP 바), 데미지 숫자.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class TownHud : MonoBehaviour
    {
        public const int MaxLines = 50;
        static readonly Color HpColor = new Color(0.85f, 0.22f, 0.22f);
        static readonly Color MpColor = new Color(0.25f, 0.45f, 0.95f);
        static readonly Color ExpColor = new Color(0.95f, 0.8f, 0.25f);
        static readonly Color PartyColor = new Color(0.55f, 0.8f, 1f);
        static readonly Color BarBg = new Color(0f, 0f, 0f, 0.55f);

        public Camera Cam;

        // ---- TownController 가 연결하는 동작 ----
        public Action<ChatChannel, string> OnSendChat;
        public Action OnInviteTarget;
        public Action<long, bool> OnInviteAnswer;
        public Action OnPartyLeave;
        public Action<long> OnPartyKick;
        public Action OnDungeonEnter;
        public Action OnDungeonLeave;
        public Action<bool> OnRevive;

        VisualElement _root, _tagLayer, _fxLayer;
        ScrollView _log;
        TextField _input;
        Button _channelBtn;
        ChatChannel _channel = ChatChannel.World;
        Label _info, _banner;
        float _bannerLeft;
        bool _typing;

        // 내 정보
        Label _selfName;
        Bar _selfHp, _selfMp, _exp;
        // 대상
        VisualElement _targetFrame;
        Label _targetName;
        Bar _targetHp;
        Button _inviteBtn;
        // 스킬 바
        readonly List<VisualElement> _cdMasks = new List<VisualElement>();
        // 파티
        VisualElement _partyBox;
        // 팝업
        VisualElement _invitePopup, _revivePopup;
        Label _inviteText;
        Button _reviveHere;
        long _inviterId;
        float _inviteLeft;
        // 던전
        Button _dungeonBtn;

        sealed class Tag
        {
            public VisualElement Box;
            public Label Name;
            public Bar Hp;
        }
        readonly Dictionary<CharacterView, Tag> _tags = new Dictionary<CharacterView, Tag>();

        sealed class Floater
        {
            public Label L;
            public Vector3 World;
            public float Age, Life;
        }
        readonly List<Floater> _floaters = new List<Floater>();

        /// <summary>HP·MP·경험치 바 (배경 + 채움 + 글자)</summary>
        sealed class Bar
        {
            public VisualElement Root, Fill;
            public Label Text;

            public Bar(float width, float height, Color color, bool withText)
            {
                Root = new VisualElement { pickingMode = PickingMode.Ignore };
                Root.style.width = width; Root.style.height = height;
                Root.style.backgroundColor = BarBg;
                Root.style.marginTop = 2;
                Fill = new VisualElement { pickingMode = PickingMode.Ignore };
                Fill.style.height = Length.Percent(100);
                Fill.style.width = Length.Percent(100);
                Fill.style.backgroundColor = color;
                Root.Add(Fill);
                if (withText)
                {
                    Text = new Label { pickingMode = PickingMode.Ignore };
                    Text.style.position = Position.Absolute;
                    Text.style.left = 0; Text.style.right = 0; Text.style.top = -2;
                    Text.style.unityTextAlign = TextAnchor.MiddleCenter;
                    Text.style.fontSize = Mathf.Max(10, height - 3);
                    Text.style.color = Color.white;
                    Root.Add(Text);
                }
            }

            public void Set(float cur, float max, string text = null)
            {
                var f = max > 0 ? Mathf.Clamp01(cur / max) : 0f;
                Fill.style.width = Length.Percent(f * 100f);
                if (Text != null) Text.text = text ?? $"{Mathf.Max(0, Mathf.RoundToInt(cur))} / {Mathf.RoundToInt(max)}";
            }
        }

        public bool IsTyping => _typing;

        /// <summary>다른 창(가방 등)을 붙일 UI 뿌리</summary>
        public VisualElement UiRoot { get { EnsureBuilt(); return _root; } }

        // ---- 바닥 드롭 이름표 (개체 이름표와 같은 방식, CharacterView 가 아닌 Transform 기준) ----
        sealed class WorldLabel
        {
            public Label L;
            public float Height;
        }
        readonly Dictionary<Transform, WorldLabel> _worldLabels = new Dictionary<Transform, WorldLabel>();

        public void AddWorldLabel(Transform t, string text, Color color, float height)
        {
            EnsureBuilt();
            if (t == null || _worldLabels.ContainsKey(t)) return;
            var l = new Label(text) { pickingMode = PickingMode.Ignore, enableRichText = false };
            l.style.position = Position.Absolute;
            l.style.width = 180;
            l.style.unityTextAlign = TextAnchor.MiddleCenter;
            l.style.fontSize = 12;
            l.style.color = color;
            l.style.unityTextOutlineColor = Color.black;
            l.style.unityTextOutlineWidth = 1f;
            _tagLayer.Add(l);
            _worldLabels[t] = new WorldLabel { L = l, Height = height };
        }

        public void SetWorldLabel(Transform t, string text, Color color)
        {
            if (t == null || !_worldLabels.TryGetValue(t, out var w)) return;
            w.L.text = text;
            w.L.style.color = color;
        }

        public void RemoveWorldLabel(Transform t)
        {
            if (t == null || !_worldLabels.TryGetValue(t, out var w)) return;
            w.L.RemoveFromHierarchy();
            _worldLabels.Remove(t);
        }

        /// <summary>던전 입장 버튼: 마을에서는 포털 가까이일 때만 켬 (던전 안의 '나가기' 는 항상)</summary>
        public void SetDungeonEnabled(bool enabled, string hint)
        {
            EnsureBuilt();
            _dungeonBtn.SetEnabled(enabled || _inDungeon);
            _dungeonBtn.tooltip = enabled || _inDungeon ? "" : hint;
        }

        void Start() => EnsureBuilt();

        /// <summary>UI 만들기 — 다른 컴포넌트의 Start 가 먼저 불러도 되게 처음 쓸 때 만든다</summary>
        void EnsureBuilt()
        {
            if (_log != null) return;
            _root = GetComponent<UIDocument>().rootVisualElement;
            _root.Clear();
            _root.pickingMode = PickingMode.Ignore;
            UiKit.SetKoreanFont(_root);

            _tagLayer = Layer();
            _fxLayer = Layer();

            BuildChat();
            BuildSelfFrame();
            BuildTargetFrame();
            BuildSkillBar();
            BuildTopRight();
            BuildPopups();

            _banner = new Label { pickingMode = PickingMode.Ignore };
            _banner.style.position = Position.Absolute;
            _banner.style.left = 0; _banner.style.right = 0; _banner.style.top = Length.Percent(28);
            _banner.style.unityTextAlign = TextAnchor.MiddleCenter;
            _banner.style.fontSize = 34;
            _banner.style.unityFontStyleAndWeight = FontStyle.Bold;
            _banner.style.unityTextOutlineColor = Color.black;
            _banner.style.unityTextOutlineWidth = 1.5f;
            _banner.style.display = DisplayStyle.None;
            _root.Add(_banner);
        }

        VisualElement Layer()
        {
            var l = new VisualElement { pickingMode = PickingMode.Ignore };
            l.style.position = Position.Absolute;
            l.style.left = 0; l.style.top = 0; l.style.right = 0; l.style.bottom = 0;
            _root.Add(l);
            return l;
        }

        static VisualElement Box(float width)
        {
            var b = new VisualElement();
            b.style.position = Position.Absolute;
            b.style.width = width;
            b.style.backgroundColor = new Color(0f, 0f, 0f, 0.5f);
            b.style.paddingLeft = 8; b.style.paddingRight = 8; b.style.paddingTop = 6; b.style.paddingBottom = 6;
            b.style.borderTopLeftRadius = 6; b.style.borderTopRightRadius = 6; b.style.borderBottomLeftRadius = 6; b.style.borderBottomRightRadius = 6;
            b.style.color = UiKit.Text;
            return b;
        }

        void BuildChat()
        {
            var chat = Box(460);
            chat.style.left = 12; chat.style.bottom = 40;
            _root.Add(chat);

            _log = new ScrollView(ScrollViewMode.Vertical);
            _log.style.height = 170;
            _log.style.fontSize = 14;
            chat.Add(_log);

            var row = UiKit.Row();
            chat.Add(row);
            _channelBtn = new Button(ToggleChannel) { text = "전체" };
            _channelBtn.style.width = 52; _channelBtn.style.height = 24; _channelBtn.style.marginRight = 4;
            row.Add(_channelBtn);
            _input = new TextField { maxLength = 100 };
            _input.style.flexGrow = 1;
            _input.textEdition.placeholder = "Enter 로 채팅 · /p 파티";
            _input.RegisterCallback<FocusInEvent>(_ => _typing = true);
            _input.RegisterCallback<FocusOutEvent>(_ => _typing = false);
            _input.RegisterCallback<KeyDownEvent>(OnInputKey, TrickleDown.TrickleDown);
            row.Add(_input);
        }

        void ToggleChannel()
        {
            _channel = _channel == ChatChannel.World ? ChatChannel.Party : ChatChannel.World;
            _channelBtn.text = _channel == ChatChannel.World ? "전체" : "파티";
        }

        void BuildSelfFrame()
        {
            var f = Box(250);
            f.style.left = 12; f.style.top = 10;
            _root.Add(f);
            _selfName = new Label();
            _selfName.style.fontSize = 15;
            _selfName.style.unityFontStyleAndWeight = FontStyle.Bold;
            f.Add(_selfName);
            _selfHp = new Bar(234, 16, HpColor, true);
            _selfMp = new Bar(234, 12, MpColor, true);
            f.Add(_selfHp.Root);
            f.Add(_selfMp.Root);

            _partyBox = Box(250);
            _partyBox.style.left = 12; _partyBox.style.top = 92;
            _partyBox.style.display = DisplayStyle.None;
            _root.Add(_partyBox);

            // 경험치 바 (화면 아래 끝)
            _exp = new Bar(100, 10, ExpColor, true);
            _exp.Root.style.position = Position.Absolute;
            _exp.Root.style.left = 0; _exp.Root.style.right = 0; _exp.Root.style.bottom = 0;
            _exp.Root.style.width = StyleKeyword.Auto;
            _root.Add(_exp.Root);
        }

        void BuildTargetFrame()
        {
            _targetFrame = Box(300);
            _targetFrame.style.left = Length.Percent(50);
            _targetFrame.style.translate = new Translate(Length.Percent(-50), 0);
            _targetFrame.style.top = 10;
            _targetFrame.style.display = DisplayStyle.None;
            _root.Add(_targetFrame);
            _targetName = new Label();
            _targetName.style.unityTextAlign = TextAnchor.MiddleCenter;
            _targetFrame.Add(_targetName);
            _targetHp = new Bar(284, 14, HpColor, true);
            _targetFrame.Add(_targetHp.Root);
            _inviteBtn = new Button(() => OnInviteTarget?.Invoke()) { text = "파티 초대" };
            _inviteBtn.style.height = 24; _inviteBtn.style.marginTop = 4;
            _targetFrame.Add(_inviteBtn);
        }

        void BuildSkillBar()
        {
            var bar = new VisualElement();
            bar.style.position = Position.Absolute;
            bar.style.left = Length.Percent(50);
            bar.style.translate = new Translate(Length.Percent(-50), 0);
            bar.style.bottom = 18;
            bar.style.flexDirection = FlexDirection.Row;
            _root.Add(bar);
            _skillBar = bar;
        }

        VisualElement _skillBar;

        /// <summary>스킬 칸 (키 번호·이름·MP). 쿨타임은 SetCooldown 으로 칸 위에 어두운 막</summary>
        public void SetSkills(IList<(string Key, string Name, int Mp)> skills)
        {
            EnsureBuilt();
            _skillBar.Clear();
            _cdMasks.Clear();
            foreach (var s in skills)
            {
                var slot = new VisualElement();
                slot.style.width = 74; slot.style.height = 58;
                slot.style.marginLeft = 3; slot.style.marginRight = 3;
                slot.style.backgroundColor = new Color(0.1f, 0.11f, 0.14f, 0.85f);
                slot.style.borderTopWidth = 1; slot.style.borderBottomWidth = 1; slot.style.borderLeftWidth = 1; slot.style.borderRightWidth = 1;
                var bc = new Color(0.4f, 0.42f, 0.48f);
                slot.style.borderTopColor = bc; slot.style.borderBottomColor = bc; slot.style.borderLeftColor = bc; slot.style.borderRightColor = bc;
                var key = new Label(s.Key) { pickingMode = PickingMode.Ignore };
                key.style.fontSize = 11; key.style.color = UiKit.Notice; key.style.marginLeft = 3;
                var name = new Label(s.Name) { pickingMode = PickingMode.Ignore };
                name.style.unityTextAlign = TextAnchor.MiddleCenter; name.style.fontSize = 13; name.style.color = UiKit.Text;
                var mp = new Label(s.Mp > 0 ? $"MP {s.Mp}" : "") { pickingMode = PickingMode.Ignore };
                mp.style.unityTextAlign = TextAnchor.MiddleCenter; mp.style.fontSize = 10; mp.style.color = MpColor;
                slot.Add(key); slot.Add(name); slot.Add(mp);
                var mask = new VisualElement { pickingMode = PickingMode.Ignore };
                mask.style.position = Position.Absolute;
                mask.style.left = 0; mask.style.right = 0; mask.style.bottom = 0;
                mask.style.height = Length.Percent(0);
                mask.style.backgroundColor = new Color(0f, 0f, 0f, 0.65f);
                slot.Add(mask);
                _cdMasks.Add(mask);
                _skillBar.Add(slot);
            }
        }

        /// <summary>쿨타임 남은 비율 0~1 (1 = 방금 씀)</summary>
        public void SetCooldown(int index, float remainFrac)
        {
            if (index < 0 || index >= _cdMasks.Count) return;
            _cdMasks[index].style.height = Length.Percent(Mathf.Clamp01(remainFrac) * 100f);
        }

        void BuildTopRight()
        {
            _info = new Label();
            _info.style.position = Position.Absolute;
            _info.style.right = 12; _info.style.top = 10;
            _info.style.color = UiKit.Dim;
            _info.style.fontSize = 13;
            _root.Add(_info);

            _dungeonBtn = new Button(OnDungeonButton) { text = "던전 입장" };
            _dungeonBtn.style.position = Position.Absolute;
            _dungeonBtn.style.right = 12; _dungeonBtn.style.top = 34;
            _dungeonBtn.style.width = 120; _dungeonBtn.style.height = 32;
            _dungeonBtn.AddToClassList("gx-primary");
            _root.Add(_dungeonBtn);
        }

        bool _inDungeon;

        void OnDungeonButton()
        {
            if (_inDungeon) OnDungeonLeave?.Invoke();
            else OnDungeonEnter?.Invoke();
        }

        /// <summary>마을이면 "던전 입장", 던전이면 "던전 나가기"</summary>
        public void SetDungeonMode(bool inDungeon)
        {
            EnsureBuilt();
            _inDungeon = inDungeon;
            _dungeonBtn.text = inDungeon ? "던전 나가기" : "던전 입장";
        }

        void BuildPopups()
        {
            var center = UiKit.Center(_root);
            center.pickingMode = PickingMode.Ignore;

            _invitePopup = UiKit.Panel(340);
            _invitePopup.style.display = DisplayStyle.None;
            _invitePopup.style.marginBottom = 260;
            _inviteText = UiKit.Line("");
            _invitePopup.Add(_inviteText);
            var row = UiKit.Row();
            var yes = UiKit.Btn("수락", () => AnswerInvite(true), primary: true);
            var no = UiKit.Btn("거절", () => AnswerInvite(false));
            yes.style.flexGrow = 1; no.style.flexGrow = 1; no.style.marginLeft = 6;
            row.Add(yes); row.Add(no);
            _invitePopup.Add(row);
            center.Add(_invitePopup);

            _revivePopup = UiKit.Panel(320);
            _revivePopup.style.display = DisplayStyle.None;
            _revivePopup.Add(UiKit.Title("쓰러졌습니다"));
            _revivePopup.Add(UiKit.Line("HP 50% 로 다시 일어납니다. 경험치는 잃지 않습니다.", UiKit.Dim));
            _revivePopup.Add(UiKit.Btn("마을에서 부활", () => { HideRevive(); OnRevive?.Invoke(true); }, primary: true));
            _reviveHere = UiKit.Btn("던전 입구에서 부활", () => { HideRevive(); OnRevive?.Invoke(false); });
            _revivePopup.Add(_reviveHere);
            center.Add(_revivePopup);
        }

        void AnswerInvite(bool accept)
        {
            _invitePopup.style.display = DisplayStyle.None;
            if (_inviterId != 0) OnInviteAnswer?.Invoke(_inviterId, accept);
            _inviterId = 0;
        }

        // ------------------------------------------------------------------ 입력

        void OnInputKey(KeyDownEvent e)
        {
            if (e.keyCode != KeyCode.Return && e.keyCode != KeyCode.KeypadEnter) return;
            var text = _input.value?.Trim();
            if (!string.IsNullOrEmpty(text))
            {
                var ch = _channel;
                if (text.StartsWith("/p ") || text.StartsWith("/P ")) { ch = ChatChannel.Party; text = text.Substring(3).Trim(); }
                else if (text.StartsWith("/a ") || text.StartsWith("/A ")) { ch = ChatChannel.World; text = text.Substring(3).Trim(); }
                if (text.Length > 0) OnSendChat?.Invoke(ch, text);
            }
            _input.SetValueWithoutNotify("");
            _input.Blur();
            e.StopPropagation();
        }

        /// <summary>화면 좌표(아래가 0)가 UI 위인지 — 그때는 월드 클릭(대상 선택)을 하지 않음</summary>
        public bool IsPointerOverUi(Vector2 screen)
        {
            if (_root == null || _root.panel == null) return false;
            var p = RuntimePanelUtils.ScreenToPanel(_root.panel, new Vector2(screen.x, Screen.height - screen.y));
            var picked = _root.panel.Pick(p);
            return picked != null && picked != _root;
        }

        void Update()
        {
            if (_input == null) return;
            var kb = Keyboard.current;
            if (kb != null && !_typing && kb.enterKey.wasPressedThisFrame) _input.Focus();
            if (kb != null && _typing && kb.escapeKey.wasPressedThisFrame) _input.Blur();

            if (_bannerLeft > 0f)
            {
                _bannerLeft -= Time.deltaTime;
                _banner.style.opacity = Mathf.Clamp01(_bannerLeft / 0.6f);
                if (_bannerLeft <= 0f) _banner.style.display = DisplayStyle.None;
            }
            if (_inviteLeft > 0f)
            {
                _inviteLeft -= Time.deltaTime;
                if (_inviteLeft <= 0f) { _invitePopup.style.display = DisplayStyle.None; _inviterId = 0; }
            }
        }

        void LateUpdate()
        {
            if (Cam == null || _root == null || _root.panel == null) return;
            foreach (var kv in _tags)
            {
                var v = kv.Key;
                if (v == null) continue;
                var world = v.transform.position + Vector3.up * v.NameHeight;
                bool show = !v.IsDead && Vector3.Dot(Cam.transform.forward, world - Cam.transform.position) > 0f;
                kv.Value.Box.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
                if (!show) continue;
                var p = RuntimePanelUtils.CameraTransformWorldToPanel(_root.panel, world, Cam);
                kv.Value.Box.style.left = p.x - 80;
                kv.Value.Box.style.top = p.y - 14;
            }

            List<Transform> gone = null;
            foreach (var kv in _worldLabels)
            {
                if (kv.Key == null) { (gone ??= new List<Transform>()).Add(kv.Key); continue; }
                var world = kv.Key.position + Vector3.up * kv.Value.Height;
                bool show = kv.Key.gameObject.activeInHierarchy && Vector3.Dot(Cam.transform.forward, world - Cam.transform.position) > 0f;
                kv.Value.L.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
                if (!show) continue;
                var p = RuntimePanelUtils.CameraTransformWorldToPanel(_root.panel, world, Cam);
                kv.Value.L.style.left = p.x - 90;
                kv.Value.L.style.top = p.y - 10;
            }
            if (gone != null) foreach (var t in gone) { _worldLabels[t].L.RemoveFromHierarchy(); _worldLabels.Remove(t); }

            for (int i = _floaters.Count - 1; i >= 0; i--)
            {
                var f = _floaters[i];
                f.Age += Time.deltaTime;
                if (f.Age >= f.Life) { f.L.RemoveFromHierarchy(); _floaters.RemoveAt(i); continue; }
                var p = RuntimePanelUtils.CameraTransformWorldToPanel(_root.panel, f.World, Cam);
                f.L.style.left = p.x - 60;
                f.L.style.top = p.y - 20 - f.Age * 55f;
                f.L.style.opacity = 1f - Mathf.Clamp01((f.Age - f.Life * 0.6f) / (f.Life * 0.4f));
            }
        }

        // ------------------------------------------------------------------ 이름표

        public void AddTag(CharacterView v, TagStyle style)
        {
            EnsureBuilt();
            if (_tags.ContainsKey(v)) { SetTagStyle(v, style); return; }
            var box = new VisualElement { pickingMode = PickingMode.Ignore };
            box.style.position = Position.Absolute;
            box.style.width = 160;
            box.style.alignItems = Align.Center;
            var l = new Label(v.DisplayName) { pickingMode = PickingMode.Ignore };
            l.style.unityTextAlign = TextAnchor.MiddleCenter;
            l.style.fontSize = 14;
            l.style.unityTextOutlineColor = Color.black;
            l.style.unityTextOutlineWidth = 1f;
            box.Add(l);
            var hp = new Bar(70, 5, HpColor, false);
            box.Add(hp.Root);
            _tagLayer.Add(box);
            _tags[v] = new Tag { Box = box, Name = l, Hp = hp };
            SetTagStyle(v, style);
        }

        public void SetTagStyle(CharacterView v, TagStyle style)
        {
            if (v == null || !_tags.TryGetValue(v, out var t)) return;
            t.Name.style.color = style == TagStyle.Self ? new Color(0.6f, 0.95f, 0.6f)
                : style == TagStyle.Party ? PartyColor
                : style == TagStyle.Monster ? new Color(1f, 0.82f, 0.55f) : Color.white;
            t.Hp.Root.style.display = style == TagStyle.Monster || style == TagStyle.Party ? DisplayStyle.Flex : DisplayStyle.None;
        }

        public void SetTagText(CharacterView v, string text)
        {
            if (v != null && _tags.TryGetValue(v, out var t)) t.Name.text = text;
        }

        public void SetTagHp(CharacterView v, int hp, int max)
        {
            if (v != null && _tags.TryGetValue(v, out var t)) t.Hp.Set(hp, max);
        }

        public void RemoveTag(CharacterView v)
        {
            if (v != null && _tags.TryGetValue(v, out var t)) { t.Box.RemoveFromHierarchy(); _tags.Remove(v); }
        }

        // ------------------------------------------------------------------ 연출

        /// <summary>머리 위 데미지 숫자 (치명 = 크게·주황, 내가 맞음 = 빨강)</summary>
        public void ShowDamage(Vector3 world, int amount, bool crit, bool toSelf)
        {
            EnsureBuilt();
            var l = new Label(crit ? $"{amount}!" : amount.ToString()) { pickingMode = PickingMode.Ignore };
            l.style.position = Position.Absolute;
            l.style.width = 120;
            l.style.unityTextAlign = TextAnchor.MiddleCenter;
            l.style.fontSize = crit ? 30 : 22;
            l.style.unityFontStyleAndWeight = FontStyle.Bold;
            l.style.color = toSelf ? new Color(1f, 0.35f, 0.35f) : crit ? new Color(1f, 0.6f, 0.15f) : new Color(1f, 0.95f, 0.75f);
            l.style.unityTextOutlineColor = Color.black;
            l.style.unityTextOutlineWidth = 1.5f;
            _fxLayer.Add(l);
            world += new Vector3(UnityEngine.Random.Range(-0.3f, 0.3f), 0f, UnityEngine.Random.Range(-0.3f, 0.3f));
            _floaters.Add(new Floater { L = l, World = world, Life = crit ? 1.2f : 0.9f });
        }

        /// <summary>가운데 큰 글자 (레벨 업, 던전 클리어)</summary>
        public void Banner(string text, Color color, float seconds = 2.5f)
        {
            EnsureBuilt();
            _banner.text = text;
            _banner.style.color = color;
            _banner.style.opacity = 1f;
            _banner.style.display = DisplayStyle.Flex;
            _bannerLeft = seconds;
        }

        // ------------------------------------------------------------------ 내 정보·대상

        public void SetSelf(SessionState s)
        {
            EnsureBuilt();
            if (s == null) return;
            _selfName.text = $"{s.Name}  Lv.{s.Level}  {ClientData.FamilyName(s.FamilyId)}";
            _selfHp.Set(s.Hp, s.MaxHp);
            _selfMp.Set(s.Mp, s.MaxMp);
            if (s.Need > 0) _exp.Set(s.Exp, s.Need, $"EXP {s.Exp} / {s.Need} ({(s.Exp * 100f / s.Need):F1}%)");
            else _exp.Set(1, 1, "EXP 최대 레벨");
        }

        public void SetTarget(string name, int level, int hp, int max, bool canInvite)
        {
            EnsureBuilt();
            _targetFrame.style.display = DisplayStyle.Flex;
            _targetName.text = level > 0 ? $"{name}  Lv.{level}" : name;
            _targetHp.Set(hp, max);
            _inviteBtn.style.display = canInvite ? DisplayStyle.Flex : DisplayStyle.None;
        }

        public void ClearTarget()
        {
            EnsureBuilt();
            _targetFrame.style.display = DisplayStyle.None;
        }

        // ------------------------------------------------------------------ 파티

        /// <summary>파티창 다시 그리기 (hpOf = 화면에 보이는 파티원 HP 덮어쓰기)</summary>
        public void SetParty(SessionState s, Func<long, (int Hp, int Max)?> hpOf)
        {
            EnsureBuilt();
            _partyBox.Clear();
            if (s == null || !s.InParty) { _partyBox.style.display = DisplayStyle.None; return; }
            _partyBox.style.display = DisplayStyle.Flex;
            var title = new Label($"파티 ({s.Party.Members.Count}/4)");
            title.style.color = PartyColor;
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            _partyBox.Add(title);
            foreach (var m in s.Party.Members)
            {
                var row = UiKit.Row();
                row.style.marginTop = 3;
                var crown = m.CharId == s.Party.LeaderId ? "★ " : "";
                var name = new Label($"{crown}{m.Name} Lv.{m.Level}");
                name.style.width = 140;
                name.style.color = m.CharId == s.CharId ? new Color(0.6f, 0.95f, 0.6f) : UiKit.Text;
                row.Add(name);
                var live = hpOf?.Invoke(m.CharId);
                var bar = new Bar(60, 8, HpColor, false);
                bar.Set(live?.Hp ?? m.Hp, live?.Max ?? m.MaxHp);
                row.Add(bar.Root);
                if (s.IsLeader && m.CharId != s.CharId)
                {
                    var id = m.CharId;
                    var kick = new Button(() => OnPartyKick?.Invoke(id)) { text = "추방" };
                    kick.style.height = 20; kick.style.fontSize = 11; kick.style.marginLeft = 4;
                    row.Add(kick);
                }
                _partyBox.Add(row);
            }
            var leave = new Button(() => OnPartyLeave?.Invoke()) { text = "파티 탈퇴" };
            leave.style.height = 24; leave.style.marginTop = 6;
            _partyBox.Add(leave);
        }

        public void ShowInvite(long inviterId, string name, float seconds)
        {
            EnsureBuilt();
            _inviterId = inviterId;
            _inviteText.text = $"{name} 님이 파티에 초대했습니다.";
            _invitePopup.style.display = DisplayStyle.Flex;
            _inviteLeft = seconds;
        }

        public void ShowRevive(bool inDungeon)
        {
            EnsureBuilt();
            _reviveHere.style.display = inDungeon ? DisplayStyle.Flex : DisplayStyle.None;
            _revivePopup.style.display = DisplayStyle.Flex;
        }

        public void HideRevive()
        {
            EnsureBuilt();
            _revivePopup.style.display = DisplayStyle.None;
        }

        // ------------------------------------------------------------------ 채팅·정보

        public void SetInfo(string text) { EnsureBuilt(); _info.text = text; }

        public void AddChat(S2C_ChatBroadcast c)
        {
            if (c.Channel == ChatChannel.Party) AddLine($"[파티] {c.SenderName}: {c.Text}", PartyColor);
            else AddLine($"{c.SenderName}: {c.Text}", UiKit.Text);
        }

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
