using GhostX.Client.UI.Hud;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 캐릭터 패시브 트리 (원작 passive_skill_tree.xml). 근거 01.Rebuild/03.원작_동작_분석/29-캐릭터_패시브_트리.md
    ///  - 여는 곳: U 키 = 캐릭터 레벨 ≥ 10 일 때만 토글(미만이면 아무 일 없음, 중국판 exe 0x474c5a) · 캐릭터 정보 창 [스킬트리] = 레벨 검사 없음(0x6edb42)
    ///    (한국판 휴대폰 메뉴 phone_menu.xml 에는 PASSIVETREE 단추가 없음 — 중국판 8113 만)
    ///  - 칸 누름 → C2S_PassiveLearn(원작 0xd4b) → S2C_PassiveInfo(0xd48) 또는 S2C_PassiveResult(0xd4c −1~−7 문구)
    ///  - 가방의 「스킬의 재계약」(240000002) 사용 → 확인 s_01410 → C2S_PassiveReset → S2C_PassiveInfo(Reset) 이면 창을 엶(원작 0xd4d)
    ///  - 요괴병기 스킬 트리 3Lv 의 캐릭터 마스터리 판정도 이 상태로 (PassiveTreeState.HasSkill)
    /// 초기화는 TownController.cs Start, 메시지는 Handle default, 매 프레임은 Update(TownController.Combat.cs)에서 부름.
    /// </summary>
    public sealed partial class TownController
    {
        PassiveTreePanel _passiveTree;

        void InitPassiveTree()
        {
            if (Hud == null) return;
            _passiveTree = new PassiveTreePanel(Hud.UiRoot, () => S != null ? S.Level : 1)
            {
                Send = m => { Debug.Log($"[GhostX] 캐릭터 패시브 찍기 요청: 효과 {m.MapId}"); _pump.Send(m); },
                OnMessage = PassiveTreeMessage,
            };
            if (_charInfo != null)
            {
                _charInfo.OnSkillTree = () => _passiveTree.SetVisible(true);   // 정보 창 [스킬트리] — 레벨 검사 없음 (원작 0x6edb42)
                _charInfo.SkillPoints = () => PassiveTreeState.Received ? PassiveTreeState.Remaining : (int?)null;
                // [스킬트리초기화] (사용자 요청 2026-11-29 — 능력치 초기화와 같은 조건, 횟수 1 사용)
                _charInfo.PassiveResetsLeft = () => PassiveTreeState.Received ? PassiveTreeState.ResetsLeft : (int?)null;
                _charInfo.PassiveAnyLearned = () => System.Linq.Enumerable.Any(PassiveTreeState.Levels.Values, v => v > 0);
                _charInfo.OnPassiveReset = () =>
                {
                    Debug.Log($"[GhostX] 스킬트리 초기화 요청 (정보 창 횟수, 남은 {PassiveTreeState.ResetsLeft}회)");
                    _pump.Send(new C2S_PassiveReset { ByCount = true });
                };
            }
            else Debug.LogError("[GhostX] 캐릭터 정보 창이 없어 [스킬트리] 단추를 못 붙임 (InitBag 이 먼저여야 함)");
            if (_inv != null) _inv.OnPassiveReset = uid =>
            {
                Debug.Log($"[GhostX] 캐릭터 패시브 트리 초기화 요청: 재계약 아이템 {uid}");
                _pump.Send(new C2S_PassiveReset { ItemUid = uid });
            };
        }

        /// <summary>요괴병기 스킬 트리 3Lv 의 캐릭터 스킬(무기형태 최종 마스터리 80X170001) 보유 — 패시브 상태를 받았으면 그것으로</summary>
        bool PassiveHasCharacterSkill(int id)
        {
            var d = ClientData.Data;
            if (d != null && d.PassiveEffects.ContainsKey(id) && PassiveTreeState.Received && S != null && PassiveTreeState.CharId == S.CharId)
                return PassiveTreeState.HasSkill(d, id);
            // 패시브가 아닌 캐릭터 스킬이거나 접속 직후 상태를 받기 전 = 로그인 때 받은 스킬 목록
            return _pump?.Auth?.Skills != null && System.Linq.Enumerable.Any(_pump.Auth.Skills, s => s.SkillId == id);
        }

        void PassiveTreeMessage(string text, Color color)
        {
            if (_loot != null) _loot.System(text, color);
            else Debug.LogError($"[GhostX] 시스템 메시지 칸(LootFx)이 없어 패시브 트리 문구를 못 띄움: {text}");
        }

        bool HandlePassiveTree(object msg)
        {
            switch (msg)
            {
                case S2C_PassiveInfo info:
                {
                    if (S == null || ClientData.Data == null) { Debug.LogError("[GhostX] 캐릭터 패시브 상태를 받았지만 세션·데이터 없음"); return true; }
                    PassiveTreeState.Apply(S.CharId, info, ClientData.Data);
                    string why = info.Reason == (byte)PassiveInfoReason.Learn ? "찍기" : info.Reason == (byte)PassiveInfoReason.Reset ? "초기화"
                               : info.Reason == (byte)PassiveInfoReason.LevelUp ? "레벨업" : "접속";
                    Debug.Log($"[GhostX] 캐릭터 패시브 ({why}): 남은 포인트 {info.Remaining} · 사용 {info.Used} · 배운 효과 {info.MapIds?.Length ?? 0}개");
                    _passiveTree?.OnInfo(info.Reason);
                    if (info.Reason == (byte)PassiveInfoReason.Reset) _skillTree?.Refresh();   // 마스터리가 없어져 3Lv 칸 표시가 바뀜
                    return true;
                }
                case S2C_PassiveResult r:
                {
                    var res = (PassiveResult)r.Result;
                    _passiveTree?.OnResult();
                    var text = PassiveTreePanel.ResultText(res);
                    if (text == null) return true;
                    PassiveTreeMessage(text, new Color(1f, 0f, 0f));
                    Debug.LogWarning($"[GhostX] 캐릭터 패시브 거절: 결과 {(int)r.Result} ({text.Replace("\n", " ")}) 효과 {r.MapId}");
                    return true;
                }
                default:
                    return false;
            }
        }

        void UpdatePassiveTree()
        {
            if (_passiveTree == null) return;
            var kb = Keyboard.current;
            bool typing = Hud != null && Hud.IsTyping;
            if (kb != null && !typing)
            {
                // 원작 keyinfo U = 캐릭터 스킬트리: 레벨 10 이상만, 열려 있으면 닫음 (중국판 exe 0x474c42~0x474caf — 미만이면 문구 없음)
                if (kb.uKey.wasPressedThisFrame && S != null && (_passiveTree.Visible || S.Level >= PassiveTreeRules.OpenLevel)) _passiveTree.Toggle();
                if (kb.escapeKey.wasPressedThisFrame && _passiveTree.Visible) { _passiveTree.SetVisible(false); return; }
            }
            if (!_passiveTree.Visible) return;
            var root = Hud.UiRoot;
            float w = root.layout.width, h = root.layout.height;
            if (!float.IsNaN(w) && w > 0 && h > 0) _passiveTree.Layout(w, h, Mathf.Clamp(h / 1080f, 0.6f, 2f));   // OriginalHud 와 같은 배율
            _passiveTree.Refresh();
        }
    }
}
