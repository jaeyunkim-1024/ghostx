using System.Collections.Generic;
using MemoryPack;

namespace GhostX.Shared.Net
{
    // 0x04xx 파티, 0x06xx 던전 (설계 06 §1 MVP: 파티 최대 4명·파티장이 던전 입장, §3-4)

    public enum PartyResultCode : byte
    {
        Ok = 0,
        /// <summary>대상이 접속해 있지 않음</summary>
        NotFound = 1,
        /// <summary>대상이 이미 다른 파티</summary>
        AlreadyInParty = 2,
        /// <summary>파티 인원이 가득 참 (4명)</summary>
        Full = 3,
        /// <summary>파티장만 할 수 있음</summary>
        NotLeader = 4,
        /// <summary>대상이 거절함 (초대한 사람에게)</summary>
        Declined = 5,
        /// <summary>초대가 없거나 만료됨</summary>
        NoInvite = 6,
        /// <summary>자기 자신</summary>
        Self = 7,
        /// <summary>파티에 들어가 있지 않음</summary>
        NotInParty = 8,
        /// <summary>추방당함 (본인에게)</summary>
        Kicked = 9,
        /// <summary>초대한 사람이나 받는 사람이 파티매칭 신청 중 — 「파티매칭 신청 중에는 초대할 수 없습니다.」 (원작 s_01333, 2026-11-29 PARTYQ)</summary>
        Matching = 10,
    }

    /// <summary>초대 (대상 = 화면에 보이는 개체 id = charId)</summary>
    [MemoryPackable]
    public partial class C2S_PartyInvite
    {
        public long TargetId { get; set; }
    }

    /// <summary>초대 받음 → C2S_PartyAnswer 로 답 (30초 안)</summary>
    [MemoryPackable]
    public partial class S2C_PartyInvited
    {
        public long InviterId { get; set; }
        public string InviterName { get; set; } = "";
    }

    [MemoryPackable]
    public partial class C2S_PartyAnswer
    {
        public long InviterId { get; set; }
        public bool Accept { get; set; }
    }

    [MemoryPackable]
    public partial class C2S_PartyLeave
    {
    }

    /// <summary>파티장만</summary>
    [MemoryPackable]
    public partial class C2S_PartyKick
    {
        public long TargetId { get; set; }
    }

    [MemoryPackable]
    public partial class PartyMemberInfo
    {
        public long CharId { get; set; }
        public string Name { get; set; } = "";
        public short Level { get; set; }
        public int FamilyId { get; set; }
        public int Hp { get; set; }
        public int MaxHp { get; set; }
        public int MapId { get; set; }
    }

    /// <summary>파티 상태 전체 (바뀔 때마다 파티원 모두에게). PartyId 0 + 빈 목록 = 파티 없음</summary>
    [MemoryPackable]
    public partial class S2C_PartyState
    {
        public long PartyId { get; set; }
        public long LeaderId { get; set; }
        public List<PartyMemberInfo> Members { get; set; } = new List<PartyMemberInfo>();
    }

    /// <summary>파티 요청 결과·알림 (실패 이유, 거절됨, 추방됨)</summary>
    [MemoryPackable]
    public partial class S2C_PartyResult
    {
        public PartyResultCode Code { get; set; }
        public string Message { get; set; } = "";
    }

    // ---- 0x06xx 던전 ----

    public enum DungeonResultCode : byte
    {
        Ok = 0,
        /// <summary>던전 맵이 아님</summary>
        BadMap = 1,
        /// <summary>파티장만 입장 요청 가능</summary>
        NotLeader = 2,
        /// <summary>요청한 사람이 포털에서 멂</summary>
        FarFromPortal = 3,
        /// <summary>파티원 중 누가 같은 마을·포털 근처·생존 조건을 못 맞춤</summary>
        MemberNotReady = 4,
        /// <summary>이미 던전 안</summary>
        AlreadyInDungeon = 5,
        /// <summary>미션 맵이 아직 조립되지 않음 — 「아직 갈 수 없는 곳입니다.」 (2026-11-28 MISSION)</summary>
        NotOpen = 6,
        /// <summary>없는 미션 번호 (2026-11-28 MISSION)</summary>
        NoMission = 7,
        /// <summary>미션 입장 조건 퀘스트(원작 limit)를 아직 안 끝냄 (2026-11-28 MISSION)</summary>
        QuestNotDone = 8,
    }

    /// <summary>파티장(또는 혼자인 사람)이 마을 포털 근처에서 요청</summary>
    [MemoryPackable]
    public partial class C2S_DungeonEnterReq
    {
        public int MapId { get; set; }
    }

    /// <summary>성공이면 파티원 모두에게 보내고 이어서 S2C_EnterMap(던전). 실패면 요청한 사람에게만</summary>
    [MemoryPackable]
    public partial class S2C_DungeonEnterResult
    {
        public DungeonResultCode Code { get; set; }
        public string Message { get; set; } = "";
        public int MapId { get; set; }
        public long InstanceId { get; set; }
    }

    /// <summary>보스 처치 → 클리어 (W9 에서 보낼 자리). 귀환은 C2S_DungeonLeave</summary>
    [MemoryPackable]
    public partial class S2C_DungeonClear
    {
        public int MapId { get; set; }
        public long InstanceId { get; set; }
        public int ElapsedSeconds { get; set; }
    }

    /// <summary>던전에서 나가기 → 마을 입장 위치로</summary>
    [MemoryPackable]
    public partial class C2S_DungeonLeave
    {
    }
}
