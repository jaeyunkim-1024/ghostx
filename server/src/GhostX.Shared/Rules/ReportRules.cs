using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 인게임 리포트 (사용자 요청 2026-12-04 — 원작에 없는 리메이크 기능): 화면 왼쪽 아래 [리포트] → 그 순간 스크린샷 + 본문 → 피드백 게시판 QA 글(API /feedback/form).
    /// 제목 · 본문 짜는 규칙을 한 곳에 (클라 TownController.Report 가 씀, Shared 테스트로 검증).
    /// 제목:
    ///   - 미션(던전) 안 = 「미션 이름 - 지금 맵 이름(맵id)」
    ///   - 미션 밖 = 「진행 중인 미션 - 지금 맵 이름(맵id)」. 진행 중인 미션 = ① 받아 둔(진행 중) 미션 퀘스트(quests.csv mission ≠ 0)의 미션 중 번호가 가장 작은 것,
    ///     없으면 ② 진행창 「미션! 강행돌파!」 안내 첫 미션(들어갈 수 있고 아직 안 깬 미션 — MissionRules.GuideListed, 번호 순). 둘 다 없으면 「지금 맵 이름(맵id)」만
    ///   - 미션 이름 = 본편(1~999) 「미션 N 제목」, 추가 던전(1000~) 「제목」 (원작 mission.xml 표기 — QuestPlaceRules.MissionLabel 과 같은 갈래 + 제목)
    /// 본문 = 사용자 글 + 진단 정보 + 최근 클라 로그(4000자 안에 들어가는 만큼 최근 줄부터). 토큰 · 서버 주소 · IP · 메일 · 내 PC 사용자 폴더 이름은 가림(Scrub).
    /// </summary>
    public static class ReportRules
    {
        /// <summary>= API FeedbackEndpoints.TitleMax · BodyMax</summary>
        public const int TitleMax = 100, BodyMax = 4000;
        /// <summary>사용자가 쓰는 본문 칸 최대 글자 (나머지는 진단 · 로그 몫)</summary>
        public const int UserTextMax = 1000;
        /// <summary>로그 한 줄 최대 글자 (넘으면 … 로 자름)</summary>
        public const int LogLineMax = 200;

        public const string DiagHeader = "---- 진단 정보 (자동) ----";
        public const string LogHeader = "---- 최근 클라이언트 로그 (자동) ----";
        public const string EmptyUserText = "(본문 없음 — 스크린샷 참고)";

        /// <summary>미션 이름 — 본편 「미션 N 제목」, 추가 던전 「제목」 (제목이 없으면 「미션 N」)</summary>
        public static string MissionLabel(MissionDef m)
        {
            var t = (m.Title ?? "").Trim();
            if (m.Id < 1000) return t.Length > 0 ? $"미션 {m.Id} {t}" : $"미션 {m.Id}";
            return t.Length > 0 ? t : $"미션 {m.Id}";
        }

        /// <summary>지금 맵이 속한 미션 (미션 맵 표 → 원작 규칙 맵 ≥ 10000 → 맵 ÷ 10000). null = 미션 밖</summary>
        public static MissionDef? MissionAt(GameData d, int mapId)
        {
            var m = d.MissionOfMap(mapId);
            if (m != null) return m;
            return mapId >= 10000 && d.Missions.TryGetValue(mapId / 10000, out var x) ? x : null;
        }

        /// <summary>
        /// 제목에 붙일 미션. inMission = 지금 미션(던전) 안인지.
        /// 미션 밖: 진행 중 미션 퀘스트의 가장 작은 미션 → 없으면 guideListed 가 true 인 첫 미션(번호 순) → 없으면 null
        /// </summary>
        public static MissionDef? CurrentMission(GameData d, int mapId, IEnumerable<int> activeQuests, Func<MissionDef, bool> guideListed, out bool inMission)
        {
            var here = MissionAt(d, mapId);
            inMission = here != null;
            if (here != null) return here;

            MissionDef? best = null;
            foreach (var qid in activeQuests)
            {
                if (!d.Quests.TryGetValue(qid, out var q) || q.Mission == 0) continue;
                if (!d.Missions.TryGetValue(q.Mission, out var m)) continue;
                if (best == null || m.Id < best.Id) best = m;
            }
            if (best != null) return best;

            var list = new List<MissionDef>(d.Missions.Values);
            list.Sort((a, b) => a.Id.CompareTo(b.Id));
            foreach (var m in list)
                if (guideListed != null && guideListed(m)) return m;
            return null;
        }

        /// <summary>제목 「미션 - 맵이름(맵id)」 또는 「맵이름(맵id)」. TitleMax 를 넘으면 앞(미션 이름) 쪽을 … 로 줄여 맵 표기는 남김</summary>
        public static string Title(MissionDef? mission, string mapName, int mapId)
        {
            var map = $"{OneLine(string.IsNullOrWhiteSpace(mapName) ? $"맵 {mapId}" : mapName.Trim())}({mapId})";
            if (mission == null) return Clip(map, TitleMax);
            var head = OneLine(MissionLabel(mission));
            var full = $"{head} - {map}";
            if (full.Length <= TitleMax) return full;
            int room = TitleMax - map.Length - 3;   // " - "
            if (room < 2) return Clip(map, TitleMax);
            return $"{Clip(head, room)} - {map}";
        }

        static string OneLine(string s)
        {
            var sb = new StringBuilder(s.Length);
            foreach (var c in s) sb.Append(char.IsControl(c) ? ' ' : c);
            return sb.ToString().Trim();
        }

        /// <summary>max 글자 안으로 (넘으면 끝을 … 로)</summary>
        public static string Clip(string s, int max)
        {
            if (s == null) return "";
            if (s.Length <= max) return s;
            return max <= 1 ? s.Substring(0, Math.Max(0, max)) : s.Substring(0, max - 1) + "…";
        }

        // ---- 가리기 (로그 · 진단에 비밀값 · 서버 주소가 섞이지 않게) ----
        static readonly Regex[] ScrubRules =
        {
            new Regex(@"eyJ[A-Za-z0-9_\-]+\.[A-Za-z0-9_\-]+\.[A-Za-z0-9_\-]*", RegexOptions.Compiled),                         // JWT
            new Regex(@"(?i)\bbearer\s+\S+", RegexOptions.Compiled),
            new Regex(@"(?i)\b[a-z][a-z0-9+.\-]*://[^\s\)\]>""']+", RegexOptions.Compiled),                                     // URL (http · https · tcp …)
            new Regex(@"\b\d{1,3}(?:\.\d{1,3}){3}(?::\d+)?\b", RegexOptions.Compiled),                                            // IPv4(:포트)
            new Regex(@"(?i)\b(?:[0-9a-f]{1,4}:){3,7}[0-9a-f]{1,4}\b", RegexOptions.Compiled),                                     // IPv6 (간단)
            new Regex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9\-]+(?:\.[A-Za-z0-9\-]+)+", RegexOptions.Compiled),                          // 메일
            new Regex(@"(?i)\b(?:[a-z0-9\-]+\.)+(?:io|com|net|org|kr|co|dev|app|cloud|internal|local|localhost)(?::\d+)?\b", RegexOptions.Compiled),   // 호스트 이름
        };
        static readonly string[] ScrubWith = { "[토큰 가림]", "[토큰 가림]", "[주소 가림]", "[주소 가림]", "[주소 가림]", "[메일 가림]", "[주소 가림]" };
        static readonly Regex SecretKv = new Regex(@"(?i)\b(password|passwd|pwd|token|secret|apikey|api_key|jwt|ticket)(\s*[=:]\s*)(""[^""]*""|\S+)", RegexOptions.Compiled);
        static readonly Regex UserDir = new Regex(@"(?i)([a-z]:[\\/]+users[\\/]+)[^\\/\s]+", RegexOptions.Compiled);

        /// <summary>토큰 · 주소 · IP · 메일 · 비밀 값(key=value) · 사용자 폴더 이름 가리기</summary>
        public static string Scrub(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = SecretKv.Replace(s, m => m.Groups[1].Value + m.Groups[2].Value + "[가림]");
            for (int i = 0; i < ScrubRules.Length; i++) s = ScrubRules[i].Replace(s, ScrubWith[i]);
            s = UserDir.Replace(s, "$1[사용자]");
            return s;
        }

        /// <summary>
        /// 본문 = 사용자 글(UserTextMax) + 진단 정보 + 최근 로그. 전체 BodyMax 안 — 로그는 최근 줄부터 들어가는 만큼(오래된 순으로 적음), 못 넣은 줄 수는 머리에 적음.
        /// 진단 · 로그 줄은 모두 Scrub 하고 한 줄 LogLineMax 로 자름. 사용자 글은 그대로(자기가 쓴 글).
        /// </summary>
        public static string Body(string userText, IReadOnlyList<string> diag, IReadOnlyList<string> logs)
        {
            var user = (userText ?? "").Trim();
            if (user.Length == 0) user = EmptyUserText;
            user = Clip(user, UserTextMax);

            var sb = new StringBuilder();
            sb.Append(user).Append("\n\n").Append(DiagHeader).Append('\n');
            if (diag != null)
                foreach (var d in diag) sb.Append(Clip(OneLineKeep(Scrub(d)), LogLineMax)).Append('\n');

            var head = sb.ToString();
            int room = BodyMax - head.Length - 2 - LogHeader.Length - 1 - 40;   // 「(앞 N줄 생략)」 자리 여유
            var picked = new List<string>();
            int total = logs?.Count ?? 0;
            if (logs != null && room > 0)
            {
                int used = 0;
                for (int i = logs.Count - 1; i >= 0; i--)
                {
                    var line = Clip(OneLineKeep(Scrub(logs[i])), LogLineMax);
                    if (used + line.Length + 1 > room) break;
                    used += line.Length + 1;
                    picked.Add(line);
                }
                picked.Reverse();
            }
            sb.Append('\n').Append(LogHeader).Append('\n');
            if (total == 0) sb.Append("(로그 없음)\n");
            else if (picked.Count < total) sb.Append($"(앞 {total - picked.Count}줄 생략 · 최근 {picked.Count}줄)\n");
            foreach (var l in picked) sb.Append(l).Append('\n');
            return Clip(sb.ToString().TrimEnd(), BodyMax);
        }

        /// <summary>줄바꿈 · 탭은 칸으로 (로그 한 항목 = 한 줄)</summary>
        static string OneLineKeep(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            foreach (var c in s) sb.Append(c == '\n' || c == '\r' || c == '\t' ? ' ' : c);
            return sb.ToString().TrimEnd();
        }
    }
}
