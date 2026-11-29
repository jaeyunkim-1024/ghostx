using System;
using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 드롭 상자 시간 · 자동 줍기 판정 (QA-35, 2026-11-29 — 근거 01.Rebuild/03.원작_동작_분석/03-몬스터_전투_UI.md §6-1-1 · §6-6).
    /// 값은 전부 data/tuning.csv drop.* 한 곳 (서버 GameWorld.Items · 클라 DropBoxFx 가 같은 값을 읽음).
    /// 원작(중국판 hmzy.exe 드롭 관리자 0x88f38c):
    ///  · 출발 지연 = 거리(m) × 0.5초 (0x4ebc7d 타이머 −거리, 음수일 땐 두 배로 흐름 0x4ec123) → drop.pop_delay_ms_per_m 500
    ///  · 튀어나옴 0.75초 (0x838a34): 가로 = 출발→착지 직선 u, 높이 = 착지 + 4u(1−u)×1 → drop.pop_ms 750
    ///  · 자동 줍기 = 상태 ≤ 2 (0x4ebdaa — 튀어나오는 중(상태 1)도 포함!) 이고 상자 <b>지금 위치</b>가 수평 0.8(0x838a5c) · 높이 차 0.5(0x838d38) 안
    ///    → 착지를 기다리지 않음. 몬스터 곁이면 튀어나오자마자, 착지점 곁이면 착지 직전(u ≥ 0.854)에 주움 → drop.pickup_height_cm 50
    ///  · 수평 반경은 사용자 지정 2.5 m (2026-11-28, 원작 0.8) → drop.pickup_range_cm 250
    ///  · 빨려 들어감 0.75초 (상태 4, 0x4ebfbb) → drop.suck_ms 750
    /// 서버엔 캐릭터 · 상자 발 높이가 없어 높이 차는 "튀어나옴 곡선 높이 4u(1−u)" 로만 봄 (같은 바닥 기준).
    /// </summary>
    public static class DropPickupRules
    {
        /// <summary>튀어나옴 꼭대기 높이 (원작 4u(1−u)×1)</summary>
        public const float PopPeak = 1f;

        /// <summary>몬스터 → 착지점 거리(m)에 따른 출발 지연 초</summary>
        public static double PopDelaySeconds(TuningDef t, float dist) => Math.Max(0f, dist) * t.DropPopDelayMsPerM / 1000.0;

        public static double PopSeconds(TuningDef t) => t.DropPopMs / 1000.0;

        public static float RangeM(TuningDef t) => t.DropPickupRangeCm / 100f;

        /// <summary>
        /// QA-45 (2026-11-30 사용자 지정 — "서버 응답 기다리지 말고 0.5초 만에 바로", 이벤트 방식): drop.instant_pick 1 이면 처치 순간 서버가 상자를
        /// 막타 캐릭터 몫으로 정해 DropSpawn + DropDespawn(주운 사람)을 한 번에 보내고 가방 DB 는 뒤에서. 0 = 원작식 근접 자동 줍기(PickPoint)
        /// </summary>
        public static bool InstantPick(TuningDef t) => t.DropInstantPick == 1;

        /// <summary>
        /// 지금 줍기 판정에 쓸 상자 위치. popLeft = 튀어나옴 시작까지 남은 초(양수면 아직 안 나옴), landLeft = 착지까지 남은 초.
        /// 결과 Ok = false 면 아직 줍지 못함(나오기 전 · 공중 높이 &gt; drop.pickup_height_cm).
        /// </summary>
        public static (bool Ok, float X, float Z) PickPoint(TuningDef t, double popLeft, double landLeft,
                                                             float fromX, float fromZ, float landX, float landZ)
        {
            if (landLeft <= 0) return (true, landX, landZ);   // 바닥
            if (popLeft > 0) return (false, 0f, 0f);           // 출발 지연 중 (원작: 보이지 않음)
            var pop = landLeft - popLeft;                       // 튀어나옴 전체 길이
            float u = pop <= 0 ? 1f : (float)Math.Min(1.0, Math.Max(0.0, 1.0 - landLeft / pop));
            float h = 4f * u * (1f - u) * PopPeak;
            if (h > t.DropPickupHeightCm / 100f) return (false, 0f, 0f);   // 공중 — 원작 높이 차 0.5 밖
            return (true, fromX + (landX - fromX) * u, fromZ + (landZ - fromZ) * u);
        }
    }
}
