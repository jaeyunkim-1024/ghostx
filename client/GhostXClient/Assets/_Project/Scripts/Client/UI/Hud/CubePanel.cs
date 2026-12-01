using System;
using System.Collections.Generic;
using System.Linq;
using GhostX.Client.Audio;
using GhostX.Client.View;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 요괴병기 연성 창 (원작 petMake.xml, ID_PARTITION_PETMAKE 8600, 1024×768 전체 화면). 근거 01.Rebuild/03.원작_동작_분석/14-큐브_요혼.md
    /// 동작·문구·소리·시간 = 원작 (중국판 exe 0x78f000~0x791aa1), 그림 = 원작 xml 배치 + 도현체(루트 상속), 창 안 인벤토리 칸은 요혼 목록으로 바꿈.
    /// - 후보 5칸(RDYPIC·GX코드·이름) = 큐브 arms. 빈 칸(0)은 비워 둠 (EMPTYPIC 은 자물쇠 그림 — 원작이 숨김, 피드백 N1).
    /// - 요혼 관(TUBE) 세로 막대: PRO_SOUL = 현재 충전, PRO_SOULVIEW = 고른 요혼을 넣으면 될 양(미리보기), 글 "%d / %d" (exe 0x7908b9).
    ///   가득이면 FULLEFFECT1·2. 충전 연출: 막대가 차오르고 다 차면 ui_eft_14 (exe 0x7909f3).
    /// - [충전]: 요혼을 안 골랐으면 메시지 상자 s_00510, 1개 양 > 남은 양이면 s_00509 (exe 0x790130·0x7904e5), 아니면 서버로.
    /// - [요괴병기연성]: 가득일 때만. 2초 어두워짐 → 3초 ui_eft_15_loop → 판정 3번(9.4·16.4·23.4초 ui_eft_15_stop, 마지막 ui_gx_2) →
    ///   24.5초 결과 ui_gx_1 + 메시지 상자 s_00508 (exe 0x790b7b~0x791426 시각). 판정마다 후보를 X 로 지우는 방식은 추정.
    /// - 요혼 목록: 클릭 = 고르기(원작 "인벤토리에서 사용할 요혼을 먼저 선택"), 오른쪽 클릭 = 순도 낮추기(원작 요혼 설명).
    /// 원작 [변환](TRANSFORMATION) 단추는 기능을 확인하지 못해 숨김.
    /// </summary>
    public sealed class CubePanel
    {
        const string Xml = "petmake.xml";
        const string Back = "ID_PETMAKE_BTN_BACK", Make = "ID_PETMAKE_BTN_MAKE", Recharge = "ID_PETMAKE_BTN_RECHARGE";
        const string ProSoul = "ID_PETMAKE_PRO_SOUL", ProView = "ID_PETMAKE_PRO_SOULVIEW", TxtSoul = "ID_PETMAKE_TXT_SOUL";
        const string Full1 = "ID_PETMAKE_SPR_FULLEFFECT1", Full2 = "ID_PETMAKE_SPR_FULLEFFECT2", CubeSpr = "ID_PETMAKE_SPR_CUBE", PetPic = "ID_PETMAKE_SPR_PETPIC";

        // 원작 문구 (얼티 텍스트 모음 한국어 열)
        const string MsgNoSoul = "인벤토리에서 사용할 요혼을 \n 먼저 선택(클릭)하신후 \n 충전버튼을 눌러주세요. \n \n ps. 요혼은 먼저 구입하셔야 합니다.";   // s_00510
        const string MsgTooPure = "요혼 농도를 낮춰주세요.\n 마우스 오른 클릭을 하세요.";   // s_00509
        const string MsgMade = "연성에 성공하였습니다.\n 관리창에서 확인해주십시오";   // s_00508

        // 원작 연성 연출 시각 (초, 단계 2 시작부터 — exe 0x790d39~0x791426). 단계 1 = 2초 (0x790b7b)
        const float FadeSec = 2f, LoopStart = 3f, LoopLen = 1.071f, ResultAt = 24.5f;
        static readonly float[] RoundStart = { 7f, 14f, 21f };
        static readonly float[] RoundStop = { 9.4f, 16.4f, 23.4f };
        // 충전 막대 차오르는 시간 (원작 0x7ef970 애니 길이 미확인 — 추정)
        const float ChargeAnimSec = 0.6f;

        static readonly string[] Hidden =
        {
            "ID_PETMAKE_SPR_NAMEBLACK", "ID_PETMAKE_SPR_BLACK", "ID_PETMAKE_SPR_WHITE", "ID_PETMAKE_SPR_EMPTY", "ID_PETMAKE_SPR_TIP",
            "ID_PETMAKE_SPR_INVENBG1", "ID_PETMAKE_SPR_INVENBG2", "ID_PETMAKE_SPR_INVENBG3", "ID_PETMAKE_SPR_INVENBG4", "ID_PETMAKE_SPR_INVENBG5",
            "ID_PETMAKE_SPR_MSCLK", "ID_PETMAKE_SPR_MSOVER", "ID_PETMAKE_SPR_LOCKINVEN1", "ID_PETMAKE_SPR_LOCKINVEN2",
            // 후보 칸 자물쇠 그림 EMPTYPIC(yogeBtn 330,70) — 원작은 창을 열 때 숨기고 다시 켜지 않음 (중국판 exe 0x790612~0x790618, 피드백 N1)
            "ID_PETMAKE_SPR_EMPTYPIC1", "ID_PETMAKE_SPR_EMPTYPIC2", "ID_PETMAKE_SPR_EMPTYPIC3", "ID_PETMAKE_SPR_EMPTYPIC4", "ID_PETMAKE_SPR_EMPTYPIC5",
            "ID_PETMAKE_BTN_TRANSFORMATION", "ID_PETMAKE_SPR_SKILLWND",
            "ID_PETMAKE_TXT_RSLTLV", "ID_PETMAKE_TXT_RSLTDEF", "ID_PETMAKE_TXT_RSLTMAGICDEF", "ID_PETMAKE_TXT_RSLTMAGICATK",
            "ID_PETMAKE_TXT_RDYLV1", "ID_PETMAKE_TXT_RDYLV2", "ID_PETMAKE_TXT_RDYLV3", "ID_PETMAKE_TXT_RDYLV4", "ID_PETMAKE_TXT_RDYLV5",
            "ID_PETMAKE_SPR_RSLTSKILL1", "ID_PETMAKE_SPR_RSLTSKILL2", "ID_PETMAKE_SPR_RSLTSKILL3", "ID_PETMAKE_SPR_RSLTSKILL4",
            "ID_PETMAKE_SPR_RSLTSKILL5", "ID_PETMAKE_SPR_RSLTSKILL6", "ID_PETMAKE_SPR_RSLTSKILL7", "ID_PETMAKE_SPR_RSLTSKILL8",
        };

        readonly VisualElement _root, _layer, _dim, _list, _msgLayer;
        readonly OriginalPanel _p, _msg;
        readonly OriginalPanel _menu;
        readonly List<VisualElement> _highlights = new List<VisualElement>();
        readonly Dictionary<string, (float Top, float Height)> _vbars = new Dictionary<string, (float, float)>();

        Func<SessionStateView> _state;
        long _cubeUid, _soulUid;
        int _cubeItemId;
        CubeDef _def;
        List<int> _cands = new List<int>();

        // 충전 연출
        float _shownSoul, _animFrom, _animTo, _animT = -1f;
        // 연성 연출
        enum Phase { Idle, WaitServer, Fade, Spin, Result }
        Phase _phase;
        float _t, _nextLoop;
        int _weapon, _highlight, _round;
        readonly HashSet<int> _out = new HashSet<int>();
        readonly int[][] _dice = new int[5][];

        public Action<long, long> OnCharge;
        public Action<long> OnMake;
        public Action<long> OnConvert;
        public Action<string, Color> OnSystem;
        /// <summary>요괴병기 메뉴의 다른 탭 (0 생성 · 2 합성 · 3 관리) — ArmMenuPanel 이 엶</summary>
        public Action<int> OnTab;

        /// <summary>가방 보기 (TownController 의 세션 상태를 그대로 읽음)</summary>
        public sealed class SessionStateView
        {
            public Func<long, ItemSlotInfo> Item;
            public Func<IEnumerable<ItemSlotInfo>> Bag;
        }

        public bool Visible => _layer.style.display == DisplayStyle.Flex;
        public bool Busy => _phase == Phase.WaitServer || _phase == Phase.Fade || _phase == Phase.Spin;

        // ------------------------------------------------------------------ UI 3D 무대 (후보 요괴병기 5종 · 결과 요괴병기)
        // **사용자 개선 결정 (2026-11-26, 원작과 다름)**: 원작 마스코트 3마리(xp00000 UI_ROULETTE·YES·STAND·NO, exe 0x790d19~) 대신
        // 실제 후보 요괴병기 본체 5종을 3D 로 후보 칸 위에 세움. 동작 XA_STAND / XA_ROULETTE(철자 XA_ROULLETTE 도) / XA_YES / XA_UMM / XA_NO.
        // 판정값 → 동작: 예 = XA_YES, 보통 = XA_UMM, 아니오 = XA_NO (원작 마스코트 UI_YES·UI_STAND·UI_NO 의 대응). 아이콘·소리·시간은 원작 그대로.
        // 모델 = 에셋 표(ArmAssets: 리메이크 ID → 출처 → 원작 ID)의 xp → 무기 카탈로그, 텍스처 = 03.업스케일 (무기 모델 반입이 카탈로그에 짝으로 넣음), 룩뎁 툰·외곽선.
        /// <summary>후보 무대 = 후보 칸 줄 (원작 후보 칸 EMPTYPIC 120~857 · RDYPIC 131~842, y 125~202 위) — 칸마다 176px 폭</summary>
        static readonly RectInt CandRect = new RectInt(71, 60, 880, 150);
        static readonly float[] CandCenterX = { 159f, 322f, 486f, 651f, 814f };   // 원작 RDYPIC1~5 가운데 x
        UiStage _candStage, _petStage;
        readonly GameObject[] _candPets = new GameObject[5];
        readonly float[] _candBackAt = new float[5];
        readonly bool[] _candBackSpin = new bool[5];
        GameObject _resultPet;
        readonly Shader _toon;
        readonly GhostX.Client.View.ModelCatalog _weapons;
        static readonly HashSet<string> s_borrowWarned = new HashSet<string>();

        void BuildStages()
        {
            _candStage = new UiStage("연성 후보", new Vector2(CandRect.width, CandRect.height), _toon, 1.6f);
            var ce = new VisualElement { name = "cube-candidates-3d", pickingMode = PickingMode.Ignore };
            ce.style.position = Position.Absolute;
            ce.style.left = CandRect.x; ce.style.top = CandRect.y; ce.style.width = CandRect.width; ce.style.height = CandRect.height;
            _p.Root.Add(ce);
            _candStage.Bind(ce);
            // 결과 칸 = 원작 SPR_PETPIC 자리 (87,421 ~ 256,559, WINDOW 틀 안)
            var pic = _p.Get(PetPic);
            _petStage = new UiStage("연성 결과", new Vector2(169, 138), _toon, 1.6f);
            if (pic != null) _petStage.Bind(pic);
            else Debug.LogError("[GhostX] 연성 창 결과 칸(ID_PETMAKE_SPR_PETPIC) 없음");
            StagesActive(false);
        }

        void StagesActive(bool on)
        {
            if (_candStage != null) _candStage.Active = on;
            if (_petStage != null) _petStage.Active = on;
        }

        /// <summary>요괴병기 본체 3D 하나 (에셋 표 경유 + 업스케일 텍스처). 없으면 Error 후 null</summary>
        GameObject SpawnPet(UiStage stage, int weapon, float x01, float height, float maxWidth, float baseY)
        {
            var key = GhostX.Client.View.WeaponLook.PetModel(weapon);
            var prefab = _weapons != null && key != null ? _weapons.Find(key) : null;
            if (prefab == null) { Debug.LogError($"[GhostX] 연성 창 요괴병기 {weapon} 본체 모델({key}) 이 무기 카탈로그에 없음 → 메뉴 GhostX/Client/무기 모델 반입"); return null; }
            // 업스케일 텍스처는 stage.Add → CharacterView.ToToon 이 무기 카탈로그의 짝(ModelCatalog.HiRes)으로 끼움 (없으면 거기서 Error)
            return stage.Add(prefab, x01, height, 180f, baseY, maxWidth);
        }

        /// <summary>
        /// 본체 클립 재생 (끝이 suffix — XA_ROULETTE 는 철자 XA_ROULLETTE 도). 그 모델에 없으면 같은 계열 다른 요괴병기 본체의 클립을 빌려 붙임
        /// (01.요괴병기 08-애니_없는_모델_처리 의 빌림 방식 — 사신의 입맞춤·영마 ROULETTE, 자전 STAND, 플루토 YES 없음). 빌린 사실은 한글 Warning 1회
        /// </summary>
        float PlayPet(GameObject go, int weapon, string suffix, WrapMode wrap)
        {
            if (go == null) return 0f;
            var a = go.GetComponentInChildren<Animation>(true);
            if (a == null) { Debug.LogError($"[GhostX] 연성 창 요괴병기 {weapon} 본체에 애니메이션이 없음"); return 0f; }
            var names = suffix == "XA_ROULETTE" ? new[] { "XA_ROULETTE", "XA_ROULLETTE" } : new[] { suffix };
            var st = FindState(a, names);
            if (st == null)
            {
                var clip = BorrowClip(weapon, names, out var donor);
                if (clip != null)
                {
                    a.AddClip(clip, clip.name);
                    st = a[clip.name];
                    if (s_borrowWarned.Add(weapon + suffix))
                        Debug.LogWarning($"[GhostX] 요괴병기 {ClientData.WeaponName(weapon)}({weapon}) 본체에 {suffix} 동작이 없어 같은 계열 {ClientData.WeaponName(donor)}({donor}) 의 동작을 빌림");
                }
            }
            if (st == null) { Debug.LogError($"[GhostX] 연성 창 요괴병기 {weapon} 본체에 {suffix} 동작이 없고 같은 계열에서도 못 빌림"); return 0f; }
            st.wrapMode = wrap;
            a.Stop();
            st.time = 0f;
            a.Play(st.name);
            return st.length;
        }

        static AnimationState FindState(Animation a, string[] names)
        {
            foreach (AnimationState s in a)
                foreach (var n in names)
                    if (s.name.EndsWith(n, StringComparison.OrdinalIgnoreCase)) return s;
            return null;
        }

        AnimationClip BorrowClip(int weapon, string[] names, out int donor)
        {
            donor = 0;
            if (_weapons == null || !ClientData.Data.Items.TryGetValue(weapon, out var w)) return null;
            foreach (var it in ClientData.Data.Items.Values.Where(i => i.Type == ItemType.Weapon && i.Family == w.Family && i.Id != weapon).OrderBy(i => Math.Abs(i.Id - weapon)))
            {
                var key = GhostX.Client.View.WeaponLook.PetModel(it.Id);
                var p = key != null ? _weapons.Find(key) : null;
                if (p == null || p.GetComponentInChildren<Animation>(true) == null) continue;
                // 프리팹 에셋에서는 AnimationState 를 못 읽을 수 있어 잠깐 꺼진 채로 만들어 클립을 찾음
                var tmp = UnityEngine.Object.Instantiate(p);
                tmp.SetActive(false);
                AnimationClip found = null;
                var a = tmp.GetComponentInChildren<Animation>(true);
                foreach (AnimationState s in a)
                {
                    foreach (var n in names)
                        if (s.name.EndsWith(n, StringComparison.OrdinalIgnoreCase) && s.clip != null) { found = s.clip; break; }
                    if (found != null) break;
                }
                UnityEngine.Object.Destroy(tmp);
                if (found != null) { donor = it.Id; return found; }
            }
            return null;
        }

        /// <summary>후보 5종 본체를 후보 칸 위에 세움 (XA_STAND 반복). 큐브를 바꿀 때마다 다시</summary>
        void BuildCandidatePets()
        {
            for (int i = 0; i < 5; i++)
            {
                if (_candPets[i] != null) { _candStage?.Remove(_candPets[i]); _candPets[i] = null; }
                _candBackAt[i] = -1f;
                int w = i < _cands.Count ? _cands[i] : 0;
                if (w == 0 || _candStage == null) continue;
                float x01 = (CandCenterX[i] - CandRect.x) / CandRect.width;
                // 정사영 세로 1.6m = 150px → 칸 폭 150px ≈ 1.6m. 높이 1.15m · 폭 1.4m 안으로 (거대 보스형도 칸 안)
                _candPets[i] = SpawnPet(_candStage, w, x01, 1.15f, 1.4f, 0.1f);
                PlayPet(_candPets[i], w, "XA_STAND", WrapMode.Loop);
            }
            // 3D 본체가 서면 초상 그림은 숨김 (모델이 없을 때만 원작 초상 — 그때는 위에서 Error 를 남김)
            for (int i = 0; i < 5; i++)
            {
                int w = i < _cands.Count ? _cands[i] : 0;
                _p.Show($"ID_PETMAKE_SPR_RDYPIC{i + 1}", w != 0 && _candPets[i] == null);
            }
        }

        void ClearResultPet()
        {
            if (_resultPet != null) { _petStage?.Remove(_resultPet); _resultPet = null; }
        }

        /// <summary>결과 요괴병기 3D (본체 xp — 에셋 표 ArmAssets 경유, 무기 카탈로그) XA_YES → XA_STAND + 원작 이펙트 eff_comp_02</summary>
        void ShowResultPet(int weapon)
        {
            ClearResultPet();
            if (_petStage == null) return;
            _resultPet = SpawnPet(_petStage, weapon, 0.5f, 1.2f, 1.6f, 0.15f);
            if (_resultPet == null) return;
            float len = PlayPet(_resultPet, weapon, "XA_YES", WrapMode.Once);
            _petYesUntil = Time.time + len;
            _petStage.PlayFx("eff_comp_02", _resultPet, new Vector3(0f, 0.6f, 0f));
        }

        float _petYesUntil = -1f;

        public CubePanel(VisualElement root, Func<SessionStateView> state, Shader toon, GhostX.Client.View.ModelCatalog weaponCatalog)
        {
            _root = root;
            _state = state;
            _toon = toon;
            _weapons = weaponCatalog;
            _layer = new VisualElement { name = "cube-panel", pickingMode = PickingMode.Position };
            _layer.style.position = Position.Absolute;
            _layer.style.left = 0; _layer.style.top = 0; _layer.style.right = 0; _layer.style.bottom = 0;
            _layer.style.display = DisplayStyle.None;
            root.Add(_layer);
            // 원작 SPR_BLACK(1×1 검정을 화면 전체로) 대신 반투명 어둡게 — 그래픽 개선
            _dim = new VisualElement { pickingMode = PickingMode.Ignore };
            _dim.style.position = Position.Absolute;
            _dim.style.left = 0; _dim.style.top = 0; _dim.style.right = 0; _dim.style.bottom = 0;
            _dim.style.backgroundColor = new Color(0.02f, 0.03f, 0.06f, 0.72f);
            _layer.Add(_dim);

            _p = new OriginalPanel(_layer, Xml, Hidden);
            if (!_p.Loaded) { Debug.LogError("[GhostX] 원작 연성 창(petmake.xml) 을 만들지 못함 → python -I tools/ui/import_hud_assets.py 로 반입 후 다시"); return; }
            _p.Root.pickingMode = PickingMode.Position;
            foreach (var id in new[] { ProSoul, ProView }) RememberVBar(id);
            for (int i = 1; i <= 5; i++)
            {
                var pic = _p.Get($"ID_PETMAKE_SPR_RDYPIC{i}");
                var hl = new VisualElement { pickingMode = PickingMode.Ignore };
                hl.style.position = Position.Absolute;
                if (pic != null)
                {
                    hl.style.left = pic.style.left.value.value - 6; hl.style.top = pic.style.top.value.value - 6;
                    hl.style.width = pic.style.width.value.value + 12; hl.style.height = pic.style.height.value.value + 12;
                }
                var c = new Color(0.25f, 0.95f, 0.9f, 1f);   // 사이버펑크 청록 테두리 (원작 RDYBACK 은 그림 없음)
                hl.style.borderTopWidth = hl.style.borderBottomWidth = hl.style.borderLeftWidth = hl.style.borderRightWidth = 3;
                hl.style.borderTopColor = hl.style.borderBottomColor = hl.style.borderLeftColor = hl.style.borderRightColor = c;
                hl.style.borderTopLeftRadius = hl.style.borderTopRightRadius = hl.style.borderBottomLeftRadius = hl.style.borderBottomRightRadius = 6;
                hl.style.display = DisplayStyle.None;
                _p.Root.Add(hl);
                _highlights.Add(hl);
            }

            // 요혼 목록 = 원작 창 안 인벤토리 칸 자리 (563,368 ~ 901,758)
            _list = new VisualElement { name = "cube-souls", pickingMode = PickingMode.Position };
            _list.style.position = Position.Absolute;
            _list.style.left = 563; _list.style.top = 368; _list.style.width = 338; _list.style.height = 390;
            _list.style.backgroundColor = new Color(0.05f, 0.07f, 0.1f, 0.85f);
            _list.style.borderTopWidth = _list.style.borderBottomWidth = _list.style.borderLeftWidth = _list.style.borderRightWidth = 1;
            var edge = new Color(0.25f, 0.6f, 0.65f, 0.8f);
            _list.style.borderTopColor = _list.style.borderBottomColor = _list.style.borderLeftColor = _list.style.borderRightColor = edge;
            _list.style.paddingLeft = _list.style.paddingRight = _list.style.paddingTop = _list.style.paddingBottom = 8;
            _p.Root.Add(_list);
            BuildStages();

            // 요괴병기 메뉴 위 막대 (원작 pet_menu.xml 84000): 생성·연성·합성·관리 탭 — 연성 창은 둘째 탭 (중국판 exe 0x7aa7c0: 탭 1 → 0x4965e0 연성).
            // 다른 탭을 누르면 OnTab(탭 번호 = 단추 − 84003) → 요괴병기 메뉴(ArmMenuPanel)가 그 창을 엶 (2026-11-26 PETMENU). 바탕 BG(petbank_01 늘림)는 반투명 어둡게로 대신
            _menu = new OriginalPanel(_layer, "pet_menu.xml", new[] { "ID_PETMENU_SPR_BG" });
            if (_menu.Loaded)
            {
                var ids = new[] { "ID_PETMENU_BTN_CREATE", "ID_PETMENU_BTN_MAKE", "ID_PETMENU_BTN_COMBINE", "ID_PETMENU_BTN_MANAGE" };
                for (int i = 0; i < ids.Length; i++)
                {
                    int tab = i;
                    if (tab == 1) continue;   // 지금 탭 (연성)
                    _menu.OnClick(ids[i], () => { if (Busy) return; GxAudio.Play("ui_btn_01"); Close(); OnTab?.Invoke(tab); });
                }
                // 지금 탭 = 연성: 원작 탭 단추 누른 그림 (petbank_02 126,454~243,484)
                var mk = _menu.Get("ID_PETMENU_BTN_MAKE");
                if (mk != null)
                {
                    var mark = new VisualElement { pickingMode = PickingMode.Ignore };
                    mark.style.position = Position.Absolute;
                    mark.style.left = mk.style.left; mark.style.top = mk.style.top; mark.style.width = mk.style.width; mark.style.height = mk.style.height;
                    mark.style.backgroundImage = new StyleBackground(HudArt.Crop("petbank_02", 126, 454, 243, 484));
                    mark.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
                    _menu.Root.Add(mark);
                }
            }
            else Debug.LogError("[GhostX] 원작 요괴병기 메뉴 막대(pet_menu.xml) 가 없음 → python -I tools/ui/import_hud_assets.py");

            _p.OnClick(Back, Close);
            _p.OnClick(Make, PressMake);
            _p.OnClick(Recharge, PressCharge);

            // 원작 메시지 상자 (msgbox.xml, 종류 3 = [확인]) — s_00508·00509·00510 은 상자로 뜸 (exe 0x49bed0)
            _msgLayer = new VisualElement { pickingMode = PickingMode.Ignore };
            _msgLayer.style.position = Position.Absolute;
            _msgLayer.style.left = 0; _msgLayer.style.top = 0; _msgLayer.style.right = 0; _msgLayer.style.bottom = 0;
            _layer.Add(_msgLayer);
            _msg = new OriginalPanel(_msgLayer, "msgbox.xml");
            _msg.Root.style.display = DisplayStyle.None;
            if (_msg.Loaded)
            {
                _msg.SetText("ID_MSGBOX_TXT_TITLE", "확인");
                foreach (var b in new[] { "ID_MSGBOX_BTN_YES", "ID_MSGBOX_BTN_NO", "ID_MSGBOX_BTN_CANCEL" }) _msg.Show(b, false);
                var m = _msg.Get<Label>("ID_MSGBOX_TXT_MSG");
                if (m != null) { m.style.whiteSpace = WhiteSpace.Normal; m.style.unityTextAlign = TextAnchor.UpperLeft; }
                _msg.OnClick("ID_MSGBOX_BTN_OK", () => { _msg.Root.style.display = DisplayStyle.None; _msgLayer.pickingMode = PickingMode.Ignore; });
            }
            else Debug.LogError("[GhostX] 원작 메시지 상자(msgbox.xml) 가 없어 연성 창 안내를 못 띄움");

            root.RegisterCallback<GeometryChangedEvent>(_ => Relayout());
            Relayout();
        }

        void Relayout()
        {
            float w = _root.layout.width, h = _root.layout.height;
            if (float.IsNaN(w) || w <= 0 || h <= 0) return;
            // 원작은 1024×768 전체 화면 창 → 화면 높이에 맞춰 키우고 가운데 정렬 (원작 해상도 기준 배치 그대로)
            float s = Mathf.Min(h / 768f, w / 1024f);
            _p.OverridePt(new Vector2((w / s - 1024f) * 0.5f, (h / s - 768f) * 0.5f));
            _p.Layout(w, h, s);
            if (_menu != null && _menu.Loaded) { _menu.OverridePt(new Vector2((w / s - 1024f) * 0.5f, (h / s - 768f) * 0.5f)); _menu.Layout(w, h, s); }
            if (_msg.Loaded) _msg.Layout(w, h, Mathf.Clamp(h / 1080f, 0.6f, 2f));   // 사망 창과 같은 배율
        }

        void RememberVBar(string id)
        {
            var e = _p.Get(id);
            if (e == null) { Debug.LogError($"[GhostX] 연성 창 요소 없음: {id}"); return; }
            _vbars[id] = (e.style.top.value.value, e.style.height.value.value);
        }

        /// <summary>세로 막대 — 아래부터 frac 만큼 (원작 관 모양 TUBE 안 막대, 방향은 추정)</summary>
        void SetVBar(string id, float frac)
        {
            var e = _p.Get(id);
            if (e == null || !_vbars.TryGetValue(id, out var r)) return;
            frac = Mathf.Clamp01(frac);
            float hh = r.Height * frac;
            e.style.top = r.Top + (r.Height - hh);
            e.style.height = hh;
            if (e.childCount > 0) { var img = e[0]; img.style.top = -(r.Height - hh); img.style.height = r.Height; }
        }

        // ------------------------------------------------------------------ 열기·닫기

        public void Open(long cubeUid)
        {
            if (!_p.Loaded) return;
            _layer.style.display = DisplayStyle.Flex;
            _layer.BringToFront();
            _dim.style.opacity = 1f;
            _dim.style.backgroundColor = new Color(0.02f, 0.03f, 0.06f, 0.72f);
            _phase = Phase.Idle;
            StagesActive(true);
            if (cubeUid != 0) SelectCube(cubeUid);
            else ClearCube();
        }

        /// <summary>큐브 칸 비움 (원작: 창 안 인벤토리에서 큐브를 큐브 칸에 놓기 전)</summary>
        void ClearCube()
        {
            _cubeUid = 0; _cubeItemId = 0; _def = null; _soulUid = 0; _cands = new List<int>();
            _p.SetSprite(CubeSpr, null);
            _p.SetSprite(PetPic, null);
            ShowCandidates();
            BuildCandidatePets();   // 후보 본체 3D (사용자 개선 결정)
            ShowResult(0);
            SetVBar(ProSoul, 0f); SetVBar(ProView, 0f);
            _p.SetText(TxtSoul, "");
            _p.Show(Full1, false); _p.Show(Full2, false);
            var make = _p.Get(Make);
            if (make != null) make.style.opacity = 0.45f;
            RefreshSouls();
        }

        /// <summary>큐브를 큐브 칸(CUBECASE)에 놓음 — 원작은 창 안 인벤토리에서 큐브를 놓음, 여기선 목록에서 클릭</summary>
        void SelectCube(long cubeUid)
        {
            var item = _state().Item(cubeUid);
            if (item == null || !ClientData.Data.Cubes.TryGetValue(item.ItemId, out _def))
            {
                Debug.LogError($"[GhostX] 연성 창: 큐브 {cubeUid} 를 가방에서 찾지 못함 (또는 cubes.csv 에 없음)");
                ClearCube();
                return;
            }
            _cubeUid = cubeUid; _cubeItemId = item.ItemId; _soulUid = 0;
            _cands = _def.Arms.ToList();
            ClearResultPet();
            _phase = Phase.Idle; _animT = -1f;
            _shownSoul = item.Soul;
            _out.Clear();
            _p.SetSprite(CubeSpr, CubeAssets.Icon(_cubeItemId));
            _p.SetSprite(PetPic, null);
            ShowCandidates();
            BuildCandidatePets();   // 후보 본체 3D (사용자 개선 결정)
            ShowResult(0);
            RefreshSouls();
            RefreshGauge();
            _dim.style.opacity = 1f;
            _layer.style.display = DisplayStyle.Flex;
            _layer.BringToFront();
        }

        public void Close()
        {
            if (Busy) return;   // 연성 연출 중에는 못 닫음 (원작 단계 1~2 중 단추 처리 없음 — 추정)
            _layer.style.display = DisplayStyle.None;
            _phase = Phase.Idle;
            StagesActive(false);
            ClearResultPet();
        }

        void ShowCandidates()
        {
            for (int i = 0; i < 5; i++)
            {
                int w = i < _cands.Count ? _cands[i] : 0;
                var pic = $"ID_PETMAKE_SPR_RDYPIC{i + 1}";
                _p.Show(pic, w != 0);
                if (w != 0) _p.SetSprite(pic, HudArt.ArmPortrait(w));   // 초상은 에셋 표(ArmAssets)를 거침
                var a = w != 0 ? ArmAssets.Get(w) : null;
                _p.SetText($"ID_PETMAKE_TXT_RDYCODE{i + 1}", a != null ? CodeOf(a.Name) : "");
                _p.SetText($"ID_PETMAKE_TXT_RDYNAME{i + 1}", w != 0 ? ClientData.WeaponName(w) : "");
                for (int k = 1; k <= 3; k++) _p.Show($"ID_PETMAKE_SPR_DICE{i + 1}{k}", false);
                _highlights[i].style.display = DisplayStyle.None;
            }
        }

        /// <summary>"GX-103W 섬뢰(閃雷)" → "GX-103W" (원작 list_arm code 앞부분)</summary>
        static string CodeOf(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            int sp = name.IndexOf(' ');
            return sp > 0 && name.StartsWith("GX", StringComparison.Ordinal) ? name.Substring(0, sp) : "";
        }

        void ShowResult(int weapon)
        {
            _p.SetText("ID_PETMAKE_TXT_RSLTCODE", weapon != 0 ? CodeOf(ArmAssets.Get(weapon)?.Name) : "");
            _p.SetText("ID_PETMAKE_TXT_RSLTNAME", weapon != 0 ? ClientData.WeaponName(weapon) : "");
            ClientData.Data.Items.TryGetValue(weapon, out var it);
            _p.SetText("ID_PETMAKE_TXT_RSLTATTR", it != null ? ClientData.FamilyName(it.Family) : "");
            _p.SetText("ID_PETMAKE_TXT_RSLTATK", it != null ? it.Atk.ToString() : "");
            _p.SetSprite(PetPic, null);   // 원작 결과 칸 = 3D 요괴병기 (ShowResultPet, UI 3D 무대) — 초상 그림 아님
            if (weapon == 0) ClearResultPet();
        }

        int CurrentSoul => _state().Item(_cubeUid)?.Soul ?? (int)_shownSoul;

        void RefreshGauge()
        {
            if (_def == null) return;
            float max = Mathf.Max(1, _def.SoulMax);
            int cur = Mathf.RoundToInt(_shownSoul);
            SetVBar(ProSoul, cur / max);
            // 미리보기: 고른 요혼을 넣으면 될 양
            float view = cur;
            var s = _soulUid != 0 ? _state().Item(_soulUid) : null;
            if (s != null && ClientData.Data.Souls.TryGetValue(s.ItemId, out var sd) &&
                CubeRules.Charge(_def.SoulMax, CurrentSoul, sd.Units, s.Count, out var n) == CubeRules.ChargeCheck.Ok)
                view = CurrentSoul + n * sd.Units;
            SetVBar(ProView, view / max);
            _p.SetText(TxtSoul, $"{cur} / {_def.SoulMax}");   // 원작 "%d / %d" (exe 0x7908b9)
            bool full = cur >= _def.SoulMax;
            _p.Show(Full1, full);
            _p.Show(Full2, full);
            var make = _p.Get(Make);
            if (make != null) make.style.opacity = full && _phase == Phase.Idle ? 1f : 0.45f;
        }

        void RefreshSouls()
        {
            _list.Clear();
            // 원작 창 안 인벤토리 = 가방 그대로 (큐브는 큐브 칸에 놓고, 요혼은 클릭해 고름). 여기선 연성에 쓰는 큐브·요혼만 줄로
            var cubes = _state().Bag().Where(i => ClientData.Data.Cubes.ContainsKey(i.ItemId)).OrderBy(i => i.Slot).ToList();
            var souls = _state().Bag().Where(i => ClientData.Data.Souls.ContainsKey(i.ItemId))
                .OrderByDescending(i => ClientData.Data.Souls[i.ItemId].Units).ThenBy(i => i.Slot).ToList();
            if (_soulUid != 0 && souls.All(x => x.ItemUid != _soulUid)) _soulUid = 0;
            foreach (var s in cubes.Concat(souls))
            {
                var uid = s.ItemUid;
                bool isCube = ClientData.Data.Cubes.TryGetValue(s.ItemId, out var cdef);
                var row = new VisualElement { pickingMode = PickingMode.Position };
                row.style.flexDirection = FlexDirection.Row;
                row.style.alignItems = Align.Center;
                row.style.height = 52; row.style.marginBottom = 4;
                row.style.paddingLeft = 4;
                bool sel = isCube ? uid == _cubeUid : uid == _soulUid;
                row.style.backgroundColor = sel ? new Color(0.1f, 0.45f, 0.5f, 0.55f) : new Color(1f, 1f, 1f, 0.04f);
                row.style.borderTopLeftRadius = row.style.borderTopRightRadius = row.style.borderBottomLeftRadius = row.style.borderBottomRightRadius = 4;
                var icon = new VisualElement { pickingMode = PickingMode.Ignore };
                icon.style.width = 46; icon.style.height = 46;
                var sp = CubeAssets.Icon(s.ItemId);
                if (sp != null) { icon.style.backgroundImage = new StyleBackground(sp); icon.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100)); }
                row.Add(icon);
                ClientData.Data.Items.TryGetValue(s.ItemId, out var def);
                // 큐브 줄 = 원작 큐브 설명 "충전: %d/%d" (s_00762), 요혼 줄 = 개수
                var name = new Label(isCube ? $"{def?.Name}  충전: {s.Soul}/{cdef.SoulMax}" : $"{def?.Name ?? s.ItemId.ToString()}  ×{s.Count}") { pickingMode = PickingMode.Ignore };
                name.style.fontSize = 16; name.style.marginLeft = 8;
                name.style.color = sel ? new Color(0.6f, 1f, 0.95f) : Color.white;
                row.Add(name);
                row.RegisterCallback<PointerDownEvent>(e =>
                {
                    e.StopPropagation();
                    if (Busy) return;
                    if (isCube) { if (e.button == 0) { GxAudio.Play("ui_btn_01"); _phase = Phase.Idle; SelectCube(uid); } return; }
                    if (e.button == 1) { OnConvert?.Invoke(uid); return; }   // 원작: 오른쪽 클릭 = 순도 조절
                    if (e.button == 0) { _soulUid = uid; GxAudio.Play("ui_btn_01"); RefreshSouls(); RefreshGauge(); }
                });
                _list.Add(row);
            }
        }

        void Message(string text)
        {
            if (!_msg.Loaded) { OnSystem?.Invoke(text.Replace("\n", " "), Color.white); return; }
            _msg.SetText("ID_MSGBOX_TXT_MSG", text);
            _msg.Show("ID_MSGBOX_BTN_OK", true);
            _msgLayer.pickingMode = PickingMode.Position;
            _msg.Root.style.display = DisplayStyle.Flex;
            _msgLayer.BringToFront();
        }

        // ------------------------------------------------------------------ 단추

        void PressCharge()
        {
            if (Busy || _def == null) return;
            var s = _soulUid != 0 ? _state().Item(_soulUid) : null;
            if (s == null || !ClientData.Data.Souls.TryGetValue(s.ItemId, out var sd)) { Message(MsgNoSoul); return; }
            var check = CubeRules.Charge(_def.SoulMax, CurrentSoul, sd.Units, s.Count, out _);
            if (check == CubeRules.ChargeCheck.Full) return;   // 원작 0x790130: 남은 양 0 이면 아무 일 없음
            if (check == CubeRules.ChargeCheck.TooPure) { Message(MsgTooPure); return; }
            OnCharge?.Invoke(_cubeUid, _soulUid);
        }

        void PressMake()
        {
            if (Busy || _def == null || _phase == Phase.Result) return;
            if (CurrentSoul < _def.SoulMax) return;   // 가득일 때만 (단추 흐림)
            _phase = Phase.WaitServer;
            OnMake?.Invoke(_cubeUid);
        }

        // ------------------------------------------------------------------ 서버 결과

        /// <summary>가방이 바뀜 (요혼 개수·큐브 충전량)</summary>
        public void InventoryChanged()
        {
            if (!Visible) return;
            RefreshSouls();
            if (_animT < 0f && _phase == Phase.Idle) { _shownSoul = CurrentSoul; RefreshGauge(); }
        }

        public void OnResult(S2C_CubeResult r)
        {
            if (r.Action == CubeAction.Convert)
            {
                if (!Visible) return;   // 창 밖(가방)에서 낮춘 것은 TownController 가 시스템 메시지로
                if (r.Code == CubeResultCode.CannotConvert) Message("요혼농도를 변환할 수 없습니다.");   // s_02048
                else if (r.Code == CubeResultCode.BagFull) Message("인벤토리가 가득 찼습니다.");   // s_02053
                else if (r.Code != CubeResultCode.Ok) OnSystem?.Invoke($"요혼 충전 실패 에러코드는 !! {(int)r.Code}", Color.red);
                return;
            }
            if (!Visible || r.CubeUid != _cubeUid) return;
            if (r.Action == CubeAction.Charge)
            {
                if (r.Code == CubeResultCode.Ok)
                {
                    OnSystem?.Invoke("요혼 충전 성공", new Color(1f, 1f, 0f));   // s_02055, 노랑 0xffffff00 (exe 0x5a63e9)
                    _animFrom = _shownSoul; _animTo = r.Soul; _animT = 0f;
                }
                else if (r.Code == CubeResultCode.TooPure) Message(MsgTooPure);
                else if (r.Code == CubeResultCode.NotSoul) Message(MsgNoSoul);
                else OnSystem?.Invoke($"요혼 충전 실패 에러코드는 !! {(int)r.Code}", Color.red);   // s_02056
                return;
            }
            // Make
            if (r.Code == CubeResultCode.BankFull)
            {
                // 원작 연성 결과 −8 (중국판 exe 0x496760): 결과가 들어갈 요괴병기 창고(관리창)가 가득 — 메시지 상자 s_01604
                _phase = Phase.Idle;
                Message("요괴병기 창고가 가득 차 있습니다.");
                RefreshGauge();
                return;
            }
            if (r.Code != CubeResultCode.Ok)
            {
                _phase = Phase.Idle;
                OnSystem?.Invoke($"요괴병기 생성에 문제가 발생했습니다", Color.red);   // s_01790
                Debug.LogError($"[GhostX] 연성 실패: {CubeText(r.Code)}");
                RefreshGauge();
                return;
            }
            _weapon = r.WeaponItemId;
            PlanRounds();
            _phase = Phase.Fade; _t = 0f;
        }

        static string CubeText(CubeResultCode c)
        {
            switch (c)
            {
                case CubeResultCode.NotFull: return "큐브가 아직 가득 차지 않음";
                case CubeResultCode.NotFound: return "큐브를 가방에서 찾지 못함";
                case CubeResultCode.NotCube: return "큐브가 아님";
                case CubeResultCode.Busy: return "다른 가방 작업 중";
                case CubeResultCode.Dead: return "쓰러진 상태";
                case CubeResultCode.DbError: return "DB 오류";
                case CubeResultCode.NoMenu: return "요괴병기 메뉴 정보(창고 칸) 없음 — 메뉴를 다시 열어 주세요";
                default: return $"코드 {(int)c}";
            }
        }

        /// <summary>
        /// 원작 판정 값 표 (중국판 exe 0x790df7: [창+0x268 + 후보×3 + 판정] = 0 예 / 1 보통 / 2 아니오 → 마스코트 UI_YES·UI_STAND·UI_NO,
        /// 후보마다 아이콘 DICE c1~c3). 원작은 서버가 이 표를 줌(미확인) → 결과 후보 = 세 번 다 '예', 나머지 = 적어도 한 번 '아니오' (추정)
        /// </summary>
        void PlanRounds()
        {
            var rng = new System.Random();
            var winIdx = _cands.IndexOf(_weapon);
            for (int c = 0; c < 5; c++)
            {
                _dice[c] = new int[3];
                if (c == winIdx) continue;   // 예 ×3
                for (int r = 0; r < 3; r++) _dice[c][r] = rng.Next(3);
                if (!_dice[c].Contains(2)) _dice[c][rng.Next(3)] = 2;
            }
            _out.Clear();
            _round = 0;
            _highlight = winIdx;
            _nextLoop = LoopStart;
        }

        // ------------------------------------------------------------------ 매 프레임

        public void Tick(float dt)
        {
            if (!Visible) return;
            var kb = Keyboard.current;
            if (kb != null && kb.escapeKey.wasPressedThisFrame)
            {
                if (_msg.Loaded && _msg.Root.style.display == DisplayStyle.Flex) { _msg.Root.style.display = DisplayStyle.None; _msgLayer.pickingMode = PickingMode.Ignore; }
                else Close();
            }

            // 결과 요괴병기: XA_YES 가 끝나면 XA_STAND 반복 (원작 결과 칸 동작 목록 exe 0x7916ba~ — 순서는 추정)
            if (_resultPet != null && _petYesUntil > 0f && Time.time >= _petYesUntil)
            {
                _petYesUntil = -1f;
                PlayPet(_resultPet, _weapon, "XA_STAND", WrapMode.Loop);
            }

            // 후보 본체: 판정 동작(XA_YES/UMM/NO) 한 번이 끝나면 회전(XA_ROULETTE) 또는 대기(XA_STAND)로
            for (int i = 0; i < 5; i++)
            {
                if (_candPets[i] == null || _candBackAt[i] < 0f || Time.time < _candBackAt[i]) continue;
                _candBackAt[i] = -1f;
                PlayPet(_candPets[i], _cands[i], _candBackSpin[i] ? "XA_ROULETTE" : "XA_STAND", WrapMode.Loop);
            }

            if (_animT >= 0f)
            {
                _animT += dt;
                float f = Mathf.Clamp01(_animT / ChargeAnimSec);
                _shownSoul = Mathf.Lerp(_animFrom, _animTo, f);
                RefreshGauge();
                if (f >= 1f) { _animT = -1f; GxAudio.Play("ui_eft_14"); }   // 충전 다 차오름 (exe 0x7909f3)
            }

            switch (_phase)
            {
                case Phase.Fade:
                    _t += dt;
                    _dim.style.opacity = 1f;
                    _dim.style.backgroundColor = new Color(0.02f, 0.03f, 0.06f, Mathf.Lerp(0.72f, 0.9f, _t / FadeSec));
                    if (_t >= FadeSec) { _phase = Phase.Spin; _t = 0f; }
                    break;
                case Phase.Spin:
                    TickSpin(dt);
                    break;
            }
        }

        void TickSpin(float dt)
        {
            float prev = _t;
            _t += dt;
            // 회전 소리: 3초부터 마지막 판정까지 (1.07초 파일을 이어 붙임)
            if (_t >= _nextLoop && _t < RoundStop[2]) { GxAudio.Play("ui_eft_15_loop"); _nextLoop += LoopLen; }

            // 회전 시작(3초, 원작 0x790d19 시각): 후보 본체 전원 XA_ROULETTE 반복 (사용자 개선 — 원작은 마스코트 UI_ROULETTE)
            if (prev < LoopStart && _t >= LoopStart)
                for (int i = 0; i < 5; i++)
                    if (_candPets[i] != null) { _candBackAt[i] = -1f; PlayPet(_candPets[i], _cands[i], "XA_ROULETTE", WrapMode.Loop); }

            // 판정: 9.4·16.4·23.4초 — ui_eft_15_stop, 후보마다 그 판정 칸 아이콘 (예 = 눈 · 아니오 = X · 보통 = 감은 눈, yogeBtn 438,0 28×28 세 칸 — 그림 대응은 추정)
            if (_round < 3 && _t >= RoundStop[_round])
            {
                GxAudio.Play("ui_eft_15_stop");
                for (int i = 0; i < _cands.Count && i < 5; i++)
                {
                    if (_cands[i] == 0) continue;
                    int v = _dice[i][_round];
                    // 후보 본체 동작: 이미 탈락한 후보는 그대로 대기, 아니면 판정값 → XA_YES / XA_UMM / XA_NO 한 번 뒤
                    // 남은 판정이 있고 탈락 안 했으면 회전으로, 아니면 대기로 (사용자 개선 결정 — 원작은 판정 마스코트 하나가 UI_YES·STAND·NO)
                    if (_candPets[i] != null && !_out.Contains(i))
                    {
                        float len = PlayPet(_candPets[i], _cands[i], v == 0 ? "XA_YES" : v == 2 ? "XA_NO" : "XA_UMM", WrapMode.Once);
                        _candBackAt[i] = Time.time + Mathf.Max(0.1f, len);
                        _candBackSpin[i] = v != 2 && _round < 2;
                    }
                    int frame = v == 0 ? 0 : v == 2 ? 1 : 2;
                    if (v == 2) _out.Add(i);
                    var id = $"ID_PETMAKE_SPR_DICE{i + 1}{_round + 1}";
                    _p.SetSprite(id, HudArt.Crop("yogebtn", 438, frame * 28, 466, frame * 28 + 28));
                    _p.Show(id, true);
                }
                if (_round == 2) GxAudio.Play("ui_gx_2");   // 마지막 판정 (exe 0x79135f)
                _round++;
            }

            if (_t >= ResultAt)
            {
                _phase = Phase.Result;
                GxAudio.Play("ui_gx_1");   // 결과 (exe 0x791426)
                _dim.style.backgroundColor = new Color(0.02f, 0.03f, 0.06f, 0.72f);
                ShowResult(_weapon);
                for (int i = 0; i < 5; i++)
                    if (_candPets[i] != null) { _candBackAt[i] = -1f; PlayPet(_candPets[i], _cands[i], "XA_STAND", WrapMode.Loop); }
                ShowResultPet(_weapon);   // 결과 칸 3D 요괴병기 XA_YES + 이펙트 eff_comp_02 (exe 0x7913c0)
                _p.SetSprite(CubeSpr, null);   // 큐브는 요괴병기가 됨
                _shownSoul = 0;
                SetVBar(ProSoul, 0f); SetVBar(ProView, 0f);
                _p.SetText(TxtSoul, "");
                _p.Show(Full1, false); _p.Show(Full2, false);
                Message(MsgMade);
                _cubeUid = 0;
            }
        }
    }
}
