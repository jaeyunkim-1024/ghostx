using System.Collections.Generic;
using GhostX.Client.View;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 상점 입어보기 창 — **사용자 결정(12-01, 피드백 #33): 원작에 없던 기능** (원작 확인 없이 진행하라는 지시). 시안 = 워크스페이스 시안_상점_의류_2026-12-01.html.
    /// 의류 상점에서 의상 칸을 고르면 상점 창 왼쪽에 뜸(상점 창을 끌어 옮기면 따라감, 상점을 닫으면 같이 닫힘).
    /// - 3D = 내 캐릭터(CharacterView.Create — 게임과 같은 룩뎁 툰 · 외곽선) + 지금 입은 의상(EquipRules.CostumeSlots) 그대로 + 고른 옷 부위만 바꿔 입힘
    ///   (CharacterView.SetCostumes — 부위 = 모델 이름 셋째 자리, 38-의상_외형.md). UI 3D 무대 = UiStage (39 문서와 같은 방식). 마우스로 끌어 좌우 회전.
    /// - 성별이 다른 옷 = 빨강 「착용 불가 (성별: ○자 전용)」 + 입히지 않음(지금 모습). 레벨 미달 = 주황 「착용 레벨 N — 레벨 부족」 + 입혀 보기는 함.
    ///   판정은 서버 착용 규칙과 같음(EquipRules — 아이템 성별 = 캐릭터 성별 + 1, 0 = 성별 없음).
    /// - 겉모습이 없는 품목(율패 등 costume 이 아닌 것)은 창을 숨김.
    /// 창 그림: 원작 창 부품이 없는 새 창 → 상점 창 바탕과 같은 어두운 판 + 원작 상점 제목 밑줄 그림(shop.xml BBN69, yogeect_01) + 도현체(UIBIG 글자 모양).
    /// </summary>
    public sealed class ShopCostumePreview
    {
        /// <summary>창 크기 (원작 px — 상점 창과 같은 배율을 곱함)</summary>
        /// 후속(12-01 사용자 「캐릭터가 너무 작다」): 창 높이 = 상점 창 바탕 높이(510, BACK −8~502)와 같게 → 3D 칸 200×410
        public const float W = 220f, H = 510f;
        const float Gap = 8f;
        const float ViewW = 200f, ViewH = 410f;
        /// <summary>무대 카메라 처음 세로 크기(m) — 캐릭터를 재기 전 (재면 Refit 이 캐릭터에 맞춰 줄임)</summary>
        const float ViewMeters = 2.1f;
        const float FootY = 0f;
        /// <summary>
        /// 캐릭터 맞춤 여백 (12-01 후속): 칸 높이 = 몸 최고점(모자 · 머리 장식 포함, 지금 동작 자세 — 지금까지 본 최댓값) × (1 + TopPad) + 발 아래 BottomPad.
        /// 정사영 그대로 — 인게임 카메라는 캐릭터에서 멀리 떨어져 원근 왜곡이 거의 없어 정사영이 크기감 · 비율이 가장 가까움 (가까이 둔 넓은 시야각 원근은 머리가 커 보임)
        /// </summary>
        const float TopPad = 0.05f, BottomPad = 0.04f, SidePad = 0.08f;

        readonly VisualElement _root, _win, _view;
        readonly Label _name, _state;
        readonly GameObject _male, _female;
        readonly Shader _toon;
        readonly ModelCatalog _costumes;
        UiStage _stage;
        CharacterView _char;
        int _charGender = -1;
        float _yaw = 180f;
        bool _drag;
        float _dragX;
        int _itemId;

        static readonly Color Ok = new Color(0.62f, 0.91f, 0.65f), Warn = new Color(1f, 0.70f, 0.28f), Bad = new Color(1f, 0.36f, 0.36f);

        public bool Visible => _win.style.display == DisplayStyle.Flex;

        public ShopCostumePreview(VisualElement root, GameObject male, GameObject female, Shader toon, ModelCatalog costumes)
        {
            _root = root; _male = male; _female = female; _toon = toon; _costumes = costumes;
            if (male == null || female == null) Debug.LogError("[GhostX] 상점 입어보기: 남/여 캐릭터 모델 프리팹이 연결 안 됨 (TownController MalePrefab · FemalePrefab) → 캐릭터 대신 캡슐로 보임");
            if (costumes == null) Debug.LogError("[GhostX] 상점 입어보기: 의상 카탈로그가 연결 안 됨 (TownController.CostumeCatalog) → 옷을 골라도 기본 부위로 보임");

            _win = new VisualElement { name = "shop-try-on", pickingMode = PickingMode.Position };
            _win.style.position = Position.Absolute;
            _win.style.width = W; _win.style.height = H;
            _win.style.transformOrigin = new TransformOrigin(0, 0, 0);
            _win.style.backgroundColor = new Color(0.05f, 0.07f, 0.1f, 0.9f);   // 상점 창 BACK 과 같은 판
            _win.style.borderTopWidth = 1; _win.style.borderBottomWidth = 1; _win.style.borderLeftWidth = 1; _win.style.borderRightWidth = 1;
            var edge = new Color(0.22f, 0.88f, 0.84f, 0.35f);
            _win.style.borderTopColor = edge; _win.style.borderBottomColor = edge; _win.style.borderLeftColor = edge; _win.style.borderRightColor = edge;
            _win.style.borderTopLeftRadius = 3; _win.style.borderTopRightRadius = 3; _win.style.borderBottomLeftRadius = 3; _win.style.borderBottomRightRadius = 3;
            _win.style.display = DisplayStyle.None;
            var fa = UiKit.KoreanFontAsset();
            if (fa != null) _win.style.unityFontDefinition = FontDefinition.FromSDFFont(fa);
            else Debug.LogError("[GhostX] 상점 입어보기: 공통 글꼴(도현체)을 못 불러옴 → 상속 글꼴로 그림");
            _win.RegisterCallback<PointerDownEvent>(e => e.StopPropagation());   // 창 뒤 게임 화면 클릭(대상 선택 등) 막기
            root.Add(_win);

            var title = MakeLabel("입어보기", 12, 8, W - 24, 15f, Color.white);
            _win.Add(title);
            // 원작 상점 창 제목 밑줄 (shop.xml ID_SHOP_SPR_BBN69 = yogeect_01 355,416 ~ 657,427)
            var rule = new VisualElement { pickingMode = PickingMode.Ignore };
            rule.style.position = Position.Absolute; rule.style.left = 10; rule.style.top = 28; rule.style.width = W - 20; rule.style.height = 8;
            var ruleSp = HudArt.Crop("yogeect_01", 355, 416, 657, 427);
            if (ruleSp != null) { rule.style.backgroundImage = new StyleBackground(ruleSp); rule.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100)); }
            _win.Add(rule);

            // 3D 칸
            _view = new VisualElement { name = "try-on-view", pickingMode = PickingMode.Position };
            _view.style.position = Position.Absolute; _view.style.left = 10; _view.style.top = 40; _view.style.width = ViewW; _view.style.height = ViewH;
            _view.style.backgroundColor = new Color(0.08f, 0.11f, 0.15f, 0.85f);
            var vEdge = new Color(0.18f, 0.23f, 0.28f, 1f);
            _view.style.borderTopWidth = 1; _view.style.borderBottomWidth = 1; _view.style.borderLeftWidth = 1; _view.style.borderRightWidth = 1;
            _view.style.borderTopColor = vEdge; _view.style.borderBottomColor = vEdge; _view.style.borderLeftColor = vEdge; _view.style.borderRightColor = vEdge;
            _win.Add(_view);
            var stageImg = new VisualElement { name = "try-on-3d", pickingMode = PickingMode.Ignore };
            stageImg.style.position = Position.Absolute; stageImg.style.left = 0; stageImg.style.top = 0; stageImg.style.right = 0; stageImg.style.bottom = 0;
            _view.Add(stageImg);
            var hint = MakeLabel("마우스로 끌어 돌려 보기", 0, 4,ViewW - 2, 11f, new Color(0.62f, 0.68f, 0.75f));
            hint.style.unityTextAlign = TextAnchor.MiddleCenter;
            _view.Add(hint);
            _view.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 0) return;
                _drag = true; _dragX = e.position.x;
                _view.CapturePointer(e.pointerId);
                e.StopPropagation();
            });
            _view.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (!_drag) return;
                float dx = e.position.x - _dragX;
                _dragX = e.position.x;
                _yaw -= dx * 0.8f;
                ApplyYaw();
            });
            _view.RegisterCallback<PointerUpEvent>(e => { _drag = false; if (_view.HasPointerCapture(e.pointerId)) _view.ReleasePointer(e.pointerId); });
            _view.RegisterCallback<PointerCaptureOutEvent>(_ => _drag = false);

            _name = MakeLabel("", 12, H - 50, W - 24, 14f, Color.white);   // 3D 칸(40~450) 아래
            UiKit.Ellipsis(_name);
            _win.Add(_name);
            _state = MakeLabel("", 12, H - 28, W - 24, 13f, Ok);
            _win.Add(_state);
            _stageImg = stageImg;
        }

        readonly VisualElement _stageImg;

        static Label MakeLabel(string text, float x, float y, float w, float size, Color c)
        {
            var l = new Label(text) { pickingMode = PickingMode.Ignore, enableRichText = false };
            l.style.position = Position.Absolute; l.style.left = x; l.style.top = y; l.style.width = w;
            l.style.fontSize = size; l.style.color = c;
            l.style.whiteSpace = WhiteSpace.NoWrap;
            l.style.marginLeft = 0; l.style.marginRight = 0; l.style.marginTop = 0; l.style.marginBottom = 0;
            l.style.paddingLeft = 0; l.style.paddingRight = 0; l.style.paddingTop = 0; l.style.paddingBottom = 0;
            OriginalPanel.UibigOutline(l);   // 팝업 창 값 글씨와 같은 모양 (도현체 굵게 · 외곽선)
            return l;
        }

        /// <summary>
        /// 고른 상점 품목으로 입어보기. me = 내 캐릭터(성별 · 레벨 · 입은 의상). 의상이 아니면 창을 숨김.
        /// </summary>
        public void Show(ItemDef def, GhostX.Client.Net.SessionState me)
        {
            if (def == null || def.Type != ItemType.Costume) { Hide(); return; }
            if (me == null) { Debug.LogError("[GhostX] 상점 입어보기: 내 캐릭터 정보가 없음 → 창을 열지 않음"); Hide(); return; }
            int gender = me.Gender == 1 ? 1 : 0;   // 캐릭터 성별 0 남 · 1 여 (모르면 남 — Error 로 알림)
            if (me.Gender < 0) Debug.LogError("[GhostX] 상점 입어보기: 내 성별을 아직 모름 → 남자 모델로 보임");
            EnsureStage();
            if (_char == null || _charGender != gender)
            {
                if (_char != null) { _stage.Remove(_char.gameObject); _char = null; }
                var info = new EntityInfo { Name = "", Gender = (byte)gender, Kind = EntityKind.Player, State = MoveState.Idle };
                _char = CharacterView.Create("ShopTryOn Me", info, _male, _female, _toon, _stage.Root);
                _charGender = gender;
                _yaw = 180f;
                _stage.Adopt(_char.gameObject, 0.5f, _yaw, FootY);
            }

            // 지금 입은 의상 + 고른 옷 (같은 부위는 뒤의 것이 이김 — SetCostumes 가 부위로 모음)
            var slots = GhostX.Shared.Rules.EquipRules.CostumeSlots;
            var wear = new List<int>(slots.Length + 1);
            for (int i = 0; i < slots.Length; i++) wear.Add(me.EquippedItemId(slots[i]));
            bool genderOk = def.Gender == 0 || def.Gender == gender + 1;
            if (genderOk) wear.Add(def.Id);
            _char.SetCostumes(wear, _costumes);
            _fitTop = 0f; _fitHalf = 0f;   // 옷이 바뀌면(모자를 벗는 등) 다시 잼
            Refit();

            _itemId = def.Id;
            _name.text = def.Name;
            if (!genderOk)
            {
                _state.text = $"착용 불가 (성별: {(def.Gender == 1 ? "남자" : "여자")} 전용)";
                _state.style.color = Bad;
            }
            else if (def.Level > 0 && me.Level < def.Level)
            {
                _state.text = $"착용 레벨 {def.Level} — 레벨 부족";
                _state.style.color = Warn;
            }
            else
            {
                _state.text = def.Level > 0 ? $"착용 레벨 {def.Level}" : "착용 레벨 제한 없음";
                _state.style.color = Ok;
            }
            _stage.Active = true;
            _win.style.display = DisplayStyle.Flex;
            _win.BringToFront();
        }

        /// <summary>지금 보여 주는 품목 (0 = 없음)</summary>
        public int ItemId => Visible ? _itemId : 0;

        public void Hide()
        {
            _drag = false;
            _itemId = 0;
            if (_stage != null) _stage.Active = false;
            _win.style.display = DisplayStyle.None;
        }

        /// <summary>상점 창 바탕(패널 좌표 사각형) 왼쪽에 붙임 — 자리가 모자라면 오른쪽. scale = 상점 창 실제 배율</summary>
        public void Follow(Rect shopBack, float scale)
        {
            if (!Visible || float.IsNaN(shopBack.x) || shopBack.width <= 0f || scale <= 0f) return;
            var tl = _root.WorldToLocal(new Vector2(shopBack.xMin, shopBack.yMin));
            float w = W * scale;
            float x = tl.x - Gap * scale - w;
            if (x < 4f) x = _root.WorldToLocal(new Vector2(shopBack.xMax, shopBack.yMin)).x + Gap * scale;
            _win.style.left = x;
            _win.style.top = Mathf.Max(4f, tl.y);
            _win.style.scale = new Scale(new Vector3(scale, scale, 1f));
            Refit();   // 매 프레임 (상점 Tick) — 동작 중 몸 최고점이 커지면 따라 넓힘
        }

        float _fitTop, _fitHalf;

        /// <summary>
        /// 캐릭터가 3D 칸 높이를 거의 채우게 카메라를 맞춤 (12-01 후속 — 「너무 작다, 인게임 크기처럼」).
        /// 잰 값 = 보이는 렌더러(의상 · 모자 · 머리 장식 포함) 경계의 최고점과 좌우 폭, 지금까지 본 최댓값(대기 동작으로 흔들려도 화면이 출렁이지 않게 커지기만) ·
        /// 몸 최고점은 CharacterView.BodyTop 보다 작게 잡지 않음. 칸 비율보다 넓으면(돌린 자세 등) 폭 기준으로 넓히고 세로 가운데.
        /// 남/여 · 키 차이 · 모자는 캐릭터마다 다시 재므로 잘리지 않음 (CharacterView 는 고치지 않음 — 이 창 안에서만)
        /// </summary>
        void Refit()
        {
            if (_char == null || _stage == null || _stage.Cam == null) return;
            var root = _char.transform.position;
            float top = 0f, half = 0f;
            bool any = false;
            foreach (var r in _char.GetComponentsInChildren<Renderer>(false))
            {
                if (!r.enabled) continue;
                var b = r.bounds;
                top = Mathf.Max(top, b.max.y - root.y);
                half = Mathf.Max(half, Mathf.Max(Mathf.Abs(b.min.x - root.x), Mathf.Abs(b.max.x - root.x)));
                any = true;
            }
            if (!any) return;
            top = Mathf.Max(top, _char.BodyTop);
            if (top <= _fitTop + 0.002f && half <= _fitHalf + 0.002f) return;
            _fitTop = Mathf.Max(_fitTop, top);
            _fitHalf = Mathf.Max(_fitHalf, half);
            float viewTop = _fitTop * (1f + TopPad), viewBottom = -BottomPad;
            float needH = Mathf.Max(viewTop - viewBottom, 2f * _fitHalf * (1f + SidePad) / Mathf.Max(0.1f, _stage.Cam.aspect));
            _stage.Cam.orthographicSize = needH * 0.5f;
            var p = _stage.Cam.transform.localPosition;
            _stage.Cam.transform.localPosition = new Vector3(0f, (viewTop + viewBottom) * 0.5f, p.z);
        }

        void EnsureStage()
        {
            if (_stage != null) return;
            _stage = new UiStage("상점 입어보기", new Vector2(ViewW, ViewH), _toon, ViewMeters);
            _stage.Bind(_stageImg);
        }

        void ApplyYaw()
        {
            if (_char == null) return;
            _char.transform.localRotation = Quaternion.Euler(0f, _yaw, 0f);
        }
    }
}
