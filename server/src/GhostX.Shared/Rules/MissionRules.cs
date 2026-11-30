using System;
using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 미션 규칙 (서버·클라 공용). 근거 01.Rebuild/03.원작_동작_분석/30-미션_진행.md · 23-원작_UI_창.md §4.
    /// 숫자는 원작 클라(중국판 hmzy.exe — 한국판 exe 는 보호)에서 읽은 값만. 원작에 없는 것은 여기 "원작 숫자 없음" 으로 둔다.
    /// </summary>
    public static class MissionRules
    {
        /// <summary>
        /// 시티맵에 보이고 들어갈 수 있는 미션 · 던전 (2026-11-30 사용자 「퀘스트 · 레벨 조건이 안 되는데 다 열려 있음」):
        /// 원작 limit 퀘스트 완료(22 문서 §8 — 원작 열린 미션 목록은 서버 값) + 캐릭터 레벨 ≥ 미션 레벨(원작 미션 창 「Lv. N」, list_mission level).
        /// 클라 시티맵 목록 · 서버 OnMissionStart 공용. isDone = 퀘스트 완료 여부
        /// </summary>
        public static bool Open(GhostX.Shared.Data.MissionDef m, int charLevel, System.Func<int, bool> isDone) =>
            charLevel >= m.Level && (m.LimitQuest <= 0 || (isDone != null && isDone(m.LimitQuest)));

        /// <summary>
        /// 잠긴 미션 · 던전의 열림 조건 (2026-11-30 사용자 결정 — 미션 6 limit 11 「기다림의 미학 (히든퀘)」는 원작 그대로 두고 시티맵에서 알려 줌).
        /// 원작 시티맵은 서버가 준 열린 미션만 보여 주고(23 문서 §3-2) 잠긴 미션 표시 · 조건 문구가 없음(zone_seoul.xml · mission.xml · 문자열 표 확인) → 사용자 지정 개선.
        /// Locked 는 늘 !Open 과 같음 (서버 OnMissionStart 거절 규칙 그대로).
        /// </summary>
        public readonly struct MissionLock
        {
            /// <summary>모자란 미션 레벨 (충분하면 0)</summary>
            public readonly int NeedLevel;
            /// <summary>아직 안 끝낸 limit 퀘스트 (끝냈거나 없으면 0)</summary>
            public readonly int LimitQuest;
            /// <summary>limit 퀘스트의 선행 사슬(req_quest)에서 아직 안 끝낸 가장 앞 단계 = 지금 할 퀘스트 (limit 자신이면 0)</summary>
            public readonly int FirstQuest;
            /// <summary>사슬에서 안 끝낸 퀘스트 수 (limit 포함)</summary>
            public readonly int QuestsLeft;
            /// <summary>사슬을 따라가다 quests.csv 에 없는 번호를 만남 (0 = 없음) — 클라가 Error 로그</summary>
            public readonly int MissingQuest;

            public MissionLock(int needLevel, int limitQuest, int firstQuest, int questsLeft, int missingQuest)
            { NeedLevel = needLevel; LimitQuest = limitQuest; FirstQuest = firstQuest; QuestsLeft = questsLeft; MissingQuest = missingQuest; }

            public bool Locked => NeedLevel > 0 || LimitQuest > 0;
        }

        /// <summary>잠긴 이유: 레벨 부족 · limit 퀘스트 미완료(+ 선행 사슬에서 지금 할 가장 앞 단계)</summary>
        public static MissionLock LockOf(GameData d, MissionDef m, int charLevel, Func<int, bool> isDone)
        {
            int needLv = charLevel >= m.Level ? 0 : m.Level;
            if (m.LimitQuest <= 0 || (isDone != null && isDone(m.LimitQuest))) return new MissionLock(needLv, 0, 0, 0, 0);
            int q = m.LimitQuest, first = 0, left = 0, missing = 0;
            var seen = new System.Collections.Generic.HashSet<int>();
            while (q > 0 && (isDone == null || !isDone(q)) && seen.Add(q))
            {
                if (!d.Quests.TryGetValue(q, out var def)) { missing = q; break; }
                left++; first = q;
                q = def.ReqQuest;
            }
            return new MissionLock(needLv, m.LimitQuest, first == m.LimitQuest ? 0 : first, left, missing);
        }

        /// <summary>
        /// 진행창 미션 안내 「미션! 강행돌파!」(s_00559) + 「- [blue]시티맵[/blue]에 입장하여 [blue]미션N[/blue]을 클리어한다.」(s_00557 · 1000 이상은 이름 s_00558)에 올릴 미션
        /// (원작 0x70bad0, 미션 밖에서만 — 22 문서 §7-1: 시작 퀘스트 레벨 범위 · 선행 완료, 아직 안 깬 미션).
        /// 리메이크: 들어갈 수 있는 것(Open — 서버 OnMissionStart 와 같은 규칙) + 아직 안 깸 = 클리어 퀘스트(ok_quest) 미완료 (원작 클리어 = okquest 완료, 22 §8).
        /// 미션 실패 · 후송 뒤에도 미션 퀘스트는 남고(원작 「진행이 저장되어 이어서 함」 0x49a920) 진행창은 미션 밖에서 미션 퀘스트를 숨기므로(원작 0x70c491) 이 안내가 다시 들어가는 길 (2026-11-30 「첫 퀘스트에서 죽으니까 메인퀘가 날라갔다」).
        /// </summary>
        public static bool GuideListed(GhostX.Shared.Data.MissionDef m, int charLevel, System.Func<int, bool> isDone) =>
            m.OkQuest > 0 && isDone != null && !isDone(m.OkQuest) && Open(m, charLevel, isDone);

        /// <summary>결과 종류 = 연출 missionscene 종류 (exe 0x7c171f: 0 Fail · 1 Complete · 2 Perfect)</summary>
        public const byte Fail = 0, Complete = 1, Perfect = 2;

        /// <summary>콤보가 끊기는 시간(초): 콤보 표시 상태 4 의 타이머가 3초 이상이면 사라지는 상태 5 로 (exe 0x72b8aa, combo.xml).
        /// 03 문서 영상 측정 "2~3초" 와 맞음. 서버는 이 시간 안에 다음 타가 들어오면 같은 콤보로 셈</summary>
        public const double ComboResetSeconds = 3.0;

        /// <summary>
        /// 미션 클리어 장면 전에 원작 클라가 불러오는 맵 (0x49b0e0 의 0x553290 인자 — 0x49b153 · 0x49b234 · 0x49b39a · 0x49b3cf, 27 문서 §2-3), 없으면 0.
        /// 원작은 그 맵에 캐릭터를 세움(장면 끝 0x557720: es9 → 120 · es43 → 906) → 리메이크는 클리어 뒤 나가기 목적지로 씀 (리메이크 게임 맵에 있을 때만).
        /// 그 밖 미션은 원작이 클리어 뒤 어디로 옮기는지 자료 없음 → ok_map (30 문서 §5)
        /// </summary>
        /// <summary>클리어 결과 창 자동 [확인] 초 (사용자 결정 2026-11-30 자동 나가기 — 원작은 누를 때까지, **추정**: 값 8칸 × 0.5초 + CLICK 5.5초 뒤)</summary>
        public const float ResultAutoOkSeconds = 12f;
        /// <summary>랭킹2 자동 닫기 초 (**추정**)</summary>
        public const float Ranking2AutoCloseSeconds = 6f;
        /// <summary>결과 연출 missionscene 합 (30 문서 §6 단계 합 약 5.5초, **추정**)</summary>
        public const float ResultSceneSeconds = 5.5f;
        /// <summary>
        /// 클리어 뒤 서버가 직접 옮기기까지 (클라가 나가기를 못 보냈을 때의 보증). 어떤 장면도 끊지 않게:
        /// 미션 방에서 트는 보스 처치 장면 + 클리어 장면 scenetime 최대 합 57초(미션 27 = 보스 처치 es125 10 + 클리어 es127 47, event_scenes.csv) + 결과 연출 5.5 + 결과 창 12 + 랭킹2 6
        /// + 장면 페이드 (0.35 + 0.45) × 2 + 여유 → 120초. 장면이 길어지면 Shared 테스트(MissionAutoLeaveTests)가 깨짐
        /// </summary>
        public const double AutoLeaveFallbackSeconds = 120;

        public static int ClearStageMap(int missionId) => missionId switch { 1 => 120, 10 => 906, 28 => 235, 29 => 26, _ => 0 };

        /// <summary>
        /// 미션 점수 — 원작 계산식 없음(서버) → 사용자 결정 M1 (2026-11-28, 09-결정_적용_수치.md · 30 문서 §12), 값은 data/tuning.csv mission.*:
        /// P × (45·처치율 + 15·보스율 + 25·T + 20·min(1, 최대콤보/50) + 20·노데쓰 − 5·사망 수) ÷ 100, 10점 단위 내림, 0 미만 없음.
        /// P = 원작 perfect_score (없으면 default_score 22,000 — 랭킹용). 처치율 · 보스율 = 파티 합 ÷ 원작 배치표 수(mob_count · boss_count, 최대 1, 보스 없으면 1).
        /// T = 기준 시간(원작 perfect_time, 없으면 mob_count × 8초)의 75% 이내 1 · 150% 이상 0 · 사이 직선
        /// </summary>
        public static int Score(MissionDef m, MissionTuning t, int monsterKills, int bossKills, int maxCombo, int seconds, int deaths)
        {
            double p = m.PerfectScore > 0 ? m.PerfectScore : t.DefaultScore;
            double k = m.MobCount > 0 ? Math.Min(1.0, monsterKills / (double)m.MobCount) : 1.0;
            double b = m.BossCount > 0 ? Math.Min(1.0, bossKills / (double)m.BossCount) : 1.0;
            double refSec = m.PerfectTime > 0 ? m.PerfectTime : m.MobCount * (double)t.SecPerMob;
            double tt = 1.0;
            if (refSec > 0)
            {
                double full = refSec * t.TimeFullPct / 100.0, zero = refSec * t.TimeZeroPct / 100.0;
                tt = seconds <= full ? 1.0 : seconds >= zero ? 0.0 : (zero - seconds) / (zero - full);
            }
            double c = Math.Min(1.0, maxCombo / (double)Math.Max(1, t.ComboFull));
            double sum = t.ScoreKill * k + t.ScoreBoss * b + t.ScoreTime * tt + t.ScoreCombo * c + (deaths == 0 ? t.ScoreNoDeath : 0) - t.ScoreDeath * deaths;
            double raw = p * sum / 100.0;
            int round = Math.Max(1, t.ScoreRound);
            return raw <= 0 ? 0 : (int)Math.Floor(raw / round) * round;
        }

        /// <summary>
        /// 미션 결과 EXP — 원작 값은 서버(퀘스트 보상)라 없음 → 사용자 결정 M2: 권장 레벨 L → L+1 필요 경험치(data/exp.csv 를 그때그때 읽음) ×
        /// exp_complete_pct%(클리어) · exp_perfect_pct%(퍼펙트) · 실패 0. 파티원 각자 — 실제 지급은 첫 클리어만(ExpFor)
        /// </summary>
        public static long Exp(GameData d, MissionDef m, byte kind)
        {
            int pct = kind == Perfect ? d.Tuning.Mission.ExpPerfectPct : kind == Complete ? d.Tuning.Mission.ExpCompletePct : 0;
            if (pct <= 0) return 0;
            long need = Math.Max(0, d.ExpToNext(Math.Max(1, m.Level)));
            return need * pct / 100;
        }

        /// <summary>
        /// 실제 지급 결과 EXP — 사용자 결정 2026-11-30 (피드백 19 「경험치가 빨리 오름」): 캐릭터마다 그 미션 **첫 클리어만** Exp() 값, 반복 클리어는 0.
        /// 원작 클리어 퀘스트(okquest, 예 51 「징벌의 시간」) EXP 는 원작 값이라 반복해도 그대로 (GameWorld.Quest). 첫 클리어 = character_mission.cleared 가 없던 때
        /// </summary>
        public static long ExpFor(long exp, bool firstClear) => firstClear ? Math.Max(0, exp) : 0;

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
