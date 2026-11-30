using System;
using System.Collections.Generic;
using System.Linq;
using GhostX.Client.View;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 원작 공용 메시지 상자 (msgbox.xml, 종류 3 = [확인] · 예/아니오 = [예][아니오]) — 요괴병기 메뉴 탭들이 같이 씀.
    /// 원작 메뉴 창의 안내는 이 상자로 뜸 (중국판 exe 0x49bed0). 문구는 원작 문자열 그대로.
    /// </summary>
    internal sealed class ArmMsgBox
    {
        readonly VisualElement _layer;
        readonly OriginalPanel _p;
        Action _yes, _ok;

        public bool IsOpen => _p.Loaded && _p.Root.style.display == DisplayStyle.Flex;

        public ArmMsgBox(VisualElement parent)
        {
            _layer = new VisualElement { pickingMode = PickingMode.Ignore };
            _layer.style.position = Position.Absolute;
            _layer.style.left = 0; _layer.style.top = 0; _layer.style.right = 0; _layer.style.bottom = 0;
            parent.Add(_layer);
            _p = new OriginalPanel(_layer, "msgbox.xml");
            _p.Root.style.display = DisplayStyle.None;
            if (!_p.Loaded) { Debug.LogError("[GhostX] 원작 메시지 상자(msgbox.xml) 가 없어 요괴병기 메뉴 안내를 못 띄움 → python -I tools/ui/import_hud_assets.py"); return; }
            _p.SetText("ID_MSGBOX_TXT_TITLE", "확인");
            _p.Show("ID_MSGBOX_BTN_CANCEL", false);
            var m = _p.Get<Label>("ID_MSGBOX_TXT_MSG");
            if (m != null) { m.style.whiteSpace = WhiteSpace.Normal; m.style.unityTextAlign = TextAnchor.UpperLeft; }
            _p.OnClick("ID_MSGBOX_BTN_OK", () => { var a = _ok; Close(); a?.Invoke(); });
            _p.OnClick("ID_MSGBOX_BTN_YES", () => { var a = _yes; Close(); GhostX.Client.Audio.GxAudio.Play("ui_btn_01"); a?.Invoke(); });
            _p.OnClick("ID_MSGBOX_BTN_NO", () => { Close(); GhostX.Client.Audio.GxAudio.Play("ui_btn_01"); });
            parent.RegisterCallback<GeometryChangedEvent>(_ => Layout(parent.layout.width, parent.layout.height));
        }

        /// <summary>ESC = 닫기 (창 밖에서 따로 쓸 때 매 프레임)</summary>
        public void Tick()
        {
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (IsOpen && kb != null && kb.escapeKey.wasPressedThisFrame) Close();
        }

        public void Layout(float w, float h) { if (_p.Loaded && w > 0 && h > 0 && !float.IsNaN(w)) _p.Layout(w, h, Mathf.Clamp(h / 1080f, 0.6f, 2f)); }

        public void Ok(string text, Action then = null)
        {
            if (!_p.Loaded) { Debug.LogError($"[GhostX] 메시지 상자 없음: {text}"); return; }
            _ok = then; _yes = null;
            _p.SetText("ID_MSGBOX_TXT_MSG", text);
            _p.Show("ID_MSGBOX_BTN_OK", true); _p.Show("ID_MSGBOX_BTN_YES", false); _p.Show("ID_MSGBOX_BTN_NO", false);
            Show();
        }

        public void YesNo(string text, Action yes)
        {
            if (!_p.Loaded) { Debug.LogError($"[GhostX] 메시지 상자 없음: {text}"); return; }
            _yes = yes; _ok = null;
            _p.SetText("ID_MSGBOX_TXT_MSG", text);
            _p.Show("ID_MSGBOX_BTN_OK", false); _p.Show("ID_MSGBOX_BTN_YES", true); _p.Show("ID_MSGBOX_BTN_NO", true);
            Show();
        }

        void Show()
        {
            _layer.pickingMode = PickingMode.Position;
            _p.Root.style.display = DisplayStyle.Flex;
            _layer.BringToFront();
        }

        public void Close()
        {
            if (!_p.Loaded) return;
            _p.Root.style.display = DisplayStyle.None;
            _layer.pickingMode = PickingMode.Ignore;
            _yes = null; _ok = null;
        }
    }

    /// <summary>
    /// 요괴병기 본체 3D (UI 3D 무대 — 연성 창과 같은 방식): 에셋 표(ArmAssets: 리메이크 ID → 출처 → 원작 ID)의 xp → 무기 카탈로그,
    /// 03.업스케일 텍스처(무기 모델 반입이 카탈로그에 짝으로 넣음 → ToToon), 룩뎁 GX_Toon·외곽선. 동작이 없는 본체는 같은 계열 다른 요괴병기 클립을 빌림 + 한글 Warning 1회.
    /// </summary>
    internal static class ArmPet
    {
        static readonly HashSet<string> s_borrowWarned = new HashSet<string>();

        public static GameObject Spawn(UiStage stage, ModelCatalog weapons, int weapon, float x01, float height, float maxWidth, float baseY)
        {
            if (stage == null || weapon == 0) return null;
            var key = WeaponLook.PetModel(weapon);
            var prefab = weapons != null && key != null ? weapons.Find(key) : null;
            if (prefab == null) { Debug.LogError($"[GhostX] 요괴병기 메뉴: 요괴병기 {weapon} 본체 모델({key}) 이 무기 카탈로그에 없음 → 메뉴 GhostX/Client/무기 모델 반입"); return null; }
            // 업스케일 텍스처는 stage.Add → CharacterView.ToToon 이 무기 카탈로그의 짝(ModelCatalog.HiRes)으로 끼움 (없으면 거기서 Error)
            return stage.Add(prefab, x01, height, 180f, baseY, maxWidth);
        }

        /// <summary>
        /// 3D 칸(PIC)을 원작 그리는 순서로: 창 그림 다 그린 뒤 3D, 그 위에 WINDOW 테두리만 (중국판 exe — 생성 창 0x7a7b65→0x7a7bc4→0x7a7bd5,
        /// 도감 창 0x7a6f17→0x7a6f3d. 원작은 PIC·WINDOW 를 창 그림에서 숨기고 따로 그림). xml 에서 PIC 가 원형 바탕(petbank_02 불투명 회색 원)보다
        /// 앞 줄인 창(pet_create · pet_view)은 xml 순서대로 쌓으면 바탕이 3D 를 가려 원형 칸이 빈 것처럼 보임 (피드백 17). 39-요괴병기_생성_3D_칸.md
        /// </summary>
        public static void PicUnderWindow(OriginalPanel p, VisualElement pic, string windowId)
        {
            if (p == null || pic == null) return;
            var window = p.Get(windowId);
            if (window != null && window.parent == pic.parent) pic.PlaceBehind(window);
            else Debug.LogError($"[GhostX] {p.Name} 3D 칸 그리는 순서를 못 맞춤 ({windowId} 없음) → 원형 바탕이 요괴병기 3D 를 가림");
        }

        /// <summary>본체 클립(이름 끝 suffix) 재생, 없으면 같은 계열에서 빌림. 길이(초)</summary>
        public static float Play(GameObject go, ModelCatalog weapons, int weapon, string suffix, WrapMode wrap)
        {
            if (go == null) return 0f;
            var a = go.GetComponentInChildren<Animation>(true);
            if (a == null) { Debug.LogError($"[GhostX] 요괴병기 메뉴: 요괴병기 {weapon} 본체에 애니메이션이 없음"); return 0f; }
            AnimationState st = null;
            foreach (AnimationState s in a) if (s.name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) { st = s; break; }
            if (st == null && weapons != null && ClientData.Data.Items.TryGetValue(weapon, out var w))
            {
                foreach (var it in ClientData.Data.Items.Values.Where(i => i.Type == ItemType.Weapon && i.Family == w.Family && i.Id != weapon).OrderBy(i => Math.Abs(i.Id - weapon)))
                {
                    var key = WeaponLook.PetModel(it.Id);
                    var p = key != null ? weapons.Find(key) : null;
                    if (p == null || p.GetComponentInChildren<Animation>(true) == null) continue;
                    var tmp = UnityEngine.Object.Instantiate(p);
                    tmp.SetActive(false);
                    AnimationClip found = null;
                    foreach (AnimationState s in tmp.GetComponentInChildren<Animation>(true))
                        if (s.name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && s.clip != null) { found = s.clip; break; }
                    UnityEngine.Object.Destroy(tmp);
                    if (found == null) continue;
                    a.AddClip(found, found.name);
                    st = a[found.name];
                    if (s_borrowWarned.Add(weapon + suffix))
                        Debug.LogWarning($"[GhostX] 요괴병기 {ClientData.WeaponName(weapon)}({weapon}) 본체에 {suffix} 동작이 없어 같은 계열 {ClientData.WeaponName(it.Id)}({it.Id}) 의 동작을 빌림");
                    break;
                }
            }
            if (st == null) { Debug.LogError($"[GhostX] 요괴병기 메뉴: 요괴병기 {weapon} 본체에 {suffix} 동작이 없고 같은 계열에서도 못 빌림"); return 0f; }
            st.wrapMode = wrap;
            a.Stop();
            st.time = 0f;
            a.Play(st.name);
            return st.length;
        }
    }

    /// <summary>요괴병기 표시 공통 (원작 관리·합성 창 글 칸)</summary>
    internal static class ArmText
    {
        /// <summary>원작 list_arm code 앞부분 "GX-102X" (weapon_levels.csv code)</summary>
        public static string Code(int weapon) =>
            ClientData.Data.WeaponLevels.TryGetValue(weapon, out var w) && !string.IsNullOrEmpty(w.Code) ? w.Code : "";

        /// <summary>원작 타입 "특수계" (list_arm extratype)</summary>
        public static string Kind(int weapon) =>
            ClientData.Data.WeaponLevels.TryGetValue(weapon, out var w) ? w.Kind : "";

        /// <summary>요괴병기 이름 — 지어 준 이름이 있으면 그것 (원작 관리 [이름변경])</summary>
        public static string Name(ItemSlotInfo it) => it == null ? "" : !string.IsNullOrEmpty(it.ArmName) ? it.ArmName : ClientData.WeaponName(it.ItemId);

        public static int Level(ItemSlotInfo it) => it == null ? 0 : WeaponExpRules.LevelOf(ClientData.Data, it.ItemId, it.ArmLevel);

        /// <summary>원작 무기형태 (s_00499~00503: 세검 · 이도 · 도 · 탑승 · 장착)</summary>
        public static string Form(int family) => family switch { 1 => "세검", 2 => "이도", 3 => "도", 4 => "탑승", 5 => "장착", _ => "" };

        /// <summary>공격력 = 요괴병기 공격 × (14·LV + 86) / 100 (원작 속성 창 식 — WeaponInfoPanel 과 같음)</summary>
        public static int Atk(int weapon, int level) =>
            ClientData.Data.Items.TryGetValue(weapon, out var d) ? Mathf.RoundToInt(d.Atk * WeaponExpRules.AtkMul(level)) : 0;

        public static int Def(int weapon) => ClientData.Data.Items.TryGetValue(weapon, out var d) ? d.Def : 0;

        /// <summary>스킬 칸 8 (원작 SKILL1~8 — 열린 스킬은 밝게, 레벨이 모자라면 어두운 아이콘)</summary>
        public static void Skills(OriginalPanel p, string prefix, int weapon, int level)
        {
            ClientData.Data.WeaponSkills.TryGetValue(weapon, out var slots);
            for (int i = 0; i < 8; i++)
            {
                var id = $"{prefix}{i + 1}";
                int sk = slots != null && i < slots.Length ? slots[i] : 0;
                if (sk == 0 || !ClientData.Data.Skills.TryGetValue(sk, out var def)) { p.Show(id, false); continue; }
                p.Show(id, true);
                p.SetSprite(id, HudArt.SkillIcon(sk, def.Level > level));
            }
        }
    }
}
