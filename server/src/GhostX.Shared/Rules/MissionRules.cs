using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 미션 규칙 (서버·클라 공용). 근거 01.Rebuild/03.원작_동작_분석/30-미션_진행.md · 23-원작_UI_창.md §4.
    /// 숫자는 원작 클라(중국판 hmzy.exe — 한국판 exe 는 보호)에서 읽은 값만. 원작에 없는 것은 여기 "원작 숫자 없음" 으로 둔다.
    /// </summary>
    public static class MissionRules
    {
        /// <summary>결과 종류 = 연출 missionscene 종류 (exe 0x7c171f: 0 Fail · 1 Complete · 2 Perfect)</summary>
        public const byte Fail = 0, Complete = 1, Perfect = 2;

        /// <summary>콤보가 끊기는 시간(초): 콤보 표시 상태 4 의 타이머가 3초 이상이면 사라지는 상태 5 로 (exe 0x72b8aa, combo.xml).
        /// 03 문서 영상 측정 "2~3초" 와 맞음. 서버는 이 시간 안에 다음 타가 들어오면 같은 콤보로 셈</summary>
        public const double ComboResetSeconds = 3.0;

        /// <summary>미션 점수 계산식 — <b>원작 숫자 없음</b> (원작 클라에 없음, 23 문서 §8 · 03 문서 미해결). 결정 전까지 0.
        /// 그래서 퍼펙트 조건 중 "점수 N점 이상"(perfect_score &gt; 0)은 달성할 수 없음 — 결정 필요로 보고</summary>
        public static int Score(int monsterKills, int bossKills, int maxCombo, int seconds, int deaths) => 0;

        /// <summary>퍼펙트 조건 3줄 (mission.xml IF1~3): 조건 값이 0 이면 그 줄이 없음 = 달성으로 봄</summary>
        public static (bool ScoreOk, bool TimeOk, bool NoDeathOk) PerfectChecks(MissionDef m, int score, int seconds, int deaths) =>
            (m.PerfectScore <= 0 || score >= m.PerfectScore,
             m.PerfectTime <= 0 || seconds <= m.PerfectTime,
             !m.PerfectNoDeath || deaths == 0);

        public static byte Kind(bool cleared, (bool ScoreOk, bool TimeOk, bool NoDeathOk) c) =>
            !cleared ? Fail : c.ScoreOk && c.TimeOk && c.NoDeathOk ? Perfect : Complete;

        // ---- 클라 연출 시간 (exe) ----

        /// <summary>결과 창 값 하나가 0 → 목표값으로 올라가는 시간 (exe 0x7a3360)</summary>
        public const float ResultCountSeconds = 0.5f;
        /// <summary>마지막 값이 다 오른 뒤 CLICK·LIGHT 깜빡임까지 (exe 0x7a3360)</summary>
        public const float ResultClickDelay = 5.5f;
        /// <summary>mission_title 전체 길이 (exe 0x6c00f1~0x6c036b: 2.0초에 사라지기 시작, 2.2초 끝)</summary>
        public const float TitleSeconds = 2.2f;
    }
}
