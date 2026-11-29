using GhostX.Shared.Net;
using GhostX.Shared.Rules;

namespace GhostX.GameServer.World;

/// <summary>
/// QA-49 (2026-11-30 사용자 지정): 요괴병기 합체 · 해제 동작(원작 상태 0x1d — CA_X_ARMS · CA_X_PET 끝까지) 동안 몬스터 공격 피해 · 피격 반응 없음.
/// 동작 길이 = Shared ArmTransformRules (원작 sap 계열 5종 × 남녀). 클라는 점프 중 Tab 이면 동작을 안 걸므로 서버도 점프 중엔 구간 없음.
/// 몬스터는 그대로 노리고 휘두름(원작 서버 대상 규칙 자료 없음 — 대상에서 빼지 않음) — 맞는 순간에만 빠짐(GameWorld.Combat MonsterHit).
/// 근거 01.Rebuild/03.원작_동작_분석/02-요괴병기_동작.md "합체 · 해제 중 피해 (QA-49)"
/// </summary>
public sealed partial class GameWorld
{
    readonly Dictionary<long, DateTime> _armTransformUntil = new();

    void OnArmTransform(Player p, bool armed, DateTime now)
    {
        if (p.Dead || p.State == MoveState.Jump || p.State == MoveState.Jump2) { _armTransformUntil.Remove(p.CharId); return; }
        var sec = ArmTransformRules.Seconds(p.FamilyId, p.Gender == 1, armed);
        if (sec <= 0f) { _armTransformUntil.Remove(p.CharId); return; }
        _armTransformUntil[p.CharId] = now.AddSeconds(sec);
    }

    bool ArmTransforming(Player p, DateTime now)
    {
        if (!_armTransformUntil.TryGetValue(p.CharId, out var until)) return false;
        if (ArmTransformRules.Invulnerable(now, until)) return true;
        _armTransformUntil.Remove(p.CharId);
        return false;
    }
}
