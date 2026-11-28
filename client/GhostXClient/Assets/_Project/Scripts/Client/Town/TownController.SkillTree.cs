using System.Linq;
using GhostX.Client.UI.Hud;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using UnityEngine;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 요괴병기 스킬 트리 (원작). 근거 01.Rebuild/03.원작_동작_분석/21-요괴병기_스킬트리.md
    ///  - 속성 창(G) [스킬트리] 단추 → 그 탭 요괴병기의 트리 창 (SkillTreePanel, 원작 pet_skill_tree.xml)
    ///  - 칸 누름 → C2S_ArmSkillLearn → S2C_ArmSkillResult: 성공이면 그 아이템의 ArmSkills 를 바꾸고 Q~V 스킬 칸·아이콘을 다시 붙임
    ///    (2Lv·3Lv 는 별도 스킬이라 데미지·GP·쿨이 그 스킬 값으로 바뀜), 실패는 원작 문구(s_01911~s_01920) 빨강
    ///  - 가방의 「요괴병기 스킬의 재계약」(240000003) 사용 → 확인(s_01411) → C2S_ArmSkillReset
    /// 초기화·매 프레임·메시지는 TownController.WeaponExp.cs 에서 이어 부름.
    /// </summary>
    public sealed partial class TownController
    {
        SkillTreePanel _skillTree;

        void InitSkillTree()
        {
            if (Hud == null) return;
            _skillTree = new SkillTreePanel(Hud.UiRoot,
                uid => S != null && S.Items.TryGetValue(uid, out var it) && it.Container == 1 ? it : null,
                PassiveHasCharacterSkill)   // 캐릭터 마스터리 = 패시브 트리 상태 (TownController.PassiveTree.cs — 찍기·초기화 뒤에도 맞게)
            {
                Send = m => { Debug.Log($"[GhostX] 요괴병기 스킬 배우기 요청: 아이템 {m.ItemUid} 칸 {m.Slot + 1} 스킬 {m.SkillId}"); _pump.Send(m); },
                OnMessage = SkillTreeMessage,
            };
            if (_weaponInfo != null) _weaponInfo.OnSkillTree = it => _skillTree.Open(it);
            if (_inv != null) _inv.OnArmSkillReset = uid =>
            {
                Debug.Log($"[GhostX] 요괴병기 스킬 트리 초기화 요청: 재계약 아이템 {uid}");
                _pump.Send(new C2S_ArmSkillReset { ItemUid = uid });
            };
        }

        void SkillTreeMessage(string text, Color color)
        {
            if (_loot != null) _loot.System(text, color);
            else Debug.LogError($"[GhostX] 시스템 메시지 칸(LootFx)이 없어 스킬 트리 문구를 못 띄움: {text}");
        }

        bool HandleSkillTree(object msg)
        {
            if (!(msg is S2C_ArmSkillResult r)) return false;
            var res = (SkillTreeResult)r.Result;
            if (res != SkillTreeResult.Ok)
            {
                SkillTreeMessage(SkillTreePanel.ResultText(res), new Color(1f, 0f, 0f));
                Debug.LogWarning($"[GhostX] 요괴병기 스킬 {(r.Reset ? "초기화" : "배우기")} 거절: 결과 {(int)r.Result} ({SkillTreePanel.ResultText(res)})");
                return true;
            }
            if (S.Items.TryGetValue(r.ItemUid, out var it)) it.ArmSkills = r.ArmSkills ?? System.Array.Empty<int>();
            else Debug.LogError($"[GhostX] 스킬 트리 결과를 받은 요괴병기 {r.ItemUid} 가 가방·장비에 없음");
            Debug.Log(r.Reset ? $"[GhostX] 요괴병기 스킬 트리 초기화: 아이템 {r.ItemUid} (포인트 {r.Points})"
                              : $"[GhostX] 요괴병기 스킬 배움: 아이템 {r.ItemUid} 칸 {r.Slot + 1} → {r.SkillId} (남은 포인트 {r.Points})");
            RefreshSkillSlots();   // Q~V 에 새 스킬 (활성 요괴병기면)
            _skillTree?.Refresh();
            _weaponInfo?.Refresh();
            return true;
        }

        void UpdateSkillTree()
        {
            if (_skillTree == null || !_skillTree.Visible) return;
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb != null && kb.escapeKey.wasPressedThisFrame && !(Hud != null && Hud.IsTyping)) { _skillTree.SetVisible(false); return; }
            var root = Hud.UiRoot;
            float w = root.layout.width, h = root.layout.height;
            if (!float.IsNaN(w) && w > 0 && h > 0) _skillTree.Layout(w, h, Mathf.Clamp(h / 1080f, 0.6f, 2f));   // OriginalHud 와 같은 배율
            _skillTree.Refresh();
        }
    }
}
