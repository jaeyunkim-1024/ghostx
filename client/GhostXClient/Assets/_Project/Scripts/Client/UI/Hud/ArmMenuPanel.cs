using System;
using System.Collections.Generic;
using System.Linq;
using GhostX.Client.Net;
using GhostX.Client.View;
using GhostX.Shared.Net;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 요괴병기 메뉴 (원작 pet_menu.xml ID_PARTITION_PETMENU 84000 — 위 막대 + 탭 4개 생성·연성·합성·관리). 근거 01.Rebuild/03.원작_동작_분석/18-요괴병기_메뉴.md
    /// - 제노바 대화 [요괴병기] 로 엶 (중국판 exe 0x466018 → 0x494fd0(1)). 탭을 누르면 탭 번호(단추 − 84003)로 창을 바꿈 (exe 0x7aa7c0):
    ///   0 생성 = pet_create.xml (ArmCreateTab) · 1 연성 = petmake.xml (CubePanel — 따로 그 창) · 2 합성 = petcombine.xml (ArmCombineTab) · 3 관리 = petbank.xml (ArmBankTab)
    /// - 열 때 서버에 C2S_ArmMenuOpen → S2C_ArmInfo(창고 열린 칸 · 도감). 모든 요청은 그 NPC 곁에서만 (서버 확인).
    /// - 각 창은 원작 1024×768 전체 화면 → 화면 높이에 맞춰 키우고 가운데 (연성 창과 같은 배치). 바탕 BG(petbank_01 늘림)는 반투명 어둡게로 대신 (그래픽 개선).
    /// </summary>
    public sealed class ArmMenuPanel
    {
        public const int TabCreate = 0, TabMake = 1, TabCombine = 2, TabManage = 3;
        static readonly string[] TabIds = { "ID_PETMENU_BTN_CREATE", "ID_PETMENU_BTN_MAKE", "ID_PETMENU_BTN_COMBINE", "ID_PETMENU_BTN_MANAGE" };
        /// <summary>탭 단추 그림 x (petbank_02 394~514 세로 4상태 30px) — 지금 탭은 누른 그림(3번째 칸)</summary>
        static readonly int[] TabSrcX = { 0, 126, 253, 377 };

        readonly VisualElement _root, _layer, _dim, _tabMark;
        readonly OriginalPanel _menu;
        internal readonly ArmMsgBox Msg;
        readonly ArmCreateTab _create;
        readonly ArmCombineTab _combine;
        readonly ArmBankTab _bank;
        ArmTab _cur;

        internal readonly Func<SessionState> State;
        internal readonly Shader Toon;
        internal readonly ModelCatalog Weapons;
        /// <summary>서버로 보내기 (TownController._pump.Send)</summary>
        public Action<object> Send;
        /// <summary>원작 시스템 메시지 (위 가운데 sysmsg — LootFx)</summary>
        public Action<string, Color> OnSystem;
        /// <summary>연성 탭 (CubePanel 을 엶)</summary>
        public Action OnOpenMake;

        public int NpcId { get; private set; }
        public int BankSlots { get; private set; }
        public readonly HashSet<int> Dogam = new HashSet<int>();
        public bool InfoReady { get; private set; }

        public bool Visible => _layer.style.display == DisplayStyle.Flex;
        public bool Busy => _cur != null && _cur.Busy;

        public ArmMenuPanel(VisualElement root, Func<SessionState> state, Shader toon, ModelCatalog weapons)
        {
            _root = root; State = state; Toon = toon; Weapons = weapons;
            _layer = new VisualElement { name = "arm-menu", pickingMode = PickingMode.Position };
            _layer.style.position = Position.Absolute;
            _layer.style.left = 0; _layer.style.top = 0; _layer.style.right = 0; _layer.style.bottom = 0;
            _layer.style.display = DisplayStyle.None;
            root.Add(_layer);
            _dim = new VisualElement { pickingMode = PickingMode.Ignore };
            _dim.style.position = Position.Absolute;
            _dim.style.left = 0; _dim.style.top = 0; _dim.style.right = 0; _dim.style.bottom = 0;
            _dim.style.backgroundColor = new Color(0.02f, 0.03f, 0.06f, 0.72f);
            _layer.Add(_dim);

            _create = new ArmCreateTab(this, _layer);
            _combine = new ArmCombineTab(this, _layer);
            _bank = new ArmBankTab(this, _layer);

            _menu = new OriginalPanel(_layer, "pet_menu.xml", new[] { "ID_PETMENU_SPR_BG" });
            if (!_menu.Loaded) Debug.LogError("[GhostX] 원작 요괴병기 메뉴 막대(pet_menu.xml) 가 없음 → python -I tools/ui/import_hud_assets.py");
            else
                for (int i = 0; i < 4; i++) { int t = i; _menu.OnClick(TabIds[i], () => { GhostX.Client.Audio.GxAudio.Play("ui_btn_01"); ShowTab(t); }); }
            _tabMark = new VisualElement { pickingMode = PickingMode.Ignore };
            _tabMark.style.position = Position.Absolute;
            _menu.Root.Add(_tabMark);

            Msg = new ArmMsgBox(_layer);
            root.RegisterCallback<GeometryChangedEvent>(_ => Relayout());
            Relayout();
        }

        void Relayout()
        {
            float w = _root.layout.width, h = _root.layout.height;
            if (float.IsNaN(w) || w <= 0 || h <= 0) return;
            float s = Mathf.Min(h / 768f, w / 1024f);
            var pt = new Vector2((w / s - 1024f) * 0.5f, (h / s - 768f) * 0.5f);
            foreach (var t in new ArmTab[] { _create, _combine, _bank }) t.Layout(w, h, s, pt);
            if (_menu.Loaded) { _menu.OverridePt(pt); _menu.Layout(w, h, s); }
            Msg.Layout(w, h);
        }

        // ------------------------------------------------------------------ 열기·탭

        /// <summary>제노바 [요괴병기] → 메뉴 (처음 탭 = 원작 미확인 → 관리 (추정, 메뉴 막대 오른쪽 끝 · 연성 결과 "관리창에서 확인")</summary>
        public void Open(int npcId, int tab)
        {
            NpcId = npcId;
            InfoReady = false;
            Send?.Invoke(new C2S_ArmMenuOpen { NpcId = npcId });
            ShowTab(tab);
        }

        public void ShowTab(int tab)
        {
            if (tab == TabMake)
            {
                HideAll();
                _layer.style.display = DisplayStyle.None;
                OnOpenMake?.Invoke();
                return;
            }
            _layer.style.display = DisplayStyle.Flex;
            _layer.BringToFront();
            HideAll();
            _cur = tab == TabCreate ? (ArmTab)_create : tab == TabCombine ? _combine : _bank;
            _cur.Show();
            _menu.Root.BringToFront();   // 탭 막대는 창 위 (원작 메뉴가 창보다 앞)
            MarkTab(tab);
        }

        /// <summary>메뉴 막대의 지금 탭 표시 (원작 탭 단추 누른 그림)</summary>
        internal void MarkTab(int tab)
        {
            var b = _menu.Get(TabIds[tab]);
            if (b == null) return;
            _tabMark.style.left = b.style.left; _tabMark.style.top = b.style.top;
            _tabMark.style.width = b.style.width; _tabMark.style.height = b.style.height;
            int x = TabSrcX[tab];
            _tabMark.style.backgroundImage = new StyleBackground(HudArt.Crop("petbank_02", x, 394 + 60, x + 117, 394 + 90));
            _tabMark.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
            _tabMark.BringToFront();
        }

        void HideAll()
        {
            foreach (var t in new ArmTab[] { _create, _combine, _bank }) t.Hide();
            _cur = null;
        }

        public void Close()
        {
            if (Busy) return;
            Msg.Close();
            HideAll();
            _layer.style.display = DisplayStyle.None;
        }

        // ------------------------------------------------------------------ 서버

        public void InventoryChanged()
        {
            if (Visible) _cur?.Refresh();
        }

        public bool Handle(object msg)
        {
            switch (msg)
            {
                case S2C_ArmInfo info:
                    BankSlots = info.BankSlots;
                    Dogam.Clear();
                    foreach (var d in info.Dogam) Dogam.Add(d);
                    InfoReady = true;
                    Debug.Log($"[GhostX] 요괴병기 메뉴 정보: 창고 {BankSlots}칸 · 도감 {Dogam.Count}종");
                    if (Visible) _cur?.Refresh();
                    return true;
                case S2C_ArmDogamAdded added:
                    // 얻은 요괴병기 도감 자동 등록 (진화 · 합성 · 연성 · 드롭 · 보상 · 상점 등 — 사용자 지정 2026-12-02 이슈 #9, 원작 근거 없음).
                    // 메뉴를 다시 열지 않아도 생성 목록 · J 도감에 바로 (알림 문구는 띄우지 않음)
                    foreach (var w in added.Weapons) Dogam.Add(w);
                    Debug.Log($"[GhostX] 요괴병기 도감 자동 등록: {string.Join(", ", added.Weapons.ConvertAll(w => ClientData.WeaponName(w)))}");
                    if (Visible) _cur?.Refresh();
                    return true;
                case S2C_ArmCombinePreview pv:
                    _combine.OnPreview(pv);
                    return true;
                case S2C_ArmResult r:
                    OnResult(r);
                    return true;
            }
            return false;
        }

        void OnResult(S2C_ArmResult r)
        {
            if (r.Code != ArmCode.Ok && r.Code != ArmCode.Expanded)
                Debug.LogWarning($"[GhostX] 요괴병기 메뉴 거절 ({ActionText(r.Action)}): {CodeText(r.Code)} · 대상 {r.ItemUid} 요괴병기 {r.WeaponItemId}");
            switch (r.Action)
            {
                case ArmAction.Seed:
                    if (r.Code == ArmCode.Ok)
                    {
                        Dogam.Add(r.Registered);
                        GhostX.Client.Audio.GxAudio.Play("ui_btn_02");   // 원작 아이템 사용 결과 0 (exe 0x5a5245)
                        Debug.Log($"[GhostX] 시드 도감 등록: {ClientData.WeaponName(r.Registered)}");
                    }
                    // 원작 결과 문구 (exe 0x5a5581 "이미 등록된 GX-Seed입니다." · 0x488019 s_01560) — 빨간 시스템 메시지
                    else if (r.Code == ArmCode.AlreadyRegistered) OnSystem?.Invoke("이미 등록된 GX-Seed입니다.", Color.red);
                    else if (r.Code == ArmCode.NotSeed) OnSystem?.Invoke("선택하신 아이템은 GX-Seed가 아닙니다.", Color.red);
                    else OnSystem?.Invoke($"#0x00000028 Error 코드 {(int)r.Code}", Color.red);   // s_01329 (그 밖)
                    return;
                case ArmAction.Expand:
                    if (r.Code == ArmCode.Expanded)
                    {
                        BankSlots = r.BankSlots;
                        OnSystem?.Invoke("요괴병기 창고 확장 완료.", Color.white);   // s_01975 흰 시스템 메시지 (exe 0x59d399 색 −1)
                        if (Visible) _cur?.Refresh();
                    }
                    else ExpandFailed(r.Code);
                    return;
            }
            if (Visible) _cur?.OnResult(r);
            else if (r.Code != ArmCode.Ok) OnSystem?.Invoke(CodeText(r.Code), Color.red);
        }

        /// <summary>창고 확장 실패 — 원작 메시지 상자 (s_02081 · s_01557)</summary>
        public void ExpandFailed(ArmCode c)
        {
            var text = c == ArmCode.NoGold ? "돈이 모자랍니다." : c == ArmCode.MaxSlots ? "더이상 확장이 불가능합니다." : $"#0x00000022 Error 코드 {(int)c}";
            if (Visible) Msg.Ok(text);
            else OnSystem?.Invoke(text, c == ArmCode.NoGold || c == ArmCode.MaxSlots ? Color.white : Color.red);
        }

        public void Tick(float dt)
        {
            if (!Visible) return;
            var kb = Keyboard.current;
            if (kb != null && kb.escapeKey.wasPressedThisFrame)
            {
                if (Msg.IsOpen) Msg.Close();
                else if (_cur == null || !_cur.Escape()) Close();
            }
            _cur?.Tick(dt);
        }

        // ------------------------------------------------------------------ 글

        internal static string ActionText(ArmAction a) => a switch
        {
            ArmAction.Move => "옮기기", ArmAction.Create => "생성", ArmAction.Combine => "합성", ArmAction.Release => "환원",
            ArmAction.Rename => "이름 변경", ArmAction.Expand => "창고 확장", ArmAction.Seed => "시드 등록", _ => "기타",
        };

        /// <summary>결과 코드 → 원작 문구 (주석 = 원작 문자열 번호)</summary>
        internal static string CodeText(ArmCode c) => c switch
        {
            ArmCode.Equipped => "장착한 요괴병기는\n옮기실 수 없습니다.",                       // s_01897
            ArmCode.BankFull => "요괴병기 창고 슬롯이 가득차 있습니다.",                       // s_01977
            ArmCode.NotInBank => "창고에 있는 요괴병기끼리만\n합성이 가능합니다.\n먼저 창고로 옮겨주세요.",   // s_01510
            ArmCode.CarryFull => "장착 요괴병기 수가 다 차서\n요괴병기를 회수할 수 없습니다.\n\n ps. 장착 요괴병기 슬롯 하나를\n 비워주세요.",   // s_01922
            ArmCode.OnlyOne => "당신에게는 현재 단 하나의\n 요괴병기가 있습니다.\n둘 이상의 요괴병기가 없다면\n환원은 불가능합니다.",   // s_00479
            ArmCode.NotRegistered => "도감에 등록되지 않은 요괴병기 입니다..",                // s_01980
            ArmCode.Material => "요괴병기 재료에 문제가 있습니다.",                             // s_01978
            ArmCode.Level => "적정레벨이 아닙니다.",                                           // s_01979
            ArmCode.BagFull => "요혼을 보상할 인벤토리\n공간이 부족합니다.정리해주세요.",       // s_01896
            ArmCode.BadPair => "합성이 불가능한 요괴병기를\n선택하셨습니다.",                   // s_01908
            ArmCode.Locked => "사용가능한 슬롯을 이용하세요.",                                 // s_01900
            ArmCode.TooFar => "요괴병기 시스템에 접속할 수 없는 곳입니다.",                     // 리메이크 문구 (NPC 곁이 아님)
            ArmCode.Busy => "잠시 후 다시 시도해 주세요.",
            ArmCode.Dead => "쓰러진 상태에서는 할 수 없습니다.",
            _ => $"요괴병기 시스템 오류 (코드 {(int)c})",
        };
    }

    /// <summary>요괴병기 메뉴의 탭 창 하나 (원작 xml 한 장)</summary>
    internal abstract class ArmTab
    {
        protected readonly ArmMenuPanel Host;
        protected readonly OriginalPanel P;

        protected ArmTab(ArmMenuPanel host, VisualElement parent, string xml, IEnumerable<string> hide)
        {
            Host = host;
            P = new OriginalPanel(parent, xml, hide?.ToArray());
            P.Root.style.display = DisplayStyle.None;
            if (!P.Loaded) Debug.LogError($"[GhostX] 원작 요괴병기 메뉴 창({xml}) 을 만들지 못함 → python -I tools/ui/import_hud_assets.py 로 반입 후 다시");
            else P.Root.pickingMode = PickingMode.Position;
        }

        public virtual bool Busy => false;
        public bool Shown => P.Root.style.display == DisplayStyle.Flex;

        public void Layout(float w, float h, float s, Vector2 pt)
        {
            if (!P.Loaded) return;
            P.OverridePt(pt);
            P.Layout(w, h, s);
        }

        public virtual void Show()
        {
            if (!P.Loaded) return;
            P.Root.style.display = DisplayStyle.Flex;
            P.Root.BringToFront();
            Refresh();
        }

        public virtual void Hide() => P.Root.style.display = DisplayStyle.None;
        public abstract void Refresh();
        public virtual void Tick(float dt) { }
        public virtual void OnResult(S2C_ArmResult r) { if (r.Code != ArmCode.Ok) Host.Msg.Ok(ArmMenuPanel.CodeText(r.Code)); }
        /// <summary>ESC 를 이 창이 먹었으면 true (작은 창 닫기 등)</summary>
        public virtual bool Escape() => false;

        protected SessionState S => Host.State();
        protected IEnumerable<ItemSlotInfo> Arms(byte container) =>
            S == null ? Enumerable.Empty<ItemSlotInfo>() : S.Items.Values.Where(i => i.Container == container && ClientData.Data.Items.TryGetValue(i.ItemId, out var d) && d.Type == GhostX.Shared.Data.ItemType.Weapon);
        protected ItemSlotInfo At(byte container, int slot) => Arms(container).FirstOrDefault(i => i.Slot == slot);

        /// <summary>요소 둘레 강조 테두리 (사이버펑크 청록 — 원작 고른 칸 그림이 없는 자리)</summary>
        protected VisualElement Frame(RectInt r)
        {
            var hl = new VisualElement { pickingMode = PickingMode.Ignore };
            hl.style.position = Position.Absolute;
            hl.style.left = r.x - 4; hl.style.top = r.y - 4; hl.style.width = r.width + 8; hl.style.height = r.height + 8;
            var c = new Color(0.25f, 0.95f, 0.9f, 1f);
            hl.style.borderTopWidth = hl.style.borderBottomWidth = hl.style.borderLeftWidth = hl.style.borderRightWidth = 3;
            hl.style.borderTopColor = hl.style.borderBottomColor = hl.style.borderLeftColor = hl.style.borderRightColor = c;
            hl.style.borderTopLeftRadius = hl.style.borderTopRightRadius = hl.style.borderBottomLeftRadius = hl.style.borderBottomRightRadius = 6;
            hl.style.display = DisplayStyle.None;
            P.Root.Add(hl);
            return hl;
        }

        protected RectInt RectOf(string id)
        {
            var e = P.Get(id);
            if (e == null) return new RectInt();
            return new RectInt((int)e.style.left.value.value, (int)e.style.top.value.value, (int)e.style.width.value.value, (int)e.style.height.value.value);
        }

        /// <summary>원작 창 안 위치(px) — 포인터 위치를 창 좌표로</summary>
        protected Vector2 Local(Vector2 panelPos) => P.Root.WorldToLocal(panelPos);
    }
}
