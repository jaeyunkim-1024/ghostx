using System;
using System.Collections.Generic;
using GhostX.Client.Audio;
using GhostX.Shared.Data;
using GhostX.Shared.Rules;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 퀘스트 상세 = 휴대폰 퀘스트 창 [다시듣기] (원작 phone_questdetail.xml 8230). 근거 22-퀘스트_시스템.md §13.
    /// - 원작 단추 그림: REPEAT = 「다시듣기」, 상세 창 PREV = 「이전」 · OK = 「확인」 (한국판 m_1.png).
    /// - 내용 = 고른 퀘스트의 dlgQuest 쪽(수락 전 설명) — 중국판 exe 0x498840 이 REPEAT 로 대화창을 종류 3(= dlgQuest, 0x70ef70)으로 다시 엶.
    /// - 제목 TXT_TITLE = 퀘스트 제목, 대사 = HIS_DLG 자리(24,106~294,526 · 20px 줄), [이전] = 앞 쪽, [확인] = 다음 쪽 · 마지막 쪽이면 닫힘(추정 — [다음] 단추가 없음), X · ESC = 닫힘.
    /// - 쪽 그림이 있으면 원작 초상 자리 SPR_PORTRAIT(62,171~255,393)에, 대사는 초상 아래로 (추정 — 원작 겹침 방식 못 찾음).
    /// </summary>
    public sealed class QuestDetailPanel
    {
        const string Xml = "phone_questdetail.xml";
        static readonly string[] Hidden = { "ID_QSTDETAIL_HIS_DLG" };
        // 원작 HIS_DLG 자리 · 초상 자리 (원작 px)
        const float DlgL = 24, DlgT = 106, DlgW = 270, DlgH = 420, PortraitBottom = 393;

        readonly VisualElement _root, _layer;
        readonly OriginalPanel _p;
        readonly ScrollView _text;
        readonly Label _page;
        QuestDef _q;
        List<QuestPageDef> _pages = new List<QuestPageDef>();
        int _no;

        public string PlayerName = "";
        public bool Visible => _layer.style.display == DisplayStyle.Flex;

        public QuestDetailPanel(VisualElement root)
        {
            _root = root;
            _layer = new VisualElement { name = "quest-detail", pickingMode = PickingMode.Ignore };
            _layer.style.position = Position.Absolute;
            _layer.style.left = 0; _layer.style.top = 0; _layer.style.right = 0; _layer.style.bottom = 0;
            _layer.style.display = DisplayStyle.None;
            root.Add(_layer);

            _p = new OriginalPanel(_layer, Xml, Hidden);
            if (!_p.Loaded) { Debug.LogError("[GhostX] 원작 퀘스트 상세 창(phone_questdetail.xml) 없음 → python -I tools/ui/import_hud_assets.py"); return; }
            _text = new ScrollView(ScrollViewMode.Vertical) { pickingMode = PickingMode.Position };
            _text.style.position = Position.Absolute;
            _text.verticalScrollerVisibility = ScrollerVisibility.Hidden;
            _text.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            _page = new Label { pickingMode = PickingMode.Ignore, enableRichText = true };
            _page.style.fontSize = 12; _page.style.color = Color.white;   // 원작 HIS_DLG 정R 12 흰색 · 줄 간격 20
            _page.style.whiteSpace = WhiteSpace.Normal; _page.style.unityTextAlign = TextAnchor.UpperLeft;
            _page.style.marginLeft = 0; _page.style.marginTop = 0; _page.style.paddingLeft = 0; _page.style.paddingTop = 0;
            _text.Add(_page);
            _p.Root.Add(_text);
            _p.SetSprite("ID_QSTDETAIL_SPR_PORTRAIT", null);   // 원작 CharacterBox 시트 전체 자리표시 → 쪽 그림으로 바꿔 끼움
            _p.OnClick("ID_QSTDETAIL_BTN_CLOSE", () => { GxAudio.Play("ui_btn_01"); Close(); });
            _p.OnClick("ID_QSTDETAIL_BTN_PREV", () => { GxAudio.Play("ui_btn_01"); if (_no > 0) { _no--; Show(); } });
            _p.OnClick("ID_QSTDETAIL_BTN_OK", () => { GxAudio.Play("ui_btn_01"); if (_no + 1 < _pages.Count) { _no++; Show(); } else Close(); });
            root.RegisterCallback<GeometryChangedEvent>(_ => Relayout());
            Relayout();
        }

        void Relayout()
        {
            float w = _root.layout.width, h = _root.layout.height;
            if (float.IsNaN(w) || w <= 0 || h <= 0 || !_p.Loaded) return;
            _p.Layout(w, h, Mathf.Clamp(h / 1080f, 0.6f, 2f));
        }

        /// <summary>퀘스트의 dlgQuest 쪽을 처음부터. 대사가 없으면 Error 로그 후 안 엶</summary>
        public void Open(QuestDef q)
        {
            if (!_p.Loaded) { Debug.LogError("[GhostX] 퀘스트 상세 창을 열 수 없음 (phone_questdetail.xml 반입 안 됨)"); return; }
            var pages = q.Pages("quest");
            if (pages.Count == 0) { Debug.LogError($"[GhostX] 퀘스트 {q.Id} {QuestRules.Plain(q.Title)} 의 수락 전 대사(quest)가 quest_dialogs.csv 에 없음 — 다시듣기 못 함"); return; }
            _q = q;
            _pages = new List<QuestPageDef>(pages);
            _no = 0;
            _layer.style.display = DisplayStyle.Flex;
            _layer.BringToFront();
            Show();
        }

        public void Close()
        {
            if (!Visible) return;
            _layer.style.display = DisplayStyle.None;
            _q = null;
        }

        public void Tick()
        {
            if (!Visible) return;
            var kb = Keyboard.current;
            if (kb != null && kb.escapeKey.wasPressedThisFrame) Close();
        }

        void Show()
        {
            var pg = _pages[Mathf.Clamp(_no, 0, _pages.Count - 1)];
            GhostX.Client.Quest.StoryQuestLabel.SetTitle(_p, "ID_QSTDETAIL_TXT_TITLE", _q, QuestRules.Plain(_q.Title));   // 메인스토리 태그 (STORY)
            var sp = PicOf(pg);
            _p.SetSprite("ID_QSTDETAIL_SPR_PORTRAIT", sp);
            _p.Show("ID_QSTDETAIL_SPR_PORTRAIT", sp != null);
            float top = sp != null ? PortraitBottom + 5 : DlgT;
            _text.style.left = DlgL; _text.style.top = top; _text.style.width = DlgW; _text.style.height = DlgT + DlgH - top;
            _page.text = NpcDialogPanel.ToRich(QuestRules.Format(pg.Text, PlayerName));
            _text.scrollOffset = Vector2.zero;
            _p.Show("ID_QSTDETAIL_BTN_PREV", _no > 0);
        }

        /// <summary>쪽 그림: pic 파일 + "x y w h" (QuestDialogPanel 과 같은 규칙)</summary>
        static Sprite PicOf(QuestPageDef pg)
        {
            if (string.IsNullOrEmpty(pg.Pic)) return null;
            var r = (pg.PicRect ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (r.Length < 4 || !int.TryParse(r[0], out var x) || !int.TryParse(r[1], out var y) || !int.TryParse(r[2], out var w) || !int.TryParse(r[3], out var h))
            {
                Debug.LogError($"[GhostX] 퀘스트 상세 그림 칸 '{pg.PicRect}' 을 못 읽음 ({pg.Pic})");
                return null;
            }
            return HudArt.Crop(HudArt.Key(pg.Pic), x, y, x + w, y + h);
        }
    }
}
