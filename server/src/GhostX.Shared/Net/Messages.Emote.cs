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

    // 0x0112~0x0113 채팅 입력 중 「...」 말풍선 (GitHub #43 사용자 요청 2026-12-03 — 원작엔 없음, 리메이크 개선. 프로토콜 38)
    // 채팅 칸에 포커스가 잡힌 동안 내 머리 위 말풍선(감정 · 채팅과 같은 칸)에 「...」. 상태가 바뀔 때만 보냄, 서버는 같은 맵 다른 사람에게 중계

    /// <summary>내 채팅 입력 상태 (true = 입력 중 · false = 끝/취소)</summary>
    [MemoryPackable]
    public partial class C2S_ChatTyping
    {
        public bool Typing { get; set; }
    }

    /// <summary>같은 방 다른 사람에게 (보낸 사람 제외 — 내 것은 클라가 바로 그림)</summary>
    [MemoryPackable]
    public partial class S2C_ChatTyping
    {
        public long EntityId { get; set; }
        public bool Typing { get; set; }
    }

    public static partial class MessageRegistry
    {
        public const ushort Emote = 0x010A, EmoteBroadcast = 0x010B;
        public const ushort ChatTyping = 0x0112, ChatTypingBroadcast = 0x0113;

        static void AddEmote()
        {
            Add<C2S_Emote>(Emote);
            Add<S2C_Emote>(EmoteBroadcast);
            Add<C2S_ChatTyping>(ChatTyping);
            Add<S2C_ChatTyping>(ChatTypingBroadcast);
        }
    }
}
