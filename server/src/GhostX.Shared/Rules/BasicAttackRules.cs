using System;
using System.Collections.Generic;
using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 기본 공격(3001 · 점프 공격 · 대쉬 연타 3004 · 잡고 치기 3006) 타격 범위 (QA-46, 2026-11-30 — 근거 01.Rebuild/03.원작_동작_분석/38-기본공격_타격범위.md).
    /// 원작(중국판 hmzy.exe): 기본 공격 패킷 0xbcd(0x42f740) = 캐릭터 번호 · 연타 단계 · 위치 · 8방향(각 &gt;&gt; 13) · 방향 벡터 — <b>대상 목록이 없음</b>.
    /// A 키 처리(0x41f6c0~0x41f97f)에도 몬스터를 고르는 코드가 없음 → 맞는 몬스터는 원작 서버가 캐릭터 위치 · 방향으로 범위 판정(한 마리로 고르지 않음).
    /// 원작 서버는 유실 → 범위 숫자는 원작 숫자 없음: 거리 = 계열 기본 공격 사거리(families.csv attack_range), 각도 · 최대 수 = data/tuning.csv basic.*.
    /// </summary>
    public static class BasicAttackRules
    {
        /// <summary>
        /// 캐릭터(px,pz · 방향 dirDeg — 0 = +Z, 시계 방향) 앞 부채꼴(전체 각 arcDeg, 반지름 range) 안인가. 몸이 겹친(거의 같은 자리) 대상은 방향과 상관없이 안.
        /// arcDeg ≥ 360 이면 원.
        /// </summary>
        public static bool InFan(float px, float pz, float dirDeg, float tx, float tz, float range, float arcDeg)
        {
            float dx = tx - px, dz = tz - pz;
            float d2 = dx * dx + dz * dz;
            if (d2 > range * range) return false;
            if (arcDeg >= 360f || d2 < 1e-4f) return true;
            double rad = dirDeg * Math.PI / 180.0;
            double cos = (dx * Math.Sin(rad) + dz * Math.Cos(rad)) / Math.Sqrt(d2);
            return cos >= Math.Cos(arcDeg * 0.5 * Math.PI / 180.0) - 1e-6;
        }

        /// <summary>
        /// 범위 안 대상 번호(목록 인덱스) — 가까운 순, maxTargets &gt; 0 이면 그만큼만 (0 = 범위 안 전부).
        /// </summary>
        public static List<int> Pick(IReadOnlyList<(float X, float Z)> targets, float px, float pz, float dirDeg, float range, float arcDeg, int maxTargets)
        {
            var hits = new List<(int I, float D2)>();
            for (int i = 0; i < targets.Count; i++)
            {
                var t = targets[i];
                if (!InFan(px, pz, dirDeg, t.X, t.Z, range, arcDeg)) continue;
                float dx = t.X - px, dz = t.Z - pz;
                hits.Add((i, dx * dx + dz * dz));
            }
            hits.Sort((a, b) => a.D2.CompareTo(b.D2));
            var r = new List<int>(hits.Count);
            foreach (var h in hits)
            {
                if (maxTargets > 0 && r.Count >= maxTargets) break;
                r.Add(h.I);
            }
            return r;
        }

        /// <summary>tuning.csv basic.arc_deg (전체 각도)</summary>
        public static float ArcDeg(TuningDef t) => t.BasicArcDeg;

        /// <summary>세검 대쉬 연타 WINDMILL(3004, 회전 베기) = 둘레 360° (2026-11-30 메인 결정 — 원작 숫자 없음), 그 밖 = basic.arc_deg</summary>
        public const float WindmillArcDeg = 360f;

        public static float ArcDeg(TuningDef t, int skillId) => skillId == DashAttackRules.Windmill ? WindmillArcDeg : t.BasicArcDeg;

        /// <summary>tuning.csv basic.max_targets (0 = 범위 안 전부)</summary>
        public static int MaxTargets(TuningDef t) => t.BasicMaxTargets;
    }
}
