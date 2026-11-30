using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using UnityEngine;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 장비 10칸 · 스탯 포인트 · 명예칭호 서버 메시지 (원작). 근거 01.Rebuild/03.원작_동작_분석/28-장비_능력치_평판_도감.md
    ///  - S2C_CharSheet / S2C_TitleList → SessionState 에 두고 캐릭터 정보 창(CharInfoPanel)이 그림
    ///  - S2C_TitleGained → 원작 문구 s_01837 · s_01839 · s_01838 · s_01926 · s_01929
    ///  - S2C_EquipResult → 실패 문구(EquipRules.Text) 빨강, 칭호 변경 s_01930 · 해제 s_01931
    /// 창 단추 → C2S_EquipTo · C2S_StatUp · C2S_StatReset (TownController.Bag.cs 가 CharInfoPanel 을 만들 때 연결)
    /// </summary>
    public sealed partial class TownController
    {
        static readonly Color EquipFailColor = new Color(1f, 0f, 0f);
        static readonly Color EquipInfoColor = new Color(1f, 1f, 0f);   // 원작 sysmsg 노랑 0xffffff00

        GhostX.Client.UI.Hud.ReputationPanel _reputation;

        /// <summary>InitBag 이 부름: 명예칭호 창(reputation.xml) + NPC 선택지 [명예칭호](kind title)</summary>
        void InitEquipUi()
        {
            if (Hud == null) return;
            _reputation = new GhostX.Client.UI.Hud.ReputationPanel(Hud.UiRoot)
            {
                OnSet = id => { Debug.Log($"[GhostX] 명예칭호 변경 요청: {id} {(id == 0 ? "해제" : TitleName(id))}"); _pump.Send(new C2S_TitleSet { TitleId = id }); },
                OnDelete = id => { Debug.Log($"[GhostX] 명예칭호 삭제 요청: {id} {TitleName(id)}"); _pump.Send(new C2S_TitleDelete { TitleId = id }); },
                OnPromote = id => { Debug.Log($"[GhostX] 명예칭호 정식 요청: {id} {TitleName(id)}"); _pump.Send(new C2S_TitlePromote { TitleId = id }); },
            };
            if (S?.Titles != null) _reputation.Set(S.Titles);   // 씬이 바뀌어도 SessionState 에 남아 있는 목록
            // 원작 d_00102 "[명예칭호] 명예칭호를 바꾸고 싶은 거구나?" → 창
            RegisterNpcFn("title", (npc, d) => { _dlg?.Close(); _reputation.SetVisible(true); });
        }

        /// <summary>UpdateBag 이 매 프레임 부름: 키 N = 원작 keyinfo "Title UI", ESC 닫기</summary>
        void UpdateEquipUi(bool typing)
        {
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb == null || typing || _reputation == null) return;
            if (kb.nKey.wasPressedThisFrame) _reputation.Toggle();
            if (kb.escapeKey.wasPressedThisFrame && _reputation.Visible) _reputation.SetVisible(false);
        }

        void EquipMessage(string text, Color color)
        {
            if (_loot != null) _loot.System(text, color);
            else if (Hud != null) Hud.AddNotice(text);
            else Debug.LogError($"[GhostX] 시스템 메시지 칸이 없어 장비 문구를 못 띄움: {text}");
        }

        static string TitleName(int id) =>
            id != 0 && ClientData.Data.Titles.TryGetValue(id, out var t) ? t.Name : $"칭호 {id}";

        /// <summary>장비 · 스탯 · 칭호 메시지면 처리하고 true (TownController.Items.cs HandleItems 가 먼저 부름)</summary>
        bool HandleEquip(object msg)
        {
            switch (msg)
            {
                case S2C_CharSheet cs:
                    if (S != null) S.Sheet = cs;
                    _charInfo?.Refresh(S);
                    if (S != null) Hud?.SetSelf(S);   // HUD 숫자 갱신 (칭호는 머리 위 이름표 — S2C_EntityTitle)
                    return true;

                case S2C_TitleList tl:
                    if (S != null) S.Titles = tl;
                    _charInfo?.Refresh(S);
                    _reputation?.Set(tl);
                    return true;

                case S2C_TitleGained g:
                    if (g.Result == 0xf8) EquipMessage("이미 소지하고 있는 칭호입니다.", EquipFailColor);           // 원작 s_01839
                    else if (g.Result == 0xfb) EquipMessage("명예칭호가 가득찼습니다.", EquipFailColor);          // 원작 s_01838
                    else
                    {
                        if (_loot != null) _loot.SystemWithBlue("", TitleName(g.TitleId), " 명예칭호를 획득하였습니다.", EquipInfoColor);   // 원작 s_01837 "[blue]%s[/blue] …"
                        else EquipMessage($"{TitleName(g.TitleId)} 명예칭호를 획득하였습니다.", EquipInfoColor);
                        if (g.Standby)
                            EquipMessage(g.Dropped != 0 ? "명예칭호가 가득 찼습니다. 대기열의 칭호가 삭제 됩니다."     // 원작 s_01926
                                                        : "명예칭호가 가득 찼습니다. (칭호를 정리해 주십시오.)", EquipFailColor);   // 원작 s_01929
                    }
                    Debug.Log($"[GhostX] 명예칭호 획득 결과 {g.Result:x2}: {g.TitleId} {TitleName(g.TitleId)}{(g.Standby ? " (대기열)" : "")}");
                    return true;

                case S2C_EquipResult r:
                    var code = (EquipCode)r.Code;
                    var op = (EquipOp)r.Op;
                    if (code != EquipCode.Ok)
                    {
                        EquipMessage(EquipRules.Text(code), EquipFailColor);
                        Debug.LogWarning($"[GhostX] {OpName(op)} 거절: {EquipRules.Text(code)} (값 {r.Arg})");
                        return true;
                    }
                    if (op == EquipOp.TitleSet) EquipMessage(r.Arg == 0 ? "명예칭호가 해제되었습니다." : "명예칭호가 변경되었습니다.", EquipInfoColor);   // 원작 s_01931 · s_01930
                    else if (op == EquipOp.StatReset) GhostX.Client.Audio.GxAudio.Play("ui_btn_02");
                    return true;
            }
            return false;
        }

        static string OpName(EquipOp op) => op switch
        {
            EquipOp.Equip => "장착",
            EquipOp.StatUp => "스탯 올리기",
            EquipOp.StatReset => "능력치 초기화",
            EquipOp.TitleSet => "명예칭호 변경",
            EquipOp.TitleDelete => "명예칭호 삭제",
            EquipOp.TitlePromote => "명예칭호 정식",
            _ => "장비 요청",
        };
    }
}
