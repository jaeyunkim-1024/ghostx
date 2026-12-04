using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// 같은 맵 안 「D 이동한다」 복귀 칸 (GitHub #40, 2026-12-05 사용자 결정 — 원작에 없는 리메이크 추가, 표 = Shared InMapHopRules).
/// 클라가 C2S_UseExit { Code = 복귀 칸 코드 } 를 보내면, 그 방 · 출발 사각형(+1.5m) · 발 높이(마지막 이동 C2S_Move.Y)를 확인하고 같은 방 안 도착 자리로 옮김.
/// 맵 이동(S2C_EnterMap)이 아니라 S2C_MoveCorrect 로 자리만 알림 — 다른 사람에게는 다음 이동 묶음으로 보임. 퀘스트 · 미션 진행 · 저장은 건드리지 않음
/// </summary>
public sealed partial class GameWorld
{
    /// <summary>OnUseExit 가 먼저 부름: 복귀 칸 코드면 처리하고 true (거절해도 true — 출구로 넘기지 않음)</summary>
    bool OnInMapHop(Player p, int code)
    {
        if (!InMapHopRules.IsHopCode(code)) return false;
        var hop = InMapHopRules.Of(p.Room.MapId, code);
        if (hop == null)
        {
            _log.LogWarning("복귀 칸 거절: {Name} 맵 {Map} 에 복귀 칸 {Code} 없음", p.Name, p.Room.MapId, code);
            return true;
        }
        if (p.Dead || !p.Ready)
        {
            _log.LogInformation("복귀 칸 거절: {Name} 맵 {Map} 칸 {Code} — {Why}", p.Name, p.Room.MapId, code, p.Dead ? "쓰러진 상태" : "맵 입장 중");
            return true;
        }
        if (!hop.Contains(p.X, p.Z, InMapHopRules.ServerSlack) || !(p.FeetY >= hop.MinFeetY))
        {
            _log.LogWarning("복귀 칸 거절: {Name} 맵 {Map} 칸 {Code} — 자리 ({X:0.0}, {Z:0.0}) 발 높이 {Y:0.00} 가 출발 칸(x {X0}~{X1}, z {Z0}~{Z1}, 발 ≥ {MinY}) 밖",
                p.Name, p.Room.MapId, code, p.X, p.Z, p.FeetY, hop.X0, hop.X1, hop.Z0, hop.Z1, hop.MinFeetY);
            return true;
        }
        _log.LogInformation("복귀 칸: {Name} 맵 {Map} ({X:0.0}, {Z:0.0}) → ({ToX:0.0}, {ToZ:0.0}) — {Note}", p.Name, p.Room.MapId, p.X, p.Z, hop.ToX, hop.ToZ, hop.Note);
        p.X = hop.ToX; p.Z = hop.ToZ;
        p.FeetY = float.NaN;   // 도착 발 높이는 다음 이동 때
        p.State = MoveState.Idle;
        p.LastMoveAt = DateTime.UtcNow;
        p.Dirty = true;   // 다른 사람에게 새 자리
        p.Session.Send(new S2C_MoveCorrect { Seq = 0, X = hop.ToX, Z = hop.ToZ });
        return true;
    }
}
