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
        /// 캐릭터(px,pz · 방향 dirDeg — 0 = +Z, 시계 방향) 앞 부채꼴(전체 각 arcDeg, 반지름 range) 안인가. arcDeg ≥ 360 이면 원.
        /// 몸이 겹친 대상(중심 거리 ≤ overlap — tuning basic.overlap_cm, 피드백 #35)은 방향과 상관없이 안: 몬스터와 몸이 겹치면 중심이 캐릭터 옆 · 뒤로 넘어가
        /// 앞 반원에서 빠지던 것(예전엔 거의 같은 자리 1cm 만 봐줌).
        /// </summary>
        public static bool InFan(float px, float pz, float dirDeg, float tx, float tz, float range, float arcDeg, float overlap = 0f)
        {
            float dx = tx - px, dz = tz - pz;
            float d2 = dx * dx + dz * dz;
            if (d2 <= overlap * overlap) return true;
            if (d2 > range * range) return false;
            if (arcDeg >= 360f || d2 < 1e-4f) return true;
            double rad = dirDeg * Math.PI / 180.0;
            double cos = (dx * Math.Sin(rad) + dz * Math.Cos(rad)) / Math.Sqrt(d2);
            return cos >= Math.Cos(arcDeg * 0.5 * Math.PI / 180.0) - 1e-6;
        }

        /// <summary>
        /// 범위 안 대상 번호(목록 인덱스) — 가까운 순, maxTargets &gt; 0 이면 그만큼만 (0 = 범위 안 전부). overlap = 몸 겹침 거리(InFan)
        /// </summary>
        public static List<int> Pick(IReadOnlyList<(float X, float Z)> targets, float px, float pz, float dirDeg, float range, float arcDeg, int maxTargets, float overlap = 0f)
        {
            var hits = new List<(int I, float D2)>();
            for (int i = 0; i < targets.Count; i++)
            {
                var t = targets[i];
                if (!InFan(px, pz, dirDeg, t.X, t.Z, range, arcDeg, overlap)) continue;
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

        /// <summary>판정 거리 여유 (지연으로 클라가 본 위치와 어긋나는 몫, m) — 서버 GameWorld.RangeSlack · 클라 타격 예측이 같은 값</summary>
        public const float RangeSlack = 0.5f;

        /// <summary>
        /// QA-55 (2026-11-30 메인 결정): 기본 공격 · 대쉬 공격 한 타의 타격 시점(초). tuning basic.hit_at_pct = 0 이면 <b>원작 sap atk 시각</b>(originalAtk, 01 문서 §4-2),
        /// 0 보다 크면 그 동작 길이 × % (사용자가 바꿔 볼 수 있게 남김). 값이 없으면(−1) −1 (호출 쪽이 Error 로그)
        /// </summary>
        public static double HitAtSeconds(TuningDef t, float clipLenSec, float originalAtk) =>
            t.BasicHitAtPct < 0 ? -1 : t.BasicHitAtPct == 0 ? Math.Max(0f, originalAtk) : Math.Max(0f, clipLenSec) * t.BasicHitAtPct / 100.0;

        /// <summary>HitAtSeconds 를 ms 로 (C2S_UseSkill.HitDelayMs). 서버 상한(700ms)은 서버가 자름</summary>
        public static int HitDelayMs(TuningDef t, float clipLenSec, float originalAtk)
        {
            var s = HitAtSeconds(t, clipLenSec, originalAtk);
            return s < 0 ? -1 : (int)Math.Round(s * 1000.0);
        }

        /// <summary>전방 직선 스킬 판정 (길이 len, 폭 width, dir 0 = +Z 시계) — 서버 · 클라 타격 예측 공용 (SkillAreaRules). 몸이 겹친 대상(≤ overlap)은 방향과 상관없이 안</summary>
        public static bool InLine(float px, float pz, float dirDeg, float tx, float tz, float len, float width, float overlap = 0f)
        {
            double rad = dirDeg * Math.PI / 180.0;
            double fx = Math.Sin(rad), fz = Math.Cos(rad);
            double dx = tx - px, dz = tz - pz;
            if (dx * dx + dz * dz <= (double)overlap * overlap) return true;
            double along = dx * fx + dz * fz, side = Math.Abs(dx * fz - dz * fx);
            return along >= -0.5 && along <= len + RangeSlack && side <= width * 0.5 + RangeSlack;
        }

        /// <summary>tuning.csv basic.max_targets (0 = 범위 안 전부)</summary>
        public static int MaxTargets(TuningDef t) => t.BasicMaxTargets;

        /// <summary>
        /// 몸 겹침 거리(m) = tuning.csv basic.overlap_cm ÷ 100 (피드백 #35 2026-12-01 — 원작 숫자 없음: 리메이크 몸 반지름 0.5(CharacterView.Radius) × 2 = 두 몸이 닿는 거리).
        /// 이 안의 몬스터는 기본 공격 · 스킬 모두 방향과 상관없이 맞음
        /// </summary>
        public static float Overlap(TuningDef t) => Math.Max(0, t.BasicOverlapCm) / 100f;
    }
}
