namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 플레이어 사망·부활 규칙 (원작). 근거: 01.Rebuild/03.원작_동작_분석/03-몬스터_전투_UI.md §7
    /// (중국판 hmzy.exe 사망 처리 0x49c290, 메시지 상자 갱신 0x72f6e0 — 한국판 exe 는 보호되어 같은 엔진인 중국판을 따름)
    /// </summary>
    public static class DeathRules
    {
        /// <summary>사망 창(부활 아이템 물음 / 구원 대기)이 후송까지 기다리는 초. 원작 "15 - 경과" 를 %d 로 표시 (0x72fb6c fld 15)</summary>
        public const float EvacSeconds = 15f;

        /// <summary>
        /// 부활 HP 비율. 원작 값은 찾지 못함(서버가 정함, 클라 exe 에 없음) → 기존 설계 §6-4 의 50% 를 그대로 씀 (미확인)
        /// </summary>
        public const double ReviveHpRatio = 0.5;
    }
}
