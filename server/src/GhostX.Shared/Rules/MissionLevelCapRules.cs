using System;
using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 이슈 #16 미션 안에서만 권장 레벨 초과 시 능력치 제한 (사용자 결정 2026-12-02 — 게시판 #59 파생, 원작에 없는 사용자 지정 기능).
    /// <para>적용: 미션 방(본편 · 미궁)에서 플레이어가 몬스터를 때릴 때만 (기본 공격 · 스킬 · 대쉬 공격 · 요괴병기 패시브 지속 피해). 일반 맵 · 던전 · 클리어한 미션 재도전도 똑같이.</para>
    /// <para>기준 레벨 cap = missions.csv cap_level (미션별_적정_레벨.md §1 적정 레벨 최소값, 표에 없는 미션 · 미궁 = 진입 레벨 + 2 — gen_missions.py).</para>
    /// <list type="bullet">
    /// <item>제한 ① 레벨 차 보정(CombatFormula.LevelFactor, 상한 ×1.3) 때 캐릭터 레벨 = min(레벨, cap)</item>
    /// <item>제한 ② 피해 × (1 − overlevel_pct% × (레벨 − cap)), 바닥 overlevel_min_pct% (tuning.csv 3 · 70, live_override 로 조절)</item>
    /// </list>
    /// 관리자 「미션 보정」에서 미션마다 보정 있음(기본) / 보정 없음 — 운영값 mission.overlevel.{미션} (서버 RuntimeSettings.MissionCapOff).
    /// HP · 방어 · 받는 피해 · 경험치 · 드롭 · 요괴병기 경험치는 그대로. 근거 28-장비_능력치_평판_도감.md §5-2 · 08-결정_답변 끝 절.
    /// </summary>
    public static class MissionLevelCapRules
    {
        /// <summary>
        /// 미션 시작 때 제한 대상에게 보내는 안내 (서버가 판단 → 기존 S2C_SystemNotice 재사용, 프로토콜 변경 없음).
        /// 클라는 이 문장과 같으면 sysmsg 칸 대신 맵 이동 알림과 같은 노란 일시 알림(TownHud.Toast)으로 띄움
        /// </summary>
        public const string NoticeText = "권장 레벨 초과 — 능력치가 제한됩니다";
        /// <summary>원작 sysmsg 노랑 ARGB (0xffffff00 — 23-원작_UI_창.md §1-3)</summary>
        public const uint NoticeColor = 0xffffff00;

        /// <summary>cap 을 넘었는지 (cap ≤ 0 = 미션 방 아님 → 제한 없음)</summary>
        public static bool Over(int level, int cap) => cap > 0 && level > cap;

        /// <summary>제한 ①: 레벨 차 보정에 넣을 캐릭터 레벨 = min(레벨, cap). 미션 방 아니면(cap ≤ 0) 그대로</summary>
        public static int AttackLevel(int level, int cap) => Over(level, cap) ? cap : level;

        /// <summary>
        /// 제한 ②: 플레이어가 주는 피해 배율 = max(바닥, 1 − pct% × (레벨 − cap)). 넘지 않았으면 1.
        /// pct · 바닥이 없거나(−1) 범위 밖이면 검사기가 오류로 잡음 — 여기서는 0~100 으로 잘라 씀
        /// </summary>
        public static double DamageMul(int level, int cap, int overLevelPct, int minPct)
        {
            if (!Over(level, cap)) return 1.0;
            double step = Clamp01(overLevelPct / 100.0), floor = Clamp01(minPct / 100.0);
            double mul = 1.0 - step * (level - cap);
            return mul < floor ? floor : mul > 1.0 ? 1.0 : mul;
        }

        public static double DamageMul(int level, int cap, MissionTuning t) => DamageMul(level, cap, t.OverLevelPct, t.OverLevelMinPct);

        static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;
    }
}
