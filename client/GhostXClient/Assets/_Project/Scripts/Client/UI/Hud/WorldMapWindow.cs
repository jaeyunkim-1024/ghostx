using System;
using GhostX.Shared.Data;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 원작 월드맵 worldzone.xml (ID_PARTITION_WORLDZONE 89000) — 시티맵 [비행장]에서 엶 (exe 0x490870). 23-원작_UI_창.md §3-3.
    /// - 1024×768 전체 화면: 바탕 BG · 구름 CLOUD · 위/아래 띠 · 비행기 AIRPLANE (구름·비행기 움직임은 원작 근거 없음 → 정지 그림)
    /// - 지역 단추 WORLD1 서울 · WORLD2 빼마 · WORLD3 요괴왕의 섬 (글자 = xml 원문 Seoul · Pema · The Island of Ghost Lord)
    /// - 지금 지역이 아닌 곳을 누르면 msgbox s_00806 "이동 항공 요금 5000원 입니다.\n결재 하시겠습니까?" → 예 = 원작 0x5f1 → C2S_WorldMapMove (exe 0x76d1ee~0x76d324)
    ///   지금 지역을 누르면 아무 일 없음 (원작도 확인 창을 띄우지 않음)
    /// - 지역 그림 WORLDPIC1~3 · 강조 SELWORLD1~3 은 지금 지역 것만 보임 (추정 — 켜는 조건 못 찾음). 커서 · 선(LINE) · POSAP 자리표시는 숨김
    /// - 도착 맵이 아직 조립 안 된 지역은 어둡게 + 누르면 「아직 갈 수 없는 곳입니다.」 (리메이크, 서버도 같은 판정)
    /// </summary>
    public sealed class WorldMapWindow
    {
        readonly VisualElement _root, _layer, _backdrop;
        readonly OriginalPanel _p;
        readonly ConfirmBox _confirm;
        int _region;

        /// <summary>예 → 지역 1~3 (C2S_WorldMapMove)</summary>
        public Action<byte> OnFly;
        /// <summary>그 지역으로 갈 수 있는지 (도착 맵 조립됨)</summary>
        public Func<int, bool> CanFlyTo;

        public bool Visible => _layer.style.display == DisplayStyle.Flex;
        public bool ConfirmOpen => _confirm != null && _confirm.Visible;

        static readonly string[] Hidden =
        {
            "ID_WORLDZONE_SPR_CURSOR", "ID_WORLDZONE_SPR_LINE1", "ID_WORLDZONE_SPR_LINE2",
            "ID_WORLDZONE_TXT_POSWORLD1", "ID_WORLDZONE_TXT_POSWORLD2", "ID_WORLDZONE_TXT_POSWORLD3",
        };

        public WorldMapWindow(VisualElement root)
        {
            _root = root;
            _layer = MapUiKit.Layer(root, "mapui-worldmap");
            _layer.style.display = DisplayStyle.None;
            _backdrop = MapUiKit.Backdrop(_layer);
            _p = new OriginalPanel(_layer, "worldzone.xml", Hidden);
            _confirm = new ConfirmBox(root);   // 월드맵 위
            if (!_p.Loaded) { Debug.LogError("[GhostX] 월드맵(worldzone.xml)을 만들지 못함 → python -I tools/ui/import_hud_assets.py"); return; }
            string[] names = { "Seoul", "Pema", "The Island of Ghost Lord" };   // xml 원문 (원작 화면 글)
            for (int r = 1; r <= 3; r++)
            {
                byte region = (byte)r;
                _p.SetText($"ID_WORLDZONE_TXT_WORLD{r}", names[r - 1]);
                _p.OnClick($"ID_WORLDZONE_BTN_WORLD{r}", () => Press(region));
            }
            _p.OnClick("ID_WORLDZONE_BTN_CLOSE", Close);
            root.RegisterCallback<GeometryChangedEvent>(_ => Relayout());
        }

        public void Open(int mapId)
        {
            if (!_p.Loaded) { Debug.LogError("[GhostX] 월드맵 화면 자료가 없어 열지 못함 (worldzone.xml)"); return; }
            _region = CityZones.WorldOf(mapId);
            for (int r = 1; r <= 3; r++)
            {
                _p.Show($"ID_WORLDZONE_SPR_WORLDPIC{r}", r == _region);
                _p.Show($"ID_WORLDZONE_SPR_SELWORLD{r}", r == _region);
                _p.SetDim($"ID_WORLDZONE_BTN_WORLD{r}", r != _region && (CanFlyTo == null || !CanFlyTo(r)));
            }
            _layer.BringToFront();
            _layer.style.display = DisplayStyle.Flex;
            Relayout();
            Debug.Log($"[GhostX] 월드맵 열림: 지금 지역 {CityZones.WorldName(_region)} (맵 {mapId})");
        }

        void Press(byte region)
        {
            if (region == _region) return;   // 원작: 지금 지역은 아무 일 없음
            if (CanFlyTo == null || !CanFlyTo(region)) { _confirm.Ask("아직 갈 수 없는 곳입니다.", null, null, okOnly: true); return; }
            _confirm.Ask("이동 항공 요금 5000원 입니다.\n결재 하시겠습니까?", () => { Close(); OnFly?.Invoke(region); });   // s_00806
        }

        public void Close()
        {
            if (_confirm != null && _confirm.Visible) _confirm.Close(false);
            _layer.style.display = DisplayStyle.None;
        }

        /// <summary>ESC: 메시지 상자 먼저, 그다음 월드맵</summary>
        public void Escape()
        {
            if (_confirm != null && _confirm.Visible) _confirm.Close(false);
            else Close();
        }

        void Relayout()
        {
            float w = _root.layout.width, h = _root.layout.height;
            if (float.IsNaN(w) || w <= 0 || h <= 0) return;
            MapUiKit.LayoutFull(_p, _backdrop, w, h);
        }
    }
}
