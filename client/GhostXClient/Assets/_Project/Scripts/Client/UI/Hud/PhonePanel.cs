using System;
using System.Collections.Generic;
using System.Linq;
using GhostX.Client.Audio;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 휴대폰 창 (원작 phone_menu [휴대폰] → phone_message.xml 8300) — 친구 · 크루 · 메시지 3탭. 26-거래_친구_마켓_크루.md §4·§5·§7
    /// - 친구 탭: 그룹별 목록(접기 줄) · "오프라인 보기" 체크 · [친구추가](addfriend) · [친구삭제](s_00367) · [그룹관리](group → addgroup · movegroup). 친구 두 번 클릭 = 귓속말.
    /// - 메시지 탭: 받은 함(phone_msgtab31: 목록·내용·받은 시각·첨부 칸 → 누르면 받기 · [보내기] · [삭제] s_00376/s_00437)
    ///             보내기(phone_msgtab32: 받는 사람·친구 목록·내용·첨부 칸·수수료 · [메일함] · [보내기]). 첨부 = 가방 칸을 보내기 창에 끌어다 놓기 (원작 끌어 놓기 방식, 추정).
    /// - 크루 탭: phone_crew (크루 이름·크루장·알림말 [수정]·목록·[크루관리](phone_mgr_crew 진급·강등·추방, 두 번 클릭 = 위임 s_00378)·[정보](phone_crew_info)·[탈퇴] s_00380). 아지트 단추·임대 기간은 범위 밖이라 숨김.
    /// 탭 안 창(msgtab·crew)의 자리는 원작이 휴대폰 창 안에 붙이는 위치를 클라 코드가 정함 → 목록 칸 자리 (27,150)·(28,158) 에 붙임 (추정).
    /// </summary>
    public sealed class PhonePanel
    {
        const string PhoneXml = "phone_message.xml";
        static readonly Vector2 PhonePt = new Vector2(-1022, -766);
        static readonly Vector2 MsgOffset = new Vector2(27, 150), CrewOffset = new Vector2(28, 158);

        static readonly string[] FriendOnly =
        {
            "ID_PHONEMESSAGE_LST_FRIENDS", "ID_PHONEMESSAGE_SCR_LIST", "ID_PHONEMESSAGE_BTN_ADDFRIEND", "ID_PHONEMESSAGE_BTN_DELFRIEND",
            "ID_PHONEMESSAGE_BTN_GROUPMANAGE", "ID_PHONEMESSAGE_SPR_OFFLINECHECK", "ID_PHONEMESSAGE_SPR_CLCL55", "ID_PHONEMESSAGE_SPR_CLCL07",
            "ID_PHONEMESSAGE_SPR_CLCL51", "ID_PHONEMESSAGE_SPR_CLCL52", "ID_PHONEMESSAGE_SPR_CLCL53", "ID_PHONEMESSAGE_SPR_CLCL54", "ID_PHONEMESSAGE_SPR_CLCL56",
        };

        enum Tab { Friend, Crew, Message }

        readonly VisualElement _root, _layer;
        readonly SocialMsgBox _box;
        readonly OriginalPanel _phone, _inbox, _compose, _crew, _mgr, _crewInfo, _addFriend, _addGroup, _moveGroup, _group;
        ScrollView _friends, _mails, _composeFriends, _crewList, _mgrList, _crewInfoList, _groupList, _addFriendDrop, _moveDrop;
        Label _mailText, _crewNoticeShow;
        Label _inboxItemCnt, _composeItemCnt;
        Tab _tab = Tab.Friend;
        bool _showOffline = true;

        // 서버 상태
        S2C_FriendList _friendList = new S2C_FriendList();
        S2C_CrewState _crewState = new S2C_CrewState();
        List<MailInfo> _mailsList = new List<MailInfo>();
        long _attachFee;
        public long MyCharId;

        long _selFriend, _selMail, _selCrewMember;
        string _selGroup = "";
        string _addGroupPick = SocialRules.DefaultGroup, _movePick = SocialRules.DefaultGroup;
        long _attachUid; int _attachItem, _attachCount;
        bool _mgrOpen;

        // 서버로
        public Action<string, string> OnFriendAdd;
        public Action<long> OnFriendDelete;
        public Action<string> OnGroupAdd, OnGroupDelete;
        public Action<long, string> OnFriendMove;
        public Action<string> OnWhisper;
        public Action OnMailList;
        public Action<string, string, long, int> OnMailSend;
        public Action<long> OnMailTake, OnMailDelete, OnMailRead;
        public Action OnCrewLeave, OnCrewList;
        public Action<string> OnCrewNotice;
        public Action<long, bool> OnCrewGrade;
        public Action<long> OnCrewKick, OnCrewDelegate;
        /// <summary>맵 id → 이름</summary>
        public Func<int, string> MapName = id => id.ToString();

        public bool Visible => _layer.style.display == DisplayStyle.Flex;
        public bool Typing => Visible && SocialKit.AnyFocused(_layer);

        public PhonePanel(VisualElement root, SocialMsgBox box)
        {
            _root = root; _box = box;
            _layer = SocialKit.Layer(root, "phone");
            _phone = new OriginalPanel(_layer, PhoneXml);
            if (!_phone.Loaded) { Debug.LogError("[GhostX] 원작 휴대폰 창(phone_message.xml) 없음 → python -I tools/ui/import_hud_assets.py"); return; }
            SocialKit.Dark(_phone, "ID_PHONEMESSAGE_SPR_BACK");
            _phone.Show("ID_PHONEMESSAGE_SPR_MSOVER", false); _phone.Show("ID_PHONEMESSAGE_SPR_MSCLK", false); _phone.Show("ID_PHONEMESSAGE_SPR_FOLDER", false);
            _phone.OnClick("ID_PHONEMESSAGE_BTN_CLOSE", () => { GxAudio.Play("ui_btn_01"); Close(); });
            _phone.OnClick("ID_PHONEMESSAGE_BTN_TABFRIEND", () => SetTab(Tab.Friend));
            _phone.OnClick("ID_PHONEMESSAGE_BTN_TABGUILD", () => SetTab(Tab.Crew));
            _phone.OnClick("ID_PHONEMESSAGE_BTN_TABMESSAGE", () => SetTab(Tab.Message));
            _friends = SocialKit.List(_phone, PhoneXml, "ID_PHONEMESSAGE_LST_FRIENDS");
            _phone.OnClick("ID_PHONEMESSAGE_SPR_OFFLINECHECK", () => { _showOffline = !_showOffline; RefreshFriends(); });
            _phone.OnClick("ID_PHONEMESSAGE_SPR_CLCL55", () => { _showOffline = !_showOffline; RefreshFriends(); });
            _phone.OnClick("ID_PHONEMESSAGE_BTN_ADDFRIEND", OpenAddFriend);
            _phone.OnClick("ID_PHONEMESSAGE_BTN_DELFRIEND", AskDeleteFriend);
            _phone.OnClick("ID_PHONEMESSAGE_BTN_GROUPMANAGE", OpenGroup);

            // 메시지 탭
            _inbox = Sub("phone_msgtab31.xml", MsgOffset);
            _compose = Sub("phone_msgtab32.xml", MsgOffset);
            _crew = Sub("phone_crew.xml", CrewOffset, "ID_PHONECREW_BTN_MGRAZIT", "ID_PHONECREW_TXT_CREW_RENTALTIME");
            _mgr = Sub("phone_mgr_crew.xml", CrewOffset);
            _crewInfo = Sub("phone_crew_info.xml", new Vector2(330, 60), "ID_PHONEINFOCREW_BTN_LEFT_END", "ID_PHONEINFOCREW_BTN_RIGHT_END", "ID_PHONEINFOCREW_BTN_LEFT", "ID_PHONEINFOCREW_BTN_RIGHT");
            BuildInbox(); BuildCompose(); BuildCrew(); BuildCrewInfo();

            // 친구 대화 상자 (가운데 창들)
            _addFriend = Dialog("addfriend.xml", "ID_ADDFRIEND_SPR_BACK");
            _addGroup = Dialog("addgroup.xml", "ID_ADDGROUP_SPR_BACK");
            _moveGroup = Dialog("movegroup.xml", "ID_MOVEGROUP_SPR_BACK");
            _group = Dialog("group.xml", "ID_GROUP_SPR_BACK");
            BuildFriendDialogs();

            SocialKit.AutoLayout(root, () => new[] { _phone, _inbox, _compose, _crew, _mgr, _crewInfo, _addFriend, _addGroup, _moveGroup, _group });
            SetTab(Tab.Friend, sound: false);   // 맵 들어올 때마다 새로 만듦 — 여기서 소리 내면 도착마다 「띠리릭」(12-03 소리 진단 로그로 확정)
        }

        OriginalPanel Sub(string xml, Vector2 offset, params string[] hide)
        {
            var p = new OriginalPanel(_phone.Root.parent, xml, hide);
            if (!p.Loaded) { Debug.LogError($"[GhostX] 원작 {xml} 없음 → python -I tools/ui/import_hud_assets.py"); return p; }
            if (offset.x < 300) p.OverridePt(PhonePt + offset);   // 휴대폰 창 안 (탭 내용)
            p.Root.style.display = DisplayStyle.None;
            return p;
        }

        OriginalPanel Dialog(string xml, string back)
        {
            var p = new OriginalPanel(_layer, xml);
            if (!p.Loaded) { Debug.LogError($"[GhostX] 원작 {xml} 없음 → python -I tools/ui/import_hud_assets.py"); return p; }
            SocialKit.Dark(p, back);
            p.Root.style.display = DisplayStyle.None;
            return p;
        }

        static void Show(OriginalPanel p, bool on) { if (p != null && p.Loaded) { p.Root.style.display = on ? DisplayStyle.Flex : DisplayStyle.None; if (on) p.Root.BringToFront(); } }
        static bool Shown(OriginalPanel p) => p != null && p.Loaded && p.Root.style.display == DisplayStyle.Flex;

        // ------------------------------------------------------------------ 열기 · 탭

        public void Toggle() { if (Visible) Close(); else Open(); }

        public void Open(bool messageTab = false)
        {
            if (!_phone.Loaded) return;
            _layer.style.display = DisplayStyle.Flex;
            _layer.BringToFront();
            SetTab(messageTab ? Tab.Message : _tab);
        }

        public void Close()
        {
            _layer.style.display = DisplayStyle.None;
            foreach (var d in new[] { _addFriend, _addGroup, _moveGroup, _group, _crewInfo }) Show(d, false);
        }

        void SetTab(Tab t, bool sound = true)
        {
            if (sound) GxAudio.Play("ui_btn_01");
            _tab = t;
            foreach (var id in FriendOnly) _phone.Show(id, t == Tab.Friend);
            if (_friends != null) _friends.style.display = t == Tab.Friend ? DisplayStyle.Flex : DisplayStyle.None;
            Show(_inbox, t == Tab.Message); Show(_compose, false);
            Show(_crew, t == Tab.Crew && !_mgrOpen); Show(_mgr, t == Tab.Crew && _mgrOpen);
            if (t == Tab.Message) OnMailList?.Invoke();
            if (t == Tab.Friend) RefreshFriends();
            if (t == Tab.Crew) RefreshCrew();
        }

        // ------------------------------------------------------------------ 친구

        public void SetFriends(S2C_FriendList l)
        {
            _friendList = l ?? new S2C_FriendList();
            RefreshFriends();
            RefreshComposeFriends();
            RefreshGroupDialogs();
        }

        /// <summary>친구 한 명 갱신. 꺼져 있다가 막 접속했으면 true (원작 s_00354 "%s님이 접속했습니다." 알림용)</summary>
        public bool SetFriendStatus(FriendInfo f)
        {
            var i = _friendList.Friends.FindIndex(x => x.CharId == f.CharId);
            bool cameOnline = i >= 0 && !_friendList.Friends[i].Online && f.Online;
            if (i >= 0) _friendList.Friends[i] = f;
            RefreshFriends();
            RefreshComposeFriends();
            return cameOnline;
        }

        /// <summary>그룹 이동 요청 때 고른 그룹 (결과 문구 s_00353 에 씀)</summary>
        public string LastMoveGroup => _movePick;

        public bool IsFriend(string name) => _friendList.Friends.Any(f => f.Name == name);

        void RefreshFriends()
        {
            if (_friends == null) return;
            var chk = _phone.Get("ID_PHONEMESSAGE_SPR_OFFLINECHECK");
            if (chk != null) chk.style.opacity = _showOffline ? 1f : 0.25f;
            _friends.Clear();
            foreach (var g in _friendList.Groups)
            {
                var members = _friendList.Friends.Where(f => f.Group == g).ToList();
                int on = members.Count(f => f.Online);
                SocialKit.Row(_friends, $"▼ {g} ({on}/{members.Count})", SocialKit.Gold, () => { _selGroup = g; });
                foreach (var f in members.Where(f => f.Online || _showOffline).OrderByDescending(f => f.Online).ThenBy(f => f.Name))
                {
                    var ff = f;
                    var text = f.Online ? $"   {f.Name}  Lv{f.Level}  {MapName(f.MapId)}" : $"   {f.Name}  (오프라인)";
                    VisualElement row = null;
                    row = SocialKit.Row(_friends, text, f.Online ? Color.white : SocialKit.Dim,
                        () => { _selFriend = ff.CharId; SocialKit.Select(_friends, row); },
                        () => { if (ff.Online) { OnWhisper?.Invoke(ff.Name); Close(); } });
                    if (f.CharId == _selFriend) row.style.backgroundColor = SocialKit.RowSel;
                }
            }
        }

        void AskDeleteFriend()
        {
            GxAudio.Play("ui_btn_01");
            var f = _friendList.Friends.FirstOrDefault(x => x.CharId == _selFriend);
            if (f == null) { _box.Tell("삭제할 친구를 선택해주세요"); return; }   // s_00370
            _box.Ask($"{f.Name}님을 친구에서\n삭제하시겠습니까?", yes => { if (yes) OnFriendDelete?.Invoke(f.CharId); });   // s_00367
        }

        void BuildFriendDialogs()
        {
            if (_addFriend.Loaded)
            {
                _addFriend.SetText("ID_ADDFRIEND_TXT_TITLE", "친구 맺기");     // s_01448
                _addFriend.SetText("ID_ADDFRIEND_TXT_STATIC1", "이름");
                _addFriend.SetText("ID_ADDFRIEND_TXT_STATIC2", "그룹");
                ComboHide(_addFriend, "ADDFRIEND");
                _addFriendDrop = ComboList(_addFriend, "addfriend.xml", "ID_ADDFRIEND_SPR_COMBOBODY", g => { _addGroupPick = g; _addFriend.SetText("ID_ADDFRIEND_TXT_GROUP", g); ComboHide(_addFriend, "ADDFRIEND"); _addFriendDrop.style.display = DisplayStyle.None; });
                _addFriend.OnClick("ID_ADDFRIEND_BTN_DROPDOWN", () => ComboToggle(_addFriend, "ADDFRIEND", _addFriendDrop));
                _addFriend.OnClick("ID_ADDFRIEND_BTN_CANCEL", () => { GxAudio.Play("ui_btn_01"); Show(_addFriend, false); });
                _addFriend.OnClick("ID_ADDFRIEND_BTN_OK", () =>
                {
                    GxAudio.Play("ui_btn_01");
                    var name = _addFriend.Get<TextField>("ID_ADDFRIEND_EDT_NAME")?.value?.Trim() ?? "";
                    if (name.Length == 0) { _box.Tell("친구 이름을 입력해주세요"); return; }   // s_00371
                    Show(_addFriend, false);
                    OnFriendAdd?.Invoke(name, _addGroupPick);
                });
            }
            if (_addGroup.Loaded)
            {
                _addGroup.SetText("ID_ADDGROUP_TXT_TITLE", "그룹 추가");
                _addGroup.SetText("ID_ADDGROUP_TXT_STATIC", "그룹명");
                _addGroup.OnClick("ID_ADDGROUP_BTN_CANCEL", () => { GxAudio.Play("ui_btn_01"); Show(_addGroup, false); });
                _addGroup.OnClick("ID_ADDGROUP_BTN_OK", () =>
                {
                    GxAudio.Play("ui_btn_01");
                    var name = _addGroup.Get<TextField>("ID_ADDGROUP_EDT_NAME")?.value?.Trim() ?? "";
                    if (name.Length == 0) { _box.Tell("그룹 이름을 입력해주세요"); return; }   // s_00369
                    Show(_addGroup, false);
                    OnGroupAdd?.Invoke(name);
                });
            }
            if (_moveGroup.Loaded)
            {
                _moveGroup.SetText("ID_MOVEGROUP_TXT_TITLE", "그룹 이동");
                _moveGroup.Get<Label>("ID_MOVEGROUP_TXT_MSG")?.style.SetWrap();
                ComboHide(_moveGroup, "MOVEGROUP");
                _moveDrop = ComboList(_moveGroup, "movegroup.xml", "ID_MOVEGROUP_SPR_COMBOBODY", g => { _movePick = g; _moveGroup.SetText("ID_MOVEGROUP_TXT_GROUP", g); ComboHide(_moveGroup, "MOVEGROUP"); _moveDrop.style.display = DisplayStyle.None; });
                _moveGroup.OnClick("ID_MOVEGROUP_BTN_DROPDOWN", () => ComboToggle(_moveGroup, "MOVEGROUP", _moveDrop));
                _moveGroup.OnClick("ID_MOVEGROUP_BTN_CANCEL", () => { GxAudio.Play("ui_btn_01"); Show(_moveGroup, false); });
                _moveGroup.OnClick("ID_MOVEGROUP_BTN_OK", () => { GxAudio.Play("ui_btn_01"); Show(_moveGroup, false); OnFriendMove?.Invoke(_selFriend, _movePick); });
            }
            if (_group.Loaded)
            {
                _group.Show("ID_GROUP_SPR_SELECTBAR", false); _group.Show("ID_GROUP_SPR_MOVEBAR", false);
                _groupList = SocialKit.List(_group, "group.xml", "ID_GROUP_LST_GROUP");
                _group.OnClick("ID_GROUP_BTN_CLOSE", () => { GxAudio.Play("ui_btn_01"); Show(_group, false); });
                _group.OnClick("ID_GROUP_BTN_ADD", () => { GxAudio.Play("ui_btn_01"); _addGroup.Get<TextField>("ID_ADDGROUP_EDT_NAME")?.SetValueWithoutNotify(""); Show(_addGroup, true); });
                _group.OnClick("ID_GROUP_BTN_DEL", () =>
                {
                    GxAudio.Play("ui_btn_01");
                    if (string.IsNullOrEmpty(_selGroup)) { _box.Tell("삭제할 그룹을 선택해주세요"); return; }   // s_00368
                    var g = _selGroup;
                    _box.Ask($"{g}그룹을 삭제하시겠습니까?", yes => { if (yes) OnGroupDelete?.Invoke(g); });   // s_00366
                });
                _group.OnClick("ID_GROUP_BTN_MOVE", () =>
                {
                    GxAudio.Play("ui_btn_01");
                    var f = _friendList.Friends.FirstOrDefault(x => x.CharId == _selFriend);
                    if (f == null) { _box.Tell("이동할 친구를 선택해주세요"); return; }   // s_00365
                    _moveGroup.SetText("ID_MOVEGROUP_TXT_MSG", $"{f.Name}님을\n아래 그룹으로 이동하시겠습니까?");   // s_00364
                    _movePick = f.Group; _moveGroup.SetText("ID_MOVEGROUP_TXT_GROUP", _movePick);
                    Show(_moveGroup, true);
                });
            }
        }

        static void ComboHide(OriginalPanel p, string pre)
        {
            foreach (var s in new[] { "COMBOTOP", "COMBOBODY", "COMBOBOTTOM", "GROUPSELECT", "SELECTBAR" }) p.Show($"ID_{pre}_SPR_{s}", false);
        }

        static void ComboToggle(OriginalPanel p, string pre, ScrollView list)
        {
            GxAudio.Play("ui_btn_01");
            bool on = list.style.display != DisplayStyle.Flex;
            foreach (var s in new[] { "COMBOTOP", "COMBOBODY", "COMBOBOTTOM" }) p.Show($"ID_{pre}_SPR_{s}", on);
            list.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            list.BringToFront();
        }

        ScrollView ComboList(OriginalPanel p, string xml, string bodyId, Action<string> pick)
        {
            var sv = SocialKit.List(p, xml, bodyId);
            sv.style.display = DisplayStyle.None;
            sv.userData = pick;
            return sv;
        }

        void FillCombo(ScrollView sv)
        {
            if (sv == null) return;
            sv.Clear();
            var pick = sv.userData as Action<string>;
            foreach (var g in _friendList.Groups) { var gg = g; SocialKit.Row(sv, g, Color.white, () => pick?.Invoke(gg)); }
        }

        void RefreshGroupDialogs()
        {
            FillCombo(_addFriendDrop); FillCombo(_moveDrop);
            if (_groupList == null) return;
            _groupList.Clear();
            foreach (var g in _friendList.Groups)
            {
                var gg = g; VisualElement row = null;
                row = SocialKit.Row(_groupList, $"{g} ({_friendList.Friends.Count(f => f.Group == g)})", Color.white, () => { _selGroup = gg; SocialKit.Select(_groupList, row); });
            }
        }

        void OpenAddFriend() => OpenAddFriend("");

        /// <summary>친구 추가 창 (대상 메뉴 [친구맺기] 는 이름을 채워 엶)</summary>
        public void OpenAddFriend(string name)
        {
            GxAudio.Play("ui_btn_01");
            if (!_addFriend.Loaded) return;
            if (!Visible) { _layer.style.display = DisplayStyle.Flex; _phone.Root.style.display = DisplayStyle.None; _layer.BringToFront(); }
            _addFriend.Get<TextField>("ID_ADDFRIEND_EDT_NAME")?.SetValueWithoutNotify(name ?? "");
            _addGroupPick = SocialRules.DefaultGroup;
            _addFriend.SetText("ID_ADDFRIEND_TXT_GROUP", _addGroupPick);
            RefreshGroupDialogs();
            Show(_addFriend, true);
        }

        void OpenGroup() { GxAudio.Play("ui_btn_01"); RefreshGroupDialogs(); Show(_group, true); }

        // ------------------------------------------------------------------ 쪽지

        void BuildInbox()
        {
            if (!_inbox.Loaded) return;
            _inbox.SetText("ID_MSGTAB31_TXT_STATIC1", "보낸 사람");
            _inbox.SetText("ID_MSGTAB31_TXT_STATIC2", "받은 날짜");
            _inbox.SetText("ID_MSGTAB31_SPR_MSGTBA11", "받기");
            _inbox.Show("ID_MSGTAB31_SPR_ITEMOVER", false);
            _mails = SocialKit.List(_inbox, "phone_msgtab31.xml", "ID_MSGTAB31_LST_MSGLIST");
            var his = _inbox.Get<ScrollView>("ID_MSGTAB31_HIS_CONTENT");
            _mailText = new Label { enableRichText = false };
            _mailText.style.whiteSpace = WhiteSpace.Normal; _mailText.style.fontSize = 12; _mailText.style.color = Color.white;
            his?.Add(_mailText);
            var item = _inbox.Get("ID_MSGTAB31_SPR_ITEM");
            if (item != null) { _inboxItemCnt = SocialKit.CountOn(item); SocialKit.PaintItem(item, 0, 0); }
            _inbox.OnClick("ID_MSGTAB31_SPR_ITEM", () =>
            {
                var m = _mailsList.FirstOrDefault(x => x.MailId == _selMail);
                if (m != null && m.ItemId != 0) { GxAudio.Play("ui_btn_01"); OnMailTake?.Invoke(m.MailId); }
            });
            _inbox.OnClick("ID_MSGTAB31_BTN_SEND", () => { GxAudio.Play("ui_btn_01"); OpenCompose(""); });
            _inbox.OnClick("ID_MSGTAB31_BTN_DELETE", () =>
            {
                GxAudio.Play("ui_btn_01");
                var m = _mailsList.FirstOrDefault(x => x.MailId == _selMail);
                if (m == null) { _box.Tell("삭제할 메시지를 선택해주세요."); return; }   // s_00377
                _box.Ask(m.ItemId != 0 ? "아이템이 첨부되어 있습니다.\n정말로 메시지를 지우시겠습니까?" : "메시지를 지우시겠습니까?",   // s_00437 · s_00376
                    yes => { if (yes) OnMailDelete?.Invoke(m.MailId); });
            });
        }

        void BuildCompose()
        {
            if (!_compose.Loaded) return;
            _compose.SetText("ID_MSGTAB32_TXT_THRE01", "받는 사람");
            _compose.SetText("ID_MSGTAB32_TXT_THRE02", "친구");
            _compose.SetText("ID_MSGTAB32_TXT_THRE013", "내용");
            _compose.SetText("ID_MSGTAB32_SPR_TABMS07", "첨부");
            foreach (var id in new[] { "ID_MSGTAB32_TXT_THRE01", "ID_MSGTAB32_TXT_THRE02", "ID_MSGTAB32_TXT_THRE013" })
            { var l = _compose.Get<Label>(id); if (l != null) l.style.unityTextAlign = TextAnchor.UpperLeft; }
            _composeFriends = SocialKit.List(_compose, "phone_msgtab32.xml", "ID_MSGTAB32_LST_FRIEND");
            var content = _compose.Get<TextField>("ID_MSGTAB32_EDT_CONTENT");
            if (content != null) { content.multiline = true; content.maxLength = SocialRules.MailTextMax; content.style.whiteSpace = WhiteSpace.Normal; }
            var to = _compose.Get<TextField>("ID_MSGTAB32_EDT_NAME");
            if (to != null) to.maxLength = 16;
            var item = _compose.Get("ID_MSGTAB32_SPR_ITEM");
            if (item != null) { _composeItemCnt = SocialKit.CountOn(item); SocialKit.PaintItem(item, 0, 0); }
            _compose.OnClick("ID_MSGTAB32_SPR_ITEM", () => { if (_attachUid != 0) { GxAudio.Play("ui_btn_01"); Attach(0, 0, 0); } });
            _compose.OnClick("ID_MSGTAB32_BTN_MAILBOX", () => { GxAudio.Play("ui_btn_01"); Show(_compose, false); Show(_inbox, true); OnMailList?.Invoke(); });
            _compose.OnClick("ID_MSGTAB32_BTN_SEND", () =>
            {
                GxAudio.Play("ui_btn_01");
                var name = to?.value?.Trim() ?? "";
                var text = content?.value?.Trim() ?? "";
                if (text.Length == 0) { _box.Tell("쪽지 내용이 없습니다."); return; }   // s_01996
                OnMailSend?.Invoke(name, text, _attachUid, _attachCount);
            });
        }

        void RefreshComposeFriends()
        {
            if (_composeFriends == null) return;
            _composeFriends.Clear();
            foreach (var f in _friendList.Friends.OrderBy(f => f.Name))
            {
                var n = f.Name;
                SocialKit.Row(_composeFriends, n, f.Online ? Color.white : SocialKit.Dim, () => _compose.Get<TextField>("ID_MSGTAB32_EDT_NAME")?.SetValueWithoutNotify(n));
            }
        }

        /// <summary>대상 메뉴 [문자보내기] · 받은 함 [보내기]</summary>
        public void OpenCompose(string to)
        {
            if (!_compose.Loaded) return;
            if (!Visible) Open(true);
            else SetTab(Tab.Message);
            Show(_inbox, false);
            Show(_compose, true);
            _compose.Get<TextField>("ID_MSGTAB32_EDT_NAME")?.SetValueWithoutNotify(to ?? "");
            _compose.Get<TextField>("ID_MSGTAB32_EDT_CONTENT")?.SetValueWithoutNotify("");
            Attach(0, 0, 0);
            RefreshComposeFriends();
        }

        public bool Composing => Visible && Shown(_compose);

        /// <summary>첨부 칸 (원작 1칸). 가방 칸을 보내기 창 첨부 칸에 끌어다 놓음 → TryDropAttach</summary>
        public void Attach(long uid, int itemId, int count)
        {
            _attachUid = uid; _attachItem = itemId; _attachCount = count;
            SocialKit.PaintItem(_compose.Get("ID_MSGTAB32_SPR_ITEM"), itemId, count, _composeItemCnt);
            _compose.SetText("ID_MSGTAB32_TXT_PRICE", uid != 0 ? $"발송비용 : {_attachFee}원" : "");   // s_00351 "발송비용 : %d원"
        }

        /// <summary>가방에서 끌어 온 칸을 보내기 창(첨부 칸 둘레 포함) 위에 놓았으면 첨부하고 true</summary>
        public bool TryDropAttach(long uid, int itemId, int count, Vector2 pos)
        {
            if (!Composing) return false;
            if (!SocialKit.Over(_compose.Get("ID_MSGTAB32_SPR_ITEM"), pos) && !SocialKit.Over(_phone.Get("ID_PHONEMESSAGE_SPR_BACK"), pos)) return false;
            GxAudio.Play("ui_btn_01");
            Attach(uid, itemId, count);
            return true;
        }

        public void SetMails(S2C_MailList l)
        {
            _mailsList = l?.Mails ?? new List<MailInfo>();
            _attachFee = l?.AttachFee ?? 0;
            if (_mails == null) return;
            _mails.Clear();
            foreach (var m in _mailsList)
            {
                var mm = m; VisualElement row = null;
                var when = DateTimeOffset.FromUnixTimeMilliseconds(m.SentAt).ToLocalTime().ToString("MM/dd HH:mm");
                row = SocialKit.Row(_mails, $"{(m.Read ? "  " : "● ")}{m.FromName}{(m.ItemId != 0 ? " [첨부]" : "")}   {when}", m.Read ? SocialKit.Dim : Color.white,
                    () => { SelectMail(mm); SocialKit.Select(_mails, row); }, size: 12);
                if (m.MailId == _selMail) row.style.backgroundColor = SocialKit.RowSel;
            }
            SelectMail(_mailsList.FirstOrDefault(x => x.MailId == _selMail));
        }

        void SelectMail(MailInfo m)
        {
            _selMail = m?.MailId ?? 0;
            if (_mailText != null) _mailText.text = m?.Text ?? "";
            var exp = m != null ? (m.ItemId != 0 ? "메시지 수신 후 31일 후에 자동삭제 됩니다." : "메시지 수신 후 3일 후에 자동삭제 됩니다.") : "";   // s_00395 · s_00394
            _inbox.SetText("ID_MSGTAB31_TXT_MSGTIME", m != null ? DateTimeOffset.FromUnixTimeMilliseconds(m.SentAt).ToLocalTime().ToString("yyyy-MM-dd HH:mm") : "");
            _inbox.SetTextEllipsis("ID_MSGTAB31_TXT_MSGITEM", m != null && m.ItemId != 0 ? $"{SocialKit.ItemName(m.ItemId)}" : exp.Replace("\n", " "));
            SocialKit.PaintItem(_inbox.Get("ID_MSGTAB31_SPR_ITEM"), m?.ItemId ?? 0, m?.Count ?? 0, _inboxItemCnt);
            if (m != null && !m.Read) { m.Read = true; OnMailRead?.Invoke(m.MailId); }
        }

        public void MailSent()
        {
            Show(_compose, false); Show(_inbox, true);
            Attach(0, 0, 0);
            OnMailList?.Invoke();
        }

        // ------------------------------------------------------------------ 크루

        void BuildCrew()
        {
            if (_crew.Loaded)
            {
                _crewList = SocialKit.List(_crew, "phone_crew.xml", "ID_PHONECREW_LST_CREW");
                _crew.Show("ID_PHONECREW_SPR_MESSAGE", true);
                _crew.OnClick("ID_PHONECREW_BTN_EDITMESSAGE", () =>
                {
                    GxAudio.Play("ui_btn_01");
                    var t = _crew.Get<TextField>("ID_PHONECREW_EDT_MESSAGE");
                    if (t != null) OnCrewNotice?.Invoke(t.value ?? "");
                });
                var edt = _crew.Get<TextField>("ID_PHONECREW_EDT_MESSAGE");
                if (edt != null) { edt.multiline = true; edt.maxLength = SocialRules.CrewNoticeMax; edt.style.whiteSpace = WhiteSpace.Normal; }
                _crew.OnClick("ID_PHONECREW_BTN_MGRCREW", () =>
                {
                    GxAudio.Play("ui_btn_01");
                    if (MyGrade != CrewGrade.Master) { _box.Tell("크루장만 등급을 설정할 수 있습니다."); return; }   // s_01284
                    _mgrOpen = true; SetTab(Tab.Crew);
                });
                _crew.OnClick("ID_PHONECREW_BTN_SHOWINFO", () => { GxAudio.Play("ui_btn_01"); OnCrewList?.Invoke(); });
                _crew.OnClick("ID_PHONECREW_BTN_WITHDRAWAL", () =>
                {
                    GxAudio.Play("ui_btn_01");
                    if (_crewState.CrewId == 0) { _box.Tell("크루에 소속되어 있지 않습니다."); return; }   // s_01285
                    _box.Ask("정말로 크루에서 탈퇴하시겠습니까?", yes => { if (yes) OnCrewLeave?.Invoke(); });   // s_00380
                });
                _crew.OnClick("ID_PHONECREW_SPR_CREW_SHOWOFF_CHECK", () => { _showOffline = !_showOffline; RefreshCrew(); });
            }
            if (_mgr.Loaded)
            {
                _mgrList = SocialKit.List(_mgr, "phone_mgr_crew.xml", "ID_PHONEMGRCREW_LST_CREW");
                _mgr.OnClick("ID_PHONEMGRCREW_BTN_BACK", () => { GxAudio.Play("ui_btn_01"); _mgrOpen = false; SetTab(Tab.Crew); });
                _mgr.OnClick("ID_PHONEMGRCREW_BTN_PROMOTION", () => GradeSelected(true));
                _mgr.OnClick("ID_PHONEMGRCREW_BTN_DEMOTION", () => GradeSelected(false));
                _mgr.OnClick("ID_PHONEMGRCREW_BTN_BAN", () =>
                {
                    GxAudio.Play("ui_btn_01");
                    var m = SelMember();
                    if (m == null) return;
                    _box.Ask($"{m.Name}님을 크루에서 추방하시겠습니까?", yes => { if (yes) OnCrewKick?.Invoke(m.CharId); });   // s_00379
                });
            }
        }

        void BuildCrewInfo()
        {
            if (!_crewInfo.Loaded) return;
            _crewInfo.Root.style.display = DisplayStyle.None;
            _crewInfo.SetText("ID_PHONEINFOCREW_TXT_CREW_INFO", "크루 정보");
            _crewInfoList = SocialKit.List(_crewInfo, "phone_crew_info.xml", "ID_PHONEINFOCREW_LST_CREW");
            _crewInfo.OnClick("ID_PHONEINFOCREW_BTN_EXIT", () => { GxAudio.Play("ui_btn_01"); Show(_crewInfo, false); });
        }

        /// <summary>[크루정보] (트위너 · 크루 탭 [정보]) — 원작 순위표의 승률 칸은 PvP 없음이라 인원·크루장만</summary>
        public void ShowCrewList(S2C_CrewList l)
        {
            if (!_crewInfo.Loaded) return;
            if (!Visible) { _layer.style.display = DisplayStyle.Flex; _phone.Root.style.display = DisplayStyle.None; _layer.BringToFront(); }
            _crewInfoList.Clear();
            int rank = 1;
            foreach (var c in l.Crews)
                SocialKit.Row(_crewInfoList, $"{rank++,3}.  {c.Name}   크루장 {c.MasterName}   {c.Members}명", c.CrewId == _crewState.CrewId ? SocialKit.Gold : Color.white, null);
            if (l.Crews.Count == 0) SocialKit.Row(_crewInfoList, "크루가 없습니다.", SocialKit.Dim, null);
            _crewInfo.SetText("ID_PHONEINFOCREW_TXT_CREW_PAGE", $"{l.Crews.Count}개");
            Show(_crewInfo, true);
        }

        CrewGrade MyGrade => _crewState.Members.FirstOrDefault(m => m.CharId == MyCharId)?.Grade ?? CrewGrade.None;

        static string GradeName(CrewGrade g) => g == CrewGrade.Master ? "크루장" : g == CrewGrade.SubMaster ? "부크루장" : "크루원";   // s_00390~392

        public void SetCrew(S2C_CrewState st)
        {
            _crewState = st ?? new S2C_CrewState();
            if (_crewState.CrewId == 0) _mgrOpen = false;
            RefreshCrew();
        }

        public long CrewId => _crewState.CrewId;
        public string CrewMemberName(long id) => _crewState.Members.FirstOrDefault(m => m.CharId == id)?.Name ?? "";

        CrewMemberInfo SelMember()
        {
            var m = _crewState.Members.FirstOrDefault(x => x.CharId == _selCrewMember);
            if (m == null) _box.Tell("크루원을 선택해주세요.");
            return m;
        }

        void GradeSelected(bool up)
        {
            GxAudio.Play("ui_btn_01");
            var m = SelMember();
            if (m != null) OnCrewGrade?.Invoke(m.CharId, up);
        }

        void RefreshCrew()
        {
            if (!_crew.Loaded) return;
            bool has = _crewState.CrewId != 0;
            var master = _crewState.Members.FirstOrDefault(m => m.Grade == CrewGrade.Master);
            _crew.SetText("ID_PHONECREW_TXT_CREW_NAME", has ? _crewState.Name : "크루에 소속되어 있지 않습니다.");
            _crew.SetText("ID_PHONECREW_TXT_CREW_MASTER", has && master != null ? $"크루장 {master.Name}" : "");   // s_00382
            _crew.SetText("ID_PHONECREW_TXT_CREW_MESSAGE", has ? "크루 알림말" : "");
            var edt = _crew.Get<TextField>("ID_PHONECREW_EDT_MESSAGE");
            if (edt != null && !UiKit.HasFocusWithin(edt)) edt.SetValueWithoutNotify(_crewState.Notice ?? "");
            bool canEdit = MyGrade == CrewGrade.Master || MyGrade == CrewGrade.SubMaster;
            if (edt != null) edt.isReadOnly = !canEdit;
            _crew.Show("ID_PHONECREW_BTN_EDITMESSAGE", canEdit);
            _crew.Show("ID_PHONECREW_BTN_MGRCREW", MyGrade == CrewGrade.Master);
            _crew.Show("ID_PHONECREW_BTN_WITHDRAWAL", has);
            var chk = _crew.Get("ID_PHONECREW_SPR_CREW_SHOWOFF_CHECK");
            if (chk != null) chk.style.opacity = _showOffline ? 1f : 0.25f;
            FillMembers(_crewList, false);
            if (_mgr.Loaded)
            {
                _mgr.SetText("ID_PHONEMGRCREW_TXT_CREW_NAME", _crewState.Name ?? "");
                _mgr.SetText("ID_PHONEMGRCREW_TXT_CREW_MASTER", master != null ? $"크루장 {master.Name}" : "");
                FillMembers(_mgrList, true);
            }
        }

        void FillMembers(ScrollView list, bool mgr)
        {
            if (list == null) return;
            list.Clear();
            foreach (var m in _crewState.Members.Where(m => mgr || m.Online || _showOffline).OrderBy(m => m.Grade).ThenByDescending(m => m.Online).ThenBy(m => m.Name))
            {
                var mm = m; VisualElement row = null;
                var where = m.Online ? MapName(m.MapId) : "오프라인";
                row = SocialKit.Row(list, $"{m.Name,-10} Lv{m.Level,-3} {GradeName(m.Grade),-5} {where}", m.Online ? Color.white : SocialKit.Dim,
                    () => { _selCrewMember = mm.CharId; SocialKit.Select(list, row); },
                    () =>
                    {
                        if (mgr && mm.CharId != MyCharId)
                            _box.Ask($"{mm.Name}님에게 크루장을 위임하시겠습니까?", yes => { if (yes) OnCrewDelegate?.Invoke(mm.CharId); });   // s_00378 (위임 단추가 원작 xml 에 없어 두 번 클릭 — 추정)
                        else if (!mgr && mm.Online && mm.CharId != MyCharId) { OnWhisper?.Invoke(mm.Name); Close(); }
                    }, size: 12);
                if (m.CharId == _selCrewMember) row.style.backgroundColor = SocialKit.RowSel;
            }
        }

        public void Tick()
        {
            if (!Visible || _box.Visible) return;
            var kb = Keyboard.current;
            if (kb == null || !kb.escapeKey.wasPressedThisFrame) return;
            foreach (var d in new[] { _moveGroup, _addGroup, _addFriend, _group, _crewInfo })
                if (Shown(d)) { Show(d, false); if (!Shown(_phone)) _phone.Root.style.display = DisplayStyle.Flex; return; }
            Close();
        }

        /// <summary>휴대폰 창이 대화 상자만 띄우고 숨었다가 다시 열 때 본 창도 보이게</summary>
        public void EnsurePhoneShown() { if (_phone.Loaded) _phone.Root.style.display = DisplayStyle.Flex; }
    }
}
