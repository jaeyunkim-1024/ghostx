using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// QA-54 (2026-11-30 메인 결정): 스킬 · 대쉬 공격 시전 skill.after_ms(0.5초) 뒤 다른 행동(기본 공격 · 스킬 · 대쉬 공격 · 달리기 · 점프 · 대쉬)이 오면
/// 그 캐릭터의 남은 예약 타격(_skillHits 중 Cancelable)을 지움 — 이미 나간 타격은 그대로. 새 패킷 없음(프로토콜 그대로). 판정 = Shared SkillAfterRules
/// </summary>
public sealed partial class GameWorld
{
    void CancelSkillHitsOnAction(Player p)
    {
        if (_skillHits.Count == 0) return;
        var now = DateTime.UtcNow;
        int removed = 0;
        for (int i = _skillHits.Count - 1; i >= 0; i--)
        {
            var h = _skillHits[i];
            if (h.Caster != p || !h.Cancelable || !SkillAfterRules.CanCancel(_data.Tuning, h.CastAt, now)) continue;
            _skillHits.RemoveAt(i);
            removed++;
        }
        if (removed > 0) _log.LogDebug("스킬 끊기: {Name} 의 남은 타격 {Count}개 취소 (스킬 뒤 다른 행동)", p.Name, removed);
    }
}
