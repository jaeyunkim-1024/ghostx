using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 원작 ESC 시스템 메뉴 gstar_syspop.xml (ID_PARTITION_GSTARSYSPOP 55000, 가운데 (−98,−99)) — 23-원작_UI_창.md §7 (근거 exe 0x47ee44~0x47ee6e).
    /// 단추(한국판): 종료 55002 · 미션포기 55012 · 채널이동 55011 · 캐릭터변경 55014 · 키정보 55004 · 옵션 55005 · 상담 55019 · 닫기 55006.
    /// - 종료 → s_00267 「게임을 종료하시겠습니까?」 → 예 = 게임 끄기
    /// - 미션포기 → 미션 안이면 s_00420 「진행 중인 미션을 포기하시겠습니까?」(TownController.Mission 의 던전 나가기 확인), 밖이면 s_01519 「미션을 포기할 수 없습니다.」
    /// - 캐릭터변경 → s_01517 「캐릭터 선택화면으로\n돌아가시겠습니까?」 → 예 = 연결 끊고 캐릭터 선택
    /// - 키정보 → 도움말(GSTARHELPKEY = ghelp 창 이름, 추정 §3-4) · 옵션 → 설정 창
    /// - 숨김: 채널이동(채널 1개) · 상담(웹 상담, 23 문서 §7 숨길 것) · 같은 xml 에 든 미션 연출 요소(맵 이름 130pt · GAMEOVER · BONUS · SPERSYNCRO · TIMEROVER — 이 메뉴에서 켜는 근거 없음, 추정)
    /// - 위 글 TXT_MYCHANNEL = s_00646 「현재채널 : %d」 (리메이크 채널 1)
    /// </summary>
    public sealed class SysMenuPanel
    {
        const string Id = "ID_GSTARSYSPOP_";
        static readonly string[] Hidden =
        {
            Id + "BTN_MOVECHAN", Id + "BTN_COUNSEL",
            Id + "TXT_MAPNAME", Id + "SPR_GAMEOVER", Id + "SPR_BONUS", Id + "SPR_SPERSYNCRO", Id + "SPR_TIMEROVER",
        };

        readonly VisualElement _root, _layer;
        readonly OriginalPanel _p;

        public Action OnQuit, OnGiveUpMission, OnChangeChar, OnKeyInfo, OnOption;

        public bool Visible => _layer.style.display == DisplayStyle.Flex;
        /// <summary>메뉴 겹 (ESC 멈춤 딤을 바로 뒤에 깔 때 — TownController.EscPause.cs, QA 47)</summary>
        public VisualElement Layer => _layer;

        public SysMenuPanel(VisualElement root)
        {
            _root = root;
            _layer = MapUiKit.Layer(root, "opthelp-sysmenu");
            _layer.style.display = DisplayStyle.None;
            _p = new OriginalPanel(_layer, "gstar_syspop.xml", Hidden);
            if (!_p.Loaded) { Debug.LogError("[GhostX] 시스템 메뉴(gstar_syspop.xml)를 만들지 못함 → python -I tools/ui/import_hud_assets.py"); return; }
            _p.SetText(Id + "TXT_MYCHANNEL", string.Format("현재채널 : {0}", 1));   // s_00646
            _p.OnClick(Id + "BTN_QUIT", () => Pick(OnQuit));
            _p.OnClick(Id + "BTN_GIVEUPMISSION", () => Pick(OnGiveUpMission));
            _p.OnClick(Id + "BTN_CHANGECHAR", () => Pick(OnChangeChar));
            _p.OnClick(Id + "BTN_KEYINFO", () => Pick(OnKeyInfo));
            _p.OnClick(Id + "BTN_OPTION", () => Pick(OnOption));
            _p.OnClick(Id + "BTN_CLOSE", Close);
            root.RegisterCallback<GeometryChangedEvent>(_ => Relayout());
        }

        void Pick(Action a)
        {
            Close();
            a?.Invoke();
        }

        public void Open()
        {
            if (!_p.Loaded) { Debug.LogError("[GhostX] 시스템 메뉴 자료가 없어 열지 못함 (gstar_syspop.xml)"); return; }
            _layer.BringToFront();
            _layer.style.display = DisplayStyle.Flex;
            Relayout();
        }

        public void Close() => _layer.style.display = DisplayStyle.None;

        void Relayout()
        {
            float w = _root.layout.width, h = _root.layout.height;
            if (float.IsNaN(w) || w <= 0 || h <= 0) return;
            _p.Layout(w, h, MapUiKit.HudScale(h));
        }
    }
}
