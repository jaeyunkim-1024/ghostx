using GhostX.Shared.Net;

namespace GhostX.GameServer.World;

/// <summary>
/// 감정 표현 F5~F8 · 대쉬 이동 속도 (QA-25). 근거 01.Rebuild/03.원작_동작_분석/37-조작법_키_대조.md §3 · §4 (중국판 hmzy.exe)
/// - 감정 표현: 원작 클라 0x431240 이 상태 대기(1) · 달리기(2)일 때만 0xbd7(내 id, 번호 1~4)을 보냄 → 서버가 주변에 돌려주면
///   받은 클라 모두(보낸 사람 포함) 0x420fe0 에서 동작 · 말풍선 · 채팅 줄. 서버 쪽 검사 규칙은 원작 서버가 없어 모름 →
///   번호 1~4 · 살아 있음 · 땅 위(점프 · 대쉬 아님)만 보고 같은 방에 돌려줌 (추정, 클라 조건과 같게)
/// - 대쉬: 원작 0x421e70 이 이동 속도를 달리기 속도(+0x1f44) × 2 로 → 이동 검증 배율 (GameWorld.OnMove)
/// </summary>
public sealed partial class GameWorld
{
    /// <summary>대쉬 이동 속도 = 달리기 × 2 (원작 0x421f0a fld +0x1f44 · fadd st0 → 0x417d60)</summary>
    public const float DashSpeedMul = 2f;

    void OnEmote(Player p, C2S_Emote e)
    {
        if (!p.Ready || p.Dead || e.No < 1 || e.No > 4) return;
        if (p.State == MoveState.Jump || p.State == MoveState.Jump2 || p.State == MoveState.Dash || p.State == MoveState.Climb) return;   // 원작: 대기 · 달리기 상태에서만 (0x431266)
        p.Room.Broadcast(new S2C_Emote { EntityId = p.CharId, No = e.No });
    }

    /// <summary>「입력 중」 다시 켜기 최소 간격 — 짧은 시간 연타(켬 · 끔 반복) 제한 (#43). 끔은 켜져 있을 때 늘 중계 → 말풍선이 남지 않음</summary>
    static readonly TimeSpan ChatTypingOnGap = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// 채팅 입력 중 「...」 말풍선 (GitHub #43 사용자 요청 2026-12-03 — 원작엔 없음). 같은 방 다른 사람에게만 중계(내 것은 클라가 바로 그림).
    /// 같은 상태 반복은 무시 · 켜기는 250ms 안 다시 오면 무시 · 맵을 떠나면 꺼짐(RemoveFromRoom — 남은 사람은 Despawn 으로 말풍선이 사라짐)
    /// </summary>
    void OnChatTyping(Player p, C2S_ChatTyping m)
    {
        if (!p.Ready || p.ChatTyping == m.Typing) return;
        if (m.Typing)
        {
            var now = DateTime.UtcNow;
            if (now - p.ChatTypingOnAt < ChatTypingOnGap) return;
            p.ChatTypingOnAt = now;
        }
        p.ChatTyping = m.Typing;
        p.Room.Broadcast(new S2C_ChatTyping { EntityId = p.CharId, Typing = m.Typing }, except: p);
    }
}
