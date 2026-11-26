using System.Linq;
using GhostX.Client.UI.Hud;
using GhostX.Shared.Net;
using UnityEngine;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 큐브·요혼 연성 (원작 petMake 연성 창 = 요괴병기 메뉴 연성 탭 — 다른 탭은 TownController.ArmMenu.cs). 원작처럼 **제노바 대화 [요괴병기]** 로만 연다
    /// (가방 큐브 "연성"·두 번 클릭은 원작에 없어 2026-11-26 없앰 — 15-NPC_제노바.md). 요혼 오른쪽 클릭 → "순도 낮추기".
    /// NPC(TownController.Npc.cs)의 초기화·매 프레임·메시지도 여기서 이어 부른다 (공용 파일 수정 최소화). 요청은 서버로, 가방은 S2C_InventoryDelta, 창 연출·원작 문구는 S2C_CubeResult.
    /// 요혼은 사냥으로 생기지 않음 (원작 = 제노바 상점 아이템). 근거 01.Rebuild/03.원작_동작_분석/14-큐브_요혼.md
    /// </summary>
    public sealed partial class TownController
    {
        CubePanel _cube;

        void InitCube()
        {
            if (Hud == null) return;
            _cube = new CubePanel(Hud.UiRoot, () => new CubePanel.SessionStateView
            {
                Item = uid => S != null && S.Items.TryGetValue(uid, out var it) ? it : null,
                Bag = () => S != null ? S.Items.Values.Where(i => i.Container == 0) : Enumerable.Empty<ItemSlotInfo>(),
            }, ToonShader, WeaponCatalog)
            {
                OnCharge = (cube, soul) => _pump.Send(new C2S_CubeCharge { CubeUid = cube, SoulUid = soul }),
                OnMake = cube => _pump.Send(new C2S_CubeMake { CubeUid = cube }),
                OnConvert = SoulConvert,
                OnSystem = CubeSystemMessage,
            };
            InitArmMenu();   // 요괴병기 메뉴 생성·합성·관리 탭 (TownController.ArmMenu.cs)
            InitNpcs();
        }

        void OpenCube(long cubeUid)
        {
            if (_cube == null) { Debug.LogError("[GhostX] 연성 창이 없음 (HUD 가 만들어지지 않음)"); return; }
            _inv?.SetVisible(false);
            _cube.Open(cubeUid);
        }

        void SoulConvert(long soulUid) => _pump.Send(new C2S_SoulConvert { SoulUid = soulUid });

        /// <summary>원작 시스템 메시지 (위 가운데 sysmsg 칸 — LootFx 와 같은 자리)</summary>
        void CubeSystemMessage(string text, Color color)
        {
            if (_loot != null) _loot.System(text, color);
            else Debug.LogError($"[GhostX] 시스템 메시지 칸(LootFx)이 없어 못 띄움: {text}");
        }

        bool HandleCube(object msg)
        {
            if (HandleNpc(msg)) return true;   // NPC 상점 결과 (TownController.Npc.cs)
            if (HandleArmMenu(msg)) return true;   // 요괴병기 메뉴 (TownController.ArmMenu.cs)
            if (!(msg is S2C_CubeResult r)) return false;
            if (_cube != null) _cube.OnResult(r);
            else Debug.LogError("[GhostX] 연성 결과를 받았지만 연성 창이 없음");
            // 창 밖(가방 오른쪽 클릭)에서 순도를 낮춘 실패 안내
            if (r.Action == CubeAction.Convert && r.Code != CubeResultCode.Ok && (_cube == null || !_cube.Visible))
                CubeSystemMessage(r.Code == CubeResultCode.CannotConvert ? "요혼농도를 변환할 수 없습니다." : r.Code == CubeResultCode.BagFull ? "인벤토리가 가득 찼습니다." : $"요혼 충전 실패 에러코드는 !! {(int)r.Code}", Color.red);
            return true;
        }

        void UpdateCube()
        {
            _cube?.Tick(Time.deltaTime);
            UpdateArmMenu();
            UpdateNpcs();
        }
    }
}
