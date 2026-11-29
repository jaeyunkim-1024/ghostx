using GhostX.Client.UI.Hud;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 플레이어끼리 (2026-11-28 SOCIAL) — 대상 메뉴 · 거래 · 귓속말/크루 채팅 · 휴대폰(친구 · 크루 · 메시지) · 마켓 · 크루 창설. 근거 01.Rebuild/03.원작_동작_분석/26-거래_친구_마켓_크루.md
    /// - 다른 캐릭터 오른쪽 클릭 → 대상 메뉴 (targetmenu.xml — 여는 법은 추정). 원작 keyinfo: O 휴대폰 · I 메시지 · H 신청 받기(Answer phone).
    /// - 채팅 명령 (원작 s_01450): /g 크루 · /[ 귓속말 대답 · /] 이전에 보냈던 대상에게 귓속말 · "/크루초대 이름" (s_00111).
    /// - 가방 칸을 거래 창 · 쪽지 보내기 창 · 마켓 판매 칸에 끌어다 놓기 = 올리기 · 첨부 (원작 s_01474 "즉시 거래: 아이템 드래그 앤 드랍").
    /// - NPC 기능: [마켓] · [마켓등록] (히파히파 · 꾼상) · [크루창설] · [크루정보] (트위너).
    /// 친구 목록 · 크루 상태는 접속 때 한 번만 오므로(서버 OnSocialJoin) 맵을 옮겨 씬이 바뀌어도 남도록 static 에 둔다.
    /// </summary>
    public sealed partial class TownController
    {
        static readonly Color WhisperColor = new Color(1f, 0.41f, 0.71f);   // 원작 chatwisp 제목 ff68b4
        static readonly Color CrewChatColor = new Color(0.99f, 0.73f, 0.11f); // 원작 chatguild 제목 fdba1b
        static readonly Color FriendOnColor = new Color(0.45f, 0.9f, 0.45f);  // 원작 s_00354 [green]

        static S2C_FriendList s_friendList;
        static S2C_CrewState s_crewState;
        static string s_whisperFrom = "", s_whisperTo = "";

        SocialMsgBox _sBox;
        DealPanel _deal;
        PhonePanel _phone;
        TargetMenuPanel _targetMenu;
        MarketPanel _market;
        CrewNamePanel _crewName;
        int _socialTypingFrame = -10;

        /// <summary>TownController.cs Start 에서 (InitItems 뒤 — 가방 _inv 가 있어야 끌어 놓기를 이음)</summary>
        void InitSocial()
        {
            if (Hud == null || S == null) return;
            BuildSocialPanels(Hud.UiRoot);
        }

        void BuildSocialPanels(VisualElement root)
        {
            // 메시지 상자는 창들이 생성자에서 받으므로 먼저 만들고, 다 만든 뒤 겹을 맨 위로 올림 (보일 때도 BringToFront)
            _sBox = new SocialMsgBox(root);
            _targetMenu = new TargetMenuPanel(root) { OnPick = OnTargetPick };
            _deal = new DealPanel(root, _sBox)
            {
                NetName = S.Name,
                OnOffer = (slot, uid, count) => _pump.Send(new C2S_TradeOffer { Slot = slot, ItemUid = uid, Count = count }),
                OnGold = g => _pump.Send(new C2S_TradeGold { Gold = g }),
                OnReady = r => _pump.Send(new C2S_TradeReady { Ready = r }),
                OnConfirm = () => _pump.Send(new C2S_TradeConfirm()),
                OnCancel = () => _pump.Send(new C2S_TradeCancel()),
            };
            _phone = new PhonePanel(root, _sBox)
            {
                MyCharId = S.CharId,
                MapName = id => ClientData.Data != null && ClientData.Data.Maps.TryGetValue(id, out var m) ? m.Name : $"맵 {id}",
                OnFriendAdd = (name, group) => _pump.Send(new C2S_FriendAdd { Name = name, Group = group }),
                OnFriendDelete = id => _pump.Send(new C2S_FriendDelete { CharId = id }),
                OnGroupAdd = g => _pump.Send(new C2S_FriendGroupAdd { Name = g }),
                OnGroupDelete = g => _pump.Send(new C2S_FriendGroupDelete { Name = g }),
                OnFriendMove = (id, g) => _pump.Send(new C2S_FriendMove { CharId = id, Group = g }),
                OnWhisper = name => { s_whisperTo = name; Hud?.BeginChat("/] "); },
                OnMailList = () => _pump.Send(new C2S_MailList()),
                OnMailSend = (to, text, uid, count) => _pump.Send(new C2S_MailSend { To = to, Text = text, ItemUid = uid, Count = count }),
                OnMailTake = id => _pump.Send(new C2S_MailTake { MailId = id }),
                OnMailDelete = id => _pump.Send(new C2S_MailDelete { MailId = id }),
                OnMailRead = id => _pump.Send(new C2S_MailRead { MailId = id }),
                OnCrewLeave = () => _pump.Send(new C2S_CrewLeave()),
                OnCrewList = () => _pump.Send(new C2S_CrewList()),
                OnCrewNotice = t => _pump.Send(new C2S_CrewNotice { Text = t }),
                OnCrewGrade = (id, up) => _pump.Send(new C2S_CrewGrade { CharId = id, Up = up }),
                OnCrewKick = id => _pump.Send(new C2S_CrewKick { CharId = id }),
                OnCrewDelegate = id => _pump.Send(new C2S_CrewDelegate { CharId = id }),
            };
            if (s_friendList != null) _phone.SetFriends(s_friendList);
            if (s_crewState != null) _phone.SetCrew(s_crewState);
            _market = new MarketPanel(root, _sBox)
            {
                MyName = S.Name,
                Gold = () => S != null ? S.Gold : 0,
                OnSearch = (q, page, sort) => _pump.Send(new C2S_MarketSearch { Query = q, Page = page, Sort = sort }),
                OnMine = () => _pump.Send(new C2S_MarketMine()),
                OnPush = (uid, count) => _pump.Send(new C2S_MarketPush { ItemUid = uid, Count = count }),
                OnSell = (id, price) => _pump.Send(new C2S_MarketSell { ListingId = id, Price = price }),
                OnPop = id => _pump.Send(new C2S_MarketPop { ListingId = id }),
                OnBuy = (id, count, price) => _pump.Send(new C2S_MarketBuy { ListingId = id, Count = count, Price = price }),
                OnWithdraw = () => _pump.Send(new C2S_MarketWithdraw()),
            };
            _crewName = new CrewNamePanel(root, _sBox) { OnOk = name => _pump.Send(new C2S_CrewCreate { Name = name }) };

            // 메시지 상자 겹을 맨 위로 (나중에 만든 창들보다 위)
            root.Q("social-msgbox")?.BringToFront();

            Hud.TypingSources.Add(SocialTyping);
            Hud.OnChatCommand = SocialChatCommand;
            Hud.ChatFormat = FormatSocialChat;
            if (Hud.Original != null) Hud.Original.OnPhone = () => _phone.Toggle();

            // 가방 칸 끌어 놓기: 거래 창 · 쪽지 첨부 · 마켓 판매 칸 → 그다음 기존 판정(장비 창 등)
            if (_inv != null)
            {
                var prev = _inv.OnDropElsewhere;
                _inv.OnDropElsewhere = (item, pos) => SocialDrop(item, pos) || (prev != null && prev(item, pos));
            }

            // NPC 기능 (원작 머리말 → 창, TownController.Npc.cs RegisterNpcFn)
            RegisterNpcFn("market", (npc, d) => { _dlg?.Close(); _market.Open(); });
            RegisterNpcFn("marketreg", (npc, d) =>
            {
                _dlg?.Close();
                _sBox.Ask("마켓 시스템과 계약하는데,\n3000원이 필요합니다.\n\n계약하시겠습니까?", yes => { if (yes) _pump.Send(new C2S_MarketContract()); });   // s_02022
            });
            RegisterNpcFn("crewnew", (npc, d) =>
            {
                _dlg?.Close();
                _sBox.Ask("크루를 창설하는데는\n10만원의 비용이 소요됩니다.\n크루를 창설하시겠습니까?", yes => { if (yes) _crewName.Open(); }, title: "1단계 : 크루 창설 계약");   // s_00132 · s_00131
            });
            RegisterNpcFn("crewinfo", (npc, d) => { _dlg?.Close(); _pump.Send(new C2S_CrewList()); });
        }

        bool SocialTyping()
        {
            bool t = (_deal != null && _deal.Typing) || (_phone != null && _phone.Typing) || (_market != null && _market.Typing) || (_crewName != null && _crewName.Typing);
            if (t) _socialTypingFrame = Time.frameCount;
            // 입력칸에서 Enter 로 막 빠져나온 프레임에 채팅 입력이 열리지 않게 한 프레임 더
            return t || Time.frameCount <= _socialTypingFrame + 1;
        }

        bool SocialDrop(ItemSlotInfo item, Vector2 pos)
        {
            if (item == null || item.Container != 0) return false;
            if (_deal != null && _deal.TryDrop(item.ItemUid, item.Count, pos)) return true;
            if (_phone != null && _phone.TryDropAttach(item.ItemUid, item.ItemId, item.Count, pos)) return true;
            if (_market != null && _market.TryDrop(item.ItemUid, item.Count, pos)) return true;
            return false;
        }

        // ------------------------------------------------------------------ 매 프레임 (TownController.Combat.cs Update)

        void UpdateSocial()
        {
            if (_sBox == null) return;
            if (_market != null && _market.Visible) _market.RefreshMoney();
            // 원작 keyinfo: Key_phone O · Key_mail I · key_sociality H (Answer phone)
            var kb = Keyboard.current;
            if (kb != null && !(Hud != null && Hud.IsTyping))
            {
                if (kb.oKey.wasPressedThisFrame || kb.insertKey.wasPressedThisFrame) _phone.Toggle();   // + Insert (한국판 도움말 1-2 「문자 메시지 : O / Insert」, QA-25)
                if (kb.iKey.wasPressedThisFrame) { if (_phone.Visible && _phone.Composing) _phone.Close(); else _phone.Open(messageTab: true); }
                if (kb.hKey.wasPressedThisFrame) _sBox.AnswerYes();
            }
            // 다른 캐릭터 오른쪽 클릭 → 대상 메뉴
            var mouse = Mouse.current;
            if (mouse != null && mouse.rightButton.wasPressedThisFrame && Hud != null && !Hud.IsTyping && S != null && !S.Dead)
            {
                var screen = mouse.position.ReadValue();
                if (!Hud.IsPointerOverUi(screen)) OpenTargetMenuAt(screen);
            }
            // Esc 는 맨 위 창 하나만
            if (_sBox.Visible) { _sBox.Tick(); return; }
            _sBox.Tick();
            if (_targetMenu.Visible) { _targetMenu.Tick(); return; }
            if (_crewName.Visible) { _crewName.Tick(); return; }
            if (_deal.Visible) { _deal.Tick(); return; }
            if (_market.Visible) { _market.Tick(); return; }
            _phone.Tick();
        }

        void OpenTargetMenuAt(Vector2 screen)
        {
            var cam = FollowCam != null ? FollowCam.Cam : Camera.main;
            if (cam == null || Hud.UiRoot.panel == null) return;
            var hits = Physics.RaycastAll(cam.ScreenPointToRay(screen), 300f, ~0, QueryTriggerInteraction.Collide);
            System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            foreach (var h in hits)
            {
                var v = h.collider.GetComponentInParent<GhostX.Client.View.CharacterView>();
                if (v == null || v == _meView) continue;
                if (!_others.TryGetValue(v.EntityId, out var r) || r.Kind != GhostX.Shared.Net.EntityKind.Player) continue;
                var panelPos = RuntimePanelUtils.ScreenToPanel(Hud.UiRoot.panel, new Vector2(screen.x, Screen.height - screen.y));
                _targetMenu.Open(r.Id, r.Name, panelPos, IsPartyMember(r.Id));
                return;
            }
        }

        void OnTargetPick(string id, long target, string name)
        {
            switch (id)
            {
                case "ID_TARGETMENU_BTN_PARTYSEND":
                    _pump.Send(new C2S_PartyInvite { TargetId = target });
                    Hud?.AddNotice("파티 초대를 보냈습니다.");
                    break;
                case "ID_TARGETMENU_BTN_PARTYEND":
                    // 파티끊기: 파티장이면 그 사람 내보내기, 아니면 내가 나감 (추정 — 원작 단추 동작 미확인)
                    if (S.IsLeader) _pump.Send(new C2S_PartyKick { TargetId = target });
                    else _pump.Send(new C2S_PartyLeave());
                    break;
                case "ID_TARGETMENU_BTN_FRIEND": _phone.OpenAddFriend(name); break;
                case "ID_TARGETMENU_BTN_DEAL": _pump.Send(new C2S_TradeRequest { TargetId = target }); break;
                case "ID_TARGETMENU_BTN_SCRETSEND": s_whisperTo = name; Hud?.BeginChat("/] "); break;   // 추정: 메뉴로 대상을 정하고 /] 로 보냄 (26 문서 §3)
                case "ID_TARGETMENU_BTN_MSGSEND": _phone.OpenCompose(name); break;
                case "ID_TARGETMENU_BTN_INVITECREW": _pump.Send(new C2S_CrewInvite { TargetId = target }); break;
                default: Debug.LogError($"[GhostX] 대상 메뉴 단추 {id} 처리 없음"); break;
            }
        }

        // ------------------------------------------------------------------ 채팅 (원작 s_01450)

        bool SocialChatCommand(string text)
        {
            string Rest(int n) => text.Length > n ? text.Substring(n).Trim() : "";
            // QA-25 한국판 도움말 5-2 「그 외 채팅 단축키」: #(할말) 파티 1회 · @(할말) 크루 1회 · '(캐릭터 명) (할 말) 귓속말
            if (text.Length > 1 && text[0] == '#') { var t = Rest(1); if (t.Length > 0) _pump.Send(new C2S_Chat { Channel = ChatChannel.Party, Text = t }); return true; }
            if (text.Length > 1 && text[0] == '@') { var t = Rest(1); if (t.Length > 0) _pump.Send(new C2S_Chat { Channel = ChatChannel.Crew, Text = t }); return true; }
            if (text.Length > 1 && text[0] == '\'')
            {
                var body = Rest(1);
                int sp = body.IndexOf(' ');
                if (sp > 0) SendWhisper(body.Substring(0, sp), body.Substring(sp + 1).Trim());
                return true;
            }
            if (text.StartsWith("/g ") || text.StartsWith("/G "))
            {
                var t = Rest(3);
                if (t.Length > 0) _pump.Send(new C2S_Chat { Channel = ChatChannel.Crew, Text = t });
                return true;
            }
            if (text.StartsWith("/[ ") || text == "/[")
            {
                if (string.IsNullOrEmpty(s_whisperFrom)) { Hud?.AddNotice("귓속말을 보낸 사람이 없습니다."); return true; }   // 리메이크 안내 (원작 문구 없음)
                SendWhisper(s_whisperFrom, Rest(3));
                return true;
            }
            if (text.StartsWith("/] ") || text == "/]")
            {
                if (string.IsNullOrEmpty(s_whisperTo)) { Hud?.AddNotice("귓속말을 보낼 대상이 없습니다. 캐릭터 오른쪽 클릭 [귓말보내기] 또는 친구 목록에서 고르세요."); return true; }   // 리메이크 안내
                SendWhisper(s_whisperTo, Rest(3));
                return true;
            }
            const string crewInvite = "/크루초대 ";   // s_00111
            if (text.StartsWith(crewInvite))
            {
                var name = Rest(crewInvite.Length);
                foreach (var r in _others.Values)
                    if (r.Kind == GhostX.Shared.Net.EntityKind.Player && r.Name == name) { _pump.Send(new C2S_CrewInvite { TargetId = r.Id }); return true; }
                Hud?.AddNotice("사용자를 찾을 수 없습니다.");   // s_01392 (리메이크: 같은 맵에 보이는 캐릭터만)
                return true;
            }
            return false;
        }

        void SendWhisper(string to, string text)
        {
            if (text.Length == 0) return;
            s_whisperTo = to;
            _pump.Send(new C2S_Chat { Channel = ChatChannel.Whisper, Text = text, Target = to });
        }

        (string text, Color color)? FormatSocialChat(S2C_ChatBroadcast c)
        {
            if (c.Channel == ChatChannel.Whisper)
            {
                bool mine = S != null && c.SenderId == S.CharId;
                if (!mine) s_whisperFrom = c.SenderName;
                var other = mine ? c.TargetName : c.SenderName;
                string t;
                switch (c.WhisperKind)
                {
                    case 1: t = mine ? $"[친구] [{other}]에게 귓말 : {c.Text}" : $"[친구] [{other}]의 귓말 : {c.Text}"; break;   // s_01324 · s_01326
                    case 2: t = mine ? $"[길드] [{other}]에게 귓말 : {c.Text}" : $"[길드] [{other}]의 귓말 : {c.Text}"; break;   // s_01277 · s_01279
                    default: t = mine ? $"{other}에게 귓말 : {c.Text}" : $"{other}의 귓말 : {c.Text}"; break;                // s_01250 · 받는 쪽은 같은 꼴로 추정
                }
                return (t, WhisperColor);
            }
            if (c.Channel == ChatChannel.Crew) return ($"[크루] {c.SenderName}: {c.Text}", CrewChatColor);
            return null;
        }

        // ------------------------------------------------------------------ 서버 메시지

        /// <summary>소셜 메시지면 처리하고 true (TownController.cs Handle default)</summary>
        bool HandleSocial(object msg)
        {
            if (_sBox == null) return false;
            switch (msg)
            {
                // ---- 귓속말 ----
                case S2C_WhisperFail wf:
                    Hud?.AddChatLine(wf.Code == WhisperFailCode.NotOnline ? $"{wf.TargetName} 플레이어는 접속중이 아닙니다."   // s_01249
                        : wf.Code == WhisperFailCode.Spam ? "[일반] 스팸 메시지 제한 상태입니다."                               // s_01251
                        : "자기 자신에게는 귓속말을 보낼 수 없습니다.", WhisperColor, ChatChannel.Whisper);                     // 리메이크 안내 (귓속말 보기 탭에도 — QA-27)
                    return true;

                // ---- 거래 ----
                case S2C_TradeRequested tr:
                    _sBox.Ask($"{tr.FromName}님이 거래를 신청하였습니다.\n수락하시겠습니까?",   // s_00793
                        yes => _pump.Send(new C2S_TradeAnswer { FromId = tr.FromId, Accept = yes }), SocialRules.AnswerSeconds);
                    return true;
                case S2C_TradeOpen to:
                    _deal.NetName = S.Name;
                    _deal.Open(to.PartnerName);
                    _inv?.SetVisible(true);   // 가방에서 끌어 올리므로 같이 엶
                    return true;
                case S2C_TradeState ts:
                    _deal.SetState(ts);
                    return true;
                case S2C_TradeResult r:
                    if (r.Closed) _deal.Close();
                    SocialNotice(TradeText(r.Code, r.Name), r.Code < 0 && r.Code != TradeCode.Cancelled);
                    return true;

                // ---- 친구 ----
                case S2C_FriendInvited fi:
                    _sBox.Ask($"{fi.FromName}님이 친구초대를 하였습니다. 수락하시겠습니까?",   // s_00790
                        yes => _pump.Send(new C2S_FriendAnswer { FromId = fi.FromId, Accept = yes }), SocialRules.AnswerSeconds);
                    return true;
                case S2C_FriendResult fr:
                    SocialNotice(FriendText(fr.Code, fr.Name), fr.Code < 0 || fr.Code == FriendCode.NotFound);
                    return true;
                case S2C_FriendOpResult fo:
                    SocialNotice(FriendOpText(fo), fo.Code != FriendOpCode.Ok);
                    return true;
                case S2C_FriendList fl:
                    s_friendList = fl;
                    _phone.SetFriends(fl);
                    return true;
                case S2C_FriendStatus fs:
                    if (_phone.SetFriendStatus(fs.Friend)) Hud?.AddChatLine($"{fs.Friend.Name}님이 접속했습니다.", FriendOnColor);   // s_00354
                    return true;

                // ---- 쪽지 ----
                case S2C_MailList ml:
                    _phone.SetMails(ml);
                    return true;
                case S2C_MailResult mr:
                    OnMailResult(mr);
                    return true;
                case S2C_MailArrived ma:
                    Hud?.AddNotice($"새 메시지 {ma.Unread} 개");   // s_00393
                    if (_phone.Visible) _pump.Send(new C2S_MailList());
                    return true;

                // ---- 마켓 ----
                case S2C_MarketList mkl:
                    _market.SetList(mkl);
                    return true;
                case S2C_MarketMine mm:
                    _market.SetMine(mm);
                    return true;
                case S2C_MarketResult mres:
                    OnMarketResult(mres);
                    return true;
                case S2C_MarketSold sold:
                    Hud?.AddNotice($"판매된 아이템 : {SocialKit.ItemName(sold.ItemId)}{(sold.Count > 1 ? $" {sold.Count}개" : "")}");   // s_02026
                    Hud?.AddNotice($"인출 가능 금액 : {SocialKit.Won(sold.Gains)}");   // s_02027
                    if (sold.AllSold) Hud?.AddNotice($"{sold.Count}개 판매목록이 모두 팔렸습니다");   // s_02028
                    _market.Reload();
                    return true;

                // ---- 크루 ----
                case S2C_CrewCreateAsk ca:
                    _sBox.Ask($"{ca.LeaderName}님이 [{ca.CrewName}] 크루 창설을\n신청하였습니다. 크루 창설에 동의하십니까?",   // s_01253
                        yes => _pump.Send(new C2S_CrewCreateAnswer { LeaderId = ca.LeaderId, Accept = yes }), SocialRules.AnswerSeconds, "3단계 : 크루 동의 절차");   // s_00135
                    return true;
                case S2C_CrewInvited ci:
                    _sBox.Ask($"{ci.FromName}님이 [{ci.CrewName}] 크루에\n초대했습니다. 수락하시겠습니까?",   // s_00789
                        yes => _pump.Send(new C2S_CrewInviteAnswer { FromId = ci.FromId, Accept = yes }), SocialRules.AnswerSeconds);
                    return true;
                case S2C_CrewResult cr:
                    OnCrewResult(cr);
                    return true;
                case S2C_CrewState cs:
                    s_crewState = cs;
                    _phone.SetCrew(cs);
                    return true;
                case S2C_CrewList cl:
                    _phone.ShowCrewList(cl);
                    return true;
            }
            return false;
        }

        /// <summary>실패는 원작 메시지 상자, 나머지는 채팅 창 알림</summary>
        void SocialNotice(string text, bool box)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (box) _sBox.Tell(text);
            else Hud?.AddNotice(SocialKit.Plain(text));
        }

        static string TradeText(TradeCode c, string name)
        {
            switch (c)
            {
                case TradeCode.Done: return "거래가 완료되었습니다.";                                   // s_02068
                case TradeCode.Requesting: return $"{name}님께 거래를 신청중입니다.";                     // s_00655
                case TradeCode.Opened: return "";
                case TradeCode.NotFound: return "사용자를 찾을 수 없습니다.";                             // s_01392
                case TradeCode.PartnerBusy: return "지금 거래 중인 캐릭터입니다.";                        // s_01561
                case TradeCode.Cancelled: return string.IsNullOrEmpty(name) ? "거래가 취소되었습니다." : $"{name}님이 거래를 취소하였습니다.";   // s_01563 · s_01562
                case TradeCode.NoAnswer: return "사용자가 응답이 없습니다.";                              // s_01579
                case TradeCode.TooFarCancel: return "거래 중인 상대와의 거리가 너무 멀어져 거래가 취소되었습니다.";   // s_01580
                case TradeCode.BagFull: return "인벤토리에 공간이 부족합니다.";                           // s_01581
                case TradeCode.PartnerBagFull: return "상대방 인벤토리에 공간이 부족합니다.";             // s_01582
                case TradeCode.NoGold: return "소지금액이 부족합니다.";                                   // s_01362
                case TradeCode.PartnerNoGold: return "상대방의 소지금액이 부족합니다.";                   // s_01583
                case TradeCode.Untradeable: return "거래가 불가능한 아이템입니다.";                       // s_00147
                case TradeCode.TooFar: return "상대와의 거리가 너무 멀어 거래를 할 수 없습니다.";          // s_00652
                case TradeCode.AlreadyRequesting: return "현재 거래 신청 대기가 있습니다.";               // s_00653
                case TradeCode.Busy: return "잠시 후 다시 시도해 주세요.";                                // 리메이크 (인벤토리 작업 중)
                case TradeCode.Locked: return "거래 내용을 변경할 수 없습니다.";                          // s_00151
                case TradeCode.GoldLimit: return "한번에 100억원까지 거래할 수 있습니다.";                // s_00154
                default: return $"에러코드 {(int)c}";                                                     // s_01587
            }
        }

        static string FriendText(FriendCode c, string name)
        {
            switch (c)
            {
                case FriendCode.Declined: return $"{name}가 친구신청제의를 거절했습니다.";                // s_01311
                case FriendCode.NotFound:
                case FriendCode.Offline: return $"{name}를 찾을 수 없습니다. 영문 아이디일 경우 대소문자를 확인해 주세요.";   // s_01312
                case FriendCode.Requested: return $"{name}에게 친구신청을 하였습니다.";                   // s_01313
                case FriendCode.NoAnswer: return $"{name}님이 응답이 없습니다.";                          // s_01314
                case FriendCode.Timeout: return "친구초대 응답 시간이 초과하였습니다.";                   // s_01315
                case FriendCode.Added: return $"{name}님이 친구 그룹에 추가되었습니다.";                  // 리메이크 (원작 s_00353 꼴)
                case FriendCode.PartnerBusy: return "상대방이 다른 친구초대에 응하고 있습니다.";          // s_01317
                case FriendCode.AlreadyFriend: return $"{name}는 이미 친구관계입니다.";                   // s_01318
                case FriendCode.MyListFull: return "친구목록이 가득차서 더이상 친구관계를 맺을수없습니다."; // s_01319
                case FriendCode.TheirListFull: return $"{name}의 친구목록이 가득차서 친구신청이 불가능합니다.";   // s_01320
                case FriendCode.Self: return "본인은 친구로 등록할 수 없습니다.";                         // s_00372
                case FriendCode.Twice: return "동시에 두사람에게 친구초대를 할 수 없습니다.";             // s_01316
                default: return "알수없는 이유로 친구신청에 실패하였습니다.";                             // s_01322
            }
        }

        string FriendOpText(S2C_FriendOpResult r)
        {
            if (r.Code == FriendOpCode.Ok)
                switch (r.Op)
                {
                    case FriendOp.Delete: return $"{r.Name}님이 친구목록에서 삭제되었습니다.";             // s_00355
                    case FriendOp.GroupDelete: return $"{r.Name}그룹을 그룹목록에서 삭제하였습니다.";      // s_00356
                    case FriendOp.Move: return $"{r.Name}님이 {_phone.LastMoveGroup}그룹에 추가되었습니다.";   // s_00353
                    default: return "";
                }
            switch (r.Code)
            {
                case FriendOpCode.GroupExists: return "이미 존재하는 그룹명입니다.";                      // s_01303
                case FriendOpCode.GroupLimit: return "그룹은 10개까지만 생성이 가능합니다.";             // s_01304
                case FriendOpCode.DefaultGroup: return "친구 그룹은 삭제할 수 없습니다.";                 // s_01306
                case FriendOpCode.GroupNotEmpty: return "해당 그룹의 친구를 먼저 삭제하십시오. \n오프라인 친구가 있을수도 있습니다.";   // s_01307
                case FriendOpCode.NotFriend: return "친구목록에 존재하지 않는 친구입니다.";              // s_01308
                case FriendOpCode.SameGroup: return "같은 그룹 내에선 이동불가.";                         // s_01309
                case FriendOpCode.BadName: return "그룹 이름을 입력해주세요";                             // s_00369
                default: return r.Op == FriendOp.Delete ? $"친구 삭제 실패 에러코드 : {(int)r.Code}" : $"에러코드 : {(int)r.Code}";   // s_01327 · s_01305
            }
        }

        void OnMailResult(S2C_MailResult r)
        {
            if (r.Code == MailCode.Ok)
            {
                if (r.Op == MailOp.Send) { _phone.MailSent(); Hud?.AddNotice("쪽지를 보냈습니다."); }   // 리메이크 안내 (원작 성공 문구 없음)
                else if (r.Op == MailOp.Take) { Hud?.AddNotice("아이템을 받았습니다."); _pump.Send(new C2S_MailList()); }   // s_02006
                else _pump.Send(new C2S_MailList());
                return;
            }
            string t;
            switch (r.Code)
            {
                case MailCode.System: t = "시스템 이상"; break;                                  // s_01995
                case MailCode.BadItem: t = r.Op == MailOp.Take ? "잘못된 아이템 입니다." : "정상적인 쪽지 아이템이 아닙니다."; break;   // s_02008 · s_01998
                case MailCode.NoText: t = "쪽지 내용이 없습니다."; break;                         // s_01996
                case MailCode.NoTarget: t = "대상 유저가 없거나 정상적이지 않습니다."; break;     // s_02000
                case MailCode.BoxFull: t = "수신자의 쪽지함이 꽉 찼습니다."; break;               // s_02001
                case MailCode.Self: t = "본인에겐 쪽지를 보낼수 없습니다."; break;                // s_01997
                case MailCode.NoItem: t = r.Op == MailOp.Take ? "쪽지에 아이템이 존재하지 않습니다." : "존재하지 않는 아이템 입니다."; break;   // s_02004 · s_02009
                case MailCode.BagFull: t = "인벤토리에 공간이 없습니다."; break;                  // s_02010
                case MailCode.NotAttachable: t = "쪽지에 첨부 할 수 없는 아이템 입니다."; break;  // s_01999
                case MailCode.NoFee: t = "아이템 첨부 수수료가 부족합니다."; break;               // s_02002
                case MailCode.TooLong: t = $"쪽지는 {SocialRules.MailTextMax}자까지 쓸 수 있습니다."; break;   // 리메이크 (원작 숫자 없음)
                case MailCode.InTrade: t = "거래 중에 아이템을 받을 수 없습니다."; break;         // s_02016
                case MailCode.Busy: t = "잠시 후 다시 시도해 주세요."; break;                     // 리메이크
                default: t = r.Op == MailOp.Take ? "쪽지를 받을 수 없습니다." : $"쪽지시스템 에러 패킷 : 9602, 코드 : {(int)r.Code}"; break;   // s_02007 · s_02003
            }
            _sBox.Tell(t);
        }

        void OnMarketResult(S2C_MarketResult r)
        {
            if (r.Code == MarketCode.Ok)
            {
                switch (r.Op)
                {
                    case MarketOp.Contract: _sBox.Tell("마켓 시스템과 계약되었습니다."); break;            // s_02024
                    case MarketOp.Buy: Hud?.AddNotice("아이템을 구매하였습니다."); break;                 // s_01355
                    case MarketOp.Withdraw: Hud?.AddNotice($"{SocialKit.Won(r.Amount)}을 인출하였습니다."); break;   // s_02020
                }
                _market.Reload();
                return;
            }
            string t;
            switch (r.Code)
            {
                case MarketCode.BadSlot: t = "잘못된 슬롯입니다."; break;                                  // s_01351
                case MarketCode.Gone: t = "판매목록에서 없어진 아이템입니다."; break;                      // s_01358
                case MarketCode.NotSelling: t = "판매등록중이 아닌 아이템입니다."; break;                  // s_01359
                case MarketCode.NotEnough: t = "살 수 있는 아이템 수가 모자랍니다."; break;                // s_01360
                case MarketCode.BagFull: t = r.Op == MarketOp.Push ? "이미 판매 슬롯에 아이템이 등록되어 있습니다." : "해당 인벤토리에 이미 다른 아이템이 있습니다."; break;   // s_01352 · s_01361
                case MarketCode.NoGold: t = r.Op == MarketOp.Contract ? "돈이 모자랍니다." : r.Op == MarketOp.Sell ? "수수료가 부족합니다." : "소지금액이 부족합니다."; break;   // s_02081 · s_00344 · s_01362
                case MarketCode.Untradeable: t = r.Op == MarketOp.Push ? "거래 불가 아이템입니다." : "거래 불가능한 아이템입니다."; break;   // s_01353 · s_01363
                case MarketCode.AlreadyContracted: t = "이미 계약되어 있습니다."; break;                  // s_02023
                case MarketCode.PriceChanged: t = "아이템의 가격이 변동되었습니다."; break;                // s_01364
                case MarketCode.OwnItem: t = "자신의 상품은 구입할 수 없습니다."; break;                   // s_01365
                case MarketCode.NotContracted: t = "마켓 시스템과 계약한 뒤 판매할 수 있습니다.\n(마켓 NPC [마켓등록])"; break;   // 리메이크 안내
                case MarketCode.SlotsFull: t = "이미 판매 슬롯에 아이템이 등록되어 있습니다."; break;      // s_01352
                case MarketCode.BadPrice: t = "금액 입력을 완료한 후에 판매시작해주세요."; break;          // s_00276
                case MarketCode.NoGains: t = "인출할 판매수익이 없습니다."; break;                         // 리메이크 안내
                case MarketCode.Busy: t = "잠시 후 다시 시도해 주세요."; break;                            // 리메이크
                default:
                    t = r.Op == MarketOp.Contract ? "마켓 시스템과 계약할 수 없습니다." : r.Op == MarketOp.Push ? $"Push Item Error: {(int)r.Code}"   // s_02025
                      : r.Op == MarketOp.Pop ? $"Pop Item Error: {(int)r.Code}" : $"Error 코드 {(int)r.Code}"; break;                                  // s_02021
            }
            _sBox.Tell(t);
            if (r.Code == MarketCode.PriceChanged || r.Code == MarketCode.Gone) _market.Reload();
        }

        void OnCrewResult(S2C_CrewResult r)
        {
            var crew = s_crewState;
            if (r.Code == CrewCode.Ok)
            {
                switch (r.Op)
                {
                    case CrewOp.Create:
                        Hud?.AddNotice($"\"{r.Name}\" 크루가 창설되었습니다.");   // s_01294
                        _sBox.Tell("크루 창설이 성공적으로 완료되었습니다.", "4단계 : 크루 창설 완료");   // s_00138 · s_00137
                        break;
                    case CrewOp.Invite:
                        Hud?.AddNotice(r.Name == S.Name ? $"\"{crew?.Name}\" 크루에 가입하였습니다." : $"{r.Name}님이 크루에 가입하였습니다.");   // s_01290 · s_01291
                        break;
                    case CrewOp.Leave: Hud?.AddNotice($"{r.Name}님이 크루에서 탈퇴하였습니다."); break;   // s_00360
                    case CrewOp.Kick: Hud?.AddNotice($"{r.Name}님이 크루에서 추방되었습니다."); break;    // s_00359
                    case CrewOp.Grade:
                    case CrewOp.Delegate:
                    {
                        // 상태(S2C_CrewState)가 결과보다 먼저 옴 → 바뀐 등급으로 s_00383~385
                        var g = CrewGrade.None;
                        if (crew != null) foreach (var m in crew.Members) if (m.Name == r.Name) g = m.Grade;
                        Hud?.AddNotice(g == CrewGrade.Master ? $"{r.Name}님이 크루장이 되었습니다." : g == CrewGrade.SubMaster ? $"{r.Name}님이 부크루장이 되었습니다." : $"{r.Name}님이 크루원이 되었습니다.");
                        break;
                    }
                }
                return;
            }
            string t;
            switch (r.Code)
            {
                case CrewCode.Declined: t = r.Op == CrewOp.Create ? $"{r.Name}님이 크루\n창설을 취소했습니다." : $"{r.Name}님이 크루 초대를 거부했습니다."; break;   // s_01263 · s_01264
                case CrewCode.Offline: t = $"{r.Name}님이 현재 오프라인입니다."; break;                     // s_01265
                case CrewCode.Invited: Hud?.AddNotice($"{r.Name}님에게 크루가입을 제의하였습니다."); return;   // s_01266
                case CrewCode.Timeout: t = "응답시간이 초과되었습니다."; break;                              // s_00429
                case CrewCode.Asked: _sBox.Tell("파티원에게 크루 창설 동의를 요청했습니다.\n모두 동의하면 크루가 창설됩니다.", "3단계 : 크루 동의 절차"); return;   // s_00135 + 리메이크 안내
                case CrewCode.AlreadyRequesting: t = r.Op == CrewOp.Create ? "이미 크루개설\n요청중입니다." : "동시에 두명의 플레이어를 크루에 초대할수는 없습니다."; break;   // s_01254 · s_01269
                case CrewCode.PartnerInvited: t = r.Op == CrewOp.Create ? "크루 초대에 응답중입니다." : $"{r.Name}님이 크루초대를 받은 상황이므로 가입제의가 불가능합니다."; break;   // s_01256 · s_01270
                case CrewCode.PartyHasCrew: t = r.Op == CrewOp.Create ? "파티원중에 이미 크루에\n가입된 사람이 있습니다." : $"{r.Name}님은 이미 소속된 크루가 있습니다."; break;   // s_01257 · s_01271
                case CrewCode.MemberLimit: t = "크루인원이 한계치에 도달해 더이상 가입이 불가능합니다."; break;   // s_01272
                case CrewCode.NoPermission: t = r.Op == CrewOp.Grade ? "크루장만 등급을 설정할 수 있습니다." : "크루초대권한이 없습니다."; break;   // s_01284 · s_01273
                case CrewCode.Self: t = "자기자신은 초대할 수 없습니다."; break;                              // s_01274
                case CrewCode.PartyTooSmall: t = "파티원이 부족합니다."; break;                               // s_01258
                case CrewCode.NoGold: t = "소지금이 부족합니다."; break;                                      // s_01259
                case CrewCode.LowLevel: t = "파티원이 레벨10\n이상이어야 합니다."; break;                     // s_01260
                case CrewCode.NotInCrew: t = "크루에 소속되어 있지 않습니다."; break;                         // s_01285
                case CrewCode.NotMember: t = "크루원이 아닙니다."; break;                                     // s_01286
                case CrewCode.SubMasterLimit: t = "부크루장은 3명까지만 설정할 수 있습니다."; break;          // s_01287
                case CrewCode.CannotPromote: t = "더이상 진급이 불가능합니다."; break;                        // s_01288
                case CrewCode.CannotDemote: t = "더이상 강등이 불가능합니다."; break;                         // s_01289
                case CrewCode.NameTaken: t = "이미 존재하는\n크루이름 입니다."; break;                        // s_01261
                case CrewCode.BadName:
                    switch (SocialRules.CheckCrewName(r.Name, ClientData.Data?.ForbiddenWords ?? new System.Collections.Generic.List<string>()))
                    {
                        case SocialRules.NameResult.Empty: t = "크루 이름을 입력해주세요."; break;                // s_00141
                        case SocialRules.NameResult.TooLong: t = "크루 이름이 너무 깁니다."; break;               // s_00143
                        default: t = "크루 이름에 금지어가\n포함되어 있습니다."; break;                           // s_00144
                    }
                    break;
                case CrewCode.MasterLeave: t = "크루원이 남아 있으면 크루장은 탈퇴할 수 없습니다.\n먼저 크루장을 위임해 주세요."; break;   // 리메이크 (원작 규칙 없음 — 26 문서 §8)
                case CrewCode.NotLeader: t = "크루 창설은 파티장이 신청합니다."; break;                       // 리메이크
                default:
                    t = r.Op == CrewOp.Create ? "크루 창설에 실패했습니다." : r.Op == CrewOp.Leave ? "크루탈퇴에 실패했습니다."   // s_01262 · s_01280
                      : r.Op == CrewOp.Kick ? "추방에 실패했습니다." : r.Op == CrewOp.Invite ? "알수없는 이유로 크루가입제의에 실패하였습니다." : $"에러코드 {(int)r.Code}"; break;   // s_01282 · s_01275 · s_01587
            }
            _sBox.Tell(t, r.Op == CrewOp.Create ? "크루 창설 실패" : null);   // s_00139
        }
    }
}
