using System;
using System.Collections.Generic;
using System.Linq;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 요괴병기 스킬 트리 창 (원작 interface/pet_skill_tree.xml ID_PARTITION_PETSKILLTREE 190000). 근거 01.Rebuild/03.원작_동작_분석/21-요괴병기_스킬트리.md
    ///  - 바탕·틀·제목 "요괴병기 스킬트리"·판 8개(Q W E R / Z X C V 머리표)·아래 "사용포인트 :" "미사용 포인트 :" = 원작 xml 그대로 (OriginalPanel)
    ///  - 칸 위치 = 중국판 exe 배치 표 (SkillTreeRules.LayoutCode·NodePos — 0x6adb20, 생성자 0x6b55b9). 칸 62×62, 판 원점 14 + 158·열, 78 + 272·행
    ///  - 칸 누름 = 배우기 (0x6b33a0 → 검사 0x6b1700 → 0xFD7). 클라 검사 문구: 레벨 s_00530 · 캐릭터 스킬 s_00529 · 포인트 s_00528 (빨강)
    ///  - 말풍선(툴팁) 줄 순서 = 0x6b0e50: 이름 · 필요 레벨(요괴병기) s_00519/520 · 선행 캐릭터 스킬 s_00521/522 · 선행 스킬 s_00523/524 · 소모 포인트 s_00525/526 · GP소모량 s_00527
    ///  - 사용 포인트 = 레벨 ÷ 4 − 남은 포인트 (0x6ab46e)
    /// 그래픽 (Unity 개선, 원작 느낌 유지): 원작 그림 ×2 업스케일, 연결선은 원작 선 그림 대신 같은 색(어두운 회색 / 빨간 빛)의 선명한 선으로 그림,
    /// 가진 칸 = 빨간 빛 틀(원작 skilltree 236,290), 지금 배울 수 있는 칸 = 보라 빛 틀(236,365), 못 가진 칸 = 어두운 아이콘 — 틀 색 뜻은 추정
    /// </summary>
    public sealed class SkillTreePanel
    {
        // 원작 xml 의 창 밖 견본 그림 (선·칸 틀·숫자 견본 — 코드가 잘라 쓰는 원판, 화면에 그대로 두지 않음)
        static readonly string[] Hide =
        {
            "ID_PETSKILLTREE_SPR_BG32", "ID_PETSKILLTREE_SPR_BG33", "ID_PETSKILLTREE_SPR_BG34", "ID_PETSKILLTREE_SPR_BG35", "ID_PETSKILLTREE_SPR_BG36",
            "ID_PETSKILLTREE_SPR_LINE00", "ID_PETSKILLTREE_SPR_LINE01", "ID_PETSKILLTREE_SPR_LINE02",
            "ID_PETSKILLTREE_SPR_LINE03", "ID_PETSKILLTREE_SPR_LINE04", "ID_PETSKILLTREE_SPR_LINE05",
        };
        static readonly Color Green = new Color(0.45f, 1f, 0.45f), Red = new Color(1f, 0.32f, 0.32f);
        static readonly Color LineDark = new Color(0.13f, 0.13f, 0.14f, 0.95f), LineLit = new Color(1f, 0.33f, 0.30f, 1f);

        readonly OriginalPanel _p;
        readonly VisualElement _layer, _tip;
        readonly Label _tipText, _used, _unused;
        readonly Func<long, ItemSlotInfo> _item;
        readonly Func<int, bool> _hasCharSkill;
        long _uid;
        string _sig = "";

        public bool Visible { get; private set; }
        /// <summary>배우기 요청 (검사 통과)</summary>
        public Action<C2S_ArmSkillLearn> Send;
        /// <summary>시스템 문구 (원작 빨강 0xffff0000)</summary>
        public Action<string, Color> OnMessage;

        /// <param name="item">아이템 uid → 지금 정보 (없으면 null)</param>
        /// <param name="hasCharacterSkill">캐릭터 스킬(무기형태 최종 마스터리) 보유 여부</param>
        public SkillTreePanel(VisualElement parent, Func<long, ItemSlotInfo> item, Func<int, bool> hasCharacterSkill)
        {
            _item = item;
            _hasCharSkill = hasCharacterSkill;
            _p = new OriginalPanel(parent, "pet_skill_tree.xml", Hide);
            _p.Root.style.display = DisplayStyle.None;
            if (!_p.Loaded) { Debug.LogError("[GhostX] 요괴병기 스킬 트리 창(pet_skill_tree.xml)을 못 읽음 → python -I tools/ui/import_hud_assets.py"); return; }
            _p.Root.pickingMode = PickingMode.Position;
            _p.OnClick("ID_PETSKILLTREE_BTN_CLOSE", () => SetVisible(false));

            _layer = new VisualElement { pickingMode = PickingMode.Ignore };
            _layer.style.position = Position.Absolute;
            _layer.style.left = 0; _layer.style.top = 0;
            _p.Root.Add(_layer);

            // "사용포인트 :" (왼쪽 띠 10~320) · "미사용 포인트 :" (오른쪽 띠 315~625) 뒤 숫자 — 숫자 자리 = 띠 그림의 ':' 뒤 (추정, xml 에 글 칸 없음)
            _used = Num(278, 591);
            _unused = Num(492, 591);

            _tip = new VisualElement { pickingMode = PickingMode.Ignore };
            _tip.style.position = Position.Absolute;
            _tip.style.backgroundColor = new Color(0.04f, 0.05f, 0.07f, 0.92f);
            _tip.style.borderTopWidth = _tip.style.borderBottomWidth = _tip.style.borderLeftWidth = _tip.style.borderRightWidth = 1;
            _tip.style.borderTopColor = _tip.style.borderBottomColor = _tip.style.borderLeftColor = _tip.style.borderRightColor = new Color(0.55f, 0.6f, 0.65f, 0.9f);
            _tip.style.paddingLeft = _tip.style.paddingRight = 8; _tip.style.paddingTop = _tip.style.paddingBottom = 6;
            _tip.style.display = DisplayStyle.None;
            _tipText = new Label { pickingMode = PickingMode.Ignore, enableRichText = true };
            _tipText.style.fontSize = 13;
            _tipText.style.color = Color.white;
            _tipText.style.whiteSpace = WhiteSpace.Normal;
            _tipText.style.maxWidth = 230;
            _tip.Add(_tipText);
            _p.Root.Add(_tip);
        }

        Label Num(float x, float y)
        {
            var l = new Label { pickingMode = PickingMode.Ignore };
            l.style.position = Position.Absolute;
            l.style.left = x; l.style.top = y; l.style.width = 40; l.style.height = 28;
            l.style.fontSize = 17;
            l.style.unityFontStyleAndWeight = FontStyle.Bold;
            l.style.color = new Color(1f, 0.93f, 0.55f);
            l.style.unityTextAlign = TextAnchor.MiddleLeft;
            _p.Root.Add(l);
            return l;
        }

        public void Layout(float w, float h, float s) => _p.Layout(w, h, s);

        /// <summary>요괴병기 하나의 트리 열기 (속성 창 [스킬트리] — 그 탭의 요괴병기)</summary>
        public void Open(ItemSlotInfo weapon)
        {
            if (!_p.Loaded) return;
            if (weapon == null || !ClientData.Data.Items.TryGetValue(weapon.ItemId, out var def) || def.Type != ItemType.Weapon)
            {
                OnMessage?.Invoke("잘못된 요괴병기 슬롯 입니다.", Red);   // s_01912
                return;
            }
            _uid = weapon.ItemUid;
            _sig = "";
            SetVisible(true);
        }

        public void SetVisible(bool on)
        {
            if (!_p.Loaded) return;
            Visible = on;
            _p.Root.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            _tip.style.display = DisplayStyle.None;
            if (on) { GhostX.Client.Audio.GxAudio.Play("ui_btn_01"); Refresh(); }
        }

        /// <summary>값이 바뀌었으면 다시 그림 (매 프레임 불러도 됨)</summary>
        public void Refresh()
        {
            if (!Visible) return;
            var it = _item(_uid);
            if (it == null) { SetVisible(false); return; }   // 요괴병기를 데리고 다니는 칸에서 뺌
            var d = ClientData.Data;
            int lv = WeaponExpRules.LevelOf(d, it.ItemId, it.ArmLevel);
            int left = SkillTreeRules.Remaining(d, it.ItemId, lv, it.ArmSkills);
            _used.text = Math.Max(0, SkillTreeRules.PointsTotal(lv) - left).ToString();
            _unused.text = left.ToString();
            var sig = $"{it.ItemId}|{lv}|{string.Join(",", it.ArmSkills ?? Array.Empty<int>())}";
            if (sig == _sig) return;
            _sig = sig;
            Build(it, lv);
        }

        void Build(ItemSlotInfo it, int lv)
        {
            var d = ClientData.Data;
            _layer.Clear();
            var cur = SkillTreeRules.Effective(d, it.ItemId, it.ArmSkills);
            for (int slot = 0; slot < SkillTreeRules.Slots; slot++)
            {
                var tree = d.TreeOf(it.ItemId, slot);
                if (tree == null) continue;
                int code = SkillTreeRules.LayoutCode(tree);
                float ox = SkillTreeRules.PanelX0 + (slot % 4) * SkillTreeRules.PanelStepX;
                float oy = SkillTreeRules.PanelY0 + (slot / 4) * SkillTreeRules.PanelStepY;
                var pos = new Dictionary<int, Vector2>();
                foreach (var n in tree)
                {
                    var p = SkillTreeRules.NodePos(code, n.Node);
                    if (p == null) { Debug.LogError($"[GhostX] 스킬 트리 {n.TreeId} 칸 {n.Node}: 원작 배치 {code} 에 자리 없음 (그 칸 안 그림)"); continue; }
                    pos[n.SkillId] = new Vector2(ox + p.Value.X, oy + p.Value.Y);
                }
                // 선 먼저 (칸 아래)
                foreach (var n in tree)
                {
                    if (n.ReqSkill == 0 || !pos.TryGetValue(n.ReqSkill, out var a) || !pos.TryGetValue(n.SkillId, out var b)) continue;
                    bool lit = SkillTreeRules.Owned(d, it.ItemId, it.ArmSkills, slot, n.SkillId);
                    Link(a, b, lit);
                }
                foreach (var n in tree)
                    if (pos.TryGetValue(n.SkillId, out var at)) Node(it, lv, slot, n, at);
            }
        }

        void Link(Vector2 a, Vector2 b, bool lit)
        {
            const float half = SkillTreeRules.NodeSize * 0.5f;
            float ax = a.x + half, ay = a.y + SkillTreeRules.NodeSize, bx = b.x + half, by = b.y;
            if (Mathf.Abs(ax - bx) < 1f) { Seg(ax, ay, ax, by, lit); return; }
            float my = (ay + by) * 0.5f;
            Seg(ax, ay, ax, my, lit); Seg(ax, my, bx, my, lit); Seg(bx, my, bx, by, lit);
        }

        void Seg(float x1, float y1, float x2, float y2, bool lit)
        {
            float w = lit ? 4f : 3f;
            var e = new VisualElement { pickingMode = PickingMode.Ignore };
            e.style.position = Position.Absolute;
            e.style.left = Mathf.Min(x1, x2) - w * 0.5f; e.style.top = Mathf.Min(y1, y2) - w * 0.5f;
            e.style.width = Mathf.Abs(x2 - x1) + w; e.style.height = Mathf.Abs(y2 - y1) + w;
            e.style.backgroundColor = lit ? LineLit : LineDark;
            if (lit)
            {
                // 빛 번짐 (원작 빨간 선 그림의 느낌)
                var glow = new VisualElement { pickingMode = PickingMode.Ignore };
                glow.style.position = Position.Absolute;
                glow.style.left = -3; glow.style.top = -3; glow.style.right = -3; glow.style.bottom = -3;
                glow.style.backgroundColor = new Color(1f, 0.2f, 0.2f, 0.25f);
                e.Add(glow);
            }
            _layer.Add(e);
        }

        void Node(ItemSlotInfo it, int lv, int slot, SkillTreeNodeDef n, Vector2 at)
        {
            var d = ClientData.Data;
            bool owned = SkillTreeRules.Owned(d, it.ItemId, it.ArmSkills, slot, n.SkillId);
            var check = SkillTreeRules.Check(d, it.ItemId, lv, it.ArmSkills, slot, n.SkillId, _hasCharSkill, out _);
            bool canLearn = check == SkillTreeResult.Ok;

            var box = new VisualElement();
            box.style.position = Position.Absolute;
            box.style.left = at.x; box.style.top = at.y;
            box.style.width = SkillTreeRules.NodeSize; box.style.height = SkillTreeRules.NodeSize;
            // 칸 틀 (원작 skilltree 245,207 흰 틀 62×62)
            box.style.backgroundImage = new StyleBackground(HudArt.Crop("skilltree", 245, 207, 307, 269));
            box.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));

            if (owned || canLearn)
            {
                // 빛 틀 79×79 (빨강 = 가진 칸 · 보라 = 지금 배울 수 있는 칸, 추정)
                var g = new VisualElement { pickingMode = PickingMode.Ignore };
                g.style.position = Position.Absolute;
                g.style.left = -8.5f; g.style.top = -8.5f; g.style.width = 79; g.style.height = 79;
                g.style.backgroundImage = new StyleBackground(owned ? HudArt.Crop("skilltree", 236, 290, 315, 369) : HudArt.Crop("skilltree", 236, 365, 315, 444));
                g.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
                box.Add(g);
            }
            var icon = new VisualElement { pickingMode = PickingMode.Ignore };
            icon.style.position = Position.Absolute;
            icon.style.left = 3; icon.style.top = 6; icon.style.width = 56; icon.style.height = 50;
            var sp = HudArt.SkillIcon(n.SkillId, !owned);
            if (sp != null) icon.style.backgroundImage = new StyleBackground(sp);
            icon.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
            box.Add(icon);

            box.RegisterCallback<PointerEnterEvent>(e => ShowTip(it, lv, slot, n, at));
            box.RegisterCallback<PointerLeaveEvent>(e => _tip.style.display = DisplayStyle.None);
            box.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 0) return;
                e.StopPropagation();
                Click(slot, n);
            });
            _layer.Add(box);
        }

        static string Col(bool ok, string s) => $"<color={(ok ? "#73FF73" : "#FF5252")}>{s}</color>";

        void ShowTip(ItemSlotInfo it, int lv, int slot, SkillTreeNodeDef n, Vector2 at)
        {
            var d = ClientData.Data;
            d.Skills.TryGetValue(n.SkillId, out var sk);
            var cur = SkillTreeRules.Effective(d, it.ItemId, it.ArmSkills)[slot];
            var lines = new List<string> { $"<b>{(sk != null ? sk.Name : n.SkillId.ToString())}</b>" };
            lines.Add(Col(lv >= n.ReqLevel, $"필요 레벨(요괴병기): {n.ReqLevel}"));                       // s_00519 / s_00520
            if (n.ReqPassive != 0)
                lines.Add(Col(_hasCharSkill(n.ReqPassive), $"선행 캐릭터 스킬: {MasteryName(n.ReqPassive)}"));   // s_00521 / s_00522
            if (n.ReqSkill != 0)
            {
                string rn = d.Skills.TryGetValue(n.ReqSkill, out var rs) ? rs.Name : n.ReqSkill.ToString();
                lines.Add(Col(cur == n.ReqSkill || SkillTreeRules.Owned(d, it.ItemId, it.ArmSkills, slot, n.ReqSkill), $"선행 스킬: {rn}"));   // s_00523 / s_00524
            }
            int left = SkillTreeRules.Remaining(d, it.ItemId, lv, it.ArmSkills);
            lines.Add(Col(left >= n.Cost, $"소모 포인트: {n.Cost}"));                                   // s_00525 / s_00526
            if (sk != null && sk.Mp > 0) lines.Add($"GP소모량: <color=#73FF73>{sk.Mp}</color>");          // s_00527
            // #45 (12-03): 마지막 줄 = 원작 스킬 설명 (중국판 exe 0x6b15a7 lea eax,[ebx+0x168] — GP소모량 줄 다음에 붙임, list_skill comment).
            // 글 = skills.csv desc (한국판 list_skill.gml comment 그대로). 폭 230 에서 줄바꿈
            if (sk != null && !string.IsNullOrEmpty(sk.Desc)) lines.Add(sk.Desc);
            _tipText.text = string.Join("\n", lines);
            _tip.style.left = at.x + SkillTreeRules.NodeSize + 4;
            _tip.style.top = at.y;
            _tip.style.display = DisplayStyle.Flex;
        }

        /// <summary>원작 passiveskillmap.xml 801~805170001 → 캐릭터 패시브(소드마스터·무한이도류·도왕·권성) 이름 (passiveskill.xml NAME)</summary>
        static string MasteryName(int id) => id switch
        {
            801170001 => "소드마스터",
            802170001 => "무한이도류",
            803170001 => "도왕(刀王)",
            805170001 => "권성(拳聖)",
            _ => id.ToString(),
        };

        void Click(int slot, SkillTreeNodeDef n)
        {
            var it = _item(_uid);
            if (it == null) return;
            var d = ClientData.Data;
            int lv = WeaponExpRules.LevelOf(d, it.ItemId, it.ArmLevel);
            var r = SkillTreeRules.Check(d, it.ItemId, lv, it.ArmSkills, slot, n.SkillId, _hasCharSkill, out _);
            switch (r)
            {
                case SkillTreeResult.Ok:
                    GhostX.Client.Audio.GxAudio.Play("ui_btn_01");
                    Send?.Invoke(new C2S_ArmSkillLearn { ItemUid = it.ItemUid, Slot = (byte)slot, SkillId = n.SkillId });
                    return;
                // 원작 클라 검사 문구 (0x6b1700): 레벨 → 캐릭터 스킬 → 포인트(남은 포인트가 있을 때만), 선행·이미 가짐은 문구 없이 무시
                case SkillTreeResult.LowLevel: OnMessage?.Invoke("레벨이 부족합니다.", Red); return;                                  // s_00530
                case SkillTreeResult.NoMastery: OnMessage?.Invoke($"캐릭터 스킬 {MasteryName(n.ReqPassive)}을 획득하여야 합니다.", Red); return;   // s_00529
                case SkillTreeResult.NoPoints:
                    if (SkillTreeRules.Remaining(d, it.ItemId, lv, it.ArmSkills) > 0) OnMessage?.Invoke("스킬 포인트가 부족합니다.", Red);   // s_00528
                    return;
                default: return;
            }
        }

        /// <summary>서버 결과 문구 (원작 0x591310 결과 코드 → s_01911 ~ s_01920). 성공은 문구 없음</summary>
        public static string ResultText(SkillTreeResult r) => r switch
        {
            SkillTreeResult.Ok => null,
            SkillTreeResult.SystemError => "요괴병기 스킬 시스템 에러",
            SkillTreeResult.BadWeaponSlot => "잘못된 요괴병기 슬롯 입니다.",
            SkillTreeResult.LowLevel => "해당 스킬을 개방하기 위한 레벨이 부족합니다.",
            SkillTreeResult.BadSkill => "잘못된 스킬번호 입니다.",
            SkillTreeResult.NoTree => "선택한 스킬 슬롯에 해당되는 스킬이 없습니다.",
            SkillTreeResult.Undefined => "정의되지 않은 스킬입니다.",
            SkillTreeResult.AlreadyHave => "이미 등록되어 있는 스킬입니다..",
            SkillTreeResult.NoPoints => "포인트가 부족합니다.",
            SkillTreeResult.CannotUpgrade => "업그레이드가 불가능 합니다.",
            SkillTreeResult.NoMastery => "해당 마스터리가 습득되지 않았습니다",
            SkillTreeResult.Busy => "잠시 후 다시 시도해 주세요.",
            SkillTreeResult.DbError => "요괴병기 스킬 시스템 에러",
            SkillTreeResult.NoResetItem => "요괴병기 스킬의 재계약 아이템이 없습니다.",
            SkillTreeResult.Dead => "쓰러진 상태에서는 사용할 수 없습니다.",
            _ => $"요괴병기 스킬 시스템 에러 ({(int)r})",
        };
    }
}
