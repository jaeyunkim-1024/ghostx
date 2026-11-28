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
    /// 캐릭터 패시브 상태 (서버 S2C_PassiveInfo = 원작 0xd48). 씬(맵)이 바뀌어도 남도록 정적 — 접속 때 서버가 다시 보냄.
    /// 근거 01.Rebuild/03.원작_동작_분석/29-캐릭터_패시브_트리.md §2·§8
    /// </summary>
    public static class PassiveTreeState
    {
        /// <summary>서버에서 한 번이라도 받았는지 (안 받았으면 찍기 막음)</summary>
        public static bool Received { get; private set; }
        public static long CharId { get; private set; }
        public static int Remaining { get; private set; }
        public static int Used { get; private set; }
        /// <summary>정보 창 [스킬트리초기화] 남은 횟수 (사용자 요청 2026-11-29)</summary>
        public static int ResetsLeft { get; private set; }
        /// <summary>패시브 INDEX → 지금 레벨</summary>
        public static readonly Dictionary<int, int> Levels = new Dictionary<int, int>();
        /// <summary>바뀔 때마다 +1 (창이 다시 그릴지 판단)</summary>
        public static int Version { get; private set; }

        public static void Apply(long charId, S2C_PassiveInfo m, GameData d)
        {
            CharId = charId;
            Remaining = m.Remaining;
            Used = m.Used;
            ResetsLeft = m.ResetsLeft;
            Levels.Clear();
            var lv = PassiveTreeRules.LevelsFromSkills(d, m.MapIds ?? Array.Empty<int>(),
                msg => Debug.LogError($"[GhostX] 캐릭터 패시브 목록 이상: {msg}"));
            foreach (var kv in lv) Levels[kv.Key] = kv.Value;
            foreach (var id in m.MapIds ?? Array.Empty<int>())
                if (!d.PassiveEffects.ContainsKey(id)) Debug.LogError($"[GhostX] 서버가 보낸 캐릭터 패시브 효과 번호 {id} 가 passive_effects.csv 에 없음 (클라 데이터가 옛것?)");
            Received = true;
            Version++;
        }

        public static int LevelOf(int passive) => Levels.TryGetValue(passive, out var l) ? l : 0;

        /// <summary>캐릭터 스킬(효과 번호) 보유 — 요괴병기 스킬 트리 3Lv 의 REQPASSKILL(80X170001) 판정. 그 효과의 레벨 이상이면 가짐</summary>
        public static bool HasSkill(GameData d, int mapId) =>
            d.PassiveEffects.TryGetValue(mapId, out var e) && LevelOf(e.Passive) >= e.Level;
    }

    /// <summary>
    /// 캐릭터 정보 창(phone_info) [스킬트리초기화] 단추 + "남은 횟수N회" (사용자 요청 2026-11-29 — 원작에 없는 리메이크 단추, [능력치초기화]와 같은 조건 · 표시).
    ///  - 자리: [스킬트리](12,338~93,365) 오른쪽 95,338 · 75×27. 그림 = 원작 [능력치초기화] 단추 phone.png 10,19 (세로 상태 4칸 — 보통 · 올림 · 누름 · 못 씀)
    ///  - 글자 = UIBIG 단추 글자 규칙(OriginalPanel.AddButtonCaption — 여백 · 외곽선 · 자동 축소 · 상태 색), 색 = [능력치초기화]와 같은 노랑
    ///  - "남은 횟수N회" = 원작 TXT_RESET_STAT 형식 · 크기 14 · 흰색 (단추 오른쪽, 칸이 좁아 넘치면 줄임). 남은 횟수 0 이면 단추 · 글자 숨김 (능력치초기화와 같음)
    ///  - 이 줄에 자리를 내려고 "스킬 포인트 N"(TXT_SKILLPOINT, 원작 199~299 오른쪽 정렬) 칸 왼쪽 끝을 234 로 좁힘 (UIBIG 자동 축소가 맞춤)
    /// </summary>
    public sealed class PassiveResetButton
    {
        const float X = 95, Y = 338, W = 75, H = 27, CountX = X + W + 2, CountW = 59, PointX = CountX + CountW + 3;
        readonly VisualElement _btn;
        readonly Label _count;
        float _countNominal = 14f + 2f;   // 원작 14 + UIBIG FontDelta 기본 (아래에서 설정값으로)
        public Action OnClick;

        public PassiveResetButton(OriginalPanel info)
        {
            _btn = new VisualElement { name = "ptree-reset", focusable = false, pickingMode = PickingMode.Position };
            _btn.style.position = Position.Absolute;
            _btn.style.left = X; _btn.style.top = Y; _btn.style.width = W; _btn.style.height = H;
            var states = new UnityEngine.Sprite[4];
            for (int i = 0; i < 4; i++) states[i] = HudArt.Crop("phone", 10, 19 + i * (int)H, 85, 19 + (i + 1) * (int)H);
            if (states[0] == null) Debug.LogError("[GhostX] [스킬트리초기화] 단추 그림(phone.png 10,19) 없음 → python -I tools/ui/import_hud_assets.py");
            bool over = false, down = false;
            void Paint()
            {
                var s = states[down && over ? 2 : over ? 1 : 0] ?? states[0];
                _btn.style.backgroundImage = s != null ? new StyleBackground(s) : new StyleBackground(StyleKeyword.None);
                _btn.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
            }
            _btn.RegisterCallback<PointerEnterEvent>(_ => { over = true; Paint(); });
            _btn.RegisterCallback<PointerLeaveEvent>(_ => { over = false; down = false; Paint(); });
            _btn.RegisterCallback<PointerDownEvent>(e => { if (e.button != 0) return; down = true; Paint(); e.StopPropagation(); });
            _btn.RegisterCallback<PointerUpEvent>(e =>
            {
                bool click = down && over;
                down = false; Paint();
                e.StopPropagation();
                if (click) { GhostX.Client.Audio.GxAudio.Play("ui_btn_01"); OnClick?.Invoke(); }
            });
            Paint();
            info.Root.Add(_btn);
            info.AddButtonCaption(_btn, W, H, "스킬트리초기화", new Color(1f, 1f, 0f));

            _count = new Label { name = "ptree-reset-count", pickingMode = PickingMode.Ignore, enableRichText = false };
            _count.style.position = Position.Absolute;
            _count.style.left = CountX; _count.style.top = 346; _count.style.width = CountW; _count.style.height = 20;   // 원작 TXT_RESET_STAT 와 같은 높이 차 (단추 위 +8)
            _count.style.color = Color.white;
            _count.style.unityTextAlign = TextAnchor.MiddleLeft;
            _count.style.whiteSpace = WhiteSpace.NoWrap;
            _count.style.marginLeft = _count.style.marginRight = _count.style.marginTop = _count.style.marginBottom = 0;
            _count.style.paddingLeft = _count.style.paddingRight = _count.style.paddingTop = _count.style.paddingBottom = 0;
            _countNominal = 14f + (UibigSettings.S.Enabled ? UibigSettings.S.FontDelta : 0f);   // 글꼴은 창 Root(UIBIG 도현체)를 상속
            _count.style.fontSize = _countNominal;
            _count.RegisterCallback<GeometryChangedEvent>(_ => FitCount());
            info.Root.Add(_count);

            var sp = info.Get("ID_PHONEINFO_TXT_SKILLPOINT");
            if (sp != null) { sp.style.left = PointX; sp.style.width = 299 - PointX; }
            else Debug.LogError("[GhostX] 정보 창 TXT_SKILLPOINT 없음 (스킬 포인트 칸을 못 좁힘)");
            Set(null);
        }

        /// <summary>남은 횟수 (null = 아직 모름). 0 이하면 숨김</summary>
        public void Set(int? left)
        {
            bool show = left.HasValue && left.Value > 0;
            _btn.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            _count.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            var t = show ? $"남은 횟수{left.Value}회" : "";   // 원작 TXT_RESET_STAT 형식 (s_00798)
            if (_count.text != t) { _count.text = t; _count.style.fontSize = _countNominal; FitCount(); }
        }

        /// <summary>칸 폭에 안 들어가면 줄임 (하한 = 원작 14 × 0.8 — UIBIG 와 같은 비율)</summary>
        void FitCount()
        {
            if (_count.panel == null || string.IsNullOrEmpty(_count.text)) return;
            float cur = _count.resolvedStyle.fontSize;
            if (float.IsNaN(cur) || cur <= 0f) return;
            var m = _count.MeasureTextSize(_count.text, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined);
            if (m.x <= 0f || float.IsNaN(m.x)) return;
            float wNom = m.x * _countNominal / cur;
            float size = wNom > CountW - 2f ? Mathf.Max(14f * 0.8f, Mathf.Floor(_countNominal * (CountW - 2f) / wNom * 2f) / 2f) : _countNominal;
            if (Mathf.Abs(_count.style.fontSize.value.value - size) > 0.01f) _count.style.fontSize = size;
        }
    }

    /// <summary>
    /// 캐릭터 패시브 트리 창 (원작 interface/passive_skill_tree.xml ID_PARTITION_PASSIVETREE 191000, 제목 "캐릭터 스킬트리").
    /// 근거 01.Rebuild/03.원작_동작_분석/29-캐릭터_패시브_트리.md (23-원작_UI_창.md §6-2 보완)
    ///  - 바탕·틀·제목·칸 틀(STATIC·CASE)·"사용포인트 :" "미사용 포인트 :" 띠 = 원작 xml 그대로 (OriginalPanel)
    ///  - 칸 BTNnn ↔ INDEX 1000001+nn (중국판 exe 0x6f6f05). 아이콘 = passiveskill POS "열 행" 의 skill_icon 56×50 칸
    ///    (xml BTN 의 30px source 는 옛 견본 — 29 §7). 안 배운 칸 = skill_icon_dark (추정, exe 가 dark 시트도 읽음 0x6f8f97)
    ///  - 선: 원작 LINEnn(어두움) / 같은 자리 빛 선(LINE10~19) 그림 그대로. 빛 선 = 자식 패시브의 선행 조건(REQSKILLLEV) 충족 (추정)
    ///  - 칸 누름 = 찍기 (원작 클라 검사 0x6f6e20): 남은 포인트 0 → s_00468, 레벨 0 일 때만 REQLEV·REQPOINT·선행 검사(못 맞추면 문구 없이 무시),
    ///    MAX 면 무시 → C2S_PassiveLearn(다음 레벨 효과 번호, 원작 0xd4b)
    ///  - 툴팁(s_00469~473): 이름 · 기술레벨 · 선행스킬(초록/빨강) · 필요레벨 · 포인트사용 · EXPLAIN · LEVEXPLAIN
    /// 그래픽 (Unity 개선, 원작 느낌 유지): 원작 그림 ×2 업스케일, 툴팁은 SkillTreePanel 과 같은 어두운 상자
    /// </summary>
    public sealed class PassiveTreePanel
    {
        const string P = "ID_PASSIVETREE_";
        // 창 밖 견본 그림 (빛 틀 · 숫자 견본 — 원작이 잘라 쓰는 원판, 화면에 두지 않음 · 29 §7)
        static readonly string[] Hide =
        {
            P + "SPR_BG14", P + "SPR_BG15", P + "SPR_BG16", P + "SPR_BG17", P + "SPR_BG18", P + "SPR_BG19",
        };

        /// <summary>
        /// 선 그림 ↔ 선행 관계 (xml 좌표로 맞춤 — 29 §7). 빛 선 번호는 어두운 선과 같은 자리 그림 (LINE10 = LINE01 자리 등, 번호 순서가 다름)
        /// </summary>
        static readonly (string Dark, string Lit, int Parent, int[] Children)[] Lines =
        {
            ("LINE00", "LINE11", 1000004, new[] { 1000012 }),            // 도 수련 → 도왕
            ("LINE01", "LINE10", 1000003, new[] { 1000011 }),            // 세검 수련 → 소드마스터
            ("LINE02", "LINE12", 1000005, new[] { 1000013 }),            // 장착 수련 → 권성
            ("LINE03", "LINE13", 1000006, new[] { 1000014, 1000010 }),   // 이도 수련 → 무한이도류 · 정밀타격
            ("LINE04", "LINE14", 1000003, new[] { 1000007 }),            // 세검 수련 → 오토가드
            ("LINE05", "LINE15", 1000004, new[] { 1000008 }),            // 도 수련 → 방어분쇄
            ("LINE06", "LINE16", 1000005, new[] { 1000009 }),            // 장착 수련 → 격산타우
            ("LINE07", "LINE17", 1000015, new[] { 1000018, 1000019 }),   // 차크라 회전 → 요력흡수 · 차크라 가속
            ("LINE08", "LINE18", 1000016, new[] { 1000020, 1000021 }),   // 강인한 저항력 → 순간낙법 · 금강신
            ("LINE09", "LINE19", 1000017, new[] { 1000023 }),            // 위기의 순간 → 치명적 손상
        };

        static readonly Color Red = new Color(1f, 0f, 0f);

        readonly OriginalPanel _p;
        readonly VisualElement _tip;
        readonly Label _tipText, _used, _unused;
        readonly Func<int> _charLevel;
        int _drawn = -1;
        bool _pending;

        public bool Visible { get; private set; }
        /// <summary>찍기 요청 (클라 검사 통과)</summary>
        public Action<C2S_PassiveLearn> Send;
        /// <summary>시스템 문구</summary>
        public Action<string, Color> OnMessage;

        /// <param name="charLevel">지금 캐릭터 레벨</param>
        public PassiveTreePanel(VisualElement parent, Func<int> charLevel)
        {
            _charLevel = charLevel;
            _p = new OriginalPanel(parent, "passive_skill_tree.xml", Hide);
            _p.Root.style.display = DisplayStyle.None;
            if (!_p.Loaded) { Debug.LogError("[GhostX] 캐릭터 패시브 트리 창(passive_skill_tree.xml)을 못 읽음 → python -I tools/ui/import_hud_assets.py"); return; }

            // 창 안 클릭이 월드로 새지 않게 (원작 틀 BG00~08: 0,8 ~ 642,618)
            var hit = new VisualElement { pickingMode = PickingMode.Position };
            hit.style.position = Position.Absolute;
            hit.style.left = 0; hit.style.top = 8; hit.style.width = 642; hit.style.height = 610;
            hit.RegisterCallback<PointerDownEvent>(e => e.StopPropagation());
            _p.Root.Insert(0, hit);
            _p.OnClick(P + "BTN_CLOSE", () => { GhostX.Client.Audio.GxAudio.Play("ui_btn_01"); SetVisible(false); });

            // "사용포인트 :" (BG11 11~321) · "미사용 포인트 :" (BG12 316~626) 뒤 숫자 — 자리 = 띠 그림의 ':' 뒤 (측정, xml 에 글 칸 없음 — 추정)
            _used = Num(280, 580);
            _unused = Num(431, 580);

            var d = ClientData.Data;
            foreach (var l in Lines)
                foreach (var c in l.Children)
                    if (d == null || !d.Passives.TryGetValue(c, out var cp) || cp.ReqSkill != l.Parent)
                        Debug.LogError($"[GhostX] 패시브 트리 선 {l.Dark}: 패시브 {c} 의 선행이 {l.Parent} 가 아님 (passive_skills.csv 확인)");

            if (d != null)
                foreach (var ps in d.Passives.Values.Where(x => x.Phase <= PassiveTreeRules.MaxPhase))
                {
                    var id = BtnId(ps);
                    var el = _p.Get(id);
                    if (el == null) { Debug.LogError($"[GhostX] 패시브 {ps.Id} {ps.Name}: 창 칸 {id} 가 xml 에 없음 (그 칸 안 그림)"); continue; }
                    var def = ps;
                    _p.OnClick(id, () => Click(def));
                    el.RegisterCallback<PointerEnterEvent>(_ => ShowTip(def, el));
                    el.RegisterCallback<PointerLeaveEvent>(_ => _tip.style.display = DisplayStyle.None);
                }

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
            _tipText.style.maxWidth = 250;
            _tip.Add(_tipText);
            _p.Root.Add(_tip);
        }

        static string BtnId(PassiveSkillDef p) => $"{P}SPR_BTN{p.Btn:00}";

        Label Num(float x, float y)
        {
            var l = new Label { pickingMode = PickingMode.Ignore };
            l.style.position = Position.Absolute;
            l.style.left = x; l.style.top = y; l.style.width = 44; l.style.height = 28;
            l.style.fontSize = 17;
            l.style.unityFontStyleAndWeight = FontStyle.Bold;
            l.style.color = new Color(1f, 0.93f, 0.55f);
            l.style.unityTextAlign = TextAnchor.MiddleLeft;
            _p.Root.Add(l);
            return l;
        }

        public void Layout(float w, float h, float s) => _p.Layout(w, h, s);

        public void Toggle() => SetVisible(!Visible);

        public void SetVisible(bool on)
        {
            if (!_p.Loaded) return;
            Visible = on;
            _p.Root.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            _tip.style.display = DisplayStyle.None;
            if (on) { GhostX.Client.Audio.GxAudio.Play("ui_btn_01"); _drawn = -1; Refresh(); }
        }

        /// <summary>서버 상태가 바뀌었으면 다시 그림 (매 프레임 불러도 됨)</summary>
        public void Refresh()
        {
            if (!Visible || ClientData.Data == null) return;
            int key = PassiveTreeState.Version * 1000 + _charLevel();
            if (key == _drawn) return;
            _drawn = key;
            var d = ClientData.Data;
            _used.text = PassiveTreeState.Used.ToString();
            _unused.text = PassiveTreeState.Remaining.ToString();
            foreach (var ps in d.Passives.Values.Where(x => x.Phase <= PassiveTreeRules.MaxPhase))
                _p.SetSprite(BtnId(ps), Icon(ps, PassiveTreeState.LevelOf(ps.Id) <= 0));
            foreach (var l in Lines)
            {
                int need = int.MaxValue;
                foreach (var c in l.Children)
                    if (d.Passives.TryGetValue(c, out var cp)) need = Math.Min(need, cp.ReqSkillLevel);
                bool lit = need != int.MaxValue && PassiveTreeState.LevelOf(l.Parent) >= need;
                _p.Show(P + "SPR_" + l.Dark, !lit);
                _p.Show(P + "SPR_" + l.Lit, lit);
            }
        }

        static readonly HashSet<int> s_noIcon = new HashSet<int>();

        /// <summary>원작 POS "열 행" → skill_icon 56×50 칸. 행 20~ = 중국판 skill_icon1 (gen_skill_assets 규칙과 같음)</summary>
        static UnityEngine.Sprite Icon(PassiveSkillDef p, bool dark)
        {
            string sheet = p.IconRow >= 20 ? (dark ? "cn_skill_icon_dark1" : "cn_skill_icon1") : (dark ? "skill_icon_dark" : "skill_icon");
            int row = p.IconRow % 20, col = p.IconCol;
            var sp = HudArt.Crop(sheet, col * 56, row * 50, col * 56 + 56, row * 50 + 50);
            if (sp == null && s_noIcon.Add(p.Id)) Debug.LogError($"[GhostX] 패시브 {p.Id} {p.Name} 아이콘을 못 자름 ({sheet} 열 {col} 행 {row})");
            return sp;
        }

        static string Rich(string s) => (s ?? "").Replace("\\n", "\n");

        void ShowTip(PassiveSkillDef p, VisualElement at)
        {
            var d = ClientData.Data;
            int cur = PassiveTreeState.LevelOf(p.Id);
            var lines = new List<string> { $"<b>{p.Name}</b>" };
            lines.Add($"기술레벨:{cur}/{p.MaxLevel}");                                                                    // s_00473
            if (p.ReqSkill != 0)
            {
                string rn = d.Passives.TryGetValue(p.ReqSkill, out var rq) ? rq.Name : p.ReqSkill.ToString();
                bool ok = PassiveTreeState.LevelOf(p.ReqSkill) >= p.ReqSkillLevel;
                lines.Add($"<color={(ok ? "#73FF73" : "#FF5252")}>선행스킬:{rn} (Lv.{p.ReqSkillLevel})</color>");          // s_00469 / s_00470
            }
            if (p.ReqLevel > 0) lines.Add($"필요레벨:{p.ReqLevel}");                                                       // s_00471
            if (p.ReqPoint > 0) lines.Add($"포인트사용 {p.ReqPoint}이상 필요");                                             // s_00472
            if (!string.IsNullOrEmpty(p.Explain)) lines.Add(Rich(p.Explain));
            for (int i = 0; i < p.LevelExplain.Length; i++)
            {
                var t = Rich(p.LevelExplain[i]);
                if (string.IsNullOrWhiteSpace(t)) continue;
                lines.Add(i + 1 == cur ? $"<color=#FFE680>{t}</color>" : t);   // 지금 레벨 줄 강조 (Unity 개선)
            }
            _tipText.text = string.Join("\n", lines);
            float x = at.style.left.value.value + at.style.width.value.value + 6;
            if (x > 400) x = at.style.left.value.value - 6 - 268;   // 오른쪽 칸은 왼쪽에 (창 밖으로 안 나가게)
            _tip.style.left = x;
            _tip.style.top = at.style.top.value.value;
            _tip.style.display = DisplayStyle.Flex;
        }

        void Click(PassiveSkillDef p)
        {
            if (!PassiveTreeState.Received) { Debug.LogError("[GhostX] 캐릭터 패시브 상태를 서버에서 아직 못 받아 찍기를 막음 (S2C_PassiveInfo 없음)"); return; }
            // 원작 클라 검사 0x6f6e20
            if (PassiveTreeState.Remaining <= 0) { OnMessage?.Invoke("스킬 포인트가 없습니다.", Red); return; }   // s_00468
            int cur = PassiveTreeState.LevelOf(p.Id);
            if (cur == 0)
            {
                if (p.ReqLevel > _charLevel()) return;
                if (p.ReqPoint > PassiveTreeState.Used) return;
                if (p.ReqSkill != 0 && PassiveTreeState.LevelOf(p.ReqSkill) < p.ReqSkillLevel) return;
            }
            if (cur >= p.MaxLevel) return;
            int map = PassiveTreeRules.MapIdOf(ClientData.Data, p.Id, cur + 1);
            if (map == 0) { Debug.LogError($"[GhostX] 패시브 {p.Id} {p.Name} Lv{cur + 1} 효과 번호 없음"); return; }
            _pending = true;   // 원작 +0x868 찍기 대기 표시
            Send?.Invoke(new C2S_PassiveLearn { MapId = map });
        }

        /// <summary>서버 상태를 받음 (Reason = PassiveInfoReason). 찍기 대기 중이었으면 원작 소리 ui_btn_02, 초기화면 창을 엶 (원작 0xd4d)</summary>
        public void OnInfo(byte reason)
        {
            if (reason == (byte)PassiveInfoReason.Learn && _pending) GhostX.Client.Audio.GxAudio.Play("ui_btn_02");
            if (reason == (byte)PassiveInfoReason.Learn) _pending = false;
            if (reason == (byte)PassiveInfoReason.Reset && !Visible) SetVisible(true);
            Refresh();
        }

        /// <summary>찍기 실패 (원작 0xd4c) — 찍기 대기 표시 끔</summary>
        public void OnResult() => _pending = false;

        /// <summary>서버 결과 문구 (원작 0xd4c 결과 → s_02086~s_02091, s_00528, s_00530). 성공은 문구 없음</summary>
        public static string ResultText(PassiveResult r) => r switch
        {
            PassiveResult.Ok => null,
            PassiveResult.MaxLevel => "이미 스킬레벨이 MAX 입니다.",
            PassiveResult.AlreadyHave => "이미 획득한 스킬 입니다.",
            PassiveResult.NoPoints => "스킬 포인트가 부족합니다.",
            PassiveResult.LowLevel => "레벨이 부족합니다.",
            PassiveResult.NeedPrereq => "선행스킬이 필요합니다.",
            PassiveResult.NeedUsedPoints => "선행 포인트가 부족합니다.",
            PassiveResult.OneUltimate => "궁극 스킬은 하나만 선택하실 수 있습니다.",
            PassiveResult.NoResetCount => "스킬트리 초기화 횟수가 없습니다.",   // 리메이크 (능력치 초기화 문구와 같은 꼴)
            PassiveResult.AlreadyReset => "이미 초기화 상태입니다.",            // 원작 s_01872
            _ => $"케릭터 스킬 에러!\n코드 {(int)r}",   // s_02091 (리메이크 서버 사정 1~6 도 원작처럼 코드로)
        };
    }
}
