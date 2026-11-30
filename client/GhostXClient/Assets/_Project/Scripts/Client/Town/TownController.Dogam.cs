using System.Collections.Generic;
using GhostX.Client.UI.Hud;
using UnityEngine;

namespace GhostX.Client.Town
{
    /// <summary>
    /// QA-27 J 요괴병기 도감 창 (원작 pet_view.xml · pet_viewdetail.xml — UI/Hud/ArmDogamPanel.cs). 근거 01.Rebuild/03.원작_동작_분석/37-조작법_키_대조.md §8
    /// - 여는 곳: J (한국판 도움말 1-2 「요괴병기 도감 : J」) · 요괴병기 속성 창(G) [도감] 단추 PETVIEW (원작 phone_petinfo.xml)
    /// - 등록 목록 = 요괴병기 메뉴와 같은 칸(ArmMenuPanel.Dogam — S2C_ArmInfo · 시드 등록 결과가 채움)
    /// </summary>
    public sealed partial class TownController
    {
        ArmDogamPanel _dogamPanel;
        static readonly HashSet<int> s_noDogam = new HashSet<int>();

        bool EnsureDogam()
        {
            if (_dogamPanel != null) return true;
            if (Hud == null || _armMenu == null) { Debug.LogError("[GhostX] 요괴병기 도감 창을 못 만듦 (HUD · 요괴병기 메뉴가 아직 없음)"); return false; }
            _dogamPanel = new ArmDogamPanel(Hud.UiRoot, () => S, () => _armMenu != null ? (ICollection<int>)_armMenu.Dogam : s_noDogam,
                                            () => _armMenu != null && _armMenu.InfoReady, ToonShader, WeaponCatalog)
            {
                Send = m => _pump.Send(m),
            };
            Hud.TypingSources.Add(() => _dogamPanel != null && _dogamPanel.Visible && _dogamPanel.Typing);   // 도감 검색칸 입력 중 게임 키 잠금 (피드백 13)
            return true;
        }

        /// <summary>J · 속성 창 [도감] → 도감 창 켜고 끄기</summary>
        void ToggleDogam()
        {
            if (!EnsureDogam()) return;
            if (!_dogamPanel.Visible) Debug.Log("[GhostX] 요괴병기 도감 창 열기 (J)");
            _dogamPanel.Toggle();
            LayoutDogam();
        }

        /// <summary>매 프레임 (TownController.Keys UpdateKeys 맨 앞): 배치</summary>
        void LayoutDogam()
        {
            if (_dogamPanel == null || !_dogamPanel.Visible) return;
            var root = Hud.UiRoot;
            float w = root.layout.width, h = root.layout.height;
            if (!float.IsNaN(w) && w > 0 && h > 0) _dogamPanel.Layout(w, h, Mathf.Clamp(h / 1080f, 0.6f, 2f));   // OriginalHud 와 같은 배율
        }

        /// <summary>매 프레임 (채팅 입력 중이 아닐 때): ESC</summary>
        void TickDogam() { if (_dogamPanel != null && _dogamPanel.Visible) _dogamPanel.Tick(); }

        /// <summary>등록 목록 · 가방이 바뀜 (TownController.ArmMenu HandleArmMenu · ArmMenuInventoryChanged)</summary>
        void DogamChanged() => _dogamPanel?.Refresh();
    }
}
