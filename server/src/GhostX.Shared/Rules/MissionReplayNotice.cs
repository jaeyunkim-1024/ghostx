using System.Collections.Generic;
using System.Linq;
using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 이슈 #38 (사용자 확정 12-02, 이슈 추천안): 클리어한 미션 다시 돌기(MissionFlowRules.ReplayRoute)의 다음 방 이동 조건 안내 문장.
    /// 다시 돌기는 줄기 퀘스트를 다시 받지 않아 퀘스트 목표 안내가 0 → 어디서 막혔는지 몰랐음. 원작은 다시 돌 때도 퀘스트를 다시 받아 그 흐름으로 이동(C2 §2-4)이라
    /// 원작 문장 없음 → 리메이크 문장. 서버가 S2C_SystemNotice(노랑)로 보내고 클라는 Prefix 로 알아보고 화면 가운데 위 알림(TownHud.Toast — 맵 이동 알림 자리)에 띄움
    /// (사용자 규칙: 진행 안내는 위 알림, 채팅 금지 · 맵 이름 '작은따옴표'). 옛 클라는 노랑 sysmsg 칸(역시 위 가운데)에 뜸 — 프로토콜 변경 없음.
    /// 보내는 때 (사냥마다 반복 금지): 그 방에 들어와 조건이 남았을 때 한 번 · 처치 묶음 하나를 채웠을 때(묶음이 여럿일 때만) · 조건을 다 채워 옮길 때 ·
    /// 미션 9 처럼 「그 구역 방을 다 들른 뒤」 조건을 마지막 방에서 채웠을 때 한 번.
    /// </summary>
    public static class MissionReplayNotice
    {
        /// <summary>문장 머리 — 클라가 이걸로 다시 돌기 안내인지 알아봄</summary>
        public const string Prefix = "[다시 돌기] ";

        /// <summary>노랑 (원작 sysmsg 진행 안내 색 0xffffff00)</summary>
        public const uint Color = 0xffffff00;

        public static bool Is(string text) => text != null && text.StartsWith(Prefix);

        /// <summary>처치 조건이 남음: 「[다시 돌기] 다음 방 '…' — 미글 3/15 · 지그리 0/15 처치」</summary>
        public static string Kills(string toName, IEnumerable<(string Name, int Have, int Need)> groups) =>
            $"{Prefix}다음 방 '{toName}' — {string.Join(" · ", groups.Select(g => $"{g.Name} {System.Math.Min(g.Have, g.Need)}/{g.Need}"))} 처치";

        /// <summary>그 구역 방을 아직 다 안 들름: 「[다시 돌기] 다음 방 '…' — 아직 안 들른 방: '…' · '…'」</summary>
        public static string Visit(string toName, IEnumerable<string> unvisited) =>
            $"{Prefix}다음 방 '{toName}' — 아직 안 들른 방: {string.Join(" · ", unvisited.Select(n => $"'{n}'"))}";

        /// <summary>그 구역 방을 다 들름 (다른 방에서): 「[다시 돌기] 모든 방을 들렀습니다 — '…'으로 가면 '…'로 이동합니다」</summary>
        public static string VisitDone(string fromName, string toName) =>
            $"{Prefix}모든 방을 들렀습니다 — '{fromName}'{Euro(fromName)} 가면 '{toName}'{Euro(toName)} 이동합니다";

        /// <summary>조건을 채워 곧 옮김: 「[다시 돌기] '…'로 이동합니다」</summary>
        public static string Moving(string toName) => $"{Prefix}'{toName}'{Euro(toName)} 이동합니다";

        /// <summary>처치 묶음 이름: 몬스터 이름 1~2 종이면 그 이름(·), 더 많으면(맵 몬스터 목표 등) 「몬스터」</summary>
        public static string GroupName(GameData d, MissionFlowRules.ReplayKill k)
        {
            var names = k.Monsters.Where(d.Monsters.ContainsKey).Select(id => d.Monsters[id].Name).Distinct().ToList();
            return names.Count >= 1 && names.Count <= 2 ? string.Join("·", names) : "몬스터";
        }

        /// <summary>
        /// 방 이름 뒤 「(으)로」 — 클라 TownController.Exits.Euro 와 같은 규칙: 받침 있으면 "으로", 없거나 ㄹ 받침이면 "로",
        /// 끝이 숫자면 읽는 소리(0 · 3 · 6 = "으로"), 끝 괄호 덧말은 떼고, 그 밖 글자는 "(으)로"
        /// </summary>
        public static string Euro(string s)
        {
            if (string.IsNullOrEmpty(s)) return "로";
            s = s.TrimEnd();
            if (s.EndsWith(")"))
            {
                int open = s.LastIndexOf('(');
                if (open > 0) s = s.Substring(0, open).TrimEnd();
            }
            if (s.Length == 0) return "(으)로";
            char c = s[s.Length - 1];
            if (c >= '0' && c <= '9') return "036".IndexOf(c) >= 0 ? "으로" : "로";
            if (c < 0xAC00 || c > 0xD7A3) return "(으)로";
            int jong = (c - 0xAC00) % 28;
            return jong == 0 || jong == 8 ? "로" : "으로";
        }
    }
}
