using MemoryPack;

namespace GhostX.Shared.Net
{
    // 0x010A~0x010B 감정 표현 F5~F8 (QA-25). 근거 01.Rebuild/03.원작_동작_분석/37-조작법_키_대조.md §4
    // 원작(중국판 hmzy.exe): F5~F8 → 0x431240(1~4) = 상태가 대기(1)·달리기(2)일 때만 패킷 0xbd7(내 id, 번호) 송신 →
    // 서버가 돌려준 걸 받은 모든 클라가 0x420fe0(번호) = CA_HI · CA_THANKS · CA_HAPPY · CA_SORRY + 말풍선 · 채팅 줄(문구 두 개 중 rand)

    /// <summary>감정 표현 요청 (No 1 인사 · 2 감사 · 3 응원 · 4 사과 — 원작 keyinfo key_motion1~4 = F5~F8)</summary>
    [MemoryPackable]
    public partial class C2S_Emote
    {
        public byte No { get; set; }
    }

    /// <summary>룸 안 모두(보낸 사람 포함)에게 — 받은 클라가 동작 · 채팅 줄을 냄 (원작처럼 문구 고르기는 클라마다)</summary>
    [MemoryPackable]
    public partial class S2C_Emote
    {
        public long EntityId { get; set; }
        public byte No { get; set; }
    }

    public static partial class MessageRegistry
    {
        public const ushort Emote = 0x010A, EmoteBroadcast = 0x010B;

        static void AddEmote()
        {
            Add<C2S_Emote>(Emote);
            Add<S2C_Emote>(EmoteBroadcast);
        }
    }
}
