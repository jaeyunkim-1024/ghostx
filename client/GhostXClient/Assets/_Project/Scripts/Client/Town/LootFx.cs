using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 처치 자동 획득 표시 (원작대로 — 근거 01.Rebuild/03.원작_동작_분석/03-몬스터_전투_UI.md §6).
    /// ① 화면 위 가운데 시스템 메시지: 원작 sysmsg.xml (ID_PARTITION_SYSMSG 8400, 400×58 칸, 줄 간격 14, 흰 12pt) +
    ///    문구 s_01982 "[blue]%s[/blue] 아이템을 획득하였습니다." (중국판 exe 획득 패킷 처리 0x59e0d0).
    /// ② 요괴병기 말풍선: list_armsay.xml situation 20004 "%s 획득!!" (exe 0x59e242 → 0x4143b0(1, 이름) → 0x413f00 = 20004).
    ///    요괴병기가 없으면(무기 미장착) 원작도 말하지 않음 (0x4143c2 요괴병기 포인터 검사).
    /// ③ 효과음 ui_item_01 (exe 0x59e223, 볼륨 1.0).
    /// ④ 드롭 상자 연출 (DropBoxFx — 서버 바닥 상자를 원작 mapIcon 모델로: 튀어나옴 → 바닥 → 주우면 빨려 들어감). ①~③ 은 주운 순간.
    /// 돈(원)은 알리지 않음 (사용자 결정 2026-11-26). 경험치·BP 는 콤보 밑 (TownHud.AddCombatInfo, 사용자 결정).
    /// </summary>
    public sealed class LootFx
    {
        // 원작 sysmsg 칸: 4줄(58/14) — 넘치면 오래된 줄부터 밀려남
        const int SysLines = 4;
        // 줄이 사라지는 시간 — 원작 값 미확인(추정, 영상 kFnlcPcfxOk 2:52~2:58 에서 4~6초 남아 있음)
        const float SysLineSeconds = 5f;
        // 말풍선 유지 시간 — 원작 값 미확인(추정, 영상 2:52.5 말풍선 약 2~3초)
        const float BubbleSeconds = 2.5f;
        // 원작 [blue] 태그가 화면에서 보이는 색 (영상 2:57 시스템 로그 아이템 이름 — 청록)
        static readonly Color ItemNameColor = new Color(0.33f, 0.86f, 0.84f);
        // 원작 [green]/[pet02] 말풍선 글자색 (영상 2:52.5)
        static readonly Color SayColor = new Color(0.35f, 1f, 0.35f);

        readonly VisualElement _root;
        readonly VisualElement _sys;
        readonly List<(Label L, float Until)> _lines = new List<(Label, float)>();
        readonly VisualElement _bubble, _tail;
        readonly Label _bubbleText;
        // 말풍선과 이름표 사이 가로 간격 (px)
        const float SideGapPx = 8f;
        float _bubbleUntil;

        // ④ 드롭 상자 (DropBoxFx): 서버 S2C_DropSpawn → 몬스터 자리에서 튀어나와 착지 → 바닥에 놓임,
        //    S2C_DropDespawn(나) → 나에게 빨려 들어감 / (남·시간) → 제자리에서 작아짐. 획득 알림은 InventoryDelta 때 (영상 1:48.35)
        readonly DropBoxFx _boxes;

        public LootFx(VisualElement uiRoot, Transform worldRoot = null, Shader toon = null)
        {
            _root = uiRoot;
            if (worldRoot != null) _boxes = new DropBoxFx(worldRoot, toon);
            // ① 시스템 메시지 칸 — 원작 posoption 1(위 가운데), ptterm -53 5 → 가운데에서 왼쪽 53, 위에서 5
            _sys = new VisualElement { pickingMode = PickingMode.Ignore, name = "SysMsg" };
            _sys.style.position = Position.Absolute;
            _sys.style.top = 5;
            _sys.style.left = new Length(50, LengthUnit.Percent);
            _sys.style.width = 400;
            _sys.style.marginLeft = -200 - 53;
            _sys.style.flexDirection = FlexDirection.Column;
            _root.Add(_sys);

            // ② 말풍선 (검은 반투명 상자 + 옅은 테두리 + 아래 꼬리 — 영상 2:52.5 모양)
            _bubble = new VisualElement { pickingMode = PickingMode.Ignore, name = "ArmSay" };
            _bubble.style.position = Position.Absolute;
            _bubble.style.display = DisplayStyle.None;
            _bubble.style.alignItems = Align.Center;
            var box = new VisualElement { pickingMode = PickingMode.Ignore };
            box.style.backgroundColor = new Color(0f, 0f, 0f, 0.78f);
            box.style.borderTopWidth = box.style.borderBottomWidth = box.style.borderLeftWidth = box.style.borderRightWidth = 1;
            var edge = new Color(0.75f, 0.75f, 0.75f, 0.9f);
            box.style.borderTopColor = box.style.borderBottomColor = box.style.borderLeftColor = box.style.borderRightColor = edge;
            box.style.borderTopLeftRadius = box.style.borderTopRightRadius = box.style.borderBottomLeftRadius = box.style.borderBottomRightRadius = 4;
            box.style.paddingLeft = box.style.paddingRight = 7;
            box.style.paddingTop = box.style.paddingBottom = 3;
            _bubbleText = new Label { pickingMode = PickingMode.Ignore, enableRichText = false };
            _bubbleText.style.color = SayColor;
            _bubbleText.style.fontSize = 13;
            _bubbleText.style.unityTextAlign = TextAnchor.MiddleCenter;
            box.Add(_bubbleText);
            _bubble.Add(box);
            var tail = _tail = new VisualElement { pickingMode = PickingMode.Ignore };
            tail.style.width = 8; tail.style.height = 8;
            tail.style.marginTop = -5;
            tail.style.backgroundColor = new Color(0f, 0f, 0f, 0.78f);
            tail.style.borderRightWidth = tail.style.borderBottomWidth = 1;
            tail.style.borderRightColor = tail.style.borderBottomColor = edge;
            tail.style.rotate = new Rotate(45f);
            _bubble.Add(tail);
            _root.Add(_bubble);
        }

        /// <summary>서버 바닥 상자 생김 (groundY = 바닥 높이)</summary>
        public void DropSpawn(GhostX.Shared.Net.DropInfo d, float groundY) => _boxes?.Spawn(d, groundY);

        /// <summary>서버 바닥 상자 없어짐 — mine = 내가 주움</summary>
        public void DropDespawn(long dropId, bool mine) => _boxes?.Despawn(dropId, mine);

        /// <summary>획득 안내 글자색 (원작 요괴병기 말풍선 초록) — 화면 가운데 일시 알림 (TownHud.Toast, 피드백 #45 2026-12-01)</summary>
        public static Color GainColor => SayColor;

        /// <summary>
        /// 상자를 주워 가방에 들어감 (서버 InventoryDelta(Pickup)) — 여기선 효과음만.
        /// 획득 안내는 사용자 지정(2026-11-28)으로 한 곳만: 원작 시스템 메시지 s_01982 "○○ 아이템을 획득하였습니다." 를
        /// 초록 글자 한 줄로 — TownController 가 TownHud.Toast 로 띄움 (피드백 #45 2026-12-01: 콤보 밑 → 관리자 알림 모양 화면 가운데, 작은 글자 · 1.5초).
        /// (원작의 위 가운데 줄 + 요괴병기 말풍선 "○○ 획득!!" 두 곳에 같은 뜻이 겹쳐 뜨던 것을 하나로. 일괄 줍기 때 말풍선이 겹쳐 안 읽히던 문제도)
        /// </summary>
        public void ItemGained() => GhostX.Client.Audio.GxAudio.Play("ui_item_01");

        /// <summary>획득 실패 (가방 가득 등) — 원작 s_01983 "아이템 획득 실패!" 빨강(0xffff0000) + list_armsay 10005 "가방에 공간이 없군요."</summary>
        public void ItemFailed(bool bagFull, bool hasWeapon)
        {
            AddSys("아이템 획득 실패!", Color.red);
            if (bagFull && hasWeapon) Say("가방에 공간이 없군요.");
        }

        /// <summary>원작 시스템 메시지 한 줄 (같은 sysmsg 칸) — 예: 연성 창 "요혼 충전 성공"(노랑, s_02055)</summary>
        public void System(string text, Color color) => AddSys(Escape(text), color);

        /// <summary>원작 [blue] 숫자가 들어가는 시스템 메시지 — 예: s_01394 "요괴병기 레벨이 [blue]%d[/blue]이(가) 되었습니다." (16-요괴병기_경험치_레벨.md)</summary>
        public void SystemWithBlue(string before, string blue, string after, Color color) =>
            AddSys($"{Escape(before)}<color=#{ColorUtility.ToHtmlStringRGB(ItemNameColor)}>{Escape(blue)}</color>{Escape(after)}", color);

        /// <summary>요괴병기 말풍선 (list_armsay 문장) — 예: 레벨업 40018 "레벨~ 업!!!"</summary>
        public void ArmSay(string text) => Say(text);

        void AddSys(string rich, Color color)
        {
            var l = new Label(rich) { pickingMode = PickingMode.Ignore, enableRichText = true };
            l.style.fontSize = 12;
            l.style.height = 14;
            l.style.color = color;
            l.style.unityTextAlign = TextAnchor.MiddleLeft;
            l.style.unityTextOutlineColor = Color.black;
            l.style.unityTextOutlineWidth = 1f;
            _sys.Add(l);
            _lines.Add((l, Time.time + SysLineSeconds));
            while (_lines.Count > SysLines) { _lines[0].L.RemoveFromHierarchy(); _lines.RemoveAt(0); }
        }

        void Say(string text)
        {
            _bubbleText.text = text;
            _bubble.style.display = DisplayStyle.Flex;
            _bubbleUntil = Time.time + BubbleSeconds;
        }

        /// <summary>
        /// 매 프레임: 줄 만료, 요괴병기 말풍선 자리.
        /// 사용자 지정(2026-11-28): 원작처럼 머리 위에 두면 내 이름표(이름 · 레벨 · HP 막대)와 겹쳐 둘 다 안 보임 →
        /// 이름표 <b>왼쪽</b>에 세로 가운데 맞춤(오른쪽엔 체력 숫자가 뜸), 왼쪽에 자리가 없으면 오른쪽. 꼬리는 숨김.
        /// plate = TownHud.TagRect(나) (패널 좌표, 없으면 Rect.zero → 예전처럼 머리 위)
        /// </summary>
        public void Tick(Camera cam, Transform head, float headHeight, Rect plate)
        {
            _boxes?.Tick(head);
            for (int i = _lines.Count - 1; i >= 0; i--)
                if (Time.time >= _lines[i].Until) { _lines[i].L.RemoveFromHierarchy(); _lines.RemoveAt(i); }

            if (_bubble.style.display == DisplayStyle.None) return;
            if (Time.time >= _bubbleUntil || cam == null || head == null || _root.panel == null)
            {
                _bubble.style.display = DisplayStyle.None;
                return;
            }
            var w = _bubble.resolvedStyle.width; var h = _bubble.resolvedStyle.height;
            if (float.IsNaN(w)) w = 0f;
            if (float.IsNaN(h)) h = 0f;
            if (plate.width > 0f)
            {
                // 이름표 옆 (패널 좌표 → 이 레이어 좌표)
                _tail.style.display = DisplayStyle.None;
                _bubble.style.visibility = Visibility.Visible;
                var tl = _root.WorldToLocal(new Vector2(plate.xMin, plate.yMin));
                var br = _root.WorldToLocal(new Vector2(plate.xMax, plate.yMax));
                float x = tl.x - SideGapPx - w;
                if (x < 4f) x = br.x + SideGapPx;   // 왼쪽 화면 끝에 걸리면 오른쪽
                _bubble.style.left = x;
                _bubble.style.top = (tl.y + br.y) * 0.5f - h * 0.5f;
                return;
            }
            _tail.style.display = DisplayStyle.Flex;
            var world = head.position + Vector3.up * headHeight;
            if (Vector3.Dot(cam.transform.forward, world - cam.transform.position) <= 0f) { _bubble.style.visibility = Visibility.Hidden; return; }
            _bubble.style.visibility = Visibility.Visible;
            var p = RuntimePanelUtils.CameraTransformWorldToPanel(_root.panel, world, cam);
            _bubble.style.left = p.x - w * 0.5f;
            _bubble.style.top = p.y - h;
        }

        static string Escape(string s) => string.IsNullOrEmpty(s) ? s : $"<noparse>{s}</noparse>";
    }
}
