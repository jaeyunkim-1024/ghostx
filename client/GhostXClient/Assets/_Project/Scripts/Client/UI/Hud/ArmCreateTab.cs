using System;
using System.Collections.Generic;
using System.Linq;
using GhostX.Client.Audio;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 요괴병기 메뉴 생성 탭 (원작 pet_create.xml ID_PARTITION_PETCREATE 83000). 근거 01.Rebuild/03.원작_동작_분석/18-요괴병기_메뉴.md
    /// - 목록(LST_PETLIST, 머리 단추 번호·타입·LV·이름 = 정렬) = 도감에 등록한 요괴병기 (원작 q_01512 "도감에 등록된 요괴병기는 재료와 요혼을 이용해 언제든지 다시 만들어낼 수 있습니다").
    ///   GX-Seed 를 가방에서 오른쪽 클릭 → 도감 등록 (s_01408). 목록에 무엇을 보이는지는 원작 코드 미확인 → 등록된 것만 (추정)
    /// - 고른 요괴병기: 3D(PIC), 코드·이름·타입·기본레벨·무기형태·공격력·방어율·힘기체속인 (원작 견본 글 u_00277~u_00292 · s_00497~s_00505), 스킬정보, 설명(HIS_COMMENT = 원작 list_arm comment),
    ///   생성 재료 (가방/창고/필요) (u_00282, ITEM1·ITEM2). 리메이크엔 캐릭터 창고가 없어 창고 개수는 0.
    /// - [생성]: 안 골랐으면 s_00495, 레벨 모자람 s_00506 (exe 0x7a9e65), 재료 모자람 s_00507 (exe 0x7a9ef3~), 아니면 s_00496 확인 → 서버.
    ///   성공 s_00494 "생성에 성공하였습니다. 관리창에서 확인해주십시오" (exe 0x7a80d1), 결과는 요괴병기 창고.
    /// </summary>
    internal sealed class ArmCreateTab : ArmTab
    {
        static readonly string[] Hidden = { "ID_PETCREATE_SPR_EMPTY", "ID_PETCREATE_SPR_WHITE", "ID_PETCREATE_SPR_MSCLK", "ID_PETCREATE_SPR_MSOVER" };
        static readonly RectInt ListRect = new RectInt(104, 228, 325, 300);   // 원작 LST_PETLIST 104,228 ~ 429,528
        const int RowH = 30, Rows = 10;
        /// <summary>열 x (목록 안) — 원작 머리 단추 NUM 105~147 · TYPE 151~219 · LV 223~265 · NAME 269~430</summary>
        static readonly int[] ColX = { 1, 47, 119, 165 }, ColW = { 42, 68, 42, 160 };

        readonly VisualElement _list, _info, _skills, _matHead;
        readonly List<int> _rows = new List<int>();
        int _sortCol = 2, _scroll;
        bool _desc;
        int _sel;
        readonly UiStage _stage;
        GameObject _pet;
        int _petWeapon;
        float _yesUntil = -1f;
        /// <summary>재료 줄 마우스 올림 = 가방과 같은 아이템 설명창 (재료 「얻는 곳」 몬스터 · 맵 — GitHub #31). 원작 ITEM1 · ITEM2 칸 배치는 그대로</summary>
        readonly GhostX.Client.Town.ItemTip _tip;

        public ArmCreateTab(ArmMenuPanel host, VisualElement parent) : base(host, parent, "pet_create.xml", Hidden)
        {
            if (!P.Loaded) return;
            _tip = new GhostX.Client.Town.ItemTip(parent);   // 창보다 뒤에 만들어 위에 뜸 (보일 때 BringToFront)
            _list = Box(ListRect, PickingMode.Position);
            _list.RegisterCallback<WheelEvent>(e => { _scroll = Mathf.Clamp(_scroll + (e.delta.y > 0 ? 1 : -1), 0, Math.Max(0, _rows.Count - Rows)); DrawList(); e.StopPropagation(); });
            // 고른 요괴병기 정보 칸 (원작 창 오른쪽 위 격자 칸 726~982 × 100~356 — 견본 글 자리는 추정)
            _info = Box(new RectInt(790, 104, 188, 248), PickingMode.Ignore);
            _skills = Box(new RectInt(557, 386, 420, 52), PickingMode.Ignore);
            Header(new RectInt(537, 341, 443, 42), "스킬정보");                          // u_00280
            _matHead = Header(new RectInt(537, 606, 443, 42), "생성 재료 (가방/창고/필요)");   // u_00282

            P.OnClick("ID_PETCREATE_BTN_NUM", () => Sort(0));
            P.OnClick("ID_PETCREATE_BTN_TYPE", () => Sort(1));
            P.OnClick("ID_PETCREATE_BTN_LV", () => Sort(2));
            P.OnClick("ID_PETCREATE_BTN_NAME", () => Sort(3));
            P.OnClick("ID_PETCREATE_BTN_CREATE", () => { GxAudio.Play("ui_btn_01"); PressCreate(); });
            P.OnClick("ID_PETCREATE_BTN_CLOSE", () => { GxAudio.Play("ui_btn_01"); Host.Close(); });

            var pic = P.Get("ID_PETCREATE_SPR_PIC");
            _stage = new UiStage("요괴병기 생성", new Vector2(169, 138), Host.Toon, 1.6f);
            if (pic != null) _stage.Bind(pic); else Debug.LogError("[GhostX] 생성 창 3D 칸(ID_PETCREATE_SPR_PIC) 없음");
            // 그리는 순서 (피드백 17 — 원형 칸이 비어 보였음): pet_create.xml 은 PIC(83036)가 원형 바탕 CRAT01(petbank_02 불투명 회색 원)보다 **앞 줄**이라
            // xml 순서대로 쌓으면 바탕 원이 3D 를 덮는다. 원작은 창 그림을 다 그린 뒤 3D 를 PIC 자리에 그리고 마지막에 WINDOW 테두리를 다시 그림
            // (중국판 exe 0x7a7b65 창 그림 → 0x7a7bc4 3D(PIC 칸) → 0x7a7bd5 WINDOW) — 관리·합성 창 xml 은 원래 이 순서. 39-요괴병기_생성_3D_칸.md
            ArmPet.PicUnderWindow(P, pic, "ID_PETCREATE_SPR_WINDOW");
            _stage.Active = false;
        }

        VisualElement Box(RectInt r, PickingMode pick)
        {
            var e = new VisualElement { pickingMode = pick };
            e.style.position = Position.Absolute;
            e.style.left = r.x; e.style.top = r.y; e.style.width = r.width; e.style.height = r.height;
            e.style.overflow = Overflow.Hidden;
            P.Root.Add(e);
            return e;
        }

        VisualElement Header(RectInt r, string text)
        {
            var l = new Label(text) { pickingMode = PickingMode.Ignore };
            l.style.position = Position.Absolute;
            l.style.left = r.x; l.style.top = r.y; l.style.width = r.width; l.style.height = r.height;
            l.style.unityTextAlign = TextAnchor.MiddleCenter;
            l.style.fontSize = 15; l.style.color = new Color(1f, 0.82f, 0.4f);
            P.Root.Add(l);
            return l;
        }

        static Label Text(string s, float size, Color c)
        {
            var l = new Label(s) { pickingMode = PickingMode.Ignore, enableRichText = false };
            l.style.fontSize = size; l.style.color = c;
            l.style.whiteSpace = WhiteSpace.Normal;
            l.style.marginTop = 0; l.style.marginBottom = 1; l.style.paddingTop = 0; l.style.paddingBottom = 0;
            return l;
        }

        public override void Show() { base.Show(); _stage.Active = true; }
        public override void Hide() { base.Hide(); _stage.Active = false; _tip?.Hide(); }

        void Sort(int col)
        {
            GxAudio.Play("ui_btn_01");
            if (_sortCol == col) _desc = !_desc; else { _sortCol = col; _desc = false; }
            Refresh();
        }

        public override void Refresh()
        {
            if (!P.Loaded || S == null) return;
            var d = ClientData.Data;
            IEnumerable<int> rows = Host.Dogam.Where(w => d.ArmCreates.ContainsKey(w));
            Func<int, IComparable> key;
            if (_sortCol == 1) key = w => ArmText.Kind(w);
            else if (_sortCol == 2) key = w => d.ArmCreates[w].ReqLevel;
            else if (_sortCol == 3) key = w => ClientData.WeaponName(w);
            else key = w => w;
            rows = _desc ? rows.OrderByDescending(key).ThenBy(w => w) : rows.OrderBy(key).ThenBy(w => w);
            _rows.Clear(); _rows.AddRange(rows);
            _scroll = Mathf.Clamp(_scroll, 0, Math.Max(0, _rows.Count - Rows));
            if (_sel != 0 && !_rows.Contains(_sel)) _sel = 0;
            DrawList();
            ShowDetail();
        }

        void DrawList()
        {
            _list.Clear();
            if (!Host.InfoReady) { _list.Add(Text("불러오는 중…", 14, UiKit.Dim)); return; }
            for (int i = 0; i < Rows && _scroll + i < _rows.Count; i++)
            {
                int w = _rows[_scroll + i];
                var row = new VisualElement { pickingMode = PickingMode.Position };
                row.style.position = Position.Absolute;
                row.style.left = 0; row.style.top = i * RowH; row.style.width = ListRect.width; row.style.height = RowH - 2;
                bool sel = w == _sel;
                row.style.backgroundColor = sel ? new Color(0.1f, 0.45f, 0.5f, 0.55f) : new Color(1f, 1f, 1f, 0f);
                var cols = new[] { (_scroll + i + 1).ToString(), ArmText.Kind(w), ClientData.Data.ArmCreates[w].ReqLevel.ToString(), ClientData.WeaponName(w) };
                bool lvOk = S.Level >= ClientData.Data.ArmCreates[w].ReqLevel;
                for (int c = 0; c < 4; c++)
                {
                    var l = Text(cols[c], 14, sel ? new Color(0.6f, 1f, 0.95f) : c == 2 && !lvOk ? new Color(1f, 0.45f, 0.45f) : Color.white);
                    l.style.position = Position.Absolute; l.style.left = ColX[c]; l.style.width = ColW[c]; l.style.top = 0; l.style.height = RowH - 2;
                    l.style.whiteSpace = WhiteSpace.NoWrap; l.style.overflow = Overflow.Hidden;
                    l.style.unityTextAlign = c == 3 ? TextAnchor.MiddleLeft : TextAnchor.MiddleCenter;
                    row.Add(l);
                }
                row.RegisterCallback<PointerDownEvent>(e =>
                {
                    if (e.button != 0) return;
                    e.StopPropagation();
                    if (_sel == w) return;
                    GxAudio.Play("ui_btn_01");
                    _sel = w;
                    DrawList();
                    ShowDetail();
                });
                _list.Add(row);
            }
            if (_rows.Count == 0)
                _list.Add(Text("도감에 등록된 요괴병기가 없습니다.\nGX-Seed 를 가방에서 오른쪽 클릭해 도감에 등록하세요.", 13, UiKit.Dim));   // 리메이크 안내 (원작 q_01511 내용)
        }

        int BagCount(int item) => S.Items.Values.Where(i => i.Container == 0 && i.ItemId == item).Sum(i => i.Count);

        void ShowDetail()
        {
            _info.Clear(); _skills.Clear();
            _tip?.Hide();
            SetHistory("ID_PETCREATE_HIS_COMMENT", "", Color.white);
            SetHistory("ID_PETCREATE_HIS_ITEM1", "", Color.white);
            SetHistory("ID_PETCREATE_HIS_ITEM2", "", Color.white);
            int w = _sel;
            if (w != _petWeapon)
            {
                if (_pet != null) { _stage.Remove(_pet); _pet = null; }
                _petWeapon = w;
                if (w != 0) { _pet = ArmPet.Spawn(_stage, Host.Weapons, w, 0.5f, 1.2f, 1.6f, 0.15f); ArmPet.Play(_pet, Host.Weapons, w, "XA_STAND", WrapMode.Loop); }
            }
            if (w == 0 || !ClientData.Data.ArmCreates.TryGetValue(w, out var c)) return;
            var d = ClientData.Data;
            d.Items.TryGetValue(w, out var def);
            d.WeaponLevels.TryGetValue(w, out var wl);
            int lv = wl?.BaseLevel ?? c.ReqLevel;
            // 원작 견본 글 (u_00277 "GX-101 썬더볼트" · s_00497 "타입: %s" · s_00498 "기본레벨 : %d" · s_00499~ "무기형태 : 세검" · s_00504 "공격력 : %d" · s_00505 "방어율 : %d" · u_00279 "힘: + 99" …)
            _info.Add(Text($"{ArmText.Code(w)} {ClientData.WeaponName(w)}", 15, new Color(1f, 0.82f, 0.4f)));
            _info.Add(Text($"타입: {ArmText.Kind(w)}", 13, Color.white));
            _info.Add(Text($"기본레벨 : {lv}", 13, S.Level >= c.ReqLevel ? Color.white : new Color(1f, 0.45f, 0.45f)));
            _info.Add(Text($"무기형태 : {ArmText.Form(def?.Family ?? 0)}", 13, Color.white));
            _info.Add(Text($"공격력 : {def?.Atk ?? 0}", 13, Color.white));
            _info.Add(Text($"방어율 : {def?.Def ?? 0}", 13, Color.white));
            if (wl?.Stat != null)
            {
                var names = new[] { "힘", "기", "체", "속", "인" };
                for (int i = 0; i < 5; i++) _info.Add(Text($"{names[i]}: + {WeaponExpRules.Stat(wl, i, lv)}", 13, Color.white));
            }
            // 스킬정보 (u_00280 · u_00281 "스트레이트펀치\n\nLV100" — 스킬 이름과 개방 레벨)
            d.WeaponSkills.TryGetValue(w, out var slots);
            var row = new VisualElement { pickingMode = PickingMode.Ignore };
            row.style.flexDirection = FlexDirection.Row; row.style.flexWrap = Wrap.Wrap;
            if (slots != null)
                foreach (var sk in slots)
                    if (sk != 0 && d.Skills.TryGetValue(sk, out var sd))
                    {
                        var cell = new VisualElement { pickingMode = PickingMode.Ignore };
                        cell.style.flexDirection = FlexDirection.Row; cell.style.alignItems = Align.Center; cell.style.width = 210; cell.style.height = 26;
                        var ic = new VisualElement { pickingMode = PickingMode.Ignore };
                        ic.style.width = 24; ic.style.height = 24;
                        var sp = HudArt.SkillIcon(sk, sd.Level > lv);
                        if (sp != null) { ic.style.backgroundImage = new StyleBackground(sp); ic.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100)); }
                        cell.Add(ic);
                        var l = Text($"{sd.Name}  LV{sd.Level}", 12, Color.white);
                        l.style.marginLeft = 4; l.style.whiteSpace = WhiteSpace.NoWrap;
                        cell.Add(l);
                        row.Add(cell);
                    }
            _skills.Add(row);
            SetHistory("ID_PETCREATE_HIS_COMMENT", c.Comment, Color.white);
            // 생성 재료 (가방/창고/필요) — 모자라면 빨강 (색은 추정). 6칸을 두 칸(ITEM1·ITEM2)에 반씩
            var lines = c.Materials.Select(m =>
            {
                int have = BagCount(m.ItemId);
                d.Items.TryGetValue(m.ItemId, out var md);
                if (md == null) Debug.LogError($"[GhostX] 요괴병기 생성 재료 {m.ItemId} 가 items.csv · arm_items.csv 에 없음 ({ClientData.WeaponName(w)}) — 이름 · 설명창 없이 번호로 보임");
                return (Item: m.ItemId, Text: $"{md?.Name ?? m.ItemId.ToString()} ({have}/0/{m.Count})", Ok: have >= m.Count);
            }).ToList();
            int half = (lines.Count + 1) / 2;
            FillMats("ID_PETCREATE_HIS_ITEM1", lines.Take(half));
            FillMats("ID_PETCREATE_HIS_ITEM2", lines.Skip(half));
        }

        void FillMats(string id, IEnumerable<(int Item, string Text, bool Ok)> lines)
        {
            var sv = P.Get<ScrollView>(id);
            if (sv == null) return;
            sv.Clear();
            foreach (var (item, t, ok) in lines)
            {
                var l = Text(t, 12, ok ? Color.white : new Color(1f, 0.45f, 0.45f));
                // 재료 줄 마우스 올림 = 아이템 설명창 (이름 · 「얻는 곳」 몬스터 Lv · 맵/미션 — #31)
                if (ClientData.Data.Items.ContainsKey(item))
                {
                    l.pickingMode = PickingMode.Position;
                    l.RegisterCallback<PointerEnterEvent>(_ => _tip.ShowItem(new ItemSlotInfo { ItemId = item, Count = 1 }, S, l.worldBound));
                    l.RegisterCallback<PointerLeaveEvent>(_ => _tip.Hide());
                }
                sv.Add(l);
            }
        }

        void SetHistory(string id, string text, Color c)
        {
            var sv = P.Get<ScrollView>(id);
            if (sv == null) return;
            sv.Clear();
            if (!string.IsNullOrEmpty(text)) sv.Add(Text(text, 13, c));
        }

        void PressCreate()
        {
            if (_sel == 0 || !ClientData.Data.ArmCreates.TryGetValue(_sel, out var c)) { Host.Msg.Ok("생성 가능한 요괴병기를\n선택해주세요."); return; }   // s_00495
            if (S.Level < c.ReqLevel) { Host.Msg.Ok("요괴병기 생성 조건 레벨을\n충족시키지 못했습니다."); return; }                               // s_00506
            if (c.Materials.Any(m => BagCount(m.ItemId) < m.Count)) { Host.Msg.Ok("요괴병기 생성 조건을\n충족시키지 못했습니다."); return; }     // s_00507
            int w = _sel;
            Host.Msg.YesNo("선택하신 요괴병기를\n생성하시겠습니까?", () =>                                                                       // s_00496
            {
                Debug.Log($"[GhostX] 요괴병기 생성 요청: {ClientData.WeaponName(w)}({w})");
                Host.Send?.Invoke(new C2S_ArmCreate { NpcId = Host.NpcId, WeaponItemId = w });
            });
        }

        public override void OnResult(S2C_ArmResult r)
        {
            if (r.Action != ArmAction.Create) { base.OnResult(r); return; }
            if (r.Code == ArmCode.Ok)
            {
                // 원작 생성 성공: 결과 3D + eff_flex_bg (exe 0x7a94d0 — 이펙트는 반입 대상 아님, 소리는 연성 결과와 같은 ui_gx_1 로 — 추정)
                GxAudio.Play("ui_gx_1");
                if (_pet != null && _petWeapon == r.WeaponItemId) _yesUntil = Time.time + ArmPet.Play(_pet, Host.Weapons, r.WeaponItemId, "XA_YES", WrapMode.Once);
                Host.Msg.Ok("생성에 성공하였습니다.\n 관리창에서 확인해주십시오");   // s_00494
                Refresh();
                return;
            }
            // 원작 생성 결과 (exe 0x59d8b0): −8 창고 가득 s_01977 · −15 재료 s_01978 · −16 레벨 s_01979 · −14 도감 s_01980 · 그 밖 "#0x00000023 Error 코드 %d"
            Host.Msg.Ok(r.Code switch
            {
                ArmCode.BankFull or ArmCode.Material or ArmCode.Level or ArmCode.NotRegistered or ArmCode.TooFar or ArmCode.Busy => ArmMenuPanel.CodeText(r.Code),
                _ => $"#0x00000023 Error 코드 {(int)r.Code}",
            });
        }

        public override void Tick(float dt)
        {
            if (_pet != null && _yesUntil > 0f && Time.time >= _yesUntil)
            {
                _yesUntil = -1f;
                ArmPet.Play(_pet, Host.Weapons, _petWeapon, "XA_STAND", WrapMode.Loop);
            }
        }
    }
}
