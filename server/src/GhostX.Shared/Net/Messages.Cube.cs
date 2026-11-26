using MemoryPack;

namespace GhostX.Shared.Net
{
    // 0x031x 큐브·요혼 연성 (원작 petMake.xml 연성 창). 근거 01.Rebuild/03.원작_동작_분석/14-큐브_요혼.md
    // 가방 변화는 따로 S2C_InventoryDelta(Use) 로 오고, 이 결과는 창 연출·원작 문구용.

    /// <summary>요혼 충전: 고른 요혼(SoulUid)을 큐브(CubeUid)에 넣을 수 있는 만큼 (원작 [충전] 단추)</summary>
    [MemoryPackable]
    public partial class C2S_CubeCharge
    {
        public long CubeUid { get; set; }
        public long SoulUid { get; set; }
    }

    /// <summary>연성: 가득 찬 큐브 → 후보 중 하나가 요괴병기로 (원작 [요괴병기연성] 단추)</summary>
    [MemoryPackable]
    public partial class C2S_CubeMake
    {
        public long CubeUid { get; set; }
    }

    /// <summary>요혼 순도 낮추기 (원작: 요혼에 마우스 오른쪽 클릭). 1개 → 한 단계 낮은 요혼 100개</summary>
    [MemoryPackable]
    public partial class C2S_SoulConvert
    {
        public long SoulUid { get; set; }
    }

    public enum CubeAction : byte { Charge = 1, Make = 2, Convert = 3 }

    public enum CubeResultCode : byte
    {
        Ok = 0, NotFound = 1, NotCube = 2, NotSoul = 3, Full = 4, TooPure = 5, NotFull = 6,
        Busy = 7, Dead = 8, DbError = 9, BagFull = 10, CannotConvert = 11,
        /// <summary>요괴병기 창고가 가득 (원작 연성 결과 −8 → s_01604, 중국판 exe 0x496760). 프로토콜 19 — 연성 결과는 창고(관리창)로</summary>
        BankFull = 12,
        /// <summary>요괴병기 메뉴를 거치지 않음 (창고 칸 정보 없음 — C2S_ArmMenuOpen 먼저)</summary>
        NoMenu = 13,
    }

    /// <summary>
    /// 연성 창 결과. 원작 충전 결과 패킷(중국판 exe 0x5a62d0) = byte 결과, int 새 값, byte 가득 → Soul·Full.
    /// Make 면 WeaponItemId = 나온 요괴병기 (가방에는 같은 때 InventoryDelta 로 들어감)
    /// </summary>
    [MemoryPackable]
    public partial class S2C_CubeResult
    {
        public CubeAction Action { get; set; }
        public CubeResultCode Code { get; set; }
        public long CubeUid { get; set; }
        public int Soul { get; set; }
        public bool Full { get; set; }
        public int WeaponItemId { get; set; }
    }
}
