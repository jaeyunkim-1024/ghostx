using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 상점에 팔기 (피드백 14, 2026-11-30 사용자 결정). 원작 판매 결과 = 중국판 exe 0x5a7e80 "아이템을 팔았습니다."(s_02065) — 판매가는 원작 서버 값이라 클라 자료에 없음
    /// → 리메이크 규칙: 원작 상점가(items.csv price) ÷ 2 (내림), 값 0 · 요괴병기는 못 팖. 서버(GameWorld.OnShopSell) · 클라(가방 팔기 확인 창) 공용
    /// </summary>
    public static class ShopRules
    {
        public const int SellDivisor = 2;

        /// <summary>1개 판매가 (원). 0 = 못 팖</summary>
        public static long SellPrice(ItemDef d) =>
            d == null || d.Type == ItemType.Weapon || d.Price <= 0 ? 0 : d.Price / SellDivisor;
    }
}
