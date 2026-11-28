using System;
using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// NPC 기능 규칙 (서버·클라 같은 계산). 근거 01.Rebuild/03.원작_동작_분석/25-NPC_기능.md
    /// 원작 아이템 분류 = 아이템 번호 ÷ 10,000,000 (원작 exe 0x7604c0·0x761ec8 같은 계산 — 1 모자·헤어 2 상의 3 하의 4 장갑 5 신발 6 반지 7 목걸이
    /// 11 강화 17 재료 18 증폭옥 19 소마의 진 20 소마의 인 21 리매 22 천연석 25 촉매).
    /// </summary>
    public static class NpcFnRules
    {
        public static int Kind(int itemId) => itemId / 10000000;

        // ------------------------------------------------------------------ 창고 (원작 bank.xml · [창고]·[창고확장])

        /// <summary>캐릭터 창고 = character_item container 2 (001_init 예약)</summary>
        public const byte StorageContainer = 2;
        /// <summary>창고 계약 150원 (원작 s_01988 "창고를 계약하는데, 150원이 필요합니다.")</summary>
        public const long StorageContractCost = 150;
        /// <summary>계약 때 열리는 칸 — 원작 숫자 없음, 추정 = bank.xml 한 쪽 5열 × 6줄 (결정 필요)</summary>
        public const int StorageBaseSlots = 30;
        /// <summary>확장 한 번에 늘어나는 칸 — 원작 숫자 없음, 추정 = 1줄 5칸 (중국판도 한 번에 1줄, 0x466042) (결정 필요)</summary>
        public const int StorageStep = 5;
        /// <summary>창고 확장 비용 원 (원작 s_01398 5000 · s_01399 20000 · s_01400 50000, 그 뒤 s_01401 "더 이상의 창고 확장은 불가능 합니다.")</summary>
        public static readonly long[] StorageExpandCost = { 5000, 20000, 50000 };
        public static int StorageMaxSlots => StorageBaseSlots + StorageStep * StorageExpandCost.Length;

        /// <summary>지금 칸 수에서 다음 창고 확장 비용 (−1 = 더 못 늘림, 0 칸 = 계약 안 함도 −1)</summary>
        public static long NextStorageExpandCost(int slots)
        {
            if (slots < StorageBaseSlots) return -1;
            int n = (slots - StorageBaseSlots) / StorageStep;
            return n < StorageExpandCost.Length ? StorageExpandCost[n] : -1;
        }

        /// <summary>
        /// 가방 확장 — 원작 1000원 → 10000원 (s_01402·s_01403), 원작 가방 = 한 쪽 5×5 = 25칸(inven.xml)이 최대.
        /// 리메이크 가방은 이미 30칸(BagPlanner.BagSlots, 원작 최대 25 이상) → 늘릴 칸이 없어 원작 −2 "더이상 확장이 불가능합니다."(s_01557) (결정 필요: 처음 칸 수를 원작처럼 줄일지)
        /// </summary>
        public static bool BagExpandable(int bagSlots) => bagSlots < 25;

        /// <summary>옷 (모자·헤어·상의·하의·장갑·신발) — 소마 붙는 곳</summary>
        public static bool IsCloth(int itemId) { int k = Kind(itemId); return k >= 1 && k <= 5; }

        /// <summary>
        /// 소마가 그 옷에 붙는지: 소마의 진(19) → 상의(2)·하의(3), 소마의 인(20) → 모자·헤어(1)·장갑(4)·신발(5).
        /// 원작 가방 드롭 처리 0x476436~0x476d1b, 옷 툴팁 "소마진 장착가능"(s_00771)/"소마인 장착가능"(s_00772)
        /// </summary>
        public static bool SomaFits(int somaItemId, int clothItemId)
        {
            int s = Kind(somaItemId), c = Kind(clothItemId);
            return s == 19 ? (c == 2 || c == 3) : s == 20 && (c == 1 || c == 4 || c == 5);
        }

        /// <summary>
        /// 소마 분리 비용(원). 원작 클라 = 서버가 준 값 ÷ 4 반올림(0x59ea92 상수 4.0·0.5) — 그 값의 정체는 원작 숫자 없음 →
        /// 소마 원작 값(somas.csv price) ÷ 4 로 정함 (결정 필요: 옷 값 ÷ 4 일 수도 있음 — 옷 값은 아이템 변환기 뒤에 있음)
        /// </summary>
        public static long SomaDetachCost(SomaDef soma) => (long)Math.Round(soma.Price / 4.0, MidpointRounding.AwayFromZero);

        /// <summary>리매 (원작 210000001, 분류 21) — 아이템 강화 재료</summary>
        public const int Rimae = 210000001;

        /// <summary>
        /// 아이템 강화(리매) 예상 비용(원) = round(2·L² + 16·2^(L/9)), L = 장비 칸 아이템 레벨 (원작 exe 0x76210e~0x762154 확인).
        /// 예: L1 19 · L10 235 · L30 1,961 · L50 5,753
        /// </summary>
        public static long EnchantCost(int level)
        {
            double l = Math.Max(0, level);
            return (long)Math.Floor(2 * l * l + 16 * Math.Pow(2, l / 9.0) + 0.5);
        }

        /// <summary>아이템 강화 장비 칸에 올릴 수 있는 분류: 반지(6)·목걸이(7)·8·9·소마(19·20) (원작 0x761ec8 — 문구 s_00254 "소마, 반지, 목걸이")</summary>
        public static bool EnchantTarget(int itemId) { int k = Kind(itemId); return (k >= 6 && k <= 9) || k == 19 || k == 20; }

        /// <summary>고유(named) 아이템 = 번호 % 1,000,000 &gt; 100,000 (원작 0x761ec8 — s_00248 "고유아이템 능력치는 추출하실 수 없습니다.")</summary>
        public static bool IsNamed(int itemId) => itemId % 1000000 > 100000;

        /// <summary>
        /// 증폭옥 촉매 → 결과 바닥 등급 (원작 아이템 설명: 250000101 "중급 이상" · 102 "중상급 이상" · 103 "상급 이상" · 104 "최상급").
        /// 0 = 촉매 아님. 등급 1 하급 · 2 중급 · 3 중상급 · 4 상급 · 5 최상급 (증폭옥 번호 끝자리)
        /// </summary>
        public static int CatalystGrade(int itemId) => itemId >= 250000101 && itemId <= 250000104 ? itemId - 250000101 + 2 : 0;

        /// <summary>
        /// 증폭옥 생성 결과 아이템 = 하급 번호 + (등급 − 1). 등급 확률 = 원작 숫자 없음 → 촉매 없음 = 하급(1), 촉매 = 그 바닥 등급 그대로 (결정 필요)
        /// </summary>
        public static int JewelResult(JewelRecipeDef recipe, int catalystItemId)
        {
            int g = CatalystGrade(catalystItemId);
            return recipe.Id + Math.Max(1, g) - 1;
        }
    }
}
