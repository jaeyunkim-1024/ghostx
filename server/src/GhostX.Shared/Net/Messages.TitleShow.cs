using MemoryPack;

namespace GhostX.Shared.Net
{
    // 0x010D 머리 위 이름표 명예칭호 (피드백 5 후속, 2026-11-30 사용자 결정 「머리 위 이름표에 칭호」 — 원작 이름표엔 칭호 줄이 없음, 리메이크 개선).
    // 같은 맵 사람이 칭호를 바꾸면(장착 · 해제 · 운영자 지급) 그 방 모두에게. 입장 때는 EntityInfo.TitleId · S2C_EnterMap.Self.TitleId 로.

    /// <summary>캐릭터 장착 칭호가 바뀜 (TitleId 0 = 없음)</summary>
    [MemoryPackable]
    public partial class S2C_EntityTitle
    {
        public long EntityId { get; set; }
        public int TitleId { get; set; }
    }

    /// <summary>캐릭터가 입은 의상이 바뀜 (같은 방 모두에게 — 겉모습, 2026-11-30 · 0x010E). 순서 = EntityInfo.Costumes</summary>
    [MemoryPackable]
    public partial class S2C_EntityCostume
    {
        public long EntityId { get; set; }
        public int[] Costumes { get; set; } = System.Array.Empty<int>();
    }

    public static partial class MessageRegistry
    {
        public const ushort EntityTitle = 0x010D;
        public const ushort EntityCostume = 0x010E;

        static void AddTitleShow()
        {
            Add<S2C_EntityTitle>(EntityTitle);
            Add<S2C_EntityCostume>(EntityCostume);
        }
    }
}
