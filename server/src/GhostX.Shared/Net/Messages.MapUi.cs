using MemoryPack;

namespace GhostX.Shared.Net
{
    // 0x0110~0x011F 맵 이동 UI (시티맵 · 월드맵). 근거 01.Rebuild/03.원작_동작_분석/23-원작_UI_창.md §3-2·3-3
    // 결과는 성공이면 S2C_EnterMap(맵 이동), 실패면 S2C_SystemNotice 문구 (원작도 결과 전용 패킷을 찾지 못함)

    public static partial class MessageRegistry
    {
        public const ushort CityMapMove = 0x0110, WorldMapMove = 0x0111, TownReturn = 0x0114;

        static void AddMapUi()
        {
            Add<C2S_CityMapMove>(CityMapMove);
            Add<C2S_WorldMapMove>(WorldMapMove);
            Add<C2S_TownReturn>(TownReturn);
        }
    }

    /// <summary>
    /// ESC 메뉴 [쇼핑타운] (사용자 요청 2026-12-03 — 원작 syspop 에 없는 리메이크 단추, 프로토콜 41). 내용 없음.
    /// 서버: Shared TownReturnRules 로 지금 자리 판정(본편 미션 · 튜토리얼 · 이미 쇼핑타운이면 거절) + 쓰러짐 · 거래 중 · 대화/장면 보호 · 미션 자동 나가기 중 거절
    /// → 쇼핑타운(120) maps.csv 입장 위치로 S2C_EnterMap (혼자만 — 파티 유지). 거절은 S2C_SystemNotice 문구
    /// </summary>
    [MemoryPackable]
    public partial class C2S_TownReturn
    {
    }

    /// <summary>
    /// 시티맵(zone_seoul · zone_tibet) 필드 단추 → 그 맵으로 이동 (원작 패킷 0x5ed int 맵 id, 중국판 exe 0x47d6fe~0x47d7f6).
    /// 서버: 마을에서 시티맵 출구(코드 4000+) 가까이 · 지금 지역의 필드 맵 · 조립된 마을 맵인지 확인 → S2C_EnterMap, 아니면 S2C_SystemNotice
    /// </summary>
    [MemoryPackable]
    public partial class C2S_CityMapMove
    {
        public int MapId { get; set; }
    }

    /// <summary>
    /// 월드맵(worldzone) 지역 단추 → 항공 요금 5000원 내고 그 지역으로 (원작 패킷 0x5f1 int 지역 1~3, 중국판 exe 0x76d1ee~0x76d324).
    /// 지역 1 서울 · 2 빼마 · 3 요괴왕의 섬 (Data/CityZones.cs)
    /// </summary>
    [MemoryPackable]
    public partial class C2S_WorldMapMove
    {
        public byte Region { get; set; }
    }
}
