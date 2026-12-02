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
    /// - [쇼핑타운] (리메이크 단추, 사용자 요청 2026-12-03 — 23 문서 §7-2): 숨긴 채널이동 자리(원작 빈 칸 38,29~190,76)에 미션포기와 같은 그림 · 크기 · 단추 글자(OriginalPanel.CloneButton).
    ///   미션포기 · 쇼핑타운 활성 = Shared TownReturnRules (불가능 = 원작 0x6bef40 미션포기 흐림처럼 SetDim, 누르면 안내 상자)
    /// - 창 틀(yogeect_01 칸 그림)은 원작이 반투명(알파 약 0.43~0.83) → 뒤 머리 위 이름표가 비쳐 보였음(12-03 사용자 스크린샷) → 틀 뒤에 불투명 판(EscDimColor 불투명)을 깖
    /// - 숨김: 채널이동(채널 1개) · 상담(웹 상담, 23 문서 §7 숨길 것) · 같은 xml 에 든 미션 연출 요소(맵 이름 130pt · GAMEOVER · BONUS · SPERSYNCRO · TIMEROVER — 이 메뉴에서 켜는 근거 없음, 추정)
    /// - 위 글 TXT_MYCHANNEL = s_00646 「현재채널 : %d」 (리메이크 채널 1)
    /// </summary>
    public sealed class SysMenuPanel
    {
        const string Id = "ID_GSTARSYSPOP_";
        /// <summary>[쇼핑타운] 리메이크 단추 id (원작 xml 에 없음)</summary>
        const string ShopTownId = Id + "BTN_SHOPTOWN";
        /// <summary>원작 빈 칸 = 숨긴 채널이동 55011 의 자리 (38,29~190,76) — 미션포기(38,−18~190,29) 바로 아래</summary>
        const int ShopTownX = 38, ShopTownY = 29;
        /// <summary>창 틀 칸 그림 전체 범위 (원작 px — SYSP01~22: x 17~209, y −117~331). 불투명 판은 둥근 모서리 밖으로 안 나오게 안쪽으로 조금 줄임</summary>
        const int FrameX0 = 17, FrameY0 = -117, FrameX1 = 209, FrameY1 = 331, FrameInset = 4;
        static readonly string[] Hidden =
        {
            Id + "BTN_MOVECHAN", Id + "BTN_COUNSEL",
            Id + "TXT_MAPNAME", Id + "SPR_GAMEOVER", Id + "SPR_BONUS", Id + "SPR_SPERSYNCRO", Id + "SPR_TIMEROVER",
        };

        readonly VisualElement _root, _layer;
        readonly OriginalPanel _p;

        public Action OnQuit, OnGiveUpMission, OnShopTown, OnChangeChar, OnKeyInfo, OnOption;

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
            if (_p.CloneButton(Id + "BTN_GIVEUPMISSION", ShopTownId, ShopTownX, "쇼핑타운", ShopTownY) != null)
                _p.OnClick(ShopTownId, () => Pick(OnShopTown));
            else Debug.LogError("[GhostX] ESC 메뉴 [쇼핑타운] 단추를 만들지 못함 (위 오류 참고) — 단추 없이 엶");
            AddFrameBacking();
            _p.OnClick(Id + "BTN_CHANGECHAR", () => Pick(OnChangeChar));
            _p.OnClick(Id + "BTN_KEYINFO", () => Pick(OnKeyInfo));
            _p.OnClick(Id + "BTN_OPTION", () => Pick(OnOption));
            _p.OnClick(Id + "BTN_CLOSE", Close);
            root.RegisterCallback<GeometryChangedEvent>(_ => Relayout());
        }

        /// <summary>미션포기 · 쇼핑타운 단추 밝기 (불가능 = 흐림, 누름은 그대로 받아 안내 — 원작 0x6bef40 미션포기 0xff / 0x64)</summary>
        public void SetAvailable(bool giveUp, bool shopTown)
        {
            if (!_p.Loaded) return;
            _p.SetDim(Id + "BTN_GIVEUPMISSION", !giveUp);
            _p.SetDim(ShopTownId, !shopTown);
        }

        /// <summary>반투명 원작 틀 뒤 불투명 판 — 뒤 머리 위 이름표 · 월드 표시가 메뉴 위로 비쳐 보이지 않게 (틀 모양 · 색은 원작 그대로, 딤 색과 같은 판)</summary>
        void AddFrameBacking()
        {
            var b = new VisualElement { name = "sysmenu-backing", pickingMode = PickingMode.Ignore };
            b.style.position = Position.Absolute;
            b.style.left = FrameX0 + FrameInset; b.style.top = FrameY0 + FrameInset;
            b.style.width = FrameX1 - FrameX0 - 2 * FrameInset; b.style.height = FrameY1 - FrameY0 - 2 * FrameInset;
            var c = UibigSettings.S.EscDimColor;
            b.style.backgroundColor = new Color(c.r, c.g, c.b, 1f);
            float rad = FrameInset * 2f;
            b.style.borderTopLeftRadius = rad; b.style.borderTopRightRadius = rad;
            b.style.borderBottomLeftRadius = rad; b.style.borderBottomRightRadius = rad;
            _p.Root.Insert(0, b);   // 원작 요소 전부보다 뒤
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
