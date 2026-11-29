namespace GhostX.Client.Town
{
    /// <summary>
    /// QA #43 ③ (2026-11-30 사용자 캡처): 가방 같은 **일반 창**이 열려 있는 동안 「D 대화한다」 · 「D 조사한다」 안내를 숨김 (TownController.Exits).
    /// NPC 대화 중 숨김은 QA #42 의 NpcTalkBusy(TownController.NpcSession.cs)가 맡고, 이 파일은 NPC 와 상관없이 연 창만 셈 — 두 조건은 Exits 에서 함께 봄.
    /// 원작 근거 없음(원작 guide 칸은 창과 상관없이 떠 있었는지 확인 못 함 — 34 문서) → 사용자 지적대로 정리한 리메이크 UI 규칙.
    /// 안내만 숨기고 D 동작(TryTalkNpc)은 그대로 — 가방을 연 채로 D 를 눌러도 대화는 열림 (동작은 바꾸지 않음).
    /// 출구 안내(들어간다 · 나간다 · 맵선택)는 자리 안내라 그대로 둠.
    /// </summary>
    public sealed partial class TownController
    {
        /// <summary>NPC 와 상관없이 연 일반 창(가방 · 캐릭터 정보 · 스킬 · 패시브 · 휴대폰 · 시스템 메뉴 · 설정 · 도움말 · 거래 · 요괴병기 정보 · 도감 · 파티 찾기 · 마켓 · 명예칭호 · 시티맵)이 하나라도 열려 있음</summary>
        bool GeneralWindowOpen =>
            (_inv != null && _inv.Visible) || (_charInfo != null && _charInfo.Visible)
            || (_skillTree != null && _skillTree.Visible) || (_passiveTree != null && _passiveTree.Visible)
            || (_phone != null && _phone.Visible) || (_sysMenu != null && _sysMenu.Visible)
            || (_option != null && _option.Visible) || (_help != null && _help.Visible)
            || (_deal != null && _deal.Visible) || (_weaponInfo != null && _weaponInfo.Visible)
            || (_dogamPanel != null && _dogamPanel.Visible) || (_market != null && _market.Visible)
            || (_reputation != null && _reputation.Visible) || PartyQUiOpen || MapUiOpen;
    }
}
