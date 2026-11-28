using MemoryPack;

namespace GhostX.Shared.Net
{
    // 0x035x 요괴병기 스킬 트리. 근거 01.Rebuild/03.원작_동작_분석/21-요괴병기_스킬트리.md
    // 칸마다 배운 스킬은 ItemSlotInfo.ArmSkills 로 가방·장비 정보와 같이 옴 (0 = 기본 스킬)

    /// <summary>
    /// 스킬 트리 칸 누름 = 배우기 (원작 0xFD7: byte 요괴병기 칸, byte 스킬 칸 0~7, int 스킬 — 중국판 exe 0x6aa4e0, 누름 0x6b33a0).
    /// 리메이크는 요괴병기를 칸 번호 대신 아이템(데리고 다니는 3칸 = 장비 칸 0·3·4 중 하나)으로 가리킴
    /// </summary>
    [MemoryPackable]
    public partial class C2S_ArmSkillLearn
    {
        public long ItemUid { get; set; }
        /// <summary>스킬 칸 0~7 (Q W E R Z X C V)</summary>
        public byte Slot { get; set; }
        public int SkillId { get; set; }
    }

    /// <summary>
    /// 요괴병기 스킬 트리 초기화 — 원작 아이템 「요괴병기 스킬의 재계약」(240000003) 사용 (s_01411 확인 → "현재 장착중인 요괴병기의 스킬트리만").
    /// ItemUid = 가방의 그 아이템
    /// </summary>
    [MemoryPackable]
    public partial class C2S_ArmSkillReset
    {
        public long ItemUid { get; set; }
    }

    /// <summary>
    /// 결과 (원작 0xFD8: byte 결과, 성공이면 byte 요괴병기 칸·byte 스킬 칸·word 남은 포인트·int 스킬 — exe 0x591310).
    /// Result = SkillTreeResult (원작 코드 그대로). 성공이면 ArmSkills = 그 요괴병기의 바뀐 칸 배열(0 = 기본, 초기화면 빈 배열)
    /// </summary>
    [MemoryPackable]
    public partial class S2C_ArmSkillResult
    {
        public sbyte Result { get; set; }
        /// <summary>true = 초기화 결과</summary>
        public bool Reset { get; set; }
        public long ItemUid { get; set; }
        public byte Slot { get; set; }
        public int SkillId { get; set; }
        /// <summary>남은 포인트 (원작 미사용 포인트)</summary>
        public short Points { get; set; }
        public int[] ArmSkills { get; set; } = System.Array.Empty<int>();
    }
}
