using MemoryPack;

namespace GhostX.Shared.Net
{
    // 0x7Fxx 운영 알림 (설계 06 §3-4) — 게임 서버는 누가 시켰는지 모름. 관리자 명령(server_command) 처리 때 사용.

    /// <summary>운영 알림 (화면 가운데 등). CountdownSeconds > 0 이면 "N초 후 …" 카운트다운 표시</summary>
    [MemoryPackable]
    public partial class S2C_ServerNotice
    {
        public string Text { get; set; } = "";
        public int CountdownSeconds { get; set; }
    }

    /// <summary>개체 이름이 바뀜 (관리자 CHAR_RENAME) — 룸 안 모두에게. 이름표·파티창 갱신</summary>
    [MemoryPackable]
    public partial class S2C_EntityRenamed
    {
        public long EntityId { get; set; }
        public string Name { get; set; } = "";
    }
}
