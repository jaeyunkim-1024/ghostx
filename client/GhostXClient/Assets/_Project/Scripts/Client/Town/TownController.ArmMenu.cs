using GhostX.Client.UI.Hud;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using UnityEngine;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 요괴병기 메뉴 (원작 pet_menu.xml 생성·연성·합성·관리) + NPC [요괴병기창고] + GX-Seed 도감 등록. 근거 01.Rebuild/03.원작_동작_분석/18-요괴병기_메뉴.md
    /// - 제노바 [요괴병기] → 메뉴 (처음 탭 = 관리: 중국판 exe 0x494fd0 → 0x7aa790(1) 이 관리 단추 84006 을 누른 상태로, 0x495ce0(1) 관리 창)
    /// - 연성 탭은 기존 연성 창(CubePanel), 나머지 탭은 ArmMenuPanel. 탭끼리 오가며 같은 NPC 번호를 씀.
    /// - [요괴병기창고] = 창고 칸 늘리기 (원작 기능 7 → 패킷 0xfc9): 지금 칸 수에 맞는 원작 확인 문구(s_01972~74) → 예 → 서버
    /// 초기화·매 프레임·메시지는 TownController.Cube.cs 에서 이어 부름.
    /// </summary>
    public sealed partial class TownController
    {
        ArmMenuPanel _armMenu;
        /// <summary>[요괴병기창고] 확인용 메시지 상자 (메뉴 밖 — 대화창에서 바로)</summary>
        ArmMsgBox _bankAsk;
        /// <summary>창고 칸 수를 받으면 [요괴병기창고] 확인을 띄울 NPC (0 = 없음)</summary>
        NpcDef _bankAskPending;

        void InitArmMenu()
        {
            if (Hud == null) return;
            _armMenu = new ArmMenuPanel(Hud.UiRoot, () => S, ToonShader, WeaponCatalog)
            {
                Send = m => _pump.Send(m),
                OnSystem = CubeSystemMessage,
                OnOpenMake = () => { _inv?.SetVisible(false); _cube?.Open(0); },
            };
            if (_cube != null) _cube.OnTab = tab => _armMenu.ShowTab(tab);
            if (_inv != null) _inv.OnSeedRegister = uid =>
            {
                Debug.Log($"[GhostX] 시드 도감 등록 요청: 아이템 {uid}");
                _pump.Send(new C2S_SeedRegister { ItemUid = uid });
            };
            _bankAsk = new ArmMsgBox(Hud.UiRoot);
        }

        bool ArmMenuOpen => (_armMenu != null && _armMenu.Visible) || (_cube != null && _cube.Visible) || (_bankAsk != null && _bankAsk.IsOpen);

        /// <summary>제노바 [요괴병기] — 요괴병기 메뉴 (처음 탭 관리)</summary>
        void OpenArmMenu(NpcDef npc)
        {
            if (_armMenu == null) { Debug.LogError("[GhostX] 요괴병기 메뉴가 없음 (HUD 가 만들어지지 않음)"); return; }
            _inv?.SetVisible(false);
            Debug.Log($"[GhostX] 요괴병기 메뉴 열기: NPC {npc.Name}({npc.Id}) · 처음 탭 관리");
            _armMenu.Open(npc.Id, ArmMenuPanel.TabManage);
        }

        /// <summary>
        /// 제노바 [요괴병기창고] — 창고 확장 확인. 지금 칸 수에 맞는 원작 문구(2칸 1500원 · 3칸 2만원 · 4칸 10만원, 5칸이면 s_01557)라서
        /// 칸 수를 먼저 서버에서 받음 (C2S_ArmMenuOpen → S2C_ArmInfo) — 받은 뒤 묻기
        /// </summary>
        void AskBankExpand(NpcDef npc)
        {
            if (_armMenu == null) { Debug.LogError("[GhostX] 요괴병기 메뉴가 없어 창고 확장을 못 물음"); return; }
            _bankAskPending = npc;
            _pump.Send(new C2S_ArmMenuOpen { NpcId = npc.Id });
        }

        void ShowBankAsk(NpcDef npc, int slots)
        {
            Debug.Log($"[GhostX] 요괴병기창고 확장 묻기: NPC {npc.Name} · 지금 {slots}칸");
            if (slots >= ArmMenuRules.BankSlotsByGold) { _bankAsk.Ok(ArmMenuRules.ExpandAsk(slots)); return; }   // s_01557
            int id = npc.Id;
            _bankAsk.YesNo(ArmMenuRules.ExpandAsk(slots), () => _pump.Send(new C2S_ArmBankExpand { NpcId = id }));   // s_01972~s_01974
        }

        bool HandleArmMenu(object msg)
        {
            if (!(msg is S2C_ArmInfo || msg is S2C_ArmResult || msg is S2C_ArmCombinePreview || msg is S2C_ArmDogamAdded)) return false;
            if (_armMenu == null) { Debug.LogError($"[GhostX] 요괴병기 메뉴 메시지({msg.GetType().Name})를 받았지만 메뉴가 없음"); return true; }
            if (msg is S2C_ArmResult r && r.Action == ArmAction.Expand && r.Code != ArmCode.Expanded && !_armMenu.Visible)
            {
                _bankAsk.Ok(r.Code == ArmCode.NoGold ? "돈이 모자랍니다." : r.Code == ArmCode.MaxSlots ? "더이상 확장이 불가능합니다." : $"#0x00000022 Error 코드 {(int)r.Code}");   // s_02081 · s_01557 · s_01976
                return true;
            }
            _armMenu.Handle(msg);
            if (msg is S2C_ArmInfo info && _bankAskPending != null) { var n = _bankAskPending; _bankAskPending = null; ShowBankAsk(n, info.BankSlots); }
            if (msg is S2C_ArmResult rr && rr.Action == ArmAction.Seed) _inv?.Refresh(S);
            if (msg is S2C_ArmInfo || msg is S2C_ArmDogamAdded || (msg is S2C_ArmResult r2 && r2.Action == ArmAction.Seed)) DogamChanged();   // QA-27 J 도감 창 (TownController.Dogam.cs) · 얻은 요괴병기 자동 등록 (이슈 #9)
            return true;
        }

        void UpdateArmMenu()
        {
            _armMenu?.Tick(Time.deltaTime);
            _bankAsk?.Tick();
        }

        void ArmMenuInventoryChanged() { _armMenu?.InventoryChanged(); DogamChanged(); }   // + J 도감 창 줄 색(재료) (QA-27)
    }
}
