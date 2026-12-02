using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using GhostX.Shared.Data;
using GhostX.Shared.Net;

namespace GhostX.Shared.Rules
{
    /// <summary>수락 결과 = 원작 번호 (중국판 exe 0x5974d0 결과표, 문장 s_01609 · s_01937~01944). −30 아래는 원작 표에 없는 리메이크 사유 (클라는 원작처럼 "Error 코드" 문구)</summary>
    public enum QuestAcceptResult : sbyte
    {
        Ok = 0,
        AlreadyDone = -3,     // 이미 완료된 퀘스트 입니다.
        InProgress = -4,      // 지금 진행중인 퀘스트 입니다.
        ReqQuest = -9,        // 선행 퀘스트가 수행이 되지 않았습니다.
        TimeLimitOne = -11,   // 시간 제한 퀘스트는 1개만 수행할 수 있습니다.
        Condition = -13,      // 퀘스트를 받는 조건이 맞지 않습니다.
        Level = -15,          // 퀘스트를 수행하는데 적합한 레벨이 아닙니다.
        ListFull = -16,       // 퀘스트 목록이 꽉 찼습니다.
        // 리메이크 사유
        NoQuest = -30,
        TooFar = -31,
        Busy = -32,
        DbError = -33,
    }

    /// <summary>완료 결과 = 원작 번호 (0x5986d0 결과표, 문장 s_01946~01950)</summary>
    public enum QuestCompleteResult : sbyte
    {
        Ok = 0,
        NotDone = -4,     // 퀘스트가 완료되지 않았습니다.
        NoSpace = -12,    // 보상을 받기위한 공간이 부족 합니다.
        TimeOver = -14,   // 시간내로 퀘스트를 완료하지 못했습니다.
        Trading = -100,   // 거래중 일때는 퀘스트 완료를 할 수 없습니다.
        // 리메이크 사유
        NoQuest = -30,
        TooFar = -31,
        Busy = -32,
        DbError = -33,
        /// <summary>보상 아이템이 items.csv 에 아직 없음 (아이템 변환기 대기 — 몰래 빼지 않고 완료 거절 + 서버 Error 로그)</summary>
        RewardMissing = -34,
        BadPick = -35,
    }

    /// <summary>포기 결과 (0x59ab29: 0 → s_01611, −8 → s_01959 "퀘스트 포기가 불가능합니다.")</summary>
    public enum QuestGiveUpResult : sbyte { Ok = 0, NotAllowed = -8 }

    /// <summary>조사 결과 (원작은 거절이면 "조사할 수 없는 물체입니다." s_01958 한 문장 — 아래 음수는 리메이크 사유)</summary>
    public enum QuestInvestigateResult : sbyte { Ok = 0, NotQuest = -1, NoPoint = -2, TooFar = -3, AlreadyDone = -4, Moved = -5, Busy = -6 }

    /// <summary>퀘스트 규칙 (서버 판정 + 클라 안내 공용). 근거 01.Rebuild/03.원작_동작_분석/22-퀘스트_시스템.md</summary>
    public static class QuestRules
    {
        /// <summary>완료 비트셋 크기 (2048바이트 = 16384비트, migration 016). 원작 4,096 보다 큼 — 중국판 재할당 번호 10248 까지</summary>
        public const int MaxQuestId = 2048 * 8;
        /// <summary>
        /// 동시 진행 최대 개수. <b>원작 클라에 숫자 없음</b> (서버 −16 만) → progressquest.xml 예시 제목 "(4/10)" 의 10 (추정 — 22 §9)
        /// </summary>
        public const int MaxActive = 10;
        /// <summary>조사 지점 거리 (m). <b>원작 클라에 없음</b> → NPC 말 거는 거리(talk_range 3 m, 추정)와 같게 (22 §3-4)</summary>
        public const float InvestigateRange = 3f;
        /// <summary>
        /// 전화 퀘스트를 거절하면 이만큼(초) 뒤 다시 전화 (리메이크 사용자 개선 2026-12-03 — 원작은 한 번만, 22 §4-3).
        /// 실시간(서버 UTC) 기준 · 로그아웃 · 맵 이동 사이에도 흐름. 다시 거는 조건은 첫 전화와 같음(그 방 activate_map 에 delay 초 머묾)
        /// </summary>
        public const int PhoneRecallSeconds = 600;
        /// <summary>전화 거절 순간 화면 안내 (맵 이동 알림 자리 — 사용자 지정 문구 2026-12-03)</summary>
        public const string PhoneRecallNotice = "10분 뒤 다시 전화가 걸려옵니다.";

        // ------------------------------------------------------------------ 포기

        /// <summary>
        /// 휴대폰 퀘스트 창 [포기] 가능 여부 (서버 판정 + 클라 단추 공용).
        /// 원작은 실패(상태 5)한 퀘스트만 (s_00595 "실패한 퀘스트만 포기가 가능합니다.", 22 §4-9).
        /// <b>사용자 결정(12-01, 피드백 #32): 원작은 실패 시에만 → 언제든 포기 가능</b> — 받은 퀘스트(진행 3 · 달성 4 · 실패 5)면 상태 구분 없이 포기.
        /// 전화 온 기록(2) · 기록 없음(0)은 받은 퀘스트가 아니라 포기 대상 아님.
        /// </summary>
        public static bool CanGiveUp(QuestState state) =>
            state == QuestState.Progress || state == QuestState.Ready || state == QuestState.Failed;

        /// <summary>로그용 상태 이름 (한글)</summary>
        public static string StateKo(QuestState state) => state switch
        {
            QuestState.None => "없음",
            QuestState.Available => "전화 옴",
            QuestState.Progress => "진행",
            QuestState.Ready => "달성",
            QuestState.Failed => "실패",
            _ => $"알 수 없음({(int)state})",
        };

        // ------------------------------------------------------------------ 완료 비트셋

        public static bool IsDone(byte[] bits, int quest)
        {
            int i = quest - 1;
            if (quest < 1 || bits == null || (i >> 3) >= bits.Length) return false;
            return (bits[i >> 3] & (1 << (i & 7))) != 0;
        }

        /// <summary>비트 켜기 (모자라면 늘린 배열을 돌려줌)</summary>
        public static byte[] SetDone(byte[] bits, int quest)
        {
            if (quest < 1 || quest > MaxQuestId) throw new ArgumentOutOfRangeException(nameof(quest));
            int i = quest - 1;
            bits ??= Array.Empty<byte>();
            if ((i >> 3) >= bits.Length)
            {
                var nb = new byte[(i >> 3) + 1];
                Buffer.BlockCopy(bits, 0, nb, 0, bits.Length);
                bits = nb;
            }
            bits[i >> 3] |= (byte)(1 << (i & 7));
            return bits;
        }

        // ------------------------------------------------------------------ 번호 규칙

        /// <summary>
        /// 퀘스트의 NPC 번호(미션 안 = 미션×10000 + NPC)가 이 맵의 이 NPC 인지. 미션 번호가 붙은 NPC 는 그 미션 맵(미션×10000 + 맵)에 선 같은 NPC
        /// (원작 규칙 22 §3-3, 필드 안내가 미션×0x2710 + 번호를 되돌리는 0x70c1f0)
        /// </summary>
        public static bool NpcMatches(int questNpc, int npcId, int mapId)
        {
            if (questNpc == npcId) return true;
            if (questNpc < 10000) return false;
            return questNpc % 10000 == npcId && mapId / 10000 == questNpc / 10000;
        }

        /// <summary>
        /// 처치·드롭 목표(code = 원작 몬스터 번호, 미션 몹 = 미션×10000 + 번호)가 이 몬스터인지.
        /// 리메이크 번호가 같거나, 같은 판(KR/CN) 몬스터의 원작 번호가 같으면 (예 리메이크 1001 미궁의 미글 = 원작 10010008)
        /// </summary>
        public static bool MonsterMatches(QuestDef q, int code, MonsterDef m) =>
            code == m.Id || (m.OrigId != 0 && code == m.OrigId && string.Equals(m.Origin, q.Origin, StringComparison.Ordinal));

        // ------------------------------------------------------------------ 수락 조건 (서버가 최종 판정, 클라는 안내·머리 위 표시에 씀 — 22 §4-2)

        /// <summary>플레이어 퀘스트 상태 (서버·클라 공용 질의)</summary>
        public interface IQuestBook
        {
            bool IsDone(int quest);
            QuestState StateOf(int quest);
            int ActiveCount { get; }
            /// <summary>진행 중(실패 포함)인 시간 제한 퀘스트가 있는지</summary>
            bool HasTimed(GameData d);
        }

        /// <summary>수락 조건 (레벨 · 선행 · 진행 중 조건 · 미완료 · 목록 수 · 시간 제한 1개). NPC·맵 위치는 따로</summary>
        public static QuestAcceptResult CanAccept(GameData d, QuestDef q, int level, IQuestBook book)
        {
            var st = book.StateOf(q.Id);
            if (st != QuestState.None) return QuestAcceptResult.InProgress;
            if (book.IsDone(q.Id) && !q.Repeatable) return QuestAcceptResult.AlreadyDone;
            // QA-57: 원작 기간 한정 시즌 이벤트(크리스마스 사슬)는 새로 안 줌 → 원작 −13 "받는 조건이 맞지 않습니다" (제안 · 전화 · NPC 목록 · 머리 위 표시 · 안내 모두 이 규칙)
            if (q.Event) return QuestAcceptResult.Condition;
            if (level < q.ReqLevel || (q.EndLevel > 0 && level > q.EndLevel)) return QuestAcceptResult.Level;
            if (q.ReqQuest != 0 && !book.IsDone(q.ReqQuest)) return QuestAcceptResult.ReqQuest;
            if (q.ProQuest != 0 && book.StateOf(q.ProQuest) == QuestState.None) return QuestAcceptResult.Condition;
            if (book.ActiveCount >= MaxActive) return QuestAcceptResult.ListFull;
            if (q.TimeLimit > 0 && book.HasTimed(d)) return QuestAcceptResult.TimeLimitOne;
            return QuestAcceptResult.Ok;
        }

        /// <summary>목표 칸 수 (원작: 세 칸 모두 현재 ≥ 목표 → 달성 0x748100. 빈 칸 = 0 ≥ 0)</summary>
        public static bool Achieved(QuestDef q, byte[] counts)
        {
            foreach (var o in q.Objectives)
                if ((counts != null && o.Slot - 1 < counts.Length ? counts[o.Slot - 1] : 0) < o.Count) return false;
            return true;
        }

        /// <summary>진행창 제목 색 (0x70c4ed): special 빨강 0xffbc0d0d · 레벨 > 권장 초록 0xff4acb0b · = 노랑 0xfff9c802 · &lt; 주황 0xfffd8005</summary>
        public static uint TitleColor(QuestDef q, int level) =>
            q.Special ? 0xffbc0d0du : level > q.RecLevel ? 0xff4acb0bu : level == q.RecLevel ? 0xfff9c802u : 0xfffd8005u;

        // ------------------------------------------------------------------ 대화 표기 (22 §5)

        /// <summary>
        /// [name] → [green]이름[/green] (0x7e13e8), [subject1] 은/는 · [subject2] 이/가 · [object] 을/를 = 바로 앞 글자 받침에 맞춤 (0x44bd20).
        /// 색 표기([blue] 등)·[nl] 은 그대로 둠 (그리는 쪽이 바꿈)
        /// </summary>
        public static string Format(string text, string playerName)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var s = text.Replace("[name]", "[green]" + (playerName ?? "") + "[/green]");
            if (s.IndexOf("[subject", StringComparison.Ordinal) < 0 && s.IndexOf("[object]", StringComparison.Ordinal) < 0) return s;
            var sb = new StringBuilder();
            int i = 0;
            while (i < s.Length)
            {
                if (s[i] == '[')
                {
                    int e = s.IndexOf(']', i);
                    if (e > i)
                    {
                        var tag = s.Substring(i + 1, e - i - 1);
                        string? josa = tag == "subject1" ? Pick(sb, "은", "는") : tag == "subject2" ? Pick(sb, "이", "가") : tag == "object" ? Pick(sb, "을", "를") : null;
                        if (josa != null) { sb.Append(josa); i = e + 1; continue; }
                    }
                }
                sb.Append(s[i]);
                i++;
            }
            return sb.ToString();
        }

        /// <summary>앞에 쓴 글(색 표기 제외)의 마지막 한글 받침 유무로 고름. 한글이 아니면 받침 없음 쪽 (추정 — 원작 함수 0x44bd20 의 비한글 처리 미확인)</summary>
        static string Pick(StringBuilder sb, string withBatchim, string without)
        {
            var t = sb.ToString();
            int k = t.Length - 1;
            while (k >= 0)
            {
                if (t[k] == ']')
                {
                    int open = t.LastIndexOf('[', k);
                    if (open >= 0) { k = open - 1; continue; }
                }
                break;
            }
            if (k < 0) return without;
            char c = t[k];
            if (c >= 0xAC00 && c <= 0xD7A3) return (c - 0xAC00) % 28 != 0 ? withBatchim : without;
            return without;
        }

        /// <summary>색·줄바꿈 표기를 뺀 글 (제목·로그용)</summary>
        public static string Plain(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var sb = new StringBuilder();
            int i = 0;
            while (i < text.Length)
            {
                if (text[i] == '[')
                {
                    int e = text.IndexOf(']', i);
                    if (e > i)
                    {
                        var tag = text.Substring(i + 1, e - i - 1);
                        if (tag == "nl") { sb.Append(' '); i = e + 1; continue; }
                        var t = tag.TrimStart('/');
                        if (t.Length > 0 && t.All(char.IsLetter) && t.All(ch => ch < 128)) { i = e + 1; continue; }
                    }
                }
                sb.Append(text[i]);
                i++;
            }
            return sb.ToString();
        }
    }
}
