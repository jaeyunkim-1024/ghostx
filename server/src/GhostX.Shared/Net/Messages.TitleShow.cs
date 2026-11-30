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

    public static partial class MessageRegistry
    {
        public const ushort EntityTitle = 0x010D;

        static void AddTitleShow()
        {
            Add<S2C_EntityTitle>(EntityTitle);
        }
    }
}
