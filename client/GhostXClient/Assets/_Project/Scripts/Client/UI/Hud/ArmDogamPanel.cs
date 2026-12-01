using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GhostX.Client.Audio;
using GhostX.Client.Net;
using GhostX.Client.View;
using GhostX.Shared.Data;
using GhostX.Shared.Rules;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// J 요괴병기 도감 창 (QA-27 — 원작 pet_view.xml ID_PARTITION_PETVIEW 81000 + 상세 pet_viewdetail.xml 82000). 근거 01.Rebuild/03.원작_동작_분석/37-조작법_키_대조.md §8
    /// (한국판 도움말 1-2 「요괴병기 도감 : J」 · 요괴병기 속성 창 [도감] 단추 PETVIEW, 창 채우기는 중국판 hmzy.exe 0x7a4f00~0x7a6500 — 같은 엔진).
    /// - 목록(LST_PETLIST, 머리 단추 번호 · 타입 · LV · 이름 = 정렬): 요괴병기 전부 (원작 0x7a5730 — 줄 색:
    ///   LV − 5 ≤ 캐릭터 레벨이고 생성 재료가 가방에 다 있음 = 초록 0xff85e606 · 도감 등록(GX-Seed) = 흰색 · 등록 안 함 = 회색 0xff999999).
    ///   리메이크 1차 = items.csv 요괴병기 phase 1 (101종). 타입 칸 = 원작 무기형태 글 (0x7a58e9 스위치 s_00305~00309 → ArmText.Form)
    /// - PETCNT = 등록 수 ÷ 전체 × 100 「%.2f %」, 전부면 「100 %」 (0x7a541a — 원작 전체 128 = 원작 목록 수)
    /// - 고른 요괴병기: PIC 3D(요괴병기 XA_STAND), [상세정보](BTN_DETAILINFO) = 상세 창 — 이름 · 기본레벨 · 무기형태 · 타입 · 공격력 · 방어율 · 힘기체속인 ·
    ///   스킬 8 · 설명(list_arm comment) + 얻는 법(도감 data.js → data/arm_dogam.csv, 리메이크 추가 줄) · 생성 재료 (가방/창고/필요). [뒤로] = 목록.
    /// - 등록 목록은 서버 S2C_ArmInfo (C2S_ArmMenuOpen NpcId 0 = 도감만 — 어디서나 J)
    /// 그래픽: 원작 창 그림 그대로 반입(×2 업스케일) + 도현체 · UIBIG 규칙, 3D 요괴병기는 변환 모델.
    /// </summary>
    public sealed class ArmDogamPanel
    {
        static readonly string[] ListHide = { "ID_PETVIEW_SPR_MSCLK", "ID_PETVIEW_SPR_MSOVER" };
        static readonly RectInt ListRect = new RectInt(66, 364, 325, 288);   // 원작 LST_PETLIST 66,361 ~ 391,661 — 줄 높이 = 고른 줄 그림 MSCLK 24px
        const int RowH = 24, Rows = 12;
        /// <summary>열 x (목록 안) — 원작 머리 단추 NUM 70~112 · TYPE 116~184 · LV 188~230 · NAME 235~396</summary>
        static readonly int[] ColX = { 4, 50, 122, 169 }, ColW = { 42, 68, 42, 152 };
        static readonly Color Green = new Color(0x85 / 255f, 0xe6 / 255f, 0x06 / 255f), Grey = new Color(0x99 / 255f, 0x99 / 255f, 0x99 / 255f);
        static readonly Color RouteColor = new Color(0f, 1f, 1f);   // 원작 상세 창 제목 색 0xff00ffff

        readonly VisualElement _root;
        readonly OriginalPanel _list, _detail;
        readonly VisualElement _rows;
        readonly Func<SessionState> _state;
        readonly Func<ICollection<int>> _dogam;
        readonly Func<bool> _ready;
        readonly ModelCatalog _weapons;
        readonly UiStage _listStage, _detailStage;
        GameObject _listPet, _detailPet;
        int _listPetW, _detailPetW;

        readonly List<int> _all = new List<int>();
        readonly List<int> _order = new List<int>();
        int _sortCol, _scroll, _sel, _hover;
        bool _desc;
        // 피드백 13 (2026-11-30 사용자 요청 — 원작 도감엔 없음, 리메이크 개선): 이름 검색(부분 일치) · 전체/등록/미등록 보기
        TextField _search;
        readonly Button[] _filterBtn = new Button[3];
        int _filter;          // 0 전체 · 1 등록만 · 2 미등록만
        string _query = "";
        /// <summary>검색칸에 글자 입력 중 (게임 키 잠금 — TownHud.TypingSources)</summary>
        public bool Typing => UiKit.HasFocusWithin(_search);   // 안쪽 글자 칸 포커스 포함 (#48 — == 비교는 Unity 6 에서 입력 중에도 false)
        static Dictionary<int, string[]> s_routes;

        /// <summary>서버로 보내기 (도감 등록 목록 요청)</summary>
        public Action<object> Send;
        public bool Visible => _list.Loaded && (_list.Root.style.display == DisplayStyle.Flex || _detail.Root.style.display == DisplayStyle.Flex);

        public ArmDogamPanel(VisualElement root, Func<SessionState> state, Func<ICollection<int>> dogam, Func<bool> ready, Shader toon, ModelCatalog weapons)
        {
            _root = root; _state = state; _dogam = dogam; _ready = ready; _weapons = weapons;
            _list = new OriginalPanel(root, "pet_view.xml", ListHide);
            _detail = new OriginalPanel(root, "pet_viewdetail.xml");
            _list.Root.style.display = DisplayStyle.None;
            _detail.Root.style.display = DisplayStyle.None;
            if (!_list.Loaded || !_detail.Loaded) { Debug.LogError("[GhostX] 요괴병기 도감 창(pet_view.xml · pet_viewdetail.xml)을 못 읽음 → python -I tools/ui/import_hud_assets.py"); return; }
            _list.Root.pickingMode = PickingMode.Position;
            _detail.Root.pickingMode = PickingMode.Position;

            _rows = new VisualElement { pickingMode = PickingMode.Position };
            _rows.style.position = Position.Absolute;
            _rows.style.left = ListRect.x; _rows.style.top = ListRect.y; _rows.style.width = ListRect.width; _rows.style.height = ListRect.height;
            _rows.style.overflow = Overflow.Hidden;
            _rows.RegisterCallback<WheelEvent>(e => { _scroll = Mathf.Clamp(_scroll + (e.delta.y > 0 ? 1 : -1), 0, Math.Max(0, _order.Count - Rows)); DrawList(); e.StopPropagation(); });
            _list.Root.Add(_rows);
            BuildFilter();

            _list.OnClick("ID_PETVIEW_BTN_NUM", () => Sort(0));
            _list.OnClick("ID_PETVIEW_BTN_TYPE", () => Sort(1));
            _list.OnClick("ID_PETVIEW_BTN_LV", () => Sort(2));
            _list.OnClick("ID_PETVIEW_BTN_NAME", () => Sort(3));
            _list.OnClick("ID_PETVIEW_BTN_CLOSE", () => { GxAudio.Play("ui_btn_01"); Close(); });
            _list.OnClick("ID_PETVIEW_BTN_DETAILINFO", () => { GxAudio.Play("ui_btn_01"); OpenDetail(); });
            _detail.OnClick("ID_PETVIEWDETAIL_BTN_BACK", () => { GxAudio.Play("ui_btn_01"); BackToList(); });
            _detail.OnClick("ID_PETVIEWDETAIL_BTN_CLOSE", () => { GxAudio.Play("ui_btn_01"); Close(); });
            _detail.SetText("ID_PETVIEWDETAIL_TXT_TITLE1", "스킬정보");                     // 원작 견본 u_00280 (생성 창과 같은 칸)
            _detail.SetText("ID_PETVIEWDETAIL_TXT_TITLE2", "생성 재료 (가방/창고/필요)");   // u_00282

            _listStage = new UiStage("요괴병기 도감", new Vector2(169, 138), toon, 1.6f);
            _detailStage = new UiStage("요괴병기 도감 상세", new Vector2(169, 138), toon, 1.6f);
            var lp = _list.Get("ID_PETVIEW_SPR_PIC"); var dp = _detail.Get("ID_PETVIEWDETAIL_SPR_PIC");
            if (lp != null) _listStage.Bind(lp); else Debug.LogError("[GhostX] 도감 창 3D 칸(ID_PETVIEW_SPR_PIC) 없음");
            if (dp != null) _detailStage.Bind(dp); else Debug.LogError("[GhostX] 도감 상세 창 3D 칸(ID_PETVIEWDETAIL_SPR_PIC) 없음");
            // 그리는 순서 (피드백 17 과 같은 문제): pet_view.xml 은 PIC(81002)가 원형 바탕 YVIEW01(petbank_02 불투명 회색 원)보다 앞 줄이라 xml 순서대로 쌓으면 3D 가 가려짐.
            // 원작은 창 그림 → 3D(PIC 칸) → WINDOW 테두리 순 (중국판 exe 0x7a6878 PIC·WINDOW 숨김 → 0x7a6f17 3D → 0x7a6f3d WINDOW). 39-요괴병기_생성_3D_칸.md
            ArmPet.PicUnderWindow(_list, lp, "ID_PETVIEW_SPR_WINDOW");
            ArmPet.PicUnderWindow(_detail, dp, "ID_PETVIEWDETAIL_SPR_WINDOW");
            _listStage.Active = false; _detailStage.Active = false;
        }

        /// <summary>검색칸 + 보기 단추 3개 — 원작 창 빈 띠(목록 머리줄 331 위, y 295~325)에 (원작 그림 없음 → 도현체 · 어두운 판)</summary>
        void BuildFilter()
        {
            var bar = new VisualElement { pickingMode = PickingMode.Position };
            bar.style.position = Position.Absolute;
            bar.style.left = 50; bar.style.top = 296; bar.style.width = 390; bar.style.height = 28;
            bar.style.flexDirection = FlexDirection.Row; bar.style.alignItems = Align.Center;
            _search = new TextField { maxLength = 16 };
            _search.style.width = 190; _search.style.height = 26; _search.style.marginLeft = 0; _search.style.marginRight = 6;
            _search.style.fontSize = 14;
            var input = _search.Q("unity-text-input");
            if (input != null) { input.style.backgroundColor = new Color(0.05f, 0.07f, 0.1f, 0.9f); input.style.color = Color.white; }
            var hint = new Label("이름 검색") { pickingMode = PickingMode.Ignore };
            hint.style.position = Position.Absolute; hint.style.left = 8; hint.style.top = 4; hint.style.fontSize = 13; hint.style.color = Grey;
            _search.Add(hint);
            _search.RegisterValueChangedCallback(e =>
            {
                _query = (e.newValue ?? "").Trim();
                hint.style.display = string.IsNullOrEmpty(e.newValue) ? DisplayStyle.Flex : DisplayStyle.None;
                _scroll = 0; Refresh();
            });
            _search.RegisterCallback<KeyDownEvent>(e => { if (e.keyCode == KeyCode.Escape) { _search.Blur(); e.StopPropagation(); } });
            bar.Add(_search);
            string[] names = { "전체", "등록", "미등록" };
            for (int i = 0; i < 3; i++)
            {
                int k = i;
                var b = new Button(() => { GxAudio.Play("ui_btn_01"); _filter = k; _scroll = 0; DrawFilter(); Refresh(); }) { text = names[i] };
                b.style.width = 60; b.style.height = 26; b.style.marginLeft = 0; b.style.marginRight = 4; b.style.fontSize = 13;
                b.style.paddingLeft = 0; b.style.paddingRight = 0;
                _filterBtn[i] = b;
                bar.Add(b);
            }
            _list.Root.Add(bar);
            DrawFilter();
        }

        void DrawFilter()
        {
            for (int i = 0; i < 3; i++)
            {
                var b = _filterBtn[i]; if (b == null) continue;
                bool on = i == _filter;
                b.style.backgroundColor = on ? new Color(0.1f, 0.45f, 0.5f, 0.95f) : new Color(0.08f, 0.1f, 0.13f, 0.9f);
                b.style.color = on ? Color.white : Grey;
            }
        }

        bool PassFilter(int w, ICollection<int> dogam)
        {
            if (_filter == 1 && !dogam.Contains(w)) return false;
            if (_filter == 2 && dogam.Contains(w)) return false;
            return _query.Length == 0 || ClientData.WeaponName(w).IndexOf(_query, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public void Layout(float w, float h, float s)
        {
            if (!_list.Loaded) return;
            _list.Layout(w, h, s);
            _detail.Layout(w, h, s);
        }

        // ------------------------------------------------------------------ 열기 · 닫기

        public void Toggle() { if (Visible) Close(); else Open(); }

        public void Open()
        {
            if (!_list.Loaded) return;
            GxAudio.Play("ui_btn_01");
            Send?.Invoke(new GhostX.Shared.Net.C2S_ArmMenuOpen { NpcId = 0 });   // 등록 목록 새로 (서버 NpcId 0 = 도감만)
            _detail.Root.style.display = DisplayStyle.None; _detailStage.Active = false;
            _list.Root.style.display = DisplayStyle.Flex;
            _list.Root.BringToFront();
            _listStage.Active = true;
            Refresh();
        }

        public void Close()
        {
            if (!_list.Loaded) return;
            _list.Root.style.display = DisplayStyle.None;
            _detail.Root.style.display = DisplayStyle.None;
            _listStage.Active = false; _detailStage.Active = false;
        }

        void OpenDetail()
        {
            if (_sel == 0) return;   // 고른 요괴병기 없음 (원작 상세 단추도 고른 줄이 있어야 — 추정)
            OriginalPanel.OptHelpShareDrag("pet_view.xml", "pet_viewdetail.xml");   // 두 창은 원작에서 같은 자리 (pt −510) — 끌어 옮긴 자리도 같이
            _list.Root.style.display = DisplayStyle.None; _listStage.Active = false;
            _detail.Root.style.display = DisplayStyle.Flex;
            _detail.Root.BringToFront();
            _detailStage.Active = true;
            FillDetail();
        }

        void BackToList()
        {
            OriginalPanel.OptHelpShareDrag("pet_viewdetail.xml", "pet_view.xml");
            _detail.Root.style.display = DisplayStyle.None; _detailStage.Active = false;
            _list.Root.style.display = DisplayStyle.Flex;
            _list.Root.BringToFront();
            _listStage.Active = true;
            Refresh();
        }

        /// <summary>ESC: 상세 창이면 목록으로, 목록이면 닫기 (원작: 위 창부터 닫음). 먹었으면 true</summary>
        public bool Escape()
        {
            if (!Visible) return false;
            if (_detail.Root.style.display == DisplayStyle.Flex) BackToList(); else Close();
            return true;
        }

        // ------------------------------------------------------------------ 목록

        void Sort(int col)
        {
            GxAudio.Play("ui_btn_01");
            if (_sortCol == col) _desc = !_desc; else { _sortCol = col; _desc = false; }
            Refresh();
        }

        static int Lv(int w) =>
            ClientData.Data.ArmCreates.TryGetValue(w, out var c) ? c.ReqLevel
            : ClientData.Data.WeaponLevels.TryGetValue(w, out var wl) ? wl.BaseLevel : 0;

        static int FamilyOf(int w) => ClientData.Data.Items.TryGetValue(w, out var d) ? d.Family : 0;

        /// <summary>등록 목록이 바뀜 (서버 S2C_ArmInfo · 시드 등록) 또는 가방이 바뀜 (초록 = 재료 다 있음)</summary>
        public void Refresh()
        {
            if (!_list.Loaded || !Visible) return;
            var d = ClientData.Data;
            if (_all.Count == 0)
                foreach (var it in d.Items.Values)
                    if (it.Type == ItemType.Weapon && it.Phase == 1) _all.Add(it.Id);   // 1차 요괴병기 (2차 = 중국판 전용은 2차 배포 때)
            Func<int, IComparable> key;
            if (_sortCol == 1) key = w => FamilyOf(w);
            else if (_sortCol == 2) key = w => Lv(w);
            else if (_sortCol == 3) key = w => ClientData.WeaponName(w);
            else key = w => w;
            var dg = _dogam();
            var shown = _all.Where(w => PassFilter(w, dg));   // 피드백 13 검색 · 보기 (PETCNT 는 전체 기준 그대로)
            var rows = _desc ? shown.OrderByDescending(key).ThenBy(w => w) : shown.OrderBy(key).ThenBy(w => w);
            _order.Clear(); _order.AddRange(rows);
            _scroll = Mathf.Clamp(_scroll, 0, Math.Max(0, _order.Count - Rows));
            if (_sel == 0 && _order.Count > 0) _sel = _order[0];
            DrawList();
            ShowPet(_listStage, ref _listPet, ref _listPetW, _sel);
            var dogam = _dogam();
            int reg = _all.Count(w => dogam.Contains(w));
            // 원작 0x7a541a: 등록 수 = 전체면 "100 %", 아니면 등록 ÷ 전체 × 100 "%.2f %"
            _list.SetText("ID_PETVIEW_TXT_PETCNT", !_ready() ? "" : reg >= _all.Count && _all.Count > 0 ? "100 %" : $"{(_all.Count > 0 ? reg * 100f / _all.Count : 0f):0.00} %");
            if (_detail.Root.style.display == DisplayStyle.Flex) FillDetail();
        }

        void DrawList()
        {
            _rows.Clear();
            var s = _state();
            var dogam = _dogam();
            if (!_ready()) { _rows.Add(Text("불러오는 중…", 14, Grey)); return; }
            var click = HudArt.Crop("yogeect_01", 682, 463, 1022, 487);   // 원작 고른 줄 MSCLK
            var over = HudArt.Crop("yogeect_01", 682, 487, 1022, 511);    // 원작 올린 줄 MSOVER
            for (int i = 0; i < Rows && _scroll + i < _order.Count; i++)
            {
                int w = _order[_scroll + i];
                var row = new VisualElement { pickingMode = PickingMode.Position };
                row.style.position = Position.Absolute;
                // 고른 줄 그림은 원작 51~391 (목록보다 15px 왼쪽에서 시작) → 목록 안 −15
                row.style.left = -15; row.style.top = i * RowH; row.style.width = 340; row.style.height = RowH;
                var bg = w == _sel ? click : w == _hover ? over : null;
                if (bg != null) { row.style.backgroundImage = new StyleBackground(bg); row.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100)); }
                var color = RowColor(s, dogam, w);
                var cols = new[] { (_scroll + i + 1).ToString(), ArmText.Form(FamilyOf(w)), Lv(w).ToString(), ClientData.WeaponName(w) };
                for (int c = 0; c < 4; c++)
                {
                    var l = Text(cols[c], 14, color);
                    l.style.position = Position.Absolute; l.style.left = ColX[c] + 15; l.style.width = ColW[c]; l.style.top = 0; l.style.height = RowH;
                    UiKit.Ellipsis(l);
                    l.style.unityTextAlign = c == 3 ? TextAnchor.MiddleLeft : TextAnchor.MiddleCenter;
                    row.Add(l);
                }
                row.RegisterCallback<PointerEnterEvent>(_ => { if (_hover != w) { _hover = w; DrawList(); } });
                row.RegisterCallback<PointerDownEvent>(e =>
                {
                    if (e.button != 0) return;
                    e.StopPropagation();
                    if (e.clickCount >= 2) { _sel = w; GxAudio.Play("ui_btn_01"); OpenDetail(); return; }   // 두 번 누르기 = 상세 (리메이크 편의)
                    if (_sel == w) return;
                    GxAudio.Play("ui_btn_01");
                    _sel = w;
                    DrawList();
                    ShowPet(_listStage, ref _listPet, ref _listPetW, _sel);
                });
                _rows.Add(row);
            }
        }

        /// <summary>원작 0x7a584a~0x7a5893 줄 색</summary>
        static Color RowColor(SessionState s, ICollection<int> dogam, int w)
        {
            if (s != null && Lv(w) - 5 <= s.Level && HasMaterials(s, w)) return Green;
            return dogam.Contains(w) ? Color.white : Grey;
        }

        /// <summary>원작 0x7a4c30: 생성 재료 6칸이 가방에 모두 필요 개수 이상</summary>
        static bool HasMaterials(SessionState s, int w)
        {
            if (!ClientData.Data.ArmCreates.TryGetValue(w, out var c) || c.Materials.Count == 0) return false;
            foreach (var (item, n) in c.Materials) if (BagCount(s, item) < n) return false;
            return true;
        }

        static int BagCount(SessionState s, int item) => s == null ? 0 : s.Items.Values.Where(i => i.Container == 0 && i.ItemId == item).Sum(i => i.Count);

        void ShowPet(UiStage stage, ref GameObject pet, ref int petW, int w)
        {
            if (w == petW) return;
            if (pet != null) { stage.Remove(pet); pet = null; }
            petW = w;
            if (w == 0) return;
            pet = ArmPet.Spawn(stage, _weapons, w, 0.5f, 1.2f, 1.6f, 0.15f);
            ArmPet.Play(pet, _weapons, w, "XA_STAND", WrapMode.Loop);
        }

        // ------------------------------------------------------------------ 상세

        void FillDetail()
        {
            int w = _sel;
            var d = ClientData.Data;
            ShowPet(_detailStage, ref _detailPet, ref _detailPetW, w);
            d.Items.TryGetValue(w, out var def);
            d.WeaponLevels.TryGetValue(w, out var wl);
            d.ArmCreates.TryGetValue(w, out var c);
            int lv = wl?.BaseLevel ?? Lv(w);
            const string P = "ID_PETVIEWDETAIL_TXT_";
            // 원작 견본 글 · 채우는 순서 (중국판 exe 0x7a5c80~0x7a60d4): 이름 · 기본레벨(s_00498) · 무기형태(s_00499~) · 타입 · 공격력(s_00504) · 방어율(s_00505) · 힘기체속인(u_00279)
            _detail.SetText(P + "NAME", $"{ArmText.Code(w)} {ClientData.WeaponName(w)}".Trim());
            _detail.SetText(P + "INFO1", $"기본레벨 : {lv}");
            _detail.SetText(P + "INFO2", $"무기형태 : {ArmText.Form(def?.Family ?? 0)}");
            _detail.SetText(P + "EXTRATYPE", $"타입: {ArmText.Kind(w)}");
            _detail.SetText(P + "INFO3", $"공격력 : {def?.Atk ?? 0}");
            _detail.SetText(P + "INFO4", $"방어율 : {def?.Def ?? 0}");
            var names = new[] { "힘", "기", "체", "속", "인" };
            for (int i = 0; i < 5; i++)
            {
                int v = wl != null ? WeaponExpRules.Stat(wl, i, lv) : -1;
                _detail.SetText($"{P}INFO{5 + i}", v >= 0 ? $"{names[i]}: + {v}" : $"{names[i]}: -");
            }
            // 스킬 8칸 (요괴병기 기본 스킬 — weapon_skills.csv = 원작 list_arm skill 8칸)
            d.WeaponSkills.TryGetValue(w, out var slots);
            for (int i = 0; i < 8; i++)
            {
                int sk = slots != null && i < slots.Length ? slots[i] : 0;
                _detail.SetText($"{P}SKILL{i + 1}", sk != 0 && d.Skills.TryGetValue(sk, out var sd) ? sd.Name : "");
            }
            // 설명 (원작 list_arm comment) + 얻는 법 (도감 data.js — 리메이크 확정 획득 경로)
            var com = _detail.Get<ScrollView>("ID_PETVIEWDETAIL_HIS_COMMENT");
            if (com != null)
            {
                com.Clear();
                if (c != null && !string.IsNullOrEmpty(c.Comment)) com.Add(Text(c.Comment, 13, Color.white, wrap: true));
                var route = Routes(w);
                if (route.Length > 0)
                {
                    com.Add(Text("[얻는 법]", 13, RouteColor, wrap: true));
                    foreach (var r in route) com.Add(Text("· " + r, 13, RouteColor, wrap: true));
                }
            }
            // 생성 재료 (가방/창고/필요) — 모자라면 빨강 (생성 창과 같은 표시 — ArmCreateTab). 6칸을 ITEM1 · ITEM2 에 반씩
            var s = _state();
            var lines = c == null ? new List<(string, bool)>() : c.Materials.Select(m =>
            {
                int have = BagCount(s, m.ItemId);
                d.Items.TryGetValue(m.ItemId, out var md);
                return ($"{md?.Name ?? m.ItemId.ToString()} ({have}/0/{m.Count})", have >= m.Count);
            }).ToList();
            int half = (lines.Count + 1) / 2;
            FillMats("ID_PETVIEWDETAIL_HIS_ITEM1", lines.Take(half));
            FillMats("ID_PETVIEWDETAIL_HIS_ITEM2", lines.Skip(half));
        }

        void FillMats(string id, IEnumerable<(string Text, bool Ok)> lines)
        {
            var sv = _detail.Get<ScrollView>(id);
            if (sv == null) return;
            sv.Clear();
            foreach (var (t, ok) in lines) sv.Add(Text(t, 12, ok ? Color.white : new Color(1f, 0.45f, 0.45f), wrap: true));
        }

        /// <summary>data/arm_dogam.csv (tools/data/gen_arm_dogam.py — 도감 data.js remake.detail). 없으면 Error 한 번 후 빈 줄</summary>
        static string[] Routes(int w)
        {
            if (s_routes == null)
            {
                s_routes = new Dictionary<int, string[]>();
                var path = Path.Combine(Application.streamingAssetsPath, "data", "arm_dogam.csv");
                if (!File.Exists(path)) Debug.LogError($"[GhostX] 요괴병기 도감 「얻는 법」 표가 없음: {path} → python -I tools/data/gen_arm_dogam.py 후 dotnet build server/src/GhostX.Shared");
                else
                    foreach (var raw in File.ReadAllLines(path))
                    {
                        if (raw.Length == 0 || raw[0] == '#' || raw.StartsWith("weapon_id")) continue;
                        int comma = raw.IndexOf(',');
                        if (comma > 0 && int.TryParse(raw.Substring(0, comma), out var id)) s_routes[id] = raw.Substring(comma + 1).Split('|');
                    }
            }
            return s_routes.TryGetValue(w, out var r) ? r : Array.Empty<string>();
        }

        static Label Text(string s, float size, Color c, bool wrap = false)
        {
            var l = new Label(s) { pickingMode = PickingMode.Ignore, enableRichText = false };
            l.style.fontSize = size; l.style.color = c;
            l.style.whiteSpace = wrap ? WhiteSpace.Normal : WhiteSpace.NoWrap;
            l.style.marginTop = 0; l.style.marginBottom = 1; l.style.paddingTop = 0; l.style.paddingBottom = 0;
            l.style.unityTextOutlineColor = new Color(0f, 0f, 0f, 0.85f); l.style.unityTextOutlineWidth = 0.5f;
            return l;
        }

        // ------------------------------------------------------------------ 매 프레임

        public void Tick()
        {
            if (!Visible) return;
            var kb = Keyboard.current;
            if (kb != null && kb.escapeKey.wasPressedThisFrame) Escape();
        }
    }
}
